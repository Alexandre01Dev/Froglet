namespace Froglet.Runtime;

public readonly record struct FletExecutionResult(
    FletValue Value,
    FletRuntimeError? Error,
    long ExecutedInstructionCount)
{
    public bool IsSuccess => Error is null;

    public static FletExecutionResult Success(FletValue value, long executedInstructionCount = 0) =>
        new(value, null, executedInstructionCount);

    public static FletExecutionResult Failure(FletRuntimeError error, long executedInstructionCount = 0) =>
        new(FletValue.Null, error, executedInstructionCount);
}
