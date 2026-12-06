using Froglet.Text;
using Xunit;

namespace Froglet.Workbench.Tests;

/// <summary>Lexing, parsing with recovery, binding and lowering of the dialogue language (§3.3 to §3.6, §4).</summary>
public sealed class PipelineTests
{
    private static string Text(LoweredDocument document, TextSpan span) => document.Source.ToString().Substring(span.Start, span.Length);

    [Fact]
    public void The_lexer_switches_modes_and_hands_holes_to_Froglet()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d(gold: Int)\nscene a\n    Bob: \"Hi {gold + 1} \\\"x\\\"\"\nend\n");

        string[] names = lowered.Tokens.Select(token => token.Name).ToArray();
        Assert.Equal(
            ["dialogue", "IDENT", "LPAREN", "froglet.parameters", "RPAREN", "NEWLINE",
             "scene", "IDENT", "NEWLINE",
             "NAME", "COLON", "QUOTE", "TEXT", "LBRACE", "froglet.expression", "RBRACE", "TEXT", "ESCAPE", "TEXT", "ESCAPE", "QUOTE", "NEWLINE",
             "end", "NEWLINE", "EOF"],
            names);
        WorkbenchToken hole = lowered.Tokens.Single(token => token.Name == "froglet.expression");
        Assert.Equal(WorkbenchTokenKind.Froglet, hole.Kind);
        Assert.Equal("gold + 1", hole.Text);
        Assert.Equal("gold: Int", lowered.Tokens.Single(token => token.Name == "froglet.parameters").Text);
        Assert.True(lowered.IsClean, string.Join("; ", lowered.Diagnostics));
    }

    [Fact]
    public void Froglet_inside_a_hole_keeps_its_own_braces_and_strings()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d(names: List<String>)\nscene a\n    Bob: \"{\"}\" + names[0]}\"\nend\n");

        WorkbenchToken hole = lowered.Tokens.Single(token => token.Name == "froglet.expression");
        Assert.Equal("\"}\" + names[0]", hole.Text);
        Assert.True(lowered.IsClean, string.Join("; ", lowered.Diagnostics));
    }

    [Fact]
    public void Comments_are_trivia_with_their_colour_and_unknown_characters_one_diagnostic()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("# a comment\ndialogue d()\n%%%\nscene a\nend\n");

        WorkbenchToken comment = Assert.Single(lowered.Trivia);
        Assert.Equal("comment", comment.SemanticType);
        WorkbenchDiagnostic lexical = Assert.Single(lowered.Diagnostics, diagnostic => diagnostic.Code == WorkbenchCodes.Lexical);
        Assert.Equal("%%%", Text(lowered, lexical.Span));
    }

    [Fact]
    public void An_unclosed_hole_is_a_lexical_error()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d()\nscene a\n    Bob: \"{gold\n");

        Assert.Contains(lowered.Diagnostics, diagnostic =>
            diagnostic.Code == WorkbenchCodes.Lexical && diagnostic.Message.Contains("is not closed by '}'"));
    }

    [Fact]
    public void A_broken_line_is_skipped_to_its_newline_and_the_next_lines_are_still_read()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("syntax.dlg");

        WorkbenchDiagnostic syntax = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Syntax, syntax.Code);
        Assert.Equal("unexpected '\"'; expected COLON", syntax.Message);
        Assert.Equal("\"", Text(lowered, syntax.Span));
        Assert.Contains(lowered.Root!.DescendantsAndSelf(), node => node.IsError);
        Assert.Single(lowered.Root!.DescendantsAndSelf(), node => node.Rule == "Say" && !node.IsError);
        Assert.Contains("This line is read", lowered.Froglet);
    }

    [Fact]
    public void Without_a_recovery_the_farthest_failure_lists_what_was_expected()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d()\nscene\n");

        WorkbenchDiagnostic syntax = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Syntax, syntax.Code);
        Assert.Contains("expected IDENT", syntax.Message);
        Assert.Null(lowered.Froglet);
    }

    [Fact]
    public void A_choice_may_name_a_scene_declared_below_it()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("tavern.dlg");

        Assert.True(lowered.IsClean, string.Join("; ", lowered.Diagnostics));
        Assert.Equal(["intro", "bar", "outside"], lowered.Definitions.Select(definition => definition.Name));
        Assert.All(lowered.References, reference => Assert.NotNull(reference.Target));
        WorkbenchReference toBar = lowered.References.First(reference => reference.Name == "bar");
        Assert.True(toBar.Span.Start < toBar.Target!.Span.Start);
    }

    [Fact]
    public void An_unresolved_scene_suggests_the_closest_name()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("unresolved.dlg");

        WorkbenchDiagnostic unresolved = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Unresolved, unresolved.Code);
        Assert.Equal("no scene is named 'outsde'; did you mean 'outside'?", unresolved.Message);
        Assert.Equal("outsde", Text(lowered, unresolved.Span));
    }

    [Fact]
    public void A_second_scene_of_the_same_name_is_reported_at_the_second()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("duplicate.dlg");

        WorkbenchDiagnostic duplicate = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Duplicate, duplicate.Code);
        Assert.Equal("scene 'intro' is already defined (line 3)", duplicate.Message);
        Assert.Equal(7, lowered.Source.GetPosition(duplicate.Span.Start).Line);
    }

    [Fact]
    public void Tavern_lowers_to_the_expected_module()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("tavern.dlg");
        string expected = File.ReadAllText(WorkbenchTestKit.CorpusPath(Path.Combine("expected", "tavern.flet")));

        Assert.Equal(expected.ReplaceLineEndings("\n"), lowered.Froglet!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Holes_map_back_one_to_one_and_glue_to_the_node_that_wrote_it()
    {
        LoweredDocument lowered = WorkbenchTestKit.LowerCorpus("tavern.dlg");
        FletSourceMap map = lowered.Map!;
        string source = lowered.Source.ToString();
        string generated = lowered.Froglet!;

        int hole = source.IndexOf("gold >= 5", StringComparison.Ordinal);
        Assert.True(map.TryMapToGenerated(hole + 5, out int inGenerated));
        Assert.Equal("gold >= 5", generated.Substring(inGenerated - 5, 9));
        Assert.True(map.TryMapToSource(new TextSpan(inGenerated - 5, 9), out TextSpan back));
        Assert.Equal(new TextSpan(hole, 9), back);

        int glue = generated.IndexOf("__dlg.choice(", StringComparison.Ordinal);
        Assert.True(map.TryMapToSource(new TextSpan(glue, 12), out TextSpan choice));
        Assert.StartsWith("choice \"Order a drink\" -> bar if {gold >= 5}", Text(lowered, choice));
    }

    [Fact]
    public void Text_never_becomes_Froglet_code_or_interpolation()
    {
        // Bob: "$5 \" \\ \{x\}"
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d()\nscene a\n    Bob: \"$5 \\\" \\\\ \\{x\\}\"\nend\n");

        Assert.True(lowered.IsClean, string.Join("; ", lowered.Diagnostics));
        // "\$5 " + "\"" + " " + "\\" + " " + "{" + "x" + "}"
        Assert.Contains("\"\\$5 \" + \"\\\"\" + \" \" + \"\\\\\" + \" \" + \"{\" + \"x\" + \"}\"", lowered.Froglet);
    }

    [Fact]
    public void A_scene_named_as_a_Froglet_keyword_is_refused_at_its_name()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d()\nscene while\nend\n");

        WorkbenchDiagnostic bad = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.BadName, bad.Code);
        Assert.Equal("while", Text(lowered, bad.Span));
        Assert.Contains("Froglet keyword", bad.Message);
    }

    [Fact]
    public void Lowering_is_deterministic_and_the_generated_path_sits_beside_the_runtime()
    {
        LoweredDocument first = WorkbenchTestKit.LowerCorpus("tavern.dlg");
        LoweredDocument second = WorkbenchTestKit.LowerCorpus("tavern.dlg");

        Assert.Equal(first.Froglet, second.Froglet);
        Assert.Equal(first.GeneratedPath, second.GeneratedPath);
        Assert.Equal(Path.Combine(WorkbenchTestKit.DialogueFolder, ".lowered"), Path.GetDirectoryName(first.GeneratedPath));
        Assert.StartsWith("tavern.dlg.", Path.GetFileName(first.GeneratedPath));
    }
}
