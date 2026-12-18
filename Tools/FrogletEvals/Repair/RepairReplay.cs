using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Froglet.Evals.Repair;

/// <summary>What the box made of one stored attempt's first answer.</summary>
/// <param name="StoredFirst">The outcome results.jsonl records for round 1.</param>
/// <param name="Before">The first answer graded again now (it should agree with <paramref name="StoredFirst"/>).</param>
/// <param name="After">The grade after the box.</param>
/// <param name="SolvedByModel">The round the model itself solved it at, or null.</param>
/// <param name="Remaining">The first diagnostic left after the box, when it does not pass.</param>
public sealed record RepairedAttempt(
    string Model,
    string Condition,
    string Task,
    int Trial,
    int MaxRounds,
    GradeOutcome StoredFirst,
    GradeOutcome Before,
    GradeOutcome After,
    int? SolvedByModel,
    IReadOnlyList<RepairApplication> Applications,
    int Tries,
    GradeDiagnostic? Remaining,
    string? RemainingLine)
{
    public bool Rescued => Before != GradeOutcome.Passed && After == GradeOutcome.Passed;

    /// <summary>The first answer as the box left it, when it changed it; written to a file of its own, not to the JSON line.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RepairedCandidate { get; init; }
}

/// <summary>
/// Replays a stored run through the <see cref="RepairBox"/>, with no model: each attempt's first answer, as the run
/// kept it under <c>attempts/</c>, goes through the box and is graded again. Reads the run, never writes into it.
/// </summary>
/// <example>
/// <code>
/// IReadOnlyList&lt;RepairedAttempt&gt; attempts = RepairReplay.Replay(runFolder, suite, new FrogletGrader(), new RepairBox(RepairRuleSet.LoadDefault()), parallel: 4);
/// Console.WriteLine(RepairReplay.Markdown(runFolder, attempts));
/// </code>
/// </example>
public static class RepairReplay
{
    public const string AttemptsFileName = "repair.jsonl";
    public const string SummaryFileName = "repair.md";

    /// <summary>The folder the replay of a run writes to: beside the run, named after it.</summary>
    public static string DefaultOutput(string runFolder)
    {
        string full = Path.GetFullPath(runFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full + "-repair";
    }

    public static IReadOnlyList<RepairedAttempt> Replay(string runFolder, EvalSuite suite, IGrader grader, RepairBox box, int parallel)
    {
        string results = Path.Combine(runFolder, EvalRunner.ResultsFileName);
        if (!File.Exists(results))
            throw new EvalException($"No {EvalRunner.ResultsFileName} in '{runFolder}'.");
        List<AttemptRecord> stored = EvalRunner.ReadResults(results)
            .Where(attempt => attempt.Error is null && attempt.Rounds.Count > 0)
            .ToList();
        Dictionary<string, EvalTask> tasks = suite.Tasks.ToDictionary(task => task.Id, StringComparer.Ordinal);
        Dictionary<string, int> rounds = suite.Conditions.ToDictionary(condition => condition.Name, condition => condition.MaxRounds, StringComparer.Ordinal);
        foreach (AttemptRecord attempt in stored)
        {
            if (!tasks.ContainsKey(attempt.Task))
                throw new EvalException($"The run holds task '{attempt.Task}', which suite '{suite.Settings.Name}' ({suite.Directory}) does not have: pass the run's suite with --suite.");
        }

        RepairedAttempt[] repaired = new RepairedAttempt[stored.Count];
        Parallel.For(0, stored.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallel) }, index =>
        {
            AttemptRecord attempt = stored[index];
            EvalTask task = tasks[attempt.Task];
            string path = Path.Combine(runFolder, "attempts", EvalRunner.FileName(attempt.Condition), attempt.Task, $"t{attempt.Trial}-r1{suite.Settings.Extension}");
            string candidate = File.Exists(path) ? File.ReadAllText(path) : "";
            Func<string, GradeResult> grade = text => grader.Grade(task, text, explain: false);
            GradeResult before = grade(candidate);
            RepairOutcome outcome = box.Repair(candidate, grade);
            GradeDiagnostic? remaining = outcome.Grade.Passed ? null : outcome.Grade.Diagnostics.FirstOrDefault();
            string? remainingLine = remaining is { Line: >= 1 } ? LineOf(outcome.Candidate, remaining.Line) : null;
            repaired[index] = new RepairedAttempt(
                attempt.Model, attempt.Condition, attempt.Task, attempt.Trial, rounds.GetValueOrDefault(attempt.Condition, attempt.Rounds.Count),
                attempt.Rounds[0].Outcome, before.Outcome, outcome.Grade.Outcome, attempt.SolvedAtRound,
                outcome.Applications, outcome.Tries, remaining, remainingLine)
            {
                RepairedCandidate = outcome.Changed ? outcome.Candidate : null,
            };
        });
        return repaired
            .OrderBy(attempt => attempt.Model, StringComparer.Ordinal)
            .ThenBy(attempt => attempt.Condition, StringComparer.Ordinal)
            .ThenBy(attempt => attempt.Task, StringComparer.Ordinal)
            .ThenBy(attempt => attempt.Trial)
            .ToList();
    }

    private static string LineOf(string text, int line)
    {
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        return line >= 1 && line <= lines.Length ? lines[line - 1].Trim() : "";
    }

    public static string Markdown(string runFolder, IReadOnlyList<RepairedAttempt> attempts)
    {
        StringBuilder text = new();
        text.Append("# frog-evals: the repair box on a stored run\n\n");
        text.Append($"Run: `{Path.GetFullPath(runFolder)}`. Each attempt's first answer, as stored, through the box, graded again; no model was called.\n\n");
        if (attempts.Count == 0)
            return text.Append("No answered attempt in the run.\n").ToString();

        text.Append("| Model | Condition | Attempts | Passed at round 1 (stored) | Passed after the box | Rescued by the box | Solved by the model within its rounds |\n");
        text.Append("|---|---|---:|---:|---:|---:|---:|\n");
        foreach (IGrouping<(string Model, string Condition), RepairedAttempt> group in attempts.GroupBy(attempt => (attempt.Model, attempt.Condition)))
        {
            int count = group.Count();
            int storedFirst = group.Count(attempt => attempt.StoredFirst == GradeOutcome.Passed);
            int after = group.Count(attempt => attempt.After == GradeOutcome.Passed);
            int rescued = group.Count(attempt => attempt.Rescued);
            int maxRounds = group.Max(attempt => attempt.MaxRounds);
            string byModel = maxRounds > 1 ? Share(group.Count(attempt => attempt.SolvedByModel is not null), count) + $" ({maxRounds} rounds)" : "–";
            text.Append($"| {group.Key.Model} | {group.Key.Condition} | {count} | {Share(storedFirst, count)} | {Share(after, count)} | {rescued} | {byModel} |\n");
        }

        int disagree = attempts.Count(attempt => attempt.Before != attempt.StoredFirst);
        if (disagree > 0)
            text.Append($"\n{disagree} first answer(s) graded differently now than when the run was stored; the figures above use the stored outcome for round 1 and today's grade after the box.\n");

        text.Append("\n## Rules\n\n");
        List<(RepairedAttempt Attempt, RepairApplication Application)> applied = attempts
            .SelectMany(attempt => attempt.Applications.Select(application => (attempt, application)))
            .ToList();
        if (applied.Count == 0)
        {
            text.Append("No rule was applied.\n");
        }
        else
        {
            text.Append("| Rule | Applications | Attempts rescued | Example: before | after |\n|---|---:|---:|---|---|\n");
            foreach (IGrouping<string, (RepairedAttempt Attempt, RepairApplication Application)> rule in applied
                         .GroupBy(pair => pair.Application.Rule, StringComparer.Ordinal)
                         .OrderByDescending(rule => rule.Count())
                         .ThenBy(rule => rule.Key, StringComparer.Ordinal))
            {
                int rescued = rule.Select(pair => pair.Attempt).Distinct().Count(attempt => attempt.Rescued);
                RepairApplication first = rule.First().Application;
                text.Append($"| {rule.Key} | {rule.Count()} | {rescued} | `{Cell(first.Before)}` | `{Cell(first.After)}` |\n");
            }
            text.Append("\nAn attempt rescued with several rules counts for each of them.\n");
        }

        text.Append("\n## Still failing after the box\n\n");
        List<RepairedAttempt> failing = attempts.Where(attempt => attempt.After != GradeOutcome.Passed).ToList();
        if (failing.Count == 0)
            text.Append("None.\n");
        foreach (RepairedAttempt attempt in failing)
        {
            text.Append($"- {attempt.Model} / {attempt.Condition} / {attempt.Task} #{attempt.Trial}: {Name(attempt.After)}");
            if (attempt.Remaining is { } remaining)
            {
                text.Append($", {remaining.Code}");
                text.Append(remaining.Line >= 1 ? $" at line {remaining.Line}" : " in the checks");
                text.Append($": {Cell(remaining.Message)}");
                if (!string.IsNullOrEmpty(attempt.RemainingLine))
                    text.Append($" — `{Cell(attempt.RemainingLine)}`");
            }
            if (attempt.Applications.Count > 0)
                text.Append($" (after {string.Join(", ", attempt.Applications.Select(application => application.Rule))})");
            text.Append('\n');
        }
        return text.ToString();
    }

    /// <summary>Writes <c>repair.md</c>, <c>repair.jsonl</c> and every repaired candidate under <c>candidates/</c> into <paramref name="output"/>.</summary>
    public static void Write(string output, string markdown, IReadOnlyList<RepairedAttempt> attempts, string extension)
    {
        Directory.CreateDirectory(output);
        UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(Path.Combine(output, SummaryFileName), markdown, utf8);
        File.WriteAllText(Path.Combine(output, AttemptsFileName),
            string.Concat(attempts.Select(attempt => JsonSerializer.Serialize(attempt, EvalRunner.JsonOptions) + "\n")), utf8);
        foreach (RepairedAttempt attempt in attempts)
        {
            if (attempt.RepairedCandidate is not { } candidate)
                continue;
            string folder = Path.Combine(output, "candidates", EvalRunner.FileName(attempt.Condition), attempt.Task);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"t{attempt.Trial}-r1{extension}"), candidate, utf8);
        }
    }

    private static string Name(GradeOutcome outcome) => outcome switch
    {
        GradeOutcome.NoCode => "no code",
        GradeOutcome.CompileError => "does not compile",
        GradeOutcome.RuntimeError => "fails when run",
        GradeOutcome.BudgetExceeded => "does not end",
        GradeOutcome.WrongOutput => "wrong result",
        _ => "passed",
    };

    private static string Share(int part, int total) =>
        $"{part}/{total} ({(total == 0 ? 0 : 100.0 * part / total).ToString("0", CultureInfo.InvariantCulture)} %)";

    private static string Cell(string value) => value.Trim().Replace("|", "\\|").Replace("`", "'");
}
