namespace Froglet.Runtime;

internal sealed class FletList(long identity, IEnumerable<FletValue> values)
{
    private readonly List<FletValue> _values = [.. values];

    public long Identity { get; } = identity;

    public int Count => _values.Count;

    public int Version { get; private set; }

    public FletValue this[int index]
    {
        get => _values[index];
        set
        {
            _values[index] = value;
            Version++;
        }
    }

    public IReadOnlyList<FletValue> Values => _values;

    public void Add(FletValue value)
    {
        _values.Add(value);
        Version++;
    }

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
        FletValue value = _values[index];
        _values.RemoveAt(index);
        Version++;
        return value;
    }

    public void Clear()
    {
        if (_values.Count == 0)
            return;

        _values.Clear();
        Version++;
    }

    public bool Contains(FletValue value) => _values.Contains(value);

    public int IndexOf(FletValue value) => _values.IndexOf(value);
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
