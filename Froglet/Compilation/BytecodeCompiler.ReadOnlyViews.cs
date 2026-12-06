using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// <c>ReadList&lt;T&gt;</c> and <c>ReadMap&lt;K, V&gt;</c> read-only views (Froglet 0.2, phase A7).
/// </summary>
/// <remarks>
/// A view is the List or Map itself, seen through a type that only reads: <c>length</c>, <c>contains</c>,
/// <c>indexOf</c>, <c>containsKey</c>, <c>get</c>, indexing, slicing and iteration all work as on the collection,
/// and the checker refuses the members and index writes that would change it. Nothing is copied or wrapped, so
/// whoever holds the mutable collection still sees — and makes — every change; a view is a promise about what this
/// reference does, not that the collection is immutable. At runtime a view's contract is the raw List or Map, which
/// both backends already check; the element types are deliberately not kept, since a covariant view of a
/// <c>List&lt;Int&gt;</c> may be typed <c>ReadList&lt;Number&gt;</c> and a backend must not assume the storage from it.
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private static readonly HashSet<string> MutatingListMembers = new(StringComparer.Ordinal)
    {
        "add", "removeAt", "pop", "clear", "sort", "resize", "truncate"
    };

    private static readonly HashSet<string> MutatingMapMembers = new(StringComparer.Ordinal)
    {
        "set", "remove", "clear"
    };

    /// <summary>Refuses <c>view.add(…)</c>, <c>view.set(…)</c> and every other member that mutates.</summary>
    private void ValidateReadOnlyMethodCall(MemberAccessExpressionSyntax memberAccess)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(memberAccess.Receiver));
        string member = memberAccess.NameToken.Text;
        if (FletTypeFacts.IsReadOnlyListType(receiverType) && MutatingListMembers.Contains(member))
        {
            Report("FLET1289",
                $"'{receiverType}' is a read-only view, so '{member}' cannot change it; mutate the List it views, " +
                "or copy it with view[:] to get a List of your own.",
                memberAccess.NameToken.Span);
        }
        else if (FletTypeFacts.IsReadOnlyMapType(receiverType) && MutatingMapMembers.Contains(member))
        {
            Report("FLET1289",
                $"'{receiverType}' is a read-only view, so '{member}' cannot change it; mutate the Map it views.",
                memberAccess.NameToken.Span);
        }
    }

    /// <summary>Refuses <c>view[i] = v</c>, compound index assignment and <c>ref view[i]</c>.</summary>
    private void ValidateReadOnlyIndexWrite(ExpressionSyntax receiver, TextSpan span)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(receiver));
        if (!FletTypeFacts.IsReadOnlyListType(receiverType) && !FletTypeFacts.IsReadOnlyMapType(receiverType))
            return;
        Report("FLET1289",
            $"'{receiverType}' is a read-only view, so its elements cannot be assigned through it.",
            span);
    }

    /// <summary>The compiler's view rule, whose element check knows records, enums and newtypes.</summary>
    private bool TryGetReadOnlyViewAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        assignable = false;
        return !FletTypeFacts.IsNullableType(sourceTypeName) && !FletTypeFacts.IsNullableType(targetTypeName) &&
            FletTypeFacts.TryGetReadOnlyViewAssignability(sourceTypeName, targetTypeName, IsTypeAssignableTo,
                out assignable);
    }

    /// <summary>Slicing a view copies its elements into a fresh List the caller owns.</summary>
    private static string GetSliceResultType(string receiverType) =>
        FletTypeFacts.IsReadOnlyListType(receiverType) &&
        FletTypeFacts.TryGetListElementType(receiverType, out string elementType)
            ? FletTypeFacts.MakeListType(elementType)
            : receiverType;
}
