using System.Runtime.CompilerServices;

namespace Froglet.Runtime;

/// <summary>
/// A slot map with generational handles, the game-engine standard for entities, particles and anything that is
/// created and destroyed while other code holds references to it.
/// </summary>
/// <remarks>
/// <para>
/// <c>insert</c> returns a handle: an <c>Int</c> packing a slot index (the low 32 bits) and that slot's generation
/// (the 31 bits above it). <c>get</c>, <c>set</c>, <c>contains</c> and <c>remove</c> by handle are O(1): they decode
/// the slot and compare generations. Removing an item bumps its slot's generation, so a handle kept after the removal
/// no longer matches and is detected as stale, rather than silently reaching whatever item reuses the slot. Freed
/// slots are reused through a free list; a slot whose generation would wrap is retired instead, so a handle can never
/// come back to life. Generations start at 1, so no handle is ever 0, which programs can use as "no handle".
/// </para>
/// <para>
/// The values live in one dense array, so iteration is a straight walk with no holes. Removal moves the last value
/// into the hole (swap-remove), which keeps it O(1) and the array dense, and changes the iteration order:
/// iteration order is insertion order only until the first removal. <c>handleAt(i)</c> gives the handle of the
/// i-th value of that order. Each value costs 40 bytes: the value itself, its slot number, and the slot's generation,
/// dense position and free-list link.
/// </para>
/// </remarks>
internal sealed class FletSlotMap
{
    private const int Retired = -2;
    private const int Free = -1;

    // The last generation a slot reaches before it retires: 31 bits, so a packed handle is always a positive Int.
    private const uint LastGeneration = int.MaxValue;

    // Per slot.
    private uint[] _generations = [];
    private int[] _densePositions = [];
    private int[] _nextFree = [];
    private int _slotCount;
    private int _freeHead = -1;

    // Per value, dense. While every value is an Int they are held as longs, which the collector need not follow on
    // every move; the first other value moves them to _values for good.
    private FletValue[] _values = [];
    private long[] _integers = [];
    private bool _general;
    private int[] _slotOfValue = [];
    private int _count;

    public FletSlotMap(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>The value at a dense position, in iteration order. The caller checks the bounds.</summary>
    public FletValue this[int position] => _general ? _values[position] : FletValue.FromInteger(_integers[position]);

    public IEnumerable<FletValue> Values
    {
        get
        {
            int version = Version;
            for (int position = 0; position < _count; position++)
            {
                if (version != Version)
                    throw new InvalidOperationException("The SlotMap was modified while it was being read.");
                yield return this[position];
            }
        }
    }

    /// <summary>Adds a value and returns its handle. O(1) amortised: it grows its arrays only when full.</summary>
    public long Insert(FletValue value)
    {
        if (!_general)
        {
            if (value.Kind == FletValueKind.Integer)
                return InsertInteger(value.RawBits);
            Generalize();
        }
        int slot = TakeSlot();
        if (_count == _values.Length)
            GrowValues();
        _values[_count] = value;
        return Place(slot);
    }

    /// <summary><see cref="Insert"/> of an Int.</summary>
    public long InsertInteger(long value)
    {
        if (_general)
            return Insert(FletValue.FromInteger(value));
        int slot = TakeSlot();
        if (_count == _integers.Length)
            GrowValues();
        _integers[_count] = value;
        return Place(slot);
    }

    private int TakeSlot()
    {
        int slot;
        if (_freeHead >= 0)
        {
            slot = _freeHead;
            _freeHead = _nextFree[slot];
        }
        else
        {
            if (_slotCount == _generations.Length)
                GrowSlots();
            slot = _slotCount++;
            _generations[slot] = 1;
        }
        return slot;
    }

    // The value is already at the end of the dense array.
    private long Place(int slot)
    {
        _slotOfValue[_count] = slot;
        _densePositions[slot] = _count;
        _count++;
        Version++;
        return MakeHandle(slot, _generations[slot]);
    }

    public bool TryGet(long handle, out FletValue value)
    {
        if (TryResolve(handle, out int slot))
        {
            value = this[_densePositions[slot]];
            return true;
        }
        value = FletValue.Null;
        return false;
    }

    /// <summary>
    /// <see cref="TryGet"/> while every value is an Int (<see cref="HoldsIntegers"/>); false for a stale handle and
    /// in the general form, where the caller asks <see cref="TryGet"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetInteger(long handle, out long value)
    {
        if (!_general && TryResolve(handle, out int slot))
        {
            value = _integers[_densePositions[slot]];
            return true;
        }
        value = 0;
        return false;
    }

    /// <summary>Whether every value is an Int, held as a long: what <see cref="TryGetInteger"/> reads.</summary>
    internal bool HoldsIntegers => !_general;

    public bool Contains(long handle) => TryResolve(handle, out _);

    /// <summary>Replaces the value a live handle names; false, and nothing changes, for a stale handle.</summary>
    public bool Set(long handle, FletValue value)
    {
        if (!TryResolve(handle, out int slot))
            return false;
        int position = _densePositions[slot];
        if (!_general)
        {
            if (value.Kind == FletValueKind.Integer)
            {
                _integers[position] = value.RawBits;
                Version++;
                return true;
            }
            Generalize();
        }
        _values[position] = value;
        Version++;
        return true;
    }

    /// <summary>Removes the value a live handle names, in O(1); false for a stale handle.</summary>
    public bool Remove(long handle)
    {
        if (!TryResolve(handle, out int slot))
            return false;

        int position = _densePositions[slot];
        int last = _count - 1;
        if (position != last)
        {
            if (_general)
                _values[position] = _values[last];
            else
                _integers[position] = _integers[last];
            int movedSlot = _slotOfValue[last];
            _slotOfValue[position] = movedSlot;
            _densePositions[movedSlot] = position;
        }
        if (_general)
            _values[last] = default;
        _count--;
        Release(slot);
        Version++;
        return true;
    }

    /// <summary>The handle of the value at a dense position, in iteration order. The caller checks the bounds.</summary>
    public long HandleAt(int position)
    {
        int slot = _slotOfValue[position];
        return MakeHandle(slot, _generations[slot]);
    }

    /// <summary>Removes everything; every handle given out so far becomes stale.</summary>
    public void Clear()
    {
        if (_count == 0)
            return;
        for (int position = 0; position < _count; position++)
            Release(_slotOfValue[position]);
        if (_general)
            Array.Clear(_values, 0, _count);
        _count = 0;
        Version++;
    }

    /// <summary>Whether a handle names a live value, and its slot when it does.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryResolve(long handle, out int slot)
    {
        slot = (int)(handle & 0xFFFFFFFF);
        uint generation = (uint)((ulong)handle >> 32);
        return handle > 0 && (uint)slot < (uint)_slotCount && generation != 0 &&
            _generations[slot] == generation && _densePositions[slot] >= 0;
    }

    private void Release(int slot)
    {
        if (_generations[slot] == LastGeneration)
        {
            // Wrapping would bring back handles that were handed out two billion removals ago.
            _densePositions[slot] = Retired;
            return;
        }
        _generations[slot]++;
        _densePositions[slot] = Free;
        _nextFree[slot] = _freeHead;
        _freeHead = slot;
    }

    private static long MakeHandle(int slot, uint generation) => (long)((ulong)generation << 32 | (uint)slot);

    private void GrowSlots()
    {
        int size = _generations.Length == 0 ? 4 : _generations.Length * 2;
        Array.Resize(ref _generations, size);
        Array.Resize(ref _densePositions, size);
        Array.Resize(ref _nextFree, size);
    }

    private void GrowValues()
    {
        int size = _slotOfValue.Length == 0 ? 4 : _slotOfValue.Length * 2;
        if (_general)
            Array.Resize(ref _values, size);
        else
            Array.Resize(ref _integers, size);
        Array.Resize(ref _slotOfValue, size);
    }

    private void Generalize()
    {
        FletValue[] values = new FletValue[_slotOfValue.Length];
        for (int position = 0; position < _count; position++)
            values[position] = FletValue.FromInteger(_integers[position]);
        _values = values;
        _integers = [];
        _general = true;
    }

    /// <summary>The structural state, for tests: slots in use, free slots and retired slots.</summary>
    internal (int Slots, int Free, int Retired) DescribeSlots()
    {
        int free = 0;
        int retired = 0;
        for (int slot = 0; slot < _slotCount; slot++)
        {
            if (_densePositions[slot] == Free)
                free++;
            else if (_densePositions[slot] == Retired)
                retired++;
        }
        return (_slotCount, free, retired);
    }

    /// <summary>Forces a slot's generation, so tests can reach the retirement edge without two billion removals.</summary>
    internal void SetGenerationForTest(int slot, uint generation) => _generations[slot] = generation;
}
