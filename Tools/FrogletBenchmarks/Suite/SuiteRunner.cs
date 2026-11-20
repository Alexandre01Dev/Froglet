using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace FrogletBenchmarks.Suite;

/// <summary>How a suite run is shaped.</summary>
/// <param name="Runs">
/// How many times the whole comparison is repeated. Each run measures every backend once, in the same
/// order, so a backend's run <c>r</c> and C#'s run <c>r</c> saw the same machine; the report gives the
/// spread across runs rather than a single figure.
/// </param>
/// <param name="Warmups">Passes discarded before each run's samples.</param>
/// <param name="Repeats">Samples per run; the run's figure is their median.</param>
/// <param name="Scale">Multiplies every kernel's iteration count.</param>
/// <param name="IterationsOverride">An explicit iteration count, for a single kernel.</param>
/// <param name="Compiler">The C compiler, or null to look for one.</param>
internal sealed record SuiteSettings(
    int Runs, int Warmups, int Repeats, double Scale, int? IterationsOverride, string? Compiler)
{
    public int IterationsFor(SuiteKernel kernel) =>
        IterationsOverride ?? Math.Max(1, (int)Math.Round(kernel.SuiteIterations * Scale));
}

/// <summary>
/// Runs kernels on every backend — C#, the three Froglet tiers and each hand-written C counterpart — and
/// collects what each one did, including the refusals.
/// </summary>
/// <remarks>
/// <para>
/// A backend that declines a kernel is recorded with its code and the run continues; nothing is skipped
/// silently and nothing crashes the suite. A backend that runs but cannot be believed — it threw, it
/// disagreed with C#, or its native binary left a live cell — is recorded as failed, its figure withheld.
/// </para>
/// <para>
/// The .NET columns are measured in this process; the C columns time themselves in their own process,
/// because starting a process costs more than most kernels. Allocation is measured once per backend, since
/// it is exact and does not drift; time is measured on every run, since it does.
/// </para>
/// </remarks>
internal sealed class SuiteRunner(SuiteSettings settings, TextWriter log)
{
    private const long UnlimitedBudget = 1L << 60;

    /// <summary>
    /// How long an in-process column keeps warming up on its first run, whatever the warm-up count says.
    /// </summary>
    /// <remarks>
    /// Tiered compilation promotes a method to optimised code only after a delay of about 100 ms with no new
    /// method being compiled. A C# pass here is often well under a millisecond, so a fixed handful of
    /// warm-ups ends before the promotion and the samples measure tier-0 code — which is how C# once
    /// measured five times slower than the IL tier on a loop of integer arithmetic. Warming for a quarter of
    /// a second lets the C# kernel, and the runtime helpers the VM and the IL tier call, reach their steady
    /// state before the first sample.
    /// </remarks>
    internal static readonly TimeSpan MinimumFirstWarmup = TimeSpan.FromMilliseconds(250);

    private const int MaximumWarmupPasses = 10_000;

    private readonly string? _compiler = NativeCRunner.FindCompiler(settings.Compiler);

    /// <summary>The C compiler the suite builds with, or null when the machine has none.</summary>
    public string? Compiler => _compiler;

    /// <summary>Measures one kernel on every backend.</summary>
    public KernelResult Run(SuiteKernel kernel)
    {
        int iterations = settings.IterationsFor(kernel);
        log.WriteLine($"{kernel.Name}: {iterations} iterations");

        FletHost host = CreateHost();
        string source = $"Int iterationCount = {iterations};{Environment.NewLine}{kernel.FrogletSource}";
        FletCompilationResult compilation = FletCompilation.Create(source, $"{kernel.Name}.flet").Compile(host);
        if (!compilation.IsSuccess)
        {
            // The kernel's own source is wrong: a defect of the suite, not a backend result.
            throw new InvalidOperationException(
                $"The Froglet kernel '{kernel.Name}' does not compile:{Environment.NewLine}" +
                string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }

        BytecodeModule module = compilation.Module!;
        List<Contender> contenders = [];
        try
        {
            contenders.Add(Contender.InProcess(
                new BackendMeasurement("C#", BackendKind.CSharp), () => kernel.CSharp(iterations)));
            contenders.Add(PrepareVm(kernel, module, host));
            contenders.Add(PrepareIl(kernel, module, host, iterations));
            contenders.Add(PrepareNativeC(kernel, module, host));
            contenders.AddRange(kernel.HandWritten.Select(counterpart => PrepareHandWritten(kernel, counterpart)));

            for (int run = 0; run < settings.Runs; run++)
            {
                foreach (Contender contender in contenders)
                {
                    if (contender.Measurement.State != MeasurementState.Measured)
                        continue;
                    try
                    {
                        Measure(contender, iterations, firstRun: run == 0);
                    }
                    catch (FrogletRuntimeException exception)
                    {
                        contender.Measurement.Fail(exception.Error.Code, FirstLine(exception.Error.Message));
                    }
                    catch (Exception exception)
                    {
                        contender.Measurement.Fail(
                            "THREW",
                            $"{exception.GetType().Name}: {FirstLine(exception.Message)}");
                    }
                }
            }

            long? checksum = VerifyChecksums(kernel, contenders.Select(contender => contender.Measurement).ToArray());
            foreach (Contender contender in contenders)
                log.WriteLine($"  {Describe(kernel, contender.Measurement)}");
            return new KernelResult(
                kernel, iterations, contenders.Select(contender => contender.Measurement).ToArray(), checksum);
        }
        finally
        {
            foreach (Contender contender in contenders)
                contender.Binary?.Dispose();
        }
    }

    private static FletHost CreateHost() =>
        new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    private static Contender PrepareVm(SuiteKernel kernel, BytecodeModule module, FletHost host)
    {
        BackendMeasurement measurement = new("Froglet VM", BackendKind.FrogletVm);
        FletVirtualMachine vm = new(module, host);
        // The budget guards against a runaway script; a benchmark wants the kernel to finish, whatever it
        // costs, so the budget is set out of reach rather than tuned per kernel.
        FletExecutionOptions executionOptions = new() { InstructionBudget = UnlimitedBudget };
        return Contender.InProcess(measurement, () =>
        {
            FletExecutionResult execution = vm.Execute(executionOptions);
            if (!execution.IsSuccess)
                throw new FrogletRuntimeException(execution.Error!);
            measurement.Instructions = execution.ExecutedInstructionCount;
            if (!vm.TryGetGlobal("checksum", out FletValue value))
                throw new InvalidOperationException("The kernel did not expose its checksum global.");
            return kernel.ResultKind == KernelResultKind.Float
                ? BitConverter.DoubleToInt64Bits(value.AsFloat())
                : value.AsInteger();
        });
    }

    private static Contender PrepareIl(SuiteKernel kernel, BytecodeModule module, FletHost host, int iterations)
    {
        BackendMeasurement measurement = new("Froglet IL", BackendKind.FrogletIl);
        FletIlCompilationResult compilation = new FletIlCompiler(module, host).CompileFunction("kernel");
        if (!compilation.IsSuccess)
        {
            measurement.Refuse(compilation.Reason!.Id, compilation.Reason.Message);
            return Contender.Declined(measurement);
        }

        // The compiled function is held for as long as its delegate is called. The IL tier keeps the methods
        // it generated for class methods and function values behind weak references, so a host holding only
        // the delegate loses them at the next collection and the kernel fails with FLET2404 or FLET2028 —
        // which the suite's own GC.Collect between columns reliably provokes.
        FletIlCompiledFunction compiled = compilation.Function!;
        if (kernel.ResultKind == KernelResultKind.Float)
        {
            Func<long, double> function = compiled.CreateDelegate<Func<long, double>>();
            return Contender.InProcess(measurement, () =>
            {
                long bits = BitConverter.DoubleToInt64Bits(function(iterations));
                GC.KeepAlive(compiled);
                return bits;
            });
        }

        Func<long, long> integer = compiled.CreateDelegate<Func<long, long>>();
        return Contender.InProcess(measurement, () =>
        {
            long checksum = integer(iterations);
            GC.KeepAlive(compiled);
            return checksum;
        });
    }

    private Contender PrepareNativeC(SuiteKernel kernel, BytecodeModule module, FletHost host)
    {
        BackendMeasurement measurement = new("Froglet native C", BackendKind.FrogletNativeC);
        FletCCompilationResult emitted = NativeBinary.Emit(module, host);
        if (!emitted.IsSuccess)
        {
            measurement.Refuse(emitted.FailureReason!.Code, emitted.FailureReason.Message);
            return Contender.Declined(measurement);
        }

        if (_compiler is null)
        {
            measurement.MarkUnavailable("No C compiler was found; use --cc PATH or FROGLET_CC.");
            return Contender.Declined(measurement);
        }

        NativeBinary? binary = NativeBinary.TryBuild(
            _compiler, emitted.Source!, emitted.EntryPointName!, kernel.ResultKind, out string? failure);
        if (binary is null)
        {
            // The backend emitted C that does not compile: a backend defect, not a refusal.
            measurement.Fail("CC", FirstLine(failure!));
            return Contender.Declined(measurement);
        }

        return Contender.Native(measurement, binary, countsAllocation: true);
    }

    private Contender PrepareHandWritten(SuiteKernel kernel, HandWrittenC counterpart)
    {
        BackendMeasurement measurement = new(counterpart.Label, BackendKind.HandWrittenC, counterpart.Style);
        if (_compiler is null)
        {
            measurement.MarkUnavailable("No C compiler was found; use --cc PATH or FROGLET_CC.");
            return Contender.Declined(measurement);
        }

        NativeBinary? binary = NativeBinary.TryBuild(
            _compiler, counterpart.Source, NativeBinary.HandWrittenEntryPoint, kernel.ResultKind,
            out string? failure);
        if (binary is null)
        {
            measurement.Fail("CC", FirstLine(failure!));
            return Contender.Declined(measurement);
        }

        // Hand-written C allocates with malloc directly, which the runtime's counters never see, so its
        // allocation is reported as unmeasured rather than as a zero it has not earned.
        return Contender.Native(measurement, binary, countsAllocation: false);
    }

    private void Measure(Contender contender, int iterations, bool firstRun)
    {
        BackendMeasurement measurement = contender.Measurement;
        if (contender.Binary is { } binary)
        {
            if (firstRun && contender.CountsAllocation)
            {
                NativeBinary.Counters counters = binary.RunCounted(iterations, settings.Warmups);
                measurement.AllocatedBytes = counters.AllocatedBytes;
                measurement.ReusedCells = counters.ReusedCells;
                if (counters.LiveCells != 0)
                {
                    measurement.Fail(
                        "LIVE",
                        $"the binary left {counters.LiveCells:N0} cells alive; a benchmark that leaks is " +
                        "measuring a bug, so its figure is refused");
                    return;
                }
            }

            NativeBinary.Timings timings = binary.RunTimed(iterations, settings.Warmups, settings.Repeats);
            RecordRun(measurement, timings.Elapsed, timings.Checksum);
            return;
        }

        Func<long> pass = contender.Pass!;
        // Each column starts from a collected heap, so it does not pay for the garbage the previous one left.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long warmupStart = Stopwatch.GetTimestamp();
        for (int warmup = 0;
             warmup < settings.Warmups ||
             firstRun && settings.Warmups > 0 && warmup < MaximumWarmupPasses &&
             Stopwatch.GetElapsedTime(warmupStart) < MinimumFirstWarmup;
             warmup++)
        {
            pass();
        }

        List<double> samples = new(settings.Repeats);
        long checksum = 0;
        for (int repeat = 0; repeat < settings.Repeats; repeat++)
        {
            long start = Stopwatch.GetTimestamp();
            checksum = pass();
            samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        RecordRun(measurement, samples, checksum);
        if (firstRun)
            measurement.AllocatedBytes = RuntimeComparisonBenchmark.MeasureAllocatedBytes(() => pass());
    }

    private static void RecordRun(BackendMeasurement measurement, IReadOnlyList<double> samples, long checksum)
    {
        if (measurement.Checksum is { } previous && previous != checksum)
        {
            measurement.Fail(
                "UNSTABLE", $"returned {checksum} on one run and {previous} on another");
            return;
        }

        measurement.Checksum = checksum;
        measurement.Runs.Add(samples);
    }

    /// <summary>
    /// Every measured backend must agree with C#. One that does not is measuring another program, so its
    /// figure is withdrawn and the disagreement is reported in its place.
    /// </summary>
    private static long? VerifyChecksums(SuiteKernel kernel, IReadOnlyList<BackendMeasurement> measurements)
    {
        BackendMeasurement csharp = measurements.Single(measurement => measurement.Kind == BackendKind.CSharp);
        if (!csharp.IsMeasured || csharp.Checksum is not { } expected)
            return null;

        foreach (BackendMeasurement measurement in measurements)
        {
            if (measurement.IsMeasured && measurement.Checksum != expected)
            {
                measurement.Fail(
                    "CHECKSUM",
                    $"returned {kernel.FormatChecksum(measurement.Checksum!.Value)} where C# returned " +
                    $"{kernel.FormatChecksum(expected)}");
            }
        }

        return expected;
    }

    private static string Describe(SuiteKernel kernel, BackendMeasurement measurement) => measurement.State switch
    {
        MeasurementState.Measured =>
            $"{measurement.Runtime,-32} {measurement.Median,10:F3} ms " +
            $"({measurement.LowestRunMedian:F3}–{measurement.HighestRunMedian:F3})" +
            (measurement.AllocatedBytes is long bytes ? $"  {bytes:N0} B" : ""),
        MeasurementState.Refused => $"{measurement.Runtime,-32} refused [{measurement.Code}] {FirstLine(measurement.Reason!)}",
        MeasurementState.Failed => $"{measurement.Runtime,-32} FAILED [{measurement.Code}] {measurement.Reason}",
        _ => $"{measurement.Runtime,-32} unavailable: {measurement.Reason}"
    };

    internal static string FirstLine(string text)
    {
        string trimmed = text.Trim();
        int end = trimmed.IndexOfAny(['\r', '\n']);
        return end < 0 ? trimmed : trimmed[..end];
    }

    /// <summary>A Froglet runtime error raised by a pass, keeping its code.</summary>
    private sealed class FrogletRuntimeException(FletRuntimeError error) : Exception(error.ToString())
    {
        public FletRuntimeError Error { get; } = error;
    }

    /// <summary>One column being measured: a pass to call in this process, or a binary to run.</summary>
    private sealed class Contender
    {
        public required BackendMeasurement Measurement { get; init; }

        public Func<long>? Pass { get; init; }

        public NativeBinary? Binary { get; init; }

        public bool CountsAllocation { get; init; }

        public static Contender InProcess(BackendMeasurement measurement, Func<long> pass) =>
            new() { Measurement = measurement, Pass = pass };

        public static Contender Native(BackendMeasurement measurement, NativeBinary binary, bool countsAllocation) =>
            new() { Measurement = measurement, Binary = binary, CountsAllocation = countsAllocation };

        public static Contender Declined(BackendMeasurement measurement) => new() { Measurement = measurement };
    }
}
