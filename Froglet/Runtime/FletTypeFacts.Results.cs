namespace Froglet.Runtime;

public static partial class FletTypeFacts
{
    public const string Result = "Result";

    /// <summary>Creates the canonical success/error sum type name.</summary>
    public static string MakeResultType(string successTypeName, string errorTypeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(successTypeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorTypeName);
        return $"{Result}<{successTypeName}, {errorTypeName}>";
    }

    /// <summary>Reads the success and error type arguments from a Result type name.</summary>
    public static bool TryGetResultTypes(string typeName, out string successTypeName, out string errorTypeName)
    {
        if (TryGetGenericArguments(typeName, Result, 2, out string[] arguments))
        {
            successTypeName = arguments[0];
            errorTypeName = arguments[1];
            return true;
        }

        successTypeName = Any;
        errorTypeName = Any;
        return false;
    }
}
