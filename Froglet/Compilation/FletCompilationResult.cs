using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Hosting;

namespace Froglet.Compilation;

public sealed class FletCompilationResult
{
    internal FletCompilationResult(
        BytecodeModule? module,
        IReadOnlyList<Diagnostic> diagnostics,
        FletFeatureRegistry? features = null)
    {
        Module = module;
        Diagnostics = diagnostics;
        Features = features ?? FletFeatureRegistry.Empty;
    }

    public BytecodeModule? Module { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public FletFeatureRegistry Features { get; }

    public bool IsSuccess => Module is not null && Diagnostics.Count == 0;
}
