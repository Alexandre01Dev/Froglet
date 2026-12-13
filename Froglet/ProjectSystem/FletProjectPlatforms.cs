using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>One word of a manifest line: a run of non-blanks, or a double-quoted string (its quotes removed).</summary>
public sealed record FletManifestWord(string Text, TextSpan Span, bool Quoted);

/// <summary>
/// A <c>capability &lt;name&gt; …</c> line of <c>project.pad</c> (FROGLET_SPEC.md §15.4.8): what the application
/// asks of the system it runs on. For a device capability the first quoted word is the reason the system shows, and
/// the others the options of the table; a host capability's words are the host's alone.
/// </summary>
public sealed record FletCapabilityRequest(
    string Name,
    string? Reason,
    IReadOnlyList<string> Options,
    IReadOnlyList<FletManifestWord> Words,
    TextSpan NameSpan,
    int Line)
{
    /// <summary>Whether the name is one of the device capabilities of §15.4.8's table.</summary>
    public bool IsDevice => FletDeviceCapabilities.IsDeviceCapability(Name);
}

/// <summary>An <c>app &lt;key&gt; …</c> or <c>&lt;platform&gt; &lt;key&gt; …</c> line (FROGLET_SPEC.md §15.4.9).</summary>
public sealed record FletSettingLine(
    string Owner,
    string Key,
    IReadOnlyList<FletManifestWord> Values,
    TextSpan OwnerSpan,
    TextSpan KeySpan,
    int Line)
{
    /// <summary>The value's words.</summary>
    public IReadOnlyList<string> Words => Values.Select(value => value.Text).ToArray();
}

/// <summary>
/// What <c>project.pad</c> says of platforms (FROGLET_SPEC.md §15.4): the <c>platforms</c> line, the
/// <c>capability</c> lines, the <c>app</c> lines and each platform's settings.
/// </summary>
/// <example>
/// <code>
/// platforms desktop mobile          // Targeted: windows, macos, linux, android, ios
/// capability location "Shows the weather where you are."
///                                   // Capabilities[0]: Name "location", Reason "Shows the weather where you are."
/// app id dev.froglet.platformtour   // Settings[0]: Owner "app", Key "id", Words ["dev.froglet.platformtour"]
/// android min-os 30                 // Settings[1]: Owner "android", Key "min-os", Words ["30"]
/// </code>
/// </example>
public sealed class FletProjectPlatforms
{
    internal FletProjectPlatforms(
        SourceText source,
        FletPlatformSet? targeted,
        TextSpan? platformsWord,
        IReadOnlyList<FletCapabilityRequest> capabilities,
        IReadOnlyList<FletSettingLine> settings,
        IReadOnlyList<Diagnostic> warnings,
        FletPlatformSet? targetedTargets = null,
        TextSpan? targetsWord = null)
    {
        Source = source;
        Targeted = targeted;
        TargetedTargets = targetedTargets;
        TargetsWord = targetsWord;
        PlatformsWord = platformsWord;
        Capabilities = capabilities;
        Settings = settings;
        Warnings = warnings;
    }

    /// <summary>A project without any of these lines.</summary>
    internal static FletProjectPlatforms None(string filePath) =>
        new(SourceText.From(string.Empty, filePath), null, null, [], [], []);

    /// <summary>The manifest's text, which manifest-anchored diagnostics point into.</summary>
    internal SourceText Source { get; }

    /// <summary>The platforms the <c>platforms</c> line targets, or null without one.</summary>
    public FletPlatformSet? Targeted { get; }

    /// <summary>Where the word <c>platforms</c> is, when the line exists.</summary>
    public TextSpan? PlatformsWord { get; }

    /// <summary>
    /// The pairs the <c>targets</c> line's targets run on (FROGLET_SPEC.md §15.4.16), on every platform; null without
    /// the line.
    /// </summary>
    public FletPlatformSet? TargetedTargets { get; }

    /// <summary>Where the word <c>targets</c> is, when the line exists.</summary>
    public TextSpan? TargetsWord { get; }

    /// <summary>The capabilities requested, in manifest order; a line withdrawn by <c>capability &lt;name&gt; off</c> is not here.</summary>
    public IReadOnlyList<FletCapabilityRequest> Capabilities { get; }

    /// <summary>The <c>app</c> and platform settings lines, in manifest order.</summary>
    public IReadOnlyList<FletSettingLine> Settings { get; }

    /// <summary>The warnings reading these lines gave (FLET4110, FLET4111, FLET4207).</summary>
    public IReadOnlyList<Diagnostic> Warnings { get; }

    /// <summary>
    /// The targeted (target, platform) pairs of a compilation for the pair <paramref name="compilationPlatform"/>
    /// (§15.4.2, §15.4.16): the platforms of the <c>platforms</c> line, or that pair's platform alone without one, on
    /// the targets of the <c>targets</c> line, or without one native and web plus the compilation's own target.
    /// </summary>
    public FletPlatformSet TargetedFor(string compilationPlatform)
    {
        FletPlatformSet platforms = Targeted ?? FletPlatforms.Expand(FletPlatforms.PlatformOfSlot(compilationPlatform));
        FletPlatformSet targets = TargetedTargets ?? (Targeted is null
            ? FletPlatformSet.Of(compilationPlatform)
            : FletPlatforms.ExpandTarget(FletPlatforms.Native)
                .Union(FletPlatforms.ExpandTarget(FletPlatforms.Web))
                .Union(FletPlatforms.ExpandTarget(FletPlatforms.TargetOfSlot(compilationPlatform))));
        return platforms.Intersect(targets);
    }

    /// <summary>The device capability request named <paramref name="name"/>, or null.</summary>
    public FletCapabilityRequest? FindCapability(string name) =>
        Capabilities.FirstOrDefault(request => string.Equals(request.Name, name, StringComparison.Ordinal));

    /// <summary>The words of the last line setting <paramref name="owner"/>'s <paramref name="key"/>, or null.</summary>
    public IReadOnlyList<string>? Setting(string owner, string key) =>
        Settings.LastOrDefault(line => line.Owner == owner && line.Key == key)?.Words;

    /// <summary>Every value a repeatable key is given (<c>app scheme</c>, <c>app link</c>).</summary>
    public IReadOnlyList<string> SettingValues(string owner, string key) =>
        Settings.Where(line => line.Owner == owner && line.Key == key).SelectMany(line => line.Words).ToArray();
}

/// <summary>
/// Reads the platform lines of a manifest (FROGLET_SPEC.md §15.4.2, §15.4.8, §15.4.9): collected line by line while the
/// manifest is read, then checked together, since a <c>capability</c> line may come before the <c>platforms</c> line
/// that decides whether its reason is needed.
/// </summary>
internal sealed class FletProjectPlatformsReader
{
    private readonly SourceText _source;
    private readonly List<(FletManifestWord Word, List<FletManifestWord> Names)> _platformsLines = [];
    private readonly List<(FletManifestWord Word, List<FletManifestWord> Names)> _targetsLines = [];
    private readonly List<List<FletManifestWord>> _capabilityLines = [];
    private readonly List<List<FletManifestWord>> _settingLines = [];

    /// <summary>The longest reason a capability line may give: the system shows it in one dialog.</summary>
    public const int MaxReasonLength = 1000;

    public FletProjectPlatformsReader(SourceText source)
    {
        _source = source;
    }

    /// <summary>The first words this reader takes: no host may claim them.</summary>
    public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
    {
        "platforms", "targets", "capability", "app", "windows", "macos", "linux", "android", "ios"
    };

    /// <summary>Takes one line whose first word is one of <see cref="Keywords"/>.</summary>
    public void AddLine(int lineStart, int lineEnd, DiagnosticBag diagnostics)
    {
        List<FletManifestWord>? words = Tokenize(lineStart, lineEnd, diagnostics);
        if (words is null || words.Count == 0)
            return;
        AddWords(words);
    }

    /// <summary>Takes one setting already split into words (the project block's, Docs/MANIFEST.md).</summary>
    public void AddWords(IReadOnlyList<FletManifestWord> line)
    {
        List<FletManifestWord> words = [.. line];
        switch (words[0].Text)
        {
            case "platforms":
                _platformsLines.Add((words[0], words.Skip(1).ToList()));
                break;
            case "targets":
                _targetsLines.Add((words[0], words.Skip(1).ToList()));
                break;
            case "capability":
                _capabilityLines.Add(words);
                break;
            default:
                _settingLines.Add(words);
                break;
        }
    }

    /// <summary>Checks the lines together and returns what they say; errors go to <paramref name="diagnostics"/>.</summary>
    public FletProjectPlatforms Finish(DiagnosticBag diagnostics)
    {
        DiagnosticBag warnings = new();
        (FletPlatformSet? targeted, TextSpan? platformsWord) = ReadPlatforms(diagnostics, warnings);
        (FletPlatformSet? targets, TextSpan? targetsWord) = ReadTargets(diagnostics, warnings);
        List<FletSettingLine> settings = ReadSettings(targeted, diagnostics, warnings);
        List<FletCapabilityRequest> capabilities = ReadCapabilities(targeted, settings, diagnostics, warnings);
        return new FletProjectPlatforms(
            _source,
            targeted,
            platformsWord,
            capabilities,
            settings,
            warnings.Select(warning => warning with { Severity = FletDiagnosticSeverity.Warning }).ToArray(),
            targets,
            targetsWord);
    }

    /// <summary>The <c>targets</c> line (FROGLET_SPEC.md §15.4.16), checked as the <c>platforms</c> line is.</summary>
    private (FletPlatformSet?, TextSpan?) ReadTargets(DiagnosticBag diagnostics, DiagnosticBag warnings)
    {
        if (_targetsLines.Count == 0)
            return (null, null);
        for (int index = 1; index < _targetsLines.Count; index++)
        {
            diagnostics.Report("FLET4102", "A project has one 'targets' line: list every target on the first one.",
                _source, _targetsLines[index].Word.Span);
        }
        (FletManifestWord word, List<FletManifestWord> names) = _targetsLines[0];
        if (names.Count == 0)
        {
            diagnostics.Report("FLET4102",
                $"'targets' lists the backends the project builds for: targets {FletPlatforms.Native} {FletPlatforms.Jvm} " +
                $"{FletPlatforms.Web}.",
                _source, word.Span);
            return (FletPlatformSet.Empty, word.Span);
        }
        FletPlatformSet set = FletPlatformSet.Empty;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletManifestWord name in names)
        {
            if (!FletPlatforms.IsTargetName(name.Text))
            {
                diagnostics.Report("FLET4101", FletPlatforms.UnknownTargetMessage(name.Text), _source, name.Span);
                continue;
            }
            if (!seen.Add(name.Text))
                warnings.Report("FLET4111", $"'{name.Text}' is already on this line.", _source, name.Span);
            set = set.Union(FletPlatforms.ExpandTarget(name.Text));
        }
        return (set, word.Span);
    }

    private (FletPlatformSet?, TextSpan?) ReadPlatforms(DiagnosticBag diagnostics, DiagnosticBag warnings)
    {
        if (_platformsLines.Count == 0)
            return (null, null);

        for (int index = 1; index < _platformsLines.Count; index++)
        {
            diagnostics.Report(
                "FLET4102",
                "A project has one 'platforms' line: list every platform on the first one.",
                _source,
                _platformsLines[index].Word.Span);
        }

        (FletManifestWord word, List<FletManifestWord> names) = _platformsLines[0];
        if (names.Count == 0)
        {
            diagnostics.Report(
                "FLET4102",
                "'platforms' lists the platforms the project ships on: platforms windows macos linux android ios web, " +
                "or families (pc, phone) and native.",
                _source,
                word.Span);
            return (FletPlatformSet.Empty, word.Span);
        }

        FletPlatformSet targeted = FletPlatformSet.Empty;
        foreach (FletManifestWord name in names)
        {
            if (!FletPlatforms.IsName(name.Text))
            {
                diagnostics.Report("FLET4101", FletPlatforms.UnknownNameMessage(name.Text), _source, name.Span);
                continue;
            }
        }

        // A name another name of the line covers on its own is redundant (FLET4111): 'pc windows' names windows twice.
        // Of two names standing for the same platforms, the later one is the redundant one.
        for (int index = 0; index < names.Count; index++)
        {
            FletManifestWord name = names[index];
            FletPlatformSet set = FletPlatforms.Expand(name.Text);
            if (set.IsEmpty)
                continue;
            targeted = targeted.Union(set);
            for (int other = 0; other < names.Count; other++)
            {
                FletPlatformSet otherSet = FletPlatforms.Expand(names[other].Text);
                if (other == index || otherSet.IsEmpty || !otherSet.ContainsAll(set) ||
                    (otherSet == set && other > index))
                    continue;
                warnings.Report(
                    "FLET4111",
                    $"'{name.Text}' is already covered by '{names[other].Text}' on this line.",
                    _source,
                    name.Span);
                break;
            }
        }
        return (targeted, word.Span);
    }

    private List<FletSettingLine> ReadSettings(
        FletPlatformSet? targeted,
        DiagnosticBag diagnostics,
        DiagnosticBag warnings)
    {
        List<FletSettingLine> settings = [];
        HashSet<(string, string)> seen = [];
        foreach (List<FletManifestWord> words in _settingLines)
        {
            FletManifestWord owner = words[0];
            if (words.Count < 2)
            {
                diagnostics.Report(
                    "FLET4210",
                    $"Expected '{owner.Text} <key> <value>': " + KeyList(owner.Text) + ".",
                    _source,
                    owner.Span);
                continue;
            }

            FletManifestWord key = words[1];
            if (owner.Text != "app" && targeted is { } set && !set.Contains(owner.Text))
            {
                warnings.Report(
                    "FLET4110",
                    $"The project does not target {owner.Text} ('platforms' line): this line is not checked and not " +
                    "used.",
                    _source,
                    owner.Span);
                continue;
            }

            FletSettingKey? schema = FletAppSettingsSchema.Find(owner.Text, key.Text);
            if (schema is null)
            {
                diagnostics.Report("FLET4210", UnknownKeyMessage(owner.Text, key.Text), _source, key.Span);
                continue;
            }

            List<FletManifestWord> values = words.Skip(2).ToList();
            int wrong = FletAppSettingsSchema.FirstWrongWord(schema, values.Select(value => value.Text).ToArray());
            if (wrong >= 0 || values.Count == 0)
            {
                TextSpan anchor = values.Count == 0 ? key.Span : values[Math.Min(wrong, values.Count - 1)].Span;
                diagnostics.Report("FLET4211", ValueMessage(schema, values.Count == 0 ? null : values[wrong].Text),
                    _source, anchor);
                continue;
            }

            if (!schema.Repeatable && !seen.Add((owner.Text, key.Text)))
            {
                diagnostics.Report(
                    "FLET4212",
                    $"'{owner.Text} {key.Text}' is already set by an earlier line.",
                    _source,
                    key.Span);
                continue;
            }

            settings.Add(new FletSettingLine(owner.Text, key.Text, values, owner.Span, key.Span,
                _source.GetPosition(owner.Span.Start).Line));
        }
        return settings;
    }

    private List<FletCapabilityRequest> ReadCapabilities(
        FletPlatformSet? targeted,
        IReadOnlyList<FletSettingLine> settings,
        DiagnosticBag diagnostics,
        DiagnosticBag warnings)
    {
        List<FletCapabilityRequest> requests = [];
        foreach (List<FletManifestWord> words in _capabilityLines)
        {
            if (words.Count < 2)
            {
                diagnostics.Report(
                    "FLET4206",
                    "Expected 'capability <name> [\"<why the application uses it>\"] [options]'.",
                    _source,
                    words[0].Span);
                continue;
            }

            FletManifestWord name = words[1];
            List<FletManifestWord> rest = words.Skip(2).ToList();
            int line = _source.GetPosition(name.Span.Start).Line;
            if (rest.Count == 1 && rest[0] is { Text: "off", Quoted: false })
            {
                requests.RemoveAll(request => request.Name == name.Text);
                continue;
            }

            if (requests.Any(request => request.Name == name.Text))
            {
                diagnostics.Report(
                    "FLET4206",
                    $"'capability {name.Text}' is already requested by an earlier line; withdraw it with " +
                    $"'capability {name.Text} off' or keep one line.",
                    _source,
                    name.Span);
                continue;
            }

            FletDeviceCapability? device = FletDeviceCapabilities.Find(name.Text);
            if (device is null)
            {
                // A host capability, or an unknown name: the compiler checks the name against the host (FLET4201);
                // its words are the host's alone.
                requests.Add(new FletCapabilityRequest(name.Text, null, [], rest, name.Span, line));
                continue;
            }

            string? reason = null;
            List<string> options = [];
            bool malformed = false;
            for (int index = 0; index < rest.Count; index++)
            {
                FletManifestWord word = rest[index];
                if (word.Quoted)
                {
                    if (index != 0 || word.Text.Trim().Length == 0)
                    {
                        diagnostics.Report(
                            "FLET4206",
                            index != 0
                                ? $"The reason comes right after the name: capability {name.Text} \"<why>\" [options]."
                                : "A reason says why the application uses the capability; it cannot be empty.",
                            _source,
                            word.Span);
                        malformed = true;
                        break;
                    }
                    if (word.Text.Length > MaxReasonLength)
                    {
                        diagnostics.Report(
                            "FLET4206",
                            $"A reason is at most {MaxReasonLength} characters: the system shows it in one dialog.",
                            _source,
                            word.Span);
                        malformed = true;
                        break;
                    }
                    reason = word.Text;
                    continue;
                }

                bool known = device.FreeOptions is { } pattern
                    ? pattern.IsMatch(word.Text)
                    : device.Options.Contains(word.Text, StringComparer.Ordinal) &&
                      !options.Contains(word.Text, StringComparer.Ordinal);
                if (!known)
                {
                    string allowed = device.FreeOptions is not null
                        ? device.Name == "local-network"
                            ? "Bonjour service types such as _ipp._tcp"
                            : "task identifiers such as com.example.refresh"
                        : device.Options.Count == 0
                            ? "no option"
                            : "the options " + string.Join(", ", device.Options);
                    diagnostics.Report(
                        "FLET4206",
                        $"'{word.Text}' is not an option of 'capability {device.Name}', which takes {allowed}.",
                        _source,
                        word.Span);
                    malformed = true;
                    break;
                }
                options.Add(word.Text);
            }
            if (malformed)
                continue;

            if (reason is null && targeted is { } set && set.Overlaps(device.ReasonShownOn))
            {
                string where = set.Intersect(device.ReasonShownOn).ToString();
                diagnostics.Report(
                    "FLET4204",
                    $"'capability {device.Name}' needs the reason {where} shows when it asks the user: " +
                    $"capability {device.Name} \"<why your app uses {device.Summary}>\". An app that asks without one " +
                    "is terminated.",
                    _source,
                    name.Span);
                continue;
            }

            if (device.FlatpakCannotDeclare && targeted is { } linuxSet && linuxSet.Contains("linux") &&
                settings.Any(setting => setting is { Owner: "linux", Key: "package" } &&
                                        setting.Words.SequenceEqual(["flatpak"])))
            {
                warnings.Report(
                    "FLET4207",
                    $"A Flatpak manifest has no way to declare '{device.Name}': ask for it through a fragment in " +
                    "platforms/linux/flatpak.yml.",
                    _source,
                    name.Span);
            }

            requests.Add(new FletCapabilityRequest(name.Text, reason, options, rest, name.Span, line));
        }
        return requests;
    }

    private static string KeyList(string owner) =>
        "its keys are " + string.Join(", ", FletAppSettingsSchema.KeysOf(owner).Select(key => key.Key));

    private static string UnknownKeyMessage(string owner, string key)
    {
        string[] owners = FletAppSettingsSchema.OwnersOf(key).ToArray();
        if (owners.Length > 0)
            return $"'{key}' is not a key of {owner}: it is a key of {string.Join(" and ", owners)}.";
        string? nearest = FletPlatforms.Nearest(
            key,
            FletAppSettingsSchema.KeysOf(owner).Select(entry => entry.Key),
            maximumDistance: Math.Max(2, key.Length / 3));
        return nearest is null
            ? $"'{key}' is not a key of {owner}: {KeyList(owner)}."
            : $"'{key}' is not a key of {owner}; did you mean '{nearest}'?";
    }

    private static string ValueMessage(FletSettingKey key, string? word)
    {
        string expected = key.Choices is not null
            ? (key.MaximumWords > 1 ? "some of " : "one of ") + string.Join(", ", key.Choices)
            : key.Key switch
            {
                "id" => "a reverse-DNS identifier such as com.example.notes",
                "build" => "a positive whole number",
                "min-os" when key.Owner == "android" => "an API level such as 30",
                "min-os" or "target-sdk" => key.Owner == "android" ? "an API level such as 36" : "a version such as 26.0",
                "team" => "Apple's ten-character team id",
                "scheme" => "a URL scheme such as notes",
                "link" => "an https:// address",
                "category" => "an Apple category such as public.app-category.productivity",
                "publisher" => "\"CN=…\"",
                "icon" => "the path of a square PNG or an SVG",
                _ => "a value of the table in FROGLET_SPEC.md §15.4.9"
            };
        return word is null
            ? $"'{key.Owner} {key.Key}' needs a value: {expected}."
            : $"'{word}' is not a value of '{key.Owner} {key.Key}', which takes {expected}.";
    }

    /// <summary>
    /// Splits a line into words: runs of non-blanks, or double-quoted strings (<c>\"</c> and <c>\\</c> escaped inside);
    /// <c>#</c> outside quotes starts a comment and a final <c>;</c> is dropped, as on every manifest line.
    /// </summary>
    private List<FletManifestWord>? Tokenize(int lineStart, int lineEnd, DiagnosticBag diagnostics)
    {
        string line = _source.GetText(TextSpan.FromBounds(lineStart, lineEnd));
        List<FletManifestWord> words = [];
        int index = 0;
        while (index < line.Length)
        {
            while (index < line.Length && char.IsWhiteSpace(line[index]))
                index++;
            if (index >= line.Length || line[index] == '#')
                break;
            int start = index;
            if (line[index] == '"')
            {
                System.Text.StringBuilder text = new();
                index++;
                bool closed = false;
                while (index < line.Length)
                {
                    char current = line[index];
                    if (current == '\\' && index + 1 < line.Length && line[index + 1] is '"' or '\\')
                    {
                        text.Append(line[index + 1]);
                        index += 2;
                        continue;
                    }
                    if (current == '"')
                    {
                        closed = true;
                        index++;
                        break;
                    }
                    text.Append(current);
                    index++;
                }
                if (!closed)
                {
                    diagnostics.Report(
                        line.TrimStart().StartsWith("capability", StringComparison.Ordinal) ? "FLET4206" : "FLET4211",
                        "This quoted word has no closing '\"'.",
                        _source,
                        new TextSpan(lineStart + start, index - start));
                    return null;
                }
                words.Add(new FletManifestWord(text.ToString(), new TextSpan(lineStart + start, index - start), true));
                continue;
            }

            while (index < line.Length && !char.IsWhiteSpace(line[index]) && line[index] != '#')
                index++;
            string word = line[start..index];
            words.Add(new FletManifestWord(word, new TextSpan(lineStart + start, index - start), false));
        }

        if (words.Count > 0 && words[^1] is { Quoted: false } last && last.Text.EndsWith(';'))
        {
            if (last.Text.Length == 1)
                words.RemoveAt(words.Count - 1);
            else
                words[^1] = last with { Text = last.Text[..^1], Span = new TextSpan(last.Span.Start, last.Span.Length - 1) };
        }
        return words;
    }
}
