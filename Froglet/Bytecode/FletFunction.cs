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

    /// <summary>
    /// The type each captured local slot is declared with (a parameter's, a typed variable's, a const's inferred
    /// one), where every store into it is checked against that type: a closure's cell keeps its variable's type, so
    /// the typed lowering of the C and web builds reads it as that type rather than as Any.
    /// </summary>
    internal IReadOnlyDictionary<int, string>? CellTypeNames { get; init; }

    /// <summary>The same declared type for each capture of this function (by capture index), or null where unknown.</summary>
    internal IReadOnlyList<string?>? CaptureTypeNames { get; init; }
}
