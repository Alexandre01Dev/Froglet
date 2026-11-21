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
internal static class IlCollectionOperations
{
    internal static MethodInfo Method(string name) =>
        typeof(IlCollectionOperations).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) ??
        throw new MissingMethodException(nameof(IlCollectionOperations), name);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue GetIndex(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = receiver.AsList();
            if ((ulong)index < (ulong)list.Count)
                return list[(int)index];
        }
        return IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(index));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue SetIndex(FletValue receiver, long index, FletValue value)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = receiver.AsList();
            if ((ulong)index < (ulong)list.Count)
            {
                list[(int)index] = value;
                return value;
            }
        }
        return IlDynamicOperations.SetIndex(receiver, FletValue.FromInteger(index), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long GetIterationVersion(FletValue collection) =>
        collection.Kind == FletValueKind.List
            ? collection.AsList().Version
            : IlDynamicOperations.GetIterationVersion(collection);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long GetIterationCount(FletValue collection, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = collection.AsList();
            if (list.Version == expectedVersion)
                return list.Count;
        }
        return IlDynamicOperations.GetIterationCount(collection, expectedVersion);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue GetIterationItem(FletValue collection, long index, long expectedVersion)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = collection.AsList();
            if (list.Version == expectedVersion && (ulong)index < (ulong)list.Count)
                return list[(int)index];
        }
        return IlDynamicOperations.GetIterationItem(collection, index, expectedVersion);
    }

    /// <summary><c>list.add(value)</c> on a list; anything else goes through the host as before.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryListAdd(FletValue receiver, FletValue value)
    {
        if (receiver.Kind != FletValueKind.List)
            return false;
        receiver.AsList().Add(value);
        return true;
    }

    /// <summary>The length of a list, a map or a string, or -1 for any other receiver.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long TryLength(FletValue receiver) => receiver.Kind switch
    {
        FletValueKind.List => receiver.AsList().Count,
        FletValueKind.Map => receiver.AsMap().Count,
        FletValueKind.String => receiver.AsString().Length,
        _ => -1
    };

    /// <summary><c>map.containsKey(key)</c> on a map: 1 or 0, or -1 for any other receiver.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryContainsKey(FletValue receiver, FletValue key) =>
        receiver.Kind == FletValueKind.Map ? (receiver.AsMap().ContainsKey(key) ? 1 : 0) : -1;

    /// <summary>
    /// A reference to an element, held as the receiver and the index rather than as the reference object the
    /// runtime allocates: what <c>values[i] = x</c> and <c>values[i] += x</c> lower to. It becomes that
    /// object only where something other than a load or a store receives it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue LoadElement(IlElementReference reference) =>
        reference.Index.Kind == FletValueKind.Integer
            ? GetIndex(reference.Receiver, reference.Index.AsInteger())
            : IlDynamicOperations.GetIndex(reference.Receiver, reference.Index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FletValue StoreElement(IlElementReference reference, FletValue value) =>
        reference.Index.Kind == FletValueKind.Integer
            ? SetIndex(reference.Receiver, reference.Index.AsInteger(), value)
            : IlDynamicOperations.SetIndex(reference.Receiver, reference.Index, value);

    internal static FletValue MaterializeElement(IlElementReference reference) =>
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
