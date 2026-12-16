using Froglet.Evals.Grading;
using Froglet.Evals.Models;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class EvalRunnerTests
{
    private const string OffByOne = """
        fun sumList(values: List<Int>): Int {
            var total = 0
            for (index in 1..values.length) {
                total = total + values[index]
            }
            return total
        }
        """;

    private static ScriptedClient WrongThenRight(List<ModelRequest> seen) => new("learner", request =>
    {
        lock (seen)
            seen.Add(request);
        return Suites.Fenced(request.Call.Round == 1 ? OffByOne : Suites.SumSolution);
    });

    [Fact]
    public async Task FeedbackLetsTheModelSolveAtRoundTwo()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        List<ModelRequest> seen = [];
        EvalRunner runner = new(suite, new FrogletGrader(), WrongThenRight(seen));

        IReadOnlyList<AttemptRecord> attempts = await runner.RunAsync(suite.Tasks, suite.SelectConditions("check"), new RunOptions(), CancellationToken.None);

        AttemptRecord attempt = Assert.Single(attempts);
        Assert.Equal(2, attempt.SolvedAtRound);
        Assert.Null(attempt.Error);
        Assert.Equal(new[] { GradeOutcome.WrongOutput, GradeOutcome.Passed }, attempt.Rounds.Select(round => round.Outcome));
        Assert.Equal("learner", attempt.Model);
        Assert.Equal("basics", attempt.Category);

        ModelRequest second = seen.Single(request => request.Call.Round == 2);
        Assert.Equal(new[] { "user", "assistant", "user" }, second.Messages.Select(message => message.Role));
        Assert.Contains("expected: 6", second.Messages[2].Text);
        Assert.EndsWith(suite.Settings.RetryFormat, second.Messages[2].Text);
        Assert.StartsWith(suite.Tasks[0].Prompt, second.Messages[0].Text);
        Assert.Equal(suite.Settings.System, second.System);
    }

    [Fact]
    public async Task AConditionWithoutFeedbackStopsAtRoundOne()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        List<ModelRequest> seen = [];
        EvalRunner runner = new(suite, new FrogletGrader(), WrongThenRight(seen));

        AttemptRecord attempt = Assert.Single(await runner.RunAsync(suite.Tasks, suite.SelectConditions("once"), new RunOptions(), CancellationToken.None));

        Assert.Null(attempt.SolvedAtRound);
        Assert.Single(attempt.Rounds);
        Assert.Single(seen);
    }

    [Fact]
    public async Task AResumedRunSkipsTheAttemptsAlreadyRecorded()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        string output = folder.Full("out");
        List<ModelRequest> seen = [];

        EvalRunner first = new(suite, new FrogletGrader(), WrongThenRight(seen));
        await first.RunAsync(suite.Tasks, suite.SelectConditions("once"), new RunOptions(Trials: 2, OutputDirectory: output), CancellationToken.None);
        Assert.Equal(2, seen.Count);
        Assert.True(File.Exists(Path.Combine(output, "attempts", "once", "basics-sum", "t1-r1.reply.md")));
        Assert.True(File.Exists(Path.Combine(output, "attempts", "once", "basics-sum", "t1-r1.feedback.txt")));

        // The same output folder, one condition more: only that condition's attempts are run.
        IReadOnlyList<AttemptRecord> all = await new EvalRunner(suite, new FrogletGrader(), WrongThenRight(seen))
            .RunAsync(suite.Tasks, suite.Conditions, new RunOptions(Trials: 2, OutputDirectory: output), CancellationToken.None);

        Assert.Equal(4, all.Count);
        Assert.Equal(2 + 2 * 2, seen.Count);
        Assert.All(seen.Skip(2), request => Assert.Equal("check", request.Call.Condition));
        Assert.Equal(4, EvalRunner.ReadResults(Path.Combine(output, EvalRunner.ResultsFileName)).Count);
    }

    [Fact]
    public async Task AModelThatCannotAnswerIsAnErrorNotAFailure()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        ScriptedClient broken = new("broken", request => request.Call.Round == 1
            ? Suites.Fenced(OffByOne)
            : throw new ModelException("the endpoint answered 503"));

        IReadOnlyList<AttemptRecord> attempts = await new EvalRunner(suite, new FrogletGrader(), broken)
            .RunAsync(suite.Tasks, suite.Conditions, new RunOptions(), CancellationToken.None);

        AttemptRecord check = attempts.Single(attempt => attempt.Condition == "check");
        Assert.Equal("the endpoint answered 503", check.Error);
        Assert.Single(check.Rounds);
        Assert.Null(check.SolvedAtRound);

        EvalSummary summary = EvalReport.Summarize(attempts);
        ConditionSummary checkRow = summary.Conditions.Single(row => row.Condition == "check");
        Assert.Equal(0, checkRow.Attempts);
        Assert.Equal(1, checkRow.Errors);
        Assert.Contains("broken / check: 1", EvalReport.Markdown(summary));
    }

    [Fact]
    public async Task AnAttemptTheModelDidNotAnswerIsTriedAgainWhenTheRunResumes()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        string output = folder.Full("out");
        ScriptedClient limited = new("model", _ => throw new ModelException("usage limit reached"));
        ScriptedClient working = new("model", _ => Suites.Fenced(Suites.SumSolution));

        await new EvalRunner(suite, new FrogletGrader(), limited)
            .RunAsync(suite.Tasks, suite.SelectConditions("once"), new RunOptions(OutputDirectory: output), CancellationToken.None);
        IReadOnlyList<AttemptRecord> resumed = await new EvalRunner(suite, new FrogletGrader(), working)
            .RunAsync(suite.Tasks, suite.SelectConditions("once"), new RunOptions(OutputDirectory: output), CancellationToken.None);

        AttemptRecord attempt = Assert.Single(resumed);
        Assert.Null(attempt.Error);
        Assert.Equal(1, attempt.SolvedAtRound);
        // Both lines stay in the file; the later one stands.
        string results = Path.Combine(output, EvalRunner.ResultsFileName);
        Assert.Equal(2, File.ReadAllLines(results).Length);
        Assert.Equal(1, Assert.Single(EvalRunner.ReadResults(results)).SolvedAtRound);
    }

    [Fact]
    public async Task AResultsLineCutMidWriteIsSkipped()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));
        string output = folder.Full("out");
        await new EvalRunner(suite, new FrogletGrader(), ScriptedClient.Reference(suite))
            .RunAsync(suite.Tasks, suite.Conditions, new RunOptions(OutputDirectory: output), CancellationToken.None);
        string results = Path.Combine(output, EvalRunner.ResultsFileName);
        File.AppendAllText(results, "{\"suite\":\"mini\",\"mod");

        IReadOnlyList<AttemptRecord> read = EvalRunner.ReadResults(results);

        Assert.Equal(2, read.Count);
        Assert.All(read, attempt => Assert.Equal(1, attempt.SolvedAtRound));
        Assert.Equal(GradeOutcome.Passed, read[0].Rounds[0].Outcome);
    }

    [Fact]
    public void TheSystemPromptAddsEachContext()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/style.md", "Prefer const.\r\n");
        folder.Write("mini/conditions/styled.json", """{ "context": ["@froglet-language", "style.md"] }""");
        EvalSuite suite = EvalSuite.Load(directory);
        EvalRunner runner = new(suite, new FrogletGrader(), ScriptedClient.Reference(suite));

        string system = runner.SystemPrompt(suite.SelectConditions("styled")[0]);

        Assert.StartsWith(suite.Settings.System, system);
        Assert.Contains("# Froglet", system);
        Assert.EndsWith("\n\nPrefer const.", system);
        Assert.Equal(suite.Settings.System, runner.SystemPrompt(suite.SelectConditions("once")[0]));
    }
}
