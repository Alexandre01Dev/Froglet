using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

// Futures on typed IL: the four future opcodes, the scheduler their continuations are posted to, sleep's timers, and
// the drain an entry point runs when the module owns that scheduler. The same rules as the virtual machine's
// (FletVirtualMachine.Futures.cs, .Timers.cs): a continuation is always posted, never run inline, so a program sees one
// order whether or not a value was ready; a continuation that fails, or a failed Future nothing observed, fails the run.
public static partial class IlDynamicOperations
{
    /// <summary><c>CreateFuture</c>: a pending Future of this module.</summary>
    public static FletValue CreateFuture(int contextId) => FletValue.FromFuture(Contexts[contextId].NewFuture());

    /// <summary><c>CompletedFuture</c>: <c>Future.resolved(value)</c>, or <c>Future.failed(error)</c> when isError.</summary>
    public static FletValue CompletedFuture(FletValue payload, int contextId, bool isError) =>
        Contexts[contextId].CompletedFuture(payload, isError);

    /// <summary><c>CompleteFuture</c>: the completer of a Future given its Result; operands are the Future, the Result.</summary>
    public static void CompleteFuture(FletValue[] operands, int contextId) =>
        Contexts[contextId].CompleteFuture(operands[0], operands[1]);

    /// <summary><c>FutureThen</c>: a continuation for a Future; operands are the Future, the function value.</summary>
    public static void FutureThen(FletValue[] operands, int contextId) =>
        Contexts[contextId].FutureThen(operands[0], operands[1]);

    /// <summary>Runs what this module's own queue holds, as an entry point does when it returns.</summary>
    internal static void Settle(int contextId) => Contexts[contextId].Settle();

    internal sealed partial class IlExecutionContext : IFletTimerRuntime
    {
        private readonly List<FletFuture> _failedFutures = [];
        private readonly List<Exception> _continuationFailures = [];
        private IFletScheduler? _scheduler;
        private FletQueueScheduler? _ownedScheduler;
        private long _nextFutureIdentity = 1;
        private bool _settling;
        private PriorityQueue<IlTimer, (TimeSpan Deadline, long Sequence)>? _timers;
        private long _nextTimerSequence;
        private int _liveTimerCount;

        private FletClock Clock => host?.Clock ?? FletClock.System;

        /// <summary>The host's scheduler when it has one, else a queue of this module's own, made on first use.</summary>
        public IFletScheduler Scheduler => _scheduler ??= host?.Scheduler ?? (_ownedScheduler = new FletQueueScheduler());

        public FletFuture NewFuture() => new(Scheduler, _nextFutureIdentity++);

        public FletValue CompletedFuture(FletValue payload, bool isError)
        {
            if (isError && !FletTypeFacts.IsValueAssignableTo(payload, FletTypeFacts.Error))
            {
                throw new InvalidOperationException(
                    $"FLET2033: Future.failed needs an Error, but received {FletTypeFacts.GetTypeName(payload)}.");
            }
            FletFuture future = NewFuture();
            Complete(future, FletValue.FromEnumOwning(FletTypeFacts.Result, isError ? "Err" : "Ok", [payload]));
            return FletValue.FromFuture(future);
        }

        public void CompleteFuture(FletValue target, FletValue result)
        {
            if (target.Kind != FletValueKind.Future)
                throw new InvalidOperationException("FLET9040: COMPLETE_FUTURE expects a Future.");
            FletFuture future = target.AsFuture();
            if (future.IsCompleted)
            {
                throw new InvalidOperationException(
                    "FLET2031: This Future is already complete; its completer can complete it only once.");
            }
            if (result.Kind != FletValueKind.Enum || result.AsEnum().EnumName != FletTypeFacts.Result ||
                result.AsEnum().Payload.Count != 1)
            {
                throw new InvalidOperationException(
                    $"FLET2033: A Future is completed with a Result, but received {FletTypeFacts.GetTypeName(result)}.");
            }
            Complete(future, result);
        }

        public void FutureThen(FletValue target, FletValue callback)
        {
            if (target.Kind != FletValueKind.Future)
            {
                throw new InvalidOperationException(
                    $"FLET2033: await and then need a Future, but found {FletTypeFacts.GetTypeName(target)}.");
            }
            if (callback.Kind != FletValueKind.Function || callback.AsClosure() is not { Owner: null } closure ||
                (uint)closure.FunctionId >= (uint)module.Functions.Count ||
                !ReferenceEquals(module.Functions[closure.FunctionId], closure.Function))
                throw new InvalidOperationException("FLET2028: The continuation is not a function belonging to this runtime.");
            target.AsFuture().OnCompleted(result => RunContinuation(callback, result));
        }

        void IFletTimerRuntime.AttachContinuation(FletFuture future, FletValue callback) =>
            FutureThen(FletValue.FromFuture(future), callback);

        private void Complete(FletFuture future, FletValue result)
        {
            future.Complete(result);
            if (result.Kind == FletValueKind.Enum && result.AsEnum().VariantName == "Err")
                _failedFutures.Add(future);
        }

        private void RunContinuation(FletValue callback, FletValue result)
        {
            try
            {
                CallFunctionValue(callback, [result]);
            }
            catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException
                or AccessViolationException))
            {
                _continuationFailures.Add(exception);
            }
        }

        /// <summary>
        /// After an entry point, on a queue this module owns: run what it queued, and what that queues in turn, waiting
        /// for sleep's timers (a test clock jumps to them), until nothing is left; then throw the first continuation that
        /// failed, or a failed Future nothing awaited (FLET2032). With a host scheduler the host drains it.
        /// </summary>
        public void Settle()
        {
            if (_ownedScheduler is null || _settling)
                return;
            _settling = true;
            try
            {
                do
                {
                    while (_ownedScheduler.PendingCount > 0)
                        _ownedScheduler.RunPending();
                }
                while (_continuationFailures.Count == 0 && AwaitNextTimer());
            }
            finally
            {
                _settling = false;
            }

            if (_continuationFailures.Count > 0)
            {
                Exception failure = _continuationFailures[0];
                _continuationFailures.Clear();
                _failedFutures.Clear();
                throw failure;
            }
            foreach (FletFuture future in _failedFutures)
            {
                if (future.WasObserved || !future.TryGetResult(out FletValue result))
                    continue;
                _failedFutures.Clear();
                FletValue payload = result.Kind == FletValueKind.Enum && result.AsEnum().Payload.Count == 1
                    ? result.AsEnum().Payload[0]
                    : result;
                FletRuntimeError cause = FletIlCompiledModule.ToRuntimeError(payload);
                throw new InvalidOperationException(
                    $"FLET2032: A Future failed and nothing awaited it: {cause.Code}: {cause.Message}");
            }
            _failedFutures.Clear();
        }

        // ---- sleep's timers, ordered by deadline then by creation, fired from the Froglet thread.

        FletFuture IFletTimerRuntime.StartTimer(TimeSpan delay)
        {
            if (delay < TimeSpan.Zero)
                delay = TimeSpan.Zero;
            FletClock clock = Clock;
            FletFuture future = NewFuture();
            IlTimer timer = new(future, clock.Now + delay);
            _timers ??= new PriorityQueue<IlTimer, (TimeSpan Deadline, long Sequence)>();
            _timers.Enqueue(timer, (timer.Deadline, _nextTimerSequence++));
            _liveTimerCount++;
            future.Canceller = () => CancelTimer(timer);
            // A module that owns its queue waits for its timers when it settles. A host scheduler is drained elsewhere:
            // a real timer posts the firing there once it is due.
            if (_ownedScheduler is null && !clock.IsVirtual)
            {
                IFletScheduler scheduler = Scheduler;
                timer.HostTimer = new Timer(_ => scheduler.Post(() => FireHostTimer(timer)), null,
                    FletClock.WaitFor(delay), Timeout.InfiniteTimeSpan);
            }
            return future;
        }

        // A real timer armed for a host scheduler is due: fire it, with every timer due no later than it, in order.
        // Woken before its deadline on the clock, it is armed again for the rest, so a sleep neither ends before its
        // duration nor is lost (it fired nothing then, and nothing armed it again).
        private void FireHostTimer(IlTimer timer)
        {
            if (timer.IsDone)
                return;
            TimeSpan now = Clock.Now;
            if (timer.Deadline > now)
            {
                timer.HostTimer?.Change(FletClock.WaitFor(timer.Deadline - now), Timeout.InfiniteTimeSpan);
                return;
            }
            FireTimersDueBy(now);
        }

        private bool CancelTimer(IlTimer timer)
        {
            if (timer.IsDone)
                return false;
            Retire(timer);
            return true;
        }

        private void FireTimersDueBy(TimeSpan upTo)
        {
            if (_timers is null)
                return;
            while (_timers.TryPeek(out IlTimer? timer, out (TimeSpan Deadline, long Sequence) priority))
            {
                if (timer.IsDone)
                {
                    _timers.Dequeue();
                    continue;
                }
                if (priority.Deadline > upTo)
                    break;
                _timers.Dequeue();
                Retire(timer);
                Complete(timer.Future, FletValue.FromEnumOwning(FletTypeFacts.Result, "Ok", [FletValue.Null]));
            }
        }

        // Nothing is runnable: wait for the earliest timer (a virtual clock jumps to it) and fire what is due by then.
        private bool AwaitNextTimer()
        {
            if (_liveTimerCount == 0 || _timers is null)
                return false;
            while (_timers.TryPeek(out IlTimer? timer, out _) && timer.IsDone)
                _timers.Dequeue();
            if (!_timers.TryPeek(out _, out (TimeSpan Deadline, long Sequence) next))
                return false;
            FletClock clock = Clock;
            if (clock.IsVirtual)
            {
                clock.AdvanceTo(next.Deadline);
            }
            else
            {
                // Until the clock reaches the deadline: a sleep never ends before its duration has passed on it.
                for (TimeSpan wait = next.Deadline - clock.Now; wait > TimeSpan.Zero; wait = next.Deadline - clock.Now)
                    Thread.Sleep(FletClock.WaitFor(wait));
            }
            TimeSpan now = clock.Now;
            FireTimersDueBy(next.Deadline > now ? next.Deadline : now);
            return true;
        }

        private void Retire(IlTimer timer)
        {
            timer.IsDone = true;
            timer.Future.Canceller = null;
            timer.HostTimer?.Dispose();
            timer.HostTimer = null;
            _liveTimerCount--;
        }

        private sealed class IlTimer(FletFuture future, TimeSpan deadline)
        {
            public FletFuture Future { get; } = future;

            public TimeSpan Deadline { get; } = deadline;

            public bool IsDone { get; set; }

            public Timer? HostTimer { get; set; }
        }
    }
}
