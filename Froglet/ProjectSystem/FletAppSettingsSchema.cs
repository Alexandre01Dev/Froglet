using System.Text.RegularExpressions;

namespace Froglet.ProjectSystem;

/// <summary>
/// One key of an <c>app</c> line or of a <c>&lt;platform&gt; &lt;key&gt; &lt;value&gt;</c> line (FROGLET_SPEC.md §15.4.9).
/// </summary>
/// <param name="Owner"><c>app</c> or the platform the key belongs to.</param>
/// <param name="Key">The key.</param>
/// <param name="Choices">The words the value may be made of, when the value is a choice; else null.</param>
/// <param name="Pattern">The form of each value word, when the value is free; else null.</param>
/// <param name="MinimumWords">How many words the value has at least.</param>
/// <param name="MaximumWords">How many words the value has at most.</param>
/// <param name="Repeatable">Whether several lines may set the key (<c>app scheme</c>, <c>app link</c>).</param>
/// <param name="Default">The value used without a line, as the spec's table says it, or null.</param>
public sealed record FletSettingKey(
    string Owner,
    string Key,
    IReadOnlyList<string>? Choices,
    Regex? Pattern,
    int MinimumWords,
    int MaximumWords,
    bool Repeatable,
    string? Default);

/// <summary>The keys of the <c>app</c> lines and of each platform's lines (FROGLET_SPEC.md §15.4.9), as data.</summary>
/// <example>
/// <code>
/// FletAppSettingsSchema.Find("android", "min-os")!.Default          // "30"
/// FletAppSettingsSchema.FirstWrongWord(FletAppSettingsSchema.Find("ios", "devices")!,
///                                      ["phone", "watch"])           // 1: "watch" is not one of its choices
/// FletAppSettingsSchema.OwnersOf("min-os")                           // "ios", "android", "macos", "windows"
/// </code>
/// </example>
public static class FletAppSettingsSchema
{
    /// <summary>The first words a settings line may start with: <c>app</c> and the platforms that have keys.</summary>
    public static IReadOnlyList<string> Owners { get; } = ["app", "ios", "android", "macos", "windows", "linux"];

    private static readonly Regex ReverseDns = Rx(@"^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z0-9_-]+)+$");
    private static readonly Regex AnyText = Rx(@"^.+$");
    private static readonly Regex PositiveInteger = Rx(@"^[1-9][0-9]{0,9}$");
    private static readonly Regex ApiLevel = Rx(@"^[1-9][0-9]?$");
    private static readonly Regex Version = Rx(@"^[0-9]{1,3}(\.[0-9]{1,5}){0,3}$");
    private static readonly Regex AppleTeam = Rx(@"^[A-Z0-9]{10}$");
    private static readonly Regex Scheme = Rx(@"^[a-z][a-z0-9+.-]*$");
    private static readonly Regex HttpsUrl = Rx(@"^https://[^\s/?#]+(/[^\s]*)?$");
    private static readonly Regex AppleCategory = Rx(@"^public\.app-category\.[a-z-]+$");
    private static readonly Regex Publisher = Rx(@"^CN=.+$");
    private static readonly Regex DesktopCategory = Rx(@"^[A-Za-z][A-Za-z0-9-]*$");
    private static readonly Regex RuntimeWord = Rx(@"^[A-Za-z0-9][A-Za-z0-9._-]*$");
    private static readonly Regex HexColor = Rx(@"^#([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$");
    private static readonly Regex RelativePath = Rx(@"^[^:\s]+\.(png|svg)$");
    private static readonly Regex WindowRadius = Rx(@"^(0|[0-9]{1,3}(\.[0-9]{1,2})?px)$");

    /// <summary>Every key, in the order of the spec's tables.</summary>
    public static IReadOnlyList<FletSettingKey> All { get; } =
    [
        new("app", "id", null, ReverseDns, 1, 1, false, null),
        new("app", "title", null, AnyText, 1, 1, false, "name"),
        new("app", "build", null, PositiveInteger, 1, 1, false, null),
        new("app", "icon", null, RelativePath, 1, 1, false, null),
        new("app", "orientation", ["portrait", "landscape"], null, 1, 2, false, "portrait landscape"),
        new("app", "scheme", null, Scheme, 1, 1, true, null),
        new("app", "link", null, HttpsUrl, 1, 1, true, null),
        new("app", "theme-color", null, HexColor, 1, 1, false, null),
        new("app", "theme-color-dark", null, HexColor, 1, 1, false, null),
        new("app", "window-radius", null, WindowRadius, 1, 1, false, null),
        new("app", "window-border", null, HexColor, 1, 1, false, null),
        new("app", "window-border-dark", null, HexColor, 1, 1, false, null),
        new("app", "window-border-inactive", null, HexColor, 1, 1, false, null),
        new("app", "window-border-inactive-dark", null, HexColor, 1, 1, false, null),

        new("ios", "min-os", null, Version, 1, 1, false, "26.0"),
        new("ios", "team", null, AppleTeam, 1, 1, false, null),
        new("ios", "devices", ["phone", "tablet"], null, 1, 2, false, "phone tablet"),
        new("ios", "status-bar", ["default", "light", "dark", "hidden"], null, 1, 1, false, "default"),
        new("ios", "encryption", ["exempt", "non-exempt"], null, 1, 1, false, null),

        new("android", "min-os", null, ApiLevel, 1, 1, false, "30"),
        new("android", "target-sdk", null, ApiLevel, 1, 1, false, "36"),
        new("android", "abis", ["arm64-v8a", "x86_64", "armeabi-v7a", "x86"], null, 1, 4, false, "arm64-v8a x86_64"),
        new("android", "backup", ["on", "off"], null, 1, 1, false, "off"),

        new("macos", "min-os", null, Version, 1, 1, false, "26.0"),
        new("macos", "team", null, AppleTeam, 1, 1, false, null),
        new("macos", "category", null, AppleCategory, 1, 1, false, null),
        new("macos", "sandbox", ["on", "off"], null, 1, 1, false, "off"),

        new("windows", "package", ["exe", "msix"], null, 1, 1, false, "exe"),
        new("windows", "min-os", null, Version, 1, 1, false, "10.0.17763"),
        new("windows", "publisher", null, Publisher, 1, 1, false, null),
        new("windows", "dpi", ["per-monitor-v2", "system", "unaware"], null, 1, 1, false, "per-monitor-v2"),
        new("windows", "long-paths", ["on", "off"], null, 1, 1, false, "on"),
        new("windows", "utf8", ["on", "off"], null, 1, 1, false, "on"),

        new("linux", "package", ["flatpak", "deb", "appimage", "tar"], null, 1, 1, false, "tar"),
        new("linux", "categories", null, DesktopCategory, 1, 8, false, null),
        new("linux", "runtime", null, RuntimeWord, 1, 2, false, "org.freedesktop.Platform 25.08")
    ];

    private static readonly Dictionary<(string Owner, string Key), FletSettingKey> ByKey =
        All.ToDictionary(key => (key.Owner, key.Key));

    /// <summary>The key <paramref name="key"/> of <paramref name="owner"/>, or null.</summary>
    public static FletSettingKey? Find(string owner, string key) => ByKey.GetValueOrDefault((owner, key));

    /// <summary>The keys of <paramref name="owner"/>.</summary>
    public static IEnumerable<FletSettingKey> KeysOf(string owner) =>
        All.Where(key => string.Equals(key.Owner, owner, StringComparison.Ordinal));

    /// <summary>The owners that have a key named <paramref name="key"/>: <c>team</c> → ios, macos.</summary>
    public static IEnumerable<string> OwnersOf(string key) =>
        All.Where(entry => string.Equals(entry.Key, key, StringComparison.Ordinal)).Select(entry => entry.Owner);

    /// <summary>Whether <paramref name="words"/> is a value <paramref name="key"/> accepts; else the first wrong word's index.</summary>
    public static int FirstWrongWord(FletSettingKey key, IReadOnlyList<string> words)
    {
        if (words.Count < key.MinimumWords)
            return Math.Max(0, words.Count - 1);
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int index = 0; index < words.Count; index++)
        {
            if (index >= key.MaximumWords)
                return index;
            string word = words[index];
            bool valid = key.Choices is not null
                ? key.Choices.Contains(word, StringComparer.Ordinal) && seen.Add(word)
                : key.Pattern!.IsMatch(word);
            if (!valid)
                return index;
        }
        return -1;
    }

    private static Regex Rx(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
