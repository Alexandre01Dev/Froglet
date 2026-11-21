namespace Froglet.Runtime;

/// <summary>A value of a Froglet enum: its enum, its variant and the variant's payload.</summary>
/// <remarks>
/// This is the contract every enum value satisfies, with no storage of its own. The virtual machine holds the
/// payload as one array (<see cref="FletArrayEnumValue"/>). The typed IL tier generates one subclass per
/// variant, holding the payload as typed fields — and a single shared instance for a variant that carries
/// nothing — so a value it builds is already the runtime's enum value and is matched by a type test.
/// </remarks>
internal abstract class FletEnumValue
{
    protected FletEnumValue()
    {
    }

    public abstract string EnumName { get; }

    public abstract string VariantName { get; }

    public abstract IReadOnlyList<FletValue> Payload { get; }

    // Wrapping `this` rather than rebuilding: comparing or hashing an enum value used to construct a whole
    // second one, payload copy included, which is a strange price for a read — and `Result` goes through here.
    public bool Equals(FletEnumValue other) =>
        FletValue.FromEnumValue(this).Equals(FletValue.FromEnumValue(other));

    public override bool Equals(object? obj) => obj is FletEnumValue other && Equals(other);

    public override int GetHashCode() => FletValue.FromEnumValue(this).GetHashCode();
}

/// <summary>An enum value whose payload is one array: the virtual machine's form.</summary>
internal sealed class FletArrayEnumValue(string enumName, string variantName, IReadOnlyList<FletValue> payload)
    : FletEnumValue
{
    public override string EnumName { get; } = enumName;

    public override string VariantName { get; } = variantName;

    public override IReadOnlyList<FletValue> Payload { get; } = payload;
}
