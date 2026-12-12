using System.Globalization;
using Froglet.Runtime;

namespace Froglet.LanguageServer.Language;

/// <summary>The built-in type names the compiler accepts, each with a gloss for completion.</summary>
/// <remarks>
/// <para>
/// The names come from <see cref="FletTypeFacts.BuiltInTypeNames"/>, the same list the checker's
/// <see cref="FletTypeFacts.IsBuiltIn"/> reads, so a type the compiler gains or loses appears in or leaves the
/// completion list without anyone editing this file. What lives here is only what the compiler has no use for: the
/// words that explain a type to the person choosing it.
/// </para>
/// <para>
/// Numeric glosses are computed from the numeric table (signedness, width, range, alias), so they cannot drift
/// either. Only the non-numeric types are described by hand; a test fails when the compiler names one this table
/// does not describe.
/// </para>
/// </remarks>
public static class FrogletBuiltInTypes
{
    private sealed record Gloss(string Detail, string Description, CompletionEntryKind Kind = CompletionEntryKind.Struct);

    // Hand-written glosses, keyed by compiler name. Generic types show their parameters as the detail, which is
    // the one thing the label alone cannot say.
    private static readonly IReadOnlyDictionary<string, Gloss> Glosses = new Dictionary<string, Gloss>(StringComparer.Ordinal)
    {
        [FletTypeFacts.Any] = new("any value",
            "Any non-null value, checked at run time. `Any?` also accepts `null`."),
        [FletTypeFacts.Null] = new("no value",
            "The type of `null`, its only value."),
        [FletTypeFacts.Bool] = new("Boolean",
            "`true` or `false`."),
        [FletTypeFacts.Number] = new("Int or Float",
            "Accepts any number: `Int`, `Float` and the exact-width types. A `ref` parameter needs the exact " +
            "type: an `Int` cannot be passed as `ref Number`."),
        [FletTypeFacts.String] = new("Unicode text",
            "A Unicode string, such as `\"frog\"`."),
        [FletTypeFacts.List] = new("List<T>",
            "An ordered, mutable list, such as `[1, 2, 3]`. `List<T>` fixes the element type; a bare `List` " +
            "leaves it open."),
        [FletTypeFacts.Map] = new("Map<K, V>",
            "An ordered, mutable map, such as `{name: \"Kat\"}`. `Map<K, V>` fixes the key and value types."),
        [FletTypeFacts.Set] = new("Set<T>",
            "A mutable hash set that keeps insertion order, such as `Set<String>()`. Members compare as Map keys do."),
        [FletTypeFacts.Deque] = new("Deque<T>",
            "A mutable double-ended queue, such as `Deque<Int>()`: push and pop at both ends in O(1). It is also the " +
            "queue: `pushBack` then `popFront`."),
        [FletTypeFacts.Future] = new("Future<T>",
            "A value that is not ready yet, such as what an async function returns: `await` it for its `T`, or " +
            "`then(fun(result) { ... })` for its `Result<T, Error>`. Make one with `Future.resolved`, " +
            "`Future.failed` or `Future.from`."),
        [FletTypeFacts.Worker] = new("Worker<R>",
            "A worker: a thread running its own Froglet runtime, with its own heap and statics, started by " +
            "`Worker.spawn(entry, arguments…, affinity:)`. `await worker.join()` gives what `entry` returns, or throws " +
            "its error."),
        [FletTypeFacts.WorkerChannel] = new("WorkerChannel<T>",
            "A queue between workers, such as `WorkerChannel<Int>(capacity: 8)`, with std.sync Channel's surface. " +
            "Immutable values cross by copy; a mutable List, Map or object only as `send(move x)`."),
        [FletTypeFacts.PriorityQueue] = new("PriorityQueue<T>",
            "A mutable min-heap, such as `PriorityQueue<Job>()`: `push(item, priority)`, and `pop()` returns the " +
            "lowest priority first, ties in push order."),
        [FletTypeFacts.PersistentList] = new("PersistentList<T>",
            "An immutable list value, such as `PersistentList<Int>([1, 2])`. Updates return a new list and share the " +
            "rest: `list = list.add(3)`. Usable in records; equal contents mean equal lists."),
        [FletTypeFacts.SortedSet] = new("SortedSet<T>",
            "A mutable set kept in order, such as `SortedSet<Int>()`: `first`, `last`, `floor`, `ceiling` and " +
            "`range(from, to)` in O(log n). Values are all numbers or all Strings."),
        [FletTypeFacts.SortedMap] = new("SortedMap<K, V>",
            "A mutable map ordered by key, such as `SortedMap<Int, String>()`: iterates keys in order and answers " +
            "`floor`, `ceiling` and `range(from, to)` in O(log n). Keys are all numbers or all Strings."),
        [FletTypeFacts.SlotMap] = new("SlotMap<T>",
            "A mutable slot map, such as `SlotMap<Enemy>()`: `insert` returns an Int handle, and `get`, `set` and " +
            "`remove` by handle are O(1). A removed value's handle stays stale instead of reaching a newer value."),
        [FletTypeFacts.PersistentMap] = new("PersistentMap<K, V>",
            "An immutable map value, such as `PersistentMap<String, Int>({hp: 3})`. Updates return a new map: " +
            "`map = map.set(key, value)`. Iterates in hash order, the same in every run."),
        [FletTypeFacts.ReadList] = new("ReadList<T>",
            "A read-only view of a `List<T>`: reads, indexing, slicing and iteration, but no `add`, `pop` or index " +
            "write. A `List<Int>` is a `ReadList<Int>` and a `ReadList<Number>`."),
        [FletTypeFacts.ReadMap] = new("ReadMap<K, V>",
            "A read-only view of a `Map<K, V>`: `get`, `containsKey`, indexing and iteration, but no `set` or " +
            "`remove`. Covariant in `V`, exact in `K`."),
        [FletTypeFacts.Read] = new("Read<T>",
            "A deep read-only view of a value, such as `Read<Inventory>` or `readonly inv: Inventory`: fields, " +
            "elements and values read through it are views too, and writes are refused. `deepClone()` gives a `T` back."),
        [FletTypeFacts.Optional] = new("Optional<T>",
            "An explicit, allocation-free view of `T?`: `hasValue`, `value` and `orElse(fallback)`."),
        [FletTypeFacts.Result] = new("Result<T, E>",
            "Success `Ok(value)` or failure `Err(error)`. Always takes two type arguments.",
            CompletionEntryKind.Enum),
        [FletTypeFacts.Void] = new("no value",
            "The return type of a function that returns nothing."),
        [FletTypeFacts.Error] = new("structured error",
            "Structured error data, such as `FileError(\"missing\")`."),
        [FletTypeFacts.Disposable] = new("interface",
            "A resource released when a `using` block exits.",
            CompletionEntryKind.Interface),
        [FletTypeFacts.Duration] = new("duration",
            "A duration, such as `250ms`, `2s` or `1min`, stored in seconds. Never converts implicitly to `Float`."),
        [FletTypeFacts.Angle] = new("angle",
            "An angle, such as `90deg`, `1.57rad` or `0.25turn`, stored in radians. Never converts implicitly to " +
            "`Float`."),
        [FletTypeFacts.Length] = new("length with a unit",
            "A length that keeps its unit, such as `32px` or `50%`; read through `length.value` and `length.unit`."),
        [FletTypeFacts.LengthUnit] = new("length unit",
            "The unit of a `Length`: `px`, `em`, `rem`, `vw`, `vh`, `%` or `fr`.",
            CompletionEntryKind.Enum),
        [FletTypeFacts.Pointer] = new("native handle",
            "An opaque C pointer (`void *`) only an `extern` function returns, such as a database handle. It can be " +
            "compared and handed back to the library, nothing else; write `Pointer?` where it may be null."),
    };

    // What the numeric table cannot know: which alias the literals default to.
    private static readonly Dictionary<string, string> NumericNotes = new(StringComparer.Ordinal)
    {
        [FletTypeFacts.Int] = "The type of integer literals, such as `42`.",
        [FletTypeFacts.Float] = "The type of decimal literals, such as `3.14`.",
    };

    /// <summary>Every built-in type, written bare.</summary>
    public static IReadOnlyList<CompletionEntry> Entries { get; } = BuildEntries();

    /// <summary>
    /// The nullable forms (<c>Int?</c>, <c>String?</c>…) of the non-generic built-ins that accept the suffix.
    /// </summary>
    /// <remarks>
    /// Generics are left out: their nullable form follows the type arguments (<c>List&lt;Int&gt;?</c>), which a
    /// single label cannot spell.
    /// </remarks>
    public static IReadOnlyList<CompletionEntry> NullableEntries { get; } = BuildNullableEntries();

    private static readonly HashSet<string> Names = new(FletTypeFacts.BuiltInTypeNames, StringComparer.Ordinal);

    /// <summary>Whether a name is a built-in type.</summary>
    /// <remarks>
    /// The host also publishes native types under some of these names (<c>String</c>, to hang its members on).
    /// Where both would be listed, the built-in entry is the one to keep: it says what the type is.
    /// </remarks>
    public static bool IsBuiltInName(string name) => Names.Contains(name);

    /// <summary>The non-numeric names this table describes by hand, for the test that keeps it complete.</summary>
    internal static IEnumerable<string> HandDescribedNames => Glosses.Keys;

    /// <summary>Whether a compiler type name has a gloss, hand-written or computed.</summary>
    internal static bool IsDescribed(string typeName) =>
        Glosses.ContainsKey(typeName) || FletTypeFacts.TryGetNumericType(typeName, out _);

    private static CompletionEntry[] BuildEntries() =>
        [.. FletTypeFacts.BuiltInTypeNames.Distinct(StringComparer.Ordinal).Select(Describe)];

    private static CompletionEntry[] BuildNullableEntries() =>
    [
        .. FletTypeFacts.BuiltInTypeNames
            .Distinct(StringComparer.Ordinal)
            .Where(name => FletTypeFacts.GetTypeArgumentCount(name) == 0 && FletTypeFacts.AcceptsNullableSuffix(name))
            .Select(name =>
            {
                CompletionEntry plain = Describe(name);
                return plain with
                {
                    Label = $"{name}?",
                    Detail = $"{name} or null",
                    Documentation = $"`{name}` that also accepts `null`.\n\n{plain.Documentation}",
                };
            }),
    ];

    private static CompletionEntry Describe(string name)
    {
        if (Glosses.TryGetValue(name, out Gloss? gloss))
            return new CompletionEntry(name, gloss.Kind, gloss.Detail, gloss.Description);

        if (FletTypeFacts.TryGetNumericType(name, out FletNumericType? numeric))
            return DescribeNumeric(name, numeric!);

        // A type the compiler gained before anyone wrote its gloss: offered all the same, since withholding a
        // valid name would be worse than describing it tersely. The coverage test catches it.
        return new CompletionEntry(name, CompletionEntryKind.Struct, "built-in type", null);
    }

    private static CompletionEntry DescribeNumeric(string name, FletNumericType numeric)
    {
        string detail;
        string description;

        if (numeric.IsInteger)
        {
            string sign = numeric.IsSigned ? "signed" : "unsigned";
            detail = $"{numeric.BitWidth}-bit {sign} integer";
            description = $"{Article(numeric.BitWidth)} {numeric.BitWidth}-bit {sign} integer, from " +
                $"{FormatBound(numeric.MinimumIntegerValue)} to {FormatBound(numeric.MaximumIntegerValue)}.";
        }
        else
        {
            detail = $"{numeric.BitWidth}-bit float";
            description = $"{Article(numeric.BitWidth)} {numeric.BitWidth}-bit IEEE 754 floating-point number.";
        }

        if (!string.Equals(name, numeric.CanonicalName, StringComparison.Ordinal))
            description += $" Same representation as `{numeric.CanonicalName}`.";

        if (NumericNotes.TryGetValue(name, out string? note))
            description += $" {note}";

        return new CompletionEntry(name, CompletionEntryKind.Struct, detail, description);
    }

    // "An 8-bit", "a 16-bit": the article follows how the width is spoken, and only "eight…" starts with a vowel.
    private static string Article(int bitWidth) => bitWidth.ToString(CultureInfo.InvariantCulture)[0] == '8' ? "An" : "A";

    // Grouped with commas whatever the machine's culture, so the gloss reads the same everywhere.
    private static string FormatBound(decimal? bound) =>
        (bound ?? 0m).ToString("#,0", CultureInfo.InvariantCulture);
}
