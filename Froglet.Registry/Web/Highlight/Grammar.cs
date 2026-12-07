using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Registry.Web.Highlight;

/// <summary>A regular expression of a grammar, compiled once, with what the tokenizer needs to know of it.</summary>
public sealed partial class Pattern
{
    /// <summary>Every match of a grammar's pattern gives up after this long (a pattern that backtracks badly).</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(40);

    private static readonly ConcurrentDictionary<string, Pattern?> Cache = new(StringComparer.Ordinal);

    public required string Source { get; init; }
    public required Regex Regex { get; init; }
    /// <summary>Whether it uses \G, so a match found from one position cannot stand for another.</summary>
    public required bool Anchored { get; init; }
    /// <summary>
    /// The pattern with \G never matching, used when the search does not start where the open rule's begin ended (or
    /// where the last while matched): vscode-textmate's \G, which is not .NET's "where this search starts".
    /// </summary>
    public Regex Unanchored => unanchored ??= Anchored && Oniguruma.Translate(Source, anchorFails: true) is { } translated
        ? new Regex(translated, RegexOptions.CultureInvariant, MatchTimeout)
        : Regex;
    private Regex? unanchored;
    /// <summary>Whether it refers to the begin match's groups (\1...), so it is made again for each begin.</summary>
    public required bool HasBackReferences { get; init; }

    /// <summary>The pattern compiled, or null when .NET cannot read it (the rule using it is left out).</summary>
    public static Pattern? Of(string source) => Cache.GetOrAdd(source, Compile);

    /// <summary>An end or while pattern with the begin match's groups put in place of \1..\9.</summary>
    public static Pattern? WithGroups(string source, Match begin)
    {
        string resolved = BackReference().Replace(source, reference =>
        {
            int group = reference.Groups[1].Value[0] - '0';
            return group < begin.Groups.Count ? Regex.Escape(begin.Groups[group].Value) : "";
        });
        return Compile(resolved);
    }

    private static Pattern? Compile(string source)
    {
        string? translated = Oniguruma.Translate(source);
        if (translated is null)
            return null;
        try
        {
            return new Pattern
            {
                Source = source,
                Regex = new Regex(translated, RegexOptions.CultureInvariant, MatchTimeout),
                Anchored = source.Contains("\\G", StringComparison.Ordinal),
                HasBackReferences = BackReference().IsMatch(source),
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\\([1-9])")]
    private static partial Regex BackReference();
}

/// <summary>A rule of a TextMate grammar: a match, a begin/end or begin/while pair, or a list of includes.</summary>
public sealed class Rule
{
    public string? Name { get; set; }
    public string? ContentName { get; set; }
    public Pattern? Match { get; set; }
    public Pattern? Begin { get; set; }
    public string? End { get; set; }
    public string? While { get; set; }
    public Pattern? EndPattern { get; set; }
    public Pattern? WhilePattern { get; set; }
    public bool ApplyEndPatternLast { get; set; }
    public Dictionary<int, Rule>? Captures { get; set; }
    public Dictionary<int, Rule>? BeginCaptures { get; set; }
    public Dictionary<int, Rule>? EndCaptures { get; set; }
    public Dictionary<int, Rule>? WhileCaptures { get; set; }
    public List<Rule> Patterns { get; } = [];
    public string? Include { get; set; }
    public required Grammar Grammar { get; init; }
    public Dictionary<string, Rule>? Repository { get; set; }
    public Rule? Parent { get; set; }
    /// <summary>A rule whose pattern .NET cannot read, or which names nothing it can match: skipped.</summary>
    public bool Broken { get; set; }

    public bool IsBeginEnd => Begin is not null && End is not null;
    public bool IsBeginWhile => Begin is not null && While is not null;
}

/// <summary>
/// A TextMate grammar read from its JSON (tmLanguage.json). Patterns are compiled when the grammar is read;
/// <see cref="Unreadable"/> counts the ones .NET cannot read, whose rules are dropped.
/// </summary>
public sealed class Grammar
{
    public required string ScopeName { get; init; }
    public Rule Root { get; private set; } = null!;
    public int Unreadable => UnreadablePatterns.Count;
    /// <summary>The patterns .NET could not read (their rules left out), for tests and diagnostics.</summary>
    public List<string> UnreadablePatterns { get; } = [];
    public int Patterns { get; private set; }

    public static Grammar Read(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        JsonElement root = document.RootElement;
        Grammar grammar = new() { ScopeName = root.GetProperty("scopeName").GetString()! };
        grammar.Root = grammar.RuleOf(root, null);
        return grammar;
    }

    private Rule RuleOf(JsonElement element, Rule? parent)
    {
        Rule rule = new() { Grammar = this, Parent = parent };
        if (element.ValueKind != JsonValueKind.Object)
        {
            rule.Broken = true;
            return rule;
        }
        if (element.TryGetProperty("repository", out JsonElement repository) && repository.ValueKind == JsonValueKind.Object)
        {
            rule.Repository = new Dictionary<string, Rule>(StringComparer.Ordinal);
            foreach (JsonProperty entry in repository.EnumerateObject())
                rule.Repository[entry.Name] = RuleOf(entry.Value, rule);
        }
        rule.Name = Text(element, "name");
        rule.ContentName = Text(element, "contentName");
        rule.Include = Text(element, "include");
        if (Text(element, "match") is { } match)
            rule.Match = Compile(match, rule);
        if (Text(element, "begin") is { } begin)
        {
            rule.Begin = Compile(begin, rule);
            rule.End = Text(element, "end");
            rule.While = Text(element, "while");
            if (rule.End is null && rule.While is null)
                rule.Broken = true;
            if (rule.End is { } end && !BackReferenced(end))
                rule.EndPattern = Compile(end, rule);
            if (rule.While is { } whileText && !BackReferenced(whileText))
                rule.WhilePattern = Compile(whileText, rule);
        }
        rule.ApplyEndPatternLast = element.TryGetProperty("applyEndPatternLast", out JsonElement last)
            && (last.ValueKind == JsonValueKind.True || last.ValueKind == JsonValueKind.Number && last.GetInt32() != 0);
        rule.Captures = Captures(element, "captures", rule);
        rule.BeginCaptures = Captures(element, "beginCaptures", rule) ?? (rule.Begin is not null ? rule.Captures : null);
        rule.EndCaptures = Captures(element, "endCaptures", rule) ?? (rule.End is not null ? rule.Captures : null);
        rule.WhileCaptures = Captures(element, "whileCaptures", rule) ?? (rule.While is not null ? rule.Captures : null);
        if (element.TryGetProperty("patterns", out JsonElement patterns) && patterns.ValueKind == JsonValueKind.Array)
            foreach (JsonElement child in patterns.EnumerateArray())
                rule.Patterns.Add(RuleOf(child, rule));
        return rule;
    }

    private static bool BackReferenced(string pattern) => pattern.Contains('\\') && System.Text.RegularExpressions.Regex.IsMatch(pattern, @"\\[1-9]");

    private Pattern? Compile(string source, Rule rule)
    {
        Patterns++;
        Pattern? pattern = Pattern.Of(source);
        if (pattern is null)
        {
            UnreadablePatterns.Add(source);
            rule.Broken = true;
        }
        return pattern;
    }

    private Dictionary<int, Rule>? Captures(JsonElement element, string property, Rule parent)
    {
        if (!element.TryGetProperty(property, out JsonElement captures) || captures.ValueKind != JsonValueKind.Object)
            return null;
        Dictionary<int, Rule> result = [];
        foreach (JsonProperty entry in captures.EnumerateObject())
            if (int.TryParse(entry.Name, out int group) && group >= 0)
                result[group] = RuleOf(entry.Value, parent);
        return result;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
