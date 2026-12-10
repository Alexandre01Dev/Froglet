namespace Froglet.Runtime;

public sealed class FletExecutionOptions
{
    public const long DefaultInstructionBudget = 1_000_000;

    public static FletExecutionOptions Default { get; } = new();

    public long InstructionBudget { get; init; } = DefaultInstructionBudget;

    /// <summary>
    /// The most bytes the run may allocate on its thread (the virtual machine's own work included), or 0 for no bound:
    /// past it the run fails with FLET5002. Checked before every instruction, so the fast path, and calls redirected to
    /// compiled code, are left out of a run that sets it; one instruction may still allocate what it asks for (a
    /// String twice as long as the longest so far, at most, for a concatenation).
    /// </summary>
    public long AllocationBudget { get; init; }
}
