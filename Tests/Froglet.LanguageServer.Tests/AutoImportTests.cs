using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.Diagnostics;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Cross-file auto-import completion, exported enum/record/type indexing, unimported module filtering, and
/// receiver-typed member completion.
/// </summary>
public sealed class AutoImportTests : IDisposable
{
    private readonly string _workspace = TempPaths.CreateDirectory("froglet-lsp-autoimport-");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<(LspTestClient Client, string MainUri, JsonElement[] Diagnostics)> SetupAsync(
        string greetingSource,
        string mainSource)
    {
        string greetingPath = Path.Combine(_workspace, "greeting.flet");
        string mainPath = Path.Combine(_workspace, "main.flet");
        File.WriteAllText(greetingPath, greetingSource);
        File.WriteAllText(mainPath, mainSource);

        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string mainUri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = mainUri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = mainSource,
            },
        });

        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), mainUri));
        return (client, mainUri, published.GetProperty("diagnostics").EnumerateArray().ToArray());
    }

    private static (int Line, int Character) PositionOf(string text, int offset)
    {
        string before = text[..offset];
        return (before.Count(c => c == '\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    private static async Task<JsonElement[]> CompleteAtAsync(LspTestClient client, string uri, string text, string marker)
    {
        int offset = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Marker '{marker}' not found.");
        (int line, int character) = PositionOf(text, offset);

        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
        });
        JsonElement items = completion.ValueKind == JsonValueKind.Array
            ? completion
            : completion.GetProperty("items");
        return [.. items.EnumerateArray().Select(item => item.Clone())];
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Completion_offers_exported_functions_and_types_with_auto_import_edits(string newline)
    {
        const string greeting = """
            export fun greet(name: String): String {
                return "Hello, ${name}!";
            }

            export enum GreetingKey {
                WORLD,
                FROG
            }

            export record UserCard {
                title: String
            }

            export class Greeter {
                var prefix: String
            }

            export struct Point2D {
                var x: Float
            }

            export interface Printable {
                fun show(): String;
            }

            fun privateHelper(): Int {
                return 1;
            }
            """;

        string mainWithMarker = """
            // entry
            Map<|GreetingKey, String> greetings = {};
            var msg = |greet("world");
            """.ReplaceLineEndings(newline);
        string main = mainWithMarker.Replace("|", "", StringComparison.Ordinal);

        (LspTestClient client, string mainUri, _) = await SetupAsync(greeting, main);
        await using LspTestClient owned = client;

        // Type position: Map<GreetingKey, String>
        int typeOffset = mainWithMarker.IndexOf("|GreetingKey", StringComparison.Ordinal);
        (int typeLine, int typeChar) = PositionOf(main, typeOffset);
        JsonElement typeCompletion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = mainUri },
            ["position"] = new JsonObject { ["line"] = typeLine, ["character"] = typeChar },
        });
        JsonElement[] typeItems = (typeCompletion.ValueKind == JsonValueKind.Array
            ? typeCompletion
            : typeCompletion.GetProperty("items")).EnumerateArray().ToArray();

        string[] typeLabels = typeItems.Select(item => item.GetProperty("label").GetString()!).ToArray();
        Assert.Contains("GreetingKey", typeLabels);
        Assert.Contains("UserCard", typeLabels);
        Assert.Contains("Greeter", typeLabels);
        Assert.Contains("Point2D", typeLabels);
        Assert.Contains("Printable", typeLabels);
        Assert.DoesNotContain("greet", typeLabels);
        Assert.DoesNotContain("privateHelper", typeLabels);
        Assert.DoesNotContain(typeLabels, label => label.StartsWith("$CSS", StringComparison.Ordinal));

        JsonElement enumItem = typeItems.First(item => item.GetProperty("label").GetString() == "GreetingKey");
        Assert.Equal("greeting", enumItem.GetProperty("labelDetails").GetProperty("description").GetString());
        JsonElement enumEdit = Assert.Single(enumItem.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal("import greeting.{GreetingKey};" + newline + newline, enumEdit.GetProperty("newText").GetString());

        // Expression position: greet("world")
        int exprOffset = main.IndexOf("greet(", StringComparison.Ordinal);
        (int exprLine, int exprChar) = PositionOf(main, exprOffset);
        JsonElement exprCompletion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = mainUri },
            ["position"] = new JsonObject { ["line"] = exprLine, ["character"] = exprChar },
        });
        JsonElement[] exprItems = (exprCompletion.ValueKind == JsonValueKind.Array
            ? exprCompletion
            : exprCompletion.GetProperty("items")).EnumerateArray().ToArray();

        string[] exprLabels = exprItems.Select(item => item.GetProperty("label").GetString()!).ToArray();
        Assert.Contains("greet", exprLabels);
        Assert.Contains("GreetingKey", exprLabels);
        Assert.DoesNotContain("privateHelper", exprLabels);
        Assert.DoesNotContain(exprLabels, label => label.StartsWith("$CSS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Auto_import_merges_into_existing_grouped_import_from_same_module()
    {
        const string greeting = """
            export fun greet(name: String): String {
                return name;
            }

            export enum GreetingKey {
                WORLD,
                FROG
            }
            """;

        const string main = """
            import greeting.{greet};

            Map<GreetingKey, String> greetings = {};
            """;

        (LspTestClient client, string mainUri, _) = await SetupAsync(greeting, main);
        await using LspTestClient owned = client;

        JsonElement[] items = await CompleteAtAsync(client, mainUri, main, "GreetingKey");
        JsonElement enumItem = items.First(item => item.GetProperty("label").GetString() == "GreetingKey");
        JsonElement edit = Assert.Single(enumItem.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal(", GreetingKey", edit.GetProperty("newText").GetString());
        Assert.Equal(0, edit.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task Auto_import_preserves_a_trailing_comma_in_a_grouped_import()
    {
        const string greeting = "export fun greet(): String { return \"hello\"; }\nexport enum GreetingKey { WORLD }";
        const string main = "import greeting.{greet,};\nGreetingKey key = GreetingKey.WORLD;";

        (LspTestClient client, string mainUri, _) = await SetupAsync(greeting, main);
        await using LspTestClient owned = client;

        JsonElement[] items = await CompleteAtAsync(client, mainUri, main, "GreetingKey key");
        JsonElement item = items.First(candidate => candidate.GetProperty("label").GetString() == "GreetingKey");
        JsonElement edit = Assert.Single(item.GetProperty("additionalTextEdits").EnumerateArray());
        Assert.Equal(" GreetingKey", edit.GetProperty("newText").GetString());
        Assert.Equal(main.IndexOf(',', StringComparison.Ordinal) + 1,
            edit.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Completion_offers_distinct_imports_for_matching_names()
    {
        File.WriteAllText(Path.Combine(_workspace, "other.flet"), "export fun greet(): String { return \"other\"; }");
        const string main = "var message = greet();";
        (LspTestClient client, string mainUri, _) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }", main);
        await using LspTestClient owned = client;

        JsonElement[] items = await CompleteAtAsync(client, mainUri, main, "greet");
        string[] modules = items
            .Where(item => item.GetProperty("label").GetString() == "greet" &&
                           item.TryGetProperty("labelDetails", out _))
            .Select(item => item.GetProperty("labelDetails").GetProperty("description").GetString()!)
            .OrderBy(module => module, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["greeting", "other"], modules);
    }

    [Fact]
    public async Task Completion_does_not_offer_entry_only_exported_variables()
    {
        const string main = "var result = value;";
        (LspTestClient client, string mainUri, _) = await SetupAsync(
            "export var value: Int = 1;\nexport const limit: Int = 5;", main);
        await using LspTestClient owned = client;

        JsonElement[] items = await CompleteAtAsync(client, mainUri, main, "value");
        Assert.DoesNotContain(items, item => item.GetProperty("label").GetString() == "value");
        Assert.Contains(items, item => item.GetProperty("label").GetString() == "limit" &&
                                       item.TryGetProperty("additionalTextEdits", out _));
    }

    [Fact]
    public async Task Quick_fixes_offer_auto_import_for_undefined_function_enum_and_type()
    {
        const string greeting = """
            export fun greet(name: String): String {
                return name;
            }

            export enum GreetingKey {
                WORLD,
                FROG
            }
            """;

        const string main = """
            Map<GreetingKey, String> greetings = {};
            greetings[GreetingKey.WORLD] = greet("world");
            """;

        (LspTestClient client, string mainUri, JsonElement[] diagnostics) = await SetupAsync(greeting, main);
        await using LspTestClient owned = client;

        Assert.Contains(diagnostics, d => d.GetProperty("code").GetString() == "FLET1214");
        Assert.Contains(diagnostics, d => d.GetProperty("code").GetString() == "FLET1202");
        Assert.Contains(diagnostics, d => d.GetProperty("code").GetString() == "FLET1204");

        JsonElement response = await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = mainUri },
            ["range"] = diagnostics[0].GetProperty("range").GetRawText() is string raw
                ? JsonNode.Parse(raw)!
                : new JsonObject(),
            ["context"] = new JsonObject
            {
                ["diagnostics"] = JsonNode.Parse(JsonSerializer.Serialize(diagnostics))!,
            },
        });

        string[] titles = response.EnumerateArray()
            .Select(action => action.GetProperty("title").GetString()!)
            .ToArray();
        Assert.Contains("Import 'greeting.GreetingKey'", titles);
        Assert.Contains("Import 'greeting.greet'", titles);
    }

    [Fact]
    public async Task Unused_grouped_import_names_are_warned_and_dimmed_but_type_uses_are_retained()
    {
        const string greeting = """
            export fun greet(): String { return "hello"; }
            export enum GreetingKey { WORLD }
            """;
        const string main = """
            import greeting.{greet, GreetingKey};
            // greet is mentioned only in a comment and a string.
            print("greet");
            GreetingKey key = GreetingKey.WORLD;
            """;
        (LspTestClient client, _, JsonElement[] diagnostics) = await SetupAsync(greeting, main);
        await using LspTestClient owned = client;

        JsonElement unused = Assert.Single(diagnostics, diagnostic =>
            diagnostic.GetProperty("code").GetString() == "FROG2201");
        Assert.Contains("greeting.greet", unused.GetProperty("message").GetString());
        Assert.Equal(2, unused.GetProperty("severity").GetInt32());
        Assert.Equal(1, Assert.Single(unused.GetProperty("tags").EnumerateArray()).GetInt32());
        Assert.Equal(main.IndexOf("greet,", StringComparison.Ordinal),
            unused.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Theory]
    [InlineData("import greeting.greet;\nprint(\"${greet()}\");")]
    [InlineData("import greeting.*;")]
    public async Task Imports_used_in_string_interpolation_and_wildcard_imports_are_not_flagged(string main)
    {
        (LspTestClient client, _, JsonElement[] diagnostics) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }", main);
        await using LspTestClient owned = client;
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetProperty("code").GetString() == "FROG2201");
    }

    [Fact]
    public async Task Nullable_loop_fixes_and_unused_import_removal_produce_valid_source()
    {
        const string main = """
            import greeting.{greet, GreetingKey};
            Map<GreetingKey, String>? greetings = null;
            for (key in greetings) {
                print(greetings[key]);
            }
            """;
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }\nexport enum GreetingKey { WORLD }", main);
        await using LspTestClient owned = client;

        JsonElement[] loopFixes = await RequestFixesAsync(client, uri, diagnostics, "FLET1219");
        Assert.Equal(3, loopFixes.Length);
        Assert.Contains(loopFixes, fix => fix.GetProperty("title").GetString()!.StartsWith("Skip", StringComparison.Ordinal));
        Assert.Contains(loopFixes, fix => fix.GetProperty("title").GetString()!.StartsWith("Throw", StringComparison.Ordinal));
        foreach (JsonElement fix in loopFixes)
        {
            string updated = ApplyFix(main, uri, fix);
            string filePath = Path.Combine(_workspace, "main.flet");
            TextDocumentState document = new(uri, filePath, "froglet", 2, updated, PositionEncoding.Utf16);
            var result = new FrogletAnalyzer().Analyze(document, CancellationToken.None);
            Assert.DoesNotContain(result.DiagnosticsByFile[filePath], diagnostic =>
                diagnostic.Severity == FletDiagnosticSeverity.Error);
        }

        JsonElement[] importFixes = await RequestFixesAsync(client, uri, diagnostics, "FROG2201");
        string withoutUnused = ApplyFix(main, uri, Assert.Single(importFixes));
        Assert.Contains("import greeting.{ GreetingKey};", withoutUnused);
        Assert.DoesNotContain("greet,", withoutUnused);

        JsonElement[] accessFixes = await RequestFixesAsync(client, uri, diagnostics, "FLET1245");
        Assert.Equal(2, accessFixes.Length);
        Assert.Contains(accessFixes, fix => fix.GetProperty("title").GetString() == "Use optional indexing '?['");
        Assert.Contains(accessFixes, fix => fix.GetProperty("title").GetString()!.StartsWith("Guard with", StringComparison.Ordinal));
        foreach (JsonElement fix in accessFixes)
        {
            string fixedSource = ApplyFix(main, uri, fix);
            string fixedPath = Path.Combine(_workspace, "main.flet");
            TextDocumentState fixedDocument = new(uri, fixedPath, "froglet", 2, fixedSource, PositionEncoding.Utf16);
            var fixedResult = new FrogletAnalyzer().Analyze(fixedDocument, CancellationToken.None);
            Assert.DoesNotContain(fixedResult.DiagnosticsByFile[fixedPath], diagnostic =>
                diagnostic.Code is "FLET1245" or "FROG2103");
        }
    }

    private static async Task<JsonElement[]> RequestFixesAsync(
        LspTestClient client, string uri, JsonElement[] diagnostics, string code)
    {
        JsonElement diagnostic = Assert.Single(diagnostics, entry => entry.GetProperty("code").GetString() == code);
        JsonElement response = await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = JsonNode.Parse(diagnostic.GetProperty("range").GetRawText()),
            ["context"] = new JsonObject
            {
                ["diagnostics"] = new JsonArray(JsonNode.Parse(diagnostic.GetRawText())),
            },
        });
        return response.EnumerateArray().Select(action => action.Clone()).ToArray();
    }

    [Fact]
    public async Task Flint_rules_match_compiler_errors_and_filter_incompatible_null_fixes()
    {
        File.WriteAllText(Path.Combine(_workspace, "rules.json"), """
            {"schemaVersion":1,"id":"test.flint","version":"0.1.0","features":[{
              "name":"test.strict","validationRules":["unused-imports"],
              "forbiddenSyntax":["nullable-loop","throw"]}]}
            """);
        File.WriteAllText(Path.Combine(_workspace, "project.pad"),
            "project test {\ninclude std\nextensions = [\"rules.json\"]\nfeatures { test.strict = [declarative] }\n}");
        const string source = """
            import greeting.{greet};
            var greetings: List<String>? = null;
            for (item in greetings) { print(item); }
            """;
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }", source);
        await using LspTestClient owned = client;
        JsonElement unused = Assert.Single(diagnostics, diagnostic => diagnostic.GetProperty("code").GetString() == "FROG2201");
        Assert.Equal(1, unused.GetProperty("severity").GetInt32());
        string filePath = Path.Combine(_workspace, "main.flet");
        TextDocumentState document = new(uri, filePath, "froglet", 1, source, PositionEncoding.Utf16);
        AnalysisResult analysis = new FrogletAnalyzer().Analyze(document, CancellationToken.None);
        Assert.Single(analysis.DiagnosticsByFile[filePath], diagnostic => diagnostic.Code == "FROG2201" &&
            diagnostic.Severity == FletDiagnosticSeverity.Error);
        JsonElement[] fixes = await RequestFixesAsync(client, uri, diagnostics, "FLET1219");
        JsonElement guard = Assert.Single(fixes);
        Assert.StartsWith("Guard", guard.GetProperty("title").GetString()!);
        string updated = ApplyFix(source, uri, guard);
        analysis = new FrogletAnalyzer().Analyze(document.WithContent(updated, 2), CancellationToken.None);
        Assert.DoesNotContain(analysis.DiagnosticsByFile[filePath], diagnostic =>
            diagnostic.Code is "FLET1219" or "FLINT1005" or "FROG2103");
        JsonElement remove = Assert.Single(await RequestFixesAsync(client, uri, diagnostics, "FROG2201"));
        analysis = new FrogletAnalyzer().Analyze(document.WithContent(ApplyFix(source, uri, remove), 2), CancellationToken.None);
        Assert.DoesNotContain(analysis.DiagnosticsByFile[filePath], diagnostic => diagnostic.Code == "FROG2201");
    }

    [Theory]
    [InlineData("var inc = fun(x: Int) => x + 1;", "var inc = fun(x: Int) -> x + 1;")]
    [InlineData("var twice = x => x * 2;", "var twice = x -> x * 2;")]
    [InlineData("var make = fun() => {\"a\": 1};", "var make = fun() -> ({\"a\": 1});")]
    public async Task Flint_fat_arrow_fix_writes_the_thin_arrow_and_reanalyzes_cleanly(string source, string expected)
    {
        File.WriteAllText(Path.Combine(_workspace, "rules.json"), """
            {"schemaVersion":1,"id":"test.flint","version":"0.1.0","features":[{
              "name":"test.strict","validationRules":[],"forbiddenSyntax":["fat-arrow-lambda"]}]}
            """);
        File.WriteAllText(Path.Combine(_workspace, "project.pad"),
            "project test {\ninclude std\nextensions = [\"rules.json\"]\nfeatures { test.strict = [declarative] }\n}");
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }", source);
        await using LspTestClient owned = client;
        string updated = ApplyFix(source, uri, Assert.Single(await RequestFixesAsync(client, uri, diagnostics, "FLINT1005")));
        Assert.Equal(expected, updated);
        string filePath = Path.Combine(_workspace, "main.flet");
        var result = new FrogletAnalyzer().Analyze(
            new TextDocumentState(uri, filePath, "froglet", 2, updated, PositionEncoding.Utf16), CancellationToken.None);
        Assert.DoesNotContain(result.DiagnosticsByFile[filePath], diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("Int value = 1;", "var value: Int = 1;")]
    [InlineData("const Int value = 1;", "const value: Int = 1;")]
    [InlineData("var Int value = 1;", "var value: Int = 1;")]
    public async Task Flint_declaration_fix_preserves_mutability_and_reanalyzes_cleanly(string source, string expected)
    {
        File.WriteAllText(Path.Combine(_workspace, "rules.json"), """
            {"schemaVersion":1,"id":"test.flint","version":"0.1.0","features":[{
              "name":"test.strict","validationRules":["explicit-mutability"],
              "forbiddenSyntax":["type-first-declaration"]}]}
            """);
        File.WriteAllText(Path.Combine(_workspace, "project.pad"),
            "project test {\ninclude std\nextensions = [\"rules.json\"]\nfeatures { test.strict = [declarative] }\n}");
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await SetupAsync(
            "export fun greet(): String { return \"hello\"; }", source);
        await using LspTestClient owned = client;
        string updated = ApplyFix(source, uri, Assert.Single(await RequestFixesAsync(client, uri, diagnostics, "FLINT1005")));
        Assert.Equal(expected, updated);
        string filePath = Path.Combine(_workspace, "main.flet");
        var result = new FrogletAnalyzer().Analyze(
            new TextDocumentState(uri, filePath, "froglet", 2, updated, PositionEncoding.Utf16), CancellationToken.None);
        Assert.DoesNotContain(result.DiagnosticsByFile[filePath], diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
    }

    private static string ApplyFix(string source, string uri, JsonElement action)
    {
        JsonElement edit = Assert.Single(action.GetProperty("edit").GetProperty("changes").GetProperty(uri).EnumerateArray());
        int Offset(JsonElement position)
        {
            int offset = 0;
            for (int line = 0; line < position.GetProperty("line").GetInt32(); line++)
                offset = source.IndexOf('\n', offset) + 1;
            return offset + position.GetProperty("character").GetInt32();
        }
        int start = Offset(edit.GetProperty("range").GetProperty("start"));
        int end = Offset(edit.GetProperty("range").GetProperty("end"));
        return source[..start] + edit.GetProperty("newText").GetString() + source[end..];
    }

    [Fact]
    public async Task Member_completion_filters_by_receiver_type_and_omits_unimported_dom()
    {
        const string greeting = """
            export enum GreetingKey {
                WORLD,
                FROG
            }
            """;

        const string mainWithCarets = """
            import greeting.{GreetingKey};

            Map<GreetingKey, String>? greetings = null;
            var a = greetings?.g;
            var b = GreetingKey.W;
            """;

        (LspTestClient client, string mainUri, _) = await SetupAsync(greeting, mainWithCarets);
        await using LspTestClient owned = client;

        JsonElement[] mapMembers = await CompleteAtAsync(client, mainUri, mainWithCarets, "g;");
        string[] mapLabels = mapMembers.Select(item => item.GetProperty("label").GetString()!).ToArray();
        Assert.Contains("get", mapLabels);
        Assert.Contains("containsKey", mapLabels);
        Assert.Contains("length", mapLabels);
        Assert.DoesNotContain("activeElement", mapLabels);
        Assert.DoesNotContain("addEventListener", mapLabels);

        JsonElement[] enumMembers = await CompleteAtAsync(client, mainUri, mainWithCarets, "W;");
        string[] enumLabels = enumMembers.Select(item => item.GetProperty("label").GetString()!).ToArray();
        Assert.Equal(["FROG", "WORLD"], enumLabels);
    }
}
