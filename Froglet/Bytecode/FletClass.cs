using Froglet.Runtime;

namespace Froglet.Bytecode;

public enum FletFieldDefaultKind
{
    Value,
    EmptyList,
    EmptyMap,
    EmptySet,
    EmptyDeque,
    EmptyPriorityQueue,
    EmptySortedSet,
    EmptySortedMap,
    EmptySlotMap
}

public sealed record FletField(
    string Name,
    string? TypeName,
    bool IsConst,
    bool IsReadOnly,
    bool IsPrivate,
    FletValue DefaultValue,
    FletFieldDefaultKind DefaultKind)
{
    /// <summary>Nominal runtime type contract, separate from the source-visible field type.</summary>
    internal string? RuntimeTypeName { get; init; }

    /// <summary>The form an empty list this field starts with is built in (FletList), from its declared type.</summary>
    internal FletListForm ListForm { get; } = TypeName is null ? FletListForm.General : FletListForms.ForListType(TypeName);

    /// <summary>
    /// What a new object's field starts with when <see cref="DefaultKind"/> is a value: <see cref="DefaultValue"/>,
    /// except an Int literal under a floating-point type (<c>var size: Float = 2</c>), which is its Float, as every
    /// typed store makes it (<see cref="FletRuntimeTypeCheck.Store"/>). A newtype over Float keeps the literal: its
    /// name alone does not say it is one.
    /// </summary>
    internal FletValue StoredDefaultValue { get; } = FloatingDefault(TypeName, DefaultValue);

    private static FletValue FloatingDefault(string? typeName, FletValue value) =>
        value.Kind == FletValueKind.Integer && typeName is not null &&
        FletTypeFacts.TryGetNumericType(FletTypeFacts.GetNonNullableTypeName(typeName), out FletNumericType? numeric) &&
        numeric!.IsFloatingPoint
            ? FletValue.FromFloat(value.AsInteger())
            : value;
}

public sealed record FletMethod(
    string Name,
    int FunctionId,
    int ParameterCount,
    string? ReturnTypeName,
    bool IsAbstract)
{
    /// <summary>Nominal runtime return contract, separate from the source-visible return type.</summary>
    internal string? RuntimeReturnTypeName { get; init; }

    /// <summary>
    /// The name the method is declared with. <see cref="Name"/>, which dispatch uses, is the same unless the
    /// class sees several methods of that name: an overload is then named by its parameter types,
    /// <c>describe(Int)</c>.
    /// </summary>
    public string SourceName { get; init; } = Name;
}

public sealed record FletStaticField(
    string Name,
    string? TypeName,
    bool IsConst,
    bool IsReadOnly,
    bool IsPrivate,
    int GlobalSlot)
{
    /// <summary>Nominal runtime type contract, separate from the source-visible field type.</summary>
    internal string? RuntimeTypeName { get; init; }
}

public sealed record FletConstructor(
    int FunctionId,
    IReadOnlyList<FletParameterInfo> Parameters)
{
    /// <summary>The name of a named constructor (<c>init polar(...)</c>, called <c>Point.polar(...)</c>), or null.</summary>
    public string? Name { get; init; }
}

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
    /// <summary>
    /// Every constructor, unnamed and named. <see cref="Constructor"/> is the unnamed one when the class has
    /// exactly one.
    /// </summary>
    public IReadOnlyList<FletConstructor> Constructors { get; init; } = Constructor is null ? [] : [Constructor];

    // Plain loops: the LINQ forms allocated a closure, a delegate and an enumerator on every method call
    // and every class-typed check, about 112 bytes each time.
    public FletMethod? FindMethod(string name)
    {
        IReadOnlyList<FletMethod> methods = Methods;
        for (int index = 0; index < methods.Count; index++)
        {
            if (string.Equals(methods[index].Name, name, StringComparison.Ordinal))
                return methods[index];
        }
        return null;
    }

    public FletMethod? FindStaticMethod(string name) =>
        StaticMethods.FirstOrDefault(method => string.Equals(method.Name, name, StringComparison.Ordinal));

    public bool IsAssignableTo(string typeName)
    {
        if (string.Equals(Name, typeName, StringComparison.Ordinal))
            return true;
        IReadOnlyList<string> assignable = AssignableTypeNames;
        for (int index = 0; index < assignable.Count; index++)
        {
            if (string.Equals(assignable[index], typeName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public bool IsCompatibleWithClassId(int classId) =>
        Id == classId || CompatibleClassIds.Contains(classId);
}
