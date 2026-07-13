using Froglet.Runtime;

namespace Froglet.Hosting;

public sealed record FletNativeError(string Code, string Message);

public readonly record struct FletCallResult(FletValue Value, FletNativeError? Error)
{
    public bool IsSuccess => Error is null;

    public static FletCallResult Success(FletValue value) => new(value, null);

    public static FletCallResult Failure(string code, string message) =>
        new(FletValue.Null, new FletNativeError(code, message));
}
