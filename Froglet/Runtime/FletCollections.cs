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
/// A list is mutable, so it grows; <see cref="Values"/> is this list seen as a read-only view, which costs
/// nothing where returning a separate collection would.
/// </para>
/// </remarks>
internal sealed class FletList : IReadOnlyList<FletValue>
{
    private FletValue[] _items;
    private int _count;

    /// <summary>Builds a list from elements the caller keeps; they are copied into this list's own array.</summary>
    public FletList(long identity, IEnumerable<FletValue> values)
    {
        Identity = identity;
        if (values.TryGetNonEnumeratedCount(out int known))
        {
            _items = known == 0 ? [] : new FletValue[known];
            foreach (FletValue value in values)
                _items[_count++] = value;
            return;
        }

        _items = [];
        foreach (FletValue value in values)
        {
            EnsureRoom();
            _items[_count++] = value;
        }
    }

    private FletList(long identity, FletValue[] ownedItems)
    {
        Identity = identity;
        _items = ownedItems;
        _count = ownedItems.Length;
    }

    /// <summary>
    /// Builds a list over an array the caller gives up. The array must be freshly allocated and reachable
    /// from nowhere else, since this list writes through it.
    /// </summary>
    internal static FletList Adopt(long identity, FletValue[] ownedItems) => new(identity, ownedItems);

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return _items[index];
        }
        set
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            _items[index] = value;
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
        _items[index] = value;
    }

    public IReadOnlyList<FletValue> Values => this;

    public void Add(FletValue value)
    {
        EnsureRoom();
        _items[_count++] = value;
        Version++;
    }

    private void EnsureRoom()
    {
        if (_count < _items.Length)
            return;
        Array.Resize(ref _items, _items.Length == 0 ? 4 : _items.Length * 2);
    }

    public IEnumerator<FletValue> GetEnumerator()
    {
        for (int index = 0; index < _count; index++)
            yield return _items[index];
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
        FletValue value = _items[index];
        Array.Copy(_items, index + 1, _items, index, _count - index - 1);
        // Cleared rather than left behind: a removed element must not keep what it referenced alive.
        _items[--_count] = default;
        Version++;
        return value;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        Array.Clear(_items, 0, _count);
        _count = 0;
        Version++;
    }

    public bool Contains(FletValue value) => IndexOf(value) >= 0;

    public int IndexOf(FletValue value)
    {
        for (int index = 0; index < _count; index++)
        {
            if (_items[index].Equals(value))
                return index;
        }

        return -1;
    }
}

internal sealed class FletMap
{
    private readonly Dictionary<FletValue, FletValue> _values = [];
    private readonly List<FletValue> _keys = [];

    public FletMap(long identity, IEnumerable<KeyValuePair<FletValue, FletValue>> entries)
    {
        Identity = identity;
        foreach (KeyValuePair<FletValue, FletValue> entry in entries)
        {
            Set(entry.Key, entry.Value);
        }
    }

    public long Identity { get; }

    public int Count => _values.Count;

    public int Version { get; private set; }

    public IEnumerable<KeyValuePair<FletValue, FletValue>> Entries =>
        _keys.Select(key => new KeyValuePair<FletValue, FletValue>(key, _values[key]));

    public bool TryGetValue(FletValue key, out FletValue value) => _values.TryGetValue(key, out value);

    public FletValue GetKeyAt(int index) => _keys[index];

    public void Set(FletValue key, FletValue value)
    {
        if (!_values.ContainsKey(key))
        {
            _keys.Add(key);
        }
        _values[key] = value;
        Version++;
    }

    public bool ContainsKey(FletValue key) => _values.ContainsKey(key);

    public bool Remove(FletValue key)
    {
        if (!_values.Remove(key))
        {
            return false;
        }

        _keys.Remove(key);
        Version++;
        return true;
    }

    public void Clear()
    {
        if (_values.Count > 0)
        {
            _values.Clear();
            _keys.Clear();
            Version++;
        }
    }
}
