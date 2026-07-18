namespace Froglet.Compilation.Il;

/// <summary>Describes whether a Froglet function could be compiled to typed .NET IL.</summary>
public sealed record FletIlCompilationResult(
    FletIlCompiledFunction? Function,
    FletIlFallbackReason? Reason)
{
    public bool IsSuccess => Function is not null;

    /// <summary>The formatted fallback reason, including its stable code id, or null on success.</summary>
    public string? FailureReason => Reason?.ToString();

    internal static FletIlCompilationResult Success(FletIlCompiledFunction function) =>
        new(function, null);

    internal static FletIlCompilationResult Unsupported(FletIlFallbackReason reason) =>
        new(null, reason);
}
