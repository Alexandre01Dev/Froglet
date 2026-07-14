namespace Froglet.Compilation.Il;

/// <summary>Describes whether a complete Froglet module could be compiled to one IL artifact.</summary>
public sealed record FletIlModuleCompilationResult(
    FletIlCompiledModule? Module,
    string? FailureReason)
{
    public bool IsSuccess => Module is not null;

    internal static FletIlModuleCompilationResult Success(FletIlCompiledModule module) =>
        new(module, null);

    internal static FletIlModuleCompilationResult Unsupported(string reason) =>
        new(null, reason);
}
