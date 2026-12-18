using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class EvalSuiteTests
{
    [Fact]
    public void LoadsTasksConditionsAndSettings()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/tasks/basics-sum/task.json", """{ "maxInstructions": 1234 }""");

        EvalSuite suite = EvalSuite.Load(directory);

        Assert.Equal("mini", suite.Settings.Name);
        Assert.Equal(".flet", suite.Settings.Extension);
        Assert.Equal(new[] { "froglet", "flet" }, suite.Settings.Fences);
        EvalTask task = Assert.Single(suite.Tasks);
        Assert.Equal("basics-sum", task.Id);
        Assert.Equal("basics", task.Category);
        Assert.Equal(1234, task.MaxInstructions);
        Assert.NotNull(task.Driver);
        Assert.Equal(new[] { "check", "once" }, suite.Conditions.Select(condition => condition.Name));
        EvalCondition check = suite.Conditions[0];
        Assert.Equal(3, check.MaxRounds);
        Assert.Equal(FeedbackKind.Diagnostics, check.Feedback);
    }

    [Fact]
    public void ReadsTheShippedSuite()
    {
        EvalSuite suite = EvalSuite.Load(Repository.CoreSuite);

        Assert.InRange(suite.Tasks.Count, 20, 40);
        Assert.Equal(new[] { "bare", "bare-check", "bare-check-explain", "kotlin-diff", "kotlin-diff-check", "skill", "skill-check", "skill-check-explain" }, suite.Conditions.Select(condition => condition.Name));
        Assert.All(suite.Tasks, task => Assert.Contains('-', task.Id));
        Assert.Contains(suite.Tasks, task => task.Driver is null);
        Assert.Equal(FeedbackKind.DiagnosticsAndExplanations, suite.SelectConditions("skill-check-explain")[0].Feedback);
    }

    [Fact]
    public void SelectsByNameAndByPartOfTheId()
    {
        using TempFolder folder = new();
        EvalSuite suite = EvalSuite.Load(Suites.WriteSumSuite(folder));

        Assert.Equal("once", Assert.Single(suite.SelectConditions(" once ")).Name);
        Assert.Equal(2, suite.SelectConditions(null).Count);
        Assert.Single(suite.SelectTasks("SUM"));
        EvalException unknown = Assert.Throws<EvalException>(() => suite.SelectConditions("once,twice"));
        Assert.Contains("No condition named 'twice'", unknown.Message);
        Assert.Contains("check, once", unknown.Message);
        Assert.Contains("No task matches 'nothing'", Assert.Throws<EvalException>(() => suite.SelectTasks("nothing")).Message);
    }

    [Fact]
    public void AFolderWithoutSuiteJsonIsNotASuite()
    {
        using TempFolder folder = new();
        EvalException error = Assert.Throws<EvalException>(() => EvalSuite.Load(folder.Path));
        Assert.Contains("is not a suite: it has no suite.json", error.Message);
    }

    [Fact]
    public void ATaskWithoutSolutionIsRefused()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/tasks/strings-empty/prompt.md", "Do something.");

        EvalException error = Assert.Throws<EvalException>(() => EvalSuite.Load(directory));
        Assert.Contains("Task 'strings-empty' has no solution.flet", error.Message);
    }

    [Fact]
    public void ATaskWithoutPromptIsRefused()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/tasks/strings-empty/solution.flet", "print(1)");

        Assert.Contains("Task 'strings-empty' has no prompt.md", Assert.Throws<EvalException>(() => EvalSuite.Load(directory)).Message);
    }

    [Fact]
    public void RoundsWithoutFeedbackAreRefused()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/conditions/loop.json", """{ "maxRounds": 2 }""");

        EvalException error = Assert.Throws<EvalException>(() => EvalSuite.Load(directory));
        Assert.Contains("loop.json: 2 rounds need a 'feedback' other than none", error.Message);
    }

    [Fact]
    public void BrokenJsonNamesTheFile()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/conditions/once.json", "{ maxRounds: ");

        EvalException error = Assert.Throws<EvalException>(() => EvalSuite.Load(directory));
        Assert.Contains("once.json is not valid JSON", error.Message);
    }

    [Fact]
    public void MissingFieldsAndFoldersAreNamed()
    {
        using TempFolder folder = new();
        folder.Write("a/suite.json", """{ "grader": "froglet" }""");
        Assert.Contains("'language' is missing", Assert.Throws<EvalException>(() => EvalSuite.Load(folder.Full("a"))).Message);

        folder.Write("b/suite.json", """{ "language": "Froglet", "grader": "froglet" }""");
        Assert.Contains("has no tasks folder", Assert.Throws<EvalException>(() => EvalSuite.Load(folder.Full("b"))).Message);

        folder.Write("c/suite.json", """{ "language": "Froglet", "grader": "command" }""");
        Assert.Contains("needs 'graderCommand'", Assert.Throws<EvalException>(() => EvalSuite.Load(folder.Full("c"))).Message);

        folder.Write("d/suite.json", """{ "language": "Froglet", "grader": "froglet", "extension": "flet" }""");
        Assert.Contains("must start with a dot", Assert.Throws<EvalException>(() => EvalSuite.Load(folder.Full("d"))).Message);
    }

    [Fact]
    public void ASuiteWithoutConditionIsRefused()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        File.Delete(folder.Full("mini/conditions/once.json"));
        File.Delete(folder.Full("mini/conditions/check.json"));

        Assert.Contains("holds no condition", Assert.Throws<EvalException>(() => EvalSuite.Load(directory)).Message);
    }
}
