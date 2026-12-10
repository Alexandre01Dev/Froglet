namespace Froglet.Runtime;

/// <summary>
/// Read-only views of the mutable collections (Froglet 0.2, phase A7): <c>ReadList&lt;T&gt;</c> and
/// <c>ReadMap&lt;K, V&gt;</c>.
/// </summary>
/// <remarks>
/// A view is the same List or Map value seen through a type that offers only the reading members, so it costs
/// nothing at runtime and mutation through it is refused by the checker. Reading members, indexing and iteration
/// see a view exactly as they see the collection, which is why <see cref="TryGetListElementType"/> and
/// <see cref="TryGetMapTypes"/> accept both. Because nothing can be written through a view, <c>ReadList</c> is
/// covariant in its element and <c>ReadMap</c> in its value; the key stays invariant since <c>get</c> and
/// <c>containsKey</c> take one as input.
/// </remarks>
public static partial class FletTypeFacts
{
    public const string ReadList = "ReadList";
    public const string ReadMap = "ReadMap";

    /// <summary>
    /// <c>Read&lt;T&gt;</c>, the deep read-only view of any value (Docs/froglet/copy-control.md). Only the checker
    /// knows it: the compiler erases it to <c>T</c> before anything reaches a backend.
    /// </summary>
    public const string Read = "Read";

    /// <summary>Whether a type is a <c>ReadList&lt;T&gt;</c> view, nullable or not.</summary>
    public static bool IsReadOnlyListType(string typeName) =>
        TryGetGenericArguments(typeName, ReadList, 1, out _);

    /// <summary>Whether a type is a <c>ReadMap&lt;K, V&gt;</c> view, nullable or not.</summary>
    public static bool IsReadOnlyMapType(string typeName) =>
        TryGetGenericArguments(typeName, ReadMap, 2, out _);

    /// <summary>
    /// Assignability when either side is a read-only view; returns false when neither is. Both names must be
    /// non-nullable, and <paramref name="isElementAssignable"/> decides the covariant arguments.
    /// </summary>
    public static bool TryGetReadOnlyViewAssignability(
        string sourceTypeName,
        string targetTypeName,
        Func<string, string, bool> isElementAssignable,
        out bool assignable)
    {
        assignable = false;
        bool sourceIsView = IsReadOnlyListType(sourceTypeName) || IsReadOnlyMapType(sourceTypeName);
        bool targetIsView = IsReadOnlyListType(targetTypeName) || IsReadOnlyMapType(targetTypeName);
        if (!sourceIsView && !targetIsView)
            return false;

        if (TryGetGenericArguments(targetTypeName, ReadList, 1, out string[] targetElement))
        {
            if (sourceTypeName == List)
                assignable = true;
            else if (!IsMapType(sourceTypeName) && TryGetListElementType(sourceTypeName, out string sourceElement))
                assignable = isElementAssignable(sourceElement, targetElement[0]);
            return true;
        }
        if (TryGetGenericArguments(targetTypeName, ReadMap, 2, out string[] targetEntry))
        {
            if (sourceTypeName == Map)
                assignable = true;
            else if (TryGetMapTypes(sourceTypeName, out string sourceKey, out string sourceValue))
                assignable = sourceKey == targetEntry[0] && isElementAssignable(sourceValue, targetEntry[1]);
            return true;
        }

        // A view is never assignable to the mutable collection it was taken from.
        return true;
    }
}
