namespace Froglet.Runtime;

internal sealed class FletEnumValue(string enumName, string variantName, IReadOnlyList<FletValue> payload)
{
    public string EnumName { get; } = enumName;
    public string VariantName { get; } = variantName;
    public IReadOnlyList<FletValue> Payload { get; } = payload;

    public bool Equals(FletEnumValue other)
    {
        if (!string.Equals(EnumName, other.EnumName, StringComparison.Ordinal) ||
            !string.Equals(VariantName, other.VariantName, StringComparison.Ordinal) ||
            Payload.Count != other.Payload.Count)
        {
            return false;
        }
        for (int index = 0; index < Payload.Count; index++)
        {
            if (!Payload[index].Equals(other.Payload[index]))
                return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is FletEnumValue other && Equals(other);

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(EnumName, StringComparer.Ordinal);
        hash.Add(VariantName, StringComparer.Ordinal);
        foreach (FletValue value in Payload)
            hash.Add(value);
        return hash.ToHashCode();
    }

    public string ToDisplayString() => Payload.Count == 0
        ? VariantName
        : $"{VariantName}({string.Join(", ", Payload.Select(value => value.ToDisplayString()))})";
}
