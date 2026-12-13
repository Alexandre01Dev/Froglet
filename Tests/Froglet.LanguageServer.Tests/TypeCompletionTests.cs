using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>Built-in and declared type names in completion, and the positions that ask for them.</summary>
public sealed class TypeCompletionTests : IDisposable
{
    // The protocol's CompletionItemKind values the editor turns into icons.
    private const int ClassKind = 7;
    private const int InterfaceKind = 8;
    private const int EnumKind = 13;
    private const int KeywordKind = 14;
    private const int StructKind = 22;

    /// <summary>The file's own types, declared before every test source so each position can offer them.</summary>
    private const string Declarations = """
        record Point {
            x: Float
            y: Float
        }

        enum Color {
            Red
            Green
        }

        class Frog {
            var name
        }

        """;

    private readonly string _workspace = TempPaths.CreateDirectory("froglet-lsp-types-");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // Nothing useful to do about it in a test teardown.
        }
    }

    /// <summary>
    /// Completes at the <c>|</c> in <paramref name="source"/>, which is removed before the file is opened.
    /// </summary>
    private async Task<JsonElement[]> CompleteAsync(string source)
    {
        int caret = source.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0, "the source has no caret marker");
        string text = source.Remove(caret, 1);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "types.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = text,
            },
        });

        string before = text[..caret];
        int line = before.Count(character => character == '\n');
        int character = caret - (before.LastIndexOf('\n') + 1);

        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
        });

        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        return [.. items.EnumerateArray().Select(item => item.Clone())];
    }

    [Theory]
    [InlineData("include |", "std.ui", 8, 8)]
    [InlineData("include st|d.ui;", "std.ui", 8, 14)]
    [InlineData("include std.|", "ui", 12, 12)]
    [InlineData("  include std.j|son as data;", "json", 14, 18)]
    public async Task IncludePathOnlyOffersModulesAndReplacesTheSuffix(string source, string label, int start, int end)
    {
        var items = await CompleteAsync(source);
        Assert.All(items, item => Assert.Equal(9, item.GetProperty("kind").GetInt32()));
        var edit = Item(items, label).GetProperty("textEdit");
        Assert.Equal(label, edit.GetProperty("newText").GetString());
        var range = edit.GetProperty("range");
        Assert.Equal(start, range.GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal(end, range.GetProperty("end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task IncludeAlsoOffersNamedDatasets()
    {
        File.WriteAllText(Path.Combine(_workspace, "project.pad"), """
            project data {
                include std
                languages { csv = "interop.csv" }
                datasets { stock = "items.csv" }
            }
            """);
        File.WriteAllText(Path.Combine(_workspace, "items.csv"), "id,name\n1,Potion\n");
        var items = await CompleteAsync("include sto|");
        Assert.Contains("stock", Labels(items));
        Assert.DoesNotContain("store", Labels(items));
    }

    private static string[] Labels(JsonElement[] items) =>
        [.. items.Select(item => item.GetProperty("label").GetString()!)];

    private static JsonElement Item(JsonElement[] items, string label) =>
        items.Single(item => item.GetProperty("label").GetString() == label);

    private static int KindOf(JsonElement[] items, string label) => Item(items, label).GetProperty("kind").GetInt32();

    private static string? SortTextOf(JsonElement[] items, string label) =>
        Item(items, label).TryGetProperty("sortText", out JsonElement sortText) ? sortText.GetString() : null;

    private static string DocumentationOf(JsonElement[] items, string label) =>
        Item(items, label).GetProperty("documentation").GetProperty("value").GetString()!;

    /// <summary>What a type position offers, and what it does not.</summary>
    private static void AssertTypesOnly(JsonElement[] items)
    {
        string[] labels = Labels(items);

        // One row per type: the host's own `String` (where its members hang) must not show up a second time.
        Assert.Empty(labels.GroupBy(label => label).Where(group => group.Count() > 1).Select(group => group.Key));

        Assert.Contains("Float", labels);
        Assert.Contains("Int", labels);
        Assert.Contains("Number", labels);
        Assert.Contains("String", labels);
        Assert.Contains("Point", labels);
        Assert.Contains("Color", labels);
        Assert.Contains("Frog", labels);

        // No statements, no values.
        Assert.DoesNotContain("while", labels);
        Assert.DoesNotContain("return", labels);
        Assert.DoesNotContain("print", labels);
        Assert.DoesNotContain("local", labels);
    }

    [Fact]
    public async Task A_parameter_annotation_offers_types_with_type_icons()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun jump(ref height: Fl|) {
                var local = height
            }
            """);

        AssertTypesOnly(items);
        Assert.Contains("Float32", Labels(items));
        Assert.Contains("Float64", Labels(items));

        Assert.Equal(StructKind, KindOf(items, "Float"));
        Assert.Equal(StructKind, KindOf(items, "Point"));
        Assert.Equal(EnumKind, KindOf(items, "Color"));
        Assert.Equal(ClassKind, KindOf(items, "Frog"));
        Assert.Equal(EnumKind, KindOf(items, "Result"));
        Assert.Equal(InterfaceKind, KindOf(items, "Disposable"));

        // The one fact a `ref` parameter makes worth knowing about Number.
        Assert.Contains("ref", DocumentationOf(items, "Number"));
    }

    [Fact]
    public async Task An_empty_annotation_offers_types_before_anything_is_typed()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                var speed: |
            }
            """);

        AssertTypesOnly(items);
    }

    [Fact]
    public async Task A_return_type_offers_types()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun délai(): Du| {
                var local = 1
                return 1s
            }
            """);

        AssertTypesOnly(items);
        Assert.Contains("Duration", Labels(items));
    }

    [Fact]
    public async Task Field_and_record_field_annotations_offer_types()
    {
        JsonElement[] field = await CompleteAsync(Declarations + """
            class Têtard {
                var size: Le|
            }
            """);
        AssertTypesOnly(field);
        Assert.Contains("Length", Labels(field));

        JsonElement[] recordField = await CompleteAsync(Declarations + """
            record Pond {
                depth: In|
            }
            """);
        AssertTypesOnly(recordField);
        Assert.Contains("Int", Labels(recordField));
    }

    [Fact]
    public async Task A_type_annotation_offers_nullable_forms_after_the_bare_ones()
    {
        JsonElement[] items = await CompleteAsync(Declarations + "var name: Str|\n");

        string[] labels = Labels(items);
        Assert.Contains("String?", labels);
        Assert.Contains("Int?", labels);
        // FLET1235: these have no valid nullable form, so none is offered.
        Assert.DoesNotContain("Void?", labels);
        Assert.DoesNotContain("Null?", labels);
        Assert.DoesNotContain("Optional?", labels);

        Assert.True(
            string.CompareOrdinal(SortTextOf(items, "String"), SortTextOf(items, "String?")) < 0,
            "the bare form must sort before its nullable form");
        // And the nullable forms keep the bare order: `Float?` before `Float32?`, although `?` sorts after digits.
        Assert.True(
            string.CompareOrdinal(SortTextOf(items, "Float?"), SortTextOf(items, "Float32?")) < 0,
            "Float? must sort before Float32?");
    }

    [Fact]
    public async Task A_generic_argument_offers_types()
    {
        AssertTypesOnly(await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                var scores: List<|>
            }
            """));

        AssertTypesOnly(await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                var table: Map<String, |>
            }
            """));

        AssertTypesOnly(await CompleteAsync(Declarations + """
            fun f(): Result<Int, Str|> {
                var local = 1
            }
            """));
    }

    [Fact]
    public async Task A_generic_argument_of_a_type_first_declaration_offers_types()
    {
        // Mid-line, `Map<String, Fl` is still a comparison to the parser: the declaration is not complete yet.
        AssertTypesOnly(await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                Map<String, Fl|
            }
            """));
    }

    [Fact]
    public async Task A_statement_start_offers_types_alongside_keywords_and_locals()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                Fl|
            }
            """);

        string[] labels = Labels(items);
        // `Float x = …` begins with a type…
        Assert.Contains("Float", labels);
        Assert.Contains("Int8", labels);
        Assert.Equal(StructKind, KindOf(items, "Float"));
        // …and every other statement with a keyword or a name.
        Assert.Contains("while", labels);
        Assert.Contains("var", labels);
        Assert.Contains("local", labels);
        Assert.Contains("print", labels);
        // Nullable forms stay in annotations, where they are a choice; here they would double the list.
        Assert.DoesNotContain("Float?", labels);
        Assert.Single(labels, label => label == "String");
    }

    [Fact]
    public async Task A_member_modifier_is_followed_by_types()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            class Têtard {
                private Fl|
            }
            """);

        Assert.Contains("Float", Labels(items));
    }

    [Fact]
    public async Task An_expression_does_not_offer_bare_types()
    {
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun f() {
                var local = 1
                var copy = |
            }
            """);

        string[] labels = Labels(items);
        Assert.Contains("local", labels);
        Assert.Contains("print", labels);
        // A conversion function may one day share the name; the built-in *type* entry is what must be absent.
        Assert.DoesNotContain(items, item =>
            item.GetProperty("label").GetString() == "Int8" && item.GetProperty("kind").GetInt32() == StructKind);
    }

    [Fact]
    public async Task A_named_argument_is_not_a_type_annotation()
    {
        // Same colon as `size: Int`, but a value follows it.
        JsonElement[] items = await CompleteAsync(Declarations + """
            fun grow(size) {
                return size
            }
            var local = 1
            grow(size: |)
            """);

        string[] labels = Labels(items);
        Assert.Contains("local", labels);
        Assert.Contains("true", labels);
    }

    [Fact]
    public async Task After_a_dot_completion_still_offers_members_only()
    {
        JsonElement[] items = await CompleteAsync("var g = 1\nprint(g.|");

        string[] labels = Labels(items);
        Assert.NotEmpty(labels);
        Assert.DoesNotContain("Float", labels);
        Assert.DoesNotContain("Int8", labels);
        Assert.DoesNotContain("class", labels);
        Assert.DoesNotContain(items, item => item.GetProperty("kind").GetInt32() is StructKind or KeywordKind);
    }

    [Fact]
    public void Every_type_the_compiler_accepts_is_offered_and_described()
    {
        string[] offered = [.. FrogletBuiltInTypes.Entries.Select(entry => entry.Label)];

        foreach (string name in FletTypeFacts.BuiltInTypeNames)
        {
            Assert.Contains(name, offered);
            Assert.True(FrogletBuiltInTypes.IsDescribed(name), $"'{name}' has no gloss in FrogletBuiltInTypes");
        }

        // And nothing described that the compiler no longer accepts.
        foreach (string name in FrogletBuiltInTypes.HandDescribedNames)
            Assert.Contains(name, FletTypeFacts.BuiltInTypeNames);

        Assert.Equal(offered.Length, offered.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Numeric_glosses_come_from_the_numeric_table()
    {
        CompletionEntry int8 = FrogletBuiltInTypes.Entries.Single(entry => entry.Label == "Int8");
        Assert.StartsWith("An 8-bit signed integer", int8.Documentation);
        Assert.StartsWith("A 16-bit", FrogletBuiltInTypes.Entries.Single(entry => entry.Label == "Int16").Documentation);
        Assert.Contains("-128", int8.Documentation);
        Assert.Contains("127", int8.Documentation);

        // An alias says what it is an alias of.
        CompletionEntry @byte = FrogletBuiltInTypes.Entries.Single(entry => entry.Label == "Byte");
        Assert.Contains("UInt8", @byte.Documentation);
        CompletionEntry @int = FrogletBuiltInTypes.Entries.Single(entry => entry.Label == "Int");
        Assert.Contains("Int64", @int.Documentation);
    }

    [Fact]
    public void Classification_names_each_position()
    {
        static CompletionPosition At(string source)
        {
            int caret = source.IndexOf('|', StringComparison.Ordinal);
            return CompletionContext.Classify(SyntaxTree.Parse(source.Remove(caret, 1)), caret);
        }

        Assert.Equal(CompletionPosition.Type, At("fun f(x: |) {}"));
        Assert.Equal(CompletionPosition.Type, At("fun f(x: Int, y: Fl|) {}"));
        Assert.Equal(CompletionPosition.Type, At("var cb: fun(Int, |): Bool"));
        Assert.Equal(CompletionPosition.Type, At("var cb: fun(Int): Bo|"));
        Assert.Equal(CompletionPosition.Type, At("class A extends Ba| {}"));
        Assert.Equal(CompletionPosition.StatementStart, At("|"));
        Assert.Equal(CompletionPosition.StatementStart, At("var a = 1\nFl|"));
        Assert.Equal(CompletionPosition.Expression, At("var a = |"));
        Assert.Equal(CompletionPosition.Expression, At("var a = 1\nvar b = a < Ma|"));
        Assert.Equal(CompletionPosition.Member, At("var a = 1\nprint(a.|"));
    }
}
