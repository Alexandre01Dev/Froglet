using System.Collections;
using System.Runtime.InteropServices;

namespace Froglet.Runtime;

/// <summary>A Froglet list: an identity, its elements, and a version that iteration watches.</summary>
/// <remarks>
/// <para>
/// The elements live in an array this list owns, rather than in a <see cref="List{T}"/>. A wrapper would cost
/// its own object and, worse, a copy: both backends build the elements into an array before calling here —
/// the virtual machine off its stack, the typed IL with a <c>newarr</c> — so a list of three held two arrays
/// of identical content. <see cref="Adopt"/> takes that array instead of copying it, which brought a list of
/// three from 264 bytes to 136.
/// </para>
/// <para>
/// A list of Ints — the commonest list there is — keeps its elements as a <see cref="long"/> array, a third of
/// the 24 bytes a <see cref="FletValue"/> takes, so it grows as a <c>List&lt;long&gt;</c> grows. A list starts
/// that way when it is empty or built from Ints, and moves itself to the general array, once and for good,
/// the first time anything that is not an Int is stored in it. Every member behaves the same in either form;
/// only the typed IL tier reads the Int form directly.
/// </para>
/// <para>
/// A list is mutable, so it grows; <see cref="Values"/> is this list seen as a read-only view, which costs
/// nothing where returning a separate collection would.
/// </para>
/// </remarks>
internal sealed class FletList : IReadOnlyList<FletValue>
{
    private FletValue[]? _items;
    private long[]? _integers;
    private int _count;

    /// <summary>Builds a list from elements the caller keeps; they are copied into this list's own array.</summary>
    public FletList(long identity, IEnumerable<FletValue> values)
    {
        Identity = identity;
        if (values.TryGetNonEnumeratedCount(out int known))
        {
            if (known == 0)
            {
                _integers = [];
                return;
            }
            _items = new FletValue[known];
            foreach (FletValue value in values)
                _items[_count++] = value;
            return;
        }

        _integers = [];
        foreach (FletValue value in values)
            Add(value);
        Version = 0;
    }

    private FletList(long identity, FletValue[] ownedItems)
    {
        Identity = identity;
        if (ownedItems.Length == 0)
        {
            _integers = [];
            return;
        }
        _items = ownedItems;
        _count = ownedItems.Length;
    }

    private FletList(long identity, long[] ownedIntegers)
    {
        Identity = identity;
        _integers = ownedIntegers;
        _count = ownedIntegers.Length;
    }

    /// <summary>
    /// Builds a list over an array the caller gives up. The array must be freshly allocated and reachable
    /// from nowhere else, since this list writes through it.
    /// </summary>
    internal static FletList Adopt(long identity, FletValue[] ownedItems) => new(identity, ownedItems);

    /// <summary>Builds a list of Ints over an array the caller gives up, in the Int form.</summary>
    internal static FletList AdoptIntegers(long identity, long[] ownedIntegers) => new(identity, ownedIntegers);

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>Whether the elements are held as Ints, which the typed IL tier then reads directly.</summary>
    internal bool HoldsIntegers => _integers is not null;

    /// <summary>The Int at an index already checked against <see cref="Count"/>, in the Int form only.</summary>
    internal long GetIntegerUnchecked(int index) => _integers![index];

    /// <summary>Stores an Int at an index already checked against <see cref="Count"/>, in the Int form only.</summary>
    internal void SetIntegerUnchecked(int index, long value)
    {
        _integers![index] = value;
        Version++;
    }

    /// <summary>The element at an index already checked against <see cref="Count"/>.</summary>
    /// <remarks>The indexer's throwing bounds check keeps it from being inlined into generated code.</remarks>
    internal FletValue GetUnchecked(int index) =>
        _integers is { } integers ? FletValue.FromInteger(integers[index]) : _items![index];

    /// <summary>Stores an element at an index already checked against <see cref="Count"/>; a mutation.</summary>
    internal void SetUnchecked(int index, FletValue value)
    {
        Store(index, value);
        Version++;
    }

    /// <summary>Appends an Int, keeping the Int form if the list has it.</summary>
    /// <remarks>Split so the common case — room left, Int form — is small enough to inline.</remarks>
    internal void AddInteger(long value)
    {
        long[]? integers = _integers;
        if (integers is not null && _count < integers.Length)
        {
            integers[_count++] = value;
            Version++;
            return;
        }
        AddIntegerGrowing(value);
    }

    private void AddIntegerGrowing(long value)
    {
        if (_integers is null)
        {
            Add(FletValue.FromInteger(value));
            return;
        }
        if (_count == _integers.Length)
            Array.Resize(ref _integers, _integers.Length == 0 ? 4 : _integers.Length * 2);
        _integers[_count++] = value;
        Version++;
    }

    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return _integers is not null ? FletValue.FromInteger(_integers[index]) : _items![index];
        }
        set
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            Store(index, value);
            Version++;
        }
    }

    /// <summary>
    /// Stores what a native function wrote through the pointer it was given. Not a Froglet mutation: the
    /// version is unchanged, exactly as natively, where the library writes the list's own storage.
    /// </summary>
    internal void SetFromNative(int index, FletValue value)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        Store(index, value);
    }

    private void Store(int index, FletValue value)
    {
        if (_integers is not null)
        {
            if (value.Kind == FletValueKind.Integer)
            {
                _integers[index] = value.AsInteger();
                return;
            }
            Generalize();
        }
        _items![index] = value;
    }

    /// <summary>Moves an Int list to the general form, for good: something that is not an Int is arriving.</summary>
    private void Generalize()
    {
        long[] integers = _integers!;
        FletValue[] items = new FletValue[Math.Max(integers.Length, 4)];
        for (int index = 0; index < _count; index++)
            items[index] = FletValue.FromInteger(integers[index]);
        _items = items;
        _integers = null;
    }

    public IReadOnlyList<FletValue> Values => this;

    public void Add(FletValue value)
    {
        if (_integers is not null)
        {
            if (value.Kind == FletValueKind.Integer)
            {
                AddInteger(value.AsInteger());
                return;
            }
            Generalize();
        }
        EnsureRoom();
        _items![_count++] = value;
        Version++;
    }

    private void EnsureRoom()
    {
        if (_count < _items!.Length)
            return;
        Array.Resize(ref _items, _items.Length == 0 ? 4 : _items.Length * 2);
    }

    public IEnumerator<FletValue> GetEnumerator()
    {
        for (int index = 0; index < _count; index++)
            yield return this[index];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // Only Lists splice; active-path tracking permits shared sublists but rejects cycles.
    public bool TryAppendChildren(FletValue value)
    {
        Stack<(FletValue Value, bool Exit)> pending = new();
        HashSet<FletList> active = [];
        pending.Push((value, false));
        while (pending.TryPop(out var entry))
        {
            if (entry.Value.Kind == FletValueKind.Null)
                continue;
            if (entry.Value.Kind != FletValueKind.List)
            {
                // Adding to a new collection is a value-copy boundary for structs.
                FletValue item = entry.Value.Kind == FletValueKind.Object
                    ? entry.Value.AsObject().Owner.CopyValue(entry.Value)
                    : entry.Value;
                Add(item);
                continue;
            }
            FletList list = entry.Value.AsList();
            if (entry.Exit)
            {
                active.Remove(list);
                continue;
            }
            if (!active.Add(list))
                return false;
            pending.Push((entry.Value, true));
            for (int index = list.Count - 1; index >= 0; index--)
                pending.Push((list[index], false));
        }
        return true;
    }

    public FletValue RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        FletValue value = this[index];
        if (_integers is not null)
        {
            Array.Copy(_integers, index + 1, _integers, index, _count - index - 1);
            _count--;
        }
        else
        {
            Array.Copy(_items!, index + 1, _items!, index, _count - index - 1);
            // Cleared rather than left behind: a removed element must not keep what it referenced alive.
            _items![--_count] = default;
        }
        Version++;
        return value;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        if (_items is not null)
            Array.Clear(_items, 0, _count);
        _count = 0;
        Version++;
    }

    public bool Contains(FletValue value) => IndexOf(value) >= 0;

    public int IndexOf(FletValue value)
    {
        for (int index = 0; index < _count; index++)
        {
            if (this[index].Equals(value))
                return index;
        }

        return -1;
    }
}

/// <summary>
/// The insertion-ordered hash table behind <see cref="FletMap"/> and <see cref="FletSet"/>: entries sit in one
/// array in insertion order, and a dictionary maps each key to its slot.
/// </summary>
/// <remarks>
/// <para>
/// Removing a key leaves a tombstone in its slot rather than closing the gap, so removal costs one dictionary
/// removal instead of the linear shift a key list needed. Tombstones are reclaimed three ways, each amortised
/// constant: trailing ones are trimmed at once (a table used like a stack never holds any), the table compacts in
/// place when they outnumber the live entries, and an insertion that finds the array full compacts rather than
/// grows when at least a quarter of it is dead.
/// </para>
/// <para>
/// Iteration reads entries by logical index, so the first indexed read after a removal compacts the table; a
/// table that is not mutated during iteration (FLET2504) then reads each index in constant time. Compaction
/// moves entries but never changes <see cref="Version"/>: the order and the contents a program can observe are
/// unchanged.
/// </para>
/// </remarks>
internal abstract class FletOrderedTable<TPayload>
{
    private readonly Dictionary<FletValue, int> _slots = [];
    private Entry[] _entries = [];
    private int _used;

    private protected FletOrderedTable(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _slots.Count;

    public int Version { get; private set; }

    /// <summary>The slots handed out, live and dead: the length of the scanned prefix of the entry array.</summary>
    internal int UsedSlots => _used;

    public bool ContainsKey(FletValue key) => _slots.ContainsKey(key);

    public FletValue GetKeyAt(int index)
    {
        if ((uint)index >= (uint)_slots.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (_used != _slots.Count)
            Compact();
        return _entries[index].Key;
    }

    private protected bool TryGetPayload(FletValue key, out TPayload payload)
    {
        if (_slots.TryGetValue(key, out int slot))
        {
            payload = _entries[slot].Payload;
            return true;
        }

        payload = default!;
        return false;
    }

    /// <summary>
    /// Stores a key, appending it when it is new. Returns whether it was new; an existing key keeps its slot and
    /// takes the payload only when <paramref name="replacePayload"/> is set.
    /// </summary>
    private protected bool Store(FletValue key, TPayload payload, bool replacePayload)
    {
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_slots, key, out bool exists);
        if (exists)
        {
            if (replacePayload)
                _entries[slot].Payload = payload;
            return false;
        }

        // Making room may compact, which rewrites the slots of live keys; it never adds or removes a dictionary
        // entry, so the reference to the new key's slot stays valid.
        if (_used == _entries.Length)
            MakeRoom();
        slot = _used;
        _entries[_used++] = new Entry { Key = key, Payload = payload, IsLive = true };
        return true;
    }

    private protected void Touch() => Version++;

    private protected bool RemoveKey(FletValue key)
    {
        if (!_slots.Remove(key, out int slot))
            return false;

        _entries[slot] = default;
        while (_used > 0 && !_entries[_used - 1].IsLive)
            _used--;
        if ((_used - _slots.Count) * 2 > _used)
            Compact();
        Version++;
        return true;
    }

    public void Clear()
    {
        if (_slots.Count == 0)
            return;

        _slots.Clear();
        Array.Clear(_entries, 0, _used);
        _used = 0;
        Version++;
    }

    /// <summary>Visits the live entries in insertion order; for display and host code, not for hot paths.</summary>
    private protected IEnumerable<(FletValue Key, TPayload Payload)> LiveEntries()
    {
        int version = Version;
        for (int slot = 0; slot < _used; slot++)
        {
            if (version != Version)
                throw new InvalidOperationException("The collection was modified while it was being read.");
            if (_entries[slot].IsLive)
                yield return (_entries[slot].Key, _entries[slot].Payload);
        }
    }

    private void MakeRoom()
    {
        int dead = _used - _slots.Count;
        if (dead > 0 && dead * 4 >= _used)
        {
            Compact();
            return;
        }

        Array.Resize(ref _entries, _entries.Length == 0 ? 4 : _entries.Length * 2);
    }

    private void Compact()
    {
        int write = 0;
        for (int read = 0; read < _used; read++)
        {
            if (!_entries[read].IsLive)
                continue;
            if (read != write)
            {
                _entries[write] = _entries[read];
                CollectionsMarshal.GetValueRefOrNullRef(_slots, _entries[write].Key) = write;
            }
            write++;
        }

        Array.Clear(_entries, write, _used - write);
        _used = write;
    }

    // A cleared entry is a tombstone: default leaves IsLive false and drops both references.
    private struct Entry
    {
        public FletValue Key;
        public TPayload Payload;
        public bool IsLive;
    }
}

/// <summary>An insertion-ordered map: Python's dict, or Java's LinkedHashMap.</summary>
internal sealed class FletMap : FletOrderedTable<FletValue>
{
    public FletMap(long identity, IEnumerable<KeyValuePair<FletValue, FletValue>> entries)
        : base(identity)
    {
        foreach (KeyValuePair<FletValue, FletValue> entry in entries)
            Set(entry.Key, entry.Value);
    }

    public IEnumerable<KeyValuePair<FletValue, FletValue>> Entries
    {
        get
        {
            foreach ((FletValue key, FletValue value) in LiveEntries())
                yield return new KeyValuePair<FletValue, FletValue>(key, value);
        }
    }

    public bool TryGetValue(FletValue key, out FletValue value) => TryGetPayload(key, out value);

    /// <summary>Stores a value for a key. Every store moves the version, a replaced value included.</summary>
    public void Set(FletValue key, FletValue value)
    {
        Store(key, value, replacePayload: true);
        Touch();
    }

    public bool Remove(FletValue key) => RemoveKey(key);
}

/// <summary>
/// An insertion-ordered hash set. Members compare and hash exactly as Map keys do: by identity for objects and
/// mutable collections, by content for records, enums, strings and numbers.
/// </summary>
internal sealed class FletSet : FletOrderedTable<FletSet.NoPayload>
{
    public FletSet(long identity)
        : base(identity)
    {
    }

    public IEnumerable<FletValue> Values
    {
        get
        {
            foreach ((FletValue key, NoPayload _) in LiveEntries())
                yield return key;
        }
    }

    public bool Contains(FletValue value) => ContainsKey(value);

    /// <summary>
    /// Adds a value and returns whether it was absent. Adding a present value changes nothing, so it does not
    /// move the version and is not a mutation during iteration.
    /// </summary>
    public bool Add(FletValue value)
    {
        if (!Store(value, default, replacePayload: false))
            return false;
        Touch();
        return true;
    }

    public bool Remove(FletValue value) => RemoveKey(value);

    internal readonly struct NoPayload;
}
