using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;
using FrogletBenchmarks.Suite;

namespace FrogletBenchmarks;

/// <summary>
/// The suite's hybrid column (Docs/froglet/hybrid.md), on when FROGLET_BENCH_HYBRID=1: the kernel compiled to C like
/// the native column, plus its JIT program and the hybrid runtime, which swaps a hot function for JIT code only where
/// the code is measured faster. Its figure is read against the native column's, measured in the same rounds.
/// FROGLET_HYBRID_FLETVM names the FletVm binary that writes the JIT program; FROGLET_HYBRID_JIT_DIR (or the checkout)
/// the folder of fletvm_jit.c.
/// </summary>
internal static class HybridColumn
{
    public const string Name = "Froglet native C hybrid";

    public static bool Enabled => Environment.GetEnvironmentVariable("FROGLET_BENCH_HYBRID") == "1";

    public static (BackendMeasurement Measurement, NativeBinary? Binary) Prepare(SuiteKernel kernel, BytecodeModule module, FletHost host, string? compiler)
    {
        BackendMeasurement measurement = new(Name, BackendKind.FrogletNativeC);
        if (compiler is null)
        {
            measurement.MarkUnavailable("No C compiler was found; use --cc PATH or FROGLET_CC.");
            return (measurement, null);
        }
        string? jit = FletCHybridPlan.JitDirectory(AppContext.BaseDirectory);
        string? fletvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETVM");
        if (jit is null || string.IsNullOrEmpty(fletvm))
        {
            measurement.MarkUnavailable("FROGLET_HYBRID_FLETVM and fletvm_jit.c are needed for the hybrid column.");
            return (measurement, null);
        }
        FletCHybridPlan plan;
        try
        {
            plan = FletCHybridPlan.Export(module, host, fletvm);
        }
        catch (InvalidOperationException error)
        {
            measurement.Fail("HYBRID", error.Message);
            return (measurement, null);
        }
        FletCCompilationResult emitted = new FletCCompiler(module, host) { Hybrid = plan }.CompileFunction("kernel");
        if (!emitted.IsSuccess)
        {
            measurement.Refuse(emitted.FailureReason!.Code, emitted.FailureReason.Message);
            return (measurement, null);
        }
        string work = Path.Combine(Path.GetTempPath(), "froglet-bench-hybrid");
        string[]? objects = Objects(compiler, work, jit, out string? objectFailure);
        if (objects is null)
        {
            measurement.Fail("CC", objectFailure ?? "the hybrid runtime did not compile");
            return (measurement, null);
        }
        NativeBinary? binary = NativeBinary.TryBuild(compiler, emitted.Source!, emitted.EntryPointName!, kernel.ResultKind,
            out string? failure, [.. objects, "-I", work]);
        if (binary is null)
        {
            measurement.Fail("CC", (failure ?? "").Split('\n')[0]);
            return (measurement, null);
        }
        binary.Label = kernel.Name + "\t" + Name;
        return (measurement, binary);
    }

    private static readonly Dictionary<string, string[]> s_objects = new(StringComparer.Ordinal);

    /// <summary>The runtime and the JIT compiled once per compiler: the JIT's stencils are 1.3 MB of C.</summary>
    private static string[]? Objects(string compiler, string work, string jit, out string? failure)
    {
        failure = null;
        lock (s_objects)
        {
            if (s_objects.TryGetValue(compiler, out string[]? known))
                return known;
            IReadOnlyList<string> sources = FletCHybridPlan.Sources(work, jit);
            List<string> objects = [];
            foreach (string source in sources)
            {
                string objectFile = Path.Combine(work, Path.GetFileNameWithoutExtension(source) + ".o");
                (int exitCode, _, string error) = NativeCRunner.Execute(compiler,
                    ["-std=c11", "-O2", "-I", work, "-c", source, "-o", objectFile], work);
                if (exitCode != 0)
                {
                    failure = error.Split('\n')[0];
                    return null;
                }
                objects.Add(objectFile);
            }
            s_objects[compiler] = [.. objects];
            return s_objects[compiler];
        }
    }
}
