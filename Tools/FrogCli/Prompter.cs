using Froglet.Packages.Projects;

namespace Froglet.Cli;

/// <summary>
/// The questions of <c>frog new</c>'s wizard and of <c>frog config</c>: each shows its default, Enter takes it, and an
/// answer that does not fit is asked again with the reason. Answers are read a line at a time, from the terminal or,
/// with <c>--wizard</c>, from whatever standard input holds (a script, a test).
/// </summary>
internal sealed class Prompter(Terminal output, TextReader input)
{
    /// <summary>How many times a question is asked again before giving up (input that never fits, such as a closed pipe).</summary>
    private const int MaxTries = 5;

    private string ReadAnswer()
    {
        Console.Out.Flush();
        string? line = input.ReadLine();
        if (line is null)
            throw new CliUsageException("the wizard's input ended before every question was answered.");
        if (!output.Interactive)
            output.Line(line);
        return line.Trim();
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
        Ask(question, hint);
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

    /// <summary>One choice, by its number or its word; an open question also takes another word that <paramref name="check"/> accepts.</summary>
    public string Choose(string question, IReadOnlyList<FrogProjectChoice> choices, string @default,
        Func<string, string?>? check = null)
    {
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

    /// <summary>Several choices, numbers or words separated by commas or spaces; <c>-</c> for none.</summary>
    public IReadOnlyList<string> ChooseMany(string question, IReadOnlyList<FrogProjectChoice> choices,
        IReadOnlyList<string> defaults, bool allowNone)
    {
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

    /// <summary>Yes or no.</summary>
    public bool YesNo(string question, string hint, bool @default)
    {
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
