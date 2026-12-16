using Froglet.Evals.Grading;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

public sealed class FrogletGraderTests
{
    private readonly FrogletGrader _grader = new();

    [Fact]
    public void TheReferencePasses()
    {
        GradeResult result = _grader.Grade(Suites.SumTask(), Suites.SumSolution, explain: false);

        Assert.Equal(GradeOutcome.Passed, result.Outcome);
        Assert.Empty(result.Codes);
        Assert.Equal("", result.Feedback);
    }

    [Fact]
    public void WhatTheCandidatePrintsItselfIsIgnored()
    {
        GradeResult result = _grader.Grade(Suites.SumTask(), Suites.SumSolution + "\nprint(\"debug\", sumList([5]))\n", explain: false);

        Assert.True(result.Passed, result.Feedback);
    }

    [Fact]
    public void ACompileErrorGivesItsCodeAndLine()
    {
        const string candidate = """
            fun sumList(values: List<Int>): Int {
                var total = 0
                Int label = "x"
                return total
            }
            """;

        GradeResult result = _grader.Grade(Suites.SumTask(), candidate, explain: false);

        Assert.Equal(GradeOutcome.CompileError, result.Outcome);
        string code = Assert.Single(result.Codes);
        Assert.Equal("FLET1215", code);
        Assert.Contains($"{code} at line 3, column", result.Feedback);
        Assert.Contains("Int label = \"x\"", result.Feedback);
        Assert.DoesNotContain("About ", result.Feedback);
    }

    [Fact]
    public void AMissingFunctionIsReportedInTheChecks()
    {
        GradeResult result = _grader.Grade(Suites.SumTask(), Suites.SumSolution.Replace("sumList", "total"), explain: false);

        Assert.Equal(GradeOutcome.CompileError, result.Outcome);
        Assert.Contains("in the code that checks your file", result.Feedback);
    }

    [Fact]
    public void TheExplainFeedbackAddsTheCompilerExplanation()
    {
        const string candidate = """
            fun sumList(values: List<Int>): Int {
                return "none"
            }
            """;

        GradeResult plain = _grader.Grade(Suites.SumTask(), candidate, explain: false);
        GradeResult explained = _grader.Grade(Suites.SumTask(), candidate, explain: true);

        Assert.Equal(GradeOutcome.CompileError, explained.Outcome);
        string code = explained.Codes[0];
        Assert.StartsWith(plain.Feedback, explained.Feedback);
        Assert.Contains($"About {code}: ", explained.Feedback);
        Assert.True(explained.Feedback.Length > plain.Feedback.Length);
    }

    [Fact]
    public void ARuntimeErrorGivesItsCodeAndLine()
    {
        const string candidate = """
            fun sumList(values: List<Int>): Int {
                return values[0]
            }
            """;

        GradeResult result = _grader.Grade(Suites.SumTask(), candidate, explain: false);

        Assert.Equal(GradeOutcome.RuntimeError, result.Outcome);
        Assert.Equal("FLET2501", Assert.Single(result.Codes));
        Assert.Contains("fails when it runs: FLET2501 at line 2", result.Feedback);
        Assert.Contains("return values[0]", result.Feedback);
    }

    [Fact]
    public void AnEndlessLoopIsStoppedByTheBudget()
    {
        const string candidate = """
            fun sumList(values: List<Int>): Int {
                var total = 0
                while (true) {
                    total = total + 1
                }
                return total
            }
            """;

        GradeResult result = _grader.Grade(Suites.SumTask(budget: 100_000), candidate, explain: false);

        Assert.Equal(GradeOutcome.BudgetExceeded, result.Outcome);
        Assert.Equal("FLET5001", Assert.Single(result.Codes));
        Assert.Contains("stopped after 100000 instructions", result.Feedback);
    }

    [Fact]
    public void AWrongResultShowsTheFirstDifferentCheck()
    {
        const string candidate = """
            fun sumList(values: List<Int>): Int {
                var total = 0
                for (index in 1..values.length) {
                    total = total + values[index]
                }
                return total
            }
            """;

        GradeResult result = _grader.Grade(Suites.SumTask(), candidate, explain: false);

        Assert.Equal(GradeOutcome.WrongOutput, result.Outcome);
        Assert.Empty(result.Codes);
        Assert.Contains("check 2 of 3 gives a different result", result.Feedback);
        Assert.Contains("expected: 6", result.Feedback);
        Assert.Contains("got:      5", result.Feedback);
    }

    [Fact]
    public void AWholeProgramComparesEverythingItPrints()
    {
        EvalTask task = Suites.SumTask(driver: null) with { Solution = "print(1)\nprint(2)\n" };

        Assert.True(_grader.Grade(task, "print(1)\nprint(2)", explain: false).Passed);
        GradeResult result = _grader.Grade(task, "print(1)\nprint(3)", explain: false);
        Assert.Equal(GradeOutcome.WrongOutput, result.Outcome);
        Assert.Contains("line 2 of what it prints is wrong", result.Feedback);
        Assert.Equal(GradeOutcome.WrongOutput, _grader.Grade(task, "print(1)", explain: false).Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public void NoCodeIsNoCode(string candidate)
    {
        GradeResult result = _grader.Grade(Suites.SumTask(), candidate, explain: false);

        Assert.Equal(GradeOutcome.NoCode, result.Outcome);
        Assert.Contains("no code", result.Feedback);
    }

    [Fact]
    public void AReferenceThatDoesNotCompileIsTheSuitesFault()
    {
        EvalTask task = Suites.SumTask() with { Solution = "fun sumList(values: List<Int>): Int { return \"x\" }" };

        EvalException error = Assert.Throws<EvalException>(() => _grader.Grade(task, Suites.SumSolution, explain: false));
        Assert.Contains("the reference solution does not compile", error.Message);
    }

    [Fact]
    public void TheLanguageSkillIsTheOneContext()
    {
        Assert.Contains("Froglet", _grader.Context(FrogletGrader.LanguageContext));
        Assert.Null(_grader.Context("something-else"));
    }
}
