using System.Runtime.InteropServices;
using Froglet.Runtime;

namespace FrogletBenchmarks.Structures;

/// <summary>
/// Map as it was until c0d91a28: a Dictionary for the values and a List for the insertion order. Kept verbatim in
/// behaviour, so the measurement compares against what the language actually shipped.
/// </summary>
internal sealed class DictionaryListMap
{
    private readonly Dictionary<FletValue, FletValue> _values = [];
    private readonly List<FletValue> _keys = [];

    public int Count => _values.Count;

    public bool TryGetValue(FletValue key, out FletValue value) => _values.TryGetValue(key, out value);

    public FletValue GetKeyAt(int index) => _keys[index];

    public void Set(FletValue key, FletValue value)
    {
        if (!_values.ContainsKey(key))
            _keys.Add(key);
        _values[key] = value;
    }

    // The linear key-list removal that motivated the rewrite.
    public bool Remove(FletValue key)
    {
        if (!_values.Remove(key))
            return false;
        _keys.Remove(key);
        return true;
    }
}

/// <summary>
/// Map as of 2a4748db: an entry array in insertion order with tombstones, and a Dictionary from key to slot.
/// </summary>
internal sealed class DictionaryTombstoneMap
{
    private readonly Dictionary<FletValue, int> _slots = [];
    private Entry[] _entries = [];
    private int _used;

    public int Count => _slots.Count;

    public bool TryGetValue(FletValue key, out FletValue value)
    {
        if (_slots.TryGetValue(key, out int slot))
        {
            value = _entries[slot].Value;
            return true;
        }
        value = default;
        return false;
    }

    public FletValue GetKeyAt(int index)
    {
        if (_used != _slots.Count)
            Compact();
        return _entries[index].Key;
    }

    public void Set(FletValue key, FletValue value)
    {
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_slots, key, out bool exists);
        if (exists)
        {
            _entries[slot].Value = value;
            return;
        }
        if (_used == _entries.Length)
            MakeRoom();
        slot = _used;
        _entries[_used++] = new Entry { Key = key, Value = value, IsLive = true };
    }

    public bool Remove(FletValue key)
    {
        if (!_slots.Remove(key, out int slot))
            return false;
        _entries[slot] = default;
        while (_used > 0 && !_entries[_used - 1].IsLive)
            _used--;
        if ((_used - _slots.Count) * 2 > _used)
            Compact();
        return true;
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

    private struct Entry
    {
        public FletValue Key;
        public FletValue Value;
        public bool IsLive;
    }
}
