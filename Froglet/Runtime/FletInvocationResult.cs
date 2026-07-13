namespace Froglet.Runtime;

public readonly record struct FletInvocationResult<T>(
    T Value,
    FletRuntimeError? Error,
    long ExecutedInstructionCount)
{
    public bool IsSuccess => Error is null;

    public static FletInvocationResult<T> Success(T value, long executedInstructionCount) =>
        new(value, null, executedInstructionCount);

    public static FletInvocationResult<T> Failure(FletRuntimeError error, long executedInstructionCount) =>
        new(default!, error, executedInstructionCount);
}
