namespace Froglet.Packages;

/// <summary>
/// A runnable example of a page: its code, the output it must print (or null), its first line in the page, and the
/// output surface it is shown on (<c>console</c>, the only one today; a later one, such as a live preview, is named
/// with <c>surface=…</c> on the fence), and the fence's words after the language (<c>run expect=FLET1739 exit=1</c>).
/// </summary>
public sealed record FrogRunnableExample(string Page, int Line, string Code, string? ExpectedOutput, string Surface = "console", string Arguments = "");

/// <summary>
/// The runnable examples of a package's Markdown (README and docs pages): a fenced block whose info string is
/// <c>froglet run</c> (or <c>flet run</c>) is an example readers can run in their browser on frogpkg; an
/// <c>output</c> block right after it (blank lines between them allowed) is the output it prints. <c>frog publish</c>
/// runs every example against the package before sending it, like cargo's doc tests, and refuses one that fails or
/// prints something else; so the output a page shows next to Run is the output the code gives.
/// </summary>
public static class FrogRunnableExamples
{
    public const int MaxExamples = 200;

    /// <summary>The surfaces frogpkg and frog publish know. An example on another one is kept, shown as not runnable.</summary>
    public static readonly IReadOnlyList<string> Surfaces = ["console"];

    /// <summary>The surface a fence's words name: <c>surface=name</c>, <c>console</c> when none does.</summary>
    public static string SurfaceOf(string arguments)
    {
        foreach (string word in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith("surface=", StringComparison.Ordinal))
                return word[8..];
        }
        return "console";
    }

    /// <summary>
    /// Whether a page shows, after a run, the values each line computed: yes unless the fence says <c>values=off</c>
    /// (an example whose values would only distract, or that loops too much for a trace to be useful).
    /// </summary>
    public static bool ShowsValues(string arguments) =>
        !arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("values=off", StringComparer.Ordinal);

    /// <summary>
    /// Whether the fence runs a frog command on the block (<c>frog=check,main.flet</c>: frog examples check runs it, see
    /// Froglet.CodeRun.CodeRunCommands) rather than the block as a program: a page shows it with its output, without Run.
    /// </summary>
    public static bool IsCommand(string arguments) =>
        arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => word.StartsWith("frog=", StringComparison.Ordinal));

    public static IReadOnlyList<FrogRunnableExample> Extract(string page, string markdown)
    {
        List<FrogRunnableExample> examples = [];
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int index = 0;
        while (index < lines.Length && examples.Count < MaxExamples)
        {
            if (!TryOpen(lines[index], out string fence, out string info))
            {
                index++;
                continue;
            }
            int start = index;
            (string body, int next) = Body(lines, index + 1, fence);
            index = next;
            string[] words = info.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2 || words[0] is not ("froglet" or "flet") || !words.Contains("run"))
                continue;
            string? expected = null;
            int look = index;
            while (look < lines.Length && lines[look].Trim().Length == 0)
                look++;
            if (look < lines.Length && TryOpen(lines[look], out string outputFence, out string outputInfo) && outputInfo.Trim() == "output")
            {
                (expected, index) = Body(lines, look + 1, outputFence);
            }
            string arguments = string.Join(' ', words.Skip(1));
            examples.Add(new FrogRunnableExample(page, start + 1, body, expected, SurfaceOf(arguments), arguments));
        }
        return examples;
    }

    /// <summary>Whether the output a run printed is the one the page records: line ends and trailing blanks aside.</summary>
    public static bool SameOutput(string actual, string expected) => Normalize(actual) == Normalize(expected);

    private static string Normalize(string text) =>
        string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => line.TrimEnd())).TrimEnd('\n');

    private static bool TryOpen(string line, out string fence, out string info)
    {
        string trimmed = line.TrimStart();
        fence = info = "";
        if (line.Length - trimmed.Length > 3)
            return false;
        char marker = trimmed.Length > 0 ? trimmed[0] : ' ';
        if (marker is not ('`' or '~'))
            return false;
        int count = trimmed.TakeWhile(character => character == marker).Count();
        if (count < 3)
            return false;
        fence = new string(marker, count);
        info = trimmed[count..].Trim();
        return marker != '`' || !info.Contains('`');
    }

    private static (string Body, int Next) Body(string[] lines, int index, string fence)
    {
        List<string> body = [];
        for (; index < lines.Length; index++)
        {
            string trimmed = lines[index].Trim();
            if (trimmed.StartsWith(fence, StringComparison.Ordinal) && trimmed.TrimStart(fence[0]).Length == 0)
                return (string.Join('\n', body), index + 1);
            body.Add(lines[index]);
        }
        return (string.Join('\n', body), index);
    }
}
