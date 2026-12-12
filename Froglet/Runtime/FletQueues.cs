using System.Globalization;
using System.Runtime.CompilerServices;

namespace Froglet.Runtime;

/// <summary>
/// A double-ended queue over a ring buffer: constant-time pushes and pops at both ends, constant-time indexing.
/// It is also Froglet's queue (push at the back, pop at the front).
/// </summary>
/// <remarks>
/// <para>
/// The buffer doubles when full and never shrinks, like <see cref="FletList"/>. A popped slot is cleared at
/// once, so a drained deque holds no stale references. Every structural change and every indexed write moves
/// <see cref="Version"/>, which is what FLET2504 checks during iteration.
/// </para>
/// <para>
/// Like a list, a deque holds its elements in one of two forms: as longs while every element is an Int (an empty
/// deque starts there), and as values from the first element that is not an Int on, for good. The form is a
/// representation only: every member reads and writes the same values in both.
/// </para>
/// </remarks>
internal sealed class FletDeque
{
    private FletValue[] _items = [];
    private long[] _integers = [];
    private bool _general;
    private int _head;
    private int _count;

    public FletDeque(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>Whether the elements are held as longs: every one of them is an Int.</summary>
    internal bool HoldsIntegers => !_general;

    /// <summary>The element at a logical position, 0 being the front. The caller checks the bounds.</summary>
    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            int slot = Physical(index);
            return _general ? _items[slot] : FletValue.FromInteger(_integers[slot]);
        }
        set
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (!_general && value.Kind != FletValueKind.Integer)
                Generalize();
            int slot = Physical(index);
            if (_general)
                _items[slot] = value;
            else
                _integers[slot] = value.RawBits;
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
                int slot = Physical(index);
                yield return _general ? _items[slot] : FletValue.FromInteger(_integers[slot]);
            }
        }
    }

    public void PushBack(FletValue value)
    {
        if (!_general)
        {
            if (value.Kind == FletValueKind.Integer)
            {
                PushBackInteger(value.RawBits);
                return;
            }
            Generalize();
        }
        EnsureRoom();
        _items[Physical(_count)] = value;
        _count++;
        Version++;
    }

    public void PushFront(FletValue value)
    {
        if (!_general)
        {
            if (value.Kind == FletValueKind.Integer)
            {
                PushFrontInteger(value.RawBits);
                return;
            }
            Generalize();
        }
        EnsureRoom();
        _head = _head == 0 ? _items.Length - 1 : _head - 1;
        _items[_head] = value;
        _count++;
        Version++;
    }

    /// <summary><see cref="PushBack"/> of an Int, held as a long while the deque holds only Ints.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PushBackInteger(long value)
    {
        long[] integers = _integers;
        int count = _count;
        if (_general || count == integers.Length)
        {
            PushIntegerSlowly(value, front: false);
            return;
        }
        int slot = _head + count;
        if (slot >= integers.Length)
            slot -= integers.Length;
        integers[slot] = value;
        _count = count + 1;
        Version++;
    }

    /// <summary><see cref="PushFront"/> of an Int, held as a long while the deque holds only Ints.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PushFrontInteger(long value)
    {
        long[] integers = _integers;
        int count = _count;
        if (_general || count == integers.Length)
        {
            PushIntegerSlowly(value, front: true);
            return;
        }
        int head = (_head == 0 ? integers.Length : _head) - 1;
        integers[head] = value;
        _head = head;
        _count = count + 1;
        Version++;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PushIntegerSlowly(long value, bool front)
    {
        if (_general)
        {
            if (front)
                PushFront(FletValue.FromInteger(value));
            else
                PushBack(FletValue.FromInteger(value));
            return;
        }
        GrowIntegers();
        if (front)
            PushFrontInteger(value);
        else
            PushBackInteger(value);
    }

    /// <summary>Removes and returns the front element. The caller checks that the deque is not empty.</summary>
    public FletValue PopFront()
    {
        if (_count == 0)
            throw new InvalidOperationException("The Deque is empty.");
        if (!_general)
            return FletValue.FromInteger(PopFrontInteger());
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
        if (!_general)
            return FletValue.FromInteger(PopBackInteger());
        int slot = Physical(_count - 1);
        FletValue value = _items[slot];
        _items[slot] = default;
        _count--;
        if (_count == 0)
            _head = 0;
        Version++;
        return value;
    }

    /// <summary>
    /// <see cref="PopFront"/> in the Int form only (<see cref="HoldsIntegers"/>), on a deque the caller checked is not
    /// empty.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long PopFrontInteger()
    {
        long[] integers = _integers;
        int head = _head;
        long value = integers[head];
        int count = _count - 1;
        head++;
        _head = count == 0 || head == integers.Length ? 0 : head;
        _count = count;
        Version++;
        return value;
    }

    /// <summary>
    /// <see cref="PopBack"/> in the Int form only (<see cref="HoldsIntegers"/>), on a deque the caller checked is not
    /// empty.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long PopBackInteger()
    {
        long[] integers = _integers;
        int count = _count - 1;
        int slot = _head + count;
        if (slot >= integers.Length)
            slot -= integers.Length;
        long value = integers[slot];
        _count = count;
        if (count == 0)
            _head = 0;
        Version++;
        return value;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        if (_general)
        {
            int firstRun = Math.Min(_count, _items.Length - _head);
            Array.Clear(_items, _head, firstRun);
            Array.Clear(_items, 0, _count - firstRun);
        }
        _head = 0;
        _count = 0;
        Version++;
    }

    private int Physical(int index)
    {
        int slot = _head + index;
        int capacity = _general ? _items.Length : _integers.Length;
        return slot >= capacity ? slot - capacity : slot;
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

    private long[] GrowIntegers()
    {
        long[] grown = new long[_integers.Length == 0 ? 4 : _integers.Length * 2];
        int firstRun = Math.Min(_count, _integers.Length - _head);
        Array.Copy(_integers, _head, grown, 0, firstRun);
        Array.Copy(_integers, 0, grown, firstRun, _count - firstRun);
        _integers = grown;
        _head = 0;
        return grown;
    }

    /// <summary>Moves the elements to the general form, in place: the same positions, the same capacity.</summary>
    private void Generalize()
    {
        FletValue[] items = new FletValue[_integers.Length];
        for (int index = 0; index < _count; index++)
        {
            int slot = Physical(index);
            items[slot] = FletValue.FromInteger(_integers[slot]);
        }
        _items = items;
        _integers = [];
        _general = true;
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
    // While every item pushed is an Int, the heap holds IntegerEntry, which has no reference for the collector to
    // follow on every move; the first other item moves the heap to Entry for good.
    private Entry[] _entries = [];
    private IntegerEntry[] _integers = [];
    private bool _general;
    private int _count;
    private long _nextSequence;

    public FletPriorityQueue(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    /// <summary>Whether every item is an Int, held as a long: what <see cref="PopInteger"/> needs.</summary>
    internal bool HoldsIntegers => !_general;

    /// <summary>The item that pops next. The caller checks that the queue is not empty.</summary>
    public FletValue Peek()
    {
        if (_count == 0)
            throw new InvalidOperationException("The PriorityQueue is empty.");
        return _general ? _entries[0].Item : FletValue.FromInteger(_integers[0].Item);
    }

    public void Push(FletValue item, double priority)
    {
        if (double.IsNaN(priority))
            throw new ArgumentOutOfRangeException(nameof(priority), "A priority cannot be NaN.");
        if (!_general)
        {
            if (item.Kind == FletValueKind.Integer)
            {
                PushInteger(item.RawBits, priority);
                return;
            }
            Generalize();
        }
        if (_count == _entries.Length)
            Array.Resize(ref _entries, _entries.Length == 0 ? 4 : _entries.Length * 2);

        Entry entry = new(item, priority, _nextSequence++);
        int index = _count++;
        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            if (!Precedes(entry.Priority, entry.Sequence, _entries[parent].Priority, _entries[parent].Sequence))
                break;
            _entries[index] = _entries[parent];
            index = parent;
        }
        _entries[index] = entry;
    }

    /// <summary><see cref="Push"/> of an Int item, with a priority the caller checked is not NaN.</summary>
    public void PushInteger(long item, double priority)
    {
        if (_general)
        {
            Push(FletValue.FromInteger(item), priority);
            return;
        }
        if (_count == _integers.Length)
            Array.Resize(ref _integers, _integers.Length == 0 ? 4 : _integers.Length * 2);

        IntegerEntry[] heap = _integers;
        long sequence = _nextSequence++;
        int index = _count++;
        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            ref IntegerEntry above = ref heap[parent];
            if (!Precedes(priority, sequence, above.Priority, above.Sequence))
                break;
            heap[index] = above;
            index = parent;
        }
        heap[index] = new IntegerEntry(item, priority, sequence);
    }

    /// <summary>Removes and returns the item with the lowest priority. The caller checks it is not empty.</summary>
    public FletValue Pop()
    {
        if (_count == 0)
            throw new InvalidOperationException("The PriorityQueue is empty.");
        if (!_general)
            return FletValue.FromInteger(PopInteger());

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
                if (child + 1 < last && Precedes(in _entries[child + 1], in _entries[child]))
                    child++;
                if (!Precedes(in _entries[child], in moved))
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

    /// <summary>
    /// <see cref="Pop"/> in the Int form only (<see cref="HoldsIntegers"/>), on a queue the caller checked is not
    /// empty.
    /// </summary>
    public long PopInteger()
    {
        IntegerEntry[] heap = _integers;
        long result = heap[0].Item;
        int last = --_count;
        if (last > 0)
        {
            IntegerEntry moved = heap[last];
            int index = 0;
            while (true)
            {
                int child = index * 2 + 1;
                if (child >= last)
                    break;
                if (child + 1 < last && Precedes(heap[child + 1].Priority, heap[child + 1].Sequence,
                        heap[child].Priority, heap[child].Sequence))
                {
                    child++;
                }
                if (!Precedes(heap[child].Priority, heap[child].Sequence, moved.Priority, moved.Sequence))
                    break;
                heap[index] = heap[child];
                index = child;
            }
            heap[index] = moved;
        }
        else
        {
            _nextSequence = 0;
        }
        return result;
    }

    public void Clear()
    {
        if (_count == 0)
            return;
        if (_general)
            Array.Clear(_entries, 0, _count);
        _count = 0;
        _nextSequence = 0;
    }

    /// <summary>The entries in the order they would pop, with their priorities; for display, not hot paths.</summary>
    internal IEnumerable<(FletValue Item, double Priority)> InPopOrder()
    {
        Entry[] ordered = _general ? _entries[.._count] : [.. _integers[.._count].Select(entry => entry.General)];
        Array.Sort(ordered, static (left, right) => Precedes(left, right) ? -1 : Precedes(right, left) ? 1 : 0);
        foreach (Entry entry in ordered)
            yield return (entry.Item, entry.Priority);
    }

    internal static string FormatPriority(double priority) =>
        FletFloatText.Shortest(priority);

    private void Generalize()
    {
        Entry[] entries = new Entry[_integers.Length];
        for (int index = 0; index < _count; index++)
            entries[index] = _integers[index].General;
        _entries = entries;
        _integers = [];
        _general = true;
    }

    private static bool Precedes(in Entry left, in Entry right) =>
        Precedes(left.Priority, left.Sequence, right.Priority, right.Sequence);

    // Push refuses NaN, so < and == order the priorities totally; equal priorities pop in push order.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Precedes(double leftPriority, long leftSequence, double rightPriority, long rightSequence) =>
        leftPriority < rightPriority || (leftPriority == rightPriority && leftSequence < rightSequence);

    private readonly record struct Entry(FletValue Item, double Priority, long Sequence);

    private readonly record struct IntegerEntry(long Item, double Priority, long Sequence)
    {
        public Entry General => new(FletValue.FromInteger(Item), Priority, Sequence);
    }
}
