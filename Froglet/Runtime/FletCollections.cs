using System.Collections;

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

    /// <summary>
    /// The slice of this list from <paramref name="start"/> toward <paramref name="end"/> (excluded) by
    /// <paramref name="step"/>, bounds already normalized by the caller: a new list, in this list's form (a list of
    /// Ints slices into a list of Ints), over one array of exactly the slice's length. The virtual machine and the IL
    /// both slice through here: the IL grew a List and copied it (about three times the slice), and both turned a list
    /// of Ints into one of tagged values.
    /// </summary>
    internal FletList Slice(long identity, long start, long end, long step)
    {
        // Counted, not walked: start + i * step for i in [0, count). A step as large as a long gives one element, and
        // the quotients below cannot overflow (the bounds are within [-1, Count]).
        long count = step > 0
            ? (start < end ? 1 + (end - 1 - start) / step : 0)
            : (start > end ? 1 + (start - end - 1) / -Math.Max(step, -long.MaxValue) : 0);
        if (_integers is { } integers)
        {
            if (count == 0)
                return AdoptIntegers(identity, []);
            var slice = new long[count];
            if (step == 1)
                Array.Copy(integers, start, slice, 0, count);
            else
                for (long i = 0, index = start; i < count; i++, index += step)
                    slice[i] = integers[index];
            return AdoptIntegers(identity, slice);
        }

        var items = count == 0 ? [] : new FletValue[count];
        if (step == 1 && count > 0)
            Array.Copy(_items!, start, items, 0, count);
        else
            for (long i = 0, index = start; i < count; i++, index += step)
                items[i] = _items![index];
        return Adopt(identity, items);
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>Whether the elements are held as Ints, which the typed IL tier then reads directly.</summary>
    internal bool HoldsIntegers => _integers is not null;

    /// <summary>The elements of the Int form, for a bulk copy; empty in the general form.</summary>
    internal ReadOnlySpan<long> IntegerSpan => _integers is { } integers ? integers.AsSpan(0, _count) : default;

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

    /// <summary>
    /// Removes the elements from <paramref name="length"/> on, moving the version once; false, changing nothing,
    /// when the list is no longer than that.
    /// </summary>
    internal bool Truncate(int length)
    {
        if (length >= _count)
            return false;
        // Cleared rather than left behind, as RemoveAt does: a removed element must not keep what it referenced alive.
        if (_items is not null)
            Array.Clear(_items, length, _count - length);
        _count = length;
        Version++;
        return true;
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

    /// <summary>
    /// Sorts a list in the Int form in place, ascending, and moves the version (List.sort, FletListSort). Equal Ints
    /// are indistinguishable, so an unstable sort orders them exactly as the stable one would.
    /// </summary>
    internal void SortIntegers()
    {
        Array.Sort(_integers!, 0, _count);
        Version++;
    }

    /// <summary>
    /// Writes <paramref name="ordered"/> — this list's own elements, sorted — over them, and moves the version once
    /// (List.sort, FletListSort). It holds exactly <see cref="Count"/> values, so a list in the Int form stays in it.
    /// </summary>
    internal void StoreSorted(ReadOnlySpan<FletValue> ordered)
    {
        if (ordered.Length != _count)
            throw new ArgumentException("A sorted list must hold the list's own elements.", nameof(ordered));
        for (int index = 0; index < ordered.Length; index++)
            Store(index, ordered[index]);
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
