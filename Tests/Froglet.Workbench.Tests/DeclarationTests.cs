using Xunit;

namespace Froglet.Workbench.Tests;

/// <summary>
/// A declaration is data, refused as a whole when it asks for what the workbench will not run
/// (Docs/DESIGN-LANG-WORKBENCH.md §3, §7.1): each refusal names its line and what is wrong.
/// </summary>
public sealed class DeclarationTests
{
    private const string Minimal = """
        language mini {
            start = File
        }
        tokens {
            skip  ws   = /[ \t\n]+/
            token WORD = /[a-z]+/
        }
        rules {
            File = WORD* EOF
        }
        """;

    [Fact]
    public void The_dialogue_declaration_is_read_with_its_modes_rules_and_lowerings()
    {
        LanguageDeclaration dialogue = WorkbenchTestKit.Dialogue;

        Assert.Equal("dialogue", dialogue.Id);
        Assert.Equal("Script", dialogue.Start);
        Assert.Equal(["default", "string"], dialogue.Modes.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("Choice", dialogue.Rules.Keys);
        Assert.Equal("NEWLINE", dialogue.Recovers["Line"]);
        Assert.True(File.Exists(dialogue.RuntimePath));
        Assert.Contains(".dlg", dialogue.Extensions);
    }

    [Fact]
    public void A_minimal_declaration_is_accepted()
    {
        LanguageDeclaration mini = WorkbenchTestKit.Read(Minimal);
        Assert.Equal("mini", mini.Id);
    }

    [Fact]
    public void Left_recursion_is_refused_with_its_cycle()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(Minimal.Replace(
            "File = WORD* EOF", "File = Sum EOF\n    Sum = Sum \"+\" WORD / WORD").Replace(
            "token WORD = /[a-z]+/", "token WORD = /[a-z]+/\n    token PLUS = \"+\"")));
        FgramProblem problem = Assert.Single(refused.Problems);
        Assert.Contains("left recursion: Sum -> Sum", problem.Message);
        Assert.Equal(11, problem.Line);
    }

    [Fact]
    public void Indirect_left_recursion_is_refused()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(Minimal.Replace(
            "File = WORD* EOF", "File = A EOF\n    A = B? WORD\n    B = A WORD")));
        Assert.Contains(refused.Problems, problem => problem.Message.Contains("left recursion: A -> B -> A"));
    }

    [Fact]
    public void A_pattern_that_needs_backtracking_is_refused()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("/[a-z]+/", @"/([a-z])\1/")));
        FgramProblem problem = Assert.Single(refused.Problems);
        Assert.Contains("needs backtracking", problem.Message);
        Assert.Equal(6, problem.Line);
    }

    [Fact]
    public void A_lookaround_pattern_is_refused()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("/[a-z]+/", "/[a-z]+(?=x)/")));
        Assert.Contains("needs backtracking", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void An_unknown_key_is_refused_with_its_position()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("start = File", "start = File\n    colour = \"green\"")));
        FgramProblem problem = Assert.Single(refused.Problems);
        Assert.Equal(3, problem.Line);
        Assert.Equal(5, problem.Column);
        Assert.Contains("unknown key 'colour'", problem.Message);
    }

    [Theory]
    [InlineData("widgets { }", "unknown block 'widgets'")]
    [InlineData("layout { }", "the layout block is not implemented")]
    [InlineData("checks { }", "the checks block is not implemented")]
    public void Unknown_and_unimplemented_blocks_are_refused(string block, string message)
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(Minimal + "\n" + block));
        Assert.Contains(message, Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void The_embedded_form_is_refused_by_this_version()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("start = File", "start = File\n    forms = module, embedded")));
        Assert.Contains("embedded form is not implemented", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void A_repetition_of_something_that_can_match_nothing_is_refused()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("File = WORD* EOF", "File = (WORD?)* EOF")));
        Assert.Contains("can match nothing would never end", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void Names_nothing_declares_are_refused_together()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("File = WORD* EOF", "File = WORD* Missing \"nope\" EOF @define(thing, label)")));
        Assert.Contains(refused.Problems, problem => problem.Message.Contains("'Missing' is neither a rule nor a token"));
        Assert.Contains(refused.Problems, problem => problem.Message.Contains("no token reads \"nope\""));
        Assert.Contains(refused.Problems, problem => problem.Message.Contains("no element is labelled 'label'"));
    }

    [Fact]
    public void A_runtime_outside_the_language_folder_or_missing_is_refused()
    {
        FgramException outside = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("start = File", "start = File\n    runtime = \"../escape.flet\"")));
        Assert.Contains("the runtime is a path inside the language's folder", outside.Problems[0].Message);

        FgramException missing = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal.Replace("start = File", "start = File\n    runtime = \"runtime/none.flet\"")));
        Assert.Contains("does not exist", Assert.Single(missing.Problems).Message);
    }

    [Fact]
    public void A_lowering_that_names_no_label_is_refused()
    {
        FgramException refused = Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(
            Minimal + "\nlower {\n    File = \"{each words}\"\n}\n"));
        Assert.Contains("'words' names no label of 'File'", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void A_runaway_lowering_becomes_a_diagnostic_instead_of_memory_pressure()
    {
        // 200 KB of glue for each word: six words would write 1.2 MB, past the cap of max(1 MB, 16 × the input).
        string glue = new('x', 200 * 1024);
        LanguageDeclaration mini = WorkbenchTestKit.Read(Minimal + $"\nlower {{\n    WORD = \"{glue}\"\n}}\n");

        LoweredDocument lowered = WorkbenchEngine.Lower(mini, Froglet.Text.SourceText.From("a b c d e f", "six.test"));

        WorkbenchDiagnostic diagnostic = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Output, diagnostic.Code);
        Assert.Null(lowered.Froglet);
        Assert.False(lowered.IsClean);
    }
}
