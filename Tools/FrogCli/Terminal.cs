using System.Text;

namespace Froglet.Cli;

/// <summary>
/// What the output can do. Interactive means a real terminal that is not CI, not <c>TERM=dumb</c>,
/// not <c>NO_COLOR</c> and not <c>--plain</c>: only then are colors, frogs and the animated river
/// used. Everything else gets plain, stable, line-oriented text.
/// </summary>
internal sealed class Terminal
{
    public const string Reset = "\u001b[0m";

    private Terminal(bool interactive, bool ansiKeys, int width)
    {
        Interactive = interactive;
        AnsiKeys = ansiKeys;
        Width = width;
    }

    public bool Interactive { get; }

    public bool AnsiKeys { get; }

    public int Width { get; }

    public static Terminal Detect(bool forcePlain)
    {
        bool redirected = Console.IsOutputRedirected;
        bool noColor = Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 };
        bool ci = IsSet("CI") || IsSet("GITHUB_ACTIONS") || IsSet("GITLAB_CI") || IsSet("TF_BUILD") || IsSet("BUILDKITE");
        bool dumb = string.Equals(Environment.GetEnvironmentVariable("TERM"), "dumb", StringComparison.Ordinal);
        bool ansiKeys = !forcePlain && !redirected && !Console.IsInputRedirected && !ci && !dumb;
        bool interactive = !forcePlain && !redirected && !noColor && !ci && !dumb;
        int width = 80;
        if (!redirected)
        {
            try
            {
                width = Console.WindowWidth > 0 ? Console.WindowWidth : 80;
            }
            catch (IOException)
            {
            }
        }
        return new Terminal(interactive, ansiKeys, width);

        static bool IsSet(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value &&
            !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) && value != "0";
    }

    /// <summary>Wraps <paramref name="text"/> in an SGR sequence, when colors are allowed.</summary>
    public string Paint(string text, string sgr) =>
        Interactive && text.Length > 0 ? $"\u001b[{sgr}m{text}{Reset}" : text;

    public string Bold(string text) => Paint(text, "1");

    public string Dim(string text) => Paint(text, "2");

    public string Green(string text) => Paint(text, "38;5;114");

    public string BrightGreen(string text) => Paint(text, "1;38;5;82");

    public string Red(string text) => Paint(text, "38;5;203");

    public string Yellow(string text) => Paint(text, "38;5;221");

    public string Cyan(string text) => Paint(text, "38;5;80");

    public void Line(string text = "") => Console.Out.Write(text + "\n");

    public void Error(string text = "") => Console.Error.Write(text + "\n");

    /// <summary>The visible width of a string, ignoring escape sequences.</summary>
    public static int VisibleLength(string text)
    {
        int length = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\u001b')
            {
                while (index < text.Length && text[index] != 'm')
                    index++;
                continue;
            }
            if (!char.IsLowSurrogate(text[index]))
                length++;
        }
        return length;
    }

    public static string PadVisible(string text, int width)
    {
        int visible = VisibleLength(text);
        return visible >= width ? text : text + new string(' ', width - visible);
    }

    public static string Truncate(string text, int width)
    {
        if (width <= 1)
            return "";
        if (text.Length <= width)
            return text;
        StringBuilder builder = new(text[..(width - 1)]);
        builder.Append('…');
        return builder.ToString();
    }
}
