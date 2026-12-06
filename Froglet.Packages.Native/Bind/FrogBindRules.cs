using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Packages.Native.Bind;

public enum FrogBindLanguage
{
    C,
    Cpp
}

/// <summary>What to bind: the settings lines of <c>bind.rules</c>, or the options of <c>frog bind</c>.</summary>
public sealed class FrogBindSettings
{
    public FrogBindLanguage Language { get; set; } = FrogBindLanguage.C;

    /// <summary>The library's logical name: <c>extern "lib"</c>, <c>native lib</c>.</summary>
    public string Library { get; set; } = "";

    /// <summary>
    /// The package's name in project.pad (<c>project &lt;name&gt; {</c>): an <c>owner.name</c> or a plain name, which
    /// is <see cref="Library"/> when no <c>package</c> rule or <c>--package</c> gives one.
    /// </summary>
    public string? Package { get; set; }

    public string PackageName => Package ?? Library;

    /// <summary>
    /// The headers, as written: relative to the package folder, absolute, or <c>&lt;name.h&gt;</c> — a system header
    /// clang finds on its include path, so the binding names no folder of the author's machine.
    /// </summary>
    public List<string> Headers { get; } = [];

    /// <summary>Where clang found each <c>&lt;name.h&gt;</c> header on this machine (<see cref="FrogBind"/> fills it).</summary>
    public Dictionary<string, string> SystemHeaderPaths { get; } = new(StringComparer.Ordinal);

    public static bool IsSystemHeader(string header) => header.Length > 2 && header[0] == '<' && header[^1] == '>';

    /// <summary>The file a header is on this machine.</summary>
    public string HeaderPath(string header, string packageDirectory) =>
        IsSystemHeader(header)
            ? SystemHeaderPaths.TryGetValue(header, out string? found) ? found
                : throw new InvalidOperationException($"{header} was not resolved before it was read.")
            : Path.GetFullPath(header, packageDirectory);

    /// <summary>What a probe file's <c>#include</c> writes for a header.</summary>
    public string ProbeInclude(string header, string packageDirectory) =>
        IsSystemHeader(header) ? header : "\"" + Path.GetFullPath(header, packageDirectory).Replace('\\', '/') + "\"";

    /// <summary>The header's file name, for comments: <c>sqlite3.h</c>.</summary>
    public static string HeaderName(string header) => Path.GetFileName(IsSystemHeader(header) ? header[1..^1] : header);

    public List<string> Prefixes { get; } = [];

    public List<string> IncludeDirectories { get; } = [];

    public List<string> Defines { get; } = [];

    public static string LanguageName(FrogBindLanguage language) => language switch
    {
        FrogBindLanguage.Cpp => "c++",
        _ => "c"
    };

    public static bool TryParseLanguage(string text, out FrogBindLanguage language)
    {
        (bool ok, language) = text.ToLowerInvariant() switch
        {
            "c" => (true, FrogBindLanguage.C),
            "c++" or "cpp" or "cxx" => (true, FrogBindLanguage.Cpp),
            _ => (false, FrogBindLanguage.C)
        };
        return ok;
    }
}

/// <summary>One word of a rules line and the column it starts at (1-based).</summary>
public readonly record struct BindToken(string Text, int Column);

/// <summary>One rule of <c>bind.rules</c>: its keyword, its words, and where it is, for diagnostics.</summary>
public sealed class BindRule
{
    public required string Kind { get; init; }

    public required IReadOnlyList<BindToken> Arguments { get; init; }

    public required int Line { get; init; }

    public required int Column { get; init; }

    /// <summary>Everything after the keyword, as written.</summary>
    public required string Rest { get; init; }

    public string this[int index] => Arguments[index].Text;

    /// <summary>Whether a generation used it; one never used is reported (a misspelt name), not ignored.</summary>
    public bool Used { get; set; }
}

/// <summary>A precise complaint about a rules file: <c>bind.rules:4:8: …</c>.</summary>
public sealed record BindDiagnostic(string File, int Line, int Column, string Message)
{
    public override string ToString() => $"{File}:{Line}:{Column}: {Message}";
}

/// <summary>
/// <c>bind.rules</c>: the settings of a binding and the author's overrides of frog bind's defaults, one per line.
/// <code>
/// lang c
/// lib sqlite3
/// header /usr/include/sqlite3.h
/// handle sqlite3 Connection close sqlite3_close_v2
/// free sqlite3_expanded_sql sqlite3_free
/// </code>
/// frog bind writes the file back with its own decisions below a marker line, commented, so the author sees every
/// one and can take one over by uncommenting it. Everything above the marker is the author's and is kept as written.
/// </summary>
public sealed partial class FrogBindRules
{
    public const string FileName = "bind.rules";

    /// <summary>Why <c>--lang rust</c> is refused, and what to do instead.</summary>
    public const string RustRefusal = "frog bind reads C and C++ headers; a Rust crate is bound through its extern \"C\" wrapper crate, written by hand and declared with native <lib> cargo <folder> (Examples/Froglet/interop/rust)";

    public const string Marker = "# ─── frog bind's decisions";

    /// <summary>The keywords and what each takes, for the usage line of a diagnostic.</summary>
    private static readonly Dictionary<string, (int Minimum, int Maximum, string Usage)> Shapes = new(StringComparer.Ordinal)
    {
        ["lang"] = (1, 1, "lang c|c++"),
        ["lib"] = (1, 1, "lib <library name>"),
        ["package"] = (1, 1, "package <name or owner.name>"),
        ["header"] = (1, 1, "header <path>"),
        ["prefix"] = (1, 1, "prefix <name prefix>"),
        ["includedir"] = (1, 1, "includedir <folder>"),
        ["define"] = (1, 1, "define NAME[=value]"),
        ["handle"] = (4, 4, "handle <C type> <Name> close <function>"),
        ["free"] = (2, 2, "free <function> <release function>"),
        ["borrowed"] = (1, 1, "borrowed <function>"),
        ["owned"] = (1, 1, "owned <function>"),
        ["skip"] = (1, 1, "skip <name>"),
        ["rename"] = (2, 2, "rename <C name> <Froglet name>"),
        ["param"] = (3, int.MaxValue, "param <function> <parameter> <Froglet type>"),
        ["implementation"] = (1, 1, "implementation <MACRO>"),
        ["instantiate"] = (3, int.MaxValue, "instantiate <template<arguments>> as <name>"),
        ["macro"] = (1, int.MaxValue, "macro NAME(<C parameters>): <C type>"),
        ["overload"] = (2, int.MaxValue, "overload <Class::method(parameter types)> <suffix>"),
    };

    public FrogBindRules(string file)
    {
        File = file;
    }

    /// <summary>The file name diagnostics name.</summary>
    public string File { get; }

    public FrogBindSettings Settings { get; } = new();

    public List<BindRule> Rules { get; } = [];

    /// <summary>The author's part of the file, as written (everything above the marker).</summary>
    public List<string> AuthorLines { get; } = [];

    public List<BindDiagnostic> Diagnostics { get; } = [];

    /// <summary>Settings lines found in the file (which command-line options replace).</summary>
    public HashSet<string> SettingsGiven { get; } = new(StringComparer.Ordinal);

    public IEnumerable<BindRule> OfKind(string kind) => Rules.Where(rule => rule.Kind == kind);

    public static readonly string[] SettingKinds = ["lang", "lib", "package", "header", "prefix", "includedir", "define"];

    public static FrogBindRules Parse(string text, string file = FileName)
    {
        FrogBindRules rules = new(file);
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length > 0 && lines[^1].Length == 0)
            lines = lines[..^1];
        bool generated = false;
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.StartsWith(Marker, StringComparison.Ordinal))
            {
                generated = true;
                continue;
            }
            string trimmed = line.Trim();
            // Below the marker, comments are frog bind's; a line the author uncommented there is theirs.
            if (generated && (trimmed.Length == 0 || trimmed.StartsWith('#')))
                continue;
            rules.AuthorLines.Add(line);
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            rules.ParseLine(line, index + 1);
        }
        while (rules.AuthorLines.Count > 0 && rules.AuthorLines[^1].Trim().Length == 0)
            rules.AuthorLines.RemoveAt(rules.AuthorLines.Count - 1);
        return rules;
    }

    private void ParseLine(string line, int lineNumber)
    {
        List<BindToken> tokens = [];
        foreach (Match match in Word().Matches(line))
        {
            if (match.Value.StartsWith('#'))
                break;
            tokens.Add(new BindToken(match.Value, match.Index + 1));
        }
        if (tokens.Count == 0)
            return;
        BindToken keyword = tokens[0];
        if (!Shapes.TryGetValue(keyword.Text, out (int Minimum, int Maximum, string Usage) shape))
        {
            string? close = Closest(keyword.Text, Shapes.Keys);
            Report(lineNumber, keyword.Column, $"unknown rule '{keyword.Text}'" +
                (close is null ? $"; the rules are {string.Join(", ", Shapes.Keys)}" : $"; did you mean '{close}'?"));
            return;
        }
        List<BindToken> arguments = tokens.Skip(1).ToList();
        string rest = line[(keyword.Column - 1 + keyword.Text.Length)..];
        int comment = rest.IndexOf(" #", StringComparison.Ordinal);
        if (comment >= 0)
            rest = rest[..comment];
        rest = rest.Trim();
        if (arguments.Count < shape.Minimum || arguments.Count > shape.Maximum)
        {
            int column = arguments.Count > shape.Maximum ? arguments[shape.Maximum].Column : line.TrimEnd().Length + 1;
            Report(lineNumber, column, arguments.Count < shape.Minimum
                ? $"'{keyword.Text}' needs more: {shape.Usage}"
                : $"'{keyword.Text}' takes no more than this: {shape.Usage}");
            return;
        }
        BindRule rule = new() { Kind = keyword.Text, Arguments = arguments, Line = lineNumber, Column = keyword.Column, Rest = rest };
        if (!Validate(rule))
            return;
        if (SettingKinds.Contains(rule.Kind))
            ApplySetting(rule);
        else
            Rules.Add(rule);
    }

    private bool Validate(BindRule rule)
    {
        switch (rule.Kind)
        {
            case "lang" when rule[0] is "rust" or "rs":
                return Fail(rule, 0, RustRefusal);
            case "lang" when !FrogBindSettings.TryParseLanguage(rule[0], out _):
                return Fail(rule, 0, $"unknown language '{rule[0]}': c or c++");
            case "lib" when !CIdentifier().IsMatch(rule[0]):
                return Fail(rule, 0, $"'{rule[0]}' is not a library name: letters, digits and underscores, as extern \"name\" takes");
            case "package" when !PackageNamePattern().IsMatch(rule[0]):
                return Fail(rule, 0, $"'{rule[0]}' is not a package name: words of letters, digits and underscores joined by '.' or '-' (owner.name)");
            case "handle" when rule[2] != "close":
                return Fail(rule, 2, $"expected 'close' here, found '{rule[2]}': handle <C type> <Name> close <function>");
            case "handle" when !FrogletTypeName().IsMatch(rule[1]):
                return Fail(rule, 1, $"'{rule[1]}' is not a Froglet type name: a letter, then letters and digits");
            case "handle" when !CIdentifier().IsMatch(rule[3]):
                return Fail(rule, 3, $"'{rule[3]}' is not a C function name");
            case "free" when !CIdentifier().IsMatch(rule[1]):
                return Fail(rule, 1, $"'{rule[1]}' is not a C function name");
            case "rename" when !CIdentifier().IsMatch(rule[1]):
                return Fail(rule, 1, $"'{rule[1]}' is not a Froglet name: letters, digits and underscores");
            case "implementation" when !CIdentifier().IsMatch(rule[0]):
                return Fail(rule, 0, $"'{rule[0]}' is not a macro name");
            case "instantiate":
            {
                int at = rule.Arguments.Count - 2;
                if (rule.Arguments[at].Text != "as")
                    return Fail(rule, at, "expected 'as <name>' at the end: instantiate <template<arguments>> as <name>");
                if (!CIdentifier().IsMatch(rule[at + 1]))
                    return Fail(rule, at + 1, $"'{rule[at + 1]}' is not a C name");
                if (!rule.Rest[..rule.Rest.LastIndexOf(" as ", StringComparison.Ordinal)].Contains('<'))
                    return Fail(rule, 0, "an instantiation names its template arguments: ministats::median<int64_t>");
                return true;
            }
            case "macro":
                if (MacroRule().Match(rule.Rest) is not { Success: true })
                    return Fail(rule, 0, "expected NAME(<C parameters>): <C type>, such as macro MIN(a: int, b: int): int");
                return true;
        }
        return true;
    }

    private bool Fail(BindRule rule, int argument, string message)
    {
        Report(rule.Line, rule.Arguments[argument].Column, message);
        return false;
    }

    private void ApplySetting(BindRule rule)
    {
        SettingsGiven.Add(rule.Kind);
        switch (rule.Kind)
        {
            case "lang":
                FrogBindSettings.TryParseLanguage(rule[0], out FrogBindLanguage language);
                Settings.Language = language;
                break;
            case "lib":
                Settings.Library = rule[0];
                break;
            case "package":
                Settings.Package = rule[0];
                break;
            case "header":
                Settings.Headers.Add(rule[0]);
                break;
            case "prefix":
                Settings.Prefixes.Add(rule[0]);
                break;
            case "includedir":
                Settings.IncludeDirectories.Add(rule[0]);
                break;
            case "define":
                Settings.Defines.Add(rule[0]);
                break;
        }
    }

    public void Report(int line, int column, string message) => Diagnostics.Add(new BindDiagnostic(File, line, column, message));

    public void Report(BindRule rule, int argument, string message) =>
        Report(rule.Line, argument < rule.Arguments.Count ? rule.Arguments[argument].Column : rule.Column, message);

    /// <summary>The settings lines for <paramref name="settings"/>, in a fixed order.</summary>
    public static IEnumerable<string> SettingsLines(FrogBindSettings settings)
    {
        yield return "lang " + FrogBindSettings.LanguageName(settings.Language);
        yield return "lib " + settings.Library;
        if (settings.Package is { } package)
            yield return "package " + package;
        foreach (string header in settings.Headers)
            yield return "header " + header;
        foreach (string prefix in settings.Prefixes)
            yield return "prefix " + prefix;
        foreach (string directory in settings.IncludeDirectories)
            yield return "includedir " + directory;
        foreach (string define in settings.Defines)
            yield return "define " + define;
    }

    /// <summary>
    /// The author's part with its settings replaced by <paramref name="settings"/>: settings lines are removed where
    /// they were, and written once at the place of the first.
    /// </summary>
    public static List<string> WithSettings(IReadOnlyList<string> authorLines, FrogBindSettings settings)
    {
        List<string> lines = [];
        int insertAt = -1;
        foreach (string line in authorLines)
        {
            string trimmed = line.TrimStart();
            string keyword = trimmed.Split(' ', 2)[0];
            if (!trimmed.StartsWith('#') && SettingKinds.Contains(keyword))
            {
                if (insertAt < 0)
                    insertAt = lines.Count;
                continue;
            }
            lines.Add(line);
        }
        if (insertAt < 0)
        {
            insertAt = 0;
            while (insertAt < lines.Count && lines[insertAt].TrimStart().StartsWith('#'))
                insertAt++;
        }
        lines.InsertRange(insertAt, SettingsLines(settings));
        return lines;
    }

    /// <summary>The whole file: the author's part, then the marker and frog bind's decisions, commented.</summary>
    public static string Render(IReadOnlyList<string> authorLines, IReadOnlyList<string> decisions)
    {
        StringBuilder text = new();
        foreach (string line in authorLines)
            text.Append(line).Append('\n');
        text.Append('\n').Append(Marker).Append(" (rewritten by every run; uncomment a line above the marker to change it) ───\n");
        // A decision is a rule line, commented so that uncommenting it applies it; a note ("# …") only explains, and is
        // indented so it reads apart from the rules.
        foreach (string decision in decisions)
            text.Append(decision.StartsWith("# ", StringComparison.Ordinal) ? "#   " + decision[2..] : "# " + decision).Append('\n');
        return text.ToString();
    }

    public static string? Closest(string word, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string candidate in candidates)
        {
            int distance = Distance(word, candidate);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }
        return bestDistance <= Math.Max(2, word.Length / 3) ? best : null;
    }

    private static int Distance(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        for (int j = 1; j <= b.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    [GeneratedRegex(@"""[^""]*""|\S+")]
    private static partial Regex Word();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    public static partial Regex CIdentifier();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex FrogletTypeName();

    /// <summary>A name of project.pad: words joined by '.' or '-' (<c>lilyframe.ui</c>, <c>zlib</c>).</summary>
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*([.-][A-Za-z0-9_]+)*$")]
    public static partial Regex PackageNamePattern();

    /// <summary><c>NAME(a: int, b: const char *): int</c>.</summary>
    [GeneratedRegex(@"^(?<name>[A-Za-z_]\w*)\s*\((?<parameters>[^)]*)\)\s*:\s*(?<result>.+)$")]
    public static partial Regex MacroRule();
}
