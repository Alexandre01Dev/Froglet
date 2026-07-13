namespace Froglet.Bytecode;

public sealed record FletFunction(
    string Name,
    int EntryPoint,
    IReadOnlyList<FletParameterInfo> Parameters,
    int LocalCount,
    string? ReturnTypeName)
{
    public int ParameterCount => Parameters.Count;
}
