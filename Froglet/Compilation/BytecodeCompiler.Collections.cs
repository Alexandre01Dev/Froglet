using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Static checking of the collections beside List and Map — the mutable <c>Set&lt;T&gt;</c>, <c>Deque&lt;T&gt;</c>
/// and <c>PriorityQueue&lt;T&gt;</c>, the immutable <c>PersistentList&lt;T&gt;</c> and
/// <c>PersistentMap&lt;K, V&gt;</c> — and of the List stack members (<c>pop</c>, <c>last</c>).
/// </summary>
/// <remarks>
/// The members themselves are ordinary standard-library natives declared with <c>Any</c>; this file is what
/// specialises them on their type arguments, the way the List and Map rules in the main compiler do for
/// <c>removeAt</c>, <c>add</c> and <c>get</c>. The main compiler calls into it through one-line hooks, so the rules
/// live in one place.
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    /// <summary>
    /// Compiles <c>Set&lt;T&gt;()</c>, <c>Deque&lt;T&gt;()</c>, <c>PriorityQueue&lt;T&gt;()</c>, and the persistent
    /// collections with or without a source (<c>PersistentList&lt;T&gt;(list)</c>). Returns false for any other
    /// construction, which then takes the List, Map and Optional path unchanged.
    /// </summary>
    private bool TryCompileElementCollectionConstruction(GenericConstructionExpressionSyntax construction)
    {
        if (!TryGetCollectionKind(construction.Type.BaseName, out FletValueKind kind))
            return false;

        if (construction.Type.IsNullable)
        {
            Report(
                "FLET1225",
                $"Generic construction builds a value, so '{construction.Type.Name}' cannot be nullable.",
                construction.Type.Span);
        }

        CompileCollectionConstruction(construction.Type.BaseName, construction.Type.Name, kind,
            construction.Arguments, construction.Span);
        return true;
    }

    /// <summary>
    /// The A7 way of naming no type arguments: <c>Set()</c>, <c>SortedMap()</c>, <c>PersistentList(scores)</c>. A
    /// construction without them takes them from its source when it has one, else from the type its context
    /// expects (<c>Set&lt;Int&gt; seen = Set()</c>), else is the bare gradual form, as an empty List literal is
    /// <c>List&lt;Any&gt;</c>. A function, record, class or newtype of the same name, if a module declares one, wins.
    /// </summary>
    private bool TryGetInferredCollectionConstruction(CallExpressionSyntax call, out string inferredType)
    {
        inferredType = FletTypeFacts.Any;
        if (call.Target is not NameExpressionSyntax name ||
            !TryGetCollectionKind(name.IdentifierToken.Text, out FletValueKind kind))
        {
            return false;
        }
        string collectionName = name.IdentifierToken.Text;
        if (TryResolveFunction(collectionName, out _) || TryResolveRecord(collectionName, out _) ||
            TryResolveClass(collectionName, out _) || TryResolveNewtype(collectionName, out _))
        {
            return false;
        }

        if (FletCollectionFactory.AcceptsSource(kind) && call.Arguments.Count == 1 &&
            TryInferTypeFromSource(collectionName, InferExpressionType(call.Arguments[0]), out string fromSource))
        {
            inferredType = fromSource;
            return true;
        }
        string? expected = GetExpectedTypeHint(call) is { } hint ? FletTypeFacts.GetNonNullableTypeName(hint) : null;
        inferredType = expected is not null && TryGetCollectionName(expected, out string expectedName) &&
                       expectedName == collectionName
            ? expected
            : collectionName;
        return true;
    }

    private bool TryCompileInferredCollectionConstruction(CallExpressionSyntax call)
    {
        if (!TryGetInferredCollectionConstruction(call, out string inferredType))
            return false;
        string collectionName = ((NameExpressionSyntax)call.Target).IdentifierToken.Text;
        TryGetCollectionKind(collectionName, out FletValueKind kind);
        CompileCollectionConstruction(collectionName, inferredType, kind, call.Arguments, call.Span);
        return true;
    }

    private static bool TryInferTypeFromSource(string collectionName, string sourceType, out string inferred)
    {
        inferred = collectionName;
        if (collectionName == FletTypeFacts.PersistentList)
        {
            string? element = FletTypeFacts.TryGetListElementType(sourceType, out string listed)
                ? listed
                : FletTypeFacts.TryGetElementCollectionType(sourceType, out string held, out string heldElement) &&
                  held is FletTypeFacts.Set or FletTypeFacts.Deque or FletTypeFacts.PersistentList or
                      FletTypeFacts.SortedSet && heldElement != FletTypeFacts.Any
                    ? heldElement
                    : null;
            if (element is null)
                return false;
            inferred = FletTypeFacts.MakeElementCollectionType(FletTypeFacts.PersistentList, element);
            return true;
        }

        if (FletTypeFacts.TryGetMapTypes(sourceType, out string key, out string value) ||
            FletTypeFacts.TryGetKeyedCollectionType(sourceType, out _, out key, out value) &&
            key != FletTypeFacts.Any)
        {
            inferred = FletTypeFacts.MakeKeyedCollectionType(FletTypeFacts.PersistentMap, key, value);
            return true;
        }
        return false;
    }

    /// <summary>The one compilation of a collection construction, written with type arguments or inferred.</summary>
    private void CompileCollectionConstruction(
        string collectionName,
        string typeName,
        FletValueKind kind,
        IReadOnlyList<ExpressionSyntax> arguments,
        TextSpan span)
    {
        int maximum = FletCollectionFactory.AcceptsSource(kind) ? 1 : 0;
        if (arguments.Count > maximum)
        {
            Report(
                "FLET1205",
                $"{collectionName} expects at most {maximum} argument(s), but received {arguments.Count}.",
                span);
        }

        if (maximum == 1 && arguments.Count == 1)
        {
            ExpressionSyntax source = arguments[0];
            CompileValueArgument(source);
            ValidateCollectionSource(typeName, source);
            EmitLiteralSourceCheck(typeName, source);
            _instructions.Add(new Instruction(
                OpCode.CreateCollection, (int)kind, 1, span, _currentModule.Source.SourceIndex));
            EmitCollectionInstanceCheck(collectionName, typeName, span);
            return;
        }

        foreach (ExpressionSyntax argument in arguments)
        {
            CompileValueArgument(argument);
            Emit(OpCode.Pop, argument.Span);
        }

        Emit(OpCode.CreateCollection, (int)kind, span);
        EmitCollectionInstanceCheck(collectionName, typeName, span);
    }

    /// <summary>
    /// Types a List or Map literal given as a persistent collection's source by the collection it builds, as a
    /// literal is typed by the declaration it initialises: <c>PersistentMap&lt;String, Int&gt;({x: 1})</c> checks its
    /// literal as a <c>Map&lt;String, Int&gt;</c>. On the virtual machine that is a kind test; it lets the typed tiers
    /// hold the literal by its element types.
    /// </summary>
    private void EmitLiteralSourceCheck(string typeName, ExpressionSyntax source)
    {
        if (source is ListExpressionSyntax &&
            FletTypeFacts.TryGetCollectionElementType(typeName, FletTypeFacts.PersistentList, out string element) &&
            element != FletTypeFacts.Any)
        {
            EmitTypeCheck(FletTypeFacts.MakeListType(element), source.Span);
        }
        else if (source is MapExpressionSyntax &&
                 FletTypeFacts.TryGetKeyedCollectionType(typeName, out string collection, out string key, out string value) &&
                 collection == FletTypeFacts.PersistentMap && key != FletTypeFacts.Any)
        {
            EmitTypeCheck(FletTypeFacts.MakeMapType(key, value), source.Span);
        }
    }

    /// <summary>
    /// Names the instance a construction builds, with its type arguments, as the check that follows an empty
    /// List literal names its element type. <c>CreateCollection</c> carries only the kind, so without this a
    /// <c>var queue = Deque&lt;Int&gt;()</c> reaches the typed tiers as a bare <c>Deque</c>, and the native backend,
    /// which stores elements by their declared type, would have nothing to lay them out by. On the virtual machine
    /// the check is a kind test that a value just built always passes.
    /// </summary>
    private void EmitCollectionInstanceCheck(string collectionName, string typeName, TextSpan span)
    {
        if (typeName != collectionName && TryGetCollectionName(typeName, out string named) && named == collectionName)
            EmitTypeCheck(typeName, span);
    }

    /// <summary>
    /// Whether an <c>if</c> or <c>match</c> may join two instances of this collection argument by argument. A
    /// mutable collection is invariant, so two different instantiations do not join; a persistent one is covariant.
    /// </summary>
    private static bool IsInvariantCollectionName(string name) =>
        TryGetCollectionName(name, out string collectionName) && collectionName == name &&
        !FletTypeFacts.IsPersistentCollectionName(collectionName);

    /// <summary>The default value of a declaration typed with one of these collections: an empty one.</summary>
    private bool TryEmitEmptyElementCollection(string baseTypeName, TextSpan span)
    {
        if (!TryGetCollectionName(baseTypeName, out string collectionName) ||
            !TryGetCollectionKind(collectionName, out FletValueKind kind))
        {
            return false;
        }

        Emit(OpCode.CreateCollection, (int)kind, span);
        return true;
    }

    /// <summary>
    /// The default of a field typed with one of these collections. A mutable one is built per object; a persistent
    /// one is the shared empty value, which nothing can change.
    /// </summary>
    private static bool TryGetElementCollectionFieldDefault(
        string typeName,
        out FletValue value,
        out FletFieldDefaultKind kind)
    {
        value = FletValue.Null;
        kind = FletFieldDefaultKind.Value;
        if (!TryGetCollectionName(typeName, out string collectionName))
            return false;

        switch (collectionName)
        {
            case FletTypeFacts.Set:
                kind = FletFieldDefaultKind.EmptySet;
                return true;
            case FletTypeFacts.Deque:
                kind = FletFieldDefaultKind.EmptyDeque;
                return true;
            case FletTypeFacts.PriorityQueue:
                kind = FletFieldDefaultKind.EmptyPriorityQueue;
                return true;
            case FletTypeFacts.SortedSet:
                kind = FletFieldDefaultKind.EmptySortedSet;
                return true;
            case FletTypeFacts.SortedMap:
                kind = FletFieldDefaultKind.EmptySortedMap;
                return true;
            case FletTypeFacts.SlotMap:
                kind = FletFieldDefaultKind.EmptySlotMap;
                return true;
            case FletTypeFacts.PersistentList:
                value = FletValue.FromPersistentList(FletPersistentList.Empty);
                return true;
            case FletTypeFacts.PersistentMap:
                value = FletValue.FromPersistentMap(FletPersistentMap.Empty);
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetCollectionName(string typeName, out string collectionName)
    {
        if (FletTypeFacts.TryGetElementCollectionType(typeName, out collectionName, out _))
            return true;
        return FletTypeFacts.TryGetKeyedCollectionType(typeName, out collectionName, out _, out _);
    }

    private static bool TryGetCollectionKind(string collectionName, out FletValueKind kind)
    {
        kind = collectionName switch
        {
            FletTypeFacts.Set => FletValueKind.Set,
            FletTypeFacts.Deque => FletValueKind.Deque,
            FletTypeFacts.PriorityQueue => FletValueKind.PriorityQueue,
            FletTypeFacts.PersistentList => FletValueKind.PersistentList,
            FletTypeFacts.PersistentMap => FletValueKind.PersistentMap,
            FletTypeFacts.SortedSet => FletValueKind.SortedSet,
            FletTypeFacts.SortedMap => FletValueKind.SortedMap,
            FletTypeFacts.SlotMap => FletValueKind.SlotMap,
            _ => FletValueKind.Null
        };
        return kind != FletValueKind.Null;
    }

    /// <summary>
    /// The source of a persistent construction: a List, Set, Deque or PersistentList whose elements fit <c>T</c> for
    /// a PersistentList, a Map or PersistentMap with the same keys and fitting values for a PersistentMap.
    /// </summary>
    private void ValidateCollectionSource(string targetType, ExpressionSyntax source)
    {
        string sourceType = InferExpressionType(source);
        if (sourceType == FletTypeFacts.Any)
            return;

        if (FletTypeFacts.TryGetCollectionElementType(targetType, FletTypeFacts.PersistentList, out string element))
        {
            string? sourceElement =
                FletTypeFacts.IsListType(sourceType) ? FletTypeFacts.TryGetListElementType(sourceType, out string listed)
                    ? listed
                    : FletTypeFacts.Any
                : FletTypeFacts.TryGetElementCollectionType(sourceType, out string collection, out string held) &&
                  collection is FletTypeFacts.Set or FletTypeFacts.Deque or FletTypeFacts.PersistentList
                    ? held
                    : null;
            if (sourceElement is null)
            {
                Report("FLET1215",
                    $"A {targetType} is built from a List, Set, Deque or PersistentList, not '{sourceType}'.",
                    source.Span);
            }
            else if (element != FletTypeFacts.Any && sourceElement != FletTypeFacts.Any &&
                     !IsTypeAssignableTo(sourceElement, element))
            {
                Report("FLET1226",
                    $"PersistentList element expects '{element}', but the source holds '{sourceElement}'.",
                    source.Span);
            }
            return;
        }

        FletTypeFacts.TryGetCollectionEntryTypes(targetType, FletTypeFacts.PersistentMap, out string key, out string value);
        string sourceKey;
        string sourceValue;
        if (FletTypeFacts.IsMapType(sourceType))
        {
            FletTypeFacts.TryGetMapTypes(sourceType, out sourceKey, out sourceValue);
        }
        else if (!FletTypeFacts.TryGetCollectionEntryTypes(sourceType, FletTypeFacts.PersistentMap, out sourceKey,
                     out sourceValue))
        {
            Report("FLET1215", $"A {targetType} is built from a Map or PersistentMap, not '{sourceType}'.",
                source.Span);
            return;
        }

        if (key != FletTypeFacts.Any && sourceKey != FletTypeFacts.Any && sourceKey != key ||
            value != FletTypeFacts.Any && sourceValue != FletTypeFacts.Any && !IsTypeAssignableTo(sourceValue, value))
        {
            Report("FLET1215",
                $"A {targetType} cannot be built from '{sourceType}': keys must match and values must fit.",
                source.Span);
        }
    }

    /// <summary>
    /// Whether a for-in may iterate this collection type, and what it yields. Sets yield their values in insertion
    /// order, Deques front to back, PersistentLists in order, and PersistentMaps their keys in hash order. A
    /// PriorityQueue is not iterable, because its storage order is not its pop order.
    /// </summary>
    private static bool IsIterableElementCollection(string collectionType, out string itemType)
    {
        if (FletTypeFacts.TryGetElementCollectionType(collectionType, out string collectionName, out itemType) &&
            collectionName is FletTypeFacts.Set or FletTypeFacts.Deque or FletTypeFacts.PersistentList or
                FletTypeFacts.SortedSet or FletTypeFacts.SlotMap)
        {
            return true;
        }
        if (FletTypeFacts.TryGetKeyedCollectionType(collectionType, out _, out itemType, out _))
            return true;

        itemType = FletTypeFacts.Any;
        return false;
    }

    /// <summary>
    /// Whether <c>for (key, value in collection)</c> may name two variables over this collection type, and the
    /// value's type: a Map (ReadMap included), a SortedMap or a PersistentMap yields each entry's key and value. A
    /// collection whose type is not known statically (<c>Any</c>, a bare <c>Map</c>) is accepted with an
    /// <c>Any</c> value and checked when the loop runs.
    /// </summary>
    private static bool TryGetIterationValueType(string collectionType, out string valueType)
    {
        if (FletTypeFacts.TryGetMapTypes(collectionType, out _, out valueType) ||
            FletTypeFacts.TryGetKeyedCollectionType(collectionType, out _, out _, out valueType))
        {
            return true;
        }

        valueType = FletTypeFacts.Any;
        return FletTypeFacts.GetRuntimeTypeName(collectionType) is FletTypeFacts.Any or FletTypeFacts.Map;
    }

    /// <summary>FLET1473: <c>for (a, b in …)</c> over a collection that yields one item per step.</summary>
    private void ReportTwoNamesOverItems(string collectionType, TextSpan span) =>
        Report(
            "FLET1473",
            $"'{collectionType}' yields one item per step, so its for-in names one variable. Only a Map, SortedMap " +
            "or PersistentMap yields a key and a value: for (key, value in map).",
            span);

    /// <summary>
    /// What a collection method returns, where the native declaration says only Any or the bare collection: the
    /// element a pop yields, the value a PersistentMap lookup yields, and, for a persistent update, a collection of
    /// the receiver's own type.
    /// </summary>
    private static bool TryInferElementCollectionMethodType(
        string receiverType,
        MemberAccessExpressionSyntax memberAccess,
        out string type)
    {
        string member = memberAccess.NameToken.Text;
        string receiver = FletTypeFacts.GetNonNullableTypeName(receiverType);
        if (TryGetSortedTypes(receiver, out string sortedCollection, out string sortedKey, out string sortedValue))
        {
            string? sortedType = member switch
            {
                "floor" or "ceiling" when sortedKey != FletTypeFacts.Any =>
                    TypeAnalysisFacts.MakeSafeResultType(sortedKey, true),
                "range" => FletTypeFacts.MakeElementCollectionType(FletTypeFacts.PersistentList, sortedKey),
                "get" when sortedCollection == FletTypeFacts.SortedMap && sortedValue != FletTypeFacts.Any =>
                    TypeAnalysisFacts.MakeSafeResultType(sortedValue, true),
                "set" when sortedCollection == FletTypeFacts.SortedMap && sortedValue != FletTypeFacts.Any =>
                    sortedValue,
                _ => null
            };
            if (sortedType is not null)
            {
                type = TypeAnalysisFacts.MakeSafeResultType(sortedType, memberAccess.IsSafe);
                return true;
            }
        }
        if (member is "add" or "set" or "removeLast" &&
                FletTypeFacts.TryGetCollectionElementType(receiver, FletTypeFacts.PersistentList, out _) ||
            member is "set" or "remove" &&
                FletTypeFacts.TryGetCollectionEntryTypes(receiver, FletTypeFacts.PersistentMap, out _, out _))
        {
            type = TypeAnalysisFacts.MakeSafeResultType(receiver, memberAccess.IsSafe);
            return true;
        }
        if (member == "get" &&
            FletTypeFacts.TryGetCollectionElementType(receiver, FletTypeFacts.SlotMap, out string slotValue) &&
            slotValue != FletTypeFacts.Any)
        {
            type = TypeAnalysisFacts.MakeSafeResultType(
                TypeAnalysisFacts.MakeSafeResultType(slotValue, true),
                memberAccess.IsSafe);
            return true;
        }
        if (member == "get" &&
            FletTypeFacts.TryGetCollectionEntryTypes(receiver, FletTypeFacts.PersistentMap, out _, out string mapValue) &&
            mapValue != FletTypeFacts.Any)
        {
            type = TypeAnalysisFacts.MakeSafeResultType(
                TypeAnalysisFacts.MakeSafeResultType(mapValue, true),
                memberAccess.IsSafe);
            return true;
        }

        string elementType = FletTypeFacts.Any;
        bool returnsElement =
            member == "pop" && FletTypeFacts.TryGetListElementType(receiverType, out elementType) ||
            member is "popFront" or "popBack" &&
                FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.Deque, out elementType) ||
            member is "pop" or "peek" &&
                FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.PriorityQueue, out elementType);
        if (!returnsElement || elementType == FletTypeFacts.Any)
        {
            type = FletTypeFacts.Any;
            return false;
        }

        type = TypeAnalysisFacts.MakeSafeResultType(elementType, memberAccess.IsSafe);
        return true;
    }

    /// <summary><c>persistentMap.get(key, fallback)</c> returns <c>V</c>, not <c>V?</c>.</summary>
    private static bool TryInferCollectionLookupWithFallback(
        CallExpressionSyntax call,
        string receiverType,
        MemberAccessExpressionSyntax memberAccess,
        out string type)
    {
        if (memberAccess.NameToken.Text == "get" && call.Arguments.Count > 1 &&
            FletTypeFacts.TryGetKeyedCollectionType(receiverType, out _, out _, out string value))
        {
            type = TypeAnalysisFacts.MakeSafeResultType(value, memberAccess.IsSafe);
            return true;
        }

        type = FletTypeFacts.Any;
        return false;
    }

    /// <summary>
    /// The element type a collection property returns: <c>List.last</c>, <c>Deque.front</c> and <c>back</c>,
    /// <c>PersistentList.last</c>.
    /// </summary>
    private static bool TryInferElementCollectionPropertyType(
        string receiverType,
        MemberAccessExpressionSyntax memberAccess,
        out string type)
    {
        string member = memberAccess.NameToken.Text;
        string elementType = FletTypeFacts.Any;
        bool returnsElement =
            member == "last" && FletTypeFacts.TryGetListElementType(receiverType, out elementType) ||
            member == "last" &&
                FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.PersistentList, out elementType) ||
            member is "first" or "last" && TryGetSortedTypes(receiverType, out _, out elementType, out _) ||
            member is "front" or "back" &&
                FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.Deque, out elementType);
        if (!returnsElement || elementType == FletTypeFacts.Any)
        {
            type = FletTypeFacts.Any;
            return false;
        }

        type = TypeAnalysisFacts.MakeSafeResultType(elementType, memberAccess.IsSafe);
        return true;
    }

    /// <summary>
    /// Checks the arguments that carry a type argument: <c>Set.add</c>, <c>remove</c> and <c>contains</c>,
    /// <c>Deque.pushFront</c> and <c>pushBack</c>, the item of <c>PriorityQueue.push</c>, the value of
    /// <c>PersistentList.add</c> and <c>set</c> (FLET1226, as for <c>List.add</c>), and the keys and values of
    /// <c>PersistentMap</c> (FLET1215, as for Map).
    /// </summary>
    private void ValidateTypedElementCollectionMemberArguments(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        if (call.Arguments.Count == 0)
            return;

        string receiverType = InferExpressionType(memberAccess.Receiver);
        string member = memberAccess.NameToken.Text;
        if (TryGetSortedTypes(receiverType, out string sortedCollection, out string sortedKey, out string sortedValue))
        {
            ValidateSortedMemberArguments(call, sortedCollection, member, sortedKey, sortedValue);
            return;
        }
        if (FletTypeFacts.TryGetCollectionEntryTypes(receiverType, FletTypeFacts.PersistentMap, out string keyType,
                out string valueType))
        {
            if (member is "containsKey" or "get" or "set" or "remove")
            {
                ValidateTypeCompatibility(InferExpressionType(call.Arguments[0]), keyType, "PersistentMap key", "key",
                    call.Arguments[0].Span);
            }
            if (member is "set" or "get" && call.Arguments.Count > 1)
            {
                ValidateTypeCompatibility(InferExpressionType(call.Arguments[1]), valueType,
                    member == "set" ? "PersistentMap value" : "PersistentMap fallback",
                    member == "set" ? "value" : "fallback",
                    call.Arguments[1].Span);
            }
            return;
        }

        if (!FletTypeFacts.TryGetElementCollectionType(receiverType, out string collectionName, out string elementType) ||
            elementType == FletTypeFacts.Any)
        {
            return;
        }

        int elementArgument = (collectionName, member) switch
        {
            (FletTypeFacts.Set, "add" or "remove" or "contains") => 0,
            (FletTypeFacts.Deque, "pushFront" or "pushBack") => 0,
            (FletTypeFacts.PriorityQueue, "push") => 0,
            (FletTypeFacts.PersistentList, "add") => 0,
            (FletTypeFacts.PersistentList, "set") => 1,
            (FletTypeFacts.SlotMap, "insert") => 0,
            (FletTypeFacts.SlotMap, "set") => 1,
            _ => -1
        };
        if (elementArgument >= 0 && elementArgument < call.Arguments.Count)
            ValidateCollectionElement(collectionName, elementType, call.Arguments[elementArgument]);
    }

    /// <summary>
    /// <c>collection[index] = value</c>: a Deque checks the value against <c>T</c>; a persistent collection cannot
    /// be written at all. False for any other receiver.
    /// </summary>
    private bool TryValidateCollectionElementAssignment(ExpressionSyntax receiver, ExpressionSyntax value)
    {
        string receiverType = InferExpressionType(receiver);
        if (IsPersistentCollectionType(receiverType))
            return true;
        if (!FletTypeFacts.TryGetElementCollectionType(receiverType, out string collectionName, out string elementType) ||
            collectionName is not (FletTypeFacts.Deque or FletTypeFacts.SlotMap))
        {
            return false;
        }

        if (elementType != FletTypeFacts.Any)
            ValidateCollectionElement(collectionName, elementType, value);
        return true;
    }

    /// <summary>
    /// FLET1259: a persistent collection is a value, so an indexed write, a compound one included, can never change
    /// it. Checked for every assignment operator, because <c>+=</c> writes too.
    /// </summary>
    private void ValidatePersistentIndexAssignment(IndexAssignmentExpressionSyntax assignment)
    {
        string receiverType = InferExpressionType(assignment.Target.Receiver);
        if (!IsPersistentCollectionType(receiverType))
            return;

        string update = FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.PersistentList, out _)
            ? "list = list.set(index, value)"
            : "map = map.set(key, value)";
        Report(
            "FLET1259",
            $"'{FletTypeFacts.GetNonNullableTypeName(receiverType)}' is immutable: an indexed write cannot change " +
            $"it. Keep the new value instead: {update}.",
            assignment.Span);
    }

    /// <summary>
    /// FLET1259: a persistent update returns the new collection and leaves the receiver as it was, so an update
    /// whose result is dropped does nothing at all. That is always a mistake, never a style.
    /// </summary>
    private void ValidateDiscardedPersistentUpdate(ExpressionStatementSyntax statement)
    {
        if (statement.Expression is not CallExpressionSyntax { Target: MemberAccessExpressionSyntax memberAccess })
            return;

        string receiverType = InferExpressionType(memberAccess.Receiver);
        string member = memberAccess.NameToken.Text;
        bool isUpdate =
            member is "add" or "set" or "removeLast" &&
                FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.PersistentList, out _) ||
            member is "set" or "remove" &&
                FletTypeFacts.TryGetCollectionEntryTypes(receiverType, FletTypeFacts.PersistentMap, out _, out _);
        if (!isUpdate)
            return;

        Report(
            "FLET1259",
            $"'{member}' returns a new {FletTypeFacts.GetRuntimeTypeName(receiverType)} and leaves this one " +
            "unchanged, so dropping its result does nothing. Keep it: " +
            $"value = value.{member}(...).",
            statement.Span);
    }

    private static bool IsPersistentCollectionType(string typeName) =>
        TryGetCollectionName(typeName, out string collectionName) &&
        FletTypeFacts.IsPersistentCollectionName(collectionName);

    /// <summary>
    /// The index of a Deque or a PersistentList must be an Int, as a List index must; a PersistentMap key must fit
    /// its key type. False for any other receiver.
    /// </summary>
    private bool TryValidateCollectionIndex(ExpressionSyntax receiver, ExpressionSyntax index)
    {
        string receiverType = InferExpressionType(receiver);
        if (FletTypeFacts.TryGetKeyedCollectionType(receiverType, out string keyedName, out string keyType, out _))
        {
            ValidateTypeCompatibility(InferExpressionType(index), keyType, $"{keyedName} key", "index", index.Span);
            return true;
        }
        if (!FletTypeFacts.TryGetElementCollectionType(receiverType, out string collectionName, out _) ||
            collectionName is not (FletTypeFacts.Deque or FletTypeFacts.PersistentList or FletTypeFacts.SlotMap))
        {
            return false;
        }

        string indexType = InferExpressionType(index);
        if (indexType != FletTypeFacts.Any && !FletTypeFacts.IsIntegerType(indexType))
        {
            string what = collectionName == FletTypeFacts.SlotMap ? "handle" : "index";
            Report("FLET1227", $"{collectionName} {what} expects 'Int', but received '{indexType}'.", index.Span);
        }
        return true;
    }

    /// <summary>What an indexed read yields: a Deque's or PersistentList's element, a PersistentMap's value.</summary>
    private static bool TryInferCollectionIndexType(string receiverType, out string elementType)
    {
        if (FletTypeFacts.TryGetKeyedCollectionType(receiverType, out _, out _, out elementType))
            return true;
        return FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.Deque, out elementType) ||
            FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.PersistentList, out elementType) ||
            FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.SlotMap, out elementType);
    }

    /// <summary>
    /// A declaration without a value whose type defaults to an empty mutable collection builds one, which allocates
    /// as a literal would: FLET5004 in a real-time callback, for List and Map as for the element collections. An
    /// empty persistent collection is a shared value and allocates nothing.
    /// </summary>
    private void ValidateRealTimeDefaultCollection(VariableDeclarationSyntax variable)
    {
        if (variable.Type is not { } type || FletTypeFacts.IsNullableType(type.Name))
            return;
        bool buildsMutable = FletTypeFacts.IsListType(type.Name) || FletTypeFacts.IsMapType(type.Name) ||
            TryGetCollectionName(type.Name, out _) && !IsPersistentCollectionType(type.Name);
        if (!buildsMutable)
            return;

        Report(
            "FLET5004",
            $"Declaring '{variable.Identifier.Text}' without a value builds an empty {type.BaseName}, which " +
            "allocates and is not allowed in a real-time callback.",
            variable.Span);
    }

    /// <summary>
    /// A SortedSet's element type, or a SortedMap's key and value types. The key of either is what keeps it in
    /// order, so it is reported as the key type for both.
    /// </summary>
    private static bool TryGetSortedTypes(string typeName, out string collectionName, out string keyType,
        out string valueType)
    {
        valueType = FletTypeFacts.Any;
        if (FletTypeFacts.TryGetCollectionElementType(typeName, FletTypeFacts.SortedSet, out keyType))
        {
            collectionName = FletTypeFacts.SortedSet;
            return true;
        }
        if (FletTypeFacts.TryGetCollectionEntryTypes(typeName, FletTypeFacts.SortedMap, out keyType, out valueType))
        {
            collectionName = FletTypeFacts.SortedMap;
            return true;
        }
        collectionName = string.Empty;
        keyType = FletTypeFacts.Any;
        return false;
    }

    private void ValidateSortedMemberArguments(
        CallExpressionSyntax call,
        string collectionName,
        string member,
        string keyType,
        string valueType)
    {
        bool takesKeys = collectionName == FletTypeFacts.SortedSet
            ? member is "add" or "remove" or "contains" or "floor" or "ceiling" or "range"
            : member is "containsKey" or "get" or "set" or "remove" or "floor" or "ceiling" or "range";
        if (!takesKeys)
            return;

        int keyArguments = member == "range" ? 2 : 1;
        for (int index = 0; index < keyArguments && index < call.Arguments.Count; index++)
        {
            if (keyType == FletTypeFacts.Any)
                break;
            if (collectionName == FletTypeFacts.SortedSet)
                ValidateCollectionElement(collectionName, keyType, call.Arguments[index]);
            else
                ValidateTypeCompatibility(InferExpressionType(call.Arguments[index]), keyType, "SortedMap key", "key",
                    call.Arguments[index].Span);
        }
        if (collectionName == FletTypeFacts.SortedMap && member is "set" or "get" && call.Arguments.Count > 1)
        {
            ValidateTypeCompatibility(InferExpressionType(call.Arguments[1]), valueType,
                member == "set" ? "SortedMap value" : "SortedMap fallback",
                member == "set" ? "value" : "fallback",
                call.Arguments[1].Span);
        }
    }

    /// <summary>
    /// FLET1249: a SortedSet or SortedMap keeps its keys in order, so its key type must be one Froglet can order: a
    /// number type or String. A type parameter, a newtype or <c>Any</c> is left to the run-time check (FLET2508).
    /// </summary>
    private void ValidateSortedKeyType(TypeReferenceSyntax type)
    {
        if (type.BaseName is not (FletTypeFacts.SortedSet or FletTypeFacts.SortedMap) || type.TypeArguments.Count == 0)
            return;
        TypeReferenceSyntax key = type.TypeArguments[0];
        if (key.IsNullable || !FletTypeFacts.IsOrderableKeyType(key.Name) && key.TypeArguments.Count == 0 &&
            !IsTypeParameterInScope(key.Name) && !_currentModule.Newtypes.ContainsKey(key.Name) ||
            key.TypeArguments.Count > 0)
        {
            Report(
                "FLET1249",
                $"A {type.BaseName} keeps its keys in order, so its key type must be a number type or String, " +
                $"not '{key.Name}'.",
                key.Span);
        }
    }

    private void ValidateCollectionElement(string collectionName, string elementType, ExpressionSyntax value)
    {
        string valueType = InferExpressionType(value);
        if (IsTypeAssignableTo(valueType, elementType))
            return;

        Report(
            "FLET1226",
            $"{collectionName} element expects '{elementType}', but received '{valueType}'.",
            value.Span);
    }
}
