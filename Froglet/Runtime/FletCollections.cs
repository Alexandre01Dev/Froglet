using System.Runtime.CompilerServices;

namespace Froglet.Runtime;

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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetValue(FletValue key, out FletValue value) => TryGetPayload(key, out value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetIntegerValue(long key, out FletValue value) => TryGetIntegerPayload(key, out value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsInteger(long key) => ContainsIntegerKey(key);

    /// <summary>The value of the entry whose key <see cref="FletOrderedTable{TPayload}.GetKeyAt"/> gives.</summary>
    public FletValue GetValueAt(int index) => GetPayloadAt(index);

    /// <summary>Stores a value for a key. Every store moves the version, a replaced value included.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Set(FletValue key, FletValue value)
    {
        Store(key, value, replacePayload: true);
        Touch();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetInteger(long key, FletValue value)
    {
        StoreInteger(key, value, replacePayload: true);
        Touch();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Remove(FletValue key) => RemoveKey(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool RemoveInteger(long key) => RemoveIntegerKey(key);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(FletValue value) => ContainsKey(value);

    /// <summary>
    /// Adds a value and returns whether it was absent. Adding a present value changes nothing, so it does not
    /// move the version and is not a mutation during iteration.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Add(FletValue value)
    {
        if (!Store(value, default, replacePayload: false))
            return false;
        Touch();
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsInteger(long value) => ContainsIntegerKey(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool AddInteger(long value)
    {
        if (!StoreInteger(value, default, replacePayload: false))
            return false;
        Touch();
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Remove(FletValue value) => RemoveKey(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool RemoveInteger(long value) => RemoveIntegerKey(value);

    internal readonly struct NoPayload;
}
