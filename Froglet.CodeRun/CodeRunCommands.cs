using System.Text.RegularExpressions;

namespace Froglet.CodeRun;

/// <summary>
/// A command example: a frog command run on the example's files, rather than its program run as a page runs it, so
/// that the docs' pages about frog's tools show what frog really prints. The example gives the words after
/// <c>frog</c> (<c>check main.flet</c>, <c>explain FLET1215</c>, <c>test sum_test.flet</c>, <c>lower tavern.dlg</c>);
/// only the commands of <see cref="Commands"/>, which read files and print, never one that installs, publishes, logs
/// in or writes outside its folder.
/// <para>
/// <c>frog examples check</c> runs frog itself as a process in a scratch folder holding the example's files, colours
/// off, its errors written to its standard output (<see cref="MergeStreamsVariable"/>) so the output is the terminal's,
/// in order; its standard input is the example's. The output is compared with the expected one as a program's is, after
/// <see cref="Masked"/>: the scratch folder's path reads <c>.</c>, and any duration (<c>33 ms</c>, <c>1.2 s</c>) matches
/// any other. <c>frog test</c> runs the example's code with frog's own host, as on a reader's machine, not in a page's
/// sandbox: command examples are for a docs site's own pages, run by its CI. A page shows the command and its expected
/// output, without Run; <c>frog publish</c> does not run them.
/// </para>
/// </summary>
public static partial class CodeRunCommands
{
    /// <summary>The commands an example may run.</summary>
    public static readonly IReadOnlyList<string> Commands = ["check", "test", "explain", "lower"];

    public const int MaxWords = 16;
    public const int MaxWordLength = 200;

    /// <summary>A command example's files: any relative path under its folder, its own three files aside.</summary>
    public const int MaxFiles = 64;
    public const int MaxTotalChars = 1024 * 1024;
    public const int MaxPathLength = 200;

    /// <summary>The longest a command may run before it is stopped and the example fails.</summary>
    public static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(2);

    /// <summary>The most output kept of a command; the rest is dropped and the comparison fails.</summary>
    public const int MaxOutputChars = 1024 * 1024;

    /// <summary>Set to <c>1</c> in frog's environment, frog writes its errors to its standard output.</summary>
    public const string MergeStreamsVariable = "FROG_STDERR_TO_STDOUT";

    /// <summary>The tier a command example's outcome is reported on.</summary>
    public const string Tier = "frog";

    /// <summary>The words of a command line, split on blanks, a leading <c>frog</c> dropped: no quoting.</summary>
    public static IReadOnlyList<string> Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        string[] words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && words[0] == "frog" ? words[1..] : words;
    }

    /// <summary>What is wrong with the command's words, in a sentence, or null.</summary>
    public static string? Problem(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (words.Count == 0)
            return "The command is empty: it names a frog command, such as check main.flet.";
        if (words.Count > MaxWords)
            return $"The command has more than {MaxWords} words.";
        if (!Commands.Contains(words[0], StringComparer.Ordinal))
        {
            return $"'{CodeRunValidation.Shown(words[0])}' is not a command an example may run: " +
                   string.Join(", ", Commands) + ".";
        }
        foreach (string word in words)
        {
            if (WordProblem(word) is { } problem)
                return problem;
        }
        return null;
    }

    /// <summary>
    /// A word is letters, digits and <c>. _ - / = , @ +</c>: nothing a shell or Windows would read otherwise, no path
    /// that leaves the example's folder (<c>..</c>, a root; a drive's colon and <c>~</c> are not among the characters).
    /// </summary>
    private static string? WordProblem(string word)
    {
        if (word.Length is 0 or > MaxWordLength ||
            !word.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '/' or '=' or ',' or '@' or '+'))
            return $"The word '{CodeRunValidation.Shown(word)}' holds a character a command example may not use.";
        foreach (string part in word.Split('='))
        {
            if (part.StartsWith('/') || part.Split('/').Contains(".."))
                return $"The word '{CodeRunValidation.Shown(word)}' names a path outside the example's folder.";
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a file a command example may have: relative, <c>/</c> between folders, each
    /// part letters, digits and <c>. _ -</c>, not <c>.</c> or <c>..</c>, not a Windows device name.
    /// </summary>
    public static bool IsValidPath(string? path)
    {
        if (path is null || path.Length is 0 or > MaxPathLength)
            return false;
        foreach (string part in path.Split('/'))
        {
            if (part.Length == 0 || part is "." or ".." || part.EndsWith('.') ||
                !part.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
                return false;
            string stem = part.Split('.')[0].ToLowerInvariant();
            if (stem is "con" or "prn" or "aux" or "nul" ||
                (stem.Length == 4 && (stem.StartsWith("com", StringComparison.Ordinal) || stem.StartsWith("lpt", StringComparison.Ordinal)) &&
                 char.IsAsciiDigit(stem[3])))
                return false;
        }
        return true;
    }

    /// <summary>What is wrong with a command example's files, in a sentence, or null.</summary>
    public static string? FilesProblem(IReadOnlyList<CodeRunFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count > MaxFiles)
            return $"A command example has at most {MaxFiles} files.";
        long total = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (CodeRunFile file in files)
        {
            if (!IsValidPath(file.Name))
                return $"The file '{CodeRunValidation.Shown(file.Name)}' is not a relative path of letters, digits, '.', '_' and '-'.";
            if (!seen.Add(file.Name))
                return $"The file '{CodeRunValidation.Shown(file.Name)}' is given twice.";
            total += file.Text.Length;
        }
        return total > MaxTotalChars ? $"A command example's files hold at most {MaxTotalChars / 1024} K characters." : null;
    }

    /// <summary>
    /// A command's output as it is compared: <paramref name="folder"/> (the scratch folder it ran in) reads <c>.</c>,
    /// a path under it reads relative, and every duration reads <c>N ms</c> (unless <paramref name="durations"/> is false: a
    /// report keeps them). With no folder, only the durations.
    /// </summary>
    public static string Masked(string output, string? folder = null, bool durations = true)
    {
        ArgumentNullException.ThrowIfNull(output);
        string text = output.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(folder))
        {
            foreach (string spelling in Spellings(folder))
            {
                text = text.Replace(spelling + "/", "", StringComparison.Ordinal)
                    .Replace(spelling + "\\", "", StringComparison.Ordinal)
                    .Replace(spelling, ".", StringComparison.Ordinal);
            }
        }
        return durations ? Durations().Replace(text, "N ms") : text;
    }

    /// <summary>The ways a folder's path can appear: as given, with either separator, and macOS's /private view of /var and /tmp.</summary>
    private static IEnumerable<string> Spellings(string folder)
    {
        string full = folder.TrimEnd('/', '\\');
        HashSet<string> spellings = new(StringComparer.Ordinal) { full, full.Replace('\\', '/'), full.Replace('/', '\\') };
        if (full.StartsWith("/var/", StringComparison.Ordinal) || full.StartsWith("/tmp/", StringComparison.Ordinal))
            spellings.Add("/private" + full);
        // The longest first: /private/var/… before /var/….
        return spellings.OrderByDescending(spelling => spelling.Length);
    }

    /// <summary>Whether <paramref name="output"/> holds <paramref name="code"/> as a word (<c>error FLET1215:</c>).</summary>
    public static bool Reports(string output, string code) =>
        Regex.IsMatch(output, @"(?<![A-Za-z0-9])" + Regex.Escape(code) + @"(?![A-Za-z0-9])", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"(?<![A-Za-z0-9.])\d+(?:\.\d+)? (?:ms|s)(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Durations();
}
