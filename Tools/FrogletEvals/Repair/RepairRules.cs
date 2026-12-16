using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Froglet.Evals.Repair;

/// <summary>Where a rule rewrites: the reported line alone, or every line of the file.</summary>
public enum RepairScope
{
    Line,
    File,
}

/// <summary>A stored answer that showed the mistake a rule fixes: where to read it, and the line as written.</summary>
public sealed record RepairExample(string Model, string Condition, string Task, string Line);

/// <summary>
/// One mechanical fix: when the grader reports <see cref="Code"/> with a message <see cref="Message"/> matches, put
/// <see cref="Replace"/> in place of what <see cref="Find"/> matches on the reported line (or in the whole file).
/// </summary>
/// <param name="Message">A regular expression searched in the diagnostic's message. Its named groups can be used in
/// <see cref="Find"/> (escaped) and <see cref="Replace"/> (as written) as <c>{msg:name}</c>.</param>
/// <param name="Find">A regular expression searched in the line, or in each line of the file.</param>
/// <param name="Replace">A .NET replacement (<c>$1</c>, <c>${name}</c>), on one line.</param>
/// <param name="AlsoReportedElsewhere">Act only when the same code and message are also reported at another line:
/// a guard for fixes that would otherwise guess (a name assigned here and read there, not a typo).</param>
/// <param name="Languages">For the reader: the languages that write this form, all meaning by it what the rewrite means.</param>
/// <param name="Why">For the reader: why the rewrite cannot change what the writer meant.</param>
public sealed record RepairRule(
    string Id,
    string Code,
    string Message,
    string Find,
    string Replace,
    RepairScope Scope,
    bool AlsoReportedElsewhere,
    IReadOnlyList<string> Languages,
    string Why,
    IReadOnlyList<RepairExample> Examples);

/// <summary>
/// A form two languages read differently while both readings compile: the box never rewrites it. Kept in the rules
/// file so the refusal is written down next to the rules, with the readings that justify it.
/// </summary>
/// <param name="Readings">Language → what the form means there; <c>Froglet</c> is one of them.</param>
public sealed record AmbiguousForm(string Id, string Form, IReadOnlyDictionary<string, string> Readings, string Why);

/// <summary>The rules file: rules that rewrite, and the forms that must never be rewritten.</summary>
/// <example>
/// <code>
/// RepairRuleSet rules = RepairRuleSet.LoadDefault();
/// RepairOutcome outcome = new RepairBox(rules).Repair(candidate, text => grader.Grade(task, text, explain: false));
/// </code>
/// </example>
public sealed class RepairRuleSet
{
    /// <summary>The file that ships with the tool, beside this code: <c>Repair/froglet-rules.json</c>.</summary>
    public const string DefaultFileName = "froglet-rules.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private RepairRuleSet(string language, IReadOnlyList<CompiledRule> rules, IReadOnlyList<AmbiguousForm> ambiguous)
    {
        Language = language;
        Rules = rules;
        Ambiguous = ambiguous;
    }

    public string Language { get; }

    /// <summary>In file order: the order the box tries them.</summary>
    public IReadOnlyList<CompiledRule> Rules { get; }

    public IReadOnlyList<AmbiguousForm> Ambiguous { get; }

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Repair", DefaultFileName);

    public static RepairRuleSet LoadDefault() => Load(DefaultPath);

    public static RepairRuleSet Load(string path)
    {
        if (!File.Exists(path))
            throw new EvalException($"The repair rules file '{path}' does not exist.");
        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>Reads and checks a rules file; anything wrong (a bad pattern, an ambiguous form with a rewrite) fails the load.</summary>
    public static RepairRuleSet Parse(string json, string source = "rules")
    {
        FileShape shape;
        try
        {
            shape = JsonSerializer.Deserialize<FileShape>(json, Json) ?? throw new EvalException($"{source}: empty.");
        }
        catch (JsonException exception)
        {
            throw new EvalException($"{source}: {exception.Message}");
        }

        List<CompiledRule> rules = [];
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (RuleShape rule in shape.Rules ?? [])
        {
            string id = Required(rule.Id, source, "a rule", "id");
            string where = $"{source}: rule '{id}'";
            if (!ids.Add(id))
                throw new EvalException($"{where}: the id is used twice.");
            string code = Required(rule.Code, where, "", "code");
            string message = Required(rule.Message, where, "", "message");
            string find = Required(rule.Find, where, "", "find");
            string replace = rule.Replace ?? throw new EvalException($"{where}: no 'replace'.");
            if (replace.Contains('\n') || replace.Contains('\r'))
                throw new EvalException($"{where}: 'replace' must stay on one line, so line numbers do not move.");
            if (rule.Scope is not { } scope)
                throw new EvalException($"{where}: no 'scope' (line or file).");
            if (rule.Languages is not { Count: > 0 } languages)
                throw new EvalException($"{where}: 'languages' must name the languages that write this form.");
            if (rule.Examples is not { Count: > 0 } examples)
                throw new EvalException($"{where}: 'examples' must name at least one stored answer that showed the mistake.");
            if (string.IsNullOrWhiteSpace(rule.Why))
                throw new EvalException($"{where}: 'why' must say why the rewrite cannot change what the writer meant.");

            Regex messagePattern = Pattern(message, where, "message");
            string[] placeholders = Placeholders(find).Concat(Placeholders(replace)).Distinct(StringComparer.Ordinal).ToArray();
            string[] groups = messagePattern.GetGroupNames();
            foreach (string name in placeholders)
            {
                if (!groups.Contains(name))
                    throw new EvalException($"{where}: {{msg:{name}}} names no group of 'message'.");
            }
            // The find pattern must compile once its placeholders are filled; check with a harmless value.
            Pattern(PlaceholderPattern.Replace(find, "x"), where, "find");

            rules.Add(new CompiledRule(
                new RepairRule(id, code, message, find, replace, scope, rule.AlsoReportedElsewhere, languages, rule.Why!, examples),
                messagePattern));
        }

        List<AmbiguousForm> ambiguous = [];
        foreach (AmbiguousShape form in shape.Ambiguous ?? [])
        {
            string id = Required(form.Id, source, "an ambiguous form", "id");
            string where = $"{source}: ambiguous form '{id}'";
            if (form.Find is not null || form.Replace is not null)
                throw new EvalException($"{where}: an ambiguous form must carry no rewrite ('find' or 'replace'): two languages read it differently and both readings compile.");
            if (!ids.Add(id))
                throw new EvalException($"{where}: the id is used twice.");
            if (form.Readings is not { Count: >= 2 } readings || !readings.ContainsKey("Froglet"))
                throw new EvalException($"{where}: 'readings' must give Froglet's reading and at least one other language's.");
            ambiguous.Add(new AmbiguousForm(id, Required(form.Form, where, "", "form"), readings, form.Why ?? ""));
        }

        return new RepairRuleSet(shape.Language ?? "", rules, ambiguous);
    }

    internal static readonly Regex PlaceholderPattern = new(@"\{msg:(?<name>[A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant);

    private static IEnumerable<string> Placeholders(string text) =>
        PlaceholderPattern.Matches(text).Select(match => match.Groups["name"].Value);

    private static Regex Pattern(string pattern, string where, string field)
    {
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException exception)
        {
            throw new EvalException($"{where}: '{field}' is not a valid regular expression ({exception.Message}).");
        }
    }

    private static string Required(string? value, string where, string what, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new EvalException($"{where}: {(what.Length > 0 ? what + " has " : "")}no '{field}'.")
            : value;

    private sealed record FileShape(string? Language, List<RuleShape>? Rules, List<AmbiguousShape>? Ambiguous);

    private sealed record RuleShape(
        string? Id,
        string? Code,
        string? Message,
        string? Find,
        string? Replace,
        RepairScope? Scope,
        bool AlsoReportedElsewhere,
        List<string>? Languages,
        string? Why,
        List<RepairExample>? Examples);

    private sealed record AmbiguousShape(
        string? Id,
        string? Form,
        Dictionary<string, string>? Readings,
        string? Why,
        string? Find,
        string? Replace);
}

/// <summary>A rule with its message pattern compiled.</summary>
public sealed record CompiledRule(RepairRule Rule, Regex MessagePattern);
