using System.Collections.Generic;

namespace Froglet.Generators;

internal sealed class FletFileContract
{
    public FletFileContract(
        string path,
        IReadOnlyList<FletClassContract> classes,
        IReadOnlyList<FletGlobalContract> globals)
    {
        Path = path;
        Classes = classes;
        Globals = globals;
    }

    public string Path { get; }

    public IReadOnlyList<FletClassContract> Classes { get; }

    public IReadOnlyList<FletGlobalContract> Globals { get; }
}

internal sealed class FletClassContract
{
    public FletClassContract(
        string name,
        IReadOnlyList<FletFieldContract> fields,
        IReadOnlyList<FletMethodContract> methods)
    {
        Name = name;
        Fields = fields;
        Methods = methods;
    }

    public string Name { get; }

    public IReadOnlyList<FletFieldContract> Fields { get; }

    public IReadOnlyList<FletMethodContract> Methods { get; }
}

internal sealed class FletFieldContract
{
    public FletFieldContract(string name, string typeName, bool isConst, bool isReadOnly, bool isPrivate)
    {
        Name = name;
        TypeName = typeName;
        IsConst = isConst;
        IsReadOnly = isReadOnly;
        IsPrivate = isPrivate;
    }

    public string Name { get; }

    public string TypeName { get; }

    public bool IsConst { get; }

    public bool IsReadOnly { get; }

    public bool IsPrivate { get; }
}

internal sealed class FletMethodContract
{
    public FletMethodContract(
        string name,
        IReadOnlyList<FletParameterContract> parameters,
        string returnTypeName)
    {
        Name = name;
        Parameters = parameters;
        ReturnTypeName = returnTypeName;
    }

    public string Name { get; }

    public IReadOnlyList<FletParameterContract> Parameters { get; }

    public string ReturnTypeName { get; }
}

internal sealed class FletParameterContract
{
    public FletParameterContract(string name, string typeName, bool isReference)
    {
        Name = name;
        TypeName = typeName;
        IsReference = isReference;
    }

    public string Name { get; }

    public string TypeName { get; }

    public bool IsReference { get; }
}

internal sealed class FletGlobalContract
{
    public FletGlobalContract(string name, string typeName)
    {
        Name = name;
        TypeName = typeName;
    }

    public string Name { get; }

    public string TypeName { get; }
}
