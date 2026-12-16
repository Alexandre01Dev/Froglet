using Froglet.Evals.Grading;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class SuiteVerificationTests
{
    [Fact]
    public void TheShippedSuiteIsSound()
    {
        EvalSuite suite = EvalSuite.Load(Repository.CoreSuite);

        IReadOnlyList<string> problems = SuiteVerification.Problems(suite, new FrogletGrader());

        Assert.Empty(problems);
    }

    [Fact]
    public void TheShippedSuiteHoldsKnownWrongAnswers()
    {
        EvalSuite suite = EvalSuite.Load(Repository.CoreSuite);

        int tasksWithWrongAnswers = suite.Tasks.Count(task => SuiteVerification.WrongAnswers(task, ".flet").Count > 0);

        Assert.True(tasksWithWrongAnswers >= 6, $"{tasksWithWrongAnswers} tasks have a wrong*.flet");
    }

    [Fact]
    public void ABrokenSuiteListsEachProblem()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        // A wrong answer the driver cannot tell from the right one: the driver never sums a negative number.
        folder.Write("mini/tasks/basics-sum/driver.flet", "print(sumList([1, 2]))\n");
        folder.Write("mini/tasks/basics-sum/wrong-abs.flet", """
            fun sumList(values: List<Int>): Int {
                var total = 0
                for (value in values) {
                    total = total + (if (value < 0) -value else value)
                }
                return total
            }
            """);
        folder.Write("mini/tasks/basics-sum/wrong-zero.flet", "fun sumList(values: List<Int>): Int {\n    return 0\n}\n");
        // A task whose reference does not compile, and one that prints nothing to compare.
        folder.Write("mini/tasks/strings-bad/prompt.md", "Broken.");
        folder.Write("mini/tasks/strings-bad/solution.flet", "fun shout(text: String): String { return 1 }\n");
        folder.Write("mini/tasks/strings-bad/driver.flet", "print(shout(\"a\"))\n");
        folder.Write("mini/tasks/strings-silent/prompt.md", "Silent.");
        folder.Write("mini/tasks/strings-silent/solution.flet", "fun nothing() { }\n");
        folder.Write("mini/conditions/odd.json", """{ "context": ["@no-such-context", "missing.md"] }""");

        IReadOnlyList<string> problems = SuiteVerification.Problems(EvalSuite.Load(directory), new FrogletGrader());

        Assert.Contains(problems, problem => problem.Contains("wrong-abs.flet passes"));
        Assert.DoesNotContain(problems, problem => problem.Contains("wrong-zero.flet"));
        Assert.Contains(problems, problem => problem.Contains("'strings-bad': the reference solution does not compile"));
        Assert.Contains(problems, problem => problem.Contains("'strings-silent': the reference solution prints nothing"));
        Assert.Contains(problems, problem => problem.Contains("no context named '@no-such-context'"));
        Assert.Contains(problems, problem => problem.Contains("the context file 'missing.md' does not exist"));
        Assert.Equal(5, problems.Count);
    }

    [Fact]
    public void ATaskThatAnotherSolutionPassesChecksNothing()
    {
        using TempFolder folder = new();
        string directory = Suites.WriteSumSuite(folder);
        folder.Write("mini/tasks/basics-hello/prompt.md", "Print hello.");
        folder.Write("mini/tasks/basics-hello/solution.flet", "print(\"hello\")\n");
        // The driver prints a constant: any file that compiles passes.
        folder.Write("mini/tasks/basics-sum/driver.flet", "print(\"same\")\n");

        IReadOnlyList<string> problems = SuiteVerification.Problems(EvalSuite.Load(directory), new FrogletGrader());

        Assert.Contains(problems, problem => problem.Contains("Task 'basics-sum': the solution of 'basics-hello' passes it"));
    }
}
