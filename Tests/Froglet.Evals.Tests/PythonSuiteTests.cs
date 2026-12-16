using System.Diagnostics;
using Froglet.Evals.Grading;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

/// <summary>A fact that needs a Python 3 (<c>py</c>, or <c>python3</c>): skipped, and shown as skipped, without one.</summary>
public sealed class PythonFactAttribute : FactAttribute
{
    public PythonFactAttribute()
    {
        if (!PythonSuiteTests.PythonFound.Value)
            Skip = "No Python found: neither 'py' nor 'python3' starts.";
    }
}

public sealed class PythonSuiteTests
{
    public static readonly Lazy<bool> PythonFound = new(() => new[] { "py", "python3" }.Any(Starts));

    private static string PythonSuite => Path.Combine(Repository.Root, "Tools", "FrogletEvals", "suites", "python-core");

    private static bool Starts(string program)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo(program, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            if (!process.WaitForExit(TimeSpan.FromSeconds(20)))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }
            return process.ExitCode == 0 && (process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd()).Contains("Python 3");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public void SharedTasksHaveTheSamePromptInBothSuites()
    {
        EvalSuite python = EvalSuite.Load(PythonSuite);
        EvalSuite froglet = EvalSuite.Load(Repository.CoreSuite);

        Assert.True(python.Tasks.Count >= 12, $"{python.Tasks.Count} shared tasks");
        foreach (EvalTask task in python.Tasks)
        {
            EvalTask twin = Assert.Single(froglet.Tasks, candidate => candidate.Id == task.Id);
            Assert.Equal(File.ReadAllBytes(Path.Combine(twin.Directory, "prompt.md")), File.ReadAllBytes(Path.Combine(task.Directory, "prompt.md")));
            Assert.Equal(twin.Driver is null, task.Driver is null);
            if (SuiteVerification.WrongAnswers(twin, ".flet").Count > 0)
                Assert.NotEmpty(SuiteVerification.WrongAnswers(task, ".py"));
        }
    }

    [Fact]
    public void NoSharedPromptNamesALanguage()
    {
        foreach (EvalTask task in EvalSuite.Load(PythonSuite).Tasks)
        {
            Assert.DoesNotContain("Froglet", task.Prompt, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Python", task.Prompt, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheSuiteFindsPythonOnEitherSystem()
    {
        EvalSuite suite = EvalSuite.Load(PythonSuite);

        Assert.Equal("command", suite.Settings.Grader);
        Assert.Equal("py|python3", suite.Settings.GraderCommand[0]);
        Assert.Equal(new[] { "bare", "bare-check" }, suite.Conditions.Select(condition => condition.Name));
    }

    [PythonFact]
    public void TheSuiteVerifies()
    {
        EvalSuite suite = EvalSuite.Load(PythonSuite);

        Assert.Empty(SuiteVerification.Problems(suite, new CommandGrader(suite.Directory, suite.Settings)));
    }

    [PythonFact]
    public void TheFeedbackPointsAtTheCandidatesLines()
    {
        EvalSuite suite = EvalSuite.Load(PythonSuite);
        CommandGrader grader = new(suite.Directory, suite.Settings);
        EvalTask gcd = suite.SelectTasks("basics-gcd")[0];

        GradeResult syntax = grader.Grade(gcd, "def gcd(a, b):\n    return a +\n", explain: false);
        Assert.Equal(GradeOutcome.CompileError, syntax.Outcome);
        Assert.Equal(new[] { "SyntaxError" }, syntax.Codes);
        Assert.Contains("SyntaxError at line 2", syntax.Feedback);

        GradeResult crash = grader.Grade(gcd, "def gcd(a, b):\n    x = 1\n    return a % b\n", explain: false);
        Assert.Equal(GradeOutcome.RuntimeError, crash.Outcome);
        Assert.Equal(new[] { "ZeroDivisionError" }, crash.Codes);
        Assert.Contains("It fails at line 3: ZeroDivisionError", crash.Feedback);

        GradeResult missing = grader.Grade(gcd, "def greatest(a, b):\n    return a\n", explain: false);
        Assert.Equal(GradeOutcome.RuntimeError, missing.Outcome);
        Assert.Contains("in the code that checks your file", missing.Feedback);

        GradeResult wrong = grader.Grade(gcd, "def gcd(a, b):\n    return min(a, b)\n", explain: false);
        Assert.Equal(GradeOutcome.WrongOutput, wrong.Outcome);
        Assert.Contains("check 1 of 8 gives a different result", wrong.Feedback);
        Assert.Contains("expected: 6", wrong.Feedback);

        GradeResult endless = grader.Grade(gcd, "def gcd(a, b):\n    while True:\n        pass\n", explain: false);
        Assert.Equal(GradeOutcome.BudgetExceeded, endless.Outcome);
    }

    [PythonFact]
    public async Task CompareReadsAFrogletAndAPythonRun()
    {
        using TempFolder folder = new();
        string froglet = folder.Full("froglet");
        string python = folder.Full("python");
        StringWriter ignored = new();
        Assert.Equal(0, await Cli.RunAsync(["run", "--suite", Repository.CoreSuite, "--model", "reference", "--conditions", "bare", "--out", froglet], ignored, ignored));
        Assert.Equal(0, await Cli.RunAsync(["run", "--suite", PythonSuite, "--model", "reference", "--conditions", "bare", "--parallel", "4", "--out", python], ignored, ignored));

        StringWriter output = new();
        Assert.Equal(0, await Cli.RunAsync(["compare", "--a", froglet, "--b", python], output, ignored));

        int shared = EvalSuite.Load(PythonSuite).Tasks.Count;
        string text = output.ToString();
        Assert.Contains($"{shared} tasks in both runs (left out: {EvalSuite.Load(Repository.CoreSuite).Tasks.Count - shared} of the first run, 0 of the second).", text);
        Assert.Contains($"| froglet-core | reference | bare | {shared} | 100 % |", text);
        Assert.Contains($"| python-core | reference | bare | {shared} | 100 % |", text);
        Assert.Contains(" chars |", text);
    }
}

public sealed class CompareAndSafetyTests
{
    [Fact]
    public async Task CompareKeepsOnlyTheTasksOfBothRuns()
    {
        using TempFolder folder = new();
        StringWriter ignored = new();
        await Cli.RunAsync(["run", "--suite", Repository.CoreSuite, "--model", "reference", "--conditions", "bare", "--tasks", "basics", "--out", folder.Full("a")], ignored, ignored);
        await Cli.RunAsync(["run", "--suite", Repository.CoreSuite, "--model", "reference", "--conditions", "skill", "--tasks", "basics-gcd,strings-palindrome", "--out", folder.Full("b")], ignored, ignored);

        StringWriter output = new();
        int code = await Cli.RunAsync(["compare", "--a", folder.Full("a"), "--b", folder.Full("b")], output, ignored);

        Assert.Equal(0, code);
        string text = output.ToString();
        Assert.Contains("1 tasks in both runs (left out: 3 of the first run, 1 of the second).", text);
        Assert.Contains("| froglet-core | reference | bare | 1 | 100 % | 21 %–100 % | 100 % |", text);
        Assert.Contains("| froglet-core | reference | skill | 1 | 100 % |", text);
    }

    [Fact]
    public void CompareWithNothingSharedSaysSo()
    {
        AttemptRecord one = new("s", "m", "c", "basics-a", "basics", 1, 1, [], null);
        AttemptRecord other = one with { Task = "basics-b" };

        Assert.Contains("No task id is in both runs", EvalReport.CompareMarkdown([one], [other]));
    }

    [Fact]
    public async Task ARealModelOnACommandGradedSuiteNeedsTheFlag()
    {
        using TempFolder folder = new();
        string profile = folder.Write("models/remote.json", """{ "name": "remote", "kind": "openai", "baseUrl": "http://127.0.0.1:9/v1", "model": "m" }""");
        string suite = Path.Combine(Repository.Root, "Tools", "FrogletEvals", "suites", "python-core");
        StringWriter output = new();
        StringWriter errors = new();

        int code = await Cli.RunAsync(["run", "--suite", suite, "--model", profile, "--out", folder.Full("out")], output, errors);

        Assert.Equal(2, code);
        Assert.Contains("would run with your rights, with no sandbox", errors.ToString());
        Assert.Contains("--allow-unsandboxed", errors.ToString());
        Assert.False(Directory.Exists(folder.Full("out")));
    }

    [Fact]
    public async Task TheFlagIsASwitchWithoutValue()
    {
        StringWriter output = new();
        StringWriter errors = new();

        int code = await Cli.RunAsync(["run", "--allow-unsandboxed"], output, errors);

        Assert.Equal(2, code);
        Assert.Contains("--model is required.", errors.ToString());
    }
}
