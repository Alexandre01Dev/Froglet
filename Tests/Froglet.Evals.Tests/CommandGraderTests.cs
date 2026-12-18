using Froglet.Evals.Grading;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class CommandGraderTests
{
    /// <summary>
    /// A suite graded by a stock program: the candidate passes when it holds the text of the task's
    /// <c>expected.txt</c> (<c>findstr</c> on Windows, <c>grep</c> elsewhere).
    /// </summary>
    private static string WriteSuite(TempFolder folder, int timeoutSeconds = 60)
    {
        string command = OperatingSystem.IsWindows()
            ? """["findstr", "/l", "/g:{task}/expected.txt", "{candidate}"]"""
            : """["grep", "-F", "-f", "{task}/expected.txt", "{candidate}"]""";
        folder.Write("dsl/suite.json", $$"""
            { "name": "dsl", "language": "Shout", "fences": ["shout"], "extension": ".shout",
              "grader": "command", "graderCommand": {{command}}, "graderTimeoutSeconds": {{timeoutSeconds}} }
            """);
        folder.Write("dsl/conditions/bare.json", "{}");
        folder.Write("dsl/tasks/basics-hello/prompt.md", "Shout hello.");
        folder.Write("dsl/tasks/basics-hello/solution.shout", "SAY HELLO\n");
        folder.Write("dsl/tasks/basics-hello/expected.txt", "SAY HELLO\n");
        folder.Write("dsl/tasks/basics-hello/wrong-quiet.shout", "say hello\n");
        folder.Write("dsl/tasks/basics-bye/prompt.md", "Shout bye.");
        folder.Write("dsl/tasks/basics-bye/solution.shout", "SAY BYE\n");
        folder.Write("dsl/tasks/basics-bye/expected.txt", "SAY BYE\n");
        return folder.Full("dsl");
    }

    private static CommandGrader Grader(EvalSuite suite) => new(suite.Directory, suite.Settings);

    [Fact]
    public void ExitCodeZeroPassesAndAnythingElseFails()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(WriteSuite(folder));
        EvalTask hello = suite.SelectTasks("hello")[0];

        Assert.True(Grader(suite).Grade(hello, "SAY HELLO", explain: false).Passed);
        GradeResult wrong = Grader(suite).Grade(hello, "say hello", explain: false);
        Assert.Equal(GradeOutcome.WrongOutput, wrong.Outcome);
        Assert.StartsWith("The file does not give the expected result.", wrong.Feedback);
        Assert.Equal(GradeOutcome.NoCode, Grader(suite).Grade(hello, " ", explain: false).Outcome);
        Assert.Null(Grader(suite).Context("froglet-language"));
    }

    [Fact]
    public void ASuiteGradedByACommandVerifies()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(WriteSuite(folder));

        Assert.Empty(SuiteVerification.Problems(suite, Grader(suite)));

        folder.Write("dsl/tasks/basics-hello/wrong-same.shout", "SAY HELLO\n");
        Assert.Contains("wrong-same.shout passes", Assert.Single(SuiteVerification.Problems(suite, Grader(suite))));
    }

    [Fact]
    public void ExitCodesTwoAndThreeAndCodeLinesAreRead()
    {
        using TempFolder folder = new();
        EvalSuite loaded = EvalSuite.Load(WriteSuite(folder));
        string[] compile = OperatingSystem.IsWindows()
            ? ["cmd.exe", "/d", "/c", "echo", "code:", "E12&", "echo", "line", "1:", "unknown", "word&", "exit", "2"]
            : ["sh", "-c", "echo code: E12; echo line 1: unknown word; exit 2"];
        string[] crash = OperatingSystem.IsWindows()
            ? ["cmd.exe", "/d", "/c", "echo", "code:", "R7&", "exit", "3"]
            : ["sh", "-c", "echo code: R7; exit 3"];

        GradeResult compileResult = new CommandGrader(loaded.Directory, loaded.Settings with { GraderCommand = compile })
            .Grade(loaded.Tasks[0], "SAY", explain: false);
        GradeResult crashResult = new CommandGrader(loaded.Directory, loaded.Settings with { GraderCommand = crash })
            .Grade(loaded.Tasks[0], "SAY", explain: false);

        Assert.Equal(GradeOutcome.CompileError, compileResult.Outcome);
        Assert.Equal(new[] { "E12" }, compileResult.Codes);
        Assert.Contains("line 1: unknown word", compileResult.Feedback);
        Assert.Equal(GradeOutcome.RuntimeError, crashResult.Outcome);
        Assert.Equal(new[] { "R7" }, crashResult.Codes);
    }

    [Fact]
    public void AGraderThatDoesNotEndIsStopped()
    {
        using TempFolder folder = new();
        EvalSuite loaded = EvalSuite.Load(WriteSuite(folder, timeoutSeconds: 1));
        string[] slow = OperatingSystem.IsWindows() ? ["ping.exe", "-n", "30", "127.0.0.1"] : ["sleep", "30"];
        CommandGrader grader = new(loaded.Directory, loaded.Settings with { GraderCommand = slow });

        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        GradeResult result = grader.Grade(loaded.Tasks[0], "SAY", explain: false);

        Assert.Equal(GradeOutcome.BudgetExceeded, result.Outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    [Fact]
    public void AMissingProgramIsTheSuitesFault()
    {
        using TempFolder folder = new();
        EvalSuite loaded = EvalSuite.Load(WriteSuite(folder));
        CommandGrader grader = new(loaded.Directory, loaded.Settings with { GraderCommand = ["frog-evals-no-such-checker-" + Guid.NewGuid().ToString("N")] });

        Assert.Contains("could not be started", Assert.Throws<EvalException>(() => grader.Grade(loaded.Tasks[0], "SAY", explain: false)).Message);
    }
}
