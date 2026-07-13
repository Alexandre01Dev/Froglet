namespace Froglet.Runtime;

/// <summary>Provides canonical Froglet type names and gradual assignability rules.</summary>
public static class FletTypeFacts
{
    public const string Any = "Any";
    public const string Null = "Null";
    public const string Bool = "Bool";
    public const string Int = "Int";
    public const string Float = "Float";
    public const string Number = "Number";
    public const string String = "String";
    public const string List = "List";
    public const string Map = "Map";
    public const string Void = "Void";

    /// <summary>Returns whether a name identifies a built-in Froglet type.</summary>
    public static bool IsBuiltIn(string typeName) => typeName is
        Any or Null or Bool or Int or Float or Number or String or List or Map or Void;

    /// <summary>Gets the canonical runtime type name for a Froglet value.</summary>
    public static string GetTypeName(FletValue value) => value.Kind switch
    {
        FletValueKind.Null => Null,
        FletValueKind.Bool => Bool,
        FletValueKind.Integer => Int,
        FletValueKind.Float => Float,
        FletValueKind.String => String,
        FletValueKind.NativeObject => value.NativeTypeName,
        FletValueKind.Object => value.ObjectTypeName,
        FletValueKind.List => List,
        FletValueKind.Map => Map,
        _ => throw new InvalidOperationException($"Unknown Froglet value kind: {value.Kind}.")
    };

    /// <summary>Checks whether a runtime value satisfies a type contract.</summary>
    public static bool IsValueAssignableTo(FletValue value, string targetTypeName) =>
        IsTypeAssignableTo(GetTypeName(value), targetTypeName);

    /// <summary>Checks gradual assignability between canonical type names.</summary>
    public static bool IsTypeAssignableTo(string sourceTypeName, string targetTypeName)
    {
        if (sourceTypeName == Any || targetTypeName == Any || sourceTypeName == targetTypeName)
            return true;
        if (targetTypeName == Number)
            return sourceTypeName is Int or Float;
        if (targetTypeName == Float)
            return sourceTypeName == Int;
        if (targetTypeName == Void)
            return sourceTypeName == Null;

        return false;
    }
}
