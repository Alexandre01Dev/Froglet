using Froglet.Hosting;

namespace Froglet.Runtime;

/// <summary>
/// A value that is not ready yet. A future completes exactly once, carrying a <c>Result&lt;T, Error&gt;</c>, and
/// every continuation registered on it runs through the scheduler — including one registered after it has
/// already completed.
/// </summary>
/// <remarks>
/// <para>
/// That last rule is the one worth stating: a continuation is never run inline. A program therefore observes
/// the same ordering whether the value was ready or not, so a race cannot be hidden by a lucky timing during
/// development and appear later.
/// </para>
/// <para>
/// A future holds its continuations as host delegates rather than Froglet callbacks, because invoking a
/// Froglet function needs a runtime and a future does not have one. The layer that owns the runtime wraps a
/// Froglet callback into a delegate when it registers it.
/// </para>
/// <para>
/// <see cref="Complete"/> accepts a call from any thread, since a completion comes from wherever the work
/// finished. The continuations themselves run where the host drains the scheduler.
/// </para>
/// </remarks>
public sealed class FletFuture
{
    private readonly IFletScheduler _scheduler;
    private readonly List<Action<FletValue>> _pending = [];
    private readonly object _gate = new();
    private FletValue _result;
    private bool _completed;
    private bool _observed;

    /// <param name="scheduler">Where continuations are posted. Never used to run one inline.</param>
    /// <param name="identity">A stable number for display and hashing, assigned by the runtime that made it.</param>
    public FletFuture(IFletScheduler scheduler, long identity)
    {
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        Identity = identity;
    }

    /// <summary>A stable identity, so two futures are told apart by who they are, not by what they hold.</summary>
    public long Identity { get; }

    /// <summary>
    /// Whether a continuation was ever registered. A future that fails while nothing observes it is how an
    /// asynchronous error gets lost, so the runtime that made it reports such a failure instead of dropping it.
    /// </summary>
    internal bool WasObserved
    {
        get
        {
            lock (_gate)
            {
                return _observed;
            }
        }
    }

    /// <summary>
    /// Marks the future observed without registering a continuation: the runtime that will read its result itself, as
    /// a worker reads its async function's, does not want its failure reported as unobserved.
    /// </summary>
    internal void MarkObserved()
    {
        lock (_gate)
        {
            _observed = true;
        }
    }

    /// <summary>Whether the future already carries its result.</summary>
    public bool IsCompleted
    {
        get
        {
            lock (_gate)
            {
                return _completed;
            }
        }
    }

    /// <summary>
    /// Completes the future with a <c>Result&lt;T, Error&gt;</c> and posts every continuation waiting on it.
    /// Completing twice is a programming error, not a silently ignored second answer.
    /// </summary>
    public void Complete(FletValue result)
    {
        Action<FletValue>[] waiting;
        lock (_gate)
        {
            if (_completed)
            {
                throw new InvalidOperationException(
                    "FLET2030: A Froglet future completes once; this one already carries a result.");
            }

            _completed = true;
            _result = result;
            waiting = _pending.ToArray();
            _pending.Clear();
        }

        foreach (Action<FletValue> continuation in waiting)
            Post(continuation, result);
    }

    /// <summary>
    /// Registers a continuation. If the future is already complete the continuation is still posted, not run
    /// here, which is what keeps the ordering the same in both cases.
    /// </summary>
    public void OnCompleted(Action<FletValue> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        FletValue result;
        lock (_gate)
        {
            _observed = true;
            if (!_completed)
            {
                _pending.Add(continuation);
                return;
            }

            result = _result;
        }

        Post(continuation, result);
    }

    /// <summary>
    /// The result, or <see langword="false"/> while the future is pending. For a host that polls rather than
    /// registers; a Froglet program reads it through its continuation.
    /// </summary>
    public bool TryGetResult(out FletValue result)
    {
        lock (_gate)
        {
            result = _completed ? _result : FletValue.Null;
            return _completed;
        }
    }

    /// <summary>
    /// What stops the host operation behind this future, so that it never completes: set by the runtime that made a
    /// timer for <c>sleep</c>, null for every other future.
    /// </summary>
    internal Func<bool>? Canceller { get; set; }

    /// <summary>
    /// Stops the host operation behind this pending future, which then never completes. Only <c>sleep</c> timers can
    /// be stopped today; any other future, or one already complete, is left as it is.
    /// </summary>
    /// <returns>Whether an operation was stopped.</returns>
    internal bool TryCancel()
    {
        Func<bool>? canceller = Canceller;
        if (canceller is null || IsCompleted)
            return false;
        Canceller = null;
        return canceller();
    }

    private void Post(Action<FletValue> continuation, FletValue result) =>
        _scheduler.Post(() => continuation(result));
}
