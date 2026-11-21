namespace Froglet.Runtime;

/// <summary>
/// The collections added beside <c>List</c> and <c>Map</c>. The element collections take one type argument:
/// <c>Set&lt;T&gt;</c>, <c>Deque&lt;T&gt;</c>, <c>PriorityQueue&lt;T&gt;</c> and <c>PersistentList&lt;T&gt;</c>. The
/// keyed collections take a key and a value: <c>PersistentMap&lt;K, V&gt;</c>. The bare name of each is the gradual
/// compatibility form. The mutable ones are invariant, as List and Map are; the persistent ones are immutable values,
/// so they are covariant in what they hold (their elements, a map's values), and invariant in a map's keys.
/// </summary>
public static partial class FletTypeFacts
{
    public const string Set = "Set";
    public const string Deque = "Deque";
    public const string PriorityQueue = "PriorityQueue";
    public const string PersistentList = "PersistentList";
    public const string PersistentMap = "PersistentMap";
    public const string SortedSet = "SortedSet";
    public const string SortedMap = "SortedMap";
    public const string SlotMap = "SlotMap";

    /// <summary>The bare names of the element collections, in declaration order.</summary>
    public static IReadOnlyList<string> ElementCollectionTypeNames => ElementCollectionNames;

    /// <summary>The bare names of the keyed collections beside Map, in declaration order.</summary>
    public static IReadOnlyList<string> KeyedCollectionTypeNames => KeyedCollectionNames;

    public static string MakeElementCollectionType(string collectionName, string elementTypeName)
    {
        if (Array.IndexOf(ElementCollectionNames, collectionName) < 0)
            throw new ArgumentException($"'{collectionName}' is not an element collection.", nameof(collectionName));
        ArgumentException.ThrowIfNullOrWhiteSpace(elementTypeName);
        return $"{collectionName}<{elementTypeName}>";
    }

    public static string MakeKeyedCollectionType(string collectionName, string keyTypeName, string valueTypeName)
    {
        if (Array.IndexOf(KeyedCollectionNames, collectionName) < 0)
            throw new ArgumentException($"'{collectionName}' is not a keyed collection.", nameof(collectionName));
        ArgumentException.ThrowIfNullOrWhiteSpace(keyTypeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueTypeName);
        return $"{collectionName}<{keyTypeName}, {valueTypeName}>";
    }

    /// <summary>Whether a type, bare or parameterised, nullable or not, is one of the element collections.</summary>
    public static bool IsElementCollectionType(string typeName) =>
        TryGetElementCollectionType(typeName, out _, out _);

    /// <summary>Whether a collection keeps its keys in order, which restricts them to numbers or Strings.</summary>
    public static bool IsSortedCollectionName(string collectionName) => collectionName is SortedSet or SortedMap;

    /// <summary>
    /// Whether a type can be the key of a sorted collection: a numeric type, <c>Number</c> or <c>String</c>, or
    /// <c>Any</c>, which defers the check to run time.
    /// </summary>
    public static bool IsOrderableKeyType(string typeName) =>
        typeName is Any or Number or String || TryGetNumericType(typeName, out _);

    /// <summary>Whether a collection is an immutable value rather than a mutable container.</summary>
    public static bool IsPersistentCollectionName(string collectionName) =>
        collectionName is PersistentList or PersistentMap;

    /// <summary>
    /// Reads an element collection type: its bare name, and its element type (<c>Any</c> for the bare form).
    /// </summary>
    public static bool TryGetElementCollectionType(
        string typeName,
        out string collectionName,
        out string elementTypeName)
    {
        if (TryParseCollection(typeName, ElementCollectionNames, 1, out collectionName, out string[] arguments))
        {
            elementTypeName = arguments.Length == 0 ? Any : arguments[0];
            return true;
        }

        elementTypeName = Any;
        return false;
    }

    /// <summary>
    /// Reads a keyed collection type beside Map: its bare name, its key type and its value type (<c>Any</c> for the
    /// bare form).
    /// </summary>
    public static bool TryGetKeyedCollectionType(
        string typeName,
        out string collectionName,
        out string keyTypeName,
        out string valueTypeName)
    {
        if (TryParseCollection(typeName, KeyedCollectionNames, 2, out collectionName, out string[] arguments))
        {
            keyTypeName = arguments.Length == 0 ? Any : arguments[0];
            valueTypeName = arguments.Length == 0 ? Any : arguments[1];
            return true;
        }

        keyTypeName = Any;
        valueTypeName = Any;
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

    /// <summary>Reads the key and value types of one particular keyed collection.</summary>
    public static bool TryGetCollectionEntryTypes(
        string typeName,
        string collectionName,
        out string keyTypeName,
        out string valueTypeName)
    {
        if (TryGetKeyedCollectionType(typeName, out string actual, out keyTypeName, out valueTypeName) &&
            string.Equals(actual, collectionName, StringComparison.Ordinal))
        {
            return true;
        }

        keyTypeName = Any;
        valueTypeName = Any;
        return false;
    }

    private static bool TryParseCollection(
        string typeName,
        string[] names,
        int arity,
        out string collectionName,
        out string[] arguments)
    {
        string name = typeName.Length > 1 && typeName[^1] == '?' ? typeName[..^1] : typeName;
        foreach (string candidate in names)
        {
            // Every rejection is decided on the prefix, so an ordinary type name is turned away without parsing.
            if (!name.StartsWith(candidate, StringComparison.Ordinal))
                continue;
            if (name.Length == candidate.Length)
            {
                collectionName = candidate;
                arguments = [];
                return true;
            }
            if (TryGetGenericArguments(name, candidate, arity, out arguments))
            {
                collectionName = candidate;
                return true;
            }
        }

        collectionName = string.Empty;
        arguments = [];
        return false;
    }

    /// <summary>
    /// The assignability rule of the collections in this file. The bare form converts both ways; two different
    /// collections never convert. A mutable collection is invariant: its type arguments must be identical. A
    /// persistent one is a value nobody can write into, so a list's element type and a map's value type may widen
    /// (<c>PersistentList&lt;Int&gt;</c> to <c>PersistentList&lt;Number&gt;</c>); a map's key type stays exact.
    /// Answers nothing when either side is not one of these collections.
    /// </summary>
    private static bool TryGetElementCollectionAssignability(string source, string target, out bool assignable)
    {
        assignable = false;
        if (TryGetElementCollectionType(source, out string sourceCollection, out string sourceElement))
        {
            if (!TryGetElementCollectionType(target, out string targetCollection, out string targetElement))
                return TryGetKeyedCollectionType(target, out _, out _, out _);
            if (!string.Equals(sourceCollection, targetCollection, StringComparison.Ordinal))
                return true;
            assignable = source == sourceCollection || target == targetCollection ||
                IsArgumentAssignable(sourceElement, targetElement, IsPersistentCollectionName(sourceCollection));
            return true;
        }

        if (!TryGetKeyedCollectionType(source, out string sourceKeyed, out string sourceKey, out string sourceValue))
            return false;
        if (!TryGetKeyedCollectionType(target, out string targetKeyed, out string targetKey, out string targetValue))
            return IsElementCollectionType(target);
        if (!string.Equals(sourceKeyed, targetKeyed, StringComparison.Ordinal))
            return true;
        assignable = source == sourceKeyed || target == targetKeyed ||
            string.Equals(sourceKey, targetKey, StringComparison.Ordinal) &&
            IsArgumentAssignable(sourceValue, targetValue, IsPersistentCollectionName(sourceKeyed));
        return true;
    }

    private static bool IsArgumentAssignable(string source, string target, bool covariant)
    {
        if (string.Equals(source, target, StringComparison.Ordinal))
            return true;
        if (!covariant)
            return false;

        // Widening between two concrete numeric types would need every element converted, and nothing converts
        // them: PersistentList<Int> is not a PersistentList<Float>. Number, Any and the nullable forms are fine.
        if (TryGetNumericType(source, out _) && TryGetNumericType(target, out _))
            return false;
        return IsTypeAssignableTo(source, target);
    }
}
