namespace Froglet.Bytecode;

/// <summary>Compile-time metadata for a nongeneric immutable Froglet record.</summary>
public sealed record FletRecordDefinition(
    int Id,
    string Name,
    IReadOnlyList<FletRecordFieldDefinition> Fields,
    IReadOnlyList<string> TypeNames);

/// <summary>One required typed record field.</summary>
public sealed record FletRecordFieldDefinition(string Name, string TypeName);
