namespace Froglet.ProjectSystem;

/// <summary>
/// Hybrid mode of a project's native programs, from <c>hybrid = off|on|llvm</c> in <c>project.pad</c>
/// (Docs/MANIFEST.md, Docs/froglet/hybrid.md). <c>frog run --native</c> reads it; <c>--hybrid</c> and <c>--llvm-jit</c>
/// turn it on for one build whatever the line says.
/// </summary>
public enum FletNativeHybrid
{
    /// <summary>The default: the program is compiled ahead of time and nothing else.</summary>
    Off,

    /// <summary>Hybrid mode: hot functions may be swapped for copy-and-patch JIT code measured faster.</summary>
    On,

    /// <summary>Hybrid mode with the optional LLVM tier: LLVM also recompiles hot functions in the background.</summary>
    Llvm
}
