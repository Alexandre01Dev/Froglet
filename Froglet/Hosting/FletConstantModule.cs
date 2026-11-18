using System.Globalization;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Hosting;

/// <summary>
/// An immutable compile-time value exported by a source module provider.
/// </summary>
/// <remarks>
/// Only shapes that the existing <see cref="FletValue"/> runtime can represent are allowed: null, booleans,
/// integers, floats, strings, lists, and maps with string keys. The compiler materialises a value at every
/// use site with ordinary constant, list, and map instructions, so a program mutating the list it received
/// never affects another use of the same export.
/// </remarks>
public sealed class FletConstantValue
{
    private FletConstantValue(
        FletValueKind kind,
        FletValue scalar,
        IReadOnlyList<FletConstantValue>? items,
        IReadOnlyList<KeyValuePair<string, FletConstantValue>>? entries)
    {
        Kind = kind;
        Scalar = scalar;
        Items = items ?? Array.Empty<FletConstantValue>();
        Entries = entries ?? Array.Empty<KeyValuePair<string, FletConstantValue>>();
    }

    public static FletConstantValue Null { get; } = new(FletValueKind.Null, FletValue.Null, null, null);

    /// <summary>The runtime kind this value materialises as.</summary>
    public FletValueKind Kind { get; }

    /// <summary>The value itself for null, Bool, Int, Float, and String constants.</summary>
    public FletValue Scalar { get; }

    /// <summary>The elements of a list constant, in order.</summary>
    public IReadOnlyList<FletConstantValue> Items { get; }

    /// <summary>The entries of a map constant, in declaration order.</summary>
    public IReadOnlyList<KeyValuePair<string, FletConstantValue>> Entries { get; }

    public static FletConstantValue FromBoolean(bool value) =>
        new(FletValueKind.Bool, FletValue.FromBoolean(value), null, null);

    public static FletConstantValue FromInteger(long value) =>
        new(FletValueKind.Integer, FletValue.FromInteger(value), null, null);

    public static FletConstantValue FromFloat(double value) =>
        new(FletValueKind.Float, FletValue.FromFloat(value), null, null);

    public static FletConstantValue FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new FletConstantValue(FletValueKind.String, FletValue.FromString(value), null, null);
    }

    public static FletConstantValue FromList(IEnumerable<FletConstantValue> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        FletConstantValue[] copy = items.ToArray();
        if (copy.Any(item => item is null))
            throw new ArgumentException("A constant list cannot contain a null reference.", nameof(items));
        return new FletConstantValue(FletValueKind.List, FletValue.Null, copy, null);
    }

    public static FletConstantValue FromMap(IEnumerable<KeyValuePair<string, FletConstantValue>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        KeyValuePair<string, FletConstantValue>[] copy = entries.ToArray();
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, FletConstantValue> entry in copy)
        {
            if (entry.Key is null || entry.Value is null)
                throw new ArgumentException("Constant map keys and values cannot be null references.", nameof(entries));
            if (!keys.Add(entry.Key))
                throw new ArgumentException($"Constant map key '{entry.Key}' is duplicated.", nameof(entries));
        }
        return new FletConstantValue(FletValueKind.Map, FletValue.Null, null, copy);
    }

    /// <summary>The Froglet type name the value has when the provider declares none.</summary>
    public string InferTypeName() => Kind switch
    {
        FletValueKind.Null => FletTypeFacts.Null,
        FletValueKind.Bool => FletTypeFacts.Bool,
        FletValueKind.Integer => FletTypeFacts.Int,
        FletValueKind.Float => FletTypeFacts.Float,
        FletValueKind.String => FletTypeFacts.String,
        FletValueKind.List => "List<Any>",
        FletValueKind.Map => "Map<String, Any>",
        _ => FletTypeFacts.Any
    };

    public override string ToString() => Kind switch
    {
        FletValueKind.List => "[" + string.Join(", ", Items) + "]",
        FletValueKind.Map => "{" + string.Join(", ", Entries.Select(entry => $"{entry.Key}: {entry.Value}")) + "}",
        FletValueKind.Float => Scalar.AsFloat().ToString("G", CultureInfo.InvariantCulture),
        _ => Scalar.ToDisplayString()
    };
}

/// <summary>
/// One named export of a constant module, optionally with statically resolvable members
/// (<c>s.card.padding</c>).
/// </summary>
public sealed class FletConstantExport
{
    /// <param name="name">A Froglet identifier.</param>
    /// <param name="value">
    /// The value; when <see langword="null"/>, the export evaluates to a map of its members' values.
    /// </param>
    /// <param name="typeName">
    /// The declared Froglet type name (for example <c>Style</c> or <c>Length</c>); defaults to the value's type.
    /// Names the compiler does not know are kept for tooling and treated as <c>Any</c> by the gradual checker.
    /// </param>
    /// <param name="span">Where the export is declared, in the provider's source file.</param>
    /// <param name="members">Nested exports reachable with member access.</param>
    public FletConstantExport(
        string name,
        FletConstantValue? value,
        string? typeName,
        TextSpan span,
        IEnumerable<FletConstantExport>? members = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Members = members?.ToArray() ?? Array.Empty<FletConstantExport>();
        if (value is null && Members.Count == 0)
            throw new ArgumentException($"Export '{name}' needs a value or at least one member.", nameof(value));

        Name = name;
        Value = value ?? FletConstantValue.FromMap(
            Members.Select(member => new KeyValuePair<string, FletConstantValue>(member.Name, member.Value)));
        TypeName = string.IsNullOrWhiteSpace(typeName) ? Value.InferTypeName() : typeName;
        Span = span;
    }

    public string Name { get; }

    public FletConstantValue Value { get; }

    public string TypeName { get; }

    public TextSpan Span { get; }

    public IReadOnlyList<FletConstantExport> Members { get; }
}

/// <summary>A typed constant module produced by a <see cref="IFletSourceModuleProvider"/>.</summary>
public sealed class FletConstantModule
{
    public FletConstantModule(IEnumerable<FletConstantExport> exports, string? typeName = null)
    {
        ArgumentNullException.ThrowIfNull(exports);
        Exports = exports.ToArray();
        TypeName = string.IsNullOrWhiteSpace(typeName) ? "Map<String, Any>" : typeName;
    }

    public IReadOnlyList<FletConstantExport> Exports { get; }

    /// <summary>The declared type of the module value itself (the alias used alone).</summary>
    public string TypeName { get; }
}
