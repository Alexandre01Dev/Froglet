using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// What the collections beside List give back, typed by their type arguments: a <c>Deque&lt;Int&gt;</c>'s
/// <c>popFront()</c> is an Int, a <c>SortedMap&lt;Int, String&gt;</c>'s <c>floor</c> an <c>Int?</c>, a
/// <c>PersistentList&lt;T&gt;</c>'s <c>add</c> another <c>PersistentList&lt;T&gt;</c>. With <c>typedMaps</c> — the C
/// backend asks for it — every such type; for the IL tier, which calls these members directly
/// (DynamicMethodEmitter.Collections.cs), only an Int, a Bool or a String.
/// </summary>
/// <remarks>
/// The standard library declares these members with <c>Any</c>, and the compiler specialises them on the type
/// arguments when it checks a program (BytecodeCompiler.Collections.cs), so each answer here is the one the
/// compiler already proved. They are as safe to trust as a typed map's value: the native collections store
/// elements by their declared type and only typed code writes them. The IL tier converts the value the collection
/// holds, so it takes only a type whose values have one kind: a <c>Deque&lt;Float&gt;</c> may hold the Int 1
/// (<c>pushBack(1)</c> passes it as it is), which a Float result would turn into 1.0.
/// </remarks>
internal sealed partial class TypedBytecodeLowerer
{
    /// <summary>The type a collection member returns, when it follows from the receiver's type arguments.</summary>
    private bool TryGetCollectionMemberType(Instruction instruction, IlValueType receiverType, string memberName,
        NativeMemberKind kind, out IlValueType type)
    {
        type = IlValueType.Dynamic;
        if (!(typedMaps || forIl) || receiverType.DynamicTypeName is not { } receiver || receiver.EndsWith('?'))
            return false;

        string? result = null;
        if (FletTypeFacts.TryGetElementCollectionType(receiver, out string collection, out string element) &&
            receiver != collection)
        {
            bool property = kind == NativeMemberKind.Property;
            result = (collection, memberName, property) switch
            {
                (FletTypeFacts.Deque, "popFront" or "popBack", false) => element,
                (FletTypeFacts.Deque, "front" or "back", true) => element,
                (FletTypeFacts.PriorityQueue, "pop" or "peek", false) => element,
                (FletTypeFacts.SortedSet, "first" or "last", true) => element,
                (FletTypeFacts.SortedSet, "floor" or "ceiling", false) => Nullable(element),
                (FletTypeFacts.SortedSet, "range", false) =>
                    FletTypeFacts.MakeElementCollectionType(FletTypeFacts.PersistentList, element),
                (FletTypeFacts.PersistentList, "last", true) => element,
                (FletTypeFacts.PersistentList, "add" or "set" or "removeLast", false) => receiver,
                (FletTypeFacts.SlotMap, "get", false) => Nullable(element),
                _ => null
            };
        }
        else if (FletTypeFacts.TryGetKeyedCollectionType(receiver, out collection, out string key, out string value) &&
                 receiver != collection)
        {
            bool property = kind == NativeMemberKind.Property;
            result = (collection, memberName, property, instruction.Operand2) switch
            {
                (FletTypeFacts.SortedMap, "first" or "last", true, _) => key,
                (FletTypeFacts.SortedMap, "floor" or "ceiling", false, _) => Nullable(key),
                (FletTypeFacts.SortedMap, "range", false, _) =>
                    FletTypeFacts.MakeElementCollectionType(FletTypeFacts.PersistentList, key),
                (FletTypeFacts.SortedMap, "set", false, _) => value,
                (FletTypeFacts.SortedMap or FletTypeFacts.PersistentMap, "get", false, 1) => Nullable(value),
                (FletTypeFacts.PersistentMap, "set" or "remove", false, _) => receiver,
                _ => null
            };
        }
        if (result is null || !TryMapCollectionType(result, out type))
        {
            type = IlValueType.Dynamic;
            return false;
        }
        return true;
    }

    /// <summary>
    /// <see cref="TryMapType"/> for a type a collection's type argument gives: any type with <c>typedMaps</c>, and for
    /// the IL tier only a type whose values have one kind (see the remarks of this class).
    /// </summary>
    private bool TryMapCollectionType(string typeName, out IlValueType type)
    {
        if (TryMapType(typeName, out type) &&
            (typedMaps || type.IsBoolean || type.IsString ||
             type.IsNumeric && type.NumericType!.ClrType == typeof(long)))
        {
            return true;
        }
        type = IlValueType.Dynamic;
        return false;
    }

    /// <summary>
    /// <c>get(key, fallback)</c> on a Map, a SortedMap or a PersistentMap whose fallback has exactly the map's value type: that
    /// type, since the result is the value stored or the fallback. Null in every other case.
    /// </summary>
    private IlValueType? TryGetCollectionLookupWithFallback(Instruction instruction, IlValueType receiverType,
        IlValueType? fallback)
    {
        if (!typedMaps || fallback is not { } given || instruction.Operand2 != 2 ||
            receiverType.DynamicTypeName is not { } receiver || receiver.EndsWith('?') ||
            (uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String ||
            _module.Constants[instruction.Operand].AsString() != "get")
        {
            return null;
        }
        // A typed Map too: its emitter holds the value by type as these do.
        string value;
        if (!(FletTypeFacts.TryGetMapTypes(receiver, out _, out value) ||
              FletTypeFacts.TryGetKeyedCollectionType(receiver, out string collection, out _, out value) &&
              receiver != collection) ||
            !TryMapType(value, out IlValueType valueType))
        {
            return null;
        }
        return given == valueType ? valueType : null;
    }

    /// <summary>What indexing a collection gives: an element, by position or handle, or a keyed collection's value.</summary>
    private bool TryGetCollectionIndexedType(IlValueType receiverType, out IlValueType type)
    {
        type = IlValueType.Dynamic;
        if (!(typedMaps || forIl) || receiverType.DynamicTypeName is not { } receiver || receiver.EndsWith('?'))
            return false;
        if (FletTypeFacts.TryGetElementCollectionType(receiver, out string collection, out string element) &&
            receiver != collection && collection is FletTypeFacts.Deque or FletTypeFacts.PersistentList or FletTypeFacts.SlotMap)
            return TryMapCollectionType(element, out type);
        if (FletTypeFacts.TryGetKeyedCollectionType(receiver, out collection, out _, out string value) &&
            receiver != collection)
            return TryMapCollectionType(value, out type);
        // A typed Map's value, for the IL tier; with typedMaps the caller answers it (GetIndexedType).
        if (!typedMaps && FletTypeFacts.TryGetMapTypes(receiver, out _, out value))
            return TryMapCollectionType(value, out type);
        return false;
    }

    /// <summary>What a `for` over a collection binds: its elements, or a keyed collection's keys.</summary>
    private bool TryGetCollectionIteratedType(IlValueType receiverType, out IlValueType type)
    {
        type = IlValueType.Dynamic;
        if (!(typedMaps || forIl) || receiverType.DynamicTypeName is not { } receiver || receiver.EndsWith('?'))
            return false;
        if (FletTypeFacts.TryGetElementCollectionType(receiver, out string collection, out string element) &&
            receiver != collection && collection != FletTypeFacts.PriorityQueue)
            return TryMapCollectionType(element, out type);
        // A keyed collection binds its keys, dynamic when theirs is no type to hold: answered here either way, since
        // the caller's fallback (GetIndexedType) would give its values' type.
        if (FletTypeFacts.TryGetKeyedCollectionType(receiver, out collection, out string key, out _) &&
            receiver != collection)
        {
            TryMapCollectionType(key, out type);
            return true;
        }
        // A typed Map's key, for the IL tier; with typedMaps the caller answers it (GetIteratedType).
        if (!typedMaps && FletTypeFacts.TryGetMapTypes(receiver, out key, out _))
        {
            TryMapCollectionType(key, out type);
            return true;
        }
        return false;
    }

    private static string Nullable(string typeName) => typeName.EndsWith('?') ? typeName : typeName + "?";
}
