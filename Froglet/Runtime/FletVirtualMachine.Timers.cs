using Froglet.Hosting;

namespace Froglet.Runtime;

// Timers on the virtual machine: what sleep(duration) waits on. They are kept here, ordered by deadline and then by
// creation, and fired from the Froglet thread, so a timer completes its Future on the scheduler like any other
// continuation and two timers due at the same instant fire in the order they were made.
public sealed partial class FletVirtualMachine : IFletTimerRuntime
{
    private PriorityQueue<FletTimer, (TimeSpan Deadline, long Sequence)>? _timers;
    private long _nextTimerSequence;
    private int _liveTimerCount;

    /// <summary>How many timers are waiting: made by <c>sleep</c>, neither fired nor cancelled.</summary>
    public int PendingTimerCount => _liveTimerCount;

    /// <summary>
    /// Fires every timer due on the host clock, in deadline order, and returns how many fired. A host that drains its
    /// own scheduler and uses a <see cref="FletTestClock"/> calls it after <see cref="FletTestClock.Advance"/>; on the
    /// real clock the runtime arms its own timers and posts this to the host scheduler when one is due.
    /// </summary>
    public int RunDueTimers() => FireTimersDueBy(_host.Clock.Now);

    FletFuture IFletTimerRuntime.StartTimer(TimeSpan delay) => StartTimer(delay);

    void IFletTimerRuntime.AttachContinuation(FletFuture future, FletValue callback) =>
        AttachContinuation(future, callback);

    /// <summary>A Future that completes once <paramref name="delay"/> has passed on the host clock.</summary>
    internal FletFuture StartTimer(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
            delay = TimeSpan.Zero;
        FletClock clock = _host.Clock;
        FletFuture future = NewFuture();
        FletTimer timer = new(future, clock.Now + delay);
        _timers ??= new PriorityQueue<FletTimer, (TimeSpan Deadline, long Sequence)>();
        _timers.Enqueue(timer, (timer.Deadline, _nextTimerSequence++));
        _liveTimerCount++;
        future.Canceller = () => CancelTimer(timer);

        // A runtime that owns its queue waits for its timers itself, when it settles. A host scheduler is drained
        // elsewhere, so a real timer posts the firing there once it is due; a virtual one waits for RunDueTimers.
        if (_ownedScheduler is null && !clock.IsVirtual)
        {
            IFletScheduler scheduler = Scheduler;
            timer.HostTimer = new Timer(
                _ => scheduler.Post(() => FireHostTimer(timer)),
                null,
                FletClock.WaitFor(delay),
                Timeout.InfiniteTimeSpan);
        }

        return future;
    }

    private bool CancelTimer(FletTimer timer)
    {
        if (timer.IsDone)
            return false;
        Retire(timer);
        return true;
    }

    // A real timer armed for a host scheduler is due: fire it, with every timer due no later than it, in order. Woken
    // before its deadline on the clock, it is armed again for the rest: a sleep never ends before its duration.
    private void FireHostTimer(FletTimer timer)
    {
        if (_isDisposed || timer.IsDone)
            return;
        TimeSpan now = _host.Clock.Now;
        if (timer.Deadline > now)
        {
            timer.HostTimer?.Change(FletClock.WaitFor(timer.Deadline - now), Timeout.InfiniteTimeSpan);
            return;
        }
        FireTimersDueBy(now);
    }

    private int FireTimersDueBy(TimeSpan upTo)
    {
        if (_timers is null)
            return 0;
        int fired = 0;
        while (_timers.TryPeek(out FletTimer? timer, out (TimeSpan Deadline, long Sequence) priority))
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
            CompleteFuture(timer.Future, MakeResult(false, FletValue.Null));
            fired++;
        }

        return fired;
    }

    // The deadline of the earliest live timer, without waiting for it.
    private bool TryPeekNextTimer(out TimeSpan deadline)
    {
        deadline = TimeSpan.Zero;
        if (_liveTimerCount == 0 || _timers is null)
            return false;
        while (_timers.TryPeek(out FletTimer? timer, out _) && timer.IsDone)
            _timers.Dequeue();
        if (!_timers.TryPeek(out _, out (TimeSpan Deadline, long Sequence) next))
            return false;
        deadline = next.Deadline;
        return true;
    }

    // When this runtime owns its queue and nothing is runnable: wait for the earliest timer — or jump a virtual clock
    // to it — and fire everything due by then. False when no timer is left to wait for.
    private bool AwaitNextTimer()
    {
        if (_liveTimerCount == 0 || _timers is null)
            return false;
        while (_timers.TryPeek(out FletTimer? timer, out _) && timer.IsDone)
            _timers.Dequeue();
        if (!_timers.TryPeek(out _, out (TimeSpan Deadline, long Sequence) next))
            return false;

        FletClock clock = _host.Clock;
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

    private void Retire(FletTimer timer)
    {
        timer.IsDone = true;
        timer.Future.Canceller = null;
        timer.HostTimer?.Dispose();
        timer.HostTimer = null;
        _liveTimerCount--;
    }

    private void DisposeTimers()
    {
        if (_timers is null)
            return;
        while (_timers.TryDequeue(out FletTimer? timer, out _))
        {
            if (!timer.IsDone)
                Retire(timer);
        }
    }

    private sealed class FletTimer(FletFuture future, TimeSpan deadline)
    {
        public FletFuture Future { get; } = future;

        public TimeSpan Deadline { get; } = deadline;

        public bool IsDone { get; set; }

        public Timer? HostTimer { get; set; }
    }
}
