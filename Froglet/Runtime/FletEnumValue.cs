namespace Froglet.Runtime;

internal sealed class FletEnumValue(string enumName, string variantName, IReadOnlyList<FletValue> payload)
{
    public string EnumName { get; } = enumName;
    public string VariantName { get; } = variantName;
    public IReadOnlyList<FletValue> Payload { get; } = payload;

    // Wrapping `this` rather than rebuilding: comparing or hashing an enum value used to construct a whole
    // second one, payload copy included, which is a strange price for a read — and `Result` goes through here.
    public bool Equals(FletEnumValue other) =>
        FletValue.FromEnumValue(this).Equals(FletValue.FromEnumValue(other));

    public override bool Equals(object? obj) => obj is FletEnumValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromEnumValue(this).GetHashCode();
}
