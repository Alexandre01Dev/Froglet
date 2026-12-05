using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// froglet.fletproj in the editor (Docs/MANIFEST.md §8): its own diagnostics at their exact place, the line format's
/// warning and its quick fix, hover, completion and semantic tokens of the project block.
/// </summary>
public sealed class ManifestLanguageTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-manifest-").FullName;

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

    private async Task<(LspTestClient Client, string Uri, JsonElement[] Diagnostics)> OpenAsync(string text)
    {
        string path = Path.Combine(_workspace, "froglet.fletproj");
        File.WriteAllText(path, text);
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);
        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet-project",
                ["version"] = 1,
                ["text"] = text,
            },
        });
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));
        return (client, uri, published.GetProperty("diagnostics").EnumerateArray().ToArray());
    }

    private static (int Line, int Character) Start(JsonElement diagnostic)
    {
        JsonElement start = diagnostic.GetProperty("range").GetProperty("start");
        return (start.GetProperty("line").GetInt32(), start.GetProperty("character").GetInt32());
    }

    private static JsonObject At(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
    };

    private static string[] Labels(JsonElement completion) =>
        (completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items"))
        .EnumerateArray().Select(item => item.GetProperty("label").GetString()!).ToArray();

    [Fact]
    public async Task A_valid_project_block_has_no_diagnostic_and_is_coloured()
    {
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await OpenAsync(
            "project ecs {\n    version = \"0.1.0\"\n    include std\n    dependencies { json = \"^1.2.0\" }\n}\n");
        await using LspTestClient owned = client;

        Assert.Empty(diagnostics);
        JsonElement tokens = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });
        // project, ecs, version, "0.1.0", include, std, dependencies, json, "^1.2.0": five integers each.
        Assert.Equal(9 * 5, tokens.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task An_error_of_the_block_is_reported_on_the_manifest_at_its_value()
    {
        (LspTestClient client, _, JsonElement[] diagnostics) = await OpenAsync(
            "project ecs {\n    version = 1.2\n}\n");
        await using LspTestClient owned = client;

        JsonElement error = Assert.Single(diagnostics);
        Assert.Equal("FLET1524", error.GetProperty("code").GetString());
        Assert.Equal((1, 14), Start(error));
    }

    [Fact]
    public async Task The_line_format_is_warned_and_converted_by_the_quick_fix()
    {
        const string text = "# The demo\nname demo  # its name\nversion 1.0.0\ndependency json ^1.2.0\n";
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await OpenAsync(text);
        await using LspTestClient owned = client;

        JsonElement warning = Assert.Single(diagnostics);
        Assert.Equal("FLET1523", warning.GetProperty("code").GetString());
        Assert.Equal(2, warning.GetProperty("severity").GetInt32());
        Assert.Equal((1, 0), Start(warning));

        JsonElement actions = await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = JsonNode.Parse(warning.GetProperty("range").GetRawText()),
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray(JsonNode.Parse(warning.GetRawText())) },
        });
        JsonElement action = Assert.Single(actions.EnumerateArray());
        Assert.Equal("Convert to the project block", action.GetProperty("title").GetString());
        Assert.Equal("quickfix", action.GetProperty("kind").GetString());
        JsonElement edit = Assert.Single(action.GetProperty("edit").GetProperty("changes").EnumerateObject()).Value[0];
        Assert.Equal(
            "// The demo\nproject demo {  // its name\n    version = \"1.0.0\"\n    dependencies { json = \"^1.2.0\" }\n}\n",
            edit.GetProperty("newText").GetString());
        Assert.Equal(4, edit.GetProperty("range").GetProperty("end").GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task A_block_gets_no_quick_fix()
    {
        (LspTestClient client, string uri, _) = await OpenAsync("project ecs {\n}\n");
        await using LspTestClient owned = client;

        JsonElement actions = await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = new JsonObject
            {
                ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
                ["end"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() },
        });
        Assert.True(actions.ValueKind == JsonValueKind.Null || actions.GetArrayLength() == 0);
    }

    [Fact]
    public async Task Keys_are_completed_by_position_and_explained_on_hover()
    {
        const string text = "project app {\n    version = \"1.0.0\"\n    \n    app {\n        \n    }\n}\n";
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await OpenAsync(text);
        await using LspTestClient owned = client;
        Assert.Empty(diagnostics);

        string[] top = Labels(await client.RequestAsync("textDocument/completion", At(uri, 2, 4)));
        Assert.Contains("dependencies", top);
        Assert.Contains("startup", top);
        Assert.Contains("ios", top);
        Assert.DoesNotContain("orientation", top);

        string[] inApp = Labels(await client.RequestAsync("textDocument/completion", At(uri, 4, 8)));
        Assert.Contains("orientation", inApp);
        Assert.DoesNotContain("dependencies", inApp);

        JsonElement hover = await client.RequestAsync("textDocument/hover", At(uri, 1, 6));
        string markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("version 1.2.0", markdown);
    }
}
