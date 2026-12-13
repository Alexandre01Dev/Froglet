using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The language workbench in the server (Docs/DESIGN-LANG-WORKBENCH.md): every editor feature of the dialogue language
/// comes from its declaration, Editors/Languages/dialogue/dialogue.fgram, with no code of its own. Names and structure
/// come from the binding; inside a hole (<c>{gold >= 5}</c>) the answers are Froglet's, on the module the file lowers to.
/// </summary>
public sealed class WorkbenchLanguageTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-workbench-").FullName;

    private static readonly string Tavern = File.ReadAllText(
        Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "dialogue", "tavern.dlg")).ReplaceLineEndings("\n");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string source,
        string file = "tavern.dlg", string language = "dialogue")
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, file));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = language,
                ["version"] = 1,
                ["text"] = source,
            },
        });
        return (client, uri);
    }

    /// <summary>The zero-based position <paramref name="delta"/> characters into the first <paramref name="marker"/>.</summary>
    private static (int Line, int Character) At(string source, string marker, int delta = 0)
    {
        int index = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0, marker);
        int offset = index + delta;
        string before = source[..offset];
        return (before.Count(c => c == '\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };

    private static int LineOf(string source, string marker) => At(source, marker).Line;

    [Fact]
    public async Task A_misspelled_choice_target_is_reported_on_each_choice()
    {
        string broken = Tavern.Replace("-> outside\nend", "-> outsde\nend", StringComparison.Ordinal);
        (LspTestClient client, string uri) = await OpenAsync(broken);
        await using LspTestClient _ = client;

        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => string.Equals(p.GetProperty("uri").GetString(), uri, StringComparison.OrdinalIgnoreCase) && p.GetProperty("diagnostics").GetArrayLength() > 0);

        // Both the intro and the bar lead "outside": each misspelled use is reported on its own name, with the fix.
        JsonElement[] diagnostics = published.GetProperty("diagnostics").EnumerateArray().ToArray();
        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("FLW1101", diagnostic.GetProperty("code").GetString());
            Assert.Contains("did you mean 'outside'?", diagnostic.GetProperty("message").GetString());
        });
        JsonElement first = diagnostics.OrderBy(diagnostic => diagnostic.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32()).First();
        Assert.Equal(At(broken, "outsde").Line, first.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(At(broken, "outsde").Character, first.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Semantic_tokens_colour_the_keywords_from_the_grammar_and_the_holes_as_froglet()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;
        string[] legend = client.InitializeResult.GetProperty("capabilities").GetProperty("semanticTokensProvider")
            .GetProperty("legend").GetProperty("tokenTypes").EnumerateArray().Select(type => type.GetString()!).ToArray();

        JsonElement result = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        int[] data = result.GetProperty("data").EnumerateArray().Select(value => value.GetInt32()).ToArray();
        Assert.True(data.Length > 0 && data.Length % 5 == 0);
        Dictionary<(int, int), string> types = [];
        int line = 0;
        int character = 0;
        for (int index = 0; index < data.Length; index += 5)
        {
            line += data[index];
            character = data[index] == 0 ? character + data[index + 1] : data[index + 1];
            types[(line, character)] = legend[data[index + 3]];
        }

        Assert.Equal("keyword", types[At(Tavern, "scene intro")]);
        Assert.Equal("comment", types[At(Tavern, "# The barkeep")]);
        Assert.Equal("string", types[At(Tavern, "\"Order a drink\"")]);
        // The hole {gold >= 5} is Froglet: gold is the module's parameter.
        Assert.Equal("parameter", types[At(Tavern, "gold >= 5")]);
    }

    [Fact]
    public async Task Document_symbols_are_the_dialogue_and_its_scenes_with_their_lines()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;

        JsonElement symbols = await client.RequestAsync("textDocument/documentSymbol", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        string[] names = symbols.EnumerateArray().Select(symbol => symbol.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["tavern", "intro", "bar", "outside"], names);
        JsonElement intro = symbols.EnumerateArray().Single(symbol => symbol.GetProperty("name").GetString() == "intro");
        Assert.Contains(intro.GetProperty("children").EnumerateArray(),
            child => child.GetProperty("name").GetString() == "Barkeep");
    }

    [Fact]
    public async Task Each_scene_folds_from_its_header_to_its_end()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;

        JsonElement ranges = await client.RequestAsync("textDocument/foldingRange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        (int, int)[] folds = ranges.EnumerateArray()
            .Select(range => (range.GetProperty("startLine").GetInt32(), range.GetProperty("endLine").GetInt32())).ToArray();
        Assert.Contains((LineOf(Tavern, "scene intro"), LineOf(Tavern, "scene bar") - 2), folds);
        Assert.Contains((LineOf(Tavern, "scene outside"), LineOf(Tavern, "scene outside") + 2), folds);
    }

    [Fact]
    public async Task Completion_offers_what_the_grammar_accepts_and_froglet_inside_a_hole()
    {
        string source = Tavern.Replace("    choice \"Step outside\" -> outside\n", "    choice \"Step outside\" -> outside\n    \n", StringComparison.Ordinal);
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement atLineStart = await client.RequestAsync("textDocument/completion",
            PositionParams(uri, At(source, "-> outside\n    \n", "-> outside\n    ".Length)));
        string[] words = Labels(atLineStart);
        Assert.Contains("choice", words);
        Assert.Contains("end", words);

        JsonElement afterArrow = await client.RequestAsync("textDocument/completion",
            PositionParams(uri, At(source, "-> bar", "-> ".Length)));
        Assert.Equal(["bar", "intro", "outside"], Labels(afterArrow).Order(StringComparer.Ordinal));

        JsonElement inHole = await client.RequestAsync("textDocument/completion",
            PositionParams(uri, At(source, "{gold >= 5}", "{go".Length)));
        string[] froglet = Labels(inHole);
        Assert.Contains("gold", froglet);
        Assert.Contains("name", froglet);
        Assert.DoesNotContain(froglet, label => label.StartsWith("__", StringComparison.Ordinal));
    }

    private void InstallProject(string name, string grammar)
    {
        string root = Path.Combine(RepositoryLayout.Root, "Examples", "modular", name);
        foreach (string file in new[] { "project.pad", grammar })
            File.Copy(Path.Combine(root, file), Path.Combine(_workspace, file));
    }

    [Fact]
    public async Task DataDocumentsExposeUnsavedColumns()
    {
        InstallProject("data", "items.csv");
        (LspTestClient client, string uri) = await OpenAsync("id,damage\n1,40", "items.csv", "plaintext");
        await using LspTestClient _ = client;
        JsonObject query = new() { ["textDocument"] = new JsonObject { ["uri"] = uri } };
        var symbols = await client.RequestAsync("textDocument/documentSymbol", query);
        Assert.Equal(["id", "damage"], symbols.EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToArray());
    }

    [Fact]
    public async Task CompleteIncludeAliasesAndTheirMembersInExpressions()
    {
        InstallProject("data", "settings.toml");
        File.Copy(Path.Combine(RepositoryLayout.Root, "Examples", "modular", "data", "items.csv"),
            Path.Combine(_workspace, "items.csv"));
        const string source = """
            include stock as items;
            include "settings.toml" as display;
            include std.csv as tableReader;
            print(display.window.width);
            print(dis);
            print(tableReader.parse("id"));
            print(items.all());
            print(display.);
            """;
        (LspTestClient client, string uri) = await OpenAsync(source, "main.flet", "froglet");
        await using LspTestClient _ = client;
        async Task<string[]> Complete(string marker, int delta) => Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, At(source, marker, delta))));

        var inside = await Complete("display.window", 6);
        Assert.Single(inside, label => label == "display");
        Assert.Contains("items", inside);
        Assert.Contains("tableReader", inside);
        Assert.Contains("display", await Complete("dis)", 3));
        Assert.Contains("as", await Complete("as display", 1));
        Assert.Contains("parse", await Complete("tableReader.parse", 12));
        Assert.Contains("all", await Complete("items.all", 6));
        Assert.DoesNotContain("window_width", await Complete("display.window", 8));
        Assert.Contains("window", await Complete("display.)", 8));
    }

    [Theory]
    [InlineData("", "", false, false)]
    [InlineData("include core", "", true, false)]
    [InlineData("", "include core;", true, false)]
    [InlineData("include core", "exclude core;", false, false)]
    [InlineData("", "include studio;", false, true)]
    public async Task EngineCompletionsRequireAnActiveModule(string manifest, string header, bool core, bool studio)
    {
        File.WriteAllText(Path.Combine(_workspace, "project.pad"), $"project data {{\ninclude std\n{manifest}\n}}");
        string source = header + "\nset";
        (LspTestClient client, string uri) = await OpenAsync(source, "main.flet", "froglet");
        await using LspTestClient _ = client;
        var labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, (1, 3))));
        Assert.Equal(core, labels.Contains("setPosition"));
        Assert.Equal(core, labels.Contains("setCameraLook"));
        Assert.Equal(studio, labels.Contains("studio.generate"));
        Assert.Contains("Set", labels);
    }

    [Fact]
    public async Task CompleteTypeDescriptors()
    {
        const string text = "var info = typeOf<List<Int>>();\nprint(info.arguments[0].fields[0].typeName);\nprint(typeByName(\"Int\")?.kind);";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        async Task<string[]> Complete(string marker) => Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, At(text, marker))));
        Assert.Contains("fullName", await Complete("arguments"));
        Assert.Contains("methods", await Complete("fields"));
        Assert.Contains("isReadOnly", await Complete("typeName"));
        Assert.Contains("isNullable", await Complete("kind"));
    }

    [Fact]
    public async Task CompleteAndNavigateNestedData()
    {
        InstallProject("data", "settings.yaml");
        const string text = "include \"settings.yaml\" as movement;\nprint(movement.player.speed);";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        var roots = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "player"))));
        Assert.Contains("player", roots);
        Assert.DoesNotContain("player_speed", roots);
        var fields = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "speed"))));
        Assert.Equal(["speed"], fields);
        var result = await client.RequestAsync("textDocument/definition", PositionParams(uri, At(text, "speed", 2)));
        var location = result.ValueKind == JsonValueKind.Array ? Assert.Single(result.EnumerateArray()) : result;
        var start = location.GetProperty("range").GetProperty("start");
        Assert.Equal((1, 2), (start.GetProperty("line").GetInt32(), start.GetProperty("character").GetInt32()));
    }

    [Fact]
    public async Task ExplicitReaderNeedsNoProjectManifest()
    {
        File.WriteAllText(Path.Combine(_workspace, "settings.txt"), "player:\n  speed: 12");
        const string text = "include \"settings.txt\" using interop.yaml as movement;\nprint(movement.player.speed);";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        async Task<string[]> Complete(string marker) => Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, At(text, marker))));
        Assert.Contains("using", await Complete("using"));
        Assert.Contains("interop.yaml", await Complete("interop."));
        Assert.Contains("yaml", await Complete("yaml"));
        Assert.Contains("as", await Complete("as movement"));
        Assert.Contains("player", await Complete("player"));
        Assert.Equal(["speed"], await Complete("speed"));
    }

    [Fact]
    public async Task ContractNamesAreAvailableInGroupedImportsAndCalls()
    {
        InstallProject("interop.json", "interop.json.fgram");
        foreach (string file in new[] { "combat.flet", "balance.json" })
            File.Copy(Path.Combine(RepositoryLayout.Root, "Examples", "modular", "interop.json", file), Path.Combine(_workspace, file));
        const string text = "import combat.{damage};\nprint(damage(10));";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        var names = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "{damage", 1))));
        Assert.Equal(["damage"], names);
        var calls = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "damage(10", 5))));
        Assert.Single(calls, label => label == "damage");
    }

    [Fact]
    public async Task GrammarDeclarationsHaveTokensAndCompletion()
    {
        InstallProject("game", "drops.fgram");
        string source = File.ReadAllText(Path.Combine(_workspace, "drops.fgram"));
        (LspTestClient client, string uri) = await OpenAsync(source, "drops.fgram", "froglet-workbench");
        await using LspTestClient _ = client;
        var tokens = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri }
        });
        Assert.NotEmpty(tokens.GetProperty("data").EnumerateArray());
        var kinds = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(source, "as number", 3))));
        Assert.Contains("number", kinds);
        var annotations = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(source, "@define", 1))));
        Assert.Contains("define", annotations);
        foreach (var (marker, delta) in new[] { ("probability:NUMBER", 5), ("{probability}", 4), ("outline: name", 9) })
        {
            var fields = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(source, marker, delta))));
            Assert.Single(fields, word => word == "probability");
            Assert.Contains("minimum", fields);
            Assert.Contains("name", fields);
            Assert.DoesNotContain("entries", fields);
            Assert.DoesNotContain("outline", fields);
        }
    }

    [Fact]
    public async Task LoweringTemplatesSwitchBetweenFrogletAndCaptureNames()
    {
        InstallProject("moss", "styles.fgram");
        string source = File.ReadAllText(Path.Combine(_workspace, "styles.fgram"));
        (LspTestClient client, string uri) = await OpenAsync(source, "styles.fgram", "froglet-workbench");
        await using LspTestClient _ = client;
        async Task<string[]> Complete(string marker, int delta) => Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, At(source, marker, delta))));
        Assert.Contains("export", await Complete("export fun", 5));
        Assert.Contains("fun", await Complete("export fun", 9));
        Assert.Contains("return", await Complete("return {local", 4));
        var fields = await Complete("{each options}", 8);
        Assert.Contains("options", fields);
        Assert.Contains("props", fields);
        Assert.DoesNotContain("export", fields);
        Assert.DoesNotContain("styles", fields);
    }

    [Fact]
    public async Task NestedProjectClaimsLootWithSemanticColoursAndGrammarCompletions()
    {
        string game = Directory.CreateDirectory(Path.Combine(_workspace, "game")).FullName;
        foreach (var file in new[] { "project.pad", "drops.fgram" })
            File.Copy(Path.Combine(RepositoryLayout.Root, "Examples", "modular", "game", file), Path.Combine(game, file));
        const string text = "drop ruby at level 5 chance 20%";
        (LspTestClient client, string uri) = await OpenAsync(text, Path.Combine(game, "rewards.loot"), "froglet-workbench");
        await using LspTestClient _ = client;
        foreach (var spelling in new[] { uri, "file://" + uri["file://".Length..].Replace(":", "%3A", StringComparison.Ordinal) })
        {
            var match = await client.RequestAsync("froglet/documentLanguage", new JsonObject { ["uri"] = spelling });
            Assert.True(match.GetProperty("workbench").GetBoolean(), spelling);
        }
        var other = await client.RequestAsync("froglet/documentLanguage", new JsonObject
        {
            ["uri"] = DocumentUri.FromPath(Path.Combine(_workspace, "other.loot"))
        });
        Assert.False(other.GetProperty("workbench").GetBoolean());
        var tokens = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri }
        });
        Assert.True(tokens.GetProperty("data").GetArrayLength() >= 7 * 5);
        foreach (string word in new[] { "drop", "at", "level", "chance", "%" })
            Assert.Contains(word, Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, word)))));
    }

    [Fact]
    public async Task RealUnderscoresAndNestedKeysAreDistinct()
    {
        File.WriteAllText(Path.Combine(_workspace, "settings.json"), """{"player":{"speed":12},"player_speed":13,"APP_NAME":"Frog"}""");
        const string text = "include \"settings.json\" using interop.json as data;\nprint(data.player.speed);";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        var labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "player"))));
        Assert.Equal(["APP_NAME", "player", "player_speed"], labels.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true, "display: flex")]
    [InlineData(false, "display: flex")]
    [InlineData(false, "disp")]
    [InlineData(true, "disp")]
    [InlineData(false, "display: ")]
    public async Task StyleCompletionWorksInFilesAndInlineBlocks(bool inline, string property)
    {
        InstallProject("moss", "styles.fgram");
        File.Copy(Path.Combine(RepositoryLayout.Root, "Examples", "modular", "moss", "froglet-package.json"),
            Path.Combine(_workspace, "froglet-package.json"));
        string text = "style card {\n  " + property + "\n}";
        if (inline)
            text = "moss {\n" + text + "\n}";
        (LspTestClient client, string uri) = await OpenAsync(text, inline ? "main.flet" : "card.moss", inline ? "froglet" : "moss");
        await using LspTestClient _ = client;
        async Task<string[]> Complete(string marker, int delta) => Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, At(text, marker, delta))));
        var keys = await Complete("disp", 4);
        Assert.Contains("display", keys);
        Assert.Contains("padding", keys);
        Assert.DoesNotContain("return", keys);
        Assert.DoesNotContain("display", await Complete("style card", 1));
        if (property.Contains(':'))
        {
            var values = await Complete("display: ", 9);
            Assert.Contains("flex", values);
            Assert.Contains("grid", values);
            Assert.DoesNotContain("display", values);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectCompletionVocabularyHonorsDenials(bool denied)
    {
        InstallProject("game", "tooltip.fgram");
        File.Copy(Path.Combine(RepositoryLayout.Root, "Examples", "modular", "game", "drops.fgram"),
            Path.Combine(_workspace, "drops.fgram"));
        string manifest = Path.Combine(_workspace, "project.pad");
        if (denied)
            File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("include std", "include std\n    syntax.deny = [loot]"));
        const string text = "drop ruby at level 5 chance 20%";
        (LspTestClient client, string uri) = await OpenAsync(text, "reward.hint", "froglet-workbench");
        await using LspTestClient _ = client;
        var labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(text, "chance"))));
        Assert.Equal(!denied, labels.Contains("chance"));
    }

    [Fact]
    public async Task CompleteNamedDataset()
    {
        InstallProject("data", "items.csv");
        const string source = "include stock as items;\nprint(items.all());";
        (LspTestClient client, string uri) = await OpenAsync(source, "main.flet", "froglet");
        await using LspTestClient _ = client;
        var labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(source, "all"))));
        Assert.Contains("all", labels);
        Assert.Contains("byId", labels);
    }

    [Fact]
    public async Task ProjectJsonUsesUnsavedTextForSymbolsAndHighlighting()
    {
        InstallProject("interop.json", "interop.json.fgram");
        const string text = """{"heal":{"multiply":2},"bonus":{"add":[1,2]}}""";
        (LspTestClient client, string uri) = await OpenAsync(text, "skills.json", "json");
        await using LspTestClient _ = client;
        JsonElement list = await client.RequestAsync("froglet/languages", new JsonObject());
        Assert.Contains(list.GetProperty("languages").EnumerateArray(), item =>
            item.GetProperty("id").GetString() == "project-json" && item.GetProperty("analyzer").GetString() == "workbench");
        JsonObject Document() => new() { ["textDocument"] = new JsonObject { ["uri"] = uri } };
        JsonElement symbols = await client.RequestAsync("textDocument/documentSymbol", Document());
        Assert.Equal(["heal", "bonus"], symbols.EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToArray());
        JsonElement tokens = await client.RequestAsync("textDocument/semanticTokens/full", Document());
        Assert.NotEmpty(tokens.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task ProjectLanguageMapsTypeErrorsToTheOriginalExpression()
    {
        InstallProject("mini-c", "minic.fgram");
        const string source = "int scale(int x) {\n    return x * unknown;\n}";
        (LspTestClient client, string uri) = await OpenAsync(source, "math.monc", "plaintext");
        await using LspTestClient _ = client;
        JsonElement published = await client.WaitForNotificationAsync("textDocument/publishDiagnostics",
            p => string.Equals(p.GetProperty("uri").GetString(), uri, StringComparison.OrdinalIgnoreCase) &&
                 p.GetProperty("diagnostics").GetArrayLength() > 0);
        JsonElement error = published.GetProperty("diagnostics")[0];
        Assert.Contains("unknown", error.GetProperty("message").GetString());
        JsonElement start = error.GetProperty("range").GetProperty("start");
        Assert.Equal(At(source, "unknown"), (start.GetProperty("line").GetInt32(), start.GetProperty("character").GetInt32()));
    }

    [Fact]
    public async Task CompletionUsesProjectAliasesAndTheBuffersRestrictions()
    {
        string root = Path.Combine(RepositoryLayout.Root, "Examples", "modular", "polyglot");
        foreach (string file in Directory.GetFiles(root))
            File.Copy(file, Path.Combine(_workspace, Path.GetFileName(file)));
        string manifest = Path.Combine(_workspace, "project.pad");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("include std", "include std\n    syntax.deny = [for]"));
        const string text = "disable while\nfonction lire(): Int {\n    \n    with disable(sql) {\n        \n    }\n}";
        (LspTestClient client, string uri) = await OpenAsync(text, "main.flet", "froglet");
        await using LspTestClient _ = client;
        string[] labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, (2, 4))));
        Assert.Contains("retourner", labels);
        Assert.Contains("sql", labels);
        Assert.DoesNotContain("while", labels);
        Assert.DoesNotContain("for", labels);
        string[] nested = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, (4, 8))));
        Assert.DoesNotContain("sql", nested);
        Assert.Contains("retourner", nested);
    }

    [Fact]
    public async Task FrogletCallersCompleteAndNavigateToJsonExports()
    {
        InstallProject("interop.json", "interop.json.fgram");
        string path = Path.Combine(_workspace, "skills.json");
        const string functions = "{\n    \"heal\": 3,\n    \"bonus\": 7\n}";
        File.WriteAllText(path, functions);
        const string source = "include \"skills.json\" as skills;\nprint(skills.heal(1));";
        File.WriteAllText(Path.Combine(_workspace, "program.flet"), source);
        (LspTestClient client, string uri) = await OpenAsync(source, "program.flet", "froglet");
        await using LspTestClient _ = client;
        string[] labels = Labels(await client.RequestAsync("textDocument/completion", PositionParams(uri, At(source, "heal"))));
        Assert.Contains("heal", labels);
        Assert.Contains("bonus", labels);
        var result = await client.RequestAsync("textDocument/definition", PositionParams(uri, At(source, "heal", 2)));
        var location = result.ValueKind == JsonValueKind.Array ? Assert.Single(result.EnumerateArray()) : result;
        Assert.Equal(DocumentUri.FromPath(path), location.GetProperty("uri").GetString(), ignoreCase: true);
        var start = location.GetProperty("range").GetProperty("start");
        Assert.Equal(At(functions, "heal"), (start.GetProperty("line").GetInt32(), start.GetProperty("character").GetInt32()));
    }

    private static string[] Labels(JsonElement completion)
    {
        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        return items.EnumerateArray().Select(item => item.GetProperty("label").GetString()!).ToArray();
    }

    [Fact]
    public async Task Definition_goes_from_a_choice_to_its_scene()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;

        JsonElement result = await client.RequestAsync("textDocument/definition",
            PositionParams(uri, At(Tavern, "-> bar", "-> b".Length)));

        JsonElement location = result.ValueKind == JsonValueKind.Array ? Assert.Single(result.EnumerateArray()) : result;
        Assert.Equal(uri, location.GetProperty("uri").GetString(), ignoreCase: true);
        Assert.Equal(At(Tavern, "scene bar", "scene ".Length).Line,
            location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(At(Tavern, "scene bar", "scene ".Length).Character,
            location.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task References_find_the_scene_and_every_choice_that_leads_to_it()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;
        JsonObject parameters = PositionParams(uri, At(Tavern, "scene outside", "scene o".Length));
        parameters["context"] = new JsonObject { ["includeDeclaration"] = true };

        JsonElement result = await client.RequestAsync("textDocument/references", parameters);

        int[] lines = result.EnumerateArray()
            .Select(location => location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32())
            .Order().ToArray();
        Assert.Equal(
            [LineOf(Tavern, "-> outside"), LineOf(Tavern, "\"Back to the door\""), LineOf(Tavern, "scene outside")],
            lines);
    }

    [Fact]
    public async Task Rename_rewrites_a_scene_everywhere_and_refuses_a_froglet_keyword()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;
        JsonObject parameters = PositionParams(uri, At(Tavern, "scene outside", "scene o".Length));
        parameters["newName"] = "street";

        JsonElement edit = await client.RequestAsync("textDocument/rename", parameters);

        JsonElement[] edits = Assert.Single(edit.GetProperty("changes").EnumerateObject()).Value.EnumerateArray().ToArray();
        Assert.Equal(3, edits.Length);
        Assert.All(edits, change => Assert.Equal("street", change.GetProperty("newText").GetString()));

        JsonObject refused = PositionParams(uri, At(Tavern, "scene outside", "scene o".Length));
        refused["newName"] = "while";
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RequestAsync("textDocument/rename", refused));
        // The scene's name becomes an enum member of the lowered module: a Froglet keyword would not compile.
        Assert.Contains("Froglet reserves it", failure.Message);
    }

    [Fact]
    public async Task Hover_explains_a_scene_from_its_comment_and_a_hole_from_froglet()
    {
        (LspTestClient client, string uri) = await OpenAsync(Tavern);
        await using LspTestClient _ = client;

        JsonElement scene = await client.RequestAsync("textDocument/hover",
            PositionParams(uri, At(Tavern, "scene intro", "scene i".Length)));
        string sceneText = scene.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("**scene** `intro`", sceneText);
        Assert.Contains("The barkeep greets whoever comes in.", sceneText);

        JsonElement hole = await client.RequestAsync("textDocument/hover",
            PositionParams(uri, At(Tavern, "gold >= 5", 1)));
        string holeText = hole.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("gold", holeText);
        Assert.Contains("Int", holeText);
    }
}
