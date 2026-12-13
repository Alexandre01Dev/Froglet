using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime.Workers;
using Froglet.Text;

namespace Froglet.Runtime;

// Workers on the virtual machine (FROGLET_SPEC.md §10.6): spawning one, which starts a thread running a runtime of its
// own over the same compiled module; joining it; the WorkerChannel operations; and waiting, in Settle, for what other
// threads will post. Nothing mutable is shared: a worker's runtime has its own heap, cell pool and statics, and values
// cross only through FletWorkerTransfer.
public sealed partial class FletVirtualMachine : IFletWorkerRuntime
{
    private const int WorkerStackBytes = 16 * 1024 * 1024;

    // Operations another thread will finish and post back: a worker this runtime spawned and that has not ended, a
    // join, a channel send or receive that waits. Read and written on this runtime's thread only.
    private int _pendingExternal;
    private FletWorkerFamily? _workerFamily;
    private List<FletWorker>? _spawnedWorkers;
    private FletWorker? _runningAsWorker;
    private Dictionary<int, int[]>? _workerGlobalSlots;

    IFletObjectRuntime IFletWorkerRuntime.ObjectRuntime => this;

    long IFletWorkerRuntime.NextObjectIdentity() => _nextObjectIdentity++;

    /// <summary>The worker this runtime runs, when it is a worker's runtime.</summary>
    internal FletWorker? RunningAsWorker => _runningAsWorker;

    /// <summary>
    /// Runs <paramref name="action"/> on this runtime's thread, through its scheduler, from any thread: how a worker
    /// that ended, or a channel that received a value, reaches a runtime waiting for it. Wakes a settle loop waiting.
    /// </summary>
    internal void PostFromAnyThread(Action action) => Scheduler.Post(action);

    /// <summary>
    /// <c>Worker.spawn(entry, arguments…, affinity:)</c>: checks what crosses, then starts the worker's thread.
    /// </summary>
    /// <remarks>
    /// Bit <c>i</c> of <c>moveMask</c>: argument <c>i</c> was written <c>move x</c>; of <c>trustedMask</c>: the compiler
    /// proved argument <c>i</c>'s contents shareable.
    /// </remarks>
    internal FletCallResult SpawnWorker(
        FletValue entry,
        FletValue affinityValue,
        long moveMask,
        long trustedMask,
        ReadOnlySpan<FletValue> arguments)
    {
        if (entry.Kind != FletValueKind.Function || !ReferenceEquals(entry.AsClosure().Owner, this))
            return FletCallResult.Failure("FLET2028", "Worker.spawn needs a function of this runtime to run.");
        FletClosure closure = entry.AsClosure();
        FletFunction function = closure.Function;
        if (arguments.Length != function.ParameterCount)
        {
            return FletCallResult.Failure("FLET2029",
                $"The worker's function expects {function.ParameterCount} argument(s), but received {arguments.Length}.");
        }

        if (!TryReadAffinity(affinityValue, out FletWorkerAffinity affinity, out string? affinityProblem) ||
            (affinityProblem = affinity.Validate()) is not null)
        {
            return FletCallResult.Failure("WorkerAffinity", affinityProblem!);
        }

        FletValue[] crossed = new FletValue[arguments.Length];
        for (int index = 0; index < arguments.Length; index++)
        {
            FletValue argument = arguments[index];
            bool moved = index < 63 && (moveMask >> index & 1) != 0;
            bool trusted = index < 63 && (trustedMask >> index & 1) != 0;
            // Trusted without a move: the compiler proved the argument a worker function.
            if (!moved && trusted && argument.Kind == FletValueKind.Function)
            {
                if (!TryPackWorkerFunction(argument, out crossed[index], out string? functionProblem))
                {
                    return FletCallResult.Failure("FLET2046",
                        $"Argument {index + 1} of Worker.spawn is a worker function that cannot cross: {functionProblem}.");
                }
                continue;
            }
            if (moved && !FletWorkerTransfer.IsMovable(argument, trusted, out string? moveProblem))
            {
                return FletCallResult.Failure("FLET2043",
                    $"Argument {index + 1} of Worker.spawn cannot move to a worker: {moveProblem}.");
            }
            if (!moved && !FletWorkerTransfer.IsShareable(argument, out string? shareProblem))
            {
                return FletCallResult.Failure("FLET2040",
                    $"Argument {index + 1} of Worker.spawn is {shareProblem}, which cannot cross to a worker: give it " +
                    "up with 'move', or pass an immutable value (a record, a PersistentList).");
            }
            crossed[index] = argument;
        }

        FletValue[] captures = new FletValue[closure.Cells.Length];
        for (int index = 0; index < captures.Length; index++)
        {
            FletValue captured = closure.Cells[index].Value;
            if (!FletWorkerTransfer.IsShareable(captured, out string? captureProblem))
            {
                return FletCallResult.Failure("FLET2040",
                    $"The function given to Worker.spawn captures {captureProblem}, which cannot cross to a worker.");
            }
            captures[index] = captured;
        }

        // The statics the worker's code can reach, copied when they hold shareable values; the compiler refuses a
        // worker that reaches a mutable one (FLET1983), so what is left out here is never read.
        List<(int Slot, FletValue Value)> statics = [];
        foreach (int slot in WorkerGlobalSlots(closure.FunctionId))
        {
            FletValue value = LoadGlobal(slot);
            if (FletWorkerTransfer.IsShareable(value, out _))
                statics.Add((slot, value));
        }

        FletWorker worker = new(DisplayFunctionName(function), affinity);
        FletWorkerFamily family = _workerFamily ??= CreateWorkerFamily();
        // The worker's queue joins the family now, before its thread runs: until it has, this runtime waiting alone
        // would look like a deadlock.
        FletQueueScheduler workerQueue = new();
        family.Join(workerQueue);
        WorkerStart start = new(
            this,
            worker,
            closure.FunctionId,
            captures,
            crossed,
            statics,
            family,
            workerQueue,
            Math.Max(1, _activeInstructionBudget));
        (_spawnedWorkers ??= []).Add(worker);
        _pendingExternal++;
        try
        {
            affinity.StartThread($"Froglet worker #{worker.Number}", WorkerStackBytes,
                placement => RunWorker(start, placement));
        }
        catch (Exception exception) when (exception is InvalidOperationException or OutOfMemoryException)
        {
            _spawnedWorkers.Remove(worker);
            _pendingExternal--;
            family.Leave(workerQueue);
            return FletCallResult.Failure("WorkerError", $"The worker's thread could not start: {exception.Message}");
        }
        return FletCallResult.Success(FletValue.FromShared(worker));
    }

    /// <summary>
    /// A function the compiler proved a worker function (a <c>worker fun</c> parameter's value), made ready to cross:
    /// its function's identity, its captures and the consts its code reads (<see cref="FletWorkerFunction"/>).
    /// </summary>
    internal bool TryPackWorkerFunction(FletValue value, out FletValue packed, out string? problem)
    {
        packed = value;
        if (value.Kind != FletValueKind.Function || !ReferenceEquals(value.AsClosure().Owner, this))
        {
            problem = value.Kind == FletValueKind.Function
                ? "a function of another runtime"
                : FletWorkerTransfer.Describe(value);
            return false;
        }
        FletClosure closure = value.AsClosure();
        FletValue[] captures = new FletValue[closure.Cells.Length];
        for (int index = 0; index < captures.Length; index++)
        {
            captures[index] = closure.Cells[index].Value;
            if (!FletWorkerTransfer.IsShareable(captures[index], out string? captureProblem))
            {
                problem = $"it captures {captureProblem}";
                return false;
            }
        }
        List<(int Slot, FletValue Value)> statics = [];
        foreach (int slot in WorkerGlobalSlots(closure.FunctionId))
        {
            FletValue global = LoadGlobal(slot);
            if (FletWorkerTransfer.IsShareable(global, out _))
                statics.Add((slot, global));
        }
        packed = FletValue.FromShared(new FletWorkerFunction(_module, closure.FunctionId,
            DisplayFunctionName(closure.Function), captures, [.. statics]));
        problem = null;
        return true;
    }

    /// <summary>
    /// A value that crossed into this runtime, with a worker function made a closure of this runtime: the consts its
    /// code reads installed first when this runtime is a worker (the root has its own), then its captures in fresh
    /// cells. Any other value is returned as it is.
    /// </summary>
    internal FletValue AdoptWorkerFunction(FletValue crossed)
    {
        if (crossed.Kind != FletValueKind.Shared || crossed.AsShared() is not FletWorkerFunction function)
            return crossed;
        if (!ReferenceEquals(function.Module, _module))
            throw new InvalidOperationException("A worker function crossed into a runtime of another program.");
        if (_runningAsWorker is not null)
        {
            foreach ((int slot, FletValue value) in function.Statics)
                StoreGlobal(slot, value);
        }
        FletReferenceCell[] cells = new FletReferenceCell[function.Captures.Length];
        for (int index = 0; index < cells.Length; index++)
            cells[index] = new FletReferenceCell(function.Captures[index]);
        return FletValue.FromClosure(new FletClosure(
            this, function.FunctionId, _module.Functions[function.FunctionId], cells));
    }

    /// <summary>A WorkerChannel made with <c>closeWhenIdle: true</c>, which the family closes once nothing else can happen.</summary>
    internal void RegisterIdleChannel(FletWorkerChannel channel) =>
        (_workerFamily ??= CreateWorkerFamily()).AddIdleChannel(channel);

    /// <summary><c>worker.join()</c>: a Future of what the worker returns, failed with the error it failed with.</summary>
    internal FletValue JoinWorker(FletWorker worker)
    {
        FletFuture future = NewFuture();
        _pendingExternal++;
        worker.Join(new AsyncJoiner(this, worker, future));
        return FletValue.FromFuture(future);
    }

    /// <summary><c>worker.joinBlocking()</c>: blocks this thread until the worker ends.</summary>
    internal FletCallResult JoinWorkerBlocking(FletWorker worker)
    {
        if (ReferenceEquals(worker, _runningAsWorker))
            return FletCallResult.Failure("FLET2045", "A worker cannot join itself: it would wait for its own end.");
        FletWorker.BlockingJoiner joiner = new();
        worker.Join(joiner);
        joiner.Wait();
        return TakeWorkerResult(worker, out FletValue result, out FletRuntimeError? failure)
            ? FletCallResult.Success(result)
            : FletCallResult.Failure(failure!.Code, failure.Message);
    }

    /// <summary><c>channel.send(value)</c>: a Future that completes once the value is in.</summary>
    internal FletCallResult SendToChannel(FletWorkerChannel channel, FletValue value, bool moved, bool trusted)
    {
        if (FletWorkerChannelOperations.CheckCrossing(value, moved, trusted) is { } problem)
            return problem;
        FletFuture future = NewFuture();
        AsyncSender waiter = new(this, future);
        switch (channel.Send(value, waiter))
        {
            case FletWorkerChannel.SendOutcome.Sent:
                CompleteFuture(future, MakeResult(false, FletValue.Null));
                break;
            case FletWorkerChannel.SendOutcome.Waiting:
                _pendingExternal++;
                break;
            default:
                CompleteFuture(future, MakeResult(true, ChannelClosedError("This WorkerChannel is closed.")));
                break;
        }
        return FletCallResult.Success(FletValue.FromFuture(future));
    }

    /// <summary>
    /// <c>channel.receive()</c> (<paramref name="forAwait"/> false) or <c>channel.next()</c>, what <c>for await</c>
    /// reads (true): a Future of the next value.
    /// </summary>
    internal FletValue ReceiveFromChannel(FletWorkerChannel channel, bool forAwait)
    {
        FletFuture future = NewFuture();
        AsyncReceiver waiter = new(this, future, forAwait);
        switch (channel.Receive(waiter, out FletValue crossed))
        {
            case FletWorkerChannel.ReceiveOutcome.Received:
                CompleteFuture(future, waiter.Resolve(crossed, received: true));
                break;
            case FletWorkerChannel.ReceiveOutcome.Waiting:
                _pendingExternal++;
                break;
            default:
                CompleteFuture(future, waiter.Resolve(FletValue.Null, received: false));
                break;
        }
        return FletValue.FromFuture(future);
    }

    // After a public entry point, while no continuation is runnable: wait for the next timer or for what another
    // thread will post, and run what woke. False when nothing is left to wait for.
    private bool AwaitNextEvent()
    {
        if (_pendingExternal <= 0 || _ownedScheduler is null)
            return AwaitNextTimer();

        FletClock clock = _host.Clock;
        if (TryPeekNextTimer(out TimeSpan deadline))
        {
            // A virtual clock moves whenever nothing is runnable here, even while a worker computes: under a test
            // clock, a timeout raced against a worker is decided by the clock.
            if (clock.IsVirtual)
                return _ownedScheduler.PendingCount > 0 || AwaitNextTimer();
            // Woken by a post, or before the clock reaches the deadline: back to the loop, which waits again for the
            // rest, so a sleep never ends before its duration has passed on the clock.
            TimeSpan wait = deadline - clock.Now;
            if (wait > TimeSpan.Zero)
            {
                _ownedScheduler.WaitForPost(FletClock.WaitFor(wait));
                return true;
            }
            FireTimersDueBy(clock.Now);
            return true;
        }

        if (_workerFamily is null)
            return _ownedScheduler.WaitForPost(Timeout.InfiniteTimeSpan) || true;
        if (_workerFamily.WaitForWork(_ownedScheduler))
            return true;

        _continuationFailures.Add(Error(
            "FLET2042",
            "Deadlock: every runtime of this program waits — for a WorkerChannel value or a worker's end — and none " +
            "of them can make progress. Close the channels a 'for await' reads once nothing more will be sent, and " +
            "check that every receive has a sender."));
        return false;
    }

    // The failures of workers this runtime spawned that ended failing while no runtime ever joined them (FLET2041),
    // as an unobserved failed Future is reported (FLET2032): an error in a worker is never lost.
    private IEnumerable<FletRuntimeError> TakeUnobservedWorkerFailures()
    {
        if (_spawnedWorkers is null)
            yield break;
        List<FletWorker> ended = [];
        foreach (FletWorker worker in _spawnedWorkers)
        {
            if (worker.HasEnded)
                ended.Add(worker);
        }
        foreach (FletWorker worker in ended)
        {
            _spawnedWorkers.Remove(worker);
            if (worker.Failure is { } failure && !worker.WasObserved)
            {
                yield return failure with
                {
                    Code = "FLET2041",
                    Message = $"Worker #{worker.Number} ({worker.EntryName}) failed and nothing joined it: " +
                        $"{failure.Code}: {failure.Message}"
                };
            }
        }
    }

    private FletWorkerFamily CreateWorkerFamily()
    {
        FletWorkerFamily family = new();
        if (Scheduler is FletQueueScheduler owned && ReferenceEquals(owned, _ownedScheduler))
            family.Join(owned);
        else
            family.JoinHostDriven();
        return family;
    }

    private bool TakeWorkerResult(FletWorker worker, out FletValue result, out FletRuntimeError? failure)
    {
        if (!worker.TryTakeResult(this, out result, out failure, out bool adopt))
            return false;
        if (adopt)
            FletWorkerTransfer.Adopt(result, this, deep: true);
        return true;
    }

    private void CompleteJoin(FletWorker worker, FletFuture future)
    {
        _pendingExternal--;
        if (TakeWorkerResult(worker, out FletValue result, out FletRuntimeError? failure))
            CompleteFuture(future, MakeResult(false, result));
        else
            CompleteFuture(future, MakeResult(true, FletValue.FromError(failure!)));
    }

    private static FletValue ChannelClosedError(string message) =>
        FletValue.FromError(new FletRuntimeError("ChannelClosed", message, string.Empty, default, default));

    // Every static slot the code reachable from a worker's function can read or capture, computed once per function.
    private int[] WorkerGlobalSlots(int functionId)
    {
        _workerGlobalSlots ??= [];
        if (_workerGlobalSlots.TryGetValue(functionId, out int[]? known))
            return known;

        HashSet<int> slots = [];
        foreach (int reachable in _loweredModule.CollectReachableFunctionIds(functionId))
        {
            FletFunction function = _module.Functions[reachable];
            foreach (FletCapture capture in function.Captures)
            {
                if (capture.Source == FletCaptureSource.Global)
                    slots.Add(capture.Slot);
            }
            int end = _loweredModule.Functions[reachable].EndPoint;
            for (int index = function.EntryPoint; index < end; index++)
            {
                Instruction instruction = _module.Instructions[index];
                if (instruction.OpCode is OpCode.LoadGlobal or OpCode.StoreGlobal or OpCode.CreateGlobalReference or
                    OpCode.FreshGlobalCell)
                {
                    slots.Add(instruction.Operand);
                }
            }
        }

        int[] result = [.. slots.Where(slot => (uint)slot < (uint)_globals.Length).Order()];
        _workerGlobalSlots[functionId] = result;
        return result;
    }

    private static string DisplayFunctionName(FletFunction function) =>
        function.Name.StartsWith('$') || function.Name.Contains('<') ? "anonymous function" : function.Name;

    private static bool TryReadAffinity(FletValue value, out FletWorkerAffinity affinity, out string? problem)
    {
        affinity = FletWorkerAffinity.Any;
        problem = null;
        if (value.Kind == FletValueKind.Null)
            return true;
        if (value.Kind != FletValueKind.Enum || value.AsEnum().EnumName != "Affinity")
        {
            problem = $"Worker.spawn's affinity is an Affinity from std.workers, not {FletTypeFacts.GetTypeName(value)}.";
            return false;
        }

        FletEnumValue variant = value.AsEnum();
        switch (variant.VariantName)
        {
            case "Any":
                return true;
            case "Performance":
                affinity = new FletWorkerAffinity(FletWorkerAffinityKind.Performance);
                return true;
            case "Efficiency":
                affinity = new FletWorkerAffinity(FletWorkerAffinityKind.Efficiency);
                return true;
            case "Core" when variant.Payload.Count == 1 && variant.Payload[0].Kind == FletValueKind.Integer:
                affinity = new FletWorkerAffinity(
                    FletWorkerAffinityKind.Core,
                    (int)Math.Clamp(variant.Payload[0].AsInteger(), -1, int.MaxValue));
                return true;
            default:
                problem = $"Affinity.{variant.VariantName} is not a placement this runtime knows.";
                return false;
        }
    }

    // ───────────────────────────── the worker's own thread ─────────────────────────────

    private sealed record WorkerStart(
        FletVirtualMachine Parent,
        FletWorker Worker,
        int FunctionId,
        FletValue[] Captures,
        FletValue[] Arguments,
        List<(int Slot, FletValue Value)> Statics,
        FletWorkerFamily Family,
        FletQueueScheduler Queue,
        long InstructionBudget);

    private static void RunWorker(WorkerStart start, string placement)
    {
        FletWorker worker = start.Worker;
        FletValue result = FletValue.Null;
        FletRuntimeError? failure = null;
        FletVirtualMachine? runtime = null;
        try
        {
            worker.Placement = placement;
            runtime = new FletVirtualMachine(start.Parent._module, start.Parent._host.CreateWorkerHost());
            (result, failure) = runtime.RunAsWorker(start);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            failure = new FletRuntimeError("FLET9041", $"Worker #{worker.Number} stopped on an internal error: " +
                $"{exception.GetType().Name}: {exception.Message}", string.Empty, default, default);
        }
        finally
        {
            runtime?.Dispose();
        }

        // Tell the joiners and the parent first, then leave the family: leaving first could let a parent waiting
        // alone see a deadlock in the instant before the news arrives.
        worker.End(result, failure);
        FletVirtualMachine parent = start.Parent;
        parent.PostFromAnyThread(() => parent._pendingExternal--);
        start.Family.Leave(start.Queue);
    }

    // On the worker's thread, in the worker's runtime: adopt what crossed, run the function, settle what it queued.
    private (FletValue Result, FletRuntimeError? Failure) RunAsWorker(WorkerStart start)
    {
        _runningAsWorker = start.Worker;
        _workerFamily = start.Family;
        _ownedScheduler = start.Queue;
        _scheduler = _ownedScheduler;
        foreach ((int slot, FletValue value) in start.Statics)
            StoreGlobal(slot, value);
        _isInitialized = true;

        FletReferenceCell[] cells = new FletReferenceCell[start.Captures.Length];
        for (int index = 0; index < cells.Length; index++)
            cells[index] = new FletReferenceCell(start.Captures[index]);
        for (int index = 0; index < start.Arguments.Length; index++)
        {
            start.Arguments[index] = AdoptWorkerFunction(start.Arguments[index]);
            FletWorkerTransfer.Adopt(start.Arguments[index], this, deep: false);
        }
        FletValue entry = FletValue.FromClosure(new FletClosure(
            this, start.FunctionId, _module.Functions[start.FunctionId], cells));

        if (TryRunWorkerOnTypedIl(start, out FletValue ilResult, out FletRuntimeError? ilFailure))
            return ilFailure is null ? CheckHandBack(ilResult) : (FletValue.Null, ilFailure);

        FletExecutionOptions options = new() { InstructionBudget = start.InstructionBudget };
        FletExecutionResult outcome = InvokeFunctionValueBody(entry, start.Arguments, options);
        FletFuture? asyncResult = outcome.IsSuccess && outcome.Value.Kind == FletValueKind.Future
            ? outcome.Value.AsFuture()
            : null;
        asyncResult?.MarkObserved();
        outcome = Settle(outcome, options);
        if (!outcome.IsSuccess)
            return (FletValue.Null, outcome.Error);

        FletValue result = outcome.Value;
        if (asyncResult is not null)
        {
            if (!asyncResult.TryGetResult(out FletValue settled))
            {
                return (FletValue.Null, Error("FLET2042",
                    "The worker's async function never completed: it waits for something no runtime will produce."));
            }
            FletEnumValue completion = settled.AsEnum();
            if (completion.VariantName == "Err")
                return (FletValue.Null, CreateThrownError(completion.Payload[0], new TextSpan(0, 0)).RuntimeError);
            result = completion.Payload[0];
        }

        return CheckHandBack(result);
    }

    private (FletValue Result, FletRuntimeError? Failure) CheckHandBack(FletValue result) =>
        FletWorkerTransfer.CanHandBack(result, out string? problem)
            ? (result, null)
            : (FletValue.Null, Error("FLET2040",
                $"The worker returned {problem}, which cannot cross back to the runtime that joins it."));

    // On a host that runs workers on typed IL: compile the worker's function on its own, with what it reaches, into an
    // IL artifact of this worker (its statics are its own), and run it. False, with the reason in the placement, when
    // the function does not lower — it captures, awaits, reads a static, or uses what the IL tier refuses.
    private bool TryRunWorkerOnTypedIl(WorkerStart start, out FletValue result, out FletRuntimeError? failure)
    {
        result = FletValue.Null;
        failure = null;
        if (_host.WorkerTier != FletWorkerTier.TypedIl)
            return false;
        FletFunction function = _module.Functions[start.FunctionId];
        string? refusal = null;
        Compilation.Il.FletIlCompilationResult? compiled = null;
        if (start.Captures.Length > 0)
            refusal = "it captures values";
        else if (start.Arguments.Any(argument => argument.Kind == FletValueKind.Function))
            refusal = "it takes a function";
        else if (_module.Functions.Count(candidate => candidate.Name == function.Name) != 1)
            refusal = "its name is not unique";
        else
        {
            compiled = new Compilation.Il.FletIlCompiler(_module, _host).CompileFunction(function.Name);
            if (!compiled.IsSuccess)
                refusal = compiled.FailureReason ?? "it does not lower to typed IL";
        }
        if (refusal is not null)
        {
            start.Worker.Tier = $"virtual machine (typed IL refused: {refusal})";
            return false;
        }

        start.Worker.Tier = "typed IL";
        try
        {
            result = Compilation.Il.IlNativeCallOperations.ToFletValue(
                compiled!.Function!.InvokeFletValues(start.Arguments));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
                exception = inner;
            FletValue thrown = Compilation.Il.IlDynamicOperations.GetExceptionValue(exception);
            failure = thrown.Kind == FletValueKind.Error
                ? thrown.AsError()
                : CreateThrownError(thrown, new TextSpan(0, 0)).RuntimeError;
        }
        return true;
    }

    private sealed class AsyncJoiner(FletVirtualMachine runtime, FletWorker worker, FletFuture future)
        : FletWorker.Joiner
    {
        public override void WorkerEnded() => runtime.PostFromAnyThread(() => runtime.CompleteJoin(worker, future));
    }

    private sealed class AsyncSender(FletVirtualMachine runtime, FletFuture future) : FletWorkerChannel.Sender
    {
        public override void Admit() => runtime.PostFromAnyThread(() =>
        {
            runtime._pendingExternal--;
            runtime.CompleteFuture(future, MakeResult(false, FletValue.Null));
        });

        public override void Refuse() => runtime.PostFromAnyThread(() =>
        {
            runtime._pendingExternal--;
            runtime.CompleteFuture(future, MakeResult(true,
                ChannelClosedError("This WorkerChannel was closed before the value could be sent.")));
        });
    }

    private sealed class AsyncReceiver(FletVirtualMachine runtime, FletFuture future, bool forAwait)
        : FletWorkerChannel.Receiver
    {
        public override void Deliver(FletValue crossed) => runtime.PostFromAnyThread(() =>
        {
            runtime._pendingExternal--;
            runtime.CompleteFuture(future, Resolve(crossed, received: true));
        });

        public override void End() => runtime.PostFromAnyThread(() =>
        {
            runtime._pendingExternal--;
            runtime.CompleteFuture(future, Resolve(FletValue.Null, received: false));
        });

        // On the receiving runtime's thread: adopt the value and build what receive or next completes with.
        public FletValue Resolve(FletValue crossed, bool received)
        {
            if (received)
            {
                crossed = runtime.AdoptWorkerFunction(crossed);
                FletWorkerTransfer.Adopt(crossed, runtime, deep: false);
            }
            if (forAwait)
                return MakeResult(false, FletValue.FromShared(new FletWorkerStep(crossed, !received)));
            return received
                ? MakeResult(false, crossed)
                : MakeResult(true, ChannelClosedError("This WorkerChannel is closed and empty."));
        }
    }
}
