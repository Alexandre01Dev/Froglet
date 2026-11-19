namespace Froglet.Bytecode;

public sealed record FletFunction(
    string Name,
    int EntryPoint,
    IReadOnlyList<FletParameterInfo> Parameters,
    int LocalCount,
    string? ReturnTypeName)
{
    /// <summary>Nominal runtime return contract, separate from the source-visible return type.</summary>
    internal string? RuntimeReturnTypeName { get; init; }

    public int ParameterCount => Parameters.Count;

    /// <summary>Local slots promoted to shared cells for closures.</summary>
    public IReadOnlyList<int> CapturedLocals { get; init; } = [];

    /// <summary>Cell bindings copied from the enclosing activation when this function is created.</summary>
    public IReadOnlyList<FletCapture> Captures { get; init; } = [];
}
