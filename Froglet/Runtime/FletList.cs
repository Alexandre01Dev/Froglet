using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Froglet.Runtime;

/// <summary>A Froglet list: an identity, its elements, and a version that iteration watches.</summary>
/// <remarks>
/// <para>
/// The elements live in one array this list owns, rather than in a <see cref="List{T}"/>. A wrapper would cost
/// its own object and, worse, a copy: both backends build the elements into an array before calling here —
/// the virtual machine off its stack, the typed IL with a <c>newarr</c> — so a list of three held two arrays
/// of identical content. <see cref="Adopt(long, FletValue[])"/> takes that array instead of copying it.
/// </para>
/// <para>
/// What the array holds is the list's <see cref="FletListForm"/>. A list of scalars keeps them at their own width:
/// a <c>List&lt;UInt8&gt;</c> is a <see cref="byte"/> array, a <c>List&lt;Float32&gt;</c> a <see cref="float"/>
/// array, a <c>List&lt;Int&gt;</c> a <see cref="long"/> array, where the general form spends the 24 bytes of a
/// <see cref="FletValue"/> on each element. The form is a representation only. A list starts in the form its static
/// type asks for, when the backend knew it, and moves itself to a wider form, once and for good, the first time a
/// value arrives that the form cannot hold exactly: an Int out of a narrow range widens it to the Int form, a Float
/// that is not exactly a <c>Float32</c> to the Float form, anything else to the general form. So every member
/// behaves the same in every form, and a wrong or missing hint costs a copy, never a different result. That matters
/// because the virtual machine does not check <c>add</c> against a narrow element type (FROGLET_SPEC.md §14.6.2): a
/// <c>List&lt;UInt8&gt;</c> can hold 300 there, and does, in the Int form.
/// </para>
/// <para>
/// A list with no hint starts in the Int form when it is empty or built from Ints, as it always did. Only the
/// typed IL tier reads the Int form directly; the extern call reads any scalar form directly, since it is the
/// C array the library expects.
/// </para>
/// <para>
/// A list is mutable, so it grows; <see cref="Values"/> is this list seen as a read-only view, which costs
/// nothing where returning a separate collection would.
/// </para>
/// </remarks>
internal sealed class FletList : IReadOnlyList<FletValue>
{
    // Never null. Its element type is the one FletListForms.ElementType gives for _form, and nothing else: the
    // accessors below reinterpret it without a type test, which the CLR could not make reliably anyway, since it
    // lets a byte[] pass for an sbyte[] and a uint[] for an int[].
    private Array _storage;
    private int _count;
    private FletListForm _form;

    /// <summary>Builds a list from elements the caller keeps; they are copied into this list's own array.</summary>
    public FletList(long identity, IEnumerable<FletValue> values)
    {
        Identity = identity;
        if (values.TryGetNonEnumeratedCount(out int known))
        {
            if (known == 0)
            {
                _storage = Array.Empty<long>();
                _form = FletListForm.Int64;
                return;
            }
            FletValue[] items = new FletValue[known];
            foreach (FletValue value in values)
                items[_count++] = value;
            _storage = items;
            return;
        }

        _storage = Array.Empty<long>();
        _form = FletListForm.Int64;
        foreach (FletValue value in values)
            Add(value);
        Version = 0;
    }

    private FletList(long identity, Array ownedStorage, int count, FletListForm form)
    {
        Debug.Assert(ownedStorage.GetType().GetElementType() == FletListForms.ElementType(form));
        Identity = identity;
        _storage = ownedStorage;
        _count = count;
        _form = form;
    }

    /// <summary>
    /// Builds a list over an array the caller gives up. The array must be freshly allocated and reachable
    /// from nowhere else, since this list writes through it.
    /// </summary>
    internal static FletList Adopt(long identity, FletValue[] ownedItems) =>
        ownedItems.Length == 0
            ? new FletList(identity, Array.Empty<long>(), 0, FletListForm.Int64)
            : new FletList(identity, ownedItems, ownedItems.Length, FletListForm.General);

    /// <summary>Builds a list of Ints over an array the caller gives up, in the Int form.</summary>
    internal static FletList AdoptIntegers(long identity, long[] ownedIntegers) =>
        new(identity, ownedIntegers, ownedIntegers.Length, FletListForm.Int64);

    /// <summary>Builds a list of bytes over an array the caller gives up, in the UInt8 form.</summary>
    internal static FletList AdoptBytes(long identity, byte[] ownedBytes) =>
        new(identity, ownedBytes, ownedBytes.Length, FletListForm.UInt8);

    /// <summary>An empty list in <paramref name="form"/>; the general form gives the Int form, as with no hint.</summary>
    internal static FletList CreateEmpty(long identity, FletListForm form) =>
        form == FletListForm.General
            ? new FletList(identity, Array.Empty<long>(), 0, FletListForm.Int64)
            : new FletList(identity, FletListForms.Allocate(form, 0), 0, form);

    /// <summary>
    /// A list of <paramref name="values"/>, copied into one array of the narrowest form that holds them all exactly,
    /// starting from <paramref name="preferred"/>: the form the list's static type asks for.
    /// </summary>
    internal static FletList Create(long identity, ReadOnlySpan<FletValue> values, FletListForm preferred)
    {
        if (values.IsEmpty)
            return CreateEmpty(identity, preferred);
        FletListForm form = preferred;
        foreach (FletValue value in values)
        {
            if (form == FletListForm.General)
                break;
            form = FletListForms.Accepting(form, value);
        }
        if (form == FletListForm.General)
            return new FletList(identity, values.ToArray(), values.Length, FletListForm.General);
        Array storage = FletListForms.Allocate(form, values.Length);
        for (int index = 0; index < values.Length; index++)
            FletListForms.StoreUnchecked(storage, form, index, values[index]);
        return new FletList(identity, storage, values.Length, form);
    }

    /// <summary>
    /// The slice of this list from <paramref name="start"/> toward <paramref name="end"/> (excluded) by
    /// <paramref name="step"/>, bounds already normalized by the caller: a new list, in this list's form (a list of
    /// bytes slices into a list of bytes), over one array of exactly the slice's length. The virtual machine and the
    /// IL both slice through here.
    /// </summary>
    internal FletList Slice(long identity, long start, long end, long step)
    {
        // Counted, not walked: start + i * step for i in [0, count). A step as large as a long gives one element, and
        // the quotients below cannot overflow (the bounds are within [-1, Count]).
        long count = step > 0
            ? (start < end ? 1 + (end - 1 - start) / step : 0)
            : (start > end ? 1 + (start - end - 1) / -Math.Max(step, -long.MaxValue) : 0);
        if (count == 0)
            return CreateEmpty(identity, _form); // The general form gives an empty list in the Int form.
        Array slice = FletListForms.Allocate(_form, (int)count);
        if (step == 1)
            Array.Copy(_storage, start, slice, 0, count);
        else
            FletListForms.CopyStrided(_storage, _form, (int)start, (int)step, slice, (int)count);
        return new FletList(identity, slice, (int)count, _form);
    }

    public long Identity { get; }

    public int Count => _count;

    public int Version { get; private set; }

    /// <summary>How the elements are held now; a list only ever moves to a wider form.</summary>
    internal FletListForm Form => _form;

    /// <summary>
    /// The array behind this list, of the element type its <see cref="Form"/> names; elements [0, Count) are the
    /// list. For a reader that hands the elements on in bulk — a C function, a codec — without converting them.
    /// It is only valid until the list next changes.
    /// </summary>
    internal Array Storage => _storage;

    /// <summary>Whether the elements are held as Ints, which the typed IL tier then reads directly.</summary>
    internal bool HoldsIntegers => _form == FletListForm.Int64;

    /// <summary>
    /// Whether every element is a scalar held at its width: no element refers to anything, so the list is shareable
    /// with a worker as it is.
    /// </summary>
    internal bool HoldsScalars => _form != FletListForm.General;

    /// <summary>The elements of the Int form, for a bulk copy; empty in any other form.</summary>
    internal ReadOnlySpan<long> IntegerSpan =>
        _form == FletListForm.Int64 ? Integers.AsSpan(0, _count) : default;

    /// <summary>
    /// The elements of the Int form, for what a native function wrote back through the pointer it was given:
    /// like <see cref="SetFromNative"/>, not a Froglet mutation, so the version is unchanged. Empty in any other
    /// form.
    /// </summary>
    internal Span<long> IntegerSpanForNative =>
        _form == FletListForm.Int64 ? Integers.AsSpan(0, _count) : default;

    /// <summary>The elements of the UInt8 form, for a bulk copy; empty in any other form.</summary>
    internal ReadOnlySpan<byte> ByteSpan =>
        _form == FletListForm.UInt8 ? Unsafe.As<byte[]>(_storage).AsSpan(0, _count) : default;

    private FletValue[] Items
    {
        get
        {
            Debug.Assert(_form == FletListForm.General);
            return Unsafe.As<FletValue[]>(_storage);
        }
    }

    private long[] Integers
    {
        get
        {
            Debug.Assert(_form == FletListForm.Int64);
            return Unsafe.As<long[]>(_storage);
        }
    }

    // These two read the array directly rather than through Integers: the typed IL tier inlines them into every
    // List<Int> index, and one property fewer keeps them within what the JIT inlines there.

    /// <summary>The Int at an index already checked against <see cref="Count"/>, in the Int form only.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal long GetIntegerUnchecked(int index) => Unsafe.As<long[]>(_storage)[index];

    /// <summary>Stores an Int at an index already checked against <see cref="Count"/>, in the Int form only.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetIntegerUnchecked(int index, long value)
    {
        Unsafe.As<long[]>(_storage)[index] = value;
        Version++;
    }

    /// <summary>The element at an index already checked against <see cref="Count"/>.</summary>
    /// <remarks>The indexer's throwing bounds check keeps it from being inlined into generated code.</remarks>
    internal FletValue GetUnchecked(int index) => Load(index);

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
        if (_form == FletListForm.Int64)
        {
            long[] integers = Integers;
            if (_count < integers.Length)
            {
                integers[_count++] = value;
                Version++;
                return;
            }
        }
        Add(FletValue.FromInteger(value));
    }

    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return Load(index);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private FletValue Load(int index) => _form switch
    {
        FletListForm.General => Items[index],
        FletListForm.Int64 => FletValue.FromInteger(Integers[index]),
        _ => FletListForms.LoadUnchecked(_storage, _form, index)
    };

    private void Store(int index, FletValue value)
    {
        if (_form == FletListForm.General)
        {
            Items[index] = value;
            return;
        }
        FletListForm accepting = FletListForms.Accepting(_form, value);
        if (accepting != _form)
            MoveTo(accepting);
        FletListForms.StoreUnchecked(_storage, _form, index, value);
    }

    /// <summary>
    /// Sorts a list in the Int form in place, ascending, and moves the version (List.sort, FletListSort). Equal Ints
    /// are indistinguishable, so an unstable sort orders them exactly as the stable one would.
    /// </summary>
    internal void SortIntegers()
    {
        Array.Sort(Integers, 0, _count);
        Version++;
    }

    /// <summary>
    /// Writes <paramref name="ordered"/> — this list's own elements, sorted — over them, and moves the version once
    /// (List.sort, FletListSort). It holds exactly <see cref="Count"/> values, so the list keeps its form.
    /// </summary>
    internal void StoreSorted(ReadOnlySpan<FletValue> ordered)
    {
        if (ordered.Length != _count)
            throw new ArgumentException("A sorted list must hold the list's own elements.", nameof(ordered));
        for (int index = 0; index < ordered.Length; index++)
            Store(index, ordered[index]);
        Version++;
    }

    /// <summary>
    /// Moves the elements to a wider form, for good, keeping the capacity: something the present form cannot hold
    /// exactly is arriving.
    /// </summary>
    private void MoveTo(FletListForm form)
    {
        Array wider = FletListForms.Allocate(form, Math.Max(_storage.Length, 4));
        for (int index = 0; index < _count; index++)
            FletListForms.StoreUnchecked(wider, form, index, Load(index));
        _storage = wider;
        _form = form;
    }

    public IReadOnlyList<FletValue> Values => this;

    public void Add(FletValue value)
    {
        if (_count == _storage.Length)
            Grow();
        Store(_count, value);
        _count++;
        Version++;
    }

    private void Grow()
    {
        Array larger = FletListForms.Allocate(_form, _storage.Length == 0 ? 4 : _storage.Length * 2);
        Array.Copy(_storage, larger, _count);
        _storage = larger;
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
        FletValue value = Load(index);
        Array.Copy(_storage, index + 1, _storage, index, _count - index - 1);
        _count--;
        // Cleared rather than left behind: a removed element must not keep what it referenced alive.
        if (_form == FletListForm.General)
            Items[_count] = default;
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
        if (_form == FletListForm.General)
            Array.Clear(_storage, length, _count - length);
        _count = length;
        Version++;
        return true;
    }

    public void Clear()
    {
        if (_count == 0)
            return;

        if (_form == FletListForm.General)
            Array.Clear(_storage, 0, _count);
        _count = 0;
        Version++;
    }

    public bool Contains(FletValue value) => IndexOf(value) >= 0;

    public int IndexOf(FletValue value)
    {
        for (int index = 0; index < _count; index++)
        {
            if (Load(index).Equals(value))
                return index;
        }

        return -1;
    }
}

/// <summary>How a <see cref="FletList"/> holds its elements: the element type of its array.</summary>
/// <remarks>
/// The numbering is part of the bytecode: a <c>CreateList</c> instruction carries the form its static type asks for
/// in its second operand, 0 meaning no hint. Never renumber.
/// </remarks>
internal enum FletListForm : byte
{
    /// <summary><see cref="FletValue"/>[]: anything.</summary>
    General = 0,

    /// <summary><see cref="long"/>[]: Ints of any range. Also the form an empty list with no hint starts in.</summary>
    Int64 = 1,

    /// <summary><see cref="sbyte"/>[].</summary>
    Int8 = 2,

    /// <summary><see cref="byte"/>[].</summary>
    UInt8 = 3,

    /// <summary><see cref="short"/>[].</summary>
    Int16 = 4,

    /// <summary><see cref="ushort"/>[].</summary>
    UInt16 = 5,

    /// <summary><see cref="int"/>[].</summary>
    Int32 = 6,

    /// <summary><see cref="uint"/>[].</summary>
    UInt32 = 7,

    /// <summary><see cref="float"/>[]: Floats that a <see cref="float"/> holds exactly, bit for bit.</summary>
    Float32 = 8,

    /// <summary><see cref="double"/>[]: Floats.</summary>
    Float64 = 9,

    /// <summary><see cref="bool"/>[].</summary>
    Bool = 10
}

/// <summary>The forms of <see cref="FletList"/>: which values each holds, and how it reads and writes them.</summary>
internal static class FletListForms
{
    /// <summary>The highest form; every value from 0 to it is a form.</summary>
    internal const FletListForm Last = FletListForm.Bool;

    /// <summary>
    /// The form a list whose elements have static type <paramref name="elementTypeName"/> starts in, or
    /// <see cref="FletListForm.General"/> when that type is not a scalar held at a width: a nullable type, a type
    /// parameter, a newtype, an object.
    /// </summary>
    internal static FletListForm ForElementType(string elementTypeName) => elementTypeName switch
    {
        FletTypeFacts.Int or FletTypeFacts.Int64 or "UInt64" => FletListForm.Int64,
        "Int8" => FletListForm.Int8,
        "UInt8" or FletTypeFacts.Byte => FletListForm.UInt8,
        "Int16" => FletListForm.Int16,
        "UInt16" => FletListForm.UInt16,
        "Int32" => FletListForm.Int32,
        "UInt32" => FletListForm.UInt32,
        "Float32" => FletListForm.Float32,
        FletTypeFacts.Float or FletTypeFacts.Float64 => FletListForm.Float64,
        FletTypeFacts.Bool => FletListForm.Bool,
        _ => FletListForm.General
    };

    /// <summary>The form a value of static type <paramref name="listTypeName"/> starts in, if it is a list type.</summary>
    internal static FletListForm ForListType(string listTypeName) =>
        FletTypeFacts.TryGetListElementType(listTypeName, out string element)
            ? ForElementType(element)
            : FletListForm.General;

    /// <summary>The form a bytecode operand names, or the general form for anything that is not one.</summary>
    internal static FletListForm FromOperand(int operand) =>
        operand is > 0 and <= (int)Last ? (FletListForm)operand : FletListForm.General;

    internal static Type ElementType(FletListForm form) => form switch
    {
        FletListForm.General => typeof(FletValue),
        FletListForm.Int64 => typeof(long),
        FletListForm.Int8 => typeof(sbyte),
        FletListForm.UInt8 => typeof(byte),
        FletListForm.Int16 => typeof(short),
        FletListForm.UInt16 => typeof(ushort),
        FletListForm.Int32 => typeof(int),
        FletListForm.UInt32 => typeof(uint),
        FletListForm.Float32 => typeof(float),
        FletListForm.Float64 => typeof(double),
        FletListForm.Bool => typeof(bool),
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };

    internal static Array Allocate(FletListForm form, int length) => form switch
    {
        FletListForm.General => length == 0 ? Array.Empty<FletValue>() : new FletValue[length],
        FletListForm.Int64 => length == 0 ? Array.Empty<long>() : new long[length],
        FletListForm.Int8 => length == 0 ? Array.Empty<sbyte>() : new sbyte[length],
        FletListForm.UInt8 => length == 0 ? Array.Empty<byte>() : new byte[length],
        FletListForm.Int16 => length == 0 ? Array.Empty<short>() : new short[length],
        FletListForm.UInt16 => length == 0 ? Array.Empty<ushort>() : new ushort[length],
        FletListForm.Int32 => length == 0 ? Array.Empty<int>() : new int[length],
        FletListForm.UInt32 => length == 0 ? Array.Empty<uint>() : new uint[length],
        FletListForm.Float32 => length == 0 ? Array.Empty<float>() : new float[length],
        FletListForm.Float64 => length == 0 ? Array.Empty<double>() : new double[length],
        FletListForm.Bool => length == 0 ? Array.Empty<bool>() : new bool[length],
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };

    /// <summary>
    /// <paramref name="form"/> if it holds <paramref name="value"/> exactly, else the narrowest wider form that does:
    /// Int for an Int out of a narrow range, Float for a Float a <see cref="float"/> would round, general otherwise.
    /// </summary>
    internal static FletListForm Accepting(FletListForm form, FletValue value)
    {
        long bits = value.RawBits;
        switch (value.Kind)
        {
            case FletValueKind.Integer:
                return form switch
                {
                    FletListForm.General or FletListForm.Int64 => form,
                    FletListForm.Int8 => bits is >= sbyte.MinValue and <= sbyte.MaxValue ? form : FletListForm.Int64,
                    FletListForm.UInt8 => bits is >= byte.MinValue and <= byte.MaxValue ? form : FletListForm.Int64,
                    FletListForm.Int16 => bits is >= short.MinValue and <= short.MaxValue ? form : FletListForm.Int64,
                    FletListForm.UInt16 => bits is >= ushort.MinValue and <= ushort.MaxValue ? form : FletListForm.Int64,
                    FletListForm.Int32 => bits is >= int.MinValue and <= int.MaxValue ? form : FletListForm.Int64,
                    FletListForm.UInt32 => bits is >= uint.MinValue and <= uint.MaxValue ? form : FletListForm.Int64,
                    _ => FletListForm.General
                };
            case FletValueKind.Float:
                if (form == FletListForm.Float32)
                {
                    // Bit for bit, so -0.0 and every NaN payload come back as they went in, or the list widens.
                    float narrow = (float)BitConverter.Int64BitsToDouble(bits);
                    return BitConverter.DoubleToInt64Bits(narrow) == bits ? form : FletListForm.Float64;
                }
                return form == FletListForm.Float64 ? form : FletListForm.General;
            case FletValueKind.Bool:
                return form == FletListForm.Bool ? form : FletListForm.General;
            default:
                return FletListForm.General;
        }
    }

    /// <summary>Stores a value <see cref="Accepting"/> says <paramref name="form"/> holds.</summary>
    internal static void StoreUnchecked(Array storage, FletListForm form, int index, FletValue value)
    {
        long bits = value.RawBits;
        switch (form)
        {
            case FletListForm.General:
                Unsafe.As<FletValue[]>(storage)[index] = value;
                break;
            case FletListForm.Int64:
                Unsafe.As<long[]>(storage)[index] = bits;
                break;
            case FletListForm.Int8:
                Unsafe.As<sbyte[]>(storage)[index] = (sbyte)bits;
                break;
            case FletListForm.UInt8:
                Unsafe.As<byte[]>(storage)[index] = (byte)bits;
                break;
            case FletListForm.Int16:
                Unsafe.As<short[]>(storage)[index] = (short)bits;
                break;
            case FletListForm.UInt16:
                Unsafe.As<ushort[]>(storage)[index] = (ushort)bits;
                break;
            case FletListForm.Int32:
                Unsafe.As<int[]>(storage)[index] = (int)bits;
                break;
            case FletListForm.UInt32:
                Unsafe.As<uint[]>(storage)[index] = (uint)bits;
                break;
            case FletListForm.Float32:
                Unsafe.As<float[]>(storage)[index] = (float)BitConverter.Int64BitsToDouble(bits);
                break;
            case FletListForm.Float64:
                Unsafe.As<double[]>(storage)[index] = BitConverter.Int64BitsToDouble(bits);
                break;
            case FletListForm.Bool:
                Unsafe.As<bool[]>(storage)[index] = bits != 0;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }
    }

    /// <summary>The element at <paramref name="index"/> as the value it was stored as.</summary>
    internal static FletValue LoadUnchecked(Array storage, FletListForm form, int index) => form switch
    {
        FletListForm.General => Unsafe.As<FletValue[]>(storage)[index],
        FletListForm.Int64 => FletValue.FromInteger(Unsafe.As<long[]>(storage)[index]),
        FletListForm.Int8 => FletValue.FromInteger(Unsafe.As<sbyte[]>(storage)[index]),
        FletListForm.UInt8 => FletValue.FromInteger(Unsafe.As<byte[]>(storage)[index]),
        FletListForm.Int16 => FletValue.FromInteger(Unsafe.As<short[]>(storage)[index]),
        FletListForm.UInt16 => FletValue.FromInteger(Unsafe.As<ushort[]>(storage)[index]),
        FletListForm.Int32 => FletValue.FromInteger(Unsafe.As<int[]>(storage)[index]),
        FletListForm.UInt32 => FletValue.FromInteger(Unsafe.As<uint[]>(storage)[index]),
        FletListForm.Float32 => FletValue.FromFloat(Unsafe.As<float[]>(storage)[index]),
        FletListForm.Float64 => FletValue.FromFloat(Unsafe.As<double[]>(storage)[index]),
        FletListForm.Bool => FletValue.FromBoolean(Unsafe.As<bool[]>(storage)[index]),
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };

    /// <summary>Copies <paramref name="count"/> elements from <paramref name="start"/> by <paramref name="step"/>.</summary>
    internal static void CopyStrided(Array source, FletListForm form, int start, int step, Array target, int count)
    {
        for (int index = 0, from = start; index < count; index++, from += step)
            StoreUnchecked(target, form, index, LoadUnchecked(source, form, from));
    }
}
