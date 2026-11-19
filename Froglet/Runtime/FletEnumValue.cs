namespace Froglet.Runtime;

internal sealed class FletEnumValue(string enumName, string variantName, IReadOnlyList<FletValue> payload)
{
    public string EnumName { get; } = enumName;
    public string VariantName { get; } = variantName;
    public IReadOnlyList<FletValue> Payload { get; } = payload;

    public bool Equals(FletEnumValue other) => FletValue.FromEnum(EnumName, VariantName, Payload)
        .Equals(FletValue.FromEnum(other.EnumName, other.VariantName, other.Payload));

    public override bool Equals(object? obj) => obj is FletEnumValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromEnum(EnumName, VariantName, Payload).GetHashCode();

    public string ToDisplayString(HashSet<object> visited, int depth) => Payload.Count == 0
        ? VariantName
        : $"{VariantName}({string.Join(", ", Payload.Select(value => value.ToDisplayString(visited, depth + 1)))})";
}
