using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The documentation site's coverage matrix (<c>Site/coverage</c>): every feature found in the plans, documents,
/// handovers and commit history has a home page, every page exists or is listed as still to write, and every written
/// page declares the features it documents in its <c>// covers:</c> lines. See <c>Site/coverage/README.md</c>.
/// </summary>
public sealed class SiteCoverageTests
{
    private static readonly string[] Statuses = ["main", "branch", "partial", "planned", "superseded", "removed"];
    private static readonly Regex Covers = new(@"^\s*//\s*covers:(?<ids>.*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private sealed record Feature(string Id, string Page, string Status, string[] Also);

    [Fact]
    public void EveryFeatureHasAHomePageThatTheSiteHas()
    {
        HashSet<string> pages = Pages();
        List<string> problems = [];
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (Feature feature in Features())
        {
            if (!ids.Add(feature.Id))
                problems.Add($"{feature.Id}: listed twice");
            if (feature.Page.Length == 0)
                problems.Add($"{feature.Id}: no page");
            else if (!pages.Contains(feature.Page))
                problems.Add($"{feature.Id}: page {feature.Page} is not in pages.tsv");
            foreach (string also in feature.Also.Where(also => !pages.Contains(also)))
                problems.Add($"{feature.Id}: also-page {also} is not in pages.tsv");
            if (!Statuses.Contains(feature.Status.Split(':')[0]))
                problems.Add($"{feature.Id}: unknown status '{feature.Status}'");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EveryPageIsWrittenAndCoversItsFeaturesOrIsStillToWrite()
    {
        string content = Path.Combine(Root(), "Site", "content", "en");
        HashSet<string> pending = Pending();
        Dictionary<string, List<string>> homes = Features().GroupBy(feature => feature.Page)
            .ToDictionary(group => group.Key, group => group.Select(feature => feature.Id).ToList(), StringComparer.Ordinal);
        HashSet<string> known = Features().Select(feature => feature.Id).ToHashSet(StringComparer.Ordinal);
        List<string> problems = [];
        foreach (string page in Pages())
        {
            string file = Path.Combine(content, page.Replace('/', Path.DirectorySeparatorChar) + ".fletx");
            bool written = File.Exists(file);
            if (pending.Contains(page))
            {
                if (written)
                    problems.Add($"{page}: written, remove it from pending.txt");
                continue;
            }
            if (!written)
            {
                problems.Add($"{page}: missing (write it, or list it in pending.txt)");
                continue;
            }
            HashSet<string> declared = Covers.Matches(File.ReadAllText(file))
                .SelectMany(match => match.Groups["ids"].Value.Split([' ', ',', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
                .ToHashSet(StringComparer.Ordinal);
            foreach (string id in homes.GetValueOrDefault(page, []).Where(id => !declared.Contains(id)))
                problems.Add($"{page}: does not cover {id}");
            foreach (string id in declared.Where(id => !known.Contains(id)))
                problems.Add($"{page}: covers {id}, which is not in features.jsonl");
        }
        foreach (string page in pending.Where(page => !Pages().Contains(page)))
            problems.Add($"pending.txt: {page} is not in pages.tsv");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static string Coverage(string name) => Path.Combine(Root(), "Site", "coverage", name);

    private static HashSet<string> Pages() => File.ReadAllLines(Coverage("pages.tsv")).Skip(1)
        .Where(line => line.Trim().Length > 0)
        .Select(line => line.Split('\t')[0])
        .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Pending() => File.ReadAllLines(Coverage("pending.txt"))
        .Select(line => line.Trim())
        .Where(line => line.Length > 0 && !line.StartsWith('#'))
        .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<Feature> Features()
    {
        foreach (string line in File.ReadLines(Coverage("features.jsonl")))
        {
            if (line.Trim().Length == 0)
                continue;
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement row = document.RootElement;
            string[] also = row.TryGetProperty("also", out JsonElement list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(item => item.GetString() ?? "").ToArray()
                : [];
            yield return new Feature(
                row.GetProperty("id").GetString() ?? "",
                row.TryGetProperty("page", out JsonElement page) ? page.GetString() ?? "" : "",
                row.GetProperty("status").GetString() ?? "",
                also);
        }
    }
}
