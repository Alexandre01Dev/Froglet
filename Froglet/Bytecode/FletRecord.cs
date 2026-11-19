namespace Froglet.Bytecode;

/// <summary>Compile-time metadata for a nongeneric immutable Froglet record.</summary>
public sealed record FletRecordDefinition(
    int Id,
    string Name,
    IReadOnlyList<FletRecordFieldDefinition> Fields)
{
    internal FletRecordDefinition(
        int id, string name, string runtimeTypeName, IReadOnlyList<FletRecordFieldDefinition> fields)
        : this(id, name, fields)
    {
        RuntimeTypeName = runtimeTypeName;
    }

    internal string RuntimeTypeName { get; init; } = string.Empty;

    internal static string CreateRuntimeTypeName(int sourceIndex, int recordId) =>
        $"\u001Frecord:{sourceIndex}:{recordId}";
}

/// <summary>One required typed record field.</summary>
public sealed record FletRecordFieldDefinition(string Name, string TypeName)
{
    /// <summary>Nominal runtime type contract, separate from the source-visible field type.</summary>
    internal string? RuntimeTypeName { get; init; }
}
