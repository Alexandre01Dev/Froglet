using System.Text;
using Froglet.Packages.Projects;

namespace Froglet.Cli;

internal sealed class WizardCancelledException() : Exception("wizard cancelled");

/// <summary>
/// The questions of <c>frog new</c>'s wizard and of <c>frog config</c>: each shows its default, Enter takes it, and an
/// answer that does not fit is asked again with the reason. In an interactive terminal, renders a styled keyboard
/// selector (arrows / <c>j</c>/<c>k</c>, Space, Yes/No pill, Esc/Ctrl+C to cancel); falls back to line-oriented prompts
/// when stdin/stdout is redirected or <c>TERM=dumb</c>. Zero reflection (Native AOT safe).
/// </summary>
internal sealed class Prompter(Terminal output, TextReader input)
{
    /// <summary>How many times a question is asked again before giving up (input that never fits, such as a closed pipe).</summary>
    private const int MaxTries = 5;

    private bool UseKeySelector => output.AnsiKeys && !Console.IsInputRedirected;

    public void Step(int index, int total, string title)
    {
        output.Line();
        string badge = output.Dim($"[{index}/{total}]");
        output.Line($"  {badge} {output.Cyan(title)}");
    }

    private string ReadAnswer()
    {
        Console.Out.Flush();
        if (UseKeySelector)
            return ReadInteractiveLine();
        string? line = input.ReadLine();
        if (line is null)
            throw new CliUsageException("the wizard's input ended before every question was answered.");
        if (!output.Interactive)
            output.Line(line);
        return line.Trim();
    }

    private static string ReadInteractiveLine()
    {
        StringBuilder buffer = new();
        while (true)
        {
            ConsoleKeyInfo key = ReadKeySafe();
            if (key.Key == ConsoleKey.Escape || (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control)))
                throw new WizardCancelledException();
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Out.Write("\n");
                return buffer.ToString().Trim();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                    Console.Out.Write("\b \b");
                }
                continue;
            }
            if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
                Console.Out.Write(key.KeyChar);
            }
        }
    }

    private static ConsoleKeyInfo ReadKeySafe()
    {
        bool prevTreat = Console.TreatControlCAsInput;
        try
        {
            Console.TreatControlCAsInput = true;
            return Console.ReadKey(intercept: true);
        }
        finally
        {
            Console.TreatControlCAsInput = prevTreat;
        }
    }

    private void Ask(string question, string hint)
    {
        output.Line();
        output.Line(output.Bold(output.Green("? ")) + output.Bold(question));
        if (hint.Length > 0)
            output.Line("  " + output.Dim(hint));
    }

    private void Prompt(string? @default) =>
        Console.Out.Write("  " + (@default is { Length: > 0 } ? output.Dim($"[{@default}] ") : "") + output.Cyan("› "));

    /// <summary>A free text; <paramref name="check"/> says why an answer is refused (null: taken).</summary>
    public string Text(string question, string hint, string? @default, Func<string, string?> check)
    {
        Ask(question, UseKeySelector ? AddEscHint(hint) : hint);
        for (int attempt = 0; attempt < MaxTries; attempt++)
        {
            Prompt(@default);
            string answer = ReadAnswer();
            if (answer.Length == 0 && @default is not null)
                answer = @default;
            if (check(answer) is not { } error)
                return answer;
            output.Line("  " + output.Red("✗ ") + error);
        }
        throw new CliUsageException($"no answer fitted: {question}");
    }

    /// <summary>One choice, by arrow/j/k selector in TTY or number/word in plain mode.</summary>
    public string Choose(string question, IReadOnlyList<FrogProjectChoice> choices, string @default,
        Func<string, string?>? check = null)
    {
        if (UseKeySelector && choices.Count > 0)
            return ChooseInteractive(question, choices, @default, check);

        Ask(question, check is null ? "" : "a number, or type another value");
        ListChoices(choices, [@default]);
        for (int attempt = 0; attempt < MaxTries; attempt++)
        {
            Prompt(@default);
            string answer = ReadAnswer();
            if (answer.Length == 0)
                return @default;
            if (Pick(choices, answer) is { } picked)
                return picked;
            if (check is not null && check(answer) is null)
                return answer;
            output.Line("  " + output.Red("✗ ") + (check?.Invoke(answer) ?? $"'{answer}' is not one of the choices."));
        }
        throw new CliUsageException($"no answer fitted: {question}");
    }

    private string ChooseInteractive(string question, IReadOnlyList<FrogProjectChoice> choices, string @default,
        Func<string, string?>? check)
    {
        string hint = check is null
            ? "↑/↓ or j/k move · Enter confirm · Esc cancel"
            : "↑/↓ or j/k move · Enter confirm · / custom · Esc cancel";
        Ask(question, hint);
        int cursor = Math.Max(0, IndexOfValue(choices, @default));
        int width = choices.Max(c => c.Label.Length);
        int rendered = 0;
        while (true)
        {
            ClearBlock(rendered);
            for (int i = 0; i < choices.Count; i++)
            {
                FrogProjectChoice choice = choices[i];
                bool focused = i == cursor;
                string arrow = focused ? output.BrightGreen("❯") : " ";
                string radio = focused ? output.Green("●") : output.Dim("○");
                string label = focused ? output.Bold(Terminal.PadVisible(choice.Label, width)) : Terminal.PadVisible(choice.Label, width);
                string help = choice.Help.Length > 0 ? "  " + output.Dim(Terminal.Truncate(choice.Help, Math.Max(20, output.Width - width - 10))) : "";
                output.Line($"  {arrow} {radio} {label}{help}");
            }
            rendered = choices.Count;
            Console.Out.Flush();

            ConsoleKeyInfo key = ReadKeySafe();
            if (key.Key == ConsoleKey.Escape || (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control)))
                throw new WizardCancelledException();
            if (key.Key == ConsoleKey.UpArrow || key.KeyChar is 'k' or 'K')
                cursor = (cursor - 1 + choices.Count) % choices.Count;
            else if (key.Key == ConsoleKey.DownArrow || key.KeyChar is 'j' or 'J')
                cursor = (cursor + 1) % choices.Count;
            else if (key.Key == ConsoleKey.Home)
                cursor = 0;
            else if (key.Key == ConsoleKey.End)
                cursor = choices.Count - 1;
            else if (key.KeyChar is >= '1' and <= '9' && (key.KeyChar - '1') < choices.Count)
                cursor = key.KeyChar - '1';
            else if (check is not null && key.KeyChar == '/')
            {
                ClearBlock(rendered);
                return Text("Custom value", "Esc cancels", @default, answer => check(answer));
            }
            else if (key.Key == ConsoleKey.Enter)
            {
                ClearBlock(rendered);
                output.Line("  " + output.Green("✓ ") + output.Bold(choices[cursor].Label));
                return choices[cursor].Value;
            }
        }
    }

    /// <summary>Several choices, interactive Space toggle in TTY or comma-separated in plain mode; <c>-</c> for none.</summary>
    public IReadOnlyList<string> ChooseMany(string question, IReadOnlyList<FrogProjectChoice> choices,
        IReadOnlyList<string> defaults, bool allowNone)
    {
        if (UseKeySelector && choices.Count > 0)
            return ChooseManyInteractive(question, choices, defaults, allowNone);

        Ask(question, "numbers or names, separated by commas" + (allowNone ? "; - for none" : ""));
        ListChoices(choices, defaults);
        string shown = defaults.Count == 0 ? "-" : string.Join(",", defaults);
        for (int attempt = 0; attempt < MaxTries; attempt++)
        {
            Prompt(shown);
            string answer = ReadAnswer();
            if (answer.Length == 0)
                return defaults;
            if (answer == "-")
            {
                if (allowNone)
                    return [];
                output.Line("  " + output.Red("✗ ") + "take at least one.");
                continue;
            }
            List<string> picked = [];
            string? wrong = null;
            foreach (string word in answer.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                if (Pick(choices, word) is { } value)
                {
                    if (!picked.Contains(value))
                        picked.Add(value);
                }
                else
                {
                    wrong = word;
                    break;
                }
            }
            if (wrong is null)
                return picked;
            output.Line("  " + output.Red("✗ ") + $"'{wrong}' is not one of the choices.");
        }
        throw new CliUsageException($"no answer fitted: {question}");
    }

    private IReadOnlyList<string> ChooseManyInteractive(string question, IReadOnlyList<FrogProjectChoice> choices,
        IReadOnlyList<string> defaults, bool allowNone)
    {
        Ask(question, "↑/↓ or j/k move · Space toggle · Enter confirm · Esc cancel");
        bool[] selected = new bool[choices.Count];
        for (int i = 0; i < choices.Count; i++)
            selected[i] = defaults.Contains(choices[i].Value, StringComparer.OrdinalIgnoreCase);

        int cursor = 0;
        int width = choices.Max(c => c.Label.Length);
        int rendered = 0;
        string? error = null;
        while (true)
        {
            ClearBlock(rendered);
            for (int i = 0; i < choices.Count; i++)
            {
                FrogProjectChoice choice = choices[i];
                bool focused = i == cursor;
                string arrow = focused ? output.BrightGreen("❯") : " ";
                string box = selected[i] ? output.Green("[✓]") : output.Dim("[ ]");
                string label = focused ? output.Bold(Terminal.PadVisible(choice.Label, width)) : Terminal.PadVisible(choice.Label, width);
                string help = choice.Help.Length > 0 ? "  " + output.Dim(Terminal.Truncate(choice.Help, Math.Max(20, output.Width - width - 13))) : "";
                output.Line($"  {arrow} {box} {label}{help}");
            }
            int lines = choices.Count;
            if (error is not null)
            {
                output.Line("  " + output.Red("✗ ") + error);
                lines++;
            }
            rendered = lines;
            Console.Out.Flush();

            ConsoleKeyInfo key = ReadKeySafe();
            error = null;
            if (key.Key == ConsoleKey.Escape || (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control)))
                throw new WizardCancelledException();
            if (key.Key == ConsoleKey.UpArrow || key.KeyChar is 'k' or 'K')
                cursor = (cursor - 1 + choices.Count) % choices.Count;
            else if (key.Key == ConsoleKey.DownArrow || key.KeyChar is 'j' or 'J')
                cursor = (cursor + 1) % choices.Count;
            else if (key.Key == ConsoleKey.Spacebar)
                selected[cursor] = !selected[cursor];
            else if (key.KeyChar is >= '1' and <= '9' && (key.KeyChar - '1') < choices.Count)
            {
                int idx = key.KeyChar - '1';
                cursor = idx;
                selected[idx] = !selected[idx];
            }
            else if (key.Key == ConsoleKey.Enter)
            {
                List<string> picked = [];
                for (int i = 0; i < choices.Count; i++)
                {
                    if (selected[i])
                        picked.Add(choices[i].Value);
                }
                if (picked.Count == 0 && !allowNone)
                {
                    error = "take at least one.";
                    continue;
                }
                ClearBlock(rendered);
                string summary = picked.Count == 0 ? output.Dim("none") : string.Join(", ", picked);
                output.Line("  " + output.Green("✓ ") + summary);
                return picked;
            }
        }
    }

    /// <summary>Yes or no.</summary>
    public bool YesNo(string question, string hint, bool @default)
    {
        if (UseKeySelector)
            return YesNoInteractive(question, hint, @default);

        Ask(question, hint);
        for (int attempt = 0; attempt < MaxTries; attempt++)
        {
            Prompt(@default ? "Y/n" : "y/N");
            string answer = ReadAnswer().ToLowerInvariant();
            if (answer.Length == 0)
                return @default;
            if (answer is "y" or "yes" or "o" or "oui")
                return true;
            if (answer is "n" or "no" or "non")
                return false;
            output.Line("  " + output.Red("✗ ") + "y or n.");
        }
        throw new CliUsageException($"no answer fitted: {question}");
    }

    private bool YesNoInteractive(string question, string hint, bool @default)
    {
        Ask(question, AddEscHint(hint));
        bool value = @default;
        int rendered = 0;
        while (true)
        {
            ClearBlock(rendered);
            string yes = value ? output.BrightGreen("[ Yes ]") : output.Dim("  Yes  ");
            string no = !value ? output.Red("[ No ]") : output.Dim("  No  ");
            output.Line($"  {yes}  {no}   " + output.Dim("←/→ or y/n · Enter confirm · Esc cancel"));
            rendered = 1;
            Console.Out.Flush();

            ConsoleKeyInfo key = ReadKeySafe();
            if (key.Key == ConsoleKey.Escape || (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control)))
                throw new WizardCancelledException();
            if (key.Key is ConsoleKey.LeftArrow or ConsoleKey.RightArrow or ConsoleKey.Tab || key.KeyChar is 'h' or 'l' or ' ')
                value = !value;
            else if (key.KeyChar is 'y' or 'Y' or 'o' or 'O')
                value = true;
            else if (key.KeyChar is 'n' or 'N')
                value = false;
            else if (key.Key == ConsoleKey.Enter)
            {
                ClearBlock(rendered);
                output.Line("  " + (value ? output.Green("✓ Yes") : output.Dim("✓ No")));
                return value;
            }
        }
    }

    private static void ClearBlock(int lines)
    {
        if (lines <= 0)
            return;
        Console.Out.Write($"\u001b[{lines}A\u001b[J");
    }

    private static string AddEscHint(string hint) =>
        hint.Length == 0 ? "Esc cancel" : $"{hint} · Esc cancel";

    private static int IndexOfValue(IReadOnlyList<FrogProjectChoice> choices, string value)
    {
        for (int i = 0; i < choices.Count; i++)
        {
            if (string.Equals(choices[i].Value, value, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private void ListChoices(IReadOnlyList<FrogProjectChoice> choices, IReadOnlyList<string> marked)
    {
        int width = choices.Max(choice => choice.Label.Length);
        for (int index = 0; index < choices.Count; index++)
        {
            FrogProjectChoice choice = choices[index];
            string mark = marked.Contains(choice.Value) ? output.Green("●") : output.Dim("○");
            string number = output.Dim($"{index + 1,2}");
            output.Line($"  {number} {mark} {Terminal.PadVisible(choice.Label, width)}  {output.Dim(choice.Help)}");
        }
    }

    private static string? Pick(IReadOnlyList<FrogProjectChoice> choices, string answer)
    {
        if (int.TryParse(answer, out int number) && number >= 1 && number <= choices.Count)
            return choices[number - 1].Value;
        return choices.FirstOrDefault(choice =>
            string.Equals(choice.Value, answer, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(choice.Label, answer, StringComparison.OrdinalIgnoreCase))?.Value;
    }
}
