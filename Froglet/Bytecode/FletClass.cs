using Froglet.Runtime;

namespace Froglet.Bytecode;

public enum FletFieldDefaultKind
{
    Value,
    EmptyList,
    EmptyMap
}

public sealed record FletField(
    string Name,
    string? TypeName,
    bool IsConst,
    bool IsReadOnly,
    bool IsPrivate,
    FletValue DefaultValue,
    FletFieldDefaultKind DefaultKind);

public sealed record FletMethod(
    string Name,
    int FunctionId,
    int ParameterCount,
    string? ReturnTypeName,
    bool IsAbstract);

public sealed record FletStaticField(
    string Name,
    string? TypeName,
    bool IsConst,
    bool IsReadOnly,
    bool IsPrivate,
    int GlobalSlot);

public sealed record FletConstructor(
    int FunctionId,
    IReadOnlyList<FletParameterInfo> Parameters);

public sealed record FletClass(
    int Id,
    string Name,
    bool IsAbstract,
    bool IsInterface,
    bool IsStruct,
    int? BaseClassId,
    IReadOnlyList<string> InterfaceNames,
    IReadOnlyList<int> CompatibleClassIds,
    IReadOnlyList<string> AssignableTypeNames,
    IReadOnlyList<FletField> Fields,
    IReadOnlyList<FletStaticField> StaticFields,
    FletConstructor? Constructor,
    IReadOnlyList<FletMethod> Methods,
    IReadOnlyList<FletMethod> StaticMethods,
    bool IsExported)
{
    public FletMethod? FindMethod(string name) =>
        Methods.FirstOrDefault(method => string.Equals(method.Name, name, StringComparison.Ordinal));

    public FletMethod? FindStaticMethod(string name) =>
        StaticMethods.FirstOrDefault(method => string.Equals(method.Name, name, StringComparison.Ordinal));

    public bool IsAssignableTo(string typeName) =>
        string.Equals(Name, typeName, StringComparison.Ordinal) ||
        AssignableTypeNames.Any(candidate => string.Equals(candidate, typeName, StringComparison.Ordinal));

    public bool IsCompatibleWithClassId(int classId) =>
        Id == classId || CompatibleClassIds.Contains(classId);
}
