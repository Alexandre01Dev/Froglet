using System.Text;
using Froglet.Runtime;

namespace Froglet.Compilation.Semantics;

/// <summary>
/// The structure of a canonical Froglet type name, as the compiler writes it: <c>Name&lt;A, B&gt;?</c> or
/// <c>fun(A, B): R</c>.
/// </summary>
/// <remarks>
/// The checker carries types as canonical strings. Generics need to look inside them — to substitute a type
/// argument for a parameter, or to line a parameter type up against an argument type — and this is the one place
/// that parses the string form back into a tree. A function type keeps its parameter types in
/// <see cref="Arguments"/> and its result in <see cref="FunctionReturn"/>; it is never nullable, because the
/// canonical form would read the suffix as belonging to the result.
/// </remarks>
internal sealed record TypeShape(
    string Name,
    IReadOnlyList<TypeShape> Arguments,
    bool IsNullable,
    TypeShape? FunctionReturn = null)
{
    public bool IsFunction => FunctionReturn is not null;

    public bool IsSimpleName => !IsFunction && Arguments.Count == 0;

    public TypeShape WithNullable(bool nullable) => IsFunction || Name == FletTypeFacts.Null
        ? this
        : this with { IsNullable = nullable };

    public override string ToString()
    {
        StringBuilder builder = new();
        Append(builder);
        return builder.ToString();
    }

    private void Append(StringBuilder builder)
    {
        if (IsFunction)
        {
            builder.Append("fun(");
            AppendArguments(builder);
            builder.Append("): ");
            FunctionReturn!.Append(builder);
            return;
        }
        builder.Append(Name);
        if (Arguments.Count > 0)
        {
            builder.Append('<');
            AppendArguments(builder);
            builder.Append('>');
        }
        if (IsNullable)
            builder.Append('?');
    }

    private void AppendArguments(StringBuilder builder)
    {
        for (int index = 0; index < Arguments.Count; index++)
        {
            if (index > 0)
                builder.Append(", ");
            Arguments[index].Append(builder);
        }
    }
}

/// <summary>Parsing, substitution and unification over canonical type names, for simple generics.</summary>
internal static class GenericTypeNames
{
    /// <summary>Parses a canonical type name; returns null for text that is not one.</summary>
    public static TypeShape? TryParse(string typeName)
    {
        int index = 0;
        TypeShape? shape = ParseType(typeName, ref index);
        SkipSpaces(typeName, ref index);
        return shape is not null && index == typeName.Length ? shape : null;
    }

    /// <summary>The name a generic instance is declared under, without its arguments or nullable suffix.</summary>
    public static string GetBaseName(string typeName)
    {
        string nonNullable = FletTypeFacts.GetNonNullableTypeName(typeName);
        int genericStart = nonNullable.IndexOf('<');
        return genericStart > 0 ? nonNullable[..genericStart] : nonNullable;
    }

    /// <summary>The type arguments written on a generic instance, or an empty list.</summary>
    public static IReadOnlyList<string> GetTypeArguments(string typeName)
    {
        TypeShape? shape = TryParse(typeName);
        return shape is null || shape.IsFunction
            ? []
            : shape.Arguments.Select(argument => argument.ToString()).ToArray();
    }

    /// <summary>Replaces every parameter named in <paramref name="arguments"/> by its argument.</summary>
    /// <remarks>
    /// A nullable use of a parameter bound to a nullable argument stays singly nullable: <c>T?</c> with
    /// <c>T = Int?</c> is <c>Int?</c>, never <c>Int??</c>.
    /// </remarks>
    public static string Substitute(string typeName, IReadOnlyDictionary<string, string> arguments)
    {
        if (arguments.Count == 0)
            return typeName;
        TypeShape? shape = TryParse(typeName);
        return shape is null ? typeName : Substitute(shape, arguments).ToString();
    }

    private static TypeShape Substitute(TypeShape shape, IReadOnlyDictionary<string, string> arguments)
    {
        if (shape.IsSimpleName && arguments.TryGetValue(shape.Name, out string? replacement))
        {
            TypeShape? replacementShape = TryParse(replacement);
            if (replacementShape is null)
                return shape;
            return shape.IsNullable ? replacementShape.WithNullable(true) : replacementShape;
        }
        if (shape.Arguments.Count == 0 && !shape.IsFunction)
            return shape;
        return shape with
        {
            Arguments = shape.Arguments.Select(argument => Substitute(argument, arguments)).ToArray(),
            FunctionReturn = shape.FunctionReturn is null ? null : Substitute(shape.FunctionReturn, arguments)
        };
    }

    /// <summary>Whether a type mentions any of the given parameter names.</summary>
    public static bool Mentions(string typeName, IReadOnlyCollection<string> parameters)
    {
        if (parameters.Count == 0)
            return false;
        TypeShape? shape = TryParse(typeName);
        return shape is not null && Mentions(shape, parameters);
    }

    public static bool Mentions(TypeShape shape, IReadOnlyCollection<string> parameters) =>
        shape.IsSimpleName && parameters.Contains(shape.Name) ||
        shape.Arguments.Any(argument => Mentions(argument, parameters)) ||
        shape.FunctionReturn is not null && Mentions(shape.FunctionReturn, parameters);

    /// <summary>
    /// Lines a declared type up against an actual one and records, for each parameter met, the actual type found
    /// in its position. Nothing is recorded where the two shapes diverge: the caller's assignability check reports
    /// that mismatch with its usual message.
    /// </summary>
    public static void Unify(
        string declaredType,
        string actualType,
        IReadOnlyCollection<string> parameters,
        Dictionary<string, List<string>> observations)
    {
        TypeShape? declared = TryParse(declaredType);
        TypeShape? actual = TryParse(actualType);
        if (declared is not null && actual is not null)
            Unify(declared, actual, parameters, observations);
    }

    private static void Unify(
        TypeShape declared,
        TypeShape actual,
        IReadOnlyCollection<string> parameters,
        Dictionary<string, List<string>> observations)
    {
        if (declared.IsSimpleName && parameters.Contains(declared.Name))
        {
            if (declared.IsNullable && actual.Name == FletTypeFacts.Null && actual.IsSimpleName)
                return;
            TypeShape observed = declared.IsNullable ? actual.WithNullable(false) : actual;
            if (!observations.TryGetValue(declared.Name, out List<string>? found))
                observations[declared.Name] = found = [];
            found.Add(observed.ToString());
            return;
        }
        if (declared.IsFunction != actual.IsFunction || declared.Arguments.Count != actual.Arguments.Count)
            return;
        if (!declared.IsFunction && !string.Equals(declared.Name, actual.Name, StringComparison.Ordinal))
            return;
        for (int index = 0; index < declared.Arguments.Count; index++)
            Unify(declared.Arguments[index], actual.Arguments[index], parameters, observations);
        if (declared.FunctionReturn is not null)
            Unify(declared.FunctionReturn, actual.FunctionReturn!, parameters, observations);
    }

    private static TypeShape? ParseType(string text, ref int index)
    {
        SkipSpaces(text, ref index);
        int nameStart = index;
        if (index >= text.Length || !IsNameStart(text[index]))
            return null;
        while (index < text.Length && (IsNamePart(text[index]) ||
                   text[index] == '.' && index + 1 < text.Length && IsNameStart(text[index + 1])))
        {
            index++;
        }
        string name = text[nameStart..index];
        if (name == "fun" && index < text.Length && text[index] == '(')
        {
            index++;
            List<TypeShape>? parameters = ParseList(text, ref index, ')');
            if (parameters is null)
                return null;
            SkipSpaces(text, ref index);
            if (index >= text.Length || text[index] != ':')
                return null;
            index++;
            TypeShape? result = ParseType(text, ref index);
            return result is null ? null : new TypeShape("fun", parameters, false, result);
        }

        List<TypeShape> arguments = [];
        SkipSpaces(text, ref index);
        if (index < text.Length && text[index] == '<')
        {
            index++;
            List<TypeShape>? parsed = ParseList(text, ref index, '>');
            if (parsed is null || parsed.Count == 0)
                return null;
            arguments = parsed;
        }
        SkipSpaces(text, ref index);
        bool nullable = false;
        if (index < text.Length && text[index] == '?')
        {
            nullable = true;
            index++;
        }
        return new TypeShape(name, arguments, nullable);
    }

    private static List<TypeShape>? ParseList(string text, ref int index, char close)
    {
        List<TypeShape> items = [];
        SkipSpaces(text, ref index);
        if (index < text.Length && text[index] == close)
        {
            index++;
            return items;
        }
        while (true)
        {
            TypeShape? item = ParseType(text, ref index);
            if (item is null)
                return null;
            items.Add(item);
            SkipSpaces(text, ref index);
            if (index < text.Length && text[index] == ',')
            {
                index++;
                continue;
            }
            if (index < text.Length && text[index] == close)
            {
                index++;
                return items;
            }
            return null;
        }
    }

    private static void SkipSpaces(string text, ref int index)
    {
        while (index < text.Length && text[index] == ' ')
            index++;
    }

    private static bool IsNameStart(char value) => char.IsLetter(value) || value == '_';

    private static bool IsNamePart(char value) => char.IsLetterOrDigit(value) || value == '_';
}
