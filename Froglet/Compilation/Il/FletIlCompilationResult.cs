namespace Froglet.Compilation.Il;

/// <summary>Describes whether a Froglet function could be compiled to typed .NET IL.</summary>
public sealed record FletIlCompilationResult(
    FletIlCompiledFunction? Function,
    string? FailureReason)
{
    public bool IsSuccess => Function is not null;

    internal static FletIlCompilationResult Success(FletIlCompiledFunction function) =>
        new(function, null);

    internal static FletIlCompilationResult Unsupported(string reason) =>
        new(null, reason);
}
