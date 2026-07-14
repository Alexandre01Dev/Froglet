using System.Runtime.CompilerServices;

namespace Froglet.Compilation.Il;

/// <summary>Tracks one invocation's generated IL instruction budget.</summary>
public sealed class FletIlInstructionBudget(long limit)
{
    private long _executedInstructions;

    /// <summary>Gets the configured instruction limit.</summary>
    public long Limit { get; } = limit > 0
        ? limit
        : throw new ArgumentOutOfRangeException(nameof(limit));

    /// <summary>Gets the instructions consumed by the current or most recent invocation.</summary>
    public long ExecutedInstructions => _executedInstructions;

    /// <summary>Starts a new root invocation with an empty counter.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Reset()
    {
        _executedInstructions = 0;
    }

    /// <summary>Consumes a positive batch of Froglet bytecode instructions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Consume(int instructionCount)
    {
        if (instructionCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(instructionCount));
        if (_executedInstructions > Limit - instructionCount)
            throw new FletIlInstructionBudgetExceededException(Limit, _executedInstructions);
        _executedInstructions += instructionCount;
    }
}

/// <summary>Indicates that generated IL exceeded its configured Froglet instruction budget.</summary>
public sealed class FletIlInstructionBudgetExceededException : Exception
{
    internal FletIlInstructionBudgetExceededException(long limit, long executedInstructions)
        : base($"FLET5001: Instruction budget of {limit} was exceeded.")
    {
        Limit = limit;
        ExecutedInstructions = executedInstructions;
    }

    /// <summary>Gets the configured instruction limit.</summary>
    public long Limit { get; }

    /// <summary>Gets the number of instructions accepted before the rejected batch.</summary>
    public long ExecutedInstructions { get; }
}
