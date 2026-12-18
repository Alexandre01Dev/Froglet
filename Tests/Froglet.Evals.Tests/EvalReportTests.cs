using Xunit;

namespace Froglet.Evals.Tests;

public sealed class EvalReportTests
{
    private static RoundRecord Round(int number, GradeOutcome outcome, params string[] codes) =>
        new(number, outcome, codes, 100, 20, 1000, 200, 5);

    private static AttemptRecord Attempt(string condition, string task, int? solvedAt, params RoundRecord[] rounds) =>
        new("suite", "model", condition, task, task.Split('-')[0], 1, solvedAt, rounds, null);

    private static List<AttemptRecord> Sample() =>
    [
        Attempt("bare", "basics-a", 1, Round(1, GradeOutcome.Passed)),
        Attempt("bare", "basics-b", null, Round(1, GradeOutcome.CompileError, "FLET1202", "FLET1215")),
        Attempt("bare", "strings-c", null, Round(1, GradeOutcome.CompileError, "FLET1202")),
        Attempt("bare", "strings-d", null, Round(1, GradeOutcome.WrongOutput)),
        Attempt("check", "basics-a", 1, Round(1, GradeOutcome.Passed)),
        Attempt("check", "basics-b", 2, Round(1, GradeOutcome.CompileError, "FLET1202"), Round(2, GradeOutcome.Passed)),
        Attempt("check", "strings-c", 3, Round(1, GradeOutcome.RuntimeError, "FLET2501"), Round(2, GradeOutcome.WrongOutput), Round(3, GradeOutcome.Passed)),
        Attempt("check", "strings-d", null, Round(1, GradeOutcome.BudgetExceeded, "FLET5001"), Round(2, GradeOutcome.NoCode), Round(3, GradeOutcome.WrongOutput)),
        new("suite", "model", "check", "strings-e", "strings", 1, null, [], "timed out"),
    ];

    [Fact]
    public void CountsPassAtRoundOneAndSolved()
    {
        EvalSummary summary = EvalReport.Summarize(Sample());

        Assert.Equal("suite", summary.Suite);
        ConditionSummary bare = summary.Conditions.Single(row => row.Condition == "bare");
        Assert.Equal(4, bare.Attempts);
        Assert.Equal(0, bare.Errors);
        Assert.Equal(1, bare.PassedFirst);
        Assert.Equal(1, bare.Solved);
        Assert.Equal(0.25, bare.PassAtFirst);

        ConditionSummary check = summary.Conditions.Single(row => row.Condition == "check");
        Assert.Equal(4, check.Attempts);
        Assert.Equal(1, check.Errors);
        Assert.Equal(1, check.PassedFirst);
        Assert.Equal(3, check.Solved);
        Assert.Equal(2.0, check.MeanRoundsWhenSolved);
        Assert.Equal(0.75, check.SolvedRate);
    }

    [Fact]
    public void CountsTokensAndThePriceOfASuccess()
    {
        ConditionSummary check = EvalReport.Summarize(Sample()).Conditions.Single(row => row.Condition == "check");

        // 9 rounds of 100 + 20 tokens, for 3 tasks solved.
        Assert.Equal(900, check.InputTokens);
        Assert.Equal(180, check.OutputTokens);
        Assert.True(check.TokensKnown);
        Assert.Equal(360, check.TokensPerSolved);
        Assert.Equal(9000, check.PromptChars);
    }

    [Fact]
    public void TheHistogramCountsFirstAnswersThatFailed()
    {
        EvalSummary summary = EvalReport.Summarize(Sample());
        ConditionSummary bare = summary.Conditions.Single(row => row.Condition == "bare");
        ConditionSummary check = summary.Conditions.Single(row => row.Condition == "check");

        Assert.Equal(new[] { KeyValuePair.Create("FLET1202", 2), KeyValuePair.Create("FLET1215", 1) }, bare.FirstRoundCodes);
        Assert.Equal(new[] { KeyValuePair.Create("does not compile", 2), KeyValuePair.Create("wrong result", 1) }, bare.FirstRoundOutcomes);
        // Later rounds never count: the histogram is about what the model writes unaided.
        Assert.Equal(new[] { "FLET1202", "FLET2501", "FLET5001" }, check.FirstRoundCodes.Select(pair => pair.Key));

        CategorySummary strings = bare.Categories.Single(category => category.Category == "strings");
        Assert.Equal(new CategorySummary("strings", 2, 0, 0), strings);
    }

    [Fact]
    public void WilsonGivesTheRangeOfAPassRate()
    {
        Assert.Equal((0.0, 1.0), EvalReport.Wilson(0, 0));
        (double low, double high) = EvalReport.Wilson(5, 10);
        Assert.Equal(0.2366, low, 4);
        Assert.Equal(0.7634, high, 4);
        (double none, double some) = EvalReport.Wilson(0, 20);
        Assert.Equal(0, none, 6);
        Assert.Equal(0.1611, some, 4);
        Assert.Equal(1.0, EvalReport.Wilson(20, 20).High, 6);
    }

    [Fact]
    public void TheMarkdownHoldsEachSection()
    {
        string markdown = EvalReport.Markdown(EvalReport.Summarize(Sample()));

        Assert.Contains("# frog-evals: suite", markdown);
        Assert.Contains("| model | bare | 4 | 25 % | 5 %–70 % | 25 % | 1.00 | 100 | 20 | 480 |", markdown);
        Assert.Contains("| model | check | 4 | 25 % | 5 %–70 % | 75 % | 2.00 | 225 | 45 | 360 |", markdown);
        Assert.Contains("- **model / bare**: does not compile 2, wrong result 1; codes: FLET1202 ×2, FLET1215 ×1.", markdown);
        Assert.Contains("model / check: 1", markdown);
        Assert.Contains("| model | bare | 1/2 | 0/2 |", markdown);
    }

    [Fact]
    public void NoTokenCountsShowCharactersInstead()
    {
        List<AttemptRecord> attempts =
        [
            new("suite", "local", "bare", "basics-a", "basics", 1, 1, [new RoundRecord(1, GradeOutcome.Passed, [], null, null, 400, 100, 1)], null),
        ];

        string markdown = EvalReport.Markdown(EvalReport.Summarize(attempts));

        Assert.Contains("| local | bare | 1 | 100 % | 21 %–100 % | 100 % | 1.00 | – | – | – |", markdown);
        Assert.Contains("| local | bare | 400 | 100 |", markdown);
        Assert.Contains("every first answer passed", markdown);
    }

    [Fact]
    public void NothingRecordedSaysSo()
    {
        Assert.Contains("No attempt recorded.", EvalReport.Markdown(EvalReport.Summarize([])));
    }
}
