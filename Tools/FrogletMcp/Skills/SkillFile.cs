using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.LanguageServer.Mcp.Skills;

/// <summary>One generated section of a skill file: an id and its Markdown.</summary>
public sealed record SkillSection(string Id, string Content);

/// <summary>What became of each section when a skill file was regenerated.</summary>
public sealed record SkillMerge(
    string Text,
    IReadOnlyList<string> Regenerated,
    IReadOnlyList<string> KeptByHand,
    IReadOnlyList<string> Added);

/// <summary>
/// Writes a Markdown file made of generated sections without ever losing what a person wrote in it.
/// </summary>
/// <remarks>
/// <para>
/// Each generated section sits between <c>&lt;!-- frog:begin ID sha256:HASH --&gt;</c> and
/// <c>&lt;!-- frog:end ID --&gt;</c>, where HASH is the hash of the content frog wrote. On the next run a section
/// whose content still has that hash is regenerated; one whose content changed was edited by hand and is
/// kept exactly as it is. Text outside the markers is never touched, and a section missing from the file is
/// added back after the sections that precede it. Emptying a section (markers kept) is how to drop it for good.
/// </para>
/// <para>The YAML front matter is treated the same way, its hash recorded in the file's header comment.</para>
/// </remarks>
public static partial class SkillFile
{
    private const string FrontMatterId = "front-matter";

    [GeneratedRegex(@"<!-- frog:begin (?<id>[a-z][a-z0-9-]*) sha256:(?<hash>[0-9a-f]+) -->\n(?<content>.*?)\n?<!-- frog:end \k<id> -->",
        RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SectionPattern();

    [GeneratedRegex(@"<!-- frog:skill front-matter sha256:(?<hash>[0-9a-f]+)", RegexOptions.CultureInvariant)]
    private static partial Regex FrontMatterHashPattern();

    public static string Hash(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(content).TrimEnd('\n'))))[..16];

    public static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The file as frog writes it from scratch.</summary>
    public static string Render(string frontMatter, string header, IReadOnlyList<SkillSection> sections)
    {
        StringBuilder text = new();
        AppendFrontMatter(text, frontMatter, header);
        foreach (SkillSection section in sections)
        {
            text.Append('\n');
            AppendSection(text, section);
        }
        return text.ToString();
    }

    /// <summary>Regenerates <paramref name="existing"/>, keeping hand-edited sections and every line outside the markers.</summary>
    public static SkillMerge Merge(string existing, string frontMatter, string header, IReadOnlyList<SkillSection> sections)
    {
        string text = Normalize(existing);
        List<string> regenerated = [];
        List<string> kept = [];
        List<string> added = [];

        // Front matter: replaced only when it is still what frog wrote last time.
        string body = text;
        string? currentFrontMatter = null;
        if (text.StartsWith("---\n", StringComparison.Ordinal))
        {
            int close = text.IndexOf("\n---\n", 4, StringComparison.Ordinal);
            if (close >= 0)
            {
                currentFrontMatter = text[..(close + 5)];
                body = text[(close + 5)..];
            }
        }
        Match recorded = FrontMatterHashPattern().Match(body);
        bool frontMatterEdited = currentFrontMatter is not null &&
                                 (!recorded.Success || recorded.Groups["hash"].Value != Hash(currentFrontMatter));
        string frontMatterToWrite = frontMatterEdited ? currentFrontMatter! : frontMatter;
        (frontMatterEdited ? kept : regenerated).Add(FrontMatterId);

        // Body: the frog header comment is regenerated (it carries the front matter's hash), sections merged.
        body = Regex.Replace(body, @"\A\n*<!-- frog:skill [^\n]*-->\n", "", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        Dictionary<string, SkillSection> wanted = sections.ToDictionary(section => section.Id, StringComparer.Ordinal);
        HashSet<string> present = new(StringComparer.Ordinal);
        string merged = SectionPattern().Replace(body, match =>
        {
            string id = match.Groups["id"].Value;
            present.Add(id);
            string content = match.Groups["content"].Value;
            bool untouched = Hash(content) == match.Groups["hash"].Value;
            if (!wanted.TryGetValue(id, out SkillSection? section) || !untouched)
            {
                // A section frog no longer writes, or one a person edited: left exactly as it is.
                kept.Add(id);
                return match.Value;
            }
            regenerated.Add(id);
            StringBuilder replacement = new();
            AppendSection(replacement, section);
            return replacement.ToString().TrimEnd('\n');
        });

        // Sections the file does not have yet go after the last section that precedes them, or at the end.
        for (int index = 0; index < sections.Count; index++)
        {
            SkillSection section = sections[index];
            if (present.Contains(section.Id))
                continue;
            StringBuilder insertion = new();
            AppendSection(insertion, section);
            string anchor = sections.Take(index).Reverse().Select(previous => previous.Id)
                .FirstOrDefault(present.Contains) ?? "";
            int at = anchor.Length == 0 ? -1 : merged.IndexOf($"<!-- frog:end {anchor} -->", StringComparison.Ordinal);
            if (at < 0)
            {
                merged = merged.TrimEnd('\n') + "\n\n" + insertion;
            }
            else
            {
                int end = at + $"<!-- frog:end {anchor} -->".Length;
                merged = merged[..end] + "\n\n" + insertion.ToString().TrimEnd('\n') + merged[end..];
            }
            present.Add(section.Id);
            added.Add(section.Id);
        }

        StringBuilder result = new();
        AppendFrontMatter(result, frontMatterToWrite, header);
        string rest = merged.TrimStart('\n');
        if (rest.Length > 0)
            result.Append('\n').Append(rest);
        if (!result.ToString().EndsWith('\n'))
            result.Append('\n');
        return new SkillMerge(result.ToString(), regenerated, kept, added);
    }

    private static void AppendFrontMatter(StringBuilder text, string frontMatter, string header)
    {
        string normalized = Normalize(frontMatter);
        if (!normalized.EndsWith('\n'))
            normalized += "\n";
        text.Append(normalized);
        text.Append($"<!-- frog:skill front-matter sha256:{Hash(normalized)} — {header} -->\n");
    }

    private static void AppendSection(StringBuilder text, SkillSection section)
    {
        string content = Normalize(section.Content).TrimEnd('\n');
        text.Append($"<!-- frog:begin {section.Id} sha256:{Hash(content)} -->\n");
        text.Append(content).Append('\n');
        text.Append($"<!-- frog:end {section.Id} -->\n");
    }
}
