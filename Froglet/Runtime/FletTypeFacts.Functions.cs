namespace Froglet.Runtime;

public static partial class FletTypeFacts
{
    /// <summary>Creates the canonical invariant function signature.</summary>
    public static string MakeFunctionType(IEnumerable<string> parameterTypes, string returnType) =>
        $"fun({string.Join(", ", parameterTypes)}): {returnType}";

    /// <summary>Whether a type name is a function signature.</summary>
    public static bool IsFunctionType(string typeName) => typeName.StartsWith("fun(", StringComparison.Ordinal);

    /// <summary>Reads the parameter and result types from a function signature.</summary>
    public static bool TryGetFunctionType(string typeName, out string[] parameters, out string returnType)
    {
        parameters = [];
        returnType = Any;
        if (!IsFunctionType(typeName))
            return false;
        int depth = 1;
        int close = -1;
        for (int i = 4; i < typeName.Length; i++)
        {
            if (typeName[i] == '(')
                depth++;
            else if (typeName[i] == ')' && --depth == 0)
            {
                close = i;
                break;
            }
        }
        if (close < 0 || close + 1 >= typeName.Length || typeName[close + 1] != ':')
            return false;
        string body = typeName[4..close];
        List<string> parts = [];
        int level = 0;
        int start = 0;
        for (int i = 0; i < body.Length; i++)
        {
            switch (body[i])
            {
                case '(': case '<': level++; break;
                case ')': case '>': level--; break;
                case ',' when level == 0:
                    parts.Add(body[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }
        if (body.Length != 0)
            parts.Add(body[start..].Trim());
        returnType = typeName[(close + 2)..].Trim();
        if (parts.Any(string.IsNullOrEmpty) || returnType.Length == 0)
            return false;
        parameters = parts.ToArray();
        return true;
    }

    // The signatures function contracts name, read once each: the check runs on every call of a function that takes
    // a function, and reading the text again cost each such call a substring, a list and an array per parameter.
    // A module's contracts are a fixed set of strings, so the table stays small; past its bound it reads, as before.
    private const int MaximumCachedSignatures = 4096;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string[] Parameters, string Result)?>
        s_functionSignatures = new(StringComparer.Ordinal);

    private static (string[] Parameters, string Result)? FunctionSignature(string typeName)
    {
        if (s_functionSignatures.TryGetValue(typeName, out var cached))
            return cached;
        (string[] Parameters, string Result)? signature =
            TryGetFunctionType(typeName, out string[] parameters, out string result) ? (parameters, result) : null;
        if (s_functionSignatures.Count < MaximumCachedSignatures)
            s_functionSignatures.TryAdd(typeName, signature);
        return signature;
    }

    /// <summary>
    /// Keep each record's runtime key in a callback signature. Its display suffix may use
    /// a different import alias at the call site, including inside lists and nested functions.
    /// </summary>
    internal static string CallbackIdentity(string type)
    {
        const char separator = Bytecode.FletRecordDefinition.RuntimeTypeDisplaySeparator;
        int marker = type.IndexOf(separator);
        if (marker < 0)
            return type;
        var result = new System.Text.StringBuilder(type.Length);
        int start = 0;
        while (marker >= 0)
        {
            result.Append(type, start, marker - start);
            start = marker + 1;
            while (start < type.Length && type[start] is not ('?' or ',' or ' ' or '(' or ')' or '<' or '>' or ':' or '\u001F'))
                start++;
            marker = type.IndexOf(separator, start);
        }
        return result.Append(type, start, type.Length - start).ToString();
    }

    private static bool SameCallbackType(string actual, string expected) =>
        actual == expected || (actual.Contains(Bytecode.FletRecordDefinition.RuntimeTypeDisplaySeparator) &&
            CallbackIdentity(actual) == CallbackIdentity(expected));

    private static bool IsFunctionValueAssignableTo(FletValue value, string targetTypeName)
    {
        if (value.Kind != FletValueKind.Function || FunctionSignature(targetTypeName) is not { } signature)
            return false;
        (string[] parameters, string result) = signature;
        var function = value.AsClosure().Function;
        if (function.Parameters.Count != parameters.Length)
            return false;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (function.Parameters[i].IsReference ||
                !SameCallbackType(function.Parameters[i].RuntimeTypeName ?? function.Parameters[i].TypeName ?? Any,
                    parameters[i]))
                return false;
        }
        return SameCallbackType(function.RuntimeReturnTypeName ?? function.ReturnTypeName ?? Any, result);
    }
}
