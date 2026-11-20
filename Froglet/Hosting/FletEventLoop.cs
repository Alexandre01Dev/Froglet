namespace Froglet.Hosting;

/// <summary>
/// A scheduler one host thread runs: continuations posted from any thread wait in order, and the thread that calls
/// <see cref="RunUntil"/> runs them, sleeping while there is nothing to do.
/// </summary>
/// <remarks>
/// <see cref="FletQueueScheduler"/> suits a host that already has a loop, a game frame for instance, and drains
/// once per turn. A host whose only work arrives from elsewhere — a server waiting for requests — needs to block
/// until something is posted instead of spinning, which is what this adds. Froglet code still runs on exactly one
/// thread: the one inside <see cref="RunPending"/> or <see cref="RunUntil"/>.
/// </remarks>
public sealed class FletEventLoop : IFletScheduler
{
    private readonly Queue<Action> _pending = new();
    private readonly object _gate = new();
    private bool _wakeRequested;

    /// <summary>The continuations waiting to run.</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Post(Action continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        lock (_gate)
        {
            _pending.Enqueue(continuation);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Wakes the thread blocked in <see cref="WaitForWork"/> or <see cref="RunUntil"/> so it checks its condition
    /// again, from any thread. A wake requested while nobody waits is kept for the next wait, never lost.
    /// </summary>
    public void Wake()
    {
        lock (_gate)
        {
            _wakeRequested = true;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>
    /// Runs the continuations already queued, without waiting. One posted by a continuation that runs here waits
    /// for the next pass, so a continuation that keeps rescheduling itself cannot hold the thread forever.
    /// </summary>
    /// <returns>How many continuations ran.</returns>
    public int RunPending()
    {
        int budget = PendingCount;
        int ran = 0;
        while (ran < budget && TryDequeue(out Action? continuation))
        {
            ran++;
            continuation();
        }

        return ran;
    }

    /// <summary>
    /// Blocks until a continuation is queued, <see cref="Wake"/> is called, or <paramref name="timeout"/> elapses.
    /// </summary>
    /// <returns>Whether a continuation is waiting to run.</returns>
    public bool WaitForWork(TimeSpan timeout)
    {
        lock (_gate)
        {
            if (_pending.Count == 0 && !_wakeRequested)
                Monitor.Wait(_gate, timeout);
            _wakeRequested = false;
            return _pending.Count > 0;
        }
    }

    /// <summary>
    /// Runs continuations as they arrive until <paramref name="done"/> returns <see langword="true"/> or
    /// <paramref name="timeout"/> elapses. <paramref name="done"/> is checked after every pass, so whoever changes
    /// what it reads from another thread calls <see cref="Wake"/> or posts a continuation to be noticed at once.
    /// </summary>
    /// <param name="done">The stop condition, evaluated on the calling thread.</param>
    /// <param name="timeout">How long to run at most; <see cref="Timeout.InfiniteTimeSpan"/> for no limit.</param>
    /// <returns>Whether <paramref name="done"/> was satisfied before the timeout.</returns>
    public bool RunUntil(Func<bool> done, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(done);
        bool infinite = timeout == Timeout.InfiniteTimeSpan;
        if (!infinite)
            ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);

        long deadline = infinite ? long.MaxValue : Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            RunPending();
            if (done())
                return true;

            long remaining = deadline - Environment.TickCount64;
            if (!infinite && remaining <= 0)
                return false;

            WaitForWork(infinite ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(remaining));
        }
    }

    private bool TryDequeue([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Action? continuation)
    {
        lock (_gate)
        {
            return _pending.TryDequeue(out continuation);
        }
    }
}
