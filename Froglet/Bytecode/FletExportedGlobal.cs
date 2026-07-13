namespace Froglet.Bytecode;

public sealed record FletExportedGlobal(
    string Name,
    int Slot,
    string? TypeName);
