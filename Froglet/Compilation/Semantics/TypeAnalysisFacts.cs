using Froglet.Lexing;
using Froglet.Runtime;

namespace Froglet.Compilation.Semantics;

/// <summary>
/// Pure, state-free type-analysis facts extracted from the bytecode compiler. Every member is a
/// deterministic function of its inputs so the compiler, the lowered model, and future backends
/// share one implementation of these decisions.
/// </summary>
internal static class TypeAnalysisFacts
{
    /// <summary>Makes a member-access result nullable when it was reached through `?.`.</summary>
    public static string MakeSafeResultType(string typeName, bool isSafe)
    {
        if (!isSafe || typeName is FletTypeFacts.Any or FletTypeFacts.Void ||
            FletTypeFacts.IsNullableType(typeName))
        {
            return typeName;
        }
        return typeName + "?";
    }

    /// <summary>
    /// True when a numeric value flowing into differently annotated numeric storage needs its
    /// runtime range/type contract check.
    /// </summary>
    public static bool RequiresNumericRuntimeTypeCheck(string sourceType, string? targetType) =>
        targetType is not null &&
        sourceType != targetType &&
        FletTypeFacts.IsNumericType(sourceType) &&
        FletTypeFacts.IsNumericType(targetType);

    /// <summary>The static Froglet type of a literal syntax value.</summary>
    public static string InferLiteralType(object? value) => value switch
    {
        null => FletTypeFacts.Null,
        long => FletTypeFacts.Int,
        double => FletTypeFacts.Float,
        UnitLiteralTokenValue { Dimension: UnitLiteralDimension.Length } => FletTypeFacts.Length,
        UnitLiteralTokenValue { Dimension: UnitLiteralDimension.Duration } => FletTypeFacts.Duration,
        UnitLiteralTokenValue { Dimension: UnitLiteralDimension.Angle } => FletTypeFacts.Angle,
        bool => FletTypeFacts.Bool,
        string => FletTypeFacts.String,
        _ => FletTypeFacts.Any
    };

    /// <summary>Splits `List&lt;Int&gt;, Map&lt;K, V&gt;`-style argument lists at top-level commas.</summary>
    public static string[] SplitTypeArguments(string contents)
    {
        List<string> arguments = [];
        int depth = 0;
        int start = 0;
        for (int index = 0; index < contents.Length; index++)
        {
            switch (contents[index])
            {
                case '<':
                case '(':
                    depth++;
                    break;
                case '>':
                case ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    arguments.Add(contents[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }
        arguments.Add(contents[start..].Trim());
        return arguments.ToArray();
    }
}
