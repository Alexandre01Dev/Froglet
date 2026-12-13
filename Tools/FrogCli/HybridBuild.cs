using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;

namespace Froglet.Cli;

/// <summary>
/// What <c>frog run --native --hybrid</c> adds to a native build (Docs/froglet/hybrid.md): the module's JIT program,
/// which FletVm writes (<see cref="FletCHybridPlan.Export"/>), the hybrid runtime (Froglet/Native/froglet-hybrid.c)
/// and FletVm's JIT (Tools/FletVm/Host/native/fletvm_jit.c).
/// </summary>
/// <remarks>
/// <c>FROGLET_HYBRID_FLETVM</c> names the FletVm binary (<c>frog run --native Tools/FletVm/main.flet</c> builds one).
/// <c>FROGLET_HYBRID_JIT_DIR</c> names the folder of fletvm_jit.c; by default it is found from frog's own checkout.
/// <c>--hybrid-profile &lt;file&gt;</c> reads the profile of an earlier run (FROGLET_HYBRID_PROFILE): the functions
/// that stayed native there are not hooked.
/// </remarks>
internal static class HybridBuild
{
    /// <summary>The JIT program of <paramref name="module"/>, or why there is none.</summary>
    public static FletCHybridPlan? Prepare(BytecodeModule module, FletHost host, string? profilePath, out string? error)
    {
        error = null;
        string? fletvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETVM");
        if (string.IsNullOrEmpty(fletvm))
        {
            error = "FROGLET_HYBRID_FLETVM must name a FletVm binary (frog run --native Tools/FletVm/main.flet builds one).";
            return null;
        }
        try
        {
            FletCHybridPlan plan = FletCHybridPlan.Export(module, host, fletvm);
            if (profilePath is not null)
                plan = plan with { StayNative = FletCHybridPlan.NativeInProfile(File.ReadAllText(profilePath)) };
            return plan;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// <paramref name="plan"/> with FletLlvm's IR of the module's functions, for the optional LLVM tier, or null and why.
    /// <c>FROGLET_HYBRID_FLETLLVM</c> names the FletLlvm binary (<c>frog run --native Tools/FletLlvm/main.flet</c>).
    /// </summary>
    public static FletCHybridPlan? PrepareLlvm(FletCHybridPlan plan, BytecodeModule module, FletHost host, out string? error)
    {
        error = null;
        string? fletllvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETLLVM");
        if (string.IsNullOrEmpty(fletllvm))
        {
            error = "FROGLET_HYBRID_FLETLLVM must name a FletLlvm binary (frog run --native Tools/FletLlvm/main.flet builds one).";
            return null;
        }
        try
        {
            return plan with { LlvmIr = FletCHybridPlan.ExportLlvm(module, host, fletllvm) };
        }
        catch (InvalidOperationException exception)
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// <paramref name="plan"/> with FletLlvm's library mode of <paramref name="module"/> (the functions it compiles
    /// are built from its IR), the module written under <paramref name="work"/> by its hash, or null and why.
    /// </summary>
    public static FletCHybridPlan? PrepareLlvmLibrary(FletCHybridPlan plan, BytecodeModule module, FletHost host, string work,
        out string? libraryPath, out string? error)
    {
        error = null;
        libraryPath = null;
        string? fletllvm = Environment.GetEnvironmentVariable("FROGLET_HYBRID_FLETLLVM");
        if (string.IsNullOrEmpty(fletllvm))
        {
            error = "FROGLET_HYBRID_FLETLLVM must name a FletLlvm binary (frog run --native Tools/FletLlvm/main.flet builds one).";
            return null;
        }
        try
        {
            (string library, IReadOnlyDictionary<int, string> symbols) = FletCHybridPlan.ExportLlvmLibrary(module, host, fletllvm);
            Directory.CreateDirectory(work);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(library)))[..24];
            libraryPath = Path.Combine(work, $"fletllvm-{hash.ToLowerInvariant()}.ll");
            if (!File.Exists(libraryPath))
                File.WriteAllText(libraryPath, library);
            return plan with { LlvmAot = symbols, LlvmLibrary = library };
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>The folder of fletvm_jit.c and its stencils, or null.</summary>
    public static string? JitDirectory() => FletCHybridPlan.JitDirectory(AppContext.BaseDirectory);

    /// <summary>The extra C units of a hybrid build: the runtime, written into <paramref name="work"/>, and the JIT.</summary>
    public static IReadOnlyList<string> Sources(string work, string jitDirectory, bool llvm = false) =>
        FletCHybridPlan.Sources(work, jitDirectory, llvm);
}
