using System.Globalization;
using System.Text;

namespace Froglet.Evals;

/// <summary>What one model did under one condition.</summary>
/// <param name="Attempts">Attempts the model answered; those it could not answer are in <paramref name="Errors"/>.</param>
/// <param name="PassedFirst">Solved by the first answer.</param>
/// <param name="Solved">Solved within the condition's rounds.</param>
/// <param name="TokensKnown">False when some answer came without token counts; the token figures are then partial.</param>
/// <param name="FirstRoundOutcomes">How first answers that did not pass failed.</param>
/// <param name="FirstRoundCodes">The diagnostic codes of first answers that did not pass, most frequent first.</param>
public sealed record ConditionSummary(
    string Model,
    string Condition,
    int Attempts,
    int Errors,
    int PassedFirst,
    int Solved,
    double MeanRoundsWhenSolved,
    long InputTokens,
    long OutputTokens,
    bool TokensKnown,
    long PromptChars,
    long ReplyChars,
    IReadOnlyList<KeyValuePair<string, int>> FirstRoundOutcomes,
    IReadOnlyList<KeyValuePair<string, int>> FirstRoundCodes,
    IReadOnlyList<CategorySummary> Categories)
{
    public double PassAtFirst => Attempts == 0 ? 0 : (double)PassedFirst / Attempts;

    public double SolvedRate => Attempts == 0 ? 0 : (double)Solved / Attempts;

    /// <summary>Everything spent under the condition, failures included, for each task it solved: the price of a success.</summary>
    public double? TokensPerSolved => Solved == 0 ? null : (double)(InputTokens + OutputTokens) / Solved;
}

public sealed record CategorySummary(string Category, int Attempts, int PassedFirst, int Solved);

public sealed record EvalSummary(string Suite, IReadOnlyList<ConditionSummary> Conditions);

/// <summary>Turns attempts into the figures that compare conditions.</summary>
public static class EvalReport
{
    public static EvalSummary Summarize(IReadOnlyList<AttemptRecord> attempts)
    {
        List<ConditionSummary> conditions = [];
        foreach (IGrouping<(string Model, string Condition), AttemptRecord> group in attempts
                     .GroupBy(attempt => (attempt.Model, attempt.Condition))
                     .OrderBy(group => group.Key.Model, StringComparer.Ordinal)
                     .ThenBy(group => group.Key.Condition, StringComparer.Ordinal))
        {
            List<AttemptRecord> answered = group.Where(attempt => attempt.Error is null && attempt.Rounds.Count > 0).ToList();
            List<RoundRecord> rounds = answered.SelectMany(attempt => attempt.Rounds).ToList();
            List<AttemptRecord> solved = answered.Where(attempt => attempt.SolvedAtRound is not null).ToList();
            List<RoundRecord> failedFirst = answered
                .Where(attempt => attempt.SolvedAtRound != 1)
                .Select(attempt => attempt.Rounds[0])
                .ToList();

            conditions.Add(new ConditionSummary(
                group.Key.Model,
                group.Key.Condition,
                answered.Count,
                group.Count() - answered.Count,
                answered.Count(attempt => attempt.SolvedAtRound == 1),
                solved.Count,
                solved.Count == 0 ? 0 : solved.Average(attempt => attempt.SolvedAtRound!.Value),
                rounds.Sum(round => (long)(round.InputTokens ?? 0)),
                rounds.Sum(round => (long)(round.OutputTokens ?? 0)),
                rounds.Count > 0 && rounds.All(round => round.InputTokens is not null && round.OutputTokens is not null),
                rounds.Sum(round => (long)round.PromptChars),
                rounds.Sum(round => (long)round.ReplyChars),
                Count(failedFirst.Select(round => Name(round.Outcome))),
                Count(failedFirst.SelectMany(round => round.Codes)),
                answered
                    .GroupBy(attempt => attempt.Category, StringComparer.Ordinal)
                    .OrderBy(category => category.Key, StringComparer.Ordinal)
                    .Select(category => new CategorySummary(
                        category.Key,
                        category.Count(),
                        category.Count(attempt => attempt.SolvedAtRound == 1),
                        category.Count(attempt => attempt.SolvedAtRound is not null)))
                    .ToList()));
        }
        return new EvalSummary(attempts.Count > 0 ? attempts[0].Suite : "", conditions);
    }

    private static List<KeyValuePair<string, int>> Count(IEnumerable<string> values) => values
        .GroupBy(value => value, StringComparer.Ordinal)
        .Select(group => KeyValuePair.Create(group.Key, group.Count()))
        .OrderByDescending(pair => pair.Value)
        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
        .ToList();

    private static string Name(GradeOutcome outcome) => outcome switch
    {
        GradeOutcome.NoCode => "no code",
        GradeOutcome.CompileError => "does not compile",
        GradeOutcome.RuntimeError => "fails when run",
        GradeOutcome.BudgetExceeded => "does not end",
        GradeOutcome.WrongOutput => "wrong result",
        _ => "passed",
    };

    /// <summary>
    /// The 95 % Wilson interval of a proportion: with a few dozen tasks, the range a pass rate really stands for.
    /// </summary>
    public static (double Low, double High) Wilson(int successes, int total)
    {
        if (total == 0)
            return (0, 1);
        const double z = 1.96;
        double p = (double)successes / total;
        double denominator = 1 + z * z / total;
        double centre = (p + z * z / (2 * total)) / denominator;
        double margin = z * Math.Sqrt(p * (1 - p) / total + z * z / (4.0 * total * total)) / denominator;
        return (Math.Max(0, centre - margin), Math.Min(1, centre + margin));
    }

    public static string Markdown(EvalSummary summary)
    {
        StringBuilder text = new();
        text.Append($"# frog-evals: {summary.Suite}\n\n");
        if (summary.Conditions.Count == 0)
            return text.Append("No attempt recorded.\n").ToString();

        text.Append("| Model | Condition | Attempts | Pass at round 1 | 95 % range | Solved | Rounds when solved | Input tokens / attempt | Output tokens / attempt | Tokens per solved task |\n");
        text.Append("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|\n");
        foreach (ConditionSummary row in summary.Conditions)
        {
            (double low, double high) = Wilson(row.PassedFirst, row.Attempts);
            text.Append($"| {row.Model} | {row.Condition} | {row.Attempts} | {Percent(row.PassAtFirst)} | {Percent(low)}–{Percent(high)} | ")
                .Append($"{Percent(row.SolvedRate)} | {(row.Solved == 0 ? "–" : Number(row.MeanRoundsWhenSolved, "0.00"))} | ")
                .Append($"{PerAttempt(row, row.InputTokens)} | {PerAttempt(row, row.OutputTokens)} | ")
                .Append($"{(row.TokensKnown && row.TokensPerSolved is { } price ? Number(price, "0") : "–")} |\n");
        }

        if (summary.Conditions.Any(row => !row.TokensKnown))
        {
            text.Append("\nA dash in a token column: the model reported no token counts. Characters sent and received, per attempt:\n\n");
            text.Append("| Model | Condition | Characters sent | Characters received |\n|---|---|---:|---:|\n");
            foreach (ConditionSummary row in summary.Conditions.Where(row => !row.TokensKnown && row.Attempts > 0))
                text.Append($"| {row.Model} | {row.Condition} | {Number((double)row.PromptChars / row.Attempts, "0")} | {Number((double)row.ReplyChars / row.Attempts, "0")} |\n");
        }
        if (summary.Conditions.Any(row => row.Errors > 0))
        {
            text.Append("\nAttempts the model did not answer (not counted above): ")
                .Append(string.Join(", ", summary.Conditions.Where(row => row.Errors > 0).Select(row => $"{row.Model} / {row.Condition}: {row.Errors}")))
                .Append(".\n");
        }

        text.Append("\n## How first answers fail\n\n");
        foreach (ConditionSummary row in summary.Conditions)
        {
            text.Append($"- **{row.Model} / {row.Condition}**: ");
            if (row.FirstRoundOutcomes.Count == 0)
            {
                text.Append("every first answer passed.\n");
                continue;
            }
            text.Append(string.Join(", ", row.FirstRoundOutcomes.Select(pair => $"{pair.Key} {pair.Value}")));
            if (row.FirstRoundCodes.Count > 0)
                text.Append("; codes: ").Append(string.Join(", ", row.FirstRoundCodes.Take(10).Select(pair => $"{pair.Key} ×{pair.Value}")));
            text.Append(".\n");
        }

        text.Append("\n## Pass at round 1 by category\n\n");
        string[] categories = summary.Conditions
            .SelectMany(row => row.Categories.Select(category => category.Category))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        text.Append("| Model | Condition | ").Append(string.Join(" | ", categories)).Append(" |\n");
        text.Append("|---|---|").Append(string.Concat(categories.Select(_ => "---:|"))).Append('\n');
        foreach (ConditionSummary row in summary.Conditions)
        {
            text.Append($"| {row.Model} | {row.Condition} | ");
            text.Append(string.Join(" | ", categories.Select(name =>
                row.Categories.FirstOrDefault(category => category.Category == name) is { } found
                    ? $"{found.PassedFirst}/{found.Attempts}"
                    : "–")));
            text.Append(" |\n");
        }
        return text.ToString();
    }

    /// <summary>
    /// Two runs side by side — the same tasks in Froglet and in Python, say — restricted to the task ids both
    /// hold, so the figures count the same work. Costs are tokens when every answer reported them, characters
    /// sent and received otherwise (marked <c>chars</c>): never compare one with the other.
    /// </summary>
    /// <example>
    /// <code>
    /// string table = EvalReport.CompareMarkdown(
    ///     EvalRunner.ReadResults("runs/froglet/results.jsonl"), EvalRunner.ReadResults("runs/python/results.jsonl"));
    /// </code>
    /// </example>
    public static string CompareMarkdown(IReadOnlyList<AttemptRecord> first, IReadOnlyList<AttemptRecord> second)
    {
        HashSet<string> firstTasks = first.Select(attempt => attempt.Task).ToHashSet(StringComparer.Ordinal);
        HashSet<string> secondTasks = second.Select(attempt => attempt.Task).ToHashSet(StringComparer.Ordinal);
        HashSet<string> shared = firstTasks.Intersect(secondTasks, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);

        StringBuilder text = new("# frog-evals: comparison\n\n");
        text.Append($"{shared.Count} tasks in both runs");
        if (firstTasks.Count > shared.Count || secondTasks.Count > shared.Count)
            text.Append($" (left out: {firstTasks.Count - shared.Count} of the first run, {secondTasks.Count - shared.Count} of the second)");
        text.Append(".\n\n");
        if (shared.Count == 0)
            return text.Append("No task id is in both runs: nothing to compare.\n").ToString();

        text.Append("| Suite | Model | Condition | Attempts | Pass at round 1 | 95 % range | Solved | Cost per attempt | Cost per solved task |\n");
        text.Append("|---|---|---|---:|---:|---:|---:|---:|---:|\n");
        foreach (IReadOnlyList<AttemptRecord> run in new[] { first, second })
        {
            EvalSummary summary = Summarize(run.Where(attempt => shared.Contains(attempt.Task)).ToList());
            foreach (ConditionSummary row in summary.Conditions)
            {
                (double low, double high) = Wilson(row.PassedFirst, row.Attempts);
                (double cost, string unit) = row.TokensKnown
                    ? (row.InputTokens + row.OutputTokens, "tokens")
                    : ((double)(row.PromptChars + row.ReplyChars), "chars");
                string perAttempt = row.Attempts == 0 ? "–" : $"{Number(cost / row.Attempts, "0")} {unit}";
                string perSolved = row.Solved == 0 ? "–" : $"{Number(cost / row.Solved, "0")} {unit}";
                text.Append($"| {summary.Suite} | {row.Model} | {row.Condition} | {row.Attempts} | {Percent(row.PassAtFirst)} | ")
                    .Append($"{Percent(low)}–{Percent(high)} | {Percent(row.SolvedRate)} | {perAttempt} | {perSolved} |\n");
            }
        }
        return text.ToString();
    }

    private static string PerAttempt(ConditionSummary row, long tokens) =>
        row.TokensKnown && row.Attempts > 0 ? Number((double)tokens / row.Attempts, "0") : "–";

    private static string Percent(double value) => (value * 100).ToString("0", CultureInfo.InvariantCulture) + " %";

    private static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
}
