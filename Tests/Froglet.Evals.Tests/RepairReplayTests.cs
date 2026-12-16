using System.Text.Json;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

/// <summary><c>frog-evals repair</c> on a stored run written by hand: the box replays it, never writes into it.</summary>
public sealed class RepairReplayTests
{
    private static readonly string RulesPath = Path.Combine(Repository.Root, "Tools", "FrogletEvals", "Repair", "froglet-rules.json");

    private static async Task<(int Code, string Output, string Errors)> Run(params string[] arguments)
    {
        StringWriter output = new();
        StringWriter errors = new();
        int code = await Cli.RunAsync(arguments, output, errors);
        return (code, output.ToString().Replace("\r\n", "\n"), errors.ToString());
    }

    /// <summary>A run of the mini suite: one attempt the box can fix, one it cannot, one that passed.</summary>
    private static string WriteRun(TempFolder folder)
    {
        string run = folder.Full("run");
        RoundRecord Round(int round, GradeOutcome outcome, params string[] codes) => new(round, outcome, codes, 10, 5, 100, 50, 1);
        AttemptRecord[] attempts =
        [
            new("mini", "learner", "once", "basics-sum", "basics", 1, null, [Round(1, GradeOutcome.CompileError, "FLET1214")], null),
            new("mini", "learner", "check", "basics-sum", "basics", 1, 2,
                [Round(1, GradeOutcome.WrongOutput), Round(2, GradeOutcome.Passed)], null),
            new("mini", "learner", "check", "basics-sum", "basics", 2, 1, [Round(1, GradeOutcome.Passed)], null),
        ];
        folder.Write("run/results.jsonl", string.Concat(attempts.Select(attempt => JsonSerializer.Serialize(attempt, EvalRunner.JsonOptions) + "\n")));
        folder.Write("run/attempts/once/basics-sum/t1-r1.flet", Suites.SumSolution.Replace("var total = 0", "let total = 0"));
        folder.Write("run/attempts/check/basics-sum/t1-r1.flet", Suites.SumSolution.Replace("total + value", "total - value"));
        folder.Write("run/attempts/check/basics-sum/t2-r1.flet", Suites.SumSolution);
        return run;
    }

    private static Dictionary<string, byte[]> Snapshot(string folder) => Directory
        .GetFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(folder, path), File.ReadAllBytes);

    [Fact]
    public async Task RepairReplaysTheRunAndWritesBesideIt()
    {
        using TempFolder folder = new();
        string suite = Suites.WriteSumSuite(folder);
        string run = WriteRun(folder);
        Dictionary<string, byte[]> before = Snapshot(run);

        (int code, string output, string errors) = await Run("repair", "--run", run, "--suite", suite, "--rules", RulesPath);

        Assert.True(code == 0, output + errors);
        Assert.Contains("| learner | check | 2 | 1/2 (50 %) | 1/2 (50 %) | 0 | 2/2 (100 %) (3 rounds) |", output);
        Assert.Contains("| learner | once | 1 | 0/1 (0 %) | 1/1 (100 %) | 1 | – |", output);
        Assert.Contains("| let-or-val | 1 | 1 | `let total = 0` | `var total = 0` |", output);
        Assert.Contains("- learner / check / basics-sum #1: wrong result", output);

        string target = run + "-repair";
        Assert.True(File.Exists(Path.Combine(target, "repair.md")));
        Assert.Equal(3, File.ReadAllLines(Path.Combine(target, "repair.jsonl")).Length);
        Assert.Contains("var total = 0", File.ReadAllText(Path.Combine(target, "candidates", "once", "basics-sum", "t1-r1.flet")));
        Assert.False(File.Exists(Path.Combine(target, "candidates", "check", "basics-sum", "t2-r1.flet")));

        Dictionary<string, byte[]> after = Snapshot(run);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, pair => Assert.Equal(pair.Value, after[pair.Key]));
    }

    [Fact]
    public async Task RepairRefusesToWriteIntoTheRun()
    {
        using TempFolder folder = new();
        string suite = Suites.WriteSumSuite(folder);
        string run = WriteRun(folder);

        (int code, _, string errors) = await Run("repair", "--run", run, "--suite", suite, "--rules", RulesPath, "--out", Path.Combine(run, "fixed"));

        Assert.Equal(2, code);
        Assert.Contains("inside the run", errors);
    }
}
