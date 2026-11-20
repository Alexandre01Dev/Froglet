using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Static checking of the element collections (<c>Set&lt;T&gt;</c>, <c>Deque&lt;T&gt;</c>,
/// <c>PriorityQueue&lt;T&gt;</c>) and of the List stack members (<c>pop</c>, <c>last</c>).
/// </summary>
/// <remarks>
/// The members themselves are ordinary standard-library natives declared with <c>Any</c>; this file is what
/// specialises them on <c>T</c>, the way the List and Map rules in the main compiler do for <c>removeAt</c>,
/// <c>add</c> and <c>get</c>. The main compiler calls into it through a handful of one-line hooks, so the rules
/// live in one place.
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    /// <summary>
    /// Compiles <c>Set&lt;T&gt;()</c>, <c>Deque&lt;T&gt;()</c> and <c>PriorityQueue&lt;T&gt;()</c>. Returns false
    /// for any other construction, which then takes the List, Map and Optional path unchanged.
    /// </summary>
    private bool TryCompileElementCollectionConstruction(GenericConstructionExpressionSyntax construction)
    {
        if (!TryGetElementCollectionKind(construction.Type.BaseName, out FletValueKind kind))
            return false;

        if (construction.Type.IsNullable)
        {
            Report(
                "FLET1225",
                $"Generic construction builds a value, so '{construction.Type.Name}' cannot be nullable.",
                construction.Type.Span);
        }
        if (construction.Arguments.Count > 0)
        {
            Report(
                "FLET1205",
                $"{construction.Type.BaseName} expects at most 0 argument(s), but received " +
                $"{construction.Arguments.Count}.",
                construction.Span);
        }
        foreach (ExpressionSyntax argument in construction.Arguments)
        {
            CompileValueArgument(argument);
            Emit(OpCode.Pop, argument.Span);
        }

        Emit(OpCode.CreateCollection, (int)kind, construction.Span);
        return true;
    }

    /// <summary>The default value of a declaration typed with an element collection: an empty one.</summary>
    private bool TryEmitEmptyElementCollection(string baseTypeName, TextSpan span)
    {
        if (!FletTypeFacts.TryGetElementCollectionType(baseTypeName, out string collectionName, out _) ||
            !TryGetElementCollectionKind(collectionName, out FletValueKind kind))
        {
            return false;
        }

        Emit(OpCode.CreateCollection, (int)kind, span);
        return true;
    }

    private static bool TryGetElementCollectionFieldDefault(string typeName, out FletFieldDefaultKind kind)
    {
        kind = FletFieldDefaultKind.Value;
        if (!FletTypeFacts.TryGetElementCollectionType(typeName, out string collectionName, out _))
            return false;

        kind = collectionName switch
        {
            FletTypeFacts.Set => FletFieldDefaultKind.EmptySet,
            FletTypeFacts.Deque => FletFieldDefaultKind.EmptyDeque,
            _ => FletFieldDefaultKind.EmptyPriorityQueue
        };
        return true;
    }

    private static bool TryGetElementCollectionKind(string collectionName, out FletValueKind kind)
    {
        switch (collectionName)
        {
            case FletTypeFacts.Set:
                kind = FletValueKind.Set;
                return true;
            case FletTypeFacts.Deque:
                kind = FletValueKind.Deque;
                return true;
            case FletTypeFacts.PriorityQueue:
                kind = FletValueKind.PriorityQueue;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <summary>
    /// Whether a for-in may iterate this collection type. Sets yield their values in insertion order and Deques
    /// from front to back; a PriorityQueue is not iterable, because its storage order is not its pop order.
    /// </summary>
    private static bool IsIterableElementCollection(string collectionType, out string itemType)
    {
        if (FletTypeFacts.TryGetElementCollectionType(collectionType, out string collectionName, out itemType) &&
            collectionName is FletTypeFacts.Set or FletTypeFacts.Deque)
        {
            return true;
        }

        itemType = FletTypeFacts.Any;
        return false;
    }

    /// <summary>The element type a collection method returns, where the native declaration says only Any.</summary>
    private static bool TryInferElementCollectionMethodType(
        string receiverType,
        MemberAccessExpressionSyntax memberAccess,
        out string type)
    {
        string member = memberAccess.NameToken.Text;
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

    /// <summary>The element type a collection property returns: <c>List.last</c>, <c>Deque.front</c> and <c>back</c>.</summary>
    private static bool TryInferElementCollectionPropertyType(
        string receiverType,
        MemberAccessExpressionSyntax memberAccess,
        out string type)
    {
        string member = memberAccess.NameToken.Text;
        string elementType = FletTypeFacts.Any;
        bool returnsElement =
            member == "last" && FletTypeFacts.TryGetListElementType(receiverType, out elementType) ||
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
    /// Checks the arguments that carry a <c>T</c>: <c>Set.add</c>, <c>remove</c> and <c>contains</c>,
    /// <c>Deque.pushFront</c> and <c>pushBack</c>, and the item of <c>PriorityQueue.push</c>. A statically known
    /// incompatible value is FLET1226, as for <c>List.add</c>.
    /// </summary>
    private void ValidateTypedElementCollectionMemberArguments(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        if (call.Arguments.Count == 0)
            return;

        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (!FletTypeFacts.TryGetElementCollectionType(receiverType, out string collectionName, out string elementType) ||
            elementType == FletTypeFacts.Any)
        {
            return;
        }

        bool takesElement = (collectionName, memberAccess.NameToken.Text) switch
        {
            (FletTypeFacts.Set, "add" or "remove" or "contains") => true,
            (FletTypeFacts.Deque, "pushFront" or "pushBack") => true,
            (FletTypeFacts.PriorityQueue, "push") => true,
            _ => false
        };
        if (takesElement)
            ValidateCollectionElement(collectionName, elementType, call.Arguments[0]);
    }

    /// <summary><c>deque[index] = value</c> checks the value against <c>T</c>. False for any other receiver.</summary>
    private bool TryValidateDequeElementAssignment(ExpressionSyntax receiver, ExpressionSyntax value)
    {
        if (!FletTypeFacts.TryGetCollectionElementType(
                InferExpressionType(receiver), FletTypeFacts.Deque, out string elementType))
        {
            return false;
        }

        if (elementType != FletTypeFacts.Any)
            ValidateCollectionElement(FletTypeFacts.Deque, elementType, value);
        return true;
    }

    /// <summary>A Deque index must be an Int, as a List index must. False for any other receiver.</summary>
    private bool TryValidateDequeIndex(ExpressionSyntax receiver, ExpressionSyntax index)
    {
        if (!FletTypeFacts.TryGetCollectionElementType(InferExpressionType(receiver), FletTypeFacts.Deque, out _))
            return false;

        string indexType = InferExpressionType(index);
        if (indexType != FletTypeFacts.Any && !FletTypeFacts.IsIntegerType(indexType))
            Report("FLET1227", $"Deque index expects 'Int', but received '{indexType}'.", index.Span);
        return true;
    }

    private static bool TryInferDequeIndexType(string receiverType, out string elementType) =>
        FletTypeFacts.TryGetCollectionElementType(receiverType, FletTypeFacts.Deque, out elementType);

    /// <summary>
    /// A declaration without a value whose type defaults to an empty collection builds one, which allocates as
    /// a literal would: FLET5004 in a real-time callback, for List and Map as for the element collections.
    /// </summary>
    private void ValidateRealTimeDefaultCollection(VariableDeclarationSyntax variable)
    {
        if (variable.Type is not { } type || FletTypeFacts.IsNullableType(type.Name))
            return;
        if (!FletTypeFacts.IsListType(type.Name) && !FletTypeFacts.IsMapType(type.Name) &&
            !FletTypeFacts.IsElementCollectionType(type.Name))
        {
            return;
        }

        Report(
            "FLET5004",
            $"Declaring '{variable.Identifier.Text}' without a value builds an empty {type.BaseName}, which " +
            "allocates and is not allowed in a real-time callback.",
            variable.Span);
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
