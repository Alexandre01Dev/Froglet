using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.LanguageServer.Mcp.Explain;

/// <summary>
/// The paragraphs of <c>FROGLET_SPEC.md</c> that cite each diagnostic code. The specification travels inside
/// the assembly, so a standalone <c>frog</c> can quote it.
/// </summary>
public static partial class SpecificationIndex
{
    private const string ResourceName = "Froglet.LanguageServer.Mcp.FROGLET_SPEC.md";
    private const int MaxExcerptLength = 900;

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<SpecificationExcerpt>>> ByCode = new(Build);

    [GeneratedRegex(@"\b(FLETC|FLETIL|FLET|FROG)[0-9]{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>The excerpts citing <paramref name="code"/>, at most <paramref name="limit"/>, in document order.</summary>
    public static IReadOnlyList<SpecificationExcerpt> Excerpts(string code, int limit = 3) =>
        ByCode.Value.TryGetValue(code, out IReadOnlyList<SpecificationExcerpt>? excerpts)
            ? excerpts.Take(limit).ToArray()
            : [];

    private static IReadOnlyDictionary<string, IReadOnlyList<SpecificationExcerpt>> Build()
    {
        string? text = ReadSpecification();
        Dictionary<string, List<SpecificationExcerpt>> found = new(StringComparer.Ordinal);
        if (text is null)
            return new Dictionary<string, IReadOnlyList<SpecificationExcerpt>>();

        string section = "Froglet specification";
        StringBuilder paragraph = new();
        bool inCode = false;

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                inCode = !inCode;
                continue;
            }
            if (inCode)
                continue;
            if (line.StartsWith('#'))
            {
                Flush();
                section = line.TrimStart('#').Trim();
                continue;
            }
            if (line.Trim().Length == 0)
            {
                Flush();
                continue;
            }
            // A list item starts a paragraph of its own: one item usually explains one rule.
            if (paragraph.Length > 0 && Regex.IsMatch(line, @"^\s*([-*]|\d+\.)\s", RegexOptions.NonBacktracking))
                Flush();
            if (paragraph.Length > 0)
                paragraph.Append(' ');
            paragraph.Append(line.Trim());
        }
        Flush();

        return found.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<SpecificationExcerpt>)pair.Value,
            StringComparer.Ordinal);

        void Flush()
        {
            if (paragraph.Length == 0)
                return;
            string content = paragraph.ToString();
            paragraph.Clear();
            foreach (string code in CodePattern().Matches(content).Select(match => match.Value).Distinct())
            {
                if (!found.TryGetValue(code, out List<SpecificationExcerpt>? list))
                    found[code] = list = [];
                list.Add(new SpecificationExcerpt(section, Around(content, code)));
            }
        }
    }

    /// <summary>The paragraph, or the part of it around the first mention when it is long.</summary>
    private static string Around(string paragraph, string code)
    {
        if (paragraph.Length <= MaxExcerptLength)
            return paragraph;
        int at = paragraph.IndexOf(code, StringComparison.Ordinal);
        int start = Math.Max(0, at - MaxExcerptLength / 2);
        // Start on a word, end on a word.
        if (start > 0)
        {
            int space = paragraph.IndexOf(' ', start);
            start = space < 0 || space > at ? start : space + 1;
        }
        int end = Math.Min(paragraph.Length, start + MaxExcerptLength);
        if (end < paragraph.Length)
        {
            int space = paragraph.LastIndexOf(' ', end);
            end = space > at ? space : end;
        }
        return (start > 0 ? "… " : "") + paragraph[start..end] + (end < paragraph.Length ? " …" : "");
    }

    private static string? ReadSpecification()
    {
        using Stream? stream = typeof(SpecificationIndex).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
            return null;
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
