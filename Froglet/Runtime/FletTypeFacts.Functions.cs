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

    private static bool IsFunctionValueAssignableTo(FletValue value, string targetTypeName)
    {
        if (value.Kind != FletValueKind.Function ||
            !TryGetFunctionType(targetTypeName, out string[] parameters, out string result))
            return false;
        var function = value.AsClosure().Function;
        if (function.Parameters.Count != parameters.Length || function.Parameters.Any(parameter => parameter.IsReference))
            return false;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (!string.Equals(function.Parameters[i].RuntimeTypeName ?? function.Parameters[i].TypeName ?? Any,
                    parameters[i], StringComparison.Ordinal))
                return false;
        }
        return string.Equals(function.RuntimeReturnTypeName ?? function.ReturnTypeName ?? Any,
            result, StringComparison.Ordinal);
    }
}
