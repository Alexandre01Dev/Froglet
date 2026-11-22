namespace Froglet.Runtime.Workers;

/// <summary>
/// <c>WorkerChannel&lt;T&gt;</c>: a queue between workers, with std.sync's <c>Channel</c> surface (FROGLET_SPEC.md §10.6).
/// </summary>
/// <remarks>
/// <para>
/// A std.sync <c>Channel</c> is a Froglet object in one runtime's heap, so it cannot be shared; this one is a host
/// object every worker that holds it reaches. It never holds a runtime's object: what is queued has already crossed
/// (<see cref="FletWorkerTransfer"/>) — a shareable value as it is, or a mutable one its sender gave up with
/// <c>move</c> — and the receiving runtime adopts it when it takes it out.
/// </para>
/// <para>
/// Waiters are served first in, first out, whether they wait asynchronously (<c>await channel.receive()</c>, which
/// suspends the task and leaves its thread free) or block their thread (<c>receiveBlocking()</c>, for code with no
/// scheduler: typed IL, native C, a worker that has nothing else to do). A waiting receiver gets a value straight from
/// the sender, so an unbounded channel with a receiver waiting never grows.
/// </para>
/// </remarks>
internal sealed class FletWorkerChannel(int capacity) : FletSharedObject
{
    private readonly object _gate = new();
    private readonly Queue<FletValue> _items = new();
    private readonly Queue<Receiver> _receivers = new();
    private readonly Queue<(FletValue Value, Sender Waiter)> _senders = new();
    private bool _closed;

    public override string TypeName => FletTypeFacts.WorkerChannel;

    public override string DisplayText => $"<WorkerChannel #{Identity}>";

    /// <summary>At most this many values wait; zero for no bound.</summary>
    public int Capacity { get; } = capacity >= 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    /// <summary>How many values are buffered.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    public bool IsClosed
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    /// <summary>
    /// Puts a value that has already crossed in. <see cref="SendOutcome.Waiting"/> means the channel is full and
    /// <paramref name="waiter"/> was queued, holding the value until a receiver makes room; without a waiter a full
    /// channel answers <see cref="SendOutcome.Full"/> and keeps nothing.
    /// </summary>
    public SendOutcome Send(FletValue crossed, Sender? waiter)
    {
        lock (_gate)
        {
            if (_closed)
                return SendOutcome.Closed;
            if (_receivers.Count > 0)
            {
                _receivers.Dequeue().Deliver(crossed);
                return SendOutcome.Sent;
            }
            if (Capacity == 0 || _items.Count < Capacity)
            {
                _items.Enqueue(crossed);
                return SendOutcome.Sent;
            }
            if (waiter is null)
                return SendOutcome.Full;
            _senders.Enqueue((crossed, waiter));
            return SendOutcome.Waiting;
        }
    }

    /// <summary>
    /// Takes the next value out, or queues <paramref name="waiter"/> while the channel is empty and open. Without a
    /// waiter an empty open channel answers <see cref="ReceiveOutcome.Empty"/>.
    /// </summary>
    public ReceiveOutcome Receive(Receiver? waiter, out FletValue crossed)
    {
        lock (_gate)
        {
            if (_items.Count > 0)
            {
                crossed = _items.Dequeue();
                AdmitWaitingSender();
                return ReceiveOutcome.Received;
            }
            crossed = FletValue.Null;
            if (_closed)
                return ReceiveOutcome.Closed;
            if (waiter is null)
                return ReceiveOutcome.Empty;
            _receivers.Enqueue(waiter);
            return ReceiveOutcome.Waiting;
        }
    }

    /// <summary>
    /// Ends the channel: waiting receivers see the end, waiting senders fail (their values are dropped), buffered
    /// values stay readable. Closing twice does nothing.
    /// </summary>
    public void Close()
    {
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
            while (_receivers.Count > 0)
                _receivers.Dequeue().End();
            while (_senders.Count > 0)
                _senders.Dequeue().Waiter.Refuse();
        }
    }

    /// <summary>Blocks the calling thread until a value or the end arrives.</summary>
    public bool ReceiveBlocking(out FletValue crossed)
    {
        BlockingReceiver waiter = new();
        ReceiveOutcome outcome = Receive(waiter, out crossed);
        if (outcome == ReceiveOutcome.Received)
            return true;
        if (outcome == ReceiveOutcome.Closed)
            return false;
        return waiter.Wait(out crossed);
    }

    /// <summary>Blocks the calling thread until the value is in, or fails when the channel is closed.</summary>
    public bool SendBlocking(FletValue crossed)
    {
        BlockingSender waiter = new();
        SendOutcome outcome = Send(crossed, waiter);
        return outcome switch
        {
            SendOutcome.Sent => true,
            SendOutcome.Waiting => waiter.Wait(),
            _ => false
        };
    }

    private void AdmitWaitingSender()
    {
        if (_senders.Count == 0)
            return;
        (FletValue value, Sender waiter) = _senders.Dequeue();
        _items.Enqueue(value);
        waiter.Admit();
    }

    internal enum SendOutcome
    {
        Sent,
        Waiting,
        Full,
        Closed
    }

    internal enum ReceiveOutcome
    {
        Received,
        Waiting,
        Empty,
        Closed
    }

    /// <summary>A receiver waiting for a value. Called under the channel's lock: implementations only hand off.</summary>
    internal abstract class Receiver
    {
        public abstract void Deliver(FletValue crossed);

        public abstract void End();
    }

    /// <summary>A sender waiting for room. Called under the channel's lock: implementations only hand off.</summary>
    internal abstract class Sender
    {
        public abstract void Admit();

        public abstract void Refuse();
    }

    private sealed class BlockingReceiver : Receiver
    {
        private readonly object _gate = new();
        private bool _done;
        private bool _received;
        private FletValue _value;

        public override void Deliver(FletValue crossed)
        {
            lock (_gate)
            {
                _value = crossed;
                _received = true;
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public override void End()
        {
            lock (_gate)
            {
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public bool Wait(out FletValue crossed)
        {
            lock (_gate)
            {
                while (!_done)
                    Monitor.Wait(_gate);
                crossed = _value;
                return _received;
            }
        }
    }

    private sealed class BlockingSender : Sender
    {
        private readonly object _gate = new();
        private bool _done;
        private bool _admitted;

        public override void Admit()
        {
            lock (_gate)
            {
                _admitted = true;
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public override void Refuse()
        {
            lock (_gate)
            {
                _done = true;
                Monitor.PulseAll(_gate);
            }
        }

        public bool Wait()
        {
            lock (_gate)
            {
                while (!_done)
                    Monitor.Wait(_gate);
                return _admitted;
            }
        }
    }
}

/// <summary>
/// What <c>WorkerChannel.next()</c> yields and <c>for await</c> reads: <c>value</c> and <c>done</c>, the shape of
/// std.sync's <c>Received</c>. A host object rather than a record so that no import is needed to read it. It belongs to
/// the runtime that received it and never crosses again: its value may be a mutable object that runtime now owns.
/// </summary>
internal sealed class FletWorkerStep(FletValue value, bool done) : FletSharedObject
{
    public const string Name = FletTypeFacts.WorkerStep;

    public override string TypeName => Name;

    public override string DisplayText => Done ? "WorkerStep(done)" : $"WorkerStep({Value.ToDisplayString()})";

    public FletValue Value { get; } = value;

    public bool Done { get; } = done;
}
