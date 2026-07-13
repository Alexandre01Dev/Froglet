using Froglet.Runtime;

namespace Froglet.Bytecode;

public sealed record FletField(
    string Name,
    string? TypeName,
    bool IsReadOnly,
    FletValue DefaultValue);

public sealed record FletMethod(
    string Name,
    int FunctionId,
    int ParameterCount,
    string? ReturnTypeName);

public sealed record FletConstructor(
    int FunctionId,
    IReadOnlyList<FletParameterInfo> Parameters);

public sealed record FletClass(
    int Id,
    string Name,
    IReadOnlyList<FletField> Fields,
    FletConstructor? Constructor,
    IReadOnlyList<FletMethod> Methods,
    bool IsExported)
{
    public FletMethod? FindMethod(string name) =>
        Methods.FirstOrDefault(method => string.Equals(method.Name, name, StringComparison.Ordinal));
}
