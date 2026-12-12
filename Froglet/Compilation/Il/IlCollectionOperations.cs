using System.Reflection;
using System.Runtime.CompilerServices;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Compilation.Il;

/// <summary>
/// The collection operations typed IL calls instead of the general helpers: a list read, write or iteration
/// step with an index already in range answered inline, and every other case — a negative index, an index out
/// of range, a map, another collection, a value that is no collection — handed to the general helper, so the
/// error is the one the virtual machine raises.
/// </summary>
/// <remarks>
/// The class is internal, and its hot operations are public within it: the JIT does not inline a member that
/// generated code reaches only through its access-check exemption, and these are meant to be inlined.
/// </remarks>
internal static partial class IlCollectionOperations
{
    internal static MethodInfo Method(string name) =>
        typeof(IlCollectionOperations).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ??
        throw new MissingMethodException(nameof(IlCollectionOperations), name);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue GetIndex(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(receiver);
            if ((ulong)index < (ulong)list.Count)
                return list.GetUnchecked((int)index);
        }
        return IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(index));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SetIndex(FletValue receiver, long index, FletValue value)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(receiver);
            if ((ulong)index < (ulong)list.Count)
            {
                list.SetUnchecked((int)index, value);
                return value;
            }
        }
        return IlDynamicOperations.SetIndex(receiver, FletValue.FromInteger(index), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long GetIterationVersion(FletValue collection) =>
        collection.Kind == FletValueKind.List
            ? FletValueAccess.List(collection).Version
            : IlDynamicOperations.GetIterationVersion(collection);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long GetIterationCount(FletValue collection, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(collection);
            if (list.Version == expectedVersion)
                return list.Count;
        }
        return IlDynamicOperations.GetIterationCount(collection, expectedVersion);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue GetIterationItem(FletValue collection, long index, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(collection);
            if (list.Version == expectedVersion && (ulong)index < (ulong)list.Count)
                return list.GetUnchecked((int)index);
        }
        return IlDynamicOperations.GetIterationItem(collection, index, expectedVersion);
    }

    /// <summary>for (key, value in map): an insertion-ordered Map's value read in place, the rest dynamically.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue GetIterationValue(FletValue collection, long index, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.Map)
        {
            FletMap map = FletValueAccess.Map(collection);
            if (map.Version == expectedVersion && (ulong)index < (ulong)map.Count)
                return map.GetValueAt((int)index);
        }
        return IlDynamicOperations.GetIterationValue(collection, index, expectedVersion);
    }

    // The Int forms: a List<Int> holds its elements as longs, read and written here without a FletValue in
    // between. Every other case takes the general path above and converts, exactly as before.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long GetInt64(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(receiver);
            if (list.HoldsIntegers && (ulong)index < (ulong)list.Count)
                return list.GetIntegerUnchecked((int)index);
        }
        return GetInt64Slow(receiver, index);
    }

    // The slow ends of the Int forms stay out of line: inlined, the general path they take grew every List<Int>
    // index of generated code tenfold, and its FletValue temporaries were zeroed on every entry to the function.
    // A Map with an Int key is what reaches the slow ends most: an element reference (map[key] = value) knows no
    // receiver type, so it comes here, and is answered without a dynamic value in between.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long GetInt64Slow(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.Map &&
            FletValueAccess.Map(receiver).TryGetIntegerValue(index, out FletValue value) &&
            value.Kind == FletValueKind.Integer)
        {
            return value.RawBits;
        }
        return IlDynamicOperations.UnboxInt64(GetIndex(receiver, index));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SetInt64(FletValue receiver, long index, long value)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(receiver);
            if (list.HoldsIntegers && (ulong)index < (ulong)list.Count)
            {
                list.SetIntegerUnchecked((int)index, value);
                return value;
            }
        }
        return SetInt64Slow(receiver, index, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SetInt64Slow(FletValue receiver, long index, long value)
    {
        if (receiver.Kind == FletValueKind.Map)
        {
            FletValueAccess.Map(receiver).SetInteger(index, FletValue.FromInteger(value));
            return value;
        }
        return IlDynamicOperations.UnboxInt64(SetIndex(receiver, index, FletValue.FromInteger(value)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long GetIterationInt64(FletValue collection, long index, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = FletValueAccess.List(collection);
            if (list.HoldsIntegers && list.Version == expectedVersion && (ulong)index < (ulong)list.Count)
                return list.GetIntegerUnchecked((int)index);
        }
        return GetIterationInt64Slow(collection, index, expectedVersion);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long GetIterationInt64Slow(FletValue collection, long index, long expectedVersion) =>
        IlDynamicOperations.UnboxInt64(GetIterationItem(collection, index, expectedVersion));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryListAddInt64(FletValue receiver, long value)
    {
        if (receiver.Kind != FletValueKind.List)
            return false;
        FletValueAccess.List(receiver).AddInteger(value);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long StoreElementInt64(IlElementReference reference, long value)
    {
        if (reference.Index.Kind == FletValueKind.Integer)
        {
            // map[key] = value is a statement, so it is an element reference too: a Map stores in place.
            if (reference.Receiver.Kind != FletValueKind.Map)
                return SetInt64(reference.Receiver, FletValueAccess.Integer(reference.Index), value);
            FletValueAccess.Map(reference.Receiver).SetInteger(reference.Index.RawBits, FletValue.FromInteger(value));
            return value;
        }
        return IlDynamicOperations.UnboxInt64(
            IlDynamicOperations.SetIndex(reference.Receiver, reference.Index, FletValue.FromInteger(value)));
    }

    /// <summary>
    /// A list whose static type asks for a form (FletListForm): the elements copied once into the narrowest array
    /// that holds them all.
    /// </summary>
    public static FletValue CreateListOfForm(int contextId, FletValue[] values, int form) =>
        IlDynamicOperations.GetContext(contextId).CreateListOfForm(values, FletListForms.FromOperand(form));

    /// <summary>A list literal of Ints, built straight into the Int form.</summary>
    public static FletValue CreateIntegerList(int contextId, long[] values) =>
        IlDynamicOperations.GetContext(contextId).CreateIntegerList(values);

    /// <summary><c>list.add(value)</c> on a list; anything else goes through the host as before.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryListAdd(FletValue receiver, FletValue value)
    {
        if (receiver.Kind != FletValueKind.List)
            return false;
        FletValueAccess.List(receiver).Add(value);
        return true;
    }

    /// <summary>The length of a list, a map or a string, or -1 for any other receiver.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long TryLength(FletValue receiver) => receiver.Kind switch
    {
        FletValueKind.List => FletValueAccess.List(receiver).Count,
        FletValueKind.Map => FletValueAccess.Map(receiver).Count,
        FletValueKind.String => FletValueAccess.String(receiver).Length,
        _ => -1
    };

    /// <summary><c>map.containsKey(key)</c> on a map: 1 or 0, or -1 for any other receiver.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int TryContainsKey(FletValue receiver, FletValue key) =>
        receiver.Kind == FletValueKind.Map ? (FletValueAccess.Map(receiver).ContainsKey(key) ? 1 : 0) : -1;

    /// <summary>
    /// A reference to an element, held as the receiver and the index rather than as the reference object the
    /// runtime allocates: what <c>values[i] = x</c> and <c>values[i] += x</c> lower to. It becomes that
    /// object only where something other than a load or a store receives it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue LoadElement(IlElementReference reference) =>
        reference.Index.Kind == FletValueKind.Integer
            ? GetIndex(reference.Receiver, FletValueAccess.Integer(reference.Index))
            : IlDynamicOperations.GetIndex(reference.Receiver, reference.Index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue StoreElement(IlElementReference reference, FletValue value) =>
        reference.Index.Kind == FletValueKind.Integer
            ? SetIndex(reference.Receiver, FletValueAccess.Integer(reference.Index), value)
            : IlDynamicOperations.SetIndex(reference.Receiver, reference.Index, value);

    public static FletValue MaterializeElement(IlElementReference reference) =>
        FletValue.FromIndexReference(reference.Receiver, reference.Index);

    /// <summary>
    /// Whether a native member the host resolves for this receiver type and name is the standard library's
    /// own, which is the only case where typed IL may answer it inline: a host that registers its own member
    /// keeps it.
    /// </summary>
    internal static bool IsStandardMember(
        Hosting.FletHost? host,
        string typeName,
        string memberName,
        string implementationName)
    {
        if (host is null || !host.TryResolveMember(typeName, memberName, out Hosting.NativeMemberDescriptor? member))
            return false;
        MethodInfo? standard = typeof(StandardFletModule).GetMethod(
            implementationName, BindingFlags.NonPublic | BindingFlags.Static);
        return standard is not null && member!.Implementation.Method == standard;
    }
}

/// <summary>An element reference that has not become a runtime reference object.</summary>
internal readonly struct IlElementReference(FletValue receiver, FletValue index)
{
    public readonly FletValue Receiver = receiver;
    public readonly FletValue Index = index;
}
