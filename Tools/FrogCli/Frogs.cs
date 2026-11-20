using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// The frogs of the CLI. Each drawing has a parallel colour mask of the same shape: one letter per
/// character names its palette entry, so the art stays readable as plain text and the colouring is
/// exact.
/// </summary>
internal static class Frogs
{
    // Palette: g body, l light highlight, d legs, e eye white, p pupil, m mouth, t tear, w wordmark.
    private static readonly Dictionary<char, string> Palette = new()
    {
        ['g'] = "38;5;71",
        ['l'] = "38;5;114",
        ['d'] = "38;5;65",
        ['e'] = "1;38;5;231",
        ['p'] = "1;38;5;16;48;5;231",
        ['m'] = "38;5;174",
        ['t'] = "38;5;117",
        ['s'] = "38;5;102",
        ['y'] = "38;5;108",
    };

    private static readonly string[] BannerArt =
    [
        "    .-.   .-.    ",
        "   ( o )-( o )   ",
        " .-'         '-. ",
        "(  '-._____.-'  )",
        " '-._       _.-' ",
        "  _/ `-----' \\_  ",
        " (__/       \\__) ",
    ];

    private static readonly string[] BannerMask =
    [
        "    lll   lll    ",
        "   l e lgl e l   ",
        " ggg         ggg ",
        "g  mmmmmmmmmmm  g",
        " gggg       gggg ",
        "  dd ggggggg dd  ",
        " ddddd       ddddd",
    ];

    private static readonly string[] HappyArt =
    [
        "  (o)-(o)  ",
        " ( '._.' ) ",
        "  ^^   ^^  ",
    ];

    private static readonly string[] HappyMask =
    [
        "  lelglel  ",
        " g mmmmm g ",
        "  dd   dd  ",
    ];

    private static readonly string[] SadArt =
    [
        "  (-)-(-)  ",
        " ( .-'-. ) ",
        "  ^^   ^^  ",
    ];

    private static readonly string[] SadMask =
    [
        "  sesgses  ",
        " y mmmmm y ",
        "  ss   ss  ",
    ];

    public static int SmallWidth => HappyArt[0].Length;

    public static IReadOnlyList<string> Banner(Terminal terminal, string title, string subtitle)
    {
        string[] art = Paint(terminal, BannerArt, BannerMask);
        string[] text =
        [
            "",
            "",
            terminal.Bold(terminal.BrightGreen("frog")) + " " + terminal.Dim(FrogVersion.Text),
            terminal.Paint(title, "38;5;252"),
            terminal.Dim(subtitle),
            "",
            "",
        ];
        return art.Select((line, index) => "  " + line + "    " + text[index]).Select(line => line.TrimEnd()).ToArray();
    }

    public static string[] Happy(Terminal terminal) => Paint(terminal, HappyArt, HappyMask);

    public static string[] Sad(Terminal terminal) => Paint(terminal, SadArt, SadMask);

    /// <summary>A small frog on the left and text lines beside it, continuing below when longer.</summary>
    public static IEnumerable<string> Beside(string[] frog, IReadOnlyList<string> lines)
    {
        int count = Math.Max(frog.Length, lines.Count);
        string blank = new(' ', SmallWidth);
        for (int index = 0; index < count; index++)
        {
            string left = index < frog.Length ? frog[index] : blank;
            string right = index < lines.Count ? lines[index] : "";
            yield return ("  " + left + "  " + right).TrimEnd();
        }
    }

    private static string[] Paint(Terminal terminal, string[] art, string[] mask)
    {
        if (!terminal.Interactive)
            return art;
        string[] result = new string[art.Length];
        for (int row = 0; row < art.Length; row++)
        {
            StringBuilder builder = new();
            string? open = null;
            for (int column = 0; column < art[row].Length; column++)
            {
                char character = art[row][column];
                char key = column < mask[row].Length ? mask[row][column] : ' ';
                string? sgr = character == ' ' || !Palette.TryGetValue(key, out string? found) ? null : found;
                if (sgr != open)
                {
                    if (open is not null)
                        builder.Append(Terminal.Reset);
                    if (sgr is not null)
                        builder.Append("\u001b[").Append(sgr).Append('m');
                    open = sgr;
                }
                builder.Append(character);
            }
            if (open is not null)
                builder.Append(Terminal.Reset);
            result[row] = builder.ToString();
        }
        return result;
    }
}
