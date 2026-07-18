namespace Froglet.Compilation.Il;

/// <summary>Describes whether a complete Froglet module could be compiled to one IL artifact.</summary>
public sealed record FletIlModuleCompilationResult(
    FletIlCompiledModule? Module,
    FletIlFallbackReason? Reason)
{
    public bool IsSuccess => Module is not null;

    /// <summary>The formatted fallback reason, including its stable code id, or null on success.</summary>
    public string? FailureReason => Reason?.ToString();

    internal static FletIlModuleCompilationResult Success(FletIlCompiledModule module) =>
        new(module, null);

    internal static FletIlModuleCompilationResult Unsupported(FletIlFallbackReason reason) =>
        new(null, reason);
}
