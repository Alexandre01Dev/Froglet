using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Debugging;

namespace Froglet.Runtime;

// The debugger's view of the machine. Nothing here runs unless a debugger is attached: the dispatch loop reaches
// OnInstructionTrap only through the comparison it already made for the instruction budget.
public sealed partial class FletVirtualMachine
{
    private FletDebugger? _debugger;

    // The dispatch loop compares the executed count against this one field per instruction: its only debugger
    // check point. Without a debugger it is the instruction budget, so the loop pays exactly the comparison it
    // always paid; with one attached it is zero, so every instruction takes the trap (OnInstructionTrap), which
    // checks the budget and then the debugger.
    private long _instructionTrap;
    // FletExecutionOptions.AllocationBudget (0: none), and the thread's allocated bytes when the run began.
    private long _activeAllocationBudget;
    private long _allocatedAtStart;

    /// <summary>The debugger attached to this machine, if any.</summary>
    public FletDebugger? Debugger => _debugger;

    /// <summary>
    /// Attaches a debugger. Every instruction then passes through it, which is what makes breakpoints, stepping
    /// and pausing possible; detached, the machine runs exactly as fast as without one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The machine is executing, or another debugger is attached.</exception>
    public void AttachDebugger(FletDebugger debugger)
    {
        ArgumentNullException.ThrowIfNull(debugger);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("A debugger cannot be attached while the Froglet VM is executing.");
        if (_debugger is not null && !ReferenceEquals(_debugger, debugger))
            throw new InvalidOperationException("Another debugger is already attached to this Froglet VM.");
        if (!ReferenceEquals(debugger.Module, _module))
            throw new ArgumentException("The debugger was created for another module.", nameof(debugger));

        _debugger = debugger;
        debugger.Attach(this);
    }

    /// <summary>Detaches the debugger; the next execution runs at full speed.</summary>
    public void DetachDebugger()
    {
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("A debugger cannot be detached while the Froglet VM is executing.");
        _debugger?.Detach(this);
        _debugger = null;
    }

    // Called by BeginExecution once the budget is set.
    private void ArmInstructionTrap()
    {
        // A debugger, or an allocation budget, sees every instruction: the trap fires each time.
        _instructionTrap = _debugger is null && _activeAllocationBudget == 0 ? _activeInstructionBudget : 0;
        _debugger?.OnExecutionStarted();
    }

    // Kept out of line so the dispatch loop stays as small as it was: the hot path only compares and branches.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private FletExecutionResult? OnInstructionTrap(int instructionPointer, Instruction instruction, long executedCount)
    {
        if (executedCount >= _activeInstructionBudget)
        {
            Text.TextSpan span = instruction.Span;
            FletRuntimeError budgetError = Error(
                "FLET5001",
                $"Instruction budget of {_activeInstructionBudget} was exceeded.",
                span);
            _debugger?.OnError(budgetError, instructionPointer, isCaught: false);
            return FletExecutionResult.Failure(budgetError, executedCount);
        }

        if (_activeAllocationBudget > 0 &&
            GC.GetAllocatedBytesForCurrentThread() - _allocatedAtStart > _activeAllocationBudget)
        {
            FletRuntimeError memoryError = Error(
                "FLET5002",
                $"Allocation budget of {_activeAllocationBudget} bytes was exceeded.",
                instruction.Span);
            _debugger?.OnError(memoryError, instructionPointer, isCaught: false);
            return FletExecutionResult.Failure(memoryError, executedCount);
        }

        _debugger?.OnInstruction(instructionPointer, _callFramePointer);
        return null;
    }

    private void NotifyDebuggerOfError(FletRuntimeError error, int instructionPointer) =>
        NotifyDebuggerOfError(new FletThrownError(FletValue.FromError(error), error), instructionPointer);

    private void NotifyDebuggerOfError(FletThrownError error, int instructionPointer) =>
        _debugger?.OnError(error.RuntimeError, instructionPointer, HasMatchingHandler(error.Value), error.Value);

    // TryHandleThrownError pops handlers as it searches; the debugger must know the answer before that happens,
    // while every frame is still there to inspect.
    private bool HasMatchingHandler(FletValue error)
    {
        for (int index = _exceptionHandlers.Count - 1; index >= 0; index--)
        {
            if (FletTypeFacts.IsValueAssignableTo(error, _exceptionHandlers[index].CatchTypeName))
                return true;
        }

        return false;
    }

    internal BytecodeModule DebugModule => _module;

    internal int DebugCallDepth => _callFramePointer;

    internal FletDebugFrameState GetDebugFrame(int frameIndex)
    {
        CallFrame frame = _callFrames[frameIndex];
        return new FletDebugFrameState(frame.FunctionId, frame.ReturnInstructionPointer, frame.LocalCount);
    }

    internal FletValue ReadDebugLocal(int frameIndex, int slot)
    {
        CallFrame frame = _callFrames[frameIndex];
        if ((uint)slot >= (uint)frame.LocalCount)
            return FletValue.Null;
        return frame.LocalCells?[slot]?.Value ?? _stack[frame.BasePointer + slot];
    }

    private FletValueTrace? _valueTrace;
    private bool[]? _valueTraceAt;

    /// <summary>The trace of values attached to this machine, if any.</summary>
    public FletValueTrace? ValueTrace => _valueTrace;

    /// <summary>
    /// Attaches a trace of values (<see cref="FletValueTrace.Start"/> does it). Only the instructions it watches leave
    /// the fast path, and only the reference loop asks it anything, so the program runs nearly as fast as without it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The machine is executing, or another trace is attached.</exception>
    public void AttachValueTrace(FletValueTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("A trace cannot be attached while the Froglet VM is executing.");
        if (_valueTrace is not null && !ReferenceEquals(_valueTrace, trace))
            throw new InvalidOperationException("Another trace is already attached to this Froglet VM.");
        if (!ReferenceEquals(trace.Module, _module))
            throw new ArgumentException("The trace was created for another module.", nameof(trace));

        _valueTrace = trace;
        _valueTraceAt = trace.Watched;
        trace.Attach(this);
        // The fast path is rebuilt with the watched instructions left to the reference loop, which reports them.
        bool fast = _fastPathEnabled;
        InitializeFastPath();
        _fastPathEnabled = fast;
    }

    /// <summary>Whether the fast path must leave this instruction to the reference loop for the trace.</summary>
    private bool IsTraced(int instruction) => _valueTraceAt is { } watched && (uint)instruction < (uint)watched.Length && watched[instruction];

    /// <summary>The value on top of the operand stack, before the current instruction runs (a trace of values).</summary>
    internal FletValue PeekDebugStack() => _stackPointer > 0 ? _stack[_stackPointer - 1] : FletValue.Null;

    internal bool TryReadDebugUpvalue(int frameIndex, int index, out FletValue value)
    {
        CallFrame frame = _callFrames[frameIndex];
        if (frame.Upvalues is { } upvalues && (uint)index < (uint)upvalues.Length)
        {
            value = upvalues[index].Value;
            return true;
        }

        value = FletValue.Null;
        return false;
    }

    internal int DebugUpvalueCount(int frameIndex) => _callFrames[frameIndex].Upvalues?.Length ?? 0;

    internal FletValue ReadDebugGlobal(int slot) =>
        (uint)slot < (uint)_globals.Length ? LoadGlobal(slot) : FletValue.Null;

    /// <summary>
    /// Reads what a <c>ref</c> value points to, for the debugger, without running any code: a local, a global, an
    /// object or struct field, or an external cell. A native property or an indexer could run host or user code, so
    /// they are refused (false).
    /// </summary>
    internal bool TryReadDebugReference(FletValue reference, out FletValue value)
    {
        value = FletValue.Null;
        if (reference.Kind != FletValueKind.Reference)
            return false;
        switch (reference.ReferenceKind)
        {
            case FletReferenceKind.Local:
                if ((uint)reference.ReferenceSlot >= (uint)_stackPointer)
                    return false;
                value = _stack[reference.ReferenceSlot];
                return true;
            case FletReferenceKind.Global:
                if ((uint)reference.ReferenceSlot >= (uint)_globals.Length)
                    return false;
                value = LoadGlobal(reference.ReferenceSlot);
                return true;
            case FletReferenceKind.ObjectField:
                FletObject target = reference.ReferenceObject;
                if ((uint)reference.ReferenceSlot >= (uint)target.ClassDefinition.Fields.Count)
                    return false;
                value = target.GetField(reference.ReferenceSlot);
                return true;
            case FletReferenceKind.External:
                value = reference.ReferenceCell.Value;
                return true;
            default:
                return false;
        }
    }

    internal static void AbortForDebugger() => throw new FletDebugTerminatedException();
}

/// <summary>What the debugger reads of a call frame.</summary>
internal readonly record struct FletDebugFrameState(int FunctionId, int ReturnInstructionPointer, int LocalCount);
