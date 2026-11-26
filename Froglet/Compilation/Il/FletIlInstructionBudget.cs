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

    // The limit root invocations run under now: the configured one, or a lower one a host set for an event of its own
    // (FletIlCompiledModule.SetInstructionLimit), as the virtual machine takes a budget per execution.
    private long _activeLimit = limit;

    /// <summary>Gets the limit invocations run under now: <see cref="Limit"/>, or the lower one a host set.</summary>
    public long ActiveLimit => _activeLimit;

    /// <summary>Gets the instructions consumed by the current or most recent invocation.</summary>
    public long ExecutedInstructions => _executedInstructions;

    /// <summary>
    /// Runs the next root invocations under <paramref name="limit"/> instructions, at most <see cref="Limit"/>: the
    /// generated checks compare with it, the code is not compiled again.
    /// </summary>
    internal void SetActiveLimit(long limit)
    {
        if (limit <= 0 || limit > Limit)
            throw new ArgumentOutOfRangeException(nameof(limit), limit, $"The limit must be between 1 and {Limit}.");
        _activeLimit = limit;
    }

    /// <summary>Starts a new root invocation with an empty counter.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Reset()
    {
        // Inside an event's group the handlers share one count (see BeginGroup).
        if (_groupDepth == 0)
            _executedInstructions = 0;
    }

    private int _groupDepth;

    /// <summary>
    /// Starts one count for several root invocations: the handlers of one event, which share the event's budget as on
    /// the virtual machine (one execution for the whole event), where each entry would otherwise start its own and N
    /// handlers run N budgets. Ended by <see cref="EndGroup"/>.
    /// </summary>
    internal void BeginGroup()
    {
        if (_groupDepth == 0)
            _executedInstructions = 0;
        _groupDepth++;
    }

    internal void EndGroup()
    {
        if (_groupDepth > 0)
            _groupDepth--;
    }

    /// <summary>Consumes a positive batch of Froglet bytecode instructions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Consume(int instructionCount)
    {
        if (instructionCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(instructionCount));
        if (_executedInstructions > _activeLimit - instructionCount)
            throw new FletIlInstructionBudgetExceededException(_activeLimit, _executedInstructions);
        _executedInstructions += instructionCount;
    }

    /// <summary>
    /// Refuses a call when the thread's stack is nearly spent: generated code with a budget checks it at each function's
    /// entry. Its calls nest on the .NET stack, where the virtual machine's live in a growing array, and the budget
    /// alone would let a runaway recursion reach a stack overflow, which ends the process (the Studio with its game).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnsureCallDepth()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new FletIlCallDepthExceededException();
    }
}

/// <summary>Indicates that generated IL nested its calls until the thread's stack was nearly spent.</summary>
public sealed class FletIlCallDepthExceededException : Exception
{
    internal FletIlCallDepthExceededException()
        : base("FLET5002: The call stack is too deep: a function calls itself without end, or nests too many calls.")
    {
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
