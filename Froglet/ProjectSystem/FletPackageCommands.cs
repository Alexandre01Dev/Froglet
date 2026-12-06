using Froglet.Hosting;

namespace Froglet.ProjectSystem;

/// <summary>
/// One command a package offers to the terminal (<c>commands { fmt = main }</c>): its name, the function that runs
/// it, and a line of description. <c>frog tool install</c> puts a launcher for it in <c>~/.frog/bin</c>, and
/// <c>frog x</c> runs it inside a project (Docs/PACKAGES.md, "Command-line tools").
/// </summary>
/// <param name="Name">What the user types: <c>fmt</c>.</param>
/// <param name="Function">The entry function: <c>main</c> in the package's root module, or <c>check.main</c>
/// (the module <c>&lt;package&gt;.check</c>, its function <c>main</c>).</param>
/// <param name="Description">One line shown at install and on the registry, or null.</param>
/// <param name="Line">The manifest line it is written on.</param>
public sealed record FletPackageCommand(string Name, string Function, string? Description, int Line)
{
    /// <summary>The module path inside the package, empty for the root module (<c>check</c> for <c>check.main</c>).</summary>
    public string ModulePath => Function.LastIndexOf('.') is var dot and >= 0 ? Function[..dot] : "";

    /// <summary>The function's own name (<c>main</c>).</summary>
    public string FunctionName => Function[(Function.LastIndexOf('.') + 1)..];
}

/// <summary>
/// One field of the envelope a tool's JSON output starts with (<c>json-errors { pond = 1 }</c>): when frog refuses
/// to run one of its commands and the command line holds <c>--json</c>, frog writes its refusal as one JSON line,
/// these fields then <c>error</c>, <c>message</c> and <c>command</c>, so that a program reading the tool's JSON
/// reads frog's refusals the same way (Docs/PACKAGES.md, "Command-line tools").
/// </summary>
/// <param name="Name">The field's name: a letter, then letters, digits, <c>_</c> or <c>-</c>, at most 32.</param>
/// <param name="Value">Its value as written: an integer, or a string.</param>
/// <param name="IsNumber">Whether <paramref name="Value"/> is an integer (written unquoted).</param>
public sealed record FletJsonErrorField(string Name, string Value, bool IsNumber)
{
    /// <summary>The names frog writes itself after the envelope.</summary>
    public static IReadOnlyList<string> Reserved { get; } = ["error", "message", "command"];

    /// <summary>At most this many fields.</summary>
    public const int MaxFields = 8;

    /// <summary>Why <paramref name="name"/> cannot name a field, or null.</summary>
    public static string? NameRefusal(string name)
    {
        if (name.Length is 0 or > 32 || !char.IsAsciiLetter(name[0]) ||
            name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-'))
            return $"'{name}' is not a field name: a letter, then letters, digits, '_' or '-', at most 32";
        return Reserved.Contains(name, StringComparer.Ordinal) ? $"'{name}' is written by frog itself" : null;
    }

    /// <summary>Why <paramref name="value"/> cannot be a field's value, or null.</summary>
    public static string? ValueRefusal(string value, bool quoted)
    {
        if (quoted)
            return value.Length > 100 || value.Any(char.IsControl) ? "a string value is one line of at most 100 characters" : null;
        return long.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out _) &&
               value.Length <= 19
            ? null
            : $"'{value}' is neither an integer nor a string";
    }
}

/// <summary>
/// What a package's commands receive when they run (<c>sandbox { fs = [cwd], env = ["NO_COLOR"] }</c>), and nothing
/// else: the run-time half of a command's capabilities, after the compile-time ceiling of <c>capabilities</c>. A
/// capability the package declares without a sandbox entry reaches nothing when a command runs.
/// </summary>
public sealed record FletCommandSandbox(
    IReadOnlyList<string> Net,
    IReadOnlyList<string> Fs,
    IReadOnlyList<string> FsRead,
    IReadOnlyList<string> Env)
{
    /// <summary>No network, no file, no variable.</summary>
    public static FletCommandSandbox Empty { get; } = new([], [], [], []);

    /// <summary>The sandbox keys, in the order they are documented and printed.</summary>
    public static IReadOnlyList<string> Keys { get; } = ["net", "fs", "fs-read", "env"];

    /// <summary>The folder words a sandbox may grant (no path: a path of the publisher's machine means nothing on the user's).</summary>
    public static IReadOnlyList<string> FolderWords { get; } = ["cwd", "project", "data", "temp"];

    /// <summary>Whether nothing is granted.</summary>
    public bool IsEmpty => Net.Count == 0 && Fs.Count == 0 && FsRead.Count == 0 && Env.Count == 0;

    /// <summary>The values of one key (<see cref="Keys"/>).</summary>
    public IReadOnlyList<string> Get(string key) => key switch
    {
        "net" => Net,
        "fs" => Fs,
        "fs-read" => FsRead,
        "env" => Env,
        _ => []
    };

    /// <summary>The capability (<see cref="FletCapabilities"/>) a sandbox key needs the package to declare.</summary>
    public static string CapabilityOf(string key) => key switch
    {
        "net" => FletCapabilities.Net,
        "env" => FletCapabilities.Env,
        _ => FletCapabilities.Fs
    };

    /// <summary>
    /// What <paramref name="wider"/> grants that this sandbox does not, one <c>key value</c> per item: an update whose
    /// sandbox is wider asks again. <c>fs</c> covers <c>fs-read</c>; <c>project</c> covers <c>cwd</c> only when the
    /// command runs inside the project, so it is still counted as new.
    /// </summary>
    public IReadOnlyList<string> Added(FletCommandSandbox wider)
    {
        List<string> added = [];
        foreach (string key in Keys)
        {
            foreach (string value in wider.Get(key))
            {
                bool held = Get(key).Contains(value, StringComparer.Ordinal) ||
                            (key == "fs-read" && Fs.Contains(value, StringComparer.Ordinal));
                if (!held)
                    added.Add($"{key} {value}");
            }
        }
        return added;
    }

    /// <summary>Why <paramref name="value"/> cannot stand under <paramref name="key"/>, or null when it can.</summary>
    public static string? Refusal(string key, string value)
    {
        switch (key)
        {
            case "fs":
            case "fs-read":
                if (!FolderWords.Contains(value, StringComparer.Ordinal))
                {
                    return $"'{value}' is not a folder a command can be given: write one of {string.Join(", ", FolderWords)} " +
                           "(cwd: the folder it runs in; project: the project around it; data: its own folder; temp: a fresh " +
                           "folder per run). A path would name a folder of the publisher's machine.";
                }
                return null;
            case "net":
                return FletNetGrant.TryParse(value, out _, out string? error) ? null : error;
            case "env":
                return FletRuntimeGrants.IsVariablePattern(value)
                    ? null
                    : $"'{value}' is not an environment variable name (letters, digits and '_', a trailing '*' for a prefix).";
            default:
                return $"Unknown sandbox key '{key}': expected {string.Join(", ", Keys)}.";
        }
    }
}

/// <summary>The rules of a command's name, the same in the manifest, at publish, on the registry and at install.</summary>
public static class FletCommandNames
{
    /// <summary>The longest command name.</summary>
    public const int MaxLength = 32;

    private static readonly HashSet<string> WindowsDevices = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul", "clock",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
    };

    /// <summary>Whether <paramref name="name"/> may name a command.</summary>
    public static bool IsValid(string? name) => Refusal(name) is null;

    /// <summary>
    /// Why <paramref name="name"/> cannot name a command, or null: lowercase letters, digits and <c>-</c>, starting
    /// with a letter, not ending with <c>-</c>, at most <see cref="MaxLength"/>; no <c>.</c> (Windows would read an
    /// extension); not <c>frog</c>, <c>frog-…</c> or <c>froglet…</c> (the toolchain's); not a Windows device name.
    /// </summary>
    public static string? Refusal(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return "a command needs a name.";
        if (name.Length > MaxLength)
            return $"'{name}' is longer than {MaxLength} characters.";
        if (!char.IsAsciiLetterLower(name[0]))
            return $"'{name}' must start with a lowercase letter.";
        foreach (char character in name)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '-')
                return $"'{name}' may hold lowercase letters, digits and '-' only.";
        }
        if (name.EndsWith('-') || name.Contains("--", StringComparison.Ordinal))
            return $"'{name}' may not end with '-' or hold '--'.";
        if (name == "frog" || name.StartsWith("frog-", StringComparison.Ordinal) ||
            name.StartsWith("froglet", StringComparison.Ordinal))
            return $"'{name}' is reserved for Froglet's own tools.";
        if (WindowsDevices.Contains(name))
            return $"'{name}' is a device name on Windows and cannot be a program.";
        return null;
    }

    /// <summary>Whether <paramref name="function"/> names a function: identifiers joined by <c>.</c>, eight at most.</summary>
    public static bool IsFunctionReference(string? function)
    {
        if (string.IsNullOrEmpty(function) || function.Length > 256)
            return false;
        string[] segments = function.Split('.');
        return segments.Length <= 8 && segments.All(segment =>
            segment.Length > 0 && (char.IsAsciiLetter(segment[0]) || segment[0] == '_') &&
            segment.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'));
    }
}
