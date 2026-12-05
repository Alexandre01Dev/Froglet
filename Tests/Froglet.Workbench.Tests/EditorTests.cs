using Xunit;

namespace Froglet.Workbench.Tests;

/// <summary>Each editor feature derived from the declaration alone (§6), on the tavern of the corpus.</summary>
public sealed class EditorTests
{
    private static readonly LoweredDocument Tavern = WorkbenchTestKit.LowerCorpus("tavern.dlg");

    private static string Source => Tavern.Source.ToString();

    private static int At(string text, int occurrence = 0, int offset = 0)
    {
        int index = -1;
        for (int count = 0; count <= occurrence; count++)
            index = Source.IndexOf(text, index + 1, StringComparison.Ordinal);
        Assert.True(index >= 0, $"'{text}' is not in the tavern");
        return index + offset;
    }

    private static string Text(Froglet.Text.TextSpan span) => Source.Substring(span.Start, span.Length);

    [Fact]
    public void Colours_come_from_the_token_types_and_mark_definitions()
    {
        IReadOnlyList<WorkbenchColour> colours = WorkbenchEditor.Colours(Tavern);

        Assert.Contains(colours, colour => colour.Type == "keyword" && Text(colour.Span) == "scene");
        Assert.Contains(colours, colour => colour.Type == "comment" && Text(colour.Span).StartsWith("# The tavern"));
        Assert.Contains(colours, colour => colour.Type == "type" && Text(colour.Span) == "Barkeep");
        Assert.Contains(colours, colour => colour.Type == "string" && Text(colour.Span) == "Order a drink");
        WorkbenchColour intro = colours.Single(colour => colour.Span.Start == At("scene intro", offset: 6));
        Assert.True(intro.IsDeclaration);
        Assert.False(colours.Single(colour => colour.Span.Start == At("-> bar", offset: 3)).IsDeclaration);
        Assert.Equal(colours.OrderBy(colour => colour.Span.Start), colours);
    }

    [Fact]
    public void The_outline_nests_lines_in_their_scenes()
    {
        IReadOnlyList<WorkbenchSymbol> symbols = WorkbenchEditor.Symbols(Tavern);

        Assert.Equal(["tavern", "intro", "bar", "outside"], symbols.Select(symbol => symbol.Name));
        Assert.Equal("function", symbols[0].Kind);
        WorkbenchSymbol intro = symbols[1];
        Assert.Equal("namespace", intro.Kind);
        WorkbenchSymbol say = Assert.Single(intro.Children);
        Assert.Equal("Barkeep", say.Name);
        Assert.Equal("\"Welcome, {name}. You have {gold} gold.\"", say.Detail);
        Assert.Equal("intro", Text(intro.NameSpan));
    }

    [Fact]
    public void Scenes_fold_from_their_header_to_their_end()
    {
        IReadOnlyList<(int StartLine, int EndLine)> folds = WorkbenchEditor.Folding(Tavern);

        Assert.Equal([(4, 8), (10, 13), (15, 17)], folds);
    }

    [Fact]
    public void Consecutive_comment_lines_fold_together()
    {
        LoweredDocument document = WorkbenchTestKit.Lower("# one\n# two\n# three\ndialogue d()\n");

        Assert.Equal([(0, 2)], WorkbenchEditor.Folding(document));
    }

    [Fact]
    public void After_an_arrow_completion_offers_the_scenes_in_scope()
    {
        int cursor = At("-> outside", offset: 3);
        IReadOnlyList<WorkbenchCompletion> completions = WorkbenchEditor.Complete(Tavern, cursor);

        Assert.Equal(["intro", "bar", "outside"], completions.Where(completion => completion.IsName).Select(completion => completion.Label));
        Assert.All(completions.Where(completion => completion.IsName), completion => Assert.Equal("scene", completion.Detail));
        // Only a scene's name may follow an arrow: not the "end" a recovering parse would look for at the cursor.
        Assert.DoesNotContain(completions, completion => !completion.IsName);
    }

    [Fact]
    public void At_the_start_of_a_line_completion_offers_the_expected_keywords()
    {
        int cursor = At("    choice \"Step", offset: 4);
        string[] keywords = WorkbenchEditor.Complete(Tavern, cursor)
            .Where(completion => !completion.IsName).Select(completion => completion.Label).ToArray();

        Assert.Contains("choice", keywords);
        Assert.Contains("end", keywords);
        Assert.DoesNotContain("dialogue", keywords);
    }

    [Fact]
    public void Completion_also_works_in_a_file_that_does_not_parse_yet()
    {
        LoweredDocument document = WorkbenchTestKit.Lower("dialogue d()\nscene a\n    choice \"x\" -> \nend\nscene b\nend\n");
        int cursor = document.Source.ToString().IndexOf("-> ", StringComparison.Ordinal) + 3;

        string[] names = WorkbenchEditor.Complete(document, cursor).Where(completion => completion.IsName)
            .Select(completion => completion.Label).ToArray();

        Assert.Equal(["a", "b"], names);
    }

    [Fact]
    public void Definition_goes_from_a_choice_to_its_scene()
    {
        WorkbenchDefinition? definition = WorkbenchEditor.DefinitionAt(Tavern, At("-> bar", offset: 4));

        Assert.NotNull(definition);
        Assert.Equal(At("scene bar", offset: 6), definition.Span.Start);
    }

    [Fact]
    public void References_list_every_choice_to_a_scene()
    {
        IReadOnlyList<Froglet.Text.TextSpan> references = WorkbenchEditor.ReferencesAt(Tavern, At("scene outside", offset: 7), includeDeclaration: true);

        Assert.Equal(new[] { At("scene outside", offset: 6), At("-> outside", offset: 3), At("-> outside", 1, 3) }.Order(),
            references.Select(span => span.Start).Order());
        Assert.All(references, span => Assert.Equal("outside", Text(span)));
    }

    [Fact]
    public void Rename_rewrites_the_definition_and_its_references()
    {
        (IReadOnlyList<Froglet.Text.TextSpan> edits, string? problem) = WorkbenchEditor.Rename(Tavern, At("-> outside", offset: 4), "street");

        Assert.Null(problem);
        Assert.Equal(3, edits.Count);
    }

    [Theory]
    [InlineData("Street", "is not a IDENT of this language")]
    [InlineData("two words", "is not a IDENT of this language")]
    [InlineData("end", "is not a IDENT of this language")]
    [InlineData("choice", "is not a IDENT of this language")]
    [InlineData("while", "Froglet reserves it")]
    [InlineData("__hidden", "Froglet reserves it")]
    [InlineData("bar", "a scene is already named 'bar'")]
    public void Rename_refuses_names_the_language_or_Froglet_cannot_take(string newName, string problem)
    {
        (IReadOnlyList<Froglet.Text.TextSpan> edits, string? refused) = WorkbenchEditor.Rename(Tavern, At("scene intro", offset: 7), newName);

        Assert.Empty(edits);
        Assert.Contains(problem, refused);
    }

    [Fact]
    public void Hover_on_a_reference_shows_the_scene_and_the_comment_above_it()
    {
        (Froglet.Text.TextSpan Span, string Markdown)? hover = WorkbenchEditor.Hover(Tavern, At("scene intro", offset: 8));

        Assert.NotNull(hover);
        Assert.Equal("**scene** `intro`\n\nThe barkeep greets whoever comes in.\n\n0 references", hover.Value.Markdown);

        (Froglet.Text.TextSpan Span, string Markdown)? toOutside = WorkbenchEditor.Hover(Tavern, At("-> outside", offset: 5));
        Assert.Equal("outside", Text(toOutside!.Value.Span));
        Assert.EndsWith("2 references", toOutside.Value.Markdown);
    }
}
