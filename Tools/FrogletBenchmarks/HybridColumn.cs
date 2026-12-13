using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;
using FrogletBenchmarks.Suite;

namespace FrogletBenchmarks;

/// <summary>The native columns built through the hybrid emitter (Docs/froglet/hybrid.md).</summary>
internal enum HybridVariant
{
    /// <summary>The C, hooked: hot functions may run on copy-and-patch JIT code measured faster.</summary>
    Hybrid,

    /// <summary>Every function FletLlvm compiles built from its IR, the rest from C (<c>frog run --native --llvm</c>).</summary>
    LlvmAot,

    /// <summary><see cref="LlvmAot"/>, hooked as <see cref="Hybrid"/>: the JIT competes with FletLlvm's code.</summary>
    LlvmHybrid,

    /// <summary>The C, hooked, with the LLVM tier: copy-and-patch and LLVM code each kept only when measured faster.</summary>
    LlvmJit
}

/// <summary>
/// The suite's hybrid columns (Docs/froglet/hybrid.md). FROGLET_BENCH_HYBRID=1 adds the hybrid column: the kernel
/// compiled to C like the native column, plus its JIT program and the hybrid runtime, which swaps a hot function for
/// JIT code only where the code is measured faster. FROGLET_BENCH_LLVM=1 adds the three LLVM columns (LLVM AOT, LLVM
/// hybrid, LLVM JIT). Their figures are read against the native column's, measured in the same rounds.
/// FROGLET_HYBRID_FLETVM names the FletVm binary that writes the JIT program, FROGLET_HYBRID_FLETLLVM the FletLlvm
/// binary; FROGLET_HYBRID_JIT_DIR (or the checkout) the folder of fletvm_jit.c. The LLVM JIT column runs with
/// FROGLET_HYBRID_LLVM_SYNC=1 unless it is set: the LLVM code is compiled when observation ends, so the samples measure
/// the settled program, not how soon a background thread finished.
/// </summary>
internal static class HybridColumn
{
    public const string Name = "Froglet native C hybrid";

    public static bool Enabled => Environment.GetEnvironmentVariable("FROGLET_BENCH_HYBRID") == "1";

    public static bool LlvmEnabled => Environment.GetEnvironmentVariable("FROGLET_BENCH_LLVM") == "1";

    public static string NameOf(HybridVariant variant) => variant switch
    {
        HybridVariant.LlvmAot => "Froglet LLVM AOT",
        HybridVariant.LlvmHybrid => "Froglet LLVM hybrid",
        HybridVariant.LlvmJit => "Froglet LLVM JIT",
        _ => Name
    };

    /// <summary>The variants FROGLET_BENCH_HYBRID and FROGLET_BENCH_LLVM turn on, in column order.</summary>
    public static IEnumerable<HybridVariant> Variants()
    {
        if (Enabled)
            yield return HybridVariant.Hybrid;
        if (LlvmEnabled)
        {
            yield return HybridVariant.LlvmAot;
            yield return HybridVariant.LlvmHybrid;
            yield return HybridVariant.LlvmJit;
        }
    }

    public static (BackendMeasurement Measurement, NativeBinary? Binary) Prepare(SuiteKernel kernel, BytecodeModule module, FletHost host, string? compiler) =>
        Prepare(kernel, module, host, compiler, HybridVariant.Hybrid);

    public static (BackendMeasurement Measurement, NativeBinary? Binary) Prepare(SuiteKernel kernel, BytecodeModule module,
        FletHost host, string? compiler, HybridVariant variant)
    {
        BackendMeasurement measurement = new(NameOf(variant), BackendKind.FrogletNativeC);
        if (compiler is null)
        {
            measurement.MarkUnavailable("No C compiler was found; use --cc PATH or FROGLET_CC.");
            return (measurement, null);
        }
        bool hooked = variant != HybridVariant.LlvmAot;
        bool library = variant is HybridVariant.LlvmAot or HybridVariant.LlvmHybrid;
        bool tier = variant == HybridVariant.LlvmJit;
        string? jit = FletCHybridPlan.JitDirectory(AppContext.BaseDirectory);
        string? fletvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETVM");
        string? fletllvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETLLVM");
        if (hooked && (jit is null || string.IsNullOrEmpty(fletvm)))
        {
            measurement.MarkUnavailable("FROGLET_HYBRID_FLETVM and fletvm_jit.c are needed for the hybrid columns.");
            return (measurement, null);
        }
        if ((library || tier) && string.IsNullOrEmpty(fletllvm))
        {
            measurement.MarkUnavailable("FROGLET_HYBRID_FLETLLVM is needed for the LLVM columns.");
            return (measurement, null);
        }
        string work = Path.Combine(Path.GetTempPath(), "froglet-bench-hybrid");
        Directory.CreateDirectory(work);
        FletCHybridPlan plan;
        List<string> extra = [];
        try
        {
            plan = hooked ? FletCHybridPlan.Export(module, host, fletvm!) : FletCHybridPlan.Empty;
            if (tier)
                plan = plan with { LlvmIr = FletCHybridPlan.ExportLlvm(module, host, fletllvm!) };
            if (library)
            {
                (string text, IReadOnlyDictionary<int, string> symbols) = FletCHybridPlan.ExportLlvmLibrary(module, host, fletllvm!);
                if (symbols.Count == 0)
                {
                    measurement.Refuse("FLETLLVM1001", "FletLlvm compiles none of the kernel's functions: the column would be the native C.");
                    return (measurement, null);
                }
                string ll = Path.Combine(work, $"{kernel.Name}-{variant}.ll");
                File.WriteAllText(ll, text);
                extra.Add(ll);
                plan = plan with { LlvmAot = symbols, LlvmLibrary = text };
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException)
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
        if (hooked)
        {
            string[]? objects = Objects(compiler, work, jit!, tier, out string? objectFailure);
            if (objects is null)
            {
                measurement.Fail("CC", objectFailure ?? "the hybrid runtime did not compile");
                return (measurement, null);
            }
            extra.AddRange(objects);
            if (tier && !OperatingSystem.IsWindows())
                extra.AddRange(["-ldl", "-lpthread"]);
        }
        else
        {
            File.WriteAllText(Path.Combine(work, "froglet-hybrid.h"), FletCCompiler.HybridHeaderSource);
        }
        NativeBinary? binary = NativeBinary.TryBuild(compiler, emitted.Source!, emitted.EntryPointName!, kernel.ResultKind,
            out string? failure, [.. extra, "-I", work, "-Wno-override-module", "-Wno-unused-command-line-argument"]);
        if (binary is null)
        {
            measurement.Fail("CC", (failure ?? "").Split('\n')[0]);
            return (measurement, null);
        }
        binary.Label = kernel.Name + "\t" + NameOf(variant);
        if (tier && Environment.GetEnvironmentVariable("FROGLET_HYBRID_LLVM_SYNC") is null)
            Environment.SetEnvironmentVariable("FROGLET_HYBRID_LLVM_SYNC", "1");
        return (measurement, binary);
    }

    private static readonly Dictionary<string, string[]> s_objects = new(StringComparer.Ordinal);

    /// <summary>The runtime and the JIT compiled once per compiler (and LLVM tier or not): the JIT's stencils are 1.3 MB of C.</summary>
    private static string[]? Objects(string compiler, string work, string jit, bool llvm, out string? failure)
    {
        failure = null;
        lock (s_objects)
        {
            string key = compiler + (llvm ? "\0llvm" : "");
            if (s_objects.TryGetValue(key, out string[]? known))
                return known;
            IReadOnlyList<string> sources = FletCHybridPlan.Sources(work, jit, llvm);
            List<string> objects = [];
            foreach (string source in sources)
            {
                string objectFile = Path.Combine(work, Path.GetFileNameWithoutExtension(source) + (llvm ? "-llvm.o" : ".o"));
                (int exitCode, _, string error) = NativeCRunner.Execute(compiler,
                    ["-std=c11", "-O2", "-I", work, .. llvm ? [FletCHybridPlan.LlvmTierDefine] : Array.Empty<string>(),
                        "-c", source, "-o", objectFile], work);
                if (exitCode != 0)
                {
                    failure = error.Split('\n')[0];
                    return null;
                }
                objects.Add(objectFile);
            }
            s_objects[key] = [.. objects];
            return s_objects[key];
        }
    }
}
