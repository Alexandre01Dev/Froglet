using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// The standard members of Deque, Set, SlotMap, PriorityQueue, Map, SortedMap, PersistentMap and PersistentList,
/// called directly by typed IL instead of through the host. The emitter calls one only after testing the receiver's
/// kind and only when the host's member is the standard library's (<see cref="IsStandardMember"/>); each raises the
/// error the standard member reports, with its code and message, so a failure reads the same on both paths.
/// </summary>
internal static partial class IlCollectionOperations
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DequePushBack(FletValue receiver, FletValue value) => AsDeque(receiver).PushBack(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DequePushFront(FletValue receiver, FletValue value) => AsDeque(receiver).PushFront(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DequePushBackInt64(FletValue receiver, long value) => AsDeque(receiver).PushBackInteger(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DequePushFrontInt64(FletValue receiver, long value) => AsDeque(receiver).PushFrontInteger(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue DequePopFront(FletValue receiver)
    {
        FletDeque deque = AsDeque(receiver);
        if (deque.Count == 0)
            ThrowFailure("FLET2507", "popFront() requires a non-empty Deque.");
        return deque.PopFront();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue DequePopBack(FletValue receiver)
    {
        FletDeque deque = AsDeque(receiver);
        if (deque.Count == 0)
            ThrowFailure("FLET2507", "popBack() requires a non-empty Deque.");
        return deque.PopBack();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long DequePopFrontInt64(FletValue receiver)
    {
        FletDeque deque = AsDeque(receiver);
        if (deque.Count == 0)
            ThrowFailure("FLET2507", "popFront() requires a non-empty Deque.");
        return deque.HoldsIntegers ? deque.PopFrontInteger() : ToInt64(deque.PopFront());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long DequePopBackInt64(FletValue receiver)
    {
        FletDeque deque = AsDeque(receiver);
        if (deque.Count == 0)
            ThrowFailure("FLET2507", "popBack() requires a non-empty Deque.");
        return deque.HoldsIntegers ? deque.PopBackInteger() : ToInt64(deque.PopBack());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetAdd(FletValue receiver, FletValue value) => AsSet(receiver).Add(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetContains(FletValue receiver, FletValue value) => AsSet(receiver).Contains(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetRemove(FletValue receiver, FletValue value) => AsSet(receiver).Remove(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetAddInt64(FletValue receiver, long value) => AsSet(receiver).AddInteger(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetContainsInt64(FletValue receiver, long value) => AsSet(receiver).ContainsInteger(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetRemoveInt64(FletValue receiver, long value) => AsSet(receiver).RemoveInteger(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SlotMapInsert(FletValue receiver, FletValue value) =>
        value.Kind == FletValueKind.Integer
            ? AsSlotMap(receiver).InsertInteger(value.RawBits)
            : AsSlotMap(receiver).Insert(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SlotMapInsertInt64(FletValue receiver, long value) => AsSlotMap(receiver).InsertInteger(value);

    // A handle that is not an Int names nothing, as the standard members read it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SlotMapGet(FletValue receiver, FletValue handle) =>
        handle.Kind == FletValueKind.Integer && AsSlotMap(receiver).TryGet(handle.RawBits, out FletValue value)
            ? value
            : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SlotMapContains(FletValue receiver, FletValue handle) =>
        handle.Kind == FletValueKind.Integer && AsSlotMap(receiver).Contains(handle.RawBits);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SlotMapRemove(FletValue receiver, FletValue handle) =>
        handle.Kind == FletValueKind.Integer && AsSlotMap(receiver).Remove(handle.RawBits);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SlotMapSet(FletValue receiver, FletValue handle, FletValue value) =>
        handle.Kind == FletValueKind.Integer && AsSlotMap(receiver).Set(handle.RawBits, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void PriorityQueuePush(FletValue receiver, FletValue item, FletValue priority)
    {
        double order = Priority(priority);
        if (item.Kind == FletValueKind.Integer)
            AsPriorityQueue(receiver).PushInteger(item.RawBits, order);
        else
            AsPriorityQueue(receiver).Push(item, order);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void PriorityQueuePushInt64(FletValue receiver, long item, FletValue priority) =>
        AsPriorityQueue(receiver).PushInteger(item, Priority(priority));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PriorityQueuePop(FletValue receiver)
    {
        FletPriorityQueue queue = AsPriorityQueue(receiver);
        if (queue.Count == 0)
            ThrowFailure("FLET2507", "pop() requires a non-empty PriorityQueue.");
        return queue.HoldsIntegers ? FletValue.FromInteger(queue.PopInteger()) : queue.Pop();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PriorityQueuePopInt64(FletValue receiver)
    {
        FletPriorityQueue queue = AsPriorityQueue(receiver);
        if (queue.Count == 0)
            ThrowFailure("FLET2507", "pop() requires a non-empty PriorityQueue.");
        return queue.HoldsIntegers ? queue.PopInteger() : ToInt64(queue.Pop());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PriorityQueuePeek(FletValue receiver)
    {
        FletPriorityQueue queue = AsPriorityQueue(receiver);
        if (queue.Count == 0)
            ThrowFailure("FLET2507", "peek() requires a non-empty PriorityQueue.");
        return queue.Peek();
    }

    // The priority as the standard push reads it: an Int or a Float, never NaN.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Priority(FletValue priority)
    {
        double order = priority.Kind == FletValueKind.Integer ? priority.RawBits : priority.RawFloat;
        if (priority.Kind is not (FletValueKind.Integer or FletValueKind.Float) || double.IsNaN(order))
            ThrowFailure("FLET3002", "push priority must be an Int or a Float other than NaN.");
        return order;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapGet(FletValue receiver, FletValue key) =>
        AsMap(receiver).TryGetValue(key, out FletValue value) ? value : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MapRemove(FletValue receiver, FletValue key) => AsMap(receiver).Remove(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapGetInt64(FletValue receiver, long key) =>
        AsMap(receiver).TryGetIntegerValue(key, out FletValue value) ? value : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MapRemoveInt64(FletValue receiver, long key) => AsMap(receiver).RemoveInteger(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MapContainsKey(FletValue receiver, FletValue key) => AsMap(receiver).ContainsKey(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MapContainsKeyInt64(FletValue receiver, long key) => AsMap(receiver).ContainsInteger(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SortedMapGet(FletValue receiver, FletValue key) =>
        AsSortedMap(receiver).TryGetValue(key, out FletValue value) ? value : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SortedMapContainsKey(FletValue receiver, FletValue key) =>
        AsSortedMap(receiver).ContainsKey(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SortedMapRemove(FletValue receiver, FletValue key) => AsSortedMap(receiver).Remove(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SortedMapFloor(FletValue receiver, FletValue key) =>
        AsSortedMap(receiver).TryFloor(key, out FletValue floor) ? floor : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SortedMapCeiling(FletValue receiver, FletValue key) =>
        AsSortedMap(receiver).TryCeiling(key, out FletValue ceiling) ? ceiling : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentMapGet(FletValue receiver, FletValue key) =>
        AsPersistentMap(receiver).TryGetValue(key, out FletValue value) ? value : FletValue.Null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool PersistentMapContainsKey(FletValue receiver, FletValue key) =>
        AsPersistentMap(receiver).ContainsKey(key);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentMapSet(FletValue receiver, FletValue key, FletValue value) =>
        FletValue.FromPersistentMap(AsPersistentMap(receiver).Set(key, value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentMapRemove(FletValue receiver, FletValue key) =>
        FletValue.FromPersistentMap(AsPersistentMap(receiver).Remove(key));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentListAdd(FletValue receiver, FletValue value) =>
        FletValue.FromPersistentList(AsPersistentList(receiver).Add(value));

    // An index counts from the end when negative, as the standard member reads it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentListSet(FletValue receiver, FletValue index, FletValue value)
    {
        if (index.Kind != FletValueKind.Integer)
            ThrowFailure("FLET2501", "PersistentList index must be an Int within bounds.");
        return PersistentListSetInt64(receiver, index.RawBits, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentListSetInt64(FletValue receiver, long index, FletValue value)
    {
        FletPersistentList list = AsPersistentList(receiver);
        if (index < 0)
            index += list.Count;
        if ((ulong)index >= (ulong)list.Count)
            ThrowFailure("FLET2501", "PersistentList index must be an Int within bounds.");
        return FletValue.FromPersistentList(list.Set((int)index, value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long DequeLength(FletValue receiver) => AsDeque(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SetLength(FletValue receiver) => AsSet(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SlotMapLength(FletValue receiver) => AsSlotMap(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PriorityQueueLength(FletValue receiver) => AsPriorityQueue(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long MapLength(FletValue receiver) => AsMap(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SortedMapLength(FletValue receiver) => AsSortedMap(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PersistentMapLength(FletValue receiver) => AsPersistentMap(receiver).Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PersistentListLength(FletValue receiver) => AsPersistentList(receiver).Count;

    /// <summary>
    /// <c>map[key]</c> on a value statically a Map: the stored value, or — a missing key, a receiver that is no
    /// Map — the general read, which raises the virtual machine's error.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapGetIndex(FletValue receiver, FletValue key)
    {
        if (receiver.Kind == FletValueKind.Map && AsMap(receiver).TryGetValue(key, out FletValue value))
            return value;
        return IlDynamicOperations.GetIndex(receiver, key);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long MapGetIndexInt64(FletValue receiver, FletValue key)
    {
        if (receiver.Kind == FletValueKind.Map && AsMap(receiver).TryGetValue(key, out FletValue value) &&
            value.Kind == FletValueKind.Integer)
        {
            return value.RawBits;
        }
        return IlDynamicOperations.UnboxInt64(IlDynamicOperations.GetIndex(receiver, key));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapSetIndex(FletValue receiver, FletValue key, FletValue value)
    {
        if (receiver.Kind != FletValueKind.Map)
            return IlDynamicOperations.SetIndex(receiver, key, value);
        AsMap(receiver).Set(key, value);
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long MapSetIndexInt64(FletValue receiver, FletValue key, long value)
    {
        if (receiver.Kind != FletValueKind.Map)
            return IlDynamicOperations.UnboxInt64(IlDynamicOperations.SetIndex(receiver, key, FletValue.FromInteger(value)));
        AsMap(receiver).Set(key, FletValue.FromInteger(value));
        return value;
    }

    // The forms of map[key] and map[key] = value with an Int key, which reaches the table as a long.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapGetIndexByInt64(FletValue receiver, long key)
    {
        if (receiver.Kind == FletValueKind.Map && AsMap(receiver).TryGetIntegerValue(key, out FletValue value))
            return value;
        return IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(key));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long MapGetIndexInt64ByInt64(FletValue receiver, long key)
    {
        if (receiver.Kind == FletValueKind.Map && AsMap(receiver).TryGetIntegerValue(key, out FletValue value) &&
            value.Kind == FletValueKind.Integer)
        {
            return value.RawBits;
        }
        return MapGetIndexInt64ByInt64Slow(receiver, key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MapGetIndexInt64ByInt64Slow(FletValue receiver, long key) =>
        IlDynamicOperations.UnboxInt64(IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(key)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue MapSetIndexByInt64(FletValue receiver, long key, FletValue value)
    {
        if (receiver.Kind != FletValueKind.Map)
            return IlDynamicOperations.SetIndex(receiver, FletValue.FromInteger(key), value);
        AsMap(receiver).SetInteger(key, value);
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long MapSetIndexInt64ByInt64(FletValue receiver, long key, long value)
    {
        if (receiver.Kind != FletValueKind.Map)
            return MapSetIndexInt64ByInt64Slow(receiver, key, value);
        AsMap(receiver).SetInteger(key, FletValue.FromInteger(value));
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MapSetIndexInt64ByInt64Slow(FletValue receiver, long key, long value) =>
        IlDynamicOperations.UnboxInt64(
            IlDynamicOperations.SetIndex(receiver, FletValue.FromInteger(key), FletValue.FromInteger(value)));

    /// <summary>
    /// <c>list[index]</c> on a value statically a PersistentList with an Int index in range; a negative index, one
    /// out of range or another receiver takes the general read, and its error.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue PersistentListGetIndex(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.PersistentList)
        {
            FletPersistentList list = AsPersistentList(receiver);
            if ((ulong)index < (ulong)list.Count)
                return list.GetUnchecked((int)index);
        }
        return IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(index));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long PersistentListGetIndexInt64(FletValue receiver, long index)
    {
        if (receiver.Kind == FletValueKind.PersistentList)
        {
            FletPersistentList list = AsPersistentList(receiver);
            if ((ulong)index < (ulong)list.Count && list.TryGetIntegerUnchecked((int)index, out long value))
                return value;
        }
        return PersistentListGetIndexInt64Slow(receiver, index);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long PersistentListGetIndexInt64Slow(FletValue receiver, long index) =>
        IlDynamicOperations.UnboxInt64(IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(index)));

    /// <summary><c>slots[handle]</c> on a value statically a SlotMap; a stale handle takes the general read and its error.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SlotMapGetIndex(FletValue receiver, long handle)
    {
        if (receiver.Kind == FletValueKind.SlotMap && AsSlotMap(receiver).TryGet(handle, out FletValue value))
            return value;
        return IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(handle));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long SlotMapGetIndexInt64(FletValue receiver, long handle)
    {
        if (receiver.Kind == FletValueKind.SlotMap)
        {
            FletSlotMap slots = AsSlotMap(receiver);
            if (slots.TryGetInteger(handle, out long integer))
                return integer;
            if (!slots.HoldsIntegers && slots.TryGet(handle, out FletValue value) &&
                value.Kind == FletValueKind.Integer)
            {
                return value.RawBits;
            }
        }
        return IlDynamicOperations.UnboxInt64(IlDynamicOperations.GetIndex(receiver, FletValue.FromInteger(handle)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long ToInt64(FletValue value) =>
        value.Kind == FletValueKind.Integer ? value.RawBits : IlDynamicOperations.UnboxInt64(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletDeque AsDeque(FletValue value) => Unsafe.As<FletDeque>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletSet AsSet(FletValue value) => Unsafe.As<FletSet>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletSlotMap AsSlotMap(FletValue value) => Unsafe.As<FletSlotMap>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletPriorityQueue AsPriorityQueue(FletValue value) =>
        Unsafe.As<FletPriorityQueue>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletMap AsMap(FletValue value) => FletValueAccess.Map(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletSortedMap AsSortedMap(FletValue value) => Unsafe.As<FletSortedMap>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletPersistentMap AsPersistentMap(FletValue value) =>
        Unsafe.As<FletPersistentMap>(value.RawReference!);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FletPersistentList AsPersistentList(FletValue value) =>
        Unsafe.As<FletPersistentList>(value.RawReference!);

    // The exception a native member's failure becomes (IlExecutionContext.InvokeNative): "CODE: message".
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowFailure(string code, string message) =>
        throw new InvalidOperationException($"{code}: {message}");
}
