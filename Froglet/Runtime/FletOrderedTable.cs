using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Froglet.Runtime;

/// <summary>
/// The compact, insertion-ordered hash table behind <see cref="FletMap"/> and <see cref="FletSet"/>, built the way
/// CPython builds its dict and probed the way Abseil probes a Swiss table.
/// </summary>
/// <remarks>
/// <para>
/// Two arrays. The <b>entries</b> are dense and in insertion order: each holds the key's hash, the key and the
/// payload, so iteration walks one contiguous array and a rebuild never hashes a key again. The <b>index</b> is
/// sparse: for each slot a control byte (empty, deleted, or the low seven bits of a full slot's hash) and the number
/// of the entry it points at. A lookup compares sixteen control bytes at once with <see cref="Vector128"/> (one
/// scalar loop otherwise), and only the slots whose seven bits match are checked against the entries, so a miss
/// usually costs one group load and no key comparison.
/// </para>
/// <para>
/// Groups are aligned on sixteen slots and visited in triangular order, which reaches every group of a power-of-two
/// index. The index stays at most seven-eighths full, counting deleted slots, so a probe always meets an empty one.
/// Removing a key marks its slot deleted (or empty, when its group already has an empty slot, which no probe could
/// have passed through) and leaves a tombstone entry. Trailing tombstones are dropped at once; the entries compact in
/// place, with the index rebuilt from the stored hashes, when tombstones outnumber live entries. Every operation is
/// therefore O(1) amortised, and iteration is O(n) in insertion order.
/// </para>
/// <para>
/// Iteration reads entries by logical index, so the first indexed read after a removal compacts; a table that is
/// not mutated during iteration (FLET2504) then reads each index in constant time. Compaction and rebuilds move
/// entries but never change <see cref="Version"/>: the order and the contents a program can observe are unchanged.
/// </para>
/// <para>
/// A table starts in an <b>Int form</b>, kept while every key stored has been an Int: the keys as longs in
/// insertion order, the payloads beside them, a bit per dead entry, and an index of (key, entry) pairs probed
/// linearly from a Fibonacci hash, with backward-shift deletion so the index holds no tombstones. A lookup that
/// hits reads one slot. The first key of another kind converts the table to the general form above, in place and
/// in the same order; it never converts back. A Float key equal to an Int finds it in either form.
/// </para>
/// </remarks>
internal abstract class FletOrderedTable<TPayload>
{
    private const byte EmptyControl = 0x80;
    private const byte DeletedControl = 0xFE;
    private const int GroupWidth = 16;
    private const int MinimumIndexCapacity = GroupWidth;

    // A live hash is non-negative (its top bit is cleared), so -1 can only be a tombstone.
    private const int TombstoneHash = -1;

    private const ulong FibonacciMultiplier = 0x9E3779B97F4A7C15;
    private const int MinimumIntegerIndexCapacity = 16;

    // Every Int up to this magnitude is a Float exactly, and no other Int converts to the same Float.
    private const double ExactIntegerFloat = 9007199254740992.0;

    private Entry[] _entries = [];
    private int _used;
    private int _count;

    // The Int form: entries in _keys (and _payloads, for a Map), dead ones marked in _dead, indexed by _integerSlots,
    // a power-of-two array at most half full whose home slot for a key is the top bits of key * FibonacciMultiplier.
    // Unused (empty) once _general is set.
    private bool _general;
    private long[] _keys = [];
    private TPayload[] _payloads = [];
    private ulong[] _dead = [];
    private IntegerSlot[] _integerSlots = [];
    private int _integerShift;

    // Both index arrays have the same power-of-two length, or are both empty before the first insertion.
    private byte[] _control = [];
    private int[] _slots = [];

    // Empty slots that may still be filled before the index must be rebuilt: the seven-eighths load bound.
    private int _growthLeft;

    // The last Int key found and the last String key found, each with its entry (-1 when there is none) and slot:
    // `if (map.containsKey(k)) map[k] = map[k] + 1` looks k up once. An Int matches by value, a String by reference
    // (the same object is the same key). Forgotten whenever an entry or a slot may move or go: a removal, a
    // compaction, a rebuilt index.
    private long _lastBits;
    private int _lastEntry = -1;
    private int _lastSlot;
    private string? _lastText;
    private int _lastTextEntry = -1;
    private int _lastTextSlot;

    private protected FletOrderedTable(long identity)
    {
        Identity = identity;
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>The entries handed out, live and dead: the length of the scanned prefix of the entry array.</summary>
    internal int UsedSlots => _used;

    /// <summary>The number of slots in the index; zero before the first insertion.</summary>
    internal int IndexCapacity => _general ? _control.Length : _integerSlots.Length;

    /// <summary>Whether every key stored so far has been an Int, so the table is still in its Int form.</summary>
    internal bool HoldsIntegerKeys => !_general;

    // A Set's payload is empty: its Int form keeps no payload array.
    private static bool HasPayload => typeof(TPayload) != typeof(FletSet.NoPayload);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsKey(FletValue key) =>
        key.Kind == FletValueKind.Integer ? LookupIntegerEntry(key.RawBits) >= 0 : Lookup(in key, out _) >= 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool ContainsIntegerKey(long key) => LookupIntegerEntry(key) >= 0;

    public FletValue GetKeyAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (_used != _count)
            Compact();
        return _general ? _entries[index].Key : FletValue.FromInteger(_keys[index]);
    }

    /// <summary>The payload of the entry whose key <see cref="GetKeyAt"/> gives: no lookup.</summary>
    private protected TPayload GetPayloadAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (_used != _count)
            Compact();
        return _general ? _entries[index].Payload : PayloadAt(index);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool TryGetPayload(FletValue key, out TPayload payload)
    {
        int entry = key.Kind == FletValueKind.Integer ? LookupIntegerEntry(key.RawBits) : Lookup(in key, out _);
        if (entry >= 0)
        {
            payload = _general ? _entries[entry].Payload : PayloadAt(entry);
            return true;
        }

        payload = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool TryGetIntegerPayload(long key, out TPayload payload)
    {
        int entry = LookupIntegerEntry(key);
        if (entry >= 0)
        {
            payload = _general ? _entries[entry].Payload : PayloadAt(entry);
            return true;
        }

        payload = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TPayload PayloadAt(int entry) => HasPayload ? _payloads[entry] : default!;

    /// <summary>
    /// Stores a key, appending it when it is new. Returns whether it was new; an existing key keeps its place and
    /// takes the payload only when <paramref name="replacePayload"/> is set.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool Store(FletValue key, TPayload payload, bool replacePayload) =>
        key.Kind == FletValueKind.Integer
            ? StoreInteger(key.RawBits, payload, replacePayload)
            : StoreValue(key, payload, replacePayload);

    /// <summary><see cref="Store"/> of an Int key; the last key found is stored without a probe.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool StoreInteger(long key, TPayload payload, bool replacePayload)
    {
        if (IsLastInteger(key))
        {
            if (replacePayload)
            {
                if (_general)
                    _entries[_lastEntry].Payload = payload;
                else if (HasPayload)
                    _payloads[_lastEntry] = payload;
            }
            return false;
        }
        return _general
            ? StoreGeneralInteger(key, payload, replacePayload)
            : StoreIntegerKey(key, payload, replacePayload);
    }

    private bool StoreValue(FletValue key, TPayload payload, bool replacePayload)
    {
        if (!_general)
        {
            // A Float equal to an Int already present stores nothing new; any other key needs the general form.
            int found = LookupOtherInIntegerForm(in key, out _);
            if (found >= 0 && !_general)
            {
                if (replacePayload && HasPayload)
                    _payloads[found] = payload;
                return false;
            }
            if (!_general)
                ConvertToGeneral();
        }
        int hash = 0;
        int existing = _lastTextEntry;
        if (!IsLastKey(in key))
        {
            hash = Hash(key);
            existing = FindEntry(key, hash, out _);
        }
        if (existing >= 0)
        {
            if (replacePayload)
                _entries[existing].Payload = payload;
            return false;
        }
        Append(key, hash, payload);
        return true;
    }

    private bool StoreGeneralInteger(long key, TPayload payload, bool replacePayload)
    {
        int hash = IntegerHash(key);
        int existing = FindInteger(key, hash, out _);
        if (existing >= 0)
        {
            if (replacePayload)
                _entries[existing].Payload = payload;
            return false;
        }
        Append(FletValue.FromInteger(key), hash, payload);
        return true;
    }

    private bool StoreIntegerKey(long key, TPayload payload, bool replacePayload)
    {
        int existing = FindIntegerKey(key, out int slot);
        if (existing >= 0)
        {
            if (replacePayload && HasPayload)
                _payloads[existing] = payload;
            return false;
        }
        AppendIntegerKey(key, payload, slot);
        return true;
    }

    private void Append(FletValue key, int hash, TPayload payload)
    {
        if (_growthLeft == 0)
            RebuildIndex(_count + 1);
        if (_used == _entries.Length)
            MakeEntryRoom();

        int entryIndex = _used++;
        _entries[entryIndex] = new Entry { Hash = hash, Key = key, Payload = payload };
        InsertIntoIndex(hash, entryIndex);
        _count++;
    }

    private protected void Touch() => Version++;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool RemoveKey(FletValue key)
    {
        // A Float key can convert the table while it is looked up, so the form is read after the lookup.
        int entry = Lookup(in key, out int slot);
        if (entry < 0)
            return false;
        if (_general)
            RemoveEntry(entry, slot);
        else
            RemoveIntegerEntry(entry, slot);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool RemoveIntegerKey(long key)
    {
        int entry = LookupInteger(key, out int slot);
        if (entry < 0)
            return false;
        if (_general)
            RemoveEntry(entry, slot);
        else
            RemoveIntegerEntry(entry, slot);
        return true;
    }

    private void RemoveEntry(int entry, int slot)
    {
        ForgetLastKey();

        // A group that already holds an empty slot ends every probe that reaches it, so no lookup can have passed
        // through this slot on its way elsewhere: it can become empty again instead of deleted.
        if (MatchByte(_control, slot & ~(GroupWidth - 1), EmptyControl) != 0)
        {
            _control[slot] = EmptyControl;
            _growthLeft++;
        }
        else
        {
            _control[slot] = DeletedControl;
        }

        _entries[entry] = new Entry { Hash = TombstoneHash };
        _count--;
        while (_used > 0 && _entries[_used - 1].Hash == TombstoneHash)
            _used--;
        if (_count == 0)
            Reset();
        else if ((_used - _count) > _count)
            CompactEntries();
        Version++;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        Reset();
        Version++;
    }

    /// <summary>Visits the live entries in insertion order; for display and host code, not for hot paths.</summary>
    private protected IEnumerable<(FletValue Key, TPayload Payload)> LiveEntries()
    {
        int version = Version;
        if (!_general)
        {
            // The arrays are held here: a lookup that converts the table replaces them without changing the order.
            long[] keys = _keys;
            TPayload[] payloads = _payloads;
            ulong[] dead = _dead;
            int used = _used;
            for (int index = 0; index < used; index++)
            {
                if (version != Version)
                    throw new InvalidOperationException("The collection was modified while it was being read.");
                if ((dead[index >> 6] & (1UL << index)) == 0)
                    yield return (FletValue.FromInteger(keys[index]), HasPayload ? payloads[index] : default!);
            }
            yield break;
        }

        for (int index = 0; index < _used; index++)
        {
            if (version != Version)
                throw new InvalidOperationException("The collection was modified while it was being read.");
            if (_entries[index].Hash != TombstoneHash)
                yield return (_entries[index].Key, _entries[index].Payload);
        }
    }

    /// <summary>
    /// The bit mask of the bytes equal to <paramref name="value"/> in the sixteen-byte group at
    /// <paramref name="start"/>: bit <c>i</c> is set when byte <c>start + i</c> matches.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint MatchByte(byte[] control, int start, byte value)
    {
        if (Vector128.IsHardwareAccelerated)
            return MatchByteVectorized(control, start, value);
        return MatchByteScalar(control, start, value);
    }

    internal static uint MatchByteVectorized(byte[] control, int start, byte value)
    {
        Vector128<byte> group = Vector128.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(control), (nuint)start);
        return Vector128.Equals(group, Vector128.Create(value)).ExtractMostSignificantBits();
    }

    internal static uint MatchByteScalar(byte[] control, int start, byte value)
    {
        uint mask = 0;
        for (int offset = 0; offset < GroupWidth; offset++)
        {
            if (control[start + offset] == value)
                mask |= 1u << offset;
        }
        return mask;
    }

    /// <summary>The bit mask of the empty or deleted bytes of a group: exactly those with their top bit set.</summary>
    internal static uint MatchFree(byte[] control, int start)
    {
        if (Vector128.IsHardwareAccelerated)
            return Vector128.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(control), (nuint)start)
                .ExtractMostSignificantBits();
        uint mask = 0;
        for (int offset = 0; offset < GroupWidth; offset++)
        {
            if ((control[start + offset] & 0x80) != 0)
                mask |= 1u << offset;
        }
        return mask;
    }

    /// <summary>
    /// A key's table hash: the value's own hash, finalised by MurmurHash3's mixer, top bit cleared. The mixing is
    /// not optional. A number hashes through its Float bits, so every small Int has zero low bits, and the low seven
    /// bits are what a control byte keeps. An Int or a String key hashes here as <see cref="FletValue.GetHashCode"/>
    /// hashes it, without its kind switch: an Int as the Float of the same value, which is an equal key.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Hash(in FletValue key) =>
        Mix(key.Kind switch
        {
            FletValueKind.Integer => (uint)((double)key.RawBits).GetHashCode(),
            FletValueKind.String => (uint)FletHashing.String(Unsafe.As<string>(key.RawReference!)),
            _ => (uint)key.GetHashCode()
        });

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IntegerHash(long key) => Mix((uint)((double)key).GetHashCode());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Mix(uint mixed)
    {
        mixed ^= mixed >> 16;
        mixed *= 0x85EBCA6B;
        mixed ^= mixed >> 13;
        mixed *= 0xC2B2AE35;
        mixed ^= mixed >> 16;
        return (int)(mixed & 0x7FFFFFFF);
    }

    /// <summary>Key equality as <see cref="FletValue.Equals(FletValue)"/> decides it, an Int or a String compared in place.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool KeysEqual(in FletValue stored, in FletValue key)
    {
        if (stored.Kind == key.Kind)
        {
            if (key.Kind == FletValueKind.Integer)
                return stored.RawBits == key.RawBits;
            if (key.Kind == FletValueKind.String)
                return string.Equals(Unsafe.As<string>(stored.RawReference), Unsafe.As<string>(key.RawReference));
        }
        return stored.Equals(key);
    }

    /// <summary>The entry of a key, and its slot in the index; -1 when the key is absent.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Lookup(in FletValue key, out int slot)
    {
        if (key.Kind == FletValueKind.Integer)
            return LookupInteger(key.RawBits, out slot);
        if (!_general)
            return LookupOtherInIntegerForm(in key, out slot);
        if (IsLastKey(in key))
        {
            slot = _lastTextSlot;
            return _lastTextEntry;
        }
        return FindEntry(key, Hash(key), out slot);
    }

    /// <summary><see cref="Lookup"/> of an Int key, which needs no value built and no kind switch.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int LookupInteger(long key, out int slot)
    {
        if (IsLastInteger(key))
        {
            slot = _lastSlot;
            return _lastEntry;
        }
        return _general ? FindInteger(key, IntegerHash(key), out slot) : FindIntegerKeyOutOfLine(key, out slot);
    }

    /// <summary><see cref="LookupInteger"/> for a caller that needs no slot: nothing of the caller's is written through.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int LookupIntegerEntry(long key)
    {
        if (IsLastInteger(key))
            return _lastEntry;
        return _general ? FindInteger(key, IntegerHash(key), out _) : FindIntegerEntryOutOfLine(key);
    }

    /// <summary>
    /// A key that is not an Int, looked up in the Int form. Only a number can equal an Int: a Float that is an Int
    /// exactly is looked up as that Int, and one so large that several Ints round to it converts the table, whose
    /// general form finds whichever it finds there.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int LookupOtherInIntegerForm(in FletValue key, out int slot)
    {
        slot = -1;
        if (key.Kind != FletValueKind.Float || _count == 0)
            return -1;
        double number = key.RawFloat;
        if (number != Math.Floor(number))
            return -1;
        if (Math.Abs(number) < ExactIntegerFloat)
            return LookupInteger((long)number, out slot);
        if (Math.Abs(number) > -(double)long.MinValue)
            return -1;
        ConvertToGeneral();
        return FindEntry(key, Hash(key), out slot);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsLastInteger(long key) =>
        _lastEntry >= 0 && _lastBits == key;

    // The last String key; an Int takes IsLastInteger.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsLastKey(in FletValue key) =>
        _lastTextEntry >= 0 && key.Kind == FletValueKind.String && ReferenceEquals(key.RawReference, _lastText);

    private void ForgetLastKey()
    {
        _lastEntry = -1;
        _lastTextEntry = -1;
        _lastText = null;
    }

    private int FindEntry(in FletValue key, int hash, out int foundSlot)
    {
        foundSlot = -1;
        if (_control.Length == 0)
            return -1;

        byte tag = (byte)(hash & 0x7F);
        int groupMask = (_control.Length / GroupWidth) - 1;
        int group = (hash >> 7) & groupMask;
        for (int probe = 1; ; probe++)
        {
            int start = group * GroupWidth;
            uint matches = MatchByte(_control, start, tag);
            while (matches != 0)
            {
                int slot = start + BitOperations.TrailingZeroCount(matches);
                int entry = _slots[slot];
                ref Entry candidate = ref _entries[entry];
                if (candidate.Hash == hash && KeysEqual(in candidate.Key, in key))
                {
                    foundSlot = slot;
                    if (key.Kind == FletValueKind.String)
                    {
                        _lastText = Unsafe.As<string>(key.RawReference);
                        _lastTextEntry = entry;
                        _lastTextSlot = slot;
                    }
                    return entry;
                }
                matches &= matches - 1;
            }
            if (MatchByte(_control, start, EmptyControl) != 0)
                return -1;
            group = (group + probe) & groupMask;
        }
    }

    /// <summary>
    /// <see cref="FindEntry"/> of an Int key: equal to an Int of the same value and to a Float of the same value, as
    /// <see cref="FletValue.Equals(FletValue)"/> compares numbers, and to nothing else.
    /// </summary>
    private int FindInteger(long key, int hash, out int foundSlot)
    {
        foundSlot = -1;
        if (_control.Length == 0)
            return -1;

        byte tag = (byte)(hash & 0x7F);
        int groupMask = (_control.Length / GroupWidth) - 1;
        int group = (hash >> 7) & groupMask;
        for (int probe = 1; ; probe++)
        {
            int start = group * GroupWidth;
            uint matches = MatchByte(_control, start, tag);
            while (matches != 0)
            {
                int slot = start + BitOperations.TrailingZeroCount(matches);
                int entry = _slots[slot];
                ref Entry candidate = ref _entries[entry];
                if (candidate.Hash == hash &&
                    (candidate.Key.Kind == FletValueKind.Integer
                        ? candidate.Key.RawBits == key
                        : candidate.Key.Kind == FletValueKind.Float && candidate.Key.RawFloat == key))
                {
                    // The last-key shortcut stays off the GC's write barrier: an Int needs no reference kept.
                    foundSlot = slot;
                    _lastBits = key;
                    _lastEntry = entry;
                    _lastSlot = slot;
                    return entry;
                }
                matches &= matches - 1;
            }
            if (MatchByte(_control, start, EmptyControl) != 0)
                return -1;
            group = (group + probe) & groupMask;
        }
    }

    // One call for a lookup from generated code, which inlines everything above it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int FindIntegerKeyOutOfLine(long key, out int foundSlot) => FindIntegerKey(key, out foundSlot);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int FindIntegerEntryOutOfLine(long key) => FindIntegerKey(key, out _);

    /// <summary>
    /// The entry of an Int key in the Int form, or -1; <paramref name="foundSlot"/> is its slot, or on a miss the
    /// empty slot that ended the probe (-1 when the table is empty), where the key would be inserted.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FindIntegerKey(long key, out int foundSlot)
    {
        if (_count == 0)
        {
            foundSlot = -1;
            return -1;
        }

        IntegerSlot[] slots = _integerSlots;
        int mask = slots.Length - 1;
        ref IntegerSlot first = ref MemoryMarshal.GetArrayDataReference(slots);
        // The home slot is below the length by construction, and every later one is masked.
        int slot = IntegerHome(key);
        while (true)
        {
            ref IntegerSlot candidate = ref Unsafe.Add(ref first, slot);
            int entry = candidate.Entry - 1;
            if (entry < 0)
            {
                foundSlot = slot;
                return -1;
            }
            if (candidate.Key == key)
            {
                foundSlot = slot;
                _lastBits = key;
                _lastEntry = entry;
                _lastSlot = slot;
                return entry;
            }
            slot = (slot + 1) & mask;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int IntegerHome(long key) => (int)(((ulong)key * FibonacciMultiplier) >> _integerShift);

    private int FindFreeIntegerSlot(long key)
    {
        int mask = _integerSlots.Length - 1;
        int slot = IntegerHome(key);
        while (_integerSlots[slot].Entry != 0)
            slot = (slot + 1) & mask;
        return slot;
    }

    private void AppendIntegerKey(long key, TPayload payload, int slot)
    {
        if (_used == _keys.Length && MakeIntegerEntryRoom())
            slot = -1;
        if (_count >= _integerSlots.Length / 2)
        {
            GrowIntegerIndex();
            slot = -1;
        }
        if (slot < 0)
            slot = FindFreeIntegerSlot(key);

        int entry = _used++;
        _keys[entry] = key;
        if (HasPayload)
            _payloads[entry] = payload;
        _integerSlots[slot] = new IntegerSlot { Key = key, Entry = entry + 1 };
        _count++;
        _lastBits = key;
        _lastEntry = entry;
        _lastSlot = slot;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsDead(int entry) => (_dead[entry >> 6] & (1UL << entry)) != 0;

    private void RemoveIntegerEntry(int entry, int slot)
    {
        ForgetLastKey();
        DeleteIntegerSlot(slot);
        _dead[entry >> 6] |= 1UL << entry;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPayload>())
            _payloads[entry] = default!;
        _count--;
        while (_used > 0 && IsDead(_used - 1))
        {
            _used--;
            _dead[_used >> 6] &= ~(1UL << _used);
        }
        if (_count == 0)
            Reset();
        else if ((_used - _count) > _count)
            CompactIntegerEntries();
        Version++;
    }

    /// <summary>
    /// Empties a slot of the Int index and moves back each later slot of its run that may fill the hole: one whose
    /// home is not between the hole and itself. No probe then meets a hole before the key it looks for.
    /// </summary>
    private void DeleteIntegerSlot(int hole)
    {
        IntegerSlot[] slots = _integerSlots;
        int mask = slots.Length - 1;
        int next = hole;
        while (true)
        {
            next = (next + 1) & mask;
            if (slots[next].Entry == 0)
                break;
            int home = IntegerHome(slots[next].Key);
            if (((next - home) & mask) >= ((next - hole) & mask))
            {
                slots[hole] = slots[next];
                hole = next;
            }
        }
        slots[hole] = default;
    }

    /// <summary>Room for one more entry: compacts in place when a quarter is dead, else grows. True when it compacted.</summary>
    private bool MakeIntegerEntryRoom()
    {
        int dead = _used - _count;
        if (dead > 0 && dead * 4 >= _used)
        {
            CompactIntegerEntries();
            return true;
        }

        int capacity = _keys.Length == 0 ? 4 : _keys.Length * 2;
        Array.Resize(ref _keys, capacity);
        if (HasPayload)
            Array.Resize(ref _payloads, capacity);
        int words = (capacity + 63) >> 6;
        if (_dead.Length < words)
            Array.Resize(ref _dead, words);
        return false;
    }

    /// <summary>Doubles the Int index until one more key keeps it at most half full; it never shrinks.</summary>
    private void GrowIntegerIndex()
    {
        int capacity = Math.Max(_integerSlots.Length, MinimumIntegerIndexCapacity / 2) * 2;
        while (capacity / 2 <= _count)
            capacity *= 2;
        _integerSlots = new IntegerSlot[capacity];
        _integerShift = 64 - BitOperations.Log2((uint)capacity);
        FillIntegerIndex();
    }

    /// <summary>Points the cleared Int index at every live entry.</summary>
    private void FillIntegerIndex()
    {
        ForgetLastKey();
        for (int entry = 0; entry < _used; entry++)
        {
            if (IsDead(entry))
                continue;
            long key = _keys[entry];
            _integerSlots[FindFreeIntegerSlot(key)] = new IntegerSlot { Key = key, Entry = entry + 1 };
        }
    }

    /// <summary>
    /// Closes the gaps of the Int form in place, keeping insertion order. The index is not rebuilt: each slot's entry
    /// moves down by the number of dead entries before it, counted from the dead bits a word at a time.
    /// </summary>
    private void CompactIntegerEntries()
    {
        ForgetLastKey();
        int words = (_used + 63) >> 6;
        Span<int> deadBefore = words <= 256 ? stackalloc int[256] : new int[words];
        int dead = 0;
        for (int word = 0; word < words; word++)
        {
            deadBefore[word] = dead;
            dead += BitOperations.PopCount(_dead[word]);
        }

        IntegerSlot[] slots = _integerSlots;
        for (int slot = 0; slot < slots.Length; slot++)
        {
            int entry = slots[slot].Entry - 1;
            if (entry < 0)
                continue;
            int word = entry >> 6;
            int before = deadBefore[word] + BitOperations.PopCount(_dead[word] & ((1UL << entry) - 1));
            slots[slot].Entry -= before;
        }

        int write = 0;
        for (int word = 0; word < words; word++)
        {
            ulong deadBits = _dead[word];
            int start = word << 6;
            int length = Math.Min(64, _used - start);
            if (deadBits == 0)
            {
                if (write != start)
                {
                    Array.Copy(_keys, start, _keys, write, length);
                    if (HasPayload)
                        Array.Copy(_payloads, start, _payloads, write, length);
                }
                write += length;
                continue;
            }
            for (int offset = 0; offset < length; offset++)
            {
                if ((deadBits & (1UL << offset)) != 0)
                    continue;
                _keys[write] = _keys[start + offset];
                if (HasPayload)
                    _payloads[write] = _payloads[start + offset];
                write++;
            }
        }

        if (RuntimeHelpers.IsReferenceOrContainsReferences<TPayload>())
            Array.Clear(_payloads, write, _used - write);
        Array.Clear(_dead, 0, words);
        _used = write;
    }

    private void Compact()
    {
        if (_general)
            CompactEntries();
        else
            CompactIntegerEntries();
    }

    /// <summary>
    /// Moves the Int form into the general one, live entries in the same order, and releases its arrays. The
    /// version does not move: nothing a program can observe changes.
    /// </summary>
    private void ConvertToGeneral()
    {
        ForgetLastKey();
        Entry[] entries = _count == 0 ? [] : new Entry[_count];
        int write = 0;
        for (int read = 0; read < _used; read++)
        {
            if (IsDead(read))
                continue;
            long key = _keys[read];
            entries[write++] = new Entry
            {
                Hash = IntegerHash(key),
                Key = FletValue.FromInteger(key),
                Payload = HasPayload ? _payloads[read] : default!
            };
        }

        _general = true;
        _keys = [];
        _payloads = [];
        _dead = [];
        _integerSlots = [];
        _entries = entries;
        _used = write;
        if (_count > 0)
            RebuildIndex(_count);
    }

    private void InsertIntoIndex(int hash, int entryIndex)
    {
        int groupMask = (_control.Length / GroupWidth) - 1;
        int group = (hash >> 7) & groupMask;
        for (int probe = 1; ; probe++)
        {
            int start = group * GroupWidth;
            uint free = MatchFree(_control, start);
            if (free != 0)
            {
                int slot = start + BitOperations.TrailingZeroCount(free);
                if (_control[slot] == EmptyControl)
                    _growthLeft--;
                _control[slot] = (byte)(hash & 0x7F);
                _slots[slot] = entryIndex;
                return;
            }
            group = (group + probe) & groupMask;
        }
    }

    /// <summary>
    /// Rebuilds the index for at least <paramref name="required"/> live keys, dropping every deleted slot. The new
    /// index is at most three-quarters full, so at least an eighth of it is left to fill before the next rebuild:
    /// that is what keeps a table churning near its bound at O(1) amortised rather than rebuilding on every insert.
    /// It never shrinks, so a table that grew once refills without allocating.
    /// </summary>
    private void RebuildIndex(int required)
    {
        int capacity = Math.Max(_control.Length, MinimumIndexCapacity);
        while (MaximumLoad(capacity) - capacity / 8 < required)
            capacity *= 2;

        if (capacity != _control.Length)
        {
            _control = new byte[capacity];
            _slots = new int[capacity];
        }
        FillIndex();
    }

    private void FillIndex()
    {
        ForgetLastKey();
        if (_control.Length == 0)
            return;
        Array.Fill(_control, EmptyControl);
        _growthLeft = MaximumLoad(_control.Length);
        for (int entry = 0; entry < _used; entry++)
        {
            int hash = _entries[entry].Hash;
            if (hash != TombstoneHash)
                InsertIntoIndex(hash, entry);
        }
    }

    private void MakeEntryRoom()
    {
        int dead = _used - _count;
        if (dead > 0 && dead * 4 >= _used)
        {
            CompactEntries();
            return;
        }

        Array.Resize(ref _entries, _entries.Length == 0 ? 4 : _entries.Length * 2);
    }

    /// <summary>Closes the tombstone gaps in place, keeping insertion order, and points the index at the new places.</summary>
    private void CompactEntries()
    {
        ForgetLastKey();
        int write = 0;
        for (int read = 0; read < _used; read++)
        {
            if (_entries[read].Hash == TombstoneHash)
                continue;
            if (read != write)
                _entries[write] = _entries[read];
            write++;
        }

        Array.Clear(_entries, write, _used - write);
        _used = write;
        FillIndex();
    }

    private void Reset()
    {
        ForgetLastKey();
        if (!_general)
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<TPayload>())
                Array.Clear(_payloads, 0, _used);
            Array.Clear(_dead, 0, (_used + 63) >> 6);
            Array.Clear(_integerSlots);
            _used = 0;
            _count = 0;
            return;
        }

        Array.Clear(_entries, 0, _used);
        _used = 0;
        _count = 0;
        if (_control.Length > 0)
        {
            Array.Fill(_control, EmptyControl);
            _growthLeft = MaximumLoad(_control.Length);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int MaximumLoad(int capacity) => capacity - capacity / 8;

    // A tombstone keeps Hash = -1 and holds no references, so a drained table keeps nothing alive.
    private struct Entry
    {
        public int Hash;
        public FletValue Key;
        public TPayload Payload;
    }

    // Entry is one past the entry's index, so a cleared slot (Entry = 0) is empty.
    private struct IntegerSlot
    {
        public long Key;
        public int Entry;
    }
}
