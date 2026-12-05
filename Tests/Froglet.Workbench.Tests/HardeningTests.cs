using Froglet.Text;
using Xunit;

namespace Froglet.Workbench.Tests;

/// <summary>
/// What a declaration or a source file cannot do to the tools that read it: overflow their stack, make them quadratic,
/// leave a parse without its end, report what a failed alternative tried, or lose a line of the generated module.
/// </summary>
public sealed class HardeningTests
{
    private const string Words = """
        language words {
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

    private static FgramException Refused(string rules) =>
        Assert.Throws<FgramException>(() => WorkbenchTestKit.Read(Words.Replace("File = WORD* EOF", rules)));

    [Fact]
    public void Groups_nested_past_the_cap_are_refused_without_overflowing_the_stack()
    {
        // 100,000 groups would recurse through the reader five frames each: a crash of the process, not a problem.
        string deep = new string('(', 100_000) + "WORD" + new string(')', 100_000);

        FgramException refused = Refused($"File = {deep} EOF");

        Assert.Contains($"nests deeper than {FgramReader.MaximumNesting}", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void Labels_chained_past_the_cap_are_refused()
    {
        string chain = string.Concat(Enumerable.Repeat("a:", 50_000)) + "WORD";

        FgramException refused = Refused($"File = {chain} EOF");

        Assert.Contains("nests deeper than", Assert.Single(refused.Problems).Message);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(100_000)]
    public void An_element_takes_at_most_two_suffixes(int count)
    {
        // Each suffix wraps the element once more: a long run of them would nest as deep as the groups above.
        FgramException refused = Refused($"File = WORD{new string('?', count)} EOF");

        Assert.Contains("at most 2 suffixes", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void An_annotation_takes_at_most_sixteen_arguments()
    {
        string flags = string.Join(", ", Enumerable.Repeat("fold", 10_000));

        FgramException refused = Refused($"File = WORD* EOF @node({flags})");

        Assert.Contains("at most 16 arguments", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void A_refused_declaration_lists_at_most_a_hundred_problems()
    {
        string missing = string.Join(" ", Enumerable.Range(0, 5_000).Select(index => $"Missing{index}"));

        FgramException refused = Refused($"File = {missing} EOF");

        Assert.Equal(FgramReader.MaximumProblems, refused.Problems.Count);
    }

    [Fact]
    public void A_group_of_two_rules_that_can_match_nothing_can_match_nothing()
    {
        // Within one question, the old check took a rule it had already met for one that cannot match nothing: the
        // second B of (B B) hid that the group can, and the repetition was let through.
        FgramException refused = Refused("File = (B B)* EOF\n    B = WORD?");

        Assert.Contains("can match nothing would never end", Assert.Single(refused.Problems).Message);
    }

    [Fact]
    public void Left_recursion_behind_a_group_that_can_match_nothing_is_refused()
    {
        FgramException refused = Refused("File = X EOF\n    X = (B B) X WORD / WORD\n    B = WORD?");

        Assert.Contains(refused.Problems, problem => problem.Message.Contains("left recursion: X -> X"));
    }

    [Fact]
    public void Modes_nested_past_the_cap_still_end_with_EOF_and_parse()
    {
        LanguageDeclaration nest = WorkbenchTestKit.Read("""
            language nest {
                start = File
            }
            tokens {
                skip  ws    = /[ \t\n]+/
                token OPEN  = "(" push inner
                token CLOSE = ")"
            }
            mode inner {
                token OPEN  = "(" push inner
                token CLOSE = ")" pop
            }
            rules {
                File = (OPEN / CLOSE)* EOF
            }
            """);
        string text = new string('(', 100) + new string(')', 100);

        LoweredDocument lowered = WorkbenchEngine.Lower(nest, SourceText.From(text, "deep.test"));

        Assert.Equal(WorkbenchTokenKind.EndOfFile, lowered.Tokens[^1].Kind);
        Assert.Equal(201, lowered.Tokens.Count);
        WorkbenchDiagnostic diagnostic = Assert.Single(lowered.Diagnostics);
        Assert.Contains("modes nest deeper than", diagnostic.Message);
        Assert.NotNull(lowered.Root);
    }

    [Fact]
    public void A_recovery_inside_an_alternative_that_fails_reports_nothing()
    {
        // A recovers inside its Item* and then fails on its closing '!'; B reads the file. The recovery was a guess
        // of A's, and the file is well formed.
        LanguageDeclaration guess = WorkbenchTestKit.Read("""
            language guess {
                start = File
            }
            tokens {
                skip  ws   = /[ \t\n]+/
                token WORD = /[a-z]+/
                token BANG = "!"
                token ASK  = "?"
                token SEMI = ";"
            }
            rules {
                File = (A / B) EOF
                A    = BANG Item* BANG
                B    = BANG WORD* ASK
                Item = WORD SEMI
                recover Item until SEMI
            }
            """);
        List<WorkbenchDiagnostic> diagnostics = [];
        (IReadOnlyList<WorkbenchToken> tokens, _) = WorkbenchLexer.Lex(guess, SourceText.From("! x ?", "guess.test"), diagnostics);

        (CstNode? root, _) = WorkbenchParser.Parse(guess, tokens, diagnostics);

        Assert.NotNull(root);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void A_labelled_repetition_recovers_as_an_unlabelled_one_does()
    {
        LanguageDeclaration labelled = WorkbenchTestKit.Read("""
            language labelled {
                start = File
            }
            tokens {
                skip  ws   = /[ \t\n]+/
                token WORD = /[a-z]+/
                token BANG = "!"
                token SEMI = ";"
            }
            rules {
                File = BANG items:Item* BANG EOF
                Item = WORD SEMI
                recover Item until SEMI
            }
            """);
        List<WorkbenchDiagnostic> diagnostics = [];
        (IReadOnlyList<WorkbenchToken> tokens, _) = WorkbenchLexer.Lex(labelled, SourceText.From("! x y ; z ; !", "labelled.test"), diagnostics);

        (CstNode? root, _) = WorkbenchParser.Parse(labelled, tokens, diagnostics);

        Assert.NotNull(root);
        WorkbenchDiagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Contains("unexpected 'y'", diagnostic.Message);
    }

    [Fact]
    public void A_recovery_in_the_final_tree_is_still_reported()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d()\nscene a\n    Bob \"no colon\"\n    Bob: \"fine\"\nend\n");

        WorkbenchDiagnostic diagnostic = Assert.Single(lowered.Diagnostics);
        Assert.Equal(WorkbenchCodes.Syntax, diagnostic.Code);
        Assert.NotNull(lowered.Root);
    }

    [Fact]
    public void A_hole_that_ends_in_a_line_comment_does_not_comment_out_the_glue_after_it()
    {
        LoweredDocument lowered = WorkbenchTestKit.Lower("dialogue d(gold: Int)\nscene a\n    Bob: \"You have {gold + 1 // the next coin\n} coins\"\nend\n");

        Assert.True(lowered.IsClean, string.Join("; ", lowered.Diagnostics));
        Froglet.Syntax.SyntaxTree tree = Froglet.Syntax.SyntaxTree.Parse(SourceText.From(lowered.Froglet!, "generated.flet"));
        Assert.Empty(tree.Diagnostics);
    }

    [Fact]
    public void A_duplicate_names_the_line_of_the_first_definition_when_newlines_are_skipped()
    {
        LanguageDeclaration defs = WorkbenchTestKit.Read("""
            language defs {
                start = File
            }
            tokens {
                skip    ws   = /[ \t\n]+/
                keywords "def"
                token   WORD = /[a-z]+/
            }
            rules {
                File = items:Item* EOF
                       @scope(file)
                Item = "def" name:WORD
                       @define(thing, name, unique)
            }
            """);

        LoweredDocument lowered = WorkbenchEngine.Lower(defs, SourceText.From("\n\ndef a\ndef a\n", "defs.test"));

        Assert.Contains(lowered.Diagnostics, diagnostic => diagnostic.Message.Contains("is already defined (line 3)"));
    }

    [Fact]
    public void Two_holes_side_by_side_map_to_their_own_generated_text()
    {
        // The end of the first is the start of the second: the second is the one that starts there.
        SourceText source = SourceText.From("abcdef", "two.test");
        FletSourceMap map = new("two.flet", source, [
            new FletSourceMapSegment(new TextSpan(0, 3), new TextSpan(0, 3), Verbatim: true),
            new FletSourceMapSegment(new TextSpan(3, 7), new TextSpan(0, 6), Verbatim: false),
            new FletSourceMapSegment(new TextSpan(10, 3), new TextSpan(3, 3), Verbatim: true),
        ]);

        Assert.True(map.TryMapToGenerated(3, out int second));
        Assert.Equal(10, second);
        Assert.True(map.TryMapToGenerated(1, out int inFirst));
        Assert.Equal(1, inFirst);
        Assert.True(map.TryMapToGenerated(6, out int afterSecond));
        Assert.Equal(13, afterSecond);
        Assert.Equal(new TextSpan(10, 3), map.VerbatimAt(4)!.Value.Generated);
    }

    [Theory]
    [InlineData("C:x.fgram")]
    [InlineData("a.txt:b.fgram")]
    [InlineData("../up.fgram")]
    [InlineData("sub\\x.fgram")]
    [InlineData("x.fgram.txt")]
    public void A_grammar_name_that_is_not_a_plain_file_name_is_not_a_language(string grammar)
    {
        Assert.Null(ReadManifest($$"""
            { "schemaVersion": 1, "id": "plain", "kind": "language", "displayName": "Plain",
              "match": { "extensions": [".pln"] }, "analyzer": "workbench", "workbench": { "grammar": {{System.Text.Json.JsonSerializer.Serialize(grammar)}} } }
            """));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("Upper")]
    [InlineData("with space")]
    public void An_id_the_registry_would_refuse_is_not_a_language(string id)
    {
        Assert.Null(ReadManifest($$"""
            { "schemaVersion": 1, "id": {{System.Text.Json.JsonSerializer.Serialize(id)}}, "kind": "language", "displayName": "Bad",
              "match": { "extensions": [".bad"] }, "analyzer": "workbench", "workbench": { "grammar": "bad.fgram" } }
            """));
    }

    [Fact]
    public void A_manifest_past_its_size_cap_is_not_read()
    {
        string padding = new(' ', WorkbenchCatalog.MaximumManifestBytes);
        Assert.Null(ReadManifest($$"""
            { "schemaVersion": 1, "id": "big", "kind": "language", "displayName": "Big",{{padding}}
              "match": { "extensions": [".big"] }, "analyzer": "workbench", "workbench": { "grammar": "big.fgram" } }
            """));
    }

    [Fact]
    public void An_extension_that_is_not_one_is_dropped()
    {
        WorkbenchLanguageEntry? entry = ReadManifest("""
            { "schemaVersion": 1, "id": "ext", "kind": "language", "displayName": "Ext",
              "match": { "extensions": [".ok", "no-dot", ".a/b", ""] }, "analyzer": "workbench", "workbench": { "grammar": "ext.fgram" } }
            """);

        Assert.Equal([".ok"], entry!.Extensions);
    }

    private static WorkbenchLanguageEntry? ReadManifest(string json)
    {
        string folder = Path.Combine(Path.GetTempPath(), "froglet-workbench-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string manifest = Path.Combine(folder, "language.json");
        File.WriteAllText(manifest, json);
        return WorkbenchCatalog.ReadEntry(manifest);
    }
}
