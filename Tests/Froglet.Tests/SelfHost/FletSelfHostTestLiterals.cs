using System.Text;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The string literals of the C# test sources (Tests/Froglet.Tests), each a source file for the parity tests: the
/// inputs the tests feed the compiler, malformed ones included, so that syntax that only ever appears inside a C# test
/// string is still compared. Regular, verbatim and raw literals; interpolated ones are skipped; 8 characters or more;
/// deduplicated; none holding a zero character. Tests/Froglet.Tests/SelfHost is left out: its literals are the parity
/// harness's own. The exact C# meaning of each literal does not matter: any text is an input both compilers must agree
/// on.
/// </summary>
internal static class FletSelfHostTestLiterals
{
    /// <summary>
    /// Test files whose programs use a feature the port does not have yet, left out until it does: copy control
    /// (clone(), deepClone(), clone and readonly parameters, Read&lt;T&gt;; Docs/froglet/copy-control.md §6).
    /// </summary>
    private static readonly HashSet<string> NotYetPorted = new(StringComparer.Ordinal) { "CopyControlTests.cs" };

    public static List<string> Extract(string testsDirectory)
    {
        string selfHost = Path.Combine(testsDirectory, "SelfHost") + Path.DirectorySeparatorChar;
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> literals = [];
        foreach (string file in Directory.EnumerateFiles(testsDirectory, "*.cs", SearchOption.AllDirectories)
                     .OrderBy(file => file, StringComparer.Ordinal))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.StartsWith(selfHost, StringComparison.OrdinalIgnoreCase) ||
                NotYetPorted.Contains(Path.GetFileName(file)))
                continue;
            foreach (string literal in Literals(File.ReadAllText(file)))
            {
                if (literal.Length >= 8 && !literal.Contains('\0') && seen.Add(literal))
                    literals.Add(literal);
            }
        }
        return literals;
    }

    /// <summary>A lexical scan of C# text, good enough for test sources: comments and char literals are skipped.</summary>
    private static IEnumerable<string> Literals(string text)
    {
        int index = 0;
        while (index < text.Length)
        {
            char c = text[index];
            if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                while (index < text.Length && text[index] != '\n')
                    index++;
                continue;
            }
            if (c == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                int end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? text.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                index++;
                while (index < text.Length && text[index] != '\'')
                {
                    if (text[index] == '\\')
                        index++;
                    index++;
                }
                index++;
                continue;
            }

            bool interpolated = false, verbatim = false;
            int start = index;
            while (index < text.Length && (text[index] == '$' || text[index] == '@'))
            {
                if (text[index] == '$')
                    interpolated = true;
                else
                    verbatim = true;
                index++;
            }
            if (index >= text.Length || text[index] != '"')
            {
                index = start + 1;
                continue;
            }

            int quotes = 0;
            while (index + quotes < text.Length && text[index + quotes] == '"')
                quotes++;
            if (quotes >= 3)
            {
                int contentStart = index + quotes;
                int end = text.IndexOf(new string('"', quotes), contentStart, StringComparison.Ordinal);
                if (end < 0)
                    yield break;
                index = end + quotes;
                if (!interpolated)
                    yield return Raw(text[contentStart..end]);
                continue;
            }

            index++;
            StringBuilder value = new();
            while (index < text.Length)
            {
                char d = text[index];
                if (verbatim)
                {
                    if (d == '"')
                    {
                        if (index + 1 < text.Length && text[index + 1] == '"')
                        {
                            value.Append('"');
                            index += 2;
                            continue;
                        }
                        break;
                    }
                    value.Append(d);
                    index++;
                    continue;
                }
                if (d == '"' || d == '\n')
                    break;
                if (d == '\\' && index + 1 < text.Length)
                {
                    char escaped = text[index + 1];
                    index += 2;
                    switch (escaped)
                    {
                        case 'n': value.Append('\n'); break;
                        case 'r': value.Append('\r'); break;
                        case 't': value.Append('\t'); break;
                        case '0': value.Append('\0'); break;
                        case '\\': value.Append('\\'); break;
                        case '"': value.Append('"'); break;
                        case '\'': value.Append('\''); break;
                        case 'u':
                            if (index + 4 <= text.Length)
                            {
                                value.Append((char)Convert.ToInt32(text.Substring(index, 4), 16));
                                index += 4;
                            }
                            break;
                        default: value.Append('\\').Append(escaped); break;
                    }
                    continue;
                }
                value.Append(d);
                index++;
            }
            index++;
            if (!interpolated)
                yield return value.ToString();
        }
    }

    /// <summary>A raw literal's value: a multi-line one drops its first and last lines and the closing line's indentation.</summary>
    private static string Raw(string content)
    {
        if (!content.Contains('\n'))
            return content;
        List<string> lines = content.Replace("\r\n", "\n").Split('\n').ToList();
        string last = lines[^1];
        string indentation = last.Trim().Length == 0 ? last : "";
        lines.RemoveAt(0);
        if (lines.Count > 0)
            lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines.Select(line =>
            line.StartsWith(indentation, StringComparison.Ordinal) ? line[indentation.Length..] : line.TrimStart()));
    }
}
