using System.Globalization;

namespace Froglet.Runtime;

/// <summary>
/// A double-ended queue over a ring buffer: constant-time pushes and pops at both ends, constant-time indexing.
/// It is also Froglet's queue (push at the back, pop at the front).
/// </summary>
/// <remarks>
/// The buffer doubles when full and never shrinks, like <see cref="FletList"/>. A popped slot is cleared at
/// once, so a drained deque holds no stale references. Every structural change and every indexed write moves
/// <see cref="Version"/>, which is what FLET2504 checks during iteration.
/// </remarks>
internal sealed class FletDeque
{
    private FletValue[] _items = [];
    private int _head;
    private int _count;

    public FletDeque(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>The element at a logical position, 0 being the front. The caller checks the bounds.</summary>
    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return _items[Physical(index)];
        }
        set
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            _items[Physical(index)] = value;
            Version++;
        }
    }

    public FletValue Front => this[0];

    public FletValue Back => this[_count - 1];

    public IEnumerable<FletValue> Values
    {
        get
        {
            int version = Version;
            for (int index = 0; index < _count; index++)
            {
                if (version != Version)
                    throw new InvalidOperationException("The Deque was modified while it was being read.");
                yield return _items[Physical(index)];
            }
        }
    }

    public void PushBack(FletValue value)
    {
        EnsureRoom();
        _items[Physical(_count)] = value;
        _count++;
        Version++;
    }

    public void PushFront(FletValue value)
    {
        EnsureRoom();
        _head = _head == 0 ? _items.Length - 1 : _head - 1;
        _items[_head] = value;
        _count++;
        Version++;
    }

    /// <summary>Removes and returns the front element. The caller checks that the deque is not empty.</summary>
    public FletValue PopFront()
    {
        if (_count == 0)
            throw new InvalidOperationException("The Deque is empty.");
        FletValue value = _items[_head];
        _items[_head] = default;
        _head = _head + 1 == _items.Length ? 0 : _head + 1;
        _count--;
        if (_count == 0)
            _head = 0;
        Version++;
        return value;
    }

    /// <summary>Removes and returns the back element. The caller checks that the deque is not empty.</summary>
    public FletValue PopBack()
    {
        if (_count == 0)
            throw new InvalidOperationException("The Deque is empty.");
        int slot = Physical(_count - 1);
        FletValue value = _items[slot];
        _items[slot] = default;
        _count--;
        if (_count == 0)
            _head = 0;
        Version++;
        return value;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        int firstRun = Math.Min(_count, _items.Length - _head);
        Array.Clear(_items, _head, firstRun);
        Array.Clear(_items, 0, _count - firstRun);
        _head = 0;
        _count = 0;
        Version++;
    }

    private int Physical(int index)
    {
        int slot = _head + index;
        return slot >= _items.Length ? slot - _items.Length : slot;
    }

    private void EnsureRoom()
    {
        if (_count < _items.Length)
            return;

        FletValue[] grown = new FletValue[_items.Length == 0 ? 4 : _items.Length * 2];
        int firstRun = Math.Min(_count, _items.Length - _head);
        Array.Copy(_items, _head, grown, 0, firstRun);
        Array.Copy(_items, 0, grown, firstRun, _count - firstRun);
        _items = grown;
        _head = 0;
    }
}

/// <summary>
/// A binary min-heap of items keyed by a numeric priority: the lowest priority pops first.
/// </summary>
/// <remarks>
/// <para>
/// Ties pop in insertion order (first in, first out). Each push takes a sequence number from a per-queue counter
/// and the heap orders by (priority, sequence), so the order is total and deterministic: two runs that push the
/// same items pop them identically, which replays and lockstep simulation rely on. It costs eight bytes per entry.
/// </para>
/// <para>
/// Priorities are stored as <see cref="double"/> and compared exactly as Froglet's <c>&lt;</c> compares two
/// numbers, which reads both as Float. NaN is refused at the push, because it is unordered and would break the
/// heap invariant silently.
/// </para>
/// </remarks>
internal sealed class FletPriorityQueue
{
    private Entry[] _entries = [];
    private int _count;
    private long _nextSequence;

    public FletPriorityQueue(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    /// <summary>The item that pops next. The caller checks that the queue is not empty.</summary>
    public FletValue Peek()
    {
        if (_count == 0)
            throw new InvalidOperationException("The PriorityQueue is empty.");
        return _entries[0].Item;
    }

    public void Push(FletValue item, double priority)
    {
        if (double.IsNaN(priority))
            throw new ArgumentOutOfRangeException(nameof(priority), "A priority cannot be NaN.");
        if (_count == _entries.Length)
            Array.Resize(ref _entries, _entries.Length == 0 ? 4 : _entries.Length * 2);

        Entry entry = new(item, priority, _nextSequence++);
        int index = _count++;
        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            if (!Precedes(entry, _entries[parent]))
                break;
            _entries[index] = _entries[parent];
            index = parent;
        }
        _entries[index] = entry;
    }

    /// <summary>Removes and returns the item with the lowest priority. The caller checks it is not empty.</summary>
    public FletValue Pop()
    {
        if (_count == 0)
            throw new InvalidOperationException("The PriorityQueue is empty.");

        FletValue result = _entries[0].Item;
        int last = --_count;
        Entry moved = _entries[last];
        _entries[last] = default;
        if (last > 0)
        {
            int index = 0;
            while (true)
            {
                int child = index * 2 + 1;
                if (child >= last)
                    break;
                if (child + 1 < last && Precedes(_entries[child + 1], _entries[child]))
                    child++;
                if (!Precedes(_entries[child], moved))
                    break;
                _entries[index] = _entries[child];
                index = child;
            }
            _entries[index] = moved;
        }
        if (_count == 0)
            _nextSequence = 0;
        return result;
    }

    public void Clear()
    {
        if (_count == 0)
            return;
        Array.Clear(_entries, 0, _count);
        _count = 0;
        _nextSequence = 0;
    }

    /// <summary>The entries in the order they would pop, with their priorities; for display, not hot paths.</summary>
    internal IEnumerable<(FletValue Item, double Priority)> InPopOrder()
    {
        Entry[] ordered = _entries[.._count];
        Array.Sort(ordered, static (left, right) => Precedes(left, right) ? -1 : Precedes(right, left) ? 1 : 0);
        foreach (Entry entry in ordered)
            yield return (entry.Item, entry.Priority);
    }

    internal static string FormatPriority(double priority) =>
        priority.ToString("G", CultureInfo.InvariantCulture);

    // Push refuses NaN, so CompareTo orders exactly as < and == would; equal priorities pop in push order.
    private static bool Precedes(in Entry left, in Entry right)
    {
        int order = left.Priority.CompareTo(right.Priority);
        return order < 0 || (order == 0 && left.Sequence < right.Sequence);
    }

    private readonly record struct Entry(FletValue Item, double Priority, long Sequence);
}
