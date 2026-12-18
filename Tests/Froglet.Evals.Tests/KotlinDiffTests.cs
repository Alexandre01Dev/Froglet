using System.Text.RegularExpressions;
using Froglet.Evals.Grading;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

/// <summary>The kotlin-diff context never teaches what the compiler refuses, and stays short.</summary>
public sealed class KotlinDiffTests
{
    private static string Text => File.ReadAllText(Path.Combine(Repository.CoreSuite, "context", "kotlin-diff.md")).Replace("\r\n", "\n");

    [Fact]
    public void EveryFrogletBlockCompilesAndRuns()
    {
        MatchCollection blocks = Regex.Matches(Text, "```froglet\n(.*?)```", RegexOptions.Singleline);
        FrogletGrader grader = new();

        Assert.NotEmpty(blocks);
        foreach (Match block in blocks)
        {
            string program = block.Groups[1].Value;
            EvalTask task = new("kotlin-diff-block", "kotlin", "", program, null, 1_000_000, Path.GetTempPath());
            GradeResult result = grader.Grade(task, program, explain: false);
            Assert.True(result.Passed, program + "\n" + result.Feedback);
        }
    }

    [Fact]
    public void ItIsAtMostAThirdOfTheLanguageSkill()
    {
        int skill = new FrogletGrader().Context(FrogletGrader.LanguageContext)!.Length;

        Assert.True(Text.Length * 3 <= skill, $"kotlin-diff.md is {Text.Length} characters; the skill is {skill}.");
    }

    [Fact]
    public void TwoConditionsUseItAndBareCheckExplainHasNoContext()
    {
        EvalSuite suite = EvalSuite.Load(Repository.CoreSuite);

        Assert.Equal(new[] { "kotlin-diff", "kotlin-diff-check" },
            suite.Conditions.Where(condition => condition.Context.Contains("context/kotlin-diff.md")).Select(condition => condition.Name));
        EvalCondition explain = suite.SelectConditions("bare-check-explain")[0];
        Assert.Empty(explain.Context);
        Assert.Equal(FeedbackKind.DiagnosticsAndExplanations, explain.Feedback);
    }
}
