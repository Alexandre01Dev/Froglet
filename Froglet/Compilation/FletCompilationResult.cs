using Froglet.Bytecode;
using Froglet.Diagnostics;

namespace Froglet.Compilation;

public sealed class FletCompilationResult
{
    internal FletCompilationResult(BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics)
    {
        Module = module;
        Diagnostics = diagnostics;
    }

    public BytecodeModule? Module { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public bool IsSuccess => Module is not null && Diagnostics.Count == 0;
}
