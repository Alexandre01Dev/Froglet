using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>Increment 6: semantic tokens, signature help, references, rename.</summary>
public sealed class ComfortFeatureTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-comfort-").FullName;

    private const string Sample = """
        class Grenouille {
            var nom
        }

        fun sauter(hauteur, force) {
            var résultat = hauteur
            résultat = résultat + force
            return résultat
        }

        var total = sauter(1, 2)
        """;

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

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string source)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "confort.flet"));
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

    private static (int Line, int Character) After(string source, string marker)
    {
        int offset = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        string before = source[..offset];
        return (before.Count(c => c == '\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };

    [Fact]
    public async Task Capabilities_announce_the_comfort_features()
    {
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(_workspace);

        foreach (string capability in
                 new[] { "semanticTokensProvider", "referencesProvider", "renameProvider", "signatureHelpProvider" })
        {
            Assert.True(capabilities.TryGetProperty(capability, out JsonElement value), capability);
            Assert.False(value.ValueKind is JsonValueKind.Null or JsonValueKind.False, capability);
        }
    }

    [Fact]
    public async Task The_semantic_token_legend_is_announced()
    {
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(_workspace);
        JsonElement legend = capabilities.GetProperty("semanticTokensProvider").GetProperty("legend");

        string[] types = legend.GetProperty("tokenTypes").EnumerateArray()
            .Select(type => type.GetString()!).ToArray();

        Assert.Contains("keyword", types);
        Assert.Contains("parameter", types);
        Assert.Contains("class", types);
        Assert.Contains("declaration", legend.GetProperty("tokenModifiers").EnumerateArray()
            .Select(modifier => modifier.GetString()!));
    }

    [Fact]
    public async Task Semantic_tokens_are_well_formed_and_classify_a_parameter()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement result = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        int[] data = result.GetProperty("data").EnumerateArray().Select(value => value.GetInt32()).ToArray();

        Assert.NotEmpty(data);
        Assert.True(data.Length % 5 == 0, "the encoded data must come in groups of five");

        // Decode, and find the token covering `hauteur` in the parameter list.
        (int Line, int Character) expected = After(Sample, "fun sauter(hauteur");
        int startCharacter = expected.Character - "hauteur".Length;

        int line = 0;
        int character = 0;
        int? typeAtParameter = null;
        int? modifiersAtParameter = null;

        for (int index = 0; index < data.Length; index += 5)
        {
            line += data[index];
            character = data[index] == 0 ? character + data[index + 1] : data[index + 1];

            if (line == expected.Line && character == startCharacter && data[index + 2] == "hauteur".Length)
            {
                typeAtParameter = data[index + 3];
                modifiersAtParameter = data[index + 4];
            }
        }

        Assert.NotNull(typeAtParameter);
        // Index 9 in the legend is "parameter" — knowledge no regular expression could have.
        Assert.Equal(9, typeAtParameter);
        Assert.Equal(1, modifiersAtParameter);
    }

    [Fact]
    public async Task Semantic_tokens_survive_a_file_that_does_not_compile()
    {
        (LspTestClient client, string uri) = await OpenAsync("fun casse(x) {\n    var y = x\n");
        await using LspTestClient _ = client;

        JsonElement result = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        Assert.NotEmpty(result.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task References_find_every_mention_including_the_declaration()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement references = await client.RequestAsync("textDocument/references", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject
            {
                ["line"] = After(Sample, "    var résultat").Line,
                ["character"] = After(Sample, "    var résultat").Character - 3,
            },
            ["context"] = new JsonObject { ["includeDeclaration"] = true },
        });

        // Four mentions: the declaration, both sides of the reassignment, and the return.
        Assert.Equal(4, references.GetArrayLength());

        // And nothing that merely sits nearby: `hauteur` is on the very same line.
        Assert.All(
            references.EnumerateArray(),
            reference => Assert.Equal(uri, reference.GetProperty("uri").GetString()));
    }

    [Fact]
    public async Task Rename_rewrites_every_occurrence()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement edit = await client.RequestAsync("textDocument/rename", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject
            {
                ["line"] = After(Sample, "    var résultat").Line,
                ["character"] = After(Sample, "    var résultat").Character - 3,
            },
            ["newName"] = "réponse",
        });

        JsonElement edits = edit.GetProperty("changes").GetProperty(uri);
        Assert.Equal(4, edits.GetArrayLength());
        Assert.All(
            edits.EnumerateArray(),
            change => Assert.Equal("réponse", change.GetProperty("newText").GetString()));
    }

    [Fact]
    public async Task Rename_into_a_keyword_is_refused_with_a_reason_in_french()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RequestAsync("textDocument/rename", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
                ["position"] = new JsonObject
                {
                    ["line"] = After(Sample, "    var résultat").Line,
                    ["character"] = After(Sample, "    var résultat").Character - 3,
                },
                ["newName"] = "class",
            }));

        // Refusing beats renaming into a keyword and leaving a file that no longer parses.
        Assert.Contains("mot-clé", failure.Message);
    }

    [Fact]
    public async Task Signature_help_describes_a_local_function_and_tracks_the_argument()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(Sample, "var total = sauter(1, ")));

        JsonElement signature = help.GetProperty("signatures")[0];
        Assert.Equal("sauter(hauteur, force)", signature.GetProperty("label").GetString());
        // The caret sits after the first comma, so the second parameter is the active one.
        Assert.Equal(1, help.GetProperty("activeParameter").GetInt32());
    }

    [Fact]
    public async Task Signature_help_describes_a_standard_library_function()
    {
        const string source = "print(\n";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(source, "print(")));

        Assert.Contains("print", help.GetProperty("signatures")[0].GetProperty("label").GetString()!);
    }

    [Fact]
    public async Task Signature_help_outside_a_call_returns_nothing()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(Sample, "class Grenouill")));

        Assert.True(help.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined);
    }

    [Fact]
    public async Task Formatting_is_deliberately_not_offered()
    {
        // FROGLET_SPEC.md defines no canonical style — it even offers two declaration styles
        // side by side. A formatter would have to invent one and impose it on every file it
        // touched, so the prompt puts it out of scope and the server says so honestly rather
        // than shipping an opinion.
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(_workspace);

        foreach (string capability in
                 new[] { "documentFormattingProvider", "documentRangeFormattingProvider" })
        {
            bool announced = capabilities.TryGetProperty(capability, out JsonElement value)
                && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False);

            Assert.False(announced, $"{capability} must not be announced");
        }
    }
}
