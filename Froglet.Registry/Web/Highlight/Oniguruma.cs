using System.Globalization;
using System.Text;

namespace Froglet.Registry.Web.Highlight;

/// <summary>
/// TextMate grammars are written for Oniguruma (Ruby syntax); the registry runs them on .NET's Regex, always with a
/// match timeout. <see cref="Translate"/> rewrites the constructs the two read differently, and refuses (null) the ones
/// .NET has no equivalent for: the rule using such a pattern is left out of the grammar, which colours less and fails
/// nothing. What is rewritten:
/// <list type="bullet">
/// <item>groups are numbered as Oniguruma numbers them, named or not, in the order they open (.NET numbers named
/// groups after the others): a named group becomes a plain one and <c>\k&lt;name&gt;</c> its number, so the grammar's
/// captures and its end patterns' <c>\1</c> name the same groups;</item>
/// <item>a subroutine call <c>\g&lt;name&gt;</c> (a group used again, often recursively: nested brackets, generic
/// types) is replaced by a copy of the group, two levels deep, past which it never matches;</item>
/// <item><c>\h</c>, <c>\H</c>, <c>\x{...}</c>, <c>\R</c>, <c>\p{Alpha}</c>-like names, POSIX classes, nested classes
/// (joined: .NET has no union), <c>{,n}</c>, <c>(?m)</c> (dot-all, .NET's <c>s</c>); possessive quantifiers lose their
/// <c>+</c> (the match is the same or longer); <c>$</c> matches before the line's "\n", not after it.</item>
/// </list>
/// Kept as .NET reads them, which is Oniguruma's reading on one line: <c>^</c> at the line's start; <c>\G</c> where
/// the search starts, which the tokenizer uses only at the open rule's anchor (<see cref="Pattern.Unanchored"/>).
/// </summary>
public static class Oniguruma
{
    /// <summary>How deep a subroutine call is copied into itself.</summary>
    private const int SubroutineDepth = 2;

    /// <summary>A pattern grown past this by its subroutine copies is refused.</summary>
    private const int MaxInlinedLength = 64 * 1024;

    private const char NameStart = '';
    private const char NameEnd = '';

    private sealed class State
    {
        public int Groups;
        public readonly Dictionary<string, int> Names = new(StringComparer.Ordinal);
        public bool Extended;
        public bool AnchorFails;
    }

    /// <summary>
    /// The pattern in .NET syntax, or null when it uses a construct .NET cannot express. With <paramref name="anchorFails"/>,
    /// <c>G</c> never matches: the search does not start where the open rule began (vscode-textmate does the same).
    /// </summary>
    public static string? Translate(string pattern, bool anchorFails = false)
    {
        if (Inline(pattern) is not { } inlined)
            return null;
        State state = new() { AnchorFails = anchorFails };
        StringBuilder output = new(inlined.Length + 16);
        int index = 0;
        while (index < inlined.Length)
        {
            char c = inlined[index];
            if (c == '\\')
            {
                if (!Escape(inlined, ref index, output, inClass: false, state))
                    return null;
                continue;
            }
            if (c == '[')
            {
                if (!Class(inlined, ref index, output, state))
                    return null;
                continue;
            }
            if (c == '(')
            {
                if (index + 1 < inlined.Length && inlined[index + 1] == '?')
                {
                    if (!Group(inlined, ref index, output, state))
                        return null;
                    continue;
                }
                state.Groups++;
                output.Append('(');
                index++;
                continue;
            }
            if (c == '#' && state.Extended)
            {
                int end = inlined.IndexOf('\n', index);
                end = end < 0 ? inlined.Length : end;
                output.Append(inlined, index, end - index);
                index = end;
                continue;
            }
            if (c == '{' && Quantifier(inlined, ref index, output))
            {
                Possessive(inlined, ref index);
                continue;
            }
            if (c == '$')
            {
                // The end of a line: before its "\n", or at the end of a text that has none (a capture scanned on its
                // own). Not after the "\n" each line ends with, where .NET's $ would also match.
                output.Append(@"(?:(?=\n)|(?<!\n)\z)");
                index++;
                continue;
            }
            output.Append(c);
            index++;
            if (c is '*' or '+' or '?')
                Possessive(inlined, ref index);
        }
        return Names(output.ToString(), state);
    }

    /// <summary>A possessive quantifier's '+' (a++, a*+, a?+, a{2}+) dropped: .NET has none.</summary>
    private static void Possessive(string pattern, ref int index)
    {
        if (index < pattern.Length && pattern[index] == '+')
            index++;
    }

    /// <summary>A brace quantifier ({n}, {n,}, {n,m}, and {,m}, which .NET would read as text), or false for a literal brace.</summary>
    private static bool Quantifier(string pattern, ref int index, StringBuilder output)
    {
        int close = pattern.IndexOf('}', index);
        if (close < 0)
            return false;
        string inside = pattern[(index + 1)..close];
        int comma = inside.IndexOf(',');
        string low = comma < 0 ? inside : inside[..comma];
        string high = comma < 0 ? "" : inside[(comma + 1)..];
        if (inside.Length == 0 || !low.All(char.IsAsciiDigit) || !high.All(char.IsAsciiDigit) || low.Length == 0 && high.Length == 0)
            return false;
        output.Append('{').Append(low.Length == 0 ? "0" : low);
        if (comma >= 0)
            output.Append(',').Append(high);
        output.Append('}');
        index = close + 1;
        return true;
    }

    /// <summary>A group's opening "(?...": named groups numbered, options translated (m is s), refused kinds.</summary>
    private static bool Group(string pattern, ref int index, StringBuilder output, State state)
    {
        int at = index + 2;
        if (at >= pattern.Length)
            return false;
        char kind = pattern[at];
        if (kind == '~')                         // absent operator
            return false;
        if (kind == '#')
        {
            int close = pattern.IndexOf(')', at);
            if (close < 0)
                return false;
            index = close + 1;                   // a comment: dropped
            return true;
        }
        if (kind is ':' or '=' or '!' or '>' || kind == '<' && at + 1 < pattern.Length && pattern[at + 1] is '=' or '!')
        {
            output.Append("(?").Append(kind);
            index = at + 1;
            return true;
        }
        if (kind is '<' or '\'')                 // a named group: numbered where it opens, as Oniguruma does
        {
            int close = pattern.IndexOf(kind == '<' ? '>' : '\'', at + 1);
            if (close < 0)
                return false;
            state.Groups++;
            state.Names[pattern[(at + 1)..close]] = state.Groups;
            output.Append('(');
            index = close + 1;
            return true;
        }
        // Options: (?imx-imx) or (?imx-imx:...).
        int end = at;
        StringBuilder options = new();
        bool off = false;
        while (end < pattern.Length && pattern[end] is 'i' or 'm' or 'x' or '-' or 's')
        {
            char option = pattern[end];
            if (option == '-')
                off = true;
            else if (option == 'x')
                state.Extended = !off;
            options.Append(option switch { 'm' => 's', 's' => 'm', _ => option });
            end++;
        }
        if (end >= pattern.Length || pattern[end] is not (')' or ':'))
            return false;
        output.Append("(?").Append(options).Append(pattern[end]);
        index = end + 1;
        return true;
    }

    /// <summary>Each \k&lt;name&gt; written as its group's number, once every group is numbered.</summary>
    private static string? Names(string translated, State state)
    {
        StringBuilder output = new(translated.Length);
        int index = 0;
        while (index < translated.Length)
        {
            int start = translated.IndexOf(NameStart, index);
            if (start < 0)
            {
                output.Append(translated, index, translated.Length - index);
                break;
            }
            int end = translated.IndexOf(NameEnd, start);
            if (!state.Names.TryGetValue(translated[(start + 1)..end], out int group))
                return null;
            output.Append(translated, index, start - index).Append("(?:\\").Append(group.ToString(CultureInfo.InvariantCulture)).Append(')');
            index = end + 1;
        }
        return output.ToString();
    }

    /// <summary>A character class, nested classes joined into one (.NET has no union), POSIX names spelt out.</summary>
    private static bool Class(string pattern, ref int index, StringBuilder output, State state)
    {
        index++;
        bool negated = index < pattern.Length && pattern[index] == '^';
        if (negated)
            index++;
        StringBuilder body = new();
        if (!ClassBody(pattern, ref index, body, state))
            return false;
        output.Append('[');
        if (negated)
            output.Append('^');
        output.Append(body).Append(']');
        return true;
    }

    private static bool ClassBody(string pattern, ref int index, StringBuilder body, State state)
    {
        bool first = true;
        while (index < pattern.Length)
        {
            char c = pattern[index];
            if (c == ']' && !first)
            {
                index++;
                return true;
            }
            if (c == ']' && first)
            {
                body.Append("\\]");              // "[]a]": the first ']' is literal
                index++;
                first = false;
                continue;
            }
            first = false;
            if (c == '\\')
            {
                if (!Escape(pattern, ref index, body, inClass: true, state))
                    return false;
                continue;
            }
            if (c == '&' && index + 1 < pattern.Length && pattern[index + 1] == '&')
                return false;                    // intersection
            if (c == '[')
            {
                if (index + 1 < pattern.Length && pattern[index + 1] == ':')
                {
                    int close = pattern.IndexOf(":]", index + 2, StringComparison.Ordinal);
                    if (close < 0)
                        return false;
                    string name = pattern[(index + 2)..close];
                    if (name.StartsWith('^') || Posix(name) is not { } set)
                        return false;
                    body.Append(set);
                    index = close + 2;
                    continue;
                }
                index++;
                if (index < pattern.Length && pattern[index] == '^')
                    return false;                // a negated class inside a class: no union of it in .NET
                if (!ClassBody(pattern, ref index, body, state))
                    return false;
                continue;
            }
            if (c == '-' && index + 1 < pattern.Length && pattern[index + 1] == '[')
            {
                body.Append("\\-");              // .NET reads "-[" as a subtraction
                index++;
                continue;
            }
            body.Append(c);
            index++;
        }
        return false;
    }

    private static string? Posix(string name) => name switch
    {
        "alpha" => @"\p{L}\p{M}",
        "alnum" => @"\p{L}\p{M}\p{Nd}",
        "digit" => @"0-9",
        "xdigit" => @"0-9A-Fa-f",
        "upper" => @"\p{Lu}",
        "lower" => @"\p{Ll}",
        "space" => @"\s",
        "blank" => @" \t",
        "punct" => @"\p{P}\p{S}",
        "word" => @"\w",
        "cntrl" => @"\p{Cc}",
        "print" => @"\P{C}",
        "graph" => @"\p{L}\p{M}\p{N}\p{P}\p{S}",
        "ascii" => @"\x00-\x7F",
        _ => null,
    };

    private static string? Property(string name) => name.ToLowerInvariant() switch
    {
        "alpha" => @"\p{L}\p{M}",
        "alnum" => @"\p{L}\p{M}\p{Nd}",
        "digit" => @"\p{Nd}",
        "upper" => @"\p{Lu}",
        "lower" => @"\p{Ll}",
        "space" => @"\s",
        "word" => @"\w",
        "punct" => @"\p{P}",
        "xdigit" => @"0-9A-Fa-f",
        "print" => @"\P{C}",
        "cntrl" => @"\p{Cc}",
        _ => null,
    };

    /// <summary>An escape: \h and \H (hex digits), \x{...}, \p{Alpha}-like names, \R, \k&lt;name&gt;; \g left after
    /// <see cref="Inline"/> never matches; \K and \X refused.</summary>
    private static bool Escape(string pattern, ref int index, StringBuilder output, bool inClass, State state)
    {
        if (index + 1 >= pattern.Length)
            return false;
        char e = pattern[index + 1];
        index += 2;
        switch (e)
        {
            case 'h':
                output.Append(inClass ? "0-9A-Fa-f" : "[0-9A-Fa-f]");
                return true;
            case 'H':
                if (inClass)
                    return false;
                output.Append("[^0-9A-Fa-f]");
                return true;
            case 'R':
                if (inClass)
                    return false;
                output.Append(@"(?:\r\n|\n|\r)");
                return true;
            case 'g' when !inClass && index < pattern.Length && pattern[index] is '<' or '\'':
            {
                // A call left past the copies' depth, or to the whole pattern: what never matches, so the pattern's
                // other alternatives still do ("[a]", where Oniguruma would also take "[[[a]]]").
                int close = pattern.IndexOf(pattern[index] == '<' ? '>' : '\'', index + 1);
                if (close < 0)
                    return false;
                index = close + 1;
                output.Append("(?:(?!))");
                return true;
            }
            case 'g' or 'K' or 'X' or 'y' or 'Y' or 'O' or 'N':
                return false;
            case 'x' when index < pattern.Length && pattern[index] == '{':
            {
                int close = pattern.IndexOf('}', index);
                if (close < 0 || !int.TryParse(pattern.AsSpan(index + 1, close - index - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                    return false;
                index = close + 1;
                if (code > 0xFFFF)
                    return false;
                output.Append("\\u").Append(code.ToString("X4", CultureInfo.InvariantCulture));
                return true;
            }
            case 'p' or 'P' when index < pattern.Length && pattern[index] == '{':
            {
                int close = pattern.IndexOf('}', index);
                if (close < 0)
                    return false;
                string name = pattern[(index + 1)..close];
                bool negated = e == 'P' || name.StartsWith('^');
                if (name.StartsWith('^'))
                    name = name[1..];
                index = close + 1;
                if (Property(name) is { } set)
                {
                    if (negated && inClass)
                        return false;
                    output.Append(inClass ? set : (negated ? "[^" : "[") + set + "]");
                    return true;
                }
                output.Append('\\').Append(negated ? 'P' : 'p').Append('{').Append(name).Append('}');
                return IsDotNetCategory(name);
            }
            case 'k' when !inClass && index < pattern.Length && pattern[index] is '<' or '\'':
            {
                int close = pattern.IndexOf(pattern[index] == '<' ? '>' : '\'', index + 1);
                if (close < 0)
                    return false;
                string name = pattern[(index + 1)..close];
                index = close + 1;
                if (name.Length == 0 || name.Contains('+') || name.Contains('-'))
                    return false;                // relative or level backreferences
                if (name.All(char.IsAsciiDigit))
                    output.Append("(?:\\").Append(name).Append(')');
                else
                    output.Append(NameStart).Append(name).Append(NameEnd);
                return true;
            }
            case 'G' when !inClass && state.AnchorFails:
                output.Append("(?!)");
                return true;
            case 'b' when inClass:
                output.Append(@"\b");
                return true;
            case 'A' or 'z' or 'Z' or 'G' or 'B' when inClass:
                return false;
            case '_':                            // Oniguruma reads an unknown escape of a symbol as the symbol
                output.Append('_');
                return true;
            default:
                output.Append('\\').Append(e);
                return true;
        }
    }

    private static readonly HashSet<string> Categories = new(StringComparer.Ordinal)
    {
        "L", "Lu", "Ll", "Lt", "Lm", "Lo", "M", "Mn", "Mc", "Me", "N", "Nd", "Nl", "No", "P", "Pc", "Pd", "Ps", "Pe", "Pi",
        "Pf", "Po", "S", "Sm", "Sc", "Sk", "So", "Z", "Zs", "Zl", "Zp", "C", "Cc", "Cf", "Cs", "Co", "Cn",
    };

    private static bool IsDotNetCategory(string name) => Categories.Contains(name) || name.StartsWith("Is", StringComparison.Ordinal);

    /// <summary>
    /// Each subroutine call to a named group, <c>\g&lt;name&gt;</c>, replaced by a copy of the group, its own groups made
    /// non-capturing so the numbers of the pattern's groups stay as they are; copied again inside the copies, to
    /// <see cref="SubroutineDepth"/>. Null when the pattern grows past <see cref="MaxInlinedLength"/>.
    /// </summary>
    private static string? Inline(string pattern)
    {
        if (!pattern.Contains("\\g", StringComparison.Ordinal))
            return pattern;
        Dictionary<string, string> bodies = Bodies(pattern);
        if (bodies.Count == 0)
            return pattern;
        string current = pattern;
        for (int level = 0; level < SubroutineDepth; level++)
        {
            StringBuilder output = new(current.Length * 2);
            bool replaced = false;
            int index = 0;
            int classDepth = 0;
            while (index < current.Length)
            {
                char c = current[index];
                if (c == '\\' && index + 1 < current.Length)
                {
                    if (classDepth == 0 && current[index + 1] == 'g' && index + 2 < current.Length && current[index + 2] is '<' or '\'')
                    {
                        int close = current.IndexOf(current[index + 2] == '<' ? '>' : '\'', index + 3);
                        if (close > 0 && bodies.TryGetValue(current[(index + 3)..close], out string? body))
                        {
                            output.Append("(?:").Append(body).Append(')');
                            index = close + 1;
                            replaced = true;
                            continue;
                        }
                    }
                    output.Append(c).Append(current[index + 1]);
                    index += 2;
                    continue;
                }
                if (c == '[')
                    classDepth++;
                else if (c == ']' && classDepth > 0)
                    classDepth--;
                output.Append(c);
                index++;
            }
            current = output.ToString();
            if (current.Length > MaxInlinedLength)
                return null;
            if (!replaced)
                break;
        }
        return current;
    }

    /// <summary>The text of each named group of the pattern, its own groups made non-capturing.</summary>
    private static Dictionary<string, string> Bodies(string pattern)
    {
        Dictionary<string, string> bodies = new(StringComparer.Ordinal);
        for (int index = 0; index < pattern.Length; index++)
        {
            if (pattern[index] == '\\')
            {
                index++;
                continue;
            }
            if (pattern[index] != '(' || index + 3 >= pattern.Length || pattern[index + 1] != '?' || pattern[index + 2] is not ('<' or '\'')
                || pattern[index + 3] is '=' or '!')
                continue;
            int close = pattern.IndexOf(pattern[index + 2] == '<' ? '>' : '\'', index + 3);
            if (close < 0)
                continue;
            if (End(pattern, close + 1) is not { } end)
                continue;
            bodies[pattern[(index + 3)..close]] = Uncaptured(pattern[(close + 1)..end]);
        }
        return bodies;
    }

    /// <summary>Where the group whose contents start at <paramref name="start"/> closes.</summary>
    private static int? End(string pattern, int start)
    {
        int depth = 0;
        int classDepth = 0;
        for (int index = start; index < pattern.Length; index++)
        {
            char c = pattern[index];
            if (c == '\\')
                index++;
            else if (c == '[')
                classDepth++;
            else if (c == ']' && classDepth > 0)
                classDepth--;
            else if (classDepth > 0)
                continue;
            else if (c == '(')
                depth++;
            else if (c == ')' && depth-- == 0)
                return index;
        }
        return null;
    }

    /// <summary>A pattern's capturing groups, named or not, made non-capturing.</summary>
    private static string Uncaptured(string pattern)
    {
        StringBuilder output = new(pattern.Length + 16);
        int classDepth = 0;
        for (int index = 0; index < pattern.Length; index++)
        {
            char c = pattern[index];
            if (c == '\\' && index + 1 < pattern.Length)
            {
                output.Append(c).Append(pattern[++index]);
                continue;
            }
            if (c == '[')
                classDepth++;
            else if (c == ']' && classDepth > 0)
                classDepth--;
            if (c == '(' && classDepth == 0)
            {
                if (index + 1 < pattern.Length && pattern[index + 1] != '?')
                {
                    output.Append("(?:");
                    continue;
                }
                if (index + 3 < pattern.Length && pattern[index + 2] is '<' or '\'' && pattern[index + 3] is not ('=' or '!'))
                {
                    int close = pattern.IndexOf(pattern[index + 2] == '<' ? '>' : '\'', index + 3);
                    if (close > 0)
                    {
                        output.Append("(?:");
                        index = close;
                        continue;
                    }
                }
            }
            output.Append(c);
        }
        return output.ToString();
    }
}
