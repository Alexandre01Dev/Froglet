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

    /// <summary>Origin of a generated source module, when compiling directly from source.</summary>
    internal string? GeneratedModuleName { get; init; }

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

    /// <summary>
    /// The declared type of every local slot that has one, by slot: a typed parameter's (not a ref one), `this` of a
    /// class method, a typed variable's, a const's inferred type; every store into the slot is checked against it.
    /// <see cref="CellTypeNames"/> is its captured part. A bytecode file carries it in its optional section
    /// <c>0x83</c>, so that a tier reading the file (FletVm's own C) sees the types the compiler saw. A declared type
    /// is a contract, not a representation: a local declared Float may hold an Int, as the virtual machine's
    /// CheckType lets it. Null when the function declares none, or when it was read from a file without the section.
    /// </summary>
    internal IReadOnlyDictionary<int, string>? LocalTypeNames { get; init; }
}
