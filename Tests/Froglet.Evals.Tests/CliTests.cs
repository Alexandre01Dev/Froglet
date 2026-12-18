using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class CliTests
{
    private static async Task<(int Code, string Output, string Errors)> Run(params string[] arguments)
    {
        StringWriter output = new();
        StringWriter errors = new();
        int code = await Cli.RunAsync(arguments, output, errors);
        return (code, output.ToString().Replace("\r\n", "\n"), errors.ToString());
    }

    [Fact]
    public async Task VerifyChecksTheShippedSuite()
    {
        (int code, string output, string errors) = await Run("verify", "--suite", Repository.CoreSuite);

        Assert.True(code == 0, output + errors);
        int tasks = Froglet.Evals.EvalSuite.Load(Repository.CoreSuite).Tasks.Count;
        Assert.Contains($"froglet-core: {tasks} tasks verified, 8 conditions.", output);
    }

    [Fact]
    public async Task ListShowsTasksAndConditions()
    {
        (int code, string output, _) = await Run("list", "--suite", Repository.CoreSuite);

        Assert.Equal(0, code);
        Assert.Contains("8 conditions:", output);
        Assert.Contains("skill-check-explain", output);
        Assert.Contains("basics-", output);
    }

    [Fact]
    public async Task PromptPrintsWhatTheModelReads()
    {
        string task = Froglet.Evals.EvalSuite.Load(Repository.CoreSuite).Tasks[0].Id;

        (int code, string output, _) = await Run("prompt", "--suite", Repository.CoreSuite, "--task", task, "--condition", "skill");

        Assert.Equal(0, code);
        Assert.Contains("---- system ----", output);
        Assert.Contains("# Froglet", output);
        Assert.Contains("---- user ----", output);
        Assert.Contains("```froglet code block", output);
    }

    [Fact]
    public async Task ARunWithTheReferenceSolvesEverythingAtRoundOne()
    {
        using TempFolder folder = new();
        string output = folder.Full("run");

        (int code, string printed, string errors) = await Run(
            "run", "--suite", Repository.CoreSuite, "--model", "reference", "--conditions", "bare,skill-check", "--parallel", "4", "--out", output);

        Assert.True(code == 0, printed + errors);
        int tasks = Froglet.Evals.EvalSuite.Load(Repository.CoreSuite).Tasks.Count;
        IReadOnlyList<Froglet.Evals.AttemptRecord> attempts = Froglet.Evals.EvalRunner.ReadResults(Path.Combine(output, "results.jsonl"));
        Assert.Equal(2 * tasks, attempts.Count);
        Assert.All(attempts, attempt => Assert.Equal(1, attempt.SolvedAtRound));
        Assert.Contains($"| reference | bare | {tasks} | 100 % |", printed);
        Assert.Contains("- **reference / skill-check**: every first answer passed.", printed);
        Assert.True(File.Exists(Path.Combine(output, "summary.md")));
        Assert.True(File.Exists(Path.Combine(output, "summary.json")));

        File.Delete(Path.Combine(output, "summary.md"));
        (int reportCode, string report, _) = await Run("report", "--out", output);
        Assert.Equal(0, reportCode);
        Assert.Contains($"| reference | skill-check | {tasks} | 100 % |", report);
        Assert.True(File.Exists(Path.Combine(output, "summary.md")));
    }

    [Fact]
    public async Task TheExampleLearnsFromFeedback()
    {
        using TempFolder folder = new();
        string output = folder.Full("example");

        (int code, string printed, string errors) = await Run(
            "run", "--suite", Path.Combine(Repository.Example, "suite"),
            "--model", Path.Combine(Repository.Example, "models", "learner.json"), "--out", output);

        Assert.True(code == 0, printed + errors);
        Assert.Contains("learner: 3 tasks × 2 conditions × 1 trial(s) = 6 attempts", printed);
        Assert.Contains("check / strings-shout #1: solved at round 2", printed);
        Assert.Contains("once / strings-shout #1: not solved (WrongOutput)", printed);
        Assert.Contains("| learner | check | 3 | 67 % | 21 %–94 % | 100 % | 1.33 |", printed);
        Assert.Contains("| learner | once | 3 | 67 % | 21 %–94 % | 67 % | 1.00 |", printed);
        Assert.Contains("- **learner / once**: wrong result 1.", printed);
    }

    [Fact]
    public async Task TheExampleVerifies()
    {
        (int code, string output, string errors) = await Run("verify", "--suite", Path.Combine(Repository.Example, "suite"));

        Assert.True(code == 0, output + errors);
        Assert.Contains("evals-example: 3 tasks verified, 2 conditions.", output);
    }

    [Theory]
    [InlineData(new[] { "nonsense" }, "Unknown command 'nonsense'")]
    [InlineData(new[] { "run" }, "--model is required.")]
    [InlineData(new[] { "run", "--model" }, "--model needs a value.")]
    [InlineData(new[] { "list", "stray" }, "Unexpected 'stray'")]
    [InlineData(new[] { "report", "--out", "no-such-folder-for-frog-evals" }, "No results.jsonl")]
    public async Task MistakesAreExplained(string[] arguments, string message)
    {
        (int code, _, string errors) = await Run(arguments);

        Assert.Equal(2, code);
        Assert.Contains(message, errors);
    }

    [Fact]
    public async Task HelpPrintsTheUsage()
    {
        (int code, string output, _) = await Run("help");

        Assert.Equal(0, code);
        Assert.Contains("frog-evals verify", output);
    }
}
