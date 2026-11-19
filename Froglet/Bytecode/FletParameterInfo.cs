namespace Froglet.Bytecode;

/// <summary>Describes a Froglet function parameter and its optional runtime type contract.</summary>
public sealed record FletParameterInfo(string Name, string? TypeName, bool IsReference = false)
{
    /// <summary>Nominal runtime type contract, separate from the source-visible type name.</summary>
    internal string? RuntimeTypeName { get; init; }
}
