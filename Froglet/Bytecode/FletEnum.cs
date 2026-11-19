namespace Froglet.Bytecode;

/// <summary>Compile-time declaration metadata for a closed Froglet enum.</summary>
public sealed record FletEnumDefinition(int Id, string Name, IReadOnlyList<FletEnumVariantDefinition> Variants);

/// <summary>One enum case and the types of its positional payload.</summary>
public sealed record FletEnumVariantDefinition(string Name, IReadOnlyList<string> PayloadTypes)
{
    /// <summary>Nominal runtime payload contracts, separate from source-visible payload types.</summary>
    internal IReadOnlyList<string>? RuntimePayloadTypes { get; init; }
}
