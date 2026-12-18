using Froglet.Evals.Grading;
using Froglet.Evals.Repair;
using Froglet.Evals.Tests.Harness;
using Xunit;

namespace Froglet.Evals.Tests;

/// <summary>The repair box against the real engine: each rule on a small failing program, and the guarantees.</summary>
public sealed class RepairBoxTests
{
    private static readonly string RulesPath = Path.Combine(Repository.Root, "Tools", "FrogletEvals", "Repair", RepairRuleSet.DefaultFileName);
    private static readonly Lazy<RepairRuleSet> ShippedRules = new(() => RepairRuleSet.Load(RulesPath));

    private readonly FrogletGrader _grader = new();

    /// <summary>A whole-program task: the candidate passes when it prints what <paramref name="expected"/> prints.</summary>
    private static EvalTask Prints(params string[] expected) => new(
        "repair-probe", "repair", "", string.Concat(expected.Select(line => $"print(\"{line}\")\n")), null, 1_000_000, Path.GetTempPath());

    private RepairOutcome Repair(EvalTask task, string candidate, RepairRuleSet? rules = null) =>
        new RepairBox(rules ?? ShippedRules.Value).Repair(candidate, text => _grader.Grade(task, text, explain: false));

    private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

    [Theory]
    [InlineData("string-index", "b", new[] { "var s = \"abc\"", "String c = s[1]", "print(c)" })]
    [InlineData("map-missing-key", "none", new[] { "fun phone(m: Map<String, String>, k: String): String? {", "    return m[k]", "}", "print(phone({\"a\": \"1\"}, \"b\") ?? \"none\")" })]
    [InlineData("boolean-type", "true", new[] { "fun positive(x: Int): Boolean {", "    return x > 0", "}", "print(positive(2))" })]
    [InlineData("let-or-val", "5", new[] { "let a = 2", "var b = 3", "print(a + b)" })]
    [InlineData("arrow-function-type", "3", new[] { "fun twice(f: (Int) -> Int, x: Int): Int {", "    return f(f(x))", "}", "print(twice((x: Int) -> x + 1, 1))" })]
    [InlineData("empty-list-assignment", "1", new[] { "fun fresh(): Int {", "    List<Int> xs = [1, 2]", "    xs = []", "    xs.add(4)", "    return xs.length", "}", "print(fresh())" })]
    [InlineData("list-literal-return", "1", new[] { "fun parts(a: Int, b: Int): List<Int> {", "    var q = a / b", "    var r = a % b", "    return [q, r]", "}", "print(parts(7, 2)[1])" })]
    [InlineData("lower-case-method", "abc", new[] { "print(\"AbC\".toLowerCase())" })]
    [InlineData("enum-class", "g", new[] { "enum class Light { Red, Green }", "fun letter(l: Light): String {", "    return match (l) {", "        Light.Red => \"r\",", "        Light.Green => \"g\"", "    }", "}", "print(letter(Light.Green))" })]
    [InlineData("enum-payload-labels", "10", new[] { "enum Shape {", "    Square(side: Int),", "    Rect(width: Int, height: Int)", "}", "fun area(s: Shape): Int {", "    return match (s) {", "        Shape.Square(a) => a * a,", "        Shape.Rect(w, h) => w * h", "    }", "}", "print(area(Shape.Rect(2, 5)))" })]
    [InlineData("untyped-block-lambda", "2", new[] { "fun counter(start: Int): fun(): Int {", "    var n = start", "    return () -> {", "        n = n + 1", "        return n", "    }", "}", "print(counter(1)())" })]
    [InlineData("assignment-declares", "x", new[] { "fun pick(name: String?): String {", "    n = name ?? \"x\"", "    return n", "}", "print(pick(null))" })]
    public void EachRuleRepairsTheMistakeItWasWrittenFor(string rule, string expected, string[] program)
    {
        EvalTask task = Prints(expected);
        string candidate = Lines(program);
        Assert.False(_grader.Grade(task, candidate, explain: false).Passed);

        RepairOutcome outcome = Repair(task, candidate);

        Assert.True(outcome.Grade.Passed, $"{outcome.Grade.Feedback}\n{outcome.Candidate}");
        Assert.Contains(outcome.Applications, application => application.Rule == rule);
        Assert.True(_grader.Grade(task, outcome.Candidate, explain: false).Passed);
    }

    [Fact]
    public void BothDeclarationKeywordsAndTheLowerCaseSpellingsAreCovered()
    {
        RepairOutcome declarations = Repair(Prints("5"), Lines("val a = 2", "let b = 3", "print(a + b)"));
        RepairOutcome lower = Repair(Prints("abc"), Lines("print(\"AbC\".lowercase())"));

        Assert.True(declarations.Grade.Passed, declarations.Grade.Feedback);
        Assert.Equal(2, declarations.Applications.Count(application => application.Rule == "let-or-val"));
        Assert.True(lower.Grade.Passed, lower.Grade.Feedback);
    }

    [Fact]
    public void ApplicationsRecordTheRuleTheLineAndTheLineBeforeAndAfter()
    {
        RepairOutcome outcome = Repair(Prints("true"), Lines("fun positive(x: Int): Boolean {", "    return x > 0", "}", "print(positive(2))"));

        RepairApplication application = Assert.Single(outcome.Applications);
        Assert.Equal(new RepairApplication("boolean-type", "FLET1214", 1, "fun positive(x: Int): Boolean {", "fun positive(x: Int): Bool {", 1), application);
    }

    [Fact]
    public void ACandidateThatPassesIsReturnedUnchanged()
    {
        // CRLF line ends and trailing spaces: the grader normalises them, the box must not.
        string candidate = "var s = \"abc\"  \r\nprint(s.substring(1, 1))\r\n\r\n";

        RepairOutcome outcome = Repair(Prints("b"), candidate);

        Assert.True(outcome.Grade.Passed);
        Assert.Same(candidate, outcome.Candidate);
        Assert.Empty(outcome.Applications);
        Assert.Equal(0, outcome.Tries);
    }

    [Fact]
    public void AWrongResultIsLeftAlone()
    {
        // Runs and prints the wrong text: no diagnostic, so nothing for the box, whatever the rules could match.
        string candidate = Lines("fun positive(x: Int): Bool {", "    return x < 0", "}", "print(positive(2))");

        RepairOutcome outcome = Repair(Prints("true"), candidate);

        Assert.Equal(GradeOutcome.WrongOutput, outcome.Grade.Outcome);
        Assert.Same(candidate, outcome.Candidate);
        Assert.Equal(0, outcome.Tries);
    }

    [Fact]
    public void ARewriteThatLeavesTheErrorIsReverted()
    {
        // A rule that rewrites s[1] into s[2]: still a String index, so FLET2503 stays at line 2 and the rewrite goes.
        RepairRuleSet rules = RepairRuleSet.Parse("""
            { "language": "Froglet", "rules": [ {
                "id": "useless", "code": "FLET2503", "message": "String", "find": "\\[1\\]", "replace": "[2]", "scope": "line",
                "languages": ["Test"], "why": "test", "examples": [ { "model": "m", "condition": "c", "task": "t", "line": "s[1]" } ] } ] }
            """);
        string candidate = Lines("var s = \"abc\"", "String c = s[1]", "print(c)");

        RepairOutcome outcome = Repair(Prints("b"), candidate, rules);

        Assert.Equal(1, outcome.Tries);
        Assert.Empty(outcome.Applications);
        Assert.Same(candidate, outcome.Candidate);
        Assert.Equal(GradeOutcome.RuntimeError, outcome.Grade.Outcome);
    }

    [Fact]
    public void OfTwoIndexExpressionsOnALineOnlyTheStringOneIsRewritten()
    {
        string candidate = Lines("List<String> words = [\"b\", \"y\"]", "var s = \"abc\"", "if (words[0] == s[1]) {", "    print(\"same\")", "}");

        RepairOutcome outcome = Repair(Prints("same"), candidate);

        Assert.True(outcome.Grade.Passed, outcome.Grade.Feedback + "\n" + outcome.Candidate);
        RepairApplication application = Assert.Single(outcome.Applications);
        Assert.Equal("string-index", application.Rule);
        Assert.Equal("if (words[0] == s.substring(1, 1)) {", application.After);
        // words[0] was tried first, on its own, and reverted: a List has no substring.
        Assert.Equal(2, outcome.Tries);
    }

    [Fact]
    public void AnAmbiguousFormThatCarriesARewriteFailsTheLoad()
    {
        EvalException failure = Assert.Throws<EvalException>(() => RepairRuleSet.Parse("""
            { "language": "Froglet", "rules": [], "ambiguous": [ {
                "id": "substring-two-arguments", "form": "s.substring(a, b)",
                "readings": { "Kotlin": "start, end", "Froglet": "start, length" },
                "why": "both compile", "find": "substring\\((\\w+), (\\w+)\\)", "replace": "substring($1, $2 - $1)" } ] }
            """));

        Assert.Contains("must carry no rewrite", failure.Message);
    }

    [Fact]
    public void TheShippedRulesFileLoadsAndKeepsTheAmbiguousFormsApart()
    {
        RepairRuleSet rules = ShippedRules.Value;

        Assert.Equal("Froglet", rules.Language);
        Assert.True(rules.Rules.Count >= 10);
        Assert.All(rules.Rules, rule => Assert.NotEmpty(rule.Rule.Examples));
        string[] ambiguous = rules.Ambiguous.Select(form => form.Id).ToArray();
        Assert.Contains("substring-two-arguments", ambiguous);
        Assert.Contains("range-two-dots", ambiguous);
        Assert.All(rules.Ambiguous, form => Assert.Contains("Froglet", form.Readings.Keys));
        // No rule rewrites a form the file calls ambiguous.
        Assert.DoesNotContain(rules.Rules, rule => rule.Rule.Find.Contains("substring", StringComparison.Ordinal) || rule.Rule.Find.Contains(@"\.\.", StringComparison.Ordinal));
    }

    [Fact]
    public void TheRulesFileShipsBesideItsCodeWithTheSameLetterCase()
    {
        string folder = Path.Combine(Repository.Root, "Tools", "FrogletEvals");
        Assert.Contains("Repair", Directory.GetDirectories(folder).Select(Path.GetFileName));
        Assert.Contains(RepairRuleSet.DefaultFileName, Directory.GetFiles(Path.Combine(folder, "Repair")).Select(Path.GetFileName));
        Assert.Contains("RepairRules.cs", Directory.GetFiles(Path.Combine(folder, "Repair")).Select(Path.GetFileName));
        // And the build copies it where the tool looks for it.
        Assert.True(File.Exists(RepairRuleSet.DefaultPath), RepairRuleSet.DefaultPath);
        Assert.Equal(ShippedRules.Value.Rules.Count, RepairRuleSet.LoadDefault().Rules.Count);
    }

    [Theory]
    [InlineData("{msg:missing}", "x", "names no group")]
    [InlineData("x", "a\nb", "one line")]
    [InlineData("(", "x", "not a valid regular expression")]
    public void ABadRuleFailsTheLoad(string find, string replace, string expected)
    {
        string json = $$"""
            { "rules": [ { "id": "bad", "code": "FLET1", "message": "m", "find": {{System.Text.Json.JsonSerializer.Serialize(find)}},
              "replace": {{System.Text.Json.JsonSerializer.Serialize(replace)}}, "scope": "line", "languages": ["X"], "why": "w",
              "examples": [ { "model": "m", "condition": "c", "task": "t", "line": "l" } ] } ] }
            """;

        EvalException failure = Assert.Throws<EvalException>(() => RepairRuleSet.Parse(json));

        Assert.Contains(expected, failure.Message);
    }

    [Fact]
    public void AnAssignmentReadNowhereElseIsNotTurnedIntoADeclaration()
    {
        // 'totl' is assigned and never read: a misspelling, not a Python declaration. The guard leaves it.
        string candidate = Lines("fun f(): Int {", "    var total = 1", "    totl = 2", "    return total", "}", "print(f())");

        RepairOutcome outcome = Repair(Prints("2"), candidate);

        Assert.Empty(outcome.Applications);
        Assert.Equal(GradeOutcome.CompileError, outcome.Grade.Outcome);
    }
}
