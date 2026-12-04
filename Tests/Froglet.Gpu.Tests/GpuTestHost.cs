using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Gpu.Tests;

/// <summary>
/// Compiles and runs a Froglet program with frog.gpu, on the VM or as typed IL, on a forced tier. The native
/// library is `FROG_GPU_LIBRARY`, otherwise the VM's Release build (~/build/frog-gpu/release).
/// The software GPU (lavapipe) is accepted: it is the only GPU of the VM.
/// </summary>
internal static class GpuTestHost
{
    static GpuTestHost()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FROG_GPU_LIBRARY")))
        {
            string candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "build", "frog-gpu", "release", OperatingSystem.IsWindows() ? "frog_gpu.dll" : "libfrog_gpu.so");
            if (File.Exists(candidate))
                Environment.SetEnvironmentVariable("FROG_GPU_LIBRARY", candidate);
        }
    }

    /// <summary>A GPU is required by the test environment (FROG_GPU_REQUIRE=1): its absence is a failure.</summary>
    public static bool RequireGpu => Environment.GetEnvironmentVariable("FROG_GPU_REQUIRE") == "1";

    public sealed record RunResult(string Output, GpuTier Tier, FletCompilationResult Compilation, string? Error)
    {
        /// <summary>Why the last call did not use the GPU (<see cref="GpuRuntime.LastCpuReason"/>).</summary>
        public string? Reason { get; init; }
    }

    public static FletCompilationResult Compile(string source, out GpuRuntime runtime, FrogGpuOptions? options = null)
    {
        FletHost host = Host(new StringWriter(), options ?? new FrogGpuOptions { AllowSoftwareGpu = true }, out runtime);
        return FletCompilation.Create(source, "gpu-test.flet").Compile(host);
    }

    private static FletHost Host(StringWriter output, FrogGpuOptions options, out GpuRuntime runtime)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddStandardLoweringHandlers();
        runtime = FrogGpu.Register(builder, options);
        return builder.Build();
    }

    /// <summary>Runs with the mode forced; <paramref name="mode"/> null leaves it to FROG_GPU_MODE and the annotation.</summary>
    public static RunResult Run(string source, GpuMode? mode, bool il = false, FrogGpuOptions? options = null)
    {
        options ??= new FrogGpuOptions { AllowSoftwareGpu = true };
        options.ForcedMode = mode;
        StringWriter output = new();
        FletHost host = Host(output, options, out GpuRuntime runtime);
        using (runtime)
        {
            RunResult result = RunIn(host, runtime, output, source, il);
            return result with { Reason = runtime.LastCpuReason };
        }
    }

    private static RunResult RunIn(FletHost host, GpuRuntime runtime, StringWriter output, string source, bool il)
    {
        FletCompilationResult result = FletCompilation.Create(source, "gpu-test.flet").Compile(host);
        if (!result.IsSuccess)
            return new RunResult("", runtime.LastTier, result,
                string.Join("\n", result.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
        if (il)
        {
            FletIlModuleCompilationResult compiled = new FletIlCompiler(result.Module!, host).CompileModule();
            if (!compiled.IsSuccess)
                return new RunResult("", runtime.LastTier, result, "IL: " + compiled.FailureReason);
            try
            {
                compiled.Module!.Initialize();
            }
            catch (Exception e)
            {
                Exception inner = e is System.Reflection.TargetInvocationException { InnerException: { } x } ? x : e;
                return new RunResult(output.ToString(), runtime.LastTier, result, inner.ToString());
            }
            return new RunResult(output.ToString(), runtime.LastTier, result, null);
        }
        using FletVirtualMachine vm = new(result.Module!, host);
        var executed = vm.Execute(new FletExecutionOptions { InstructionBudget = 2_000_000_000 });
        return new RunResult(output.ToString(), runtime.LastTier, result,
            executed.IsSuccess ? null : executed.Error?.ToString() ?? "failure");
    }

    /// <summary>The numbers of an output, line by line ("name value value…").</summary>
    public static List<double> Numbers(string output) =>
        output.Split((char[])[' ', '\n', '\r', '\t', ',', '[', ']'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => double.TryParse(t, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : double.NaN)
            .Where(v => !double.IsNaN(v)).ToList();

    public static void AssertClose(string expected, string actual, double tolerance = 1e-4)
    {
        List<double> a = Numbers(expected), b = Numbers(actual);
        Assert.True(a.Count > 0, "no number in the reference output");
        if (a.Count != b.Count)
        {
            // Long outputs are cut in the test log: both are kept on disk to be compared.
            string stem = Path.Combine(Path.GetTempPath(), $"gpu-assert-{Guid.NewGuid():N}");
            File.WriteAllText(stem + ".expected.txt", expected);
            File.WriteAllText(stem + ".actual.txt", actual);
            Assert.Fail($"{a.Count} numbers expected, {b.Count} found; outputs in {stem}.*.txt");
        }
        for (int i = 0; i < a.Count; i++)
        {
            double scale = Math.Max(1.0, Math.Abs(a[i]));
            Assert.True(Math.Abs(a[i] - b[i]) <= tolerance * scale,
                $"number {i}: {a[i]} versus {b[i]} (tolerance {tolerance})\nexpected:\n{expected}\nactual:\n{actual}");
        }
    }
}
