namespace Froglet.Runtime.Workers;

/// <summary>
/// The handle <c>Worker.spawn</c> returns (FROGLET_SPEC.md §10.6): a thread running its own runtime, and what that
/// runtime ended with — a result to hand back, or the error it failed with.
/// </summary>
/// <remarks>
/// The handle is shared: the runtime that spawned the worker holds it, and so may any runtime it is sent to, so its
/// state is guarded by a lock. The result is handed to the first runtime that joins when it is mutable (the
/// worker's heap is gone, so that runtime becomes its only owner); a shareable result goes to every joiner.
/// </remarks>
internal sealed class FletWorker : FletSharedObject
{
    private static int _nextNumber;

    private readonly object _gate = new();
    private readonly List<Joiner> _joiners = [];
    private bool _ended;
    private bool _observed;
    private FletValue _result;
    private bool _resultShareable;
    private object? _resultOwner;
    private FletRuntimeError? _failure;

    public FletWorker(string entryName, FletWorkerAffinity affinity)
    {
        Number = Interlocked.Increment(ref _nextNumber);
        EntryName = entryName;
        Affinity = affinity;
    }

    public override string TypeName => FletTypeFacts.Worker;

    public override string DisplayText => $"<Worker #{Number} {EntryName}>";

    /// <summary>A process-wide sequence number, for display and thread names.</summary>
    public int Number { get; }

    /// <summary>The name of the function the worker runs, for display.</summary>
    public string EntryName { get; }

    public FletWorkerAffinity Affinity { get; }

    /// <summary>What the affinity request became on this platform, once the thread applied it.</summary>
    public string Placement { get; internal set; } = "not started";

    /// <summary>Where the worker's function ran: the virtual machine, or typed IL.</summary>
    public string Tier { get; internal set; } = "virtual machine";

    public bool HasEnded
    {
        get
        {
            lock (_gate)
            {
                return _ended;
            }
        }
    }

    /// <summary>Whether a runtime joined, or asked whether the worker failed: an observed failure is not lost.</summary>
    public bool WasObserved
    {
        get
        {
            lock (_gate)
            {
                return _observed;
            }
        }
    }

    /// <summary>The failure, once ended and failed.</summary>
    public FletRuntimeError? Failure
    {
        get
        {
            lock (_gate)
            {
                return _ended ? _failure : null;
            }
        }
    }

    /// <summary>Records the end, on the worker's thread, and wakes every joiner.</summary>
    public void End(FletValue result, FletRuntimeError? failure)
    {
        Joiner[] waiting;
        lock (_gate)
        {
            _ended = true;
            _failure = failure;
            _result = failure is null ? result : FletValue.Null;
            _resultShareable = failure is null && FletWorkerTransfer.IsShareable(result, out _);
            waiting = _joiners.ToArray();
            _joiners.Clear();
        }
        foreach (Joiner joiner in waiting)
            joiner.WorkerEnded();
    }

    /// <summary>
    /// Registers a joiner, or tells it at once that the worker has ended (still from the caller's thread, so an
    /// asynchronous joiner posts its continuation like any other).
    /// </summary>
    public void Join(Joiner joiner)
    {
        bool ended;
        lock (_gate)
        {
            _observed = true;
            ended = _ended;
            if (!ended)
                _joiners.Add(joiner);
        }
        if (ended)
            joiner.WorkerEnded();
    }

    /// <summary>Marks the failure observed without joining: what <c>isRunning</c> and <c>failed</c> count as.</summary>
    public void Observe()
    {
        lock (_gate)
        {
            _observed = true;
        }
    }

    /// <summary>
    /// The outcome for <paramref name="claimant"/>, the runtime that joins: the result if this runtime may have it,
    /// else the failure. A mutable result goes to the first runtime that takes it and to that runtime only.
    /// </summary>
    /// <remarks><c>adopt</c> is true for the one claim that must adopt the result: the first claim of a mutable one.</remarks>
    public bool TryTakeResult(object claimant, out FletValue result, out FletRuntimeError? failure, out bool adopt)
    {
        lock (_gate)
        {
            if (!_ended)
                throw new InvalidOperationException("The worker has not ended.");
            failure = _failure;
            result = FletValue.Null;
            adopt = false;
            if (failure is not null)
                return false;
            if (_resultShareable || ReferenceEquals(_resultOwner, claimant))
            {
                result = _result;
                return true;
            }
            if (_resultOwner is null)
            {
                _resultOwner = claimant;
                result = _result;
                adopt = true;
                return true;
            }

            failure = new FletRuntimeError(
                "FLET2044",
                $"Worker #{Number} returned a mutable value, and another runtime already took it: a mutable value " +
                "has one owner. Join the worker from one runtime, or return an immutable value (a record, a " +
                "PersistentList) that every joiner can share.",
                string.Empty,
                default,
                default);
            return false;
        }
    }

    /// <summary>Someone waiting for the worker to end. Called outside the handle's lock.</summary>
    internal abstract class Joiner
    {
        public abstract void WorkerEnded();
    }

    /// <summary>A thread that blocks until the worker ends: <c>joinBlocking()</c>.</summary>
    internal sealed class BlockingJoiner : Joiner
    {
        private readonly object _gate = new();
        private bool _done;

        public override void WorkerEnded()
        {
            lock (_gate)
            {
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public void Wait()
        {
            lock (_gate)
            {
                while (!_done)
                    Monitor.Wait(_gate);
            }
        }
    }
}
