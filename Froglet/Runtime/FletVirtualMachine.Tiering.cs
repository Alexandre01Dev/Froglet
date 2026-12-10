namespace Froglet.Runtime;

/// <summary>
/// Where tiered loading (Docs/froglet/tiered-loading.md) takes a call away from the virtual machine: each function
/// it watches is asked at the call boundary whether compiled code should run it instead.
/// </summary>
/// <remarks>
/// The virtual machine calls it on its own thread, once per call of a watched function, after the arguments were
/// checked against the parameters' contracts. Implementations count the call and, once a compiled version is
/// published, run it.
/// </remarks>
internal interface IFletCallRedirect
{
    /// <summary>
    /// Whether calls of <paramref name="functionId"/> must be offered to <see cref="TryInvoke"/>. Asked when the
    /// redirect is attached, never again: the answer must not change.
    /// </summary>
    bool Watches(int functionId);

    /// <summary>
    /// Runs <paramref name="functionId"/> with <paramref name="arguments"/> in compiled code, or counts the call and
    /// declines. False leaves the call to the virtual machine, exactly as if no redirect existed — which is also what
    /// happens when the compiled code fails in any way, so the virtual machine's own error is what the program sees.
    /// </summary>
    /// <param name="functionId">The callee.</param>
    /// <param name="arguments">The checked arguments, borrowed for the duration of the call.</param>
    /// <param name="instructionsLeft">What is left of the execution's instruction budget.</param>
    /// <param name="result">The return value (null for a Void function) when the call was taken.</param>
    /// <param name="instructionsSpent">What the compiled code charged against the budget when the call was taken.</param>
    bool TryInvoke(
        int functionId,
        ReadOnlySpan<FletValue> arguments,
        long instructionsLeft,
        out FletValue result,
        out long instructionsSpent);
}

public sealed partial class FletVirtualMachine
{
    private IFletCallRedirect? _callRedirect;

    /// <summary>
    /// Attaches tiered loading's call redirect. The fast path is rebuilt so the functions it watches are entered
    /// through <see cref="EnterFunction"/>, where the redirect is asked; everything else runs as before.
    /// </summary>
    internal void AttachCallRedirect(IFletCallRedirect redirect)
    {
        ArgumentNullException.ThrowIfNull(redirect);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("A call redirect cannot be attached while the Froglet VM is executing.");
        if (_callRedirect is not null)
            throw new InvalidOperationException("The Froglet VM already has a call redirect.");

        _callRedirect = redirect;
        bool fast = _fastPathEnabled;
        InitializeFastPath();
        _fastPathEnabled = fast;
    }

    /// <summary>
    /// The redirect's half of <see cref="EnterFunction"/>: when compiled code takes the call, its arguments leave
    /// the stack, its result is pushed, the budget is charged, and execution resumes after the call instruction.
    /// </summary>
    /// <remarks>
    /// Only calls made by bytecode are offered (a host's entry call has no instruction to resume after; the tiered
    /// module offers those itself), never a call through a function value (its closure may carry cells), and never
    /// under a debugger, whose breakpoints and steps are in the bytecode.
    /// </remarks>
    private bool TryRedirectCall(
        int functionId,
        int basePointer,
        int argumentCount,
        int returnInstructionPointer,
        FletClosure? closure,
        out int entryPoint)
    {
        entryPoint = 0;
        if (returnInstructionPointer < 0 || closure is not null || _debugger is not null || _valueTrace is not null ||
            _activeAllocationBudget > 0)
            return false;

        long instructionsLeft = Math.Max(0, _activeInstructionBudget - _executedInstructionCount);
        if (!_callRedirect!.TryInvoke(
                functionId,
                new ReadOnlySpan<FletValue>(_stack, basePointer, argumentCount),
                instructionsLeft,
                out FletValue result,
                out long instructionsSpent))
        {
            return false;
        }

        Array.Clear(_stack, basePointer, _stackPointer - basePointer);
        _stackPointer = basePointer;
        Push(result);
        _executedInstructionCount += instructionsSpent;
        entryPoint = returnInstructionPointer + 1;
        return true;
    }
}
