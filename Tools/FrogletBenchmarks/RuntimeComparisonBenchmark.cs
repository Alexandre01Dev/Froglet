using System.Diagnostics;
using System.Globalization;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace FrogletBenchmarks;

public sealed class RuntimeComparisonBenchmark(BenchmarkOptions options)
{
    internal const string FrogletSource = """
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += (index % 97) * 3;
                index += 1;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>
    /// The allocation kernel: a record, a copy-with update and a list per iteration, then thrown away. It is
    /// the shape of a frame that builds data and drops it, which is where a collector costs something and
    /// where the integer kernel says nothing.
    /// </summary>
    internal const string AllocationFrogletSource = """
        record Box { value: Int, tag: Int }

        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var box = Box(value: index % 97, tag: index % 7);
                var moved = box with { value: box.value + 1 };
                var items = [box.value, moved.value, moved.tag];
                checksum += items[0] + items[1] + items[2];
                index += 1;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>
    /// The record kernel: a record and a copy-with update per iteration, and no list. It is the only kernel
    /// all four runtimes can run, which is what makes it the one that compares them rather than their
    /// nearest available approximations.
    /// </summary>
    internal const string RecordFrogletSource = """
        record Box { value: Int, tag: Int }

        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var box = Box(value: index % 97, tag: index % 7);
                var moved = box with { value: box.value + 1 };
                checksum += box.value + moved.value + moved.tag;
                index += 1;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>
    /// State updated with `with` around a loop, bouncing between two bounds. Nothing escapes the function,
    /// but the record is alive across the loop's back edge on every iteration.
    /// </summary>
    internal const string StateFrogletSource = """
        record State { position: Int, velocity: Int, steps: Int }

        fun kernel(iterations: Int): Int {
            var state = State(position: 0, velocity: 1, steps: 0);
            Int index = 0;
            while (index < iterations) {
                state = state with { position: state.position + state.velocity, steps: state.steps + 1 };
                if (state.position > 1000) { state = state with { velocity: -1 }; }
                if (state.position < 0) { state = state with { velocity: 1 }; }
                index += 1;
            }
            return state.position * 1000000 + state.steps;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>The same state, advanced by a function: a record into a call and a record out of it.</summary>
    internal const string StepFrogletSource = """
        record State { position: Int, velocity: Int, steps: Int }

        fun step(state: State): State {
            var next = state with { position: state.position + state.velocity, steps: state.steps + 1 };
            if (next.position > 1000) { return next with { velocity: -1 }; }
            if (next.position < 0) { return next with { velocity: 1 }; }
            return next;
        }

        fun kernel(iterations: Int): Int {
            var state = State(position: 0, velocity: 1, steps: 0);
            Int index = 0;
            while (index < iterations) {
                state = step(state);
                index += 1;
            }
            return state.position * 1000000 + state.steps;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>A list built with add, rewritten through its indices, then iterated.</summary>
    internal const string ListFrogletSource = """
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int index = 0;
            while (index < iterations) {
                values.add(index % 97);
                index += 1;
            }
            Int position = 0;
            while (position < values.length) {
                values[position] = values[position] * 3;
                position += 1;
            }
            Int checksum = 0;
            for (value in values) {
                checksum += value;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    /// <summary>A thousand records in a list, each updated in place through its index on every pass.</summary>
    internal const string ParticlesFrogletSource = """
        record Particle { x: Int, velocity: Int }

        fun kernel(iterations: Int): Int {
            List<Particle> particles = [];
            Int index = 0;
            while (index < 1000) {
                particles.add(Particle(x: index, velocity: index % 7 - 3));
                index += 1;
            }
            Int step = 0;
            Int steps = iterations / 1000;
            while (step < steps) {
                Int i = 0;
                while (i < particles.length) {
                    var p = particles[i];
                    particles[i] = p with { x: p.x + p.velocity };
                    i += 1;
                }
                step += 1;
            }
            Int checksum = 0;
            for (p in particles) {
                checksum += p.x;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    private const string PythonSource = """
        import sys
        import time

        iterations = int(sys.argv[1])
        warmups = int(sys.argv[2])
        repeats = int(sys.argv[3])

        def kernel():
            checksum = 0
            index = 0
            while index < iterations:
                checksum += (index % 97) * 3
                index += 1
            return checksum

        for _ in range(warmups):
            kernel()

        elapsed = []
        checksum = 0
        for _ in range(repeats):
            start = time.perf_counter_ns()
            checksum = kernel()
            elapsed.append((time.perf_counter_ns() - start) / 1_000_000.0)

        print(checksum)
        print(",".join(format(value, ".9f") for value in elapsed))
        """;

    public async Task<int> RunAsync()
    {
        Console.WriteLine("Froglet runtime comparison");
        Console.WriteLine($"Iterations: {options.Iterations:N0}, warmups: {options.WarmupCount}, " +
            $"repeats: {options.RepeatCount}");
        Console.WriteLine("Build and run this project in Release mode for meaningful results.");
        Console.WriteLine();

        BenchmarkResult native = RunNative();
        BenchmarkResult frogletIl = RunFrogletIl();
        BenchmarkResult froglet = RunFroglet();
        // Python runs only for the integer kernel. Its allocation behaviour is a different question, and
        // mixing it in would add noise to the one this kernel exists to answer.
        BenchmarkResult? python = options.Kernel == BenchmarkKernel.Integer
            ? await RunPythonAsync()
            : null;
        // The native backend runs whichever kernel it can emit, and says why when it cannot rather than
        // being silently absent from the table.
        BenchmarkResult? nativeC = RunNativeC(out string? nativeNote);
        IReadOnlyList<BenchmarkResult> handWritten = RunHandWrittenC();
        ValidateChecksums(native, frogletIl, froglet, python);
        if (nativeC is { } compiled && compiled.Checksum != native.Checksum)
        {
            throw new InvalidOperationException(
                $"The native C kernel returned {compiled.Checksum} where C# returned {native.Checksum}; " +
                "a benchmark whose runtimes disagree is measuring two different programs.");
        }
        PrintResults(native, frogletIl, froglet, python, nativeC, handWritten, nativeNote);
        return options.Kernel == BenchmarkKernel.Integer && python is null ? 3 : 0;
    }

    /// <summary>
    /// The same kernel written by hand in C. For the record kernel there are two: one keeping its records on
    /// the native runtime's heap, and one optimised by hand so the records are gone — the honest floor, and
    /// the number to compare the emitted column with before claiming it matches C.
    /// </summary>
    private IReadOnlyList<BenchmarkResult> RunHandWrittenC()
    {
        if (NativeCRunner.FindCompiler(options.CCompiler) is not { } compiler)
            return [];

        List<BenchmarkResult> results = [];
        NativeCRunner runner = new(options);
        foreach ((string label, string source) in HandWrittenCKernels.GetSources(options.Kernel))
        {
            if (runner.TryRunHandWritten(compiler, source, out _) is { } outcome)
            {
                // Hand-written C allocates with malloc directly, which the runtime's counters never see, so
                // its allocation is reported as unmeasured rather than as a zero it has not earned.
                results.Add(new BenchmarkResult(label, outcome.Checksum, outcome.Elapsed));
            }
        }

        return results;
    }

    private BenchmarkResult? RunNativeC(out string? note)
    {
        note = null;
        if (NativeCRunner.FindCompiler(options.CCompiler) is not { } compiler)
        {
            note = "No C compiler was found, so the native column is absent. Use --cc PATH or FROGLET_CC.";
            return null;
        }

        NativeCRunner.Outcome? outcome = new NativeCRunner(options)
            .TryRun(CompileFrogletModule(), compiler, out string? failure);
        if (outcome is null)
        {
            note = $"The native column is absent: {failure}";
            return null;
        }

        if (outcome.LiveCells != 0)
        {
            throw new InvalidOperationException(
                $"The native kernel left {outcome.LiveCells} record cells alive. A benchmark that leaks is " +
                "measuring a bug, so the figure is refused rather than reported.");
        }

        note = $"Native C: {outcome.AllocatedBytes:N0} B taken from the system for " +
            $"{options.Iterations:N0} iterations, {outcome.ReusedCells:N0} cells reused from the pool.";
        return new BenchmarkResult(
            "Froglet native C", outcome.Checksum, outcome.Elapsed,
            AllocatedBytes: outcome.AllocatedBytes);
    }

    private BenchmarkResult RunNative()
    {
        for (int index = 0; index < options.WarmupCount; index++)
            RunSelectedNativeKernel(options.Iterations);

        List<double> elapsed = new(options.RepeatCount);
        long checksum = 0;
        for (int index = 0; index < options.RepeatCount; index++)
        {
            long start = Stopwatch.GetTimestamp();
            checksum = RunSelectedNativeKernel(options.Iterations);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        return new BenchmarkResult(
            "Native C#", checksum, elapsed, AllocatedBytes: MeasureAllocatedBytes(
                () => RunSelectedNativeKernel(options.Iterations)));
    }

    private BenchmarkResult RunFrogletIl()
    {
        // The typed IL tier resolves native members such as List.add through the host, so it gets the same
        // one the interpreter does.
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        BytecodeModule module = CompileFrogletModule(host);
        FletIlCompilationResult compilation = new FletIlCompiler(module, host).CompileFunction("kernel");
        if (!compilation.IsSuccess)
            throw new InvalidOperationException($"Froglet IL compilation failed: {compilation.FailureReason}");
        Func<long, long> kernel = compilation.Function!.CreateDelegate<Func<long, long>>();

        for (int index = 0; index < options.WarmupCount; index++)
            kernel(options.Iterations);

        List<double> elapsed = new(options.RepeatCount);
        long checksum = 0;
        for (int index = 0; index < options.RepeatCount; index++)
        {
            long start = Stopwatch.GetTimestamp();
            checksum = kernel(options.Iterations);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return new BenchmarkResult(
            "Froglet IL", checksum, elapsed, AllocatedBytes: MeasureAllocatedBytes(
                () => kernel(options.Iterations)));
    }

    private BenchmarkResult RunFroglet()
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletVirtualMachine vm = new(CompileFrogletModule(host), host);
        FletExecutionOptions executionOptions = new()
        {
            // Per-iteration cost differs by kernel: the allocation one builds a record, a copy and a list
            // where the integer one does arithmetic, so the budget follows the kernel instead of being a
            // constant that happens to fit the first workload written.
            InstructionBudget = Math.Max(
                1_000_000L,
                options.Iterations * options.Kernel switch
                {
                    BenchmarkKernel.Allocation => 256L,
                    BenchmarkKernel.Record => 192L,
                    BenchmarkKernel.State => 192L,
                    BenchmarkKernel.Step => 256L,
                    BenchmarkKernel.List => 192L,
                    BenchmarkKernel.Particles => 192L,
                    _ => 32L
                } + 10_000L)
        };
        for (int index = 0; index < options.WarmupCount; index++)
            EnsureSuccess(vm.Execute(executionOptions));

        List<double> elapsed = new(options.RepeatCount);
        long checksum = 0;
        long executedInstructions = 0;
        for (int index = 0; index < options.RepeatCount; index++)
        {
            long start = Stopwatch.GetTimestamp();
            FletExecutionResult execution = vm.Execute(executionOptions);
            EnsureSuccess(execution);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            executedInstructions = execution.ExecutedInstructionCount;
            if (!vm.TryGetGlobal("checksum", out FletValue value))
                throw new InvalidOperationException("Froglet benchmark did not expose its checksum global.");
            checksum = value.AsInteger();
        }
        return new BenchmarkResult(
            "Froglet VM", checksum, elapsed, executedInstructions,
            MeasureAllocatedBytes(() => EnsureSuccess(vm.Execute(executionOptions))));
    }

    private BytecodeModule CompileFrogletModule(FletHost? host = null)
    {
        string kernelSource = options.Kernel switch
        {
            BenchmarkKernel.Allocation => AllocationFrogletSource,
            BenchmarkKernel.Record => RecordFrogletSource,
            BenchmarkKernel.State => StateFrogletSource,
            BenchmarkKernel.Step => StepFrogletSource,
            BenchmarkKernel.List => ListFrogletSource,
            BenchmarkKernel.Particles => ParticlesFrogletSource,
            _ => FrogletSource
        };
        string source = $"Int iterationCount = {options.Iterations};{Environment.NewLine}{kernelSource}";
        FletHost compilationHost = host ?? new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation
            .Create(source, "benchmark.flet")
            .Compile(compilationHost);
        if (!compilation.IsSuccess)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }
        return compilation.Module!;
    }

    private async Task<BenchmarkResult?> RunPythonAsync()
    {
        string? executable = FindPythonExecutable();
        if (executable is null)
        {
            Console.Error.WriteLine("Python was not found. Use --python PATH or FROGLET_PYTHON to select it.");
            return null;
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(PythonSource);
        startInfo.ArgumentList.Add(options.Iterations.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(options.WarmupCount.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(options.RepeatCount.ToString(CultureInfo.InvariantCulture));

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException($"Could not start Python executable '{executable}'.");
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Python benchmark failed:{Environment.NewLine}{error}");

        string[] lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != 2 || !long.TryParse(lines[0], CultureInfo.InvariantCulture, out long checksum))
            throw new InvalidOperationException($"Python returned an invalid benchmark result: '{output}'.");
        double[] elapsed = lines[1]
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => double.Parse(value, CultureInfo.InvariantCulture))
            .ToArray();
        if (elapsed.Length != options.RepeatCount)
            throw new InvalidOperationException("Python returned an unexpected number of measurements.");
        return new BenchmarkResult($"Python ({Path.GetFileName(executable)})", checksum, elapsed);
    }

    private string? FindPythonExecutable()
    {
        if (!string.IsNullOrWhiteSpace(options.PythonExecutable))
            return options.PythonExecutable;

        foreach (string candidate in new[] { "python3", "python" })
        {
            try
            {
                ProcessStartInfo startInfo = new(candidate, "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                using Process? process = Process.Start(startInfo);
                process?.WaitForExit(2_000);
                if (process?.ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
            {
                // Try the next conventional executable name.
            }
        }
        return null;
    }

    internal static long NativeKernel(int iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
            checksum += index % 97 * 3;
        return checksum;
    }

    /// <summary>A record with value semantics, so the C# side allocates what the Froglet side allocates.</summary>
    private sealed record Box(long Value, long Tag);

    /// <summary>
    /// The C# counterpart of the allocation kernel. It deliberately allocates: a record, its copy-with update
    /// and an array per iteration. Writing it with structs and no allocation would measure a different program
    /// and flatter C# for a choice Froglet cannot make.
    /// </summary>
    internal static long AllocationNativeKernel(int iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
        {
            Box box = new(index % 97, index % 7);
            Box moved = box with { Value = box.Value + 1 };
            long[] items = [box.Value, moved.Value, moved.Tag];
            checksum += items[0] + items[1] + items[2];
        }

        return checksum;
    }

    /// <summary>The C# counterpart of the record kernel: the same two allocations, without the array.</summary>
    internal static long RecordNativeKernel(int iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
        {
            Box box = new(index % 97, index % 7);
            Box moved = box with { Value = box.Value + 1 };
            checksum += box.Value + moved.Value + moved.Tag;
        }

        return checksum;
    }

    private sealed record State(long Position, long Velocity, long Steps);

    /// <summary>The C# counterpart of the state kernel, with the same `with` updates.</summary>
    internal static long StateNativeKernel(int iterations)
    {
        State state = new(0, 1, 0);
        for (long index = 0; index < iterations; index++)
        {
            state = state with { Position = state.Position + state.Velocity, Steps = state.Steps + 1 };
            if (state.Position > 1000)
                state = state with { Velocity = -1 };
            if (state.Position < 0)
                state = state with { Velocity = 1 };
        }

        return state.Position * 1_000_000 + state.Steps;
    }

    private static State Step(State state)
    {
        State next = state with { Position = state.Position + state.Velocity, Steps = state.Steps + 1 };
        if (next.Position > 1000)
            return next with { Velocity = -1 };
        if (next.Position < 0)
            return next with { Velocity = 1 };
        return next;
    }

    /// <summary>The C# counterpart of the step kernel: the state advanced by a function.</summary>
    internal static long StepNativeKernel(int iterations)
    {
        State state = new(0, 1, 0);
        for (long index = 0; index < iterations; index++)
            state = Step(state);
        return state.Position * 1_000_000 + state.Steps;
    }

    /// <summary>The C# counterpart of the list kernel, with List&lt;long&gt;.</summary>
    internal static long ListNativeKernel(int iterations)
    {
        List<long> values = [];
        for (long index = 0; index < iterations; index++)
            values.Add(index % 97);
        for (int position = 0; position < values.Count; position++)
            values[position] = values[position] * 3;
        long checksum = 0;
        foreach (long value in values)
            checksum += value;
        return checksum;
    }

    private sealed record Particle(long X, long Velocity);

    /// <summary>
    /// The C# counterpart of the particles kernel, with the same record and `with` — so each update allocates
    /// a new particle, which is what a C# record is. A C# programmer after speed would reach for a mutable
    /// struct array instead; that is the hand-written C column's job to show.
    /// </summary>
    internal static long ParticlesNativeKernel(int iterations)
    {
        List<Particle> particles = [];
        for (long index = 0; index < 1000; index++)
            particles.Add(new Particle(index, index % 7 - 3));
        long steps = iterations / 1000;
        for (long step = 0; step < steps; step++)
        {
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                particles[i] = p with { X = p.X + p.Velocity };
            }
        }
        long checksum = 0;
        foreach (Particle p in particles)
            checksum += p.X;
        return checksum;
    }

    private long RunSelectedNativeKernel(int iterations) => options.Kernel switch
    {
        BenchmarkKernel.List => ListNativeKernel(iterations),
        BenchmarkKernel.Particles => ParticlesNativeKernel(iterations),
        BenchmarkKernel.Allocation => AllocationNativeKernel(iterations),
        BenchmarkKernel.Record => RecordNativeKernel(iterations),
        BenchmarkKernel.State => StateNativeKernel(iterations),
        BenchmarkKernel.Step => StepNativeKernel(iterations),
        _ => NativeKernel(iterations)
    };

    /// <summary>
    /// Bytes the managed heap received during one pass of a kernel, on this thread. It separates two costs a
    /// single duration cannot: how much a runtime allocates, and how fast its path is. The counter is
    /// per-thread, so another thread's work cannot be charged to this one.
    /// </summary>
    internal static long MeasureAllocatedBytes(Action pass)
    {
        pass();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        pass();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static void EnsureSuccess(FletExecutionResult result)
    {
        if (!result.IsSuccess)
            throw new InvalidOperationException(result.Error!.ToString());
    }

    private static void ValidateChecksums(
        BenchmarkResult native,
        BenchmarkResult frogletIl,
        BenchmarkResult froglet,
        BenchmarkResult? python)
    {
        if (frogletIl.Checksum != native.Checksum ||
            froglet.Checksum != native.Checksum ||
            python is not null && python.Checksum != native.Checksum)
        {
            throw new InvalidOperationException("The benchmark runtimes produced different checksums.");
        }
    }

    private static void PrintResults(
        BenchmarkResult native,
        BenchmarkResult frogletIl,
        BenchmarkResult froglet,
        BenchmarkResult? python,
        BenchmarkResult? nativeC,
        IReadOnlyList<BenchmarkResult> handWritten,
        string? nativeNote)
    {
        Console.WriteLine(
            $"{"Runtime",-24} {"Median",12} {"Minimum",12} {"vs C#",10} {"Allocated",16} {"vs C#",10}");
        Console.WriteLine(new string('-', 92));
        foreach (BenchmarkResult result in new[] { native, frogletIl, froglet }
                     .Concat(nativeC is null ? [] : [nativeC])
                     .Concat(handWritten)
                     .Concat(python is null ? [] : [python]))
        {
            double ratio = result.Median / native.Median;
            string allocated = result.AllocatedBytes is long bytes ? $"{bytes:N0} B" : "not measured";
            string allocationRatio = result.AllocatedBytes is long own && native.AllocatedBytes is long baseline
                ? baseline == 0 ? "n/a" : $"{(double)own / baseline,0:F2}x"
                : "";
            Console.WriteLine(
                $"{result.Runtime,-24} {result.Median,9:F3} ms {result.Minimum,9:F3} ms {ratio,9:F2}x " +
                $"{allocated,16} {allocationRatio,10}");
        }
        Console.WriteLine();
        if (nativeC is { } emitted)
        {
            foreach (BenchmarkResult hand in handWritten)
            {
                double ratio = emitted.Median / hand.Median;
                Console.WriteLine(
                    $"Froglet native C against {hand.Runtime}: {ratio,0:F2}x" +
                    (ratio <= 1.05 ? " — level with or faster than it." : "."));
            }
        }
        if (nativeNote is not null)
            Console.WriteLine(nativeNote);
        Console.WriteLine($"Checksum: {native.Checksum}");
        if (froglet.ExecutedInstructions is long instructions)
        {
            double nanosecondsPerInstruction = froglet.Median * 1_000_000.0 / instructions;
            Console.WriteLine(
                $"Froglet bytecode: {instructions:N0} instructions, " +
                $"{nanosecondsPerInstruction:F2} ns/instruction at median.");
        }
    }
}
