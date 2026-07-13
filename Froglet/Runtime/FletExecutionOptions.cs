namespace Froglet.Runtime;

public sealed class FletExecutionOptions
{
    public const long DefaultInstructionBudget = 1_000_000;

    public static FletExecutionOptions Default { get; } = new();

    public long InstructionBudget { get; init; } = DefaultInstructionBudget;
}
