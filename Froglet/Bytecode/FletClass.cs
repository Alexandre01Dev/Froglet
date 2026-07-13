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

public sealed record FletClass(
    int Id,
    string Name,
    IReadOnlyList<FletField> Fields,
    IReadOnlyList<FletMethod> Methods);
