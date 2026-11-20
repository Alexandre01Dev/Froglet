namespace Froglet.Runtime;

/// <summary>
/// The element collections added beside <c>List</c> and <c>Map</c>: <c>Set&lt;T&gt;</c>, <c>Deque&lt;T&gt;</c>
/// and <c>PriorityQueue&lt;T&gt;</c>. Each takes one type argument and follows the mutable-collection rules:
/// invariant in <c>T</c>, with the bare name as the gradual compatibility form.
/// </summary>
public static partial class FletTypeFacts
{
    public const string Set = "Set";
    public const string Deque = "Deque";
    public const string PriorityQueue = "PriorityQueue";

    private static readonly string[] ElementCollectionNames = [Set, Deque, PriorityQueue];

    /// <summary>The bare names of the element collections, in declaration order.</summary>
    public static IReadOnlyList<string> ElementCollectionTypeNames => ElementCollectionNames;

    public static string MakeElementCollectionType(string collectionName, string elementTypeName)
    {
        if (Array.IndexOf(ElementCollectionNames, collectionName) < 0)
            throw new ArgumentException($"'{collectionName}' is not an element collection.", nameof(collectionName));
        ArgumentException.ThrowIfNullOrWhiteSpace(elementTypeName);
        return $"{collectionName}<{elementTypeName}>";
    }

    /// <summary>Whether a type, bare or parameterised, nullable or not, is one of the element collections.</summary>
    public static bool IsElementCollectionType(string typeName) =>
        TryGetElementCollectionType(typeName, out _, out _);

    /// <summary>
    /// Reads an element collection type: its bare name, and its element type (<c>Any</c> for the bare form).
    /// </summary>
    public static bool TryGetElementCollectionType(
        string typeName,
        out string collectionName,
        out string elementTypeName)
    {
        string name = typeName.Length > 1 && typeName[^1] == '?' ? typeName[..^1] : typeName;
        foreach (string candidate in ElementCollectionNames)
        {
            // Every rejection is decided on the prefix, so an ordinary type name is turned away without parsing.
            if (!name.StartsWith(candidate, StringComparison.Ordinal))
                continue;
            if (name.Length == candidate.Length)
            {
                collectionName = candidate;
                elementTypeName = Any;
                return true;
            }
            if (TryGetGenericArguments(name, candidate, 1, out string[] arguments))
            {
                collectionName = candidate;
                elementTypeName = arguments[0];
                return true;
            }
        }

        collectionName = string.Empty;
        elementTypeName = Any;
        return false;
    }

    /// <summary>
    /// Reads the element type of one particular collection; false when the type is another collection or none.
    /// </summary>
    public static bool TryGetCollectionElementType(string typeName, string collectionName, out string elementTypeName)
    {
        if (TryGetElementCollectionType(typeName, out string actual, out elementTypeName) &&
            string.Equals(actual, collectionName, StringComparison.Ordinal))
        {
            return true;
        }

        elementTypeName = Any;
        return false;
    }

    /// <summary>
    /// The invariance rule of the element collections: the bare form converts both ways, two parameterised forms
    /// only when their element types are identical, and two different collections never. Answers nothing when
    /// either side is not an element collection.
    /// </summary>
    private static bool TryGetElementCollectionAssignability(string source, string target, out bool assignable)
    {
        assignable = false;
        if (!TryGetElementCollectionType(source, out string sourceCollection, out string sourceElement) ||
            !TryGetElementCollectionType(target, out string targetCollection, out string targetElement))
        {
            return false;
        }

        if (!string.Equals(sourceCollection, targetCollection, StringComparison.Ordinal))
            return true;
        assignable = source == sourceCollection || target == targetCollection ||
            string.Equals(sourceElement, targetElement, StringComparison.Ordinal);
        return true;
    }
}
