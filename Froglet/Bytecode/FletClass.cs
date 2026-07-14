using Froglet.Runtime;

namespace Froglet.Bytecode;

public sealed record FletField(
    string Name,
    string? TypeName,
    bool IsConst,
    bool IsReadOnly,
    bool IsPrivate,
    FletValue DefaultValue);

public sealed record FletMethod(
    string Name,
    int FunctionId,
    int ParameterCount,
    string? ReturnTypeName,
    bool IsAbstract);

public sealed record FletConstructor(
    int FunctionId,
    IReadOnlyList<FletParameterInfo> Parameters);

public sealed record FletClass(
    int Id,
    string Name,
    bool IsAbstract,
    bool IsInterface,
    int? BaseClassId,
    IReadOnlyList<string> InterfaceNames,
    IReadOnlyList<int> CompatibleClassIds,
    IReadOnlyList<string> AssignableTypeNames,
    IReadOnlyList<FletField> Fields,
    FletConstructor? Constructor,
    IReadOnlyList<FletMethod> Methods,
    bool IsExported)
{
    public FletMethod? FindMethod(string name) =>
        Methods.FirstOrDefault(method => string.Equals(method.Name, name, StringComparison.Ordinal));

    public bool IsAssignableTo(string typeName) =>
        string.Equals(Name, typeName, StringComparison.Ordinal) ||
        AssignableTypeNames.Any(candidate => string.Equals(candidate, typeName, StringComparison.Ordinal));

    public bool IsCompatibleWithClassId(int classId) =>
        Id == classId || CompatibleClassIds.Contains(classId);
}
