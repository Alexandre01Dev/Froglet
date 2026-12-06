using Froglet.ProjectSystem;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// project.pad in the editor (Docs/MANIFEST.md §8): its own diagnostics at their exact place, the line format's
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

    private async Task<(LspTestClient Client, string Uri, JsonElement[] Diagnostics)> OpenAsync(
        string text, string fileName = FletProjectManifest.DefaultFileName, bool clientRenamesFiles = false)
    {
        string path = Path.Combine(_workspace, fileName);
        File.WriteAllText(path, text);
        LspTestClient client = LspTestClient.Start();
        JsonObject capabilities = LspTestClient.DefaultClientCapabilities();
        if (clientRenamesFiles)
        {
            capabilities["workspace"] = new JsonObject
            {
                ["workspaceEdit"] = new JsonObject
                {
                    ["documentChanges"] = true,
                    ["resourceOperations"] = new JsonArray("create", "rename", "delete"),
                },
            };
        }
        await client.InitializeAsync(_workspace, capabilities);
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

    private static async Task<JsonElement> QuickFixesAsync(LspTestClient client, string uri, JsonElement[] diagnostics) =>
        await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = new JsonObject
            {
                ["start"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
                ["end"] = new JsonObject { ["line"] = 0, ["character"] = 0 },
            },
            ["context"] = new JsonObject
            {
                ["diagnostics"] = new JsonArray(diagnostics.Select(diagnostic => JsonNode.Parse(diagnostic.GetRawText())).ToArray()),
            },
        });

    [Fact]
    public async Task The_decided_example_is_read_without_a_diagnostic_and_a_wrong_forbid_is_underlined_on_its_word()
    {
        // The user's report: FLET1501 « Invalid project manifest declaration » on a valid block. Every entry of the
        // decided example reads, a dotted dependency key and 'forbid' included.
        const string text = "project ecs {\n    version     = \"0.1.0\"\n    froglet     = \"0.1\"\n" +
                            "    description = \"An entity-component-system in pure Froglet\"\n" +
                            "    dependencies { json = \"^1.2.0\" }\n    forbid net, process\n}\n";
        (LspTestClient client, _, JsonElement[] diagnostics) = await OpenAsync(text);
        await using LspTestClient owned = client;
        Assert.Empty(diagnostics);

        (LspTestClient wrongClient, _, JsonElement[] wrong) = await OpenAsync(text.Replace("process", "gpu"));
        await using LspTestClient ownedWrong = wrongClient;
        JsonElement forbid = Assert.Single(wrong);
        Assert.Equal("FLET1526", forbid.GetProperty("code").GetString());
        Assert.Contains("Unknown capability 'gpu'", forbid.GetProperty("message").GetString());
        Assert.Equal((5, 16), Start(forbid));
    }

    [Fact]
    public async Task A_dotted_dependency_key_is_read_as_one_name()
    {
        (LspTestClient client, _, JsonElement[] diagnostics) = await OpenAsync(
            "project app {\n    version = \"1.0.0\"\n    dependencies { frogengine.gpu = \"^0.3\" }\n}\n");
        await using LspTestClient owned = client;

        // The grammar takes 'frogengine.gpu' whole; whether such a name is valid is the package naming's rule.
        Assert.DoesNotContain(diagnostics, diagnostic =>
            diagnostic.GetProperty("code").GetString() is "FLET1501" or "FLET1522" or "FLET1524");
    }

    [Fact]
    public async Task The_legacy_name_is_warned_and_renamed_and_converted_by_the_quick_fix()
    {
        const string text = "name demo\nversion 1.0.0\n";
        (LspTestClient client, string uri, JsonElement[] diagnostics) =
            await OpenAsync(text, FletProjectManifest.LegacyFileName, clientRenamesFiles: true);
        await using LspTestClient owned = client;

        JsonElement warning = Assert.Single(diagnostics);
        Assert.Equal("FLET1523", warning.GetProperty("code").GetString());
        Assert.Contains("its name and its line format", warning.GetProperty("message").GetString());

        JsonElement action = Assert.Single((await QuickFixesAsync(client, uri, diagnostics)).EnumerateArray());
        Assert.Equal($"Rename to {FletProjectManifest.DefaultFileName} and convert to the project block",
            action.GetProperty("title").GetString());
        JsonElement[] changes = action.GetProperty("edit").GetProperty("documentChanges").EnumerateArray().ToArray();
        Assert.Equal(2, changes.Length);
        Assert.True(DocumentUri.Same(uri, changes[0].GetProperty("textDocument").GetProperty("uri").GetString()));
        Assert.Equal("project demo {\n    version = \"1.0.0\"\n}\n",
            changes[0].GetProperty("edits")[0].GetProperty("newText").GetString());
        Assert.Equal("rename", changes[1].GetProperty("kind").GetString());
        Assert.True(DocumentUri.Same(uri, changes[1].GetProperty("oldUri").GetString()));
        Assert.True(DocumentUri.Same(changes[1].GetProperty("newUri").GetString(),
            DocumentUri.FromPath(Path.Combine(_workspace, FletProjectManifest.DefaultFileName))));
    }

    [Fact]
    public async Task A_legacy_named_block_is_only_renamed_and_only_when_the_client_can()
    {
        const string text = "project demo {\n}\n";
        (LspTestClient renaming, string uri, JsonElement[] diagnostics) =
            await OpenAsync(text, FletProjectManifest.LegacyFileName, clientRenamesFiles: true);
        await using (renaming)
        {
            JsonElement warning = Assert.Single(diagnostics);
            Assert.Equal("FLET1523", warning.GetProperty("code").GetString());
            Assert.Equal((0, 0), Start(warning));
            JsonElement action = Assert.Single((await QuickFixesAsync(renaming, uri, diagnostics)).EnumerateArray());
            Assert.Equal($"Rename to {FletProjectManifest.DefaultFileName}", action.GetProperty("title").GetString());
            JsonElement change = Assert.Single(action.GetProperty("edit").GetProperty("documentChanges").EnumerateArray());
            Assert.Equal("rename", change.GetProperty("kind").GetString());
        }

        (LspTestClient plain, string plainUri, JsonElement[] plainDiagnostics) =
            await OpenAsync(text, FletProjectManifest.LegacyFileName);
        await using LspTestClient owned = plain;
        JsonElement none = await QuickFixesAsync(plain, plainUri, plainDiagnostics);
        Assert.True(none.ValueKind == JsonValueKind.Null || none.GetArrayLength() == 0);
    }

    [Fact]
    public async Task Comments_only_are_not_converted_and_a_legacy_file_beside_a_pad_file_gets_no_fix()
    {
        // A legacy file of comments only has nothing to convert: it is only renamed.
        (LspTestClient renaming, string uri, JsonElement[] diagnostics) =
            await OpenAsync("# later\n", FletProjectManifest.LegacyFileName, clientRenamesFiles: true);
        await using (renaming)
        {
            Assert.Equal("FLET1523", Assert.Single(diagnostics).GetProperty("code").GetString());
            JsonElement action = Assert.Single((await QuickFixesAsync(renaming, uri, diagnostics)).EnumerateArray());
            Assert.Equal($"Rename to {FletProjectManifest.DefaultFileName}", action.GetProperty("title").GetString());
        }

        // project.pad of comments only is an empty project: nothing to warn about.
        (LspTestClient empty, _, JsonElement[] emptyDiagnostics) = await OpenAsync("// later\n");
        await using (empty)
            Assert.Empty(emptyDiagnostics);

        // Beside that project.pad, the legacy file is not read: the warning says so, and nothing is offered.
        (LspTestClient shadowed, string shadowedUri, JsonElement[] shadowedDiagnostics) =
            await OpenAsync("name demo\n", FletProjectManifest.LegacyFileName, clientRenamesFiles: true);
        await using LspTestClient owned = shadowed;
        JsonElement warning = Assert.Single(shadowedDiagnostics);
        Assert.Contains("is not read", warning.GetProperty("message").GetString());
        JsonElement none = await QuickFixesAsync(shadowed, shadowedUri, shadowedDiagnostics);
        Assert.True(none.ValueKind == JsonValueKind.Null || none.GetArrayLength() == 0);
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

    [Fact]
    public async Task Named_registries_and_dependency_blocks_are_completed_explained_and_checked()
    {
        const string text = "project app {\n" +
                            "    registries { work = \"https://pkg.example.com\" }\n" +
                            "    dependencies {\n" +
                            "        secret { version = \"^1.0.0\", registry = work }\n" +
                            "        mylib { path = \"../mylib\" }\n" +
                            "        other {  }\n" +
                            "    }\n" +
                            "}\n";
        (LspTestClient client, string uri, JsonElement[] diagnostics) = await OpenAsync(text);
        await using LspTestClient owned = client;
        // 'other { }' says neither a version nor a folder.
        JsonElement error = Assert.Single(diagnostics);
        Assert.Equal("FLET1524", error.GetProperty("code").GetString());
        Assert.Equal(5, Start(error).Line);

        string[] top = Labels(await client.RequestAsync("textDocument/completion", At(uri, 1, 4)));
        Assert.Contains("registries", top);
        string[] inBlock = Labels(await client.RequestAsync("textDocument/completion", At(uri, 5, 16)));
        Assert.Equal(["path", "registry", "version"], inBlock.Order(StringComparer.Ordinal));
        // After 'registry = ' (line 3, at 'work'): the registries this manifest declares.
        Assert.Equal(["work"], Labels(await client.RequestAsync("textDocument/completion", At(uri, 3, 48))));

        string Hover(JsonElement element) => element.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("named registry", Hover(await client.RequestAsync("textDocument/hover", At(uri, 3, 39))));
        Assert.Contains("read in place", Hover(await client.RequestAsync("textDocument/hover", At(uri, 4, 17))));
        Assert.Contains("frog login", Hover(await client.RequestAsync("textDocument/hover", At(uri, 1, 19))));
        Assert.Contains("registries { work", Hover(await client.RequestAsync("textDocument/hover", At(uri, 1, 6))));
    }

    [Theory]
    [InlineData("    dependencies { secret { version = \"^1.0.0\", registry = work } }\n", "FLET1516")]
    [InlineData("    registries { work = \"https://user:secret@pkg.example.com\" }\n", "FLET1518")]
    [InlineData("    dependencies { mylib { path = \"../mylib\", version = \"^1.0\" } }\n", "FLET1524")]
    public async Task A_wrong_registry_or_dependency_block_is_diagnosed_in_the_editor(string body, string code)
    {
        (LspTestClient client, _, JsonElement[] diagnostics) = await OpenAsync("project app {\n" + body + "}\n");
        await using LspTestClient owned = client;
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetProperty("code").GetString() == code);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetProperty("message").GetString()!.Contains("secret@", StringComparison.Ordinal));
    }
}
