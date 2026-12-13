using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>Increment 5: completion, hover, go to definition, document symbols.</summary>
public sealed class LanguageFeatureTests : IDisposable
{
    private readonly string _workspace = TempPaths.CreateDirectory("froglet-lsp-feat-");

    /// <summary>A small but real Froglet file the whole suite works against.</summary>
    private const string Sample = """
        class Frog {
            var name
            var jumps

            fun jump(height) {
                var reached = height
                return reached
            }
        }

        fun welcome(héros) {
            var message = héros
            print(message)
            return message
        }

        var greeting = welcome("🐸")
        """;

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

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string source)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "example.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = source,
            },
        });

        return (client, uri);
    }

    /// <summary>Zero-based line and character of the position just after <paramref name="marker"/>.</summary>
    private static (int Line, int Character) After(string source, string marker)
    {
        int offset = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.True(offset >= marker.Length, $"marker not found: {marker}");

        string before = source[..offset];
        int line = before.Count(character => character == '\n');
        int lineStart = before.LastIndexOf('\n') + 1;
        return (line, offset - lineStart);
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };

    private static string[] Labels(JsonElement completion)
    {
        JsonElement items = completion.ValueKind == JsonValueKind.Array
            ? completion
            : completion.GetProperty("items");

        return items.EnumerateArray()
            .Select(item => item.GetProperty("label").GetString()!)
            .ToArray();
    }

    [Fact]
    public async Task A_client_without_dynamic_registration_gets_the_features_announced_statically()
    {
        // The default client capabilities in the harness declare dynamicRegistration: false
        // everywhere, which is the case that matters: a client unable to handle
        // client/registerCapability must still be told, in the initialize response, that these
        // features exist. Otherwise the editor greys out hover and go-to-definition on a
        // server that would have answered them perfectly well.
        //
        // Checking for the key alone is not enough — an explicit null passes that test and
        // means "not supported".
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(_workspace);

        foreach (string capability in
                 new[] { "completionProvider", "hoverProvider", "definitionProvider", "documentSymbolProvider" })
        {
            Assert.True(
                capabilities.TryGetProperty(capability, out JsonElement value),
                $"'{capability}' is absent from the announced capabilities");
            Assert.False(
                value.ValueKind is JsonValueKind.Null or JsonValueKind.False,
                $"'{capability}' is announced as {value.ValueKind}, which means unsupported");
        }
    }

    [Fact]
    public async Task Completion_offers_keywords()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(Sample, "var greeting = ")));

        string[] labels = Labels(completion);
        Assert.Contains("fun", labels);
        Assert.Contains("class", labels);
        Assert.Contains("return", labels);
    }

    [Fact]
    public async Task Completion_offers_python_only_where_a_file_allows_it()
    {
        const string headed = "interop python\n\nvar x = 1\n";
        (LspTestClient client, string uri) = await OpenAsync(headed);
        await using LspTestClient _ = client;
        string[] labels = Labels(await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(headed, "var x = "))));
        Assert.Contains("import python", labels);
        Assert.Contains("froglet.python", labels);

        const string plain = "var y = 1\nvar z = 2\n";
        (LspTestClient other, string otherUri) = await OpenAsync(plain);
        await using LspTestClient __ = other;
        string[] plainLabels = Labels(await other.RequestAsync(
            "textDocument/completion", PositionParams(otherUri, After(plain, "var z = "))));
        Assert.DoesNotContain("import python", plainLabels);
        Assert.DoesNotContain("interop python", plainLabels);
        Assert.DoesNotContain("froglet.python", plainLabels);
    }

    [Fact]
    public async Task Completion_offers_the_standard_library()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(Sample, "var greeting = ")));

        // print comes from StandardFletModule, read from the live host rather than from a
        // generated interface file.
        Assert.Contains("print", Labels(completion));
    }

    [Fact]
    public async Task Completion_offers_declarations_from_the_file_including_accented_names()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(Sample, "    var message = ")));

        string[] labels = Labels(completion);
        Assert.Contains("welcome", labels);
        Assert.Contains("Frog", labels);
        // The parameter of the enclosing function, accents and all.
        Assert.Contains("héros", labels);
    }

    [Fact]
    public async Task Completion_of_a_local_stops_at_the_function_that_declares_it()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        // At the very end of the file, outside every function body.
        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(Sample, "var greeting = welcome(\"🐸\")")));

        string[] labels = Labels(completion);
        Assert.Contains("welcome", labels);
        // `reached` is a local of Frog.jump and has no business being offered here.
        Assert.DoesNotContain("reached", labels);
    }

    [Fact]
    public async Task Completion_after_a_dot_offers_members_and_not_keywords()
    {
        const string source = "var g = 1\nprint(g.";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(source, "print(g.")));

        string[] labels = Labels(completion);
        // The point of increment 4: `g.` still parses into a member access, so there is
        // something to complete at all.
        Assert.NotEmpty(labels);
        Assert.DoesNotContain("class", labels);
        Assert.DoesNotContain("while", labels);
    }

    [Fact]
    public async Task Hover_over_a_local_function_describes_its_signature()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement hover = await client.RequestAsync(
            "textDocument/hover", PositionParams(uri, After(Sample, "fun welco")));

        string markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("welcome", markdown);
        Assert.Contains("héros", markdown);
    }

    [Fact]
    public async Task Hover_over_a_standard_library_function_describes_it()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement hover = await client.RequestAsync(
            "textDocument/hover", PositionParams(uri, After(Sample, "    prin")));

        string markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("print", markdown);
    }

    [Fact]
    public async Task Hover_over_nothing_returns_nothing_rather_than_failing()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        // Inside the leading whitespace of a line: no name there.
        JsonElement hover = await client.RequestAsync(
            "textDocument/hover", PositionParams(uri, (2, 0)));

        Assert.True(hover.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
    }

    [Fact]
    public async Task Definition_jumps_from_a_use_to_its_declaration()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        // On `message` inside print(message).
        JsonElement definition = await client.RequestAsync(
            "textDocument/definition", PositionParams(uri, After(Sample, "    print(messag")));

        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
        Assert.Equal(uri, location.GetProperty("uri").GetString());

        // `var message` is on the line after `fun welcome`.
        (int line, int character) = After(Sample, "    var messag");
        Assert.Equal(line, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(
            character - "messag".Length,
            location.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task An_extern_blocks_handles_constants_and_functions_are_declarations()
    {
        const string source = """
            extern "sqlite3" {
                handle Connection close sqlite3_close_v2
                const SQLITE_OK: Int32 = 0
                fun sqlite3_errmsg(database: Connection): String
            }

            fun check(database: Connection, code: Int32): String {
                if (code == SQLITE_OK) {
                    return "";
                }
                return sqlite3_errmsg(database);
            }
            """;
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement symbols = await client.RequestAsync(
            "textDocument/documentSymbol", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
            });
        string[] top = symbols.EnumerateArray()
            .Select(symbol => symbol.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Contains("Connection", top);
        Assert.Contains("SQLITE_OK", top);
        Assert.Contains("sqlite3_errmsg", top);

        foreach ((string use, string declaration) in new[]
                 {
                     ("code == SQLITE_O", "    const SQLITE_O"),
                     ("fun check(database: Connectio", "    handle Connectio"),
                 })
        {
            JsonElement definition = await client.RequestAsync(
                "textDocument/definition", PositionParams(uri, After(source, use)));
            JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
            (int line, int _) = After(source, declaration);
            Assert.Equal(line, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        }
    }

    [Fact]
    public async Task Definition_of_an_unknown_name_returns_nothing()
    {
        const string source = "print(never_declared)\n";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement definition = await client.RequestAsync(
            "textDocument/definition", PositionParams(uri, After(source, "print(never_decl")));

        Assert.True(
            definition.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || definition.GetArrayLength() == 0);
    }

    [Fact]
    public async Task Document_symbols_describe_the_outline_with_nesting()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement symbols = await client.RequestAsync(
            "textDocument/documentSymbol", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
            });

        string[] top = symbols.EnumerateArray()
            .Select(symbol => symbol.GetProperty("name").GetString()!)
            .ToArray();

        Assert.Contains("Frog", top);
        Assert.Contains("welcome", top);
        Assert.Contains("greeting", top);

        JsonElement frog = symbols.EnumerateArray()
            .First(symbol => symbol.GetProperty("name").GetString() == "Frog");

        string[] members = frog.GetProperty("children").EnumerateArray()
            .Select(child => child.GetProperty("name").GetString()!)
            .ToArray();

        // The class members, nested under the class rather than flattened beside it.
        Assert.Contains("name", members);
        Assert.Contains("jumps", members);
        Assert.Contains("jump", members);
    }

    [Fact]
    public async Task Every_feature_still_answers_on_a_file_that_does_not_compile()
    {
        // The whole reason increment 4 exists: these features are wanted exactly here.
        const string source = "fun broken(x) {\n    var y = x\n    print(y\n";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(source, "    var y = ")));
        Assert.Contains("x", Labels(completion));

        JsonElement symbols = await client.RequestAsync(
            "textDocument/documentSymbol", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
            });
        Assert.Contains(
            "broken",
            symbols.EnumerateArray().Select(symbol => symbol.GetProperty("name").GetString()));

        JsonElement definition = await client.RequestAsync(
            "textDocument/definition", PositionParams(uri, After(source, "    print(")));
        Assert.NotEqual(JsonValueKind.Undefined, definition.ValueKind);
    }

    [Fact]
    public async Task Features_answer_on_the_current_buffer_not_the_last_analysis()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        const string replacement = "fun brand_new(paramètre) {\n    var inner = paramètre\n}\n";
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = replacement } },
        });

        // Immediately, without waiting for the debounced analysis: a request that arrives
        // between a keystroke and its analysis must still answer about what was just typed.
        JsonElement symbols = await client.RequestAsync(
            "textDocument/documentSymbol", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
            });

        string[] names = symbols.EnumerateArray()
            .Select(symbol => symbol.GetProperty("name").GetString()!)
            .ToArray();

        Assert.Contains("brand_new", names);
        Assert.DoesNotContain("Frog", names);
    }
}
