namespace Froglet.Evals.Grading;

/// <summary>Checks a suite against itself, with no model: what <c>frog-evals verify</c> runs.</summary>
public static class SuiteVerification
{
    /// <summary>
    /// The problems of a suite, empty when it is sound. Each task's reference solution must pass, and another
    /// task's solution must fail it: a task that accepts anything measures nothing. Each <c>wrong*&lt;extension&gt;</c>
    /// file of a task folder (a plausible answer with a known mistake: an off-by-one, a missed edge case) must fail
    /// too, which proves the checks catch that mistake.
    /// </summary>
    /// <example>
    /// <code>
    /// EvalSuite suite = EvalSuite.Load("Tools/FrogletEvals/suites/froglet-core");
    /// IReadOnlyList&lt;string&gt; problems = SuiteVerification.Problems(suite, new FrogletGrader());
    /// </code>
    /// </example>
    public static IReadOnlyList<string> Problems(EvalSuite suite, IGrader grader)
    {
        List<string> problems = [];
        foreach (EvalCondition condition in suite.Conditions)
        {
            foreach (string source in condition.Context.Where(source => source.StartsWith('@')))
            {
                if (grader.Context(source[1..]) is null)
                    problems.Add($"Condition '{condition.Name}': the grader has no context named '{source}'.");
            }
            foreach (string source in condition.Context.Where(source => !source.StartsWith('@')))
            {
                if (!File.Exists(Path.Combine(suite.Directory, source)))
                    problems.Add($"Condition '{condition.Name}': the context file '{source}' does not exist.");
            }
        }

        for (int index = 0; index < suite.Tasks.Count; index++)
        {
            EvalTask task = suite.Tasks[index];
            try
            {
                GradeResult reference = grader.Grade(task, task.Solution, explain: false);
                if (!reference.Passed)
                {
                    problems.Add($"Task '{task.Id}': its reference solution does not pass ({reference.Outcome}). {reference.Feedback.Trim()}");
                    continue;
                }
                foreach (string wrong in WrongAnswers(task, suite.Settings.Extension))
                {
                    string text = File.ReadAllText(wrong).Replace("\r\n", "\n");
                    GradeResult result = grader.Grade(task, text, explain: false);
                    if (result.Passed)
                        problems.Add($"Task '{task.Id}': {Path.GetFileName(wrong)} passes, so the checks miss the mistake it holds.");
                    else if (result.Outcome is GradeOutcome.CompileError or GradeOutcome.NoCode)
                        problems.Add($"Task '{task.Id}': {Path.GetFileName(wrong)} does not even compile, so it proves nothing about the checks ({result.Feedback.Trim()}).");
                }
                if (suite.Tasks.Count < 2)
                    continue;
                EvalTask other = suite.Tasks[(index + 1) % suite.Tasks.Count];
                if (grader.Grade(task, other.Solution, explain: false).Passed)
                    problems.Add($"Task '{task.Id}': the solution of '{other.Id}' passes it, so its checks check nothing.");
            }
            catch (EvalException exception)
            {
                problems.Add(exception.Message);
            }
        }
        return problems;
    }

    /// <summary>The known-wrong answers of a task (<c>wrong*.flet</c> and the like), sorted.</summary>
    /// <example>
    /// <code>
    /// foreach (string path in SuiteVerification.WrongAnswers(task, ".flet"))
    ///     Console.WriteLine(Path.GetFileName(path));   // wrong-off-by-one.flet
    /// </code>
    /// </example>
    public static IReadOnlyList<string> WrongAnswers(EvalTask task, string extension) =>
        Directory.Exists(task.Directory)
            ? Directory.EnumerateFiles(task.Directory, "wrong*" + extension).Order(StringComparer.Ordinal).ToList()
            : [];
}
