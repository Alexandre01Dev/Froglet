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

    // The arguments each Result name has, read once: a Result contract is checked on every return and every
    // assignment it guards, and reading the name again cost each check the generic parser's strings and arrays.
    // The names come from compiled modules, a fixed set; past the bound the name is read as before.
    private const int MaximumCachedResultNames = 4096;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Success, string Error)?>
        s_resultTypes = new(StringComparer.Ordinal);

    /// <summary>Reads the success and error type arguments from a Result type name.</summary>
    public static bool TryGetResultTypes(string typeName, out string successTypeName, out string errorTypeName)
    {
        if (!s_resultTypes.TryGetValue(typeName, out (string Success, string Error)? arguments))
        {
            arguments = ReadResultTypes(typeName);
            if (s_resultTypes.Count < MaximumCachedResultNames)
                s_resultTypes.TryAdd(typeName, arguments);
        }
        if (arguments is { } found)
        {
            (successTypeName, errorTypeName) = found;
            return true;
        }
        successTypeName = Any;
        errorTypeName = Any;
        return false;
    }

    private static (string Success, string Error)? ReadResultTypes(string typeName) =>
        TryGetGenericArguments(typeName, Result, 2, out string[] arguments) ? (arguments[0], arguments[1]) : null;
}
