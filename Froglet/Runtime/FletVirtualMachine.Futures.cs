using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Runtime;

// Futures on the virtual machine: the four future opcodes, the scheduler continuations are posted to, and the
// drain that runs them when this VM owns that scheduler.
public sealed partial class FletVirtualMachine
{
    private readonly List<FletFuture> _failedFutures = [];
    private readonly List<FletRuntimeError> _continuationFailures = [];
    private IFletScheduler? _scheduler;
    private FletQueueScheduler? _ownedScheduler;
    private long _nextFutureIdentity = 1;
    private long _continuationBudget = -1;
    private long _continuationInstructions;

    /// <summary>
    /// Where this virtual machine posts the continuations of its futures. Without a scheduler from the host it owns a
    /// queue of its own, created on first use, and runs it to the end before <see cref="Execute"/> returns.
    /// </summary>
    public IFletScheduler Scheduler => _scheduler ??= _ownedScheduler = new FletQueueScheduler();

    /// <summary>
    /// Runs the module's top-level code, then, when this VM owns its scheduler, every continuation that code queued
    /// and every continuation those queue in turn, until none is left. The instruction budget covers the whole run.
    /// </summary>
    /// <remarks>
    /// A continuation that fails, or a future that fails while nothing ever observed it, makes the run fail with
    /// that error: an asynchronous failure is reported where a synchronous one would be, not dropped.
    /// </remarks>
    public FletExecutionResult Execute(FletExecutionOptions? options = null)
    {
        FletExecutionResult result = ExecuteModuleBody(options);
        return result.IsSuccess ? RunOwnedContinuations(result, ValidateOptions(options)) : result;
    }

    /// <summary>Registers <paramref name="callback"/> to receive the result of <paramref name="future"/>.</summary>
    /// <remarks>
    /// The callback is always posted to the future's scheduler, including when the future has already completed,
    /// so a program sees one ordering whether or not a value happened to be ready.
    /// </remarks>
    internal void AttachContinuation(FletFuture future, FletValue callback) =>
        future.OnCompleted(result => RunContinuation(callback, result));

    private FletExecutionResult RunOwnedContinuations(FletExecutionResult result, FletExecutionOptions options)
    {
        if (_ownedScheduler is null || _continuationBudget >= 0)
            return result;

        _continuationBudget = Math.Max(0, options.InstructionBudget - result.ExecutedInstructionCount);
        _continuationInstructions = 0;
        try
        {
            while (_ownedScheduler.PendingCount > 0)
                _ownedScheduler.RunPending();
        }
        finally
        {
            _continuationBudget = -1;
        }

        long executed = result.ExecutedInstructionCount + _continuationInstructions;
        if (_continuationFailures.Count > 0)
        {
            FletRuntimeError failure = _continuationFailures[0];
            _continuationFailures.Clear();
            _failedFutures.Clear();
            return FletExecutionResult.Failure(failure, executed);
        }

        FletRuntimeError? unobserved = TakeUnobservedFailure();
        return unobserved is null
            ? result with { ExecutedInstructionCount = executed }
            : FletExecutionResult.Failure(unobserved, executed);
    }

    private void RunContinuation(FletValue callback, FletValue result)
    {
        FletExecutionOptions? options = null;
        if (_continuationBudget >= 0)
        {
            long remaining = _continuationBudget - _continuationInstructions;
            if (remaining <= 0)
            {
                _continuationFailures.Add(Error(
                    "FLET5001",
                    $"Instruction budget of {_continuationBudget} was exceeded by asynchronous continuations."));
                return;
            }

            options = new FletExecutionOptions { InstructionBudget = remaining };
        }

        ReadOnlySpan<FletValue> arguments = [result];
        FletExecutionResult outcome = InvokeFunctionValue(callback, arguments, options);
        _continuationInstructions += outcome.ExecutedInstructionCount;
        if (!outcome.IsSuccess && outcome.Error is not null)
            _continuationFailures.Add(outcome.Error);
    }

    // The first future this VM failed that nothing ever observed, reported as the failure it carries.
    private FletRuntimeError? TakeUnobservedFailure()
    {
        FletRuntimeError? first = null;
        foreach (FletFuture future in _failedFutures)
        {
            if (future.WasObserved || !future.TryGetResult(out FletValue result))
                continue;
            FletValue payload = result.Kind == FletValueKind.Enum && result.AsEnum().Payload.Count == 1
                ? result.AsEnum().Payload[0]
                : result;
            FletRuntimeError cause = CreateThrownError(payload, new TextSpan(0, 0)).RuntimeError;
            first = new FletRuntimeError(
                "FLET2032",
                $"A Future failed and nothing awaited it: {cause.Code}: {cause.Message}",
                cause.FilePath,
                cause.Span,
                cause.Position);
            break;
        }

        _failedFutures.Clear();
        return first;
    }

    private FletFuture NewFuture() => new(Scheduler, _nextFutureIdentity++);

    private void CompleteFuture(FletFuture future, FletValue result)
    {
        future.Complete(result);
        if (result.Kind == FletValueKind.Enum && result.AsEnum().VariantName == "Err")
            _failedFutures.Add(future);
    }

    private static FletValue MakeResult(bool isError, FletValue payload) =>
        FletValue.FromEnumValue(new FletEnumValue(FletTypeFacts.Result, isError ? "Err" : "Ok", [payload]));

    private FletRuntimeError? ExecuteFutureInstruction(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.CreateFuture:
                Push(FletValue.FromFuture(NewFuture()));
                return null;

            case OpCode.CompletedFuture:
            {
                FletValue payload = Pop();
                bool isError = instruction.Operand == 1;
                if (isError && !FletTypeFacts.IsValueAssignableTo(payload, FletTypeFacts.Error))
                {
                    return Error("FLET2033",
                        $"Future.failed needs an Error, but received {FletTypeFacts.GetTypeName(payload)}.",
                        instruction.Span);
                }

                FletFuture future = NewFuture();
                CompleteFuture(future, MakeResult(isError, payload));
                Push(FletValue.FromFuture(future));
                return null;
            }

            case OpCode.CompleteFuture:
            {
                FletValue result = Pop();
                FletValue target = Pop();
                if (target.Kind != FletValueKind.Future)
                    return Error("FLET9040", "COMPLETE_FUTURE expects a Future.", instruction.Span);
                FletFuture future = target.AsFuture();
                if (future.IsCompleted)
                {
                    return Error("FLET2031",
                        "This Future is already complete; its completer can complete it only once.",
                        instruction.Span);
                }

                if (result.Kind != FletValueKind.Enum || result.AsEnum().EnumName != FletTypeFacts.Result ||
                    result.AsEnum().Payload.Count != 1)
                {
                    return Error("FLET2033",
                        $"A Future is completed with a Result, but received {FletTypeFacts.GetTypeName(result)}.",
                        instruction.Span);
                }

                CompleteFuture(future, result);
                return null;
            }

            case OpCode.FutureThen:
            {
                FletValue callback = Pop();
                FletValue target = Pop();
                if (target.Kind != FletValueKind.Future)
                {
                    return Error("FLET2033",
                        $"await and then need a Future, but found {FletTypeFacts.GetTypeName(target)}.",
                        instruction.Span);
                }

                if (callback.Kind != FletValueKind.Function || !ReferenceEquals(callback.AsClosure().Owner, this))
                {
                    return Error("FLET2028", "The continuation is not a function belonging to this runtime.",
                        instruction.Span);
                }

                AttachContinuation(target.AsFuture(), callback);
                return null;
            }

            default:
                return Error("FLET9004", $"Unknown future opcode '{instruction.OpCode}'.", instruction.Span);
        }
    }
}
