using System.Text;

namespace Froglet.Bytecode;

/// <summary>
/// Reading the bytecode name of an overload (FROGLET_SPEC.md §10, "Named constructors and disjoint overloads").
/// </summary>
/// <remarks>
/// A function, method or constructor declared once keeps its plain name. A member of an overload set is named by
/// its Froglet parameter types — <c>describe(String)</c>, <c>Point.init(Float,Float)</c>, <c>area(Any)</c> — and
/// backends that need an identifier (C library symbols, JavaScript bindings) derive a readable, stable suffix
/// from that name rather than from a declaration order or an id.
/// </remarks>
public static class FletOverloadNames
{
    /// <summary>Whether <paramref name="name"/> is the name of an overload: it carries its parameter types.</summary>
    public static bool IsOverloadName(string name) => name.EndsWith(')') && name.Contains('(');

    /// <summary>The name without its parameter types: <c>Point.init(Float,Float)</c> becomes <c>Point.init</c>.</summary>
    public static string SourceName(string name)
    {
        int open = name.IndexOf('(');
        return open < 0 ? name : name[..open];
    }

    /// <summary>
    /// The suffix an identifier for this overload carries: the parameter types in lower case, each reduced to
    /// letters and digits and joined by underscores. <c>area(Circle)</c> is <c>circle</c>,
    /// <c>place(Int,String)</c> is <c>int_string</c>, <c>sum(List&lt;Int&gt;)</c> is <c>list_int</c>, and
    /// <c>reset()</c> is <c>none</c>. Null for a name that is not an overload's.
    /// </summary>
    public static string? ReadableSuffix(string name)
    {
        if (!IsOverloadName(name))
            return null;
        int open = name.IndexOf('(');
        string parameters = name[(open + 1)..^1];
        if (parameters.Length == 0)
            return "none";

        StringBuilder suffix = new(parameters.Length);
        bool separator = false;
        foreach (char character in parameters)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                if (separator && suffix.Length > 0)
                    suffix.Append('_');
                suffix.Append(char.ToLowerInvariant(character));
                separator = false;
            }
            else
            {
                separator = true;
            }
        }
        return suffix.ToString();
    }

    /// <summary>
    /// An identifier for <paramref name="name"/>: the source name, plus the readable suffix when it is an overload's.
    /// <c>area(Circle)</c> becomes <c>area_circle</c>; <c>Point.polar(Float,Float)</c> becomes
    /// <c>Point_polar_float_float</c>.
    /// </summary>
    public static string ReadableIdentifier(string name)
    {
        string source = SourceName(name).Replace('.', '_');
        return ReadableSuffix(name) is { } suffix ? $"{source}_{suffix}" : source;
    }
}
