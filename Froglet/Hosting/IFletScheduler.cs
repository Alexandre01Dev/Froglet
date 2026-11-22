using System.Collections.Concurrent;

namespace Froglet.Hosting;

/// <summary>
/// Where a Froglet continuation goes to be run. Froglet never runs a continuation on the thread that
/// scheduled it: a callback handed to a future that has already completed is posted like any other, so a
/// program cannot observe one order when a value happened to be ready and another when it did not.
/// </summary>
/// <remarks>
/// A completion may arrive on any thread — that is the point of asynchronous work — but continuations run
/// where the host drains them, which for a game or an editor is its own frame thread. Implementations must
/// therefore accept <see cref="Post"/> from any thread.
/// </remarks>
public interface IFletScheduler
{
    /// <summary>Queues a continuation. Callable from any thread; never runs it inline.</summary>
    void Post(Action continuation);
}

/// <summary>
/// The default scheduler: a first-in, first-out queue the host drains when it chooses. Posting is
/// thread-safe; draining belongs to one thread, the one that owns the Froglet runtime.
/// </summary>
public sealed class FletQueueScheduler : IFletScheduler
{
    private readonly ConcurrentQueue<Action> _pending = new();
    private readonly object _wakeGate = new();
    private int _waiters;

    /// <summary>How many continuations are waiting. A snapshot, since another thread may be posting.</summary>
    public int PendingCount => _pending.Count;

    /// <inheritdoc />
    public void Post(Action continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        _pending.Enqueue(continuation);
        // Only a runtime waiting for a worker blocks in WaitForPost; everyone else pays one read.
        if (Volatile.Read(ref _waiters) > 0)
        {
            lock (_wakeGate)
            {
                Monitor.PulseAll(_wakeGate);
            }
        }
    }

    /// <summary>
    /// Blocks until a continuation is queued, <see cref="Wake"/> is called or <paramref name="timeout"/> elapses: how a
    /// runtime that owns this queue waits for what another thread will post (a worker that ends, a channel value).
    /// </summary>
    /// <returns>Whether a continuation is waiting to run.</returns>
    internal bool WaitForPost(TimeSpan timeout)
    {
        lock (_wakeGate)
        {
            // The increment and the emptiness check are both full fences, as are Post's enqueue and read: either
            // this sees the posted item, or the poster sees a waiter and pulses after this releases the lock.
            Interlocked.Increment(ref _waiters);
            try
            {
                if (_pending.IsEmpty)
                    Monitor.Wait(_wakeGate, timeout);
                return !_pending.IsEmpty;
            }
            finally
            {
                Interlocked.Decrement(ref _waiters);
            }
        }
    }

    /// <summary>Wakes a thread blocked in <see cref="WaitForPost"/> without posting anything.</summary>
    internal void Wake()
    {
        lock (_wakeGate)
        {
            Monitor.PulseAll(_wakeGate);
        }
    }

    /// <summary>
    /// Runs the continuations queued right now and returns how many ran. A continuation that posts another
    /// one does not extend this pass: the new work waits for the next one, so a single call cannot be made
    /// to spin forever by a program that reschedules itself.
    /// </summary>
    public int RunPending()
    {
        int budget = _pending.Count;
        int ran = 0;
        while (ran < budget && _pending.TryDequeue(out Action? continuation))
        {
            ran++;
            continuation();
        }

        return ran;
    }

    /// <summary>
    /// Runs continuations until none is left, in passes. <paramref name="maxPasses"/> bounds a program that
    /// reschedules itself without end: reaching it throws rather than hanging the host.
    /// </summary>
    public int Drain(int maxPasses = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPasses);
        int total = 0;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            int ran = RunPending();
            total += ran;
            if (ran == 0)
                return total;
        }

        throw new InvalidOperationException(
            $"Froglet continuations were still being queued after {maxPasses} drain passes; " +
            "a continuation is rescheduling itself without end.");
    }
}
