using System.Reflection;
using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// The standard members of Deque, Set, SlotMap, PriorityQueue, Map, SortedMap, PersistentMap and PersistentList,
/// their length, and indexing a Map or a SlotMap, called directly on the runtime collection with typed operands
/// instead of through the host: the receiver's static type picks the member, a kind test on the value guards the
/// call, and anything else — another kind of value, null — takes the native call as before. A member answers inline
/// only when the host's member of that name is the standard library's, so a host that registers its own keeps it.
/// </summary>
internal sealed partial class DynamicMethodEmitter
{
    /// <summary>
    /// A member called directly: the kind its receiver is tested for, the standard implementation the host's member
    /// must be, the helper, and the helpers taking an Int argument or giving an Int result as longs, when there are.
    /// </summary>
    private sealed record CollectionMember(
        FletValueKind Kind,
        string Implementation,
        string Helper,
        string? Int64Argument = null,
        string? Int64Result = null);

    private static readonly Dictionary<(string Collection, string Member, int Arguments), CollectionMember>
        CollectionMembers = new()
        {
            [(FletTypeFacts.Deque, "pushBack", 1)] = new(FletValueKind.Deque, "DequePushBack",
                nameof(IlCollectionOperations.DequePushBack), Int64Argument: nameof(IlCollectionOperations.DequePushBackInt64)),
            [(FletTypeFacts.Deque, "pushFront", 1)] = new(FletValueKind.Deque, "DequePushFront",
                nameof(IlCollectionOperations.DequePushFront), Int64Argument: nameof(IlCollectionOperations.DequePushFrontInt64)),
            [(FletTypeFacts.Deque, "popFront", 0)] = new(FletValueKind.Deque, "DequePopFront",
                nameof(IlCollectionOperations.DequePopFront), Int64Result: nameof(IlCollectionOperations.DequePopFrontInt64)),
            [(FletTypeFacts.Deque, "popBack", 0)] = new(FletValueKind.Deque, "DequePopBack",
                nameof(IlCollectionOperations.DequePopBack), Int64Result: nameof(IlCollectionOperations.DequePopBackInt64)),
            [(FletTypeFacts.Set, "add", 1)] = new(FletValueKind.Set, "SetAdd", nameof(IlCollectionOperations.SetAdd),
                Int64Argument: nameof(IlCollectionOperations.SetAddInt64)),
            [(FletTypeFacts.Set, "contains", 1)] = new(FletValueKind.Set, "SetContains",
                nameof(IlCollectionOperations.SetContains), Int64Argument: nameof(IlCollectionOperations.SetContainsInt64)),
            [(FletTypeFacts.Set, "remove", 1)] = new(FletValueKind.Set, "SetRemove",
                nameof(IlCollectionOperations.SetRemove), Int64Argument: nameof(IlCollectionOperations.SetRemoveInt64)),
            [(FletTypeFacts.SlotMap, "insert", 1)] = new(FletValueKind.SlotMap, "SlotMapInsert",
                nameof(IlCollectionOperations.SlotMapInsert), Int64Argument: nameof(IlCollectionOperations.SlotMapInsertInt64)),
            [(FletTypeFacts.SlotMap, "get", 1)] = new(FletValueKind.SlotMap, "SlotMapGet",
                nameof(IlCollectionOperations.SlotMapGet)),
            [(FletTypeFacts.SlotMap, "contains", 1)] = new(FletValueKind.SlotMap, "SlotMapContains",
                nameof(IlCollectionOperations.SlotMapContains)),
            [(FletTypeFacts.SlotMap, "remove", 1)] = new(FletValueKind.SlotMap, "SlotMapRemove",
                nameof(IlCollectionOperations.SlotMapRemove)),
            [(FletTypeFacts.SlotMap, "set", 2)] = new(FletValueKind.SlotMap, "SlotMapSet",
                nameof(IlCollectionOperations.SlotMapSet)),
            [(FletTypeFacts.PriorityQueue, "push", 2)] = new(FletValueKind.PriorityQueue, "PriorityQueuePush",
                nameof(IlCollectionOperations.PriorityQueuePush),
                Int64Argument: nameof(IlCollectionOperations.PriorityQueuePushInt64)),
            [(FletTypeFacts.PriorityQueue, "pop", 0)] = new(FletValueKind.PriorityQueue, "PriorityQueuePop",
                nameof(IlCollectionOperations.PriorityQueuePop),
                Int64Result: nameof(IlCollectionOperations.PriorityQueuePopInt64)),
            [(FletTypeFacts.PriorityQueue, "peek", 0)] = new(FletValueKind.PriorityQueue, "PriorityQueuePeek",
                nameof(IlCollectionOperations.PriorityQueuePeek)),
            [(FletTypeFacts.Map, "get", 1)] = new(FletValueKind.Map, "MapGet", nameof(IlCollectionOperations.MapGet),
                Int64Argument: nameof(IlCollectionOperations.MapGetInt64)),
            [(FletTypeFacts.Map, "remove", 1)] = new(FletValueKind.Map, "MapRemove",
                nameof(IlCollectionOperations.MapRemove), Int64Argument: nameof(IlCollectionOperations.MapRemoveInt64)),
            [(FletTypeFacts.Map, "containsKey", 1)] = new(FletValueKind.Map, "MapContainsKey",
                nameof(IlCollectionOperations.MapContainsKey), Int64Argument: nameof(IlCollectionOperations.MapContainsKeyInt64)),
            [(FletTypeFacts.SortedMap, "get", 1)] = new(FletValueKind.SortedMap, "SortedMapGet",
                nameof(IlCollectionOperations.SortedMapGet)),
            [(FletTypeFacts.SortedMap, "containsKey", 1)] = new(FletValueKind.SortedMap, "SortedMapContainsKey",
                nameof(IlCollectionOperations.SortedMapContainsKey)),
            [(FletTypeFacts.SortedMap, "remove", 1)] = new(FletValueKind.SortedMap, "SortedMapRemove",
                nameof(IlCollectionOperations.SortedMapRemove)),
            [(FletTypeFacts.SortedMap, "floor", 1)] = new(FletValueKind.SortedMap, "SortedMapFloor",
                nameof(IlCollectionOperations.SortedMapFloor)),
            [(FletTypeFacts.SortedMap, "ceiling", 1)] = new(FletValueKind.SortedMap, "SortedMapCeiling",
                nameof(IlCollectionOperations.SortedMapCeiling)),
            [(FletTypeFacts.PersistentMap, "get", 1)] = new(FletValueKind.PersistentMap, "PersistentMapGet",
                nameof(IlCollectionOperations.PersistentMapGet)),
            [(FletTypeFacts.PersistentMap, "containsKey", 1)] = new(FletValueKind.PersistentMap,
                "PersistentMapContainsKey", nameof(IlCollectionOperations.PersistentMapContainsKey)),
            [(FletTypeFacts.PersistentMap, "set", 2)] = new(FletValueKind.PersistentMap, "PersistentMapSet",
                nameof(IlCollectionOperations.PersistentMapSet)),
            [(FletTypeFacts.PersistentMap, "remove", 1)] = new(FletValueKind.PersistentMap, "PersistentMapRemove",
                nameof(IlCollectionOperations.PersistentMapRemove)),
            [(FletTypeFacts.PersistentList, "add", 1)] = new(FletValueKind.PersistentList, "PersistentListAdd",
                nameof(IlCollectionOperations.PersistentListAdd)),
            [(FletTypeFacts.PersistentList, "set", 2)] = new(FletValueKind.PersistentList, "PersistentListSet",
                nameof(IlCollectionOperations.PersistentListSet),
                Int64Argument: nameof(IlCollectionOperations.PersistentListSetInt64)),
        };

    private static readonly MethodInfo FletValueKindGetter =
        typeof(FletValue).GetProperty(nameof(FletValue.Kind))!.GetMethod!;

    /// <summary>The collection a static type names: one of the element or keyed collections, or Map.</summary>
    private static string? GetCollectionName(string? typeName)
    {
        if (typeName is null)
            return null;
        if (FletTypeFacts.TryGetElementCollectionType(typeName, out string collection, out _) ||
            FletTypeFacts.TryGetKeyedCollectionType(typeName, out collection, out _, out _))
        {
            return collection;
        }
        return FletTypeFacts.TryGetMapTypes(typeName, out _, out _) ? FletTypeFacts.Map : null;
    }

    /// <summary>Whether a value of this IL type converts to a dynamic value by itself: no reference, no nominal type.</summary>
    private static bool IsPlainOperand(IlValueType type) =>
        type.IsDynamic || type.IsString || type.IsBoolean || type.IsNumeric || type.IsNull;

    private bool TryEmitCollectionMethod(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        int count = instruction.Operand2;
        if (count > 2 || state.Stack.Count < count + 1)
            return false;
        int start = state.Stack.Count - count;
        IlValueType receiverType = state.Stack[start - 1];
        string name = module.Constants[instruction.Operand].AsString();
        if (!receiverType.IsDynamic || GetCollectionName(receiverType.DynamicTypeName) is not { } collection ||
            !CollectionMembers.TryGetValue((collection, name, count), out CollectionMember? member) ||
            !IlCollectionOperations.IsStandardMember(host, collection, name, member.Implementation))
        {
            return false;
        }
        for (int index = start; index < state.Stack.Count; index++)
        {
            if (!IsPlainOperand(state.Stack[index]))
                return false;
        }

        bool int64Argument = member.Int64Argument is not null && IsInt64(state.Stack[start]);
        string helperName = int64Argument
            ? member.Int64Argument!
            : member.Int64Result is not null && IsInt64(result) ? member.Int64Result : member.Helper;
        MethodInfo helper = IlCollectionOperations.Method(helperName);

        LocalBuilder[] arguments = new LocalBuilder[count];
        for (int index = count - 1; index >= 0; index--)
        {
            arguments[index] = il.DeclareLocal(ToSystemType(state.Stack[start + index]));
            il.Emit(OpCodes.Stloc, arguments[index]);
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        il.Emit(OpCodes.Stloc, receiver);
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();

        il.Emit(OpCodes.Ldloca, receiver);
        il.Emit(OpCodes.Call, FletValueKindGetter);
        il.Emit(OpCodes.Ldc_I4, (int)member.Kind);
        il.Emit(OpCodes.Bne_Un, slow);
        il.Emit(OpCodes.Ldloc, receiver);
        for (int index = 0; index < count; index++)
        {
            il.Emit(OpCodes.Ldloc, arguments[index]);
            if (!(int64Argument && index == 0))
                EmitConversion(il, state.Stack[start + index], IlValueType.Dynamic);
        }
        il.Emit(OpCodes.Call, helper);
        if (helper.ReturnType == typeof(void))
        {
            il.Emit(OpCodes.Ldnull);
            EmitConversion(il, IlValueType.Null, result);
        }
        else if (helper.ReturnType == typeof(bool))
        {
            EmitConversion(il, IlValueType.Boolean, result);
        }
        else if (helper.ReturnType == typeof(long))
        {
            EmitConversion(il, IntType(), result);
        }
        else
        {
            EmitConversion(il, IlValueType.Dynamic, result);
        }
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);

        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        foreach (LocalBuilder argument in arguments)
            il.Emit(OpCodes.Ldloc, argument);
        EmitNativeMethod(il, instruction, state, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    private static readonly Dictionary<string, (FletValueKind Kind, string Implementation, string Helper)>
        CollectionLengths = new()
        {
            [FletTypeFacts.Deque] = (FletValueKind.Deque, "DequeLength", nameof(IlCollectionOperations.DequeLength)),
            [FletTypeFacts.Set] = (FletValueKind.Set, "SetLength", nameof(IlCollectionOperations.SetLength)),
            [FletTypeFacts.SlotMap] = (FletValueKind.SlotMap, "SlotMapLength", nameof(IlCollectionOperations.SlotMapLength)),
            [FletTypeFacts.PriorityQueue] = (FletValueKind.PriorityQueue, "PriorityQueueLength",
                nameof(IlCollectionOperations.PriorityQueueLength)),
            [FletTypeFacts.Map] = (FletValueKind.Map, "MapLength", nameof(IlCollectionOperations.MapLength)),
            [FletTypeFacts.SortedMap] = (FletValueKind.SortedMap, "SortedMapLength",
                nameof(IlCollectionOperations.SortedMapLength)),
            [FletTypeFacts.PersistentMap] = (FletValueKind.PersistentMap, "PersistentMapLength",
                nameof(IlCollectionOperations.PersistentMapLength)),
            [FletTypeFacts.PersistentList] = (FletValueKind.PersistentList, "PersistentListLength",
                nameof(IlCollectionOperations.PersistentListLength)),
        };

    /// <summary>
    /// <c>.length</c> of a value statically one of these collections: its count read in place after a kind test, the
    /// native property for any other value.
    /// </summary>
    private bool TryEmitCollectionProperty(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        IlValueType result,
        FieldBuilder contextField)
    {
        if (state.Stack.Count < 1)
            return false;
        IlValueType receiverType = state.Stack[^1];
        if (!receiverType.IsDynamic || module.Constants[instruction.Operand].AsString() != "length" ||
            GetCollectionName(receiverType.DynamicTypeName) is not { } collection ||
            !CollectionLengths.TryGetValue(collection, out var length) ||
            !IlCollectionOperations.IsStandardMember(host, collection, "length", length.Implementation))
        {
            return false;
        }
        LocalBuilder receiver = il.DeclareLocal(typeof(FletValue));
        LocalBuilder outcome = il.DeclareLocal(ToSystemType(result));
        Label slow = il.DefineLabel();
        Label done = il.DefineLabel();
        il.Emit(OpCodes.Stloc, receiver);
        il.Emit(OpCodes.Ldloca, receiver);
        il.Emit(OpCodes.Call, FletValueKindGetter);
        il.Emit(OpCodes.Ldc_I4, (int)length.Kind);
        il.Emit(OpCodes.Bne_Un, slow);
        il.Emit(OpCodes.Ldloc, receiver);
        il.Emit(OpCodes.Call, IlCollectionOperations.Method(length.Helper));
        EmitConversion(il, IntType(), result);
        il.Emit(OpCodes.Stloc, outcome);
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(slow);
        il.Emit(OpCodes.Ldloc, receiver);
        EmitNativeProperty(il, instruction, contextField);
        EmitConversion(il, IlValueType.Dynamic, result);
        il.Emit(OpCodes.Stloc, outcome);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, outcome);
        return true;
    }

    /// <summary>
    /// <c>map[key]</c> on a value statically a Map, and <c>slots[handle]</c> on one statically a SlotMap with an Int
    /// handle: the collection read in place, the result as a long when it is an Int. A missing key, a stale handle or
    /// another receiver takes the general read, and its error.
    /// </summary>
    private static bool TryEmitCollectionGetIndex(ILGenerator il, FlowState state, IlValueType result)
    {
        if (state.Stack.Count < 2)
            return false;
        IlValueType receiverType = state.Stack[^2];
        IlValueType indexType = state.Stack[^1];
        if (!receiverType.IsDynamic || !IsPlainOperand(indexType))
            return false;
        string? collection = GetCollectionName(receiverType.DynamicTypeName);
        if (collection == FletTypeFacts.Map && IsInt64(indexType))
        {
            if (IsInt64(result))
            {
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.MapGetIndexInt64ByInt64)));
                return true;
            }
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.MapGetIndexByInt64)));
            EmitConversion(il, IlValueType.Dynamic, result);
            return true;
        }
        if (collection == FletTypeFacts.Map)
        {
            EmitConversion(il, indexType, IlValueType.Dynamic);
            if (IsInt64(result))
            {
                il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.MapGetIndexInt64)));
                return true;
            }
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.MapGetIndex)));
            EmitConversion(il, IlValueType.Dynamic, result);
            return true;
        }
        if (collection == FletTypeFacts.PersistentList && IsInt64(indexType))
        {
            if (IsInt64(result))
            {
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.PersistentListGetIndexInt64)));
                return true;
            }
            il.Emit(OpCodes.Call,
                IlCollectionOperations.Method(nameof(IlCollectionOperations.PersistentListGetIndex)));
            EmitConversion(il, IlValueType.Dynamic, result);
            return true;
        }
        if (collection == FletTypeFacts.SlotMap && IsInt64(indexType))
        {
            if (IsInt64(result))
            {
                il.Emit(OpCodes.Call,
                    IlCollectionOperations.Method(nameof(IlCollectionOperations.SlotMapGetIndexInt64)));
                return true;
            }
            il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.SlotMapGetIndex)));
            EmitConversion(il, IlValueType.Dynamic, result);
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>map[key] = value</c> on a value statically a Map with an Int key: the key reaches the table as a long, and
    /// an Int value is stored without a dynamic value in between. Any other receiver takes the general store.
    /// </summary>
    private static bool TryEmitCollectionSetIndex(ILGenerator il, FlowState state, IlValueType result)
    {
        if (state.Stack.Count < 3)
            return false;
        IlValueType receiverType = state.Stack[^3];
        IlValueType keyType = state.Stack[^2];
        IlValueType valueType = state.Stack[^1];
        if (!receiverType.IsDynamic || GetCollectionName(receiverType.DynamicTypeName) != FletTypeFacts.Map ||
            !IsInt64(keyType) || !IsPlainOperand(valueType))
        {
            return false;
        }
        if (IsInt64(valueType) && IsInt64(result))
        {
            il.Emit(OpCodes.Call,
                IlCollectionOperations.Method(nameof(IlCollectionOperations.MapSetIndexInt64ByInt64)));
            return true;
        }
        EmitConversion(il, valueType, IlValueType.Dynamic);
        il.Emit(OpCodes.Call, IlCollectionOperations.Method(nameof(IlCollectionOperations.MapSetIndexByInt64)));
        EmitConversion(il, IlValueType.Dynamic, result);
        return true;
    }
}
