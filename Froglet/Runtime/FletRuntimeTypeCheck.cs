using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>
/// A runtime type contract resolved once from its written name, so checking a value against it costs a kind
/// test instead of re-reading the name.
/// </summary>
/// <remarks>
/// <para>
/// The contract of a record field, an enum payload or a parameter is a string fixed at compile time, yet it
/// was re-interpreted on every check: tested for a nullable suffix, parsed as a possible generic, compared
/// against a dozen reserved names and looked up in the module's record table. That work is paid per field of
/// every construction, which measured at roughly 470 ns a field.
/// </para>
/// <para>
/// Only the shapes whose answer reduces to a kind test — and a reference comparison for a record — are
/// resolved here. Everything else keeps <see cref="Kind.Unresolved"/> and takes the original path unchanged:
/// function types, <c>Result</c>, collections, class names and anything unrecognised. A cache that answered
/// those too would be a second implementation of assignability, and two implementations of one rule disagree
/// eventually.
/// </para>
/// </remarks>
internal readonly struct FletRuntimeTypeCheck
{
    internal enum Kind : byte
    {
        /// <summary>No fast answer; the caller must use the full check.</summary>
        Unresolved,

        /// <summary>Any non-null value.</summary>
        Any,

        /// <summary>Exactly one value kind.</summary>
        ExactKind,

        /// <summary>An Integer or a Float.</summary>
        Number,

        /// <summary>A numeric type with a range, so the value must also fit.</summary>
        Numeric,

        /// <summary>A record of one definition, compared by reference.</summary>
        Record
    }

    private FletRuntimeTypeCheck(
        Kind shape,
        bool nullable,
        FletValueKind valueKind = default,
        FletNumericType? numeric = null,
        FletRecordDefinition? record = null)
    {
        Shape = shape;
        Nullable = nullable;
        ValueKind = valueKind;
        Numeric = numeric;
        Record = record;
    }

    // These five are read by the C backend, which renders a resolved contract as a static C table instead of
    // answering it here. That keeps one implementation of assignability and two renderings of it; a second
    // resolver in the emitter would be the "two implementations of one rule" mistake this type exists to
    // avoid, and the one it would make is the worst kind — a native binary accepting a value the interpreter
    // refuses.
    internal Kind Shape { get; }

    internal bool Nullable { get; }

    internal FletValueKind ValueKind { get; }

    internal FletNumericType? Numeric { get; }

    internal FletRecordDefinition? Record { get; }

    internal static readonly FletRuntimeTypeCheck Unresolved = new(Kind.Unresolved, false);

    /// <summary>Answers the contract. Only valid when <see cref="Shape"/> is not <see cref="Kind.Unresolved"/>.</summary>
    internal bool Accepts(FletValue value)
    {
        if (value.Kind == FletValueKind.Null)
            return Nullable;

        return Shape switch
        {
            Kind.Any => true,
            Kind.ExactKind => value.Kind == ValueKind,
            Kind.Number => value.Kind is FletValueKind.Integer or FletValueKind.Float,
            Kind.Numeric => value.Kind switch
            {
                FletValueKind.Integer => Numeric!.Contains(value.AsInteger()),
                FletValueKind.Float => Numeric!.Contains(value.AsFloat()),
                _ => false
            },
            Kind.Record => value.Kind == FletValueKind.Record &&
                ReferenceEquals(value.AsRecord().Definition, Record),
            _ => throw new InvalidOperationException("An unresolved runtime type check cannot answer.")
        };
    }

    /// <summary>
    /// Resolves a written type name, or returns <see cref="Unresolved"/> when the answer does not reduce to a
    /// kind test. Called once per name per module; the result is cached by the module.
    /// </summary>
    internal static FletRuntimeTypeCheck Resolve(BytecodeModule module, string typeName)
    {
        // A function type may end in '?' without being nullable in this sense, and the original check treats
        // it specially, so it is left to the full path along with everything else unrecognised here.
        if (FletTypeFacts.IsFunctionType(typeName))
            return Unresolved;

        bool nullable = false;
        string name = typeName;
        if (name.Length > 1 && name[^1] == '?')
        {
            nullable = true;
            name = name[..^1];
            // A nullable wrapper around something unresolved stays unresolved, and an Optional view is not
            // handled here: GetNonNullableTypeName knows more about it than this does.
            if (name.Length == 0 || name[^1] == '?')
                return Unresolved;
        }

        // A newtype is its underlying type at run time: `Style` is checked as the String it wraps.
        if (module.NewtypeErasures.TryGetValue(name, out string? erased) && erased != name)
            return Resolve(module, nullable ? erased + "?" : erased);

        // Plain `Any` rejects null; only `Any?` accepts it. Hardcoding nullable here would have widened a
        // contract, which is the one kind of mistake a cache must never make.
        if (name == FletTypeFacts.Any)
            return new FletRuntimeTypeCheck(Kind.Any, nullable);
        if (name == FletTypeFacts.Number)
            return new FletRuntimeTypeCheck(Kind.Number, nullable);
        if (name == FletTypeFacts.Bool)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Bool);
        if (name == FletTypeFacts.String)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.String);
        if (name == FletTypeFacts.Length)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Length);
        if (name == FletTypeFacts.LengthUnit)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.LengthUnit);
        if (name is FletTypeFacts.Duration or FletTypeFacts.Angle)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Float);
        // A Pointer is its address, erased to an Int as a newtype is to its underlying type.
        if (name == FletTypeFacts.Pointer)
            return new FletRuntimeTypeCheck(Kind.ExactKind, nullable, FletValueKind.Integer);
        if (FletTypeFacts.TryGetNumericType(name, out FletNumericType? numeric))
            return new FletRuntimeTypeCheck(Kind.Numeric, nullable, numeric: numeric);
        if (module.TryGetRecordDefinition(name, out FletRecordDefinition? record))
            return new FletRuntimeTypeCheck(Kind.Record, nullable, record: record);

        return Unresolved;
    }
}
