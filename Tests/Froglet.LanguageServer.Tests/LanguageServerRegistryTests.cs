using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The registry through the protocol (LILYFRAME_FLETX_MOSS_PLAN.md §4.2–4.3): <c>froglet/languages</c> returns it,
/// each document gets the analyzer and options its name says (a <c>.web.flet</c> compiled for the web, std.dom known,
/// MOSS checked by LilyFrame's compiler), and a language package placed in the workspace is claimed and coloured
/// without any editor knowing it.
/// </summary>
public sealed class LanguageServerRegistryTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-registry-").FullName;
    private readonly ITestOutputHelper _output;

    public LanguageServerRegistryTests(ITestOutputHelper output) => _output = output;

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

    private static JsonObject OpenParams(string uri, string languageId, string text) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = languageId,
            ["version"] = 1,
            ["text"] = text,
        },
    };

    private static async Task<string[]> DiagnosticCodesAsync(LspTestClient client, string path, string languageId)
    {
        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, languageId, File.ReadAllText(path)));
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));
        return published.GetProperty("diagnostics").EnumerateArray()
            .Select(diagnostic => diagnostic.GetProperty("code").GetString()!)
            .ToArray();
    }

    private static string Messages(JsonElement published) =>
        string.Join(" | ", published.GetProperty("diagnostics").EnumerateArray()
            .Select(diagnostic => $"{diagnostic.GetProperty("code")}: {diagnostic.GetProperty("message")}"));

    private string Write(string relative, string text)
    {
        string path = Path.Combine(_workspace, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task Froglet_languages_returns_the_registry_and_is_announced()
    {
        await using LspTestClient client = LspTestClient.Start();
        JsonElement capabilities = await client.InitializeAsync(_workspace);

        Assert.True(capabilities.GetProperty("experimental").GetProperty("frogletLanguages").GetBoolean());

        JsonElement result = await client.RequestAsync("froglet/languages", new JsonObject());
        Assert.Equal(1, result.GetProperty("schemaVersion").GetInt32());

        Dictionary<string, JsonElement> byId = result.GetProperty("languages").EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("id").GetString()!);
        Assert.Contains("froglet", byId.Keys);
        Assert.Contains("moss", byId.Keys);
        Assert.Contains("fletx", byId.Keys);

        JsonElement web = byId["froglet-web"];
        Assert.Equal("variant", web.GetProperty("kind").GetString());
        Assert.Equal("froglet", web.GetProperty("base").GetString());
        Assert.Equal("froglet", web.GetProperty("editorLanguage").GetString());
        Assert.Equal("froglet", web.GetProperty("analyzer").GetString());
        Assert.Equal("web", web.GetProperty("options").GetProperty("target").GetString());
        Assert.Contains("*.web.flet", web.GetProperty("match").GetProperty("patterns").EnumerateArray()
            .Select(pattern => pattern.GetString()));

        Assert.Equal("fletx", byId["fletx"].GetProperty("editorLanguage").GetString());
        Assert.Equal("froglet-project", byId["froglet-project"].GetProperty("analyzer").GetString());
        Assert.Equal("builtin", byId["moss"].GetProperty("source").GetString());

        string[] legend = result.GetProperty("tokenTypes").EnumerateArray().Select(type => type.GetString()!).ToArray();
        Assert.Equal("keyword", legend[0]);
        Assert.Contains("styleName", legend);
        Assert.Contains("comment", legend);
        Assert.Empty(result.GetProperty("problems").EnumerateArray());
    }

    [Fact]
    public async Task A_web_file_is_compiled_for_the_web_and_its_native_twin_for_native()
    {
        Write("keys.flet", "export fun shortcut(): String { return \"Ctrl+S\"; }\n");
        Write("keys.web.flet", "export fun shortcut(): String { return \"web\"; }\nexport fun webOnly(): String { return \"web\"; }\n");
        const string page = "include keys as keys;\n\nexport fun main() {\n    print(keys.webOnly());\n}\n";
        string web = Write("page.web.flet", page);
        string native = Write("page.native.flet", page);
        string plain = Write("page.flet", page);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        // keys.web.flet replaces keys.flet for the web target only: webOnly exists there and nowhere else.
        Assert.Empty(await DiagnosticCodesAsync(client, web, "froglet"));
        Assert.NotEmpty(await DiagnosticCodesAsync(client, native, "froglet"));
        Assert.NotEmpty(await DiagnosticCodesAsync(client, plain, "froglet"));
    }

    [Fact]
    public async Task A_web_file_gets_the_web_builds_own_refusals()
    {
        const string source = "export fun bump(ref value: Int) {\n    value = value + 1;\n}\n";
        string web = Write("refs.web.flet", source);
        string native = Write("refs.flet", source);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string[] webCodes = await DiagnosticCodesAsync(client, web, "froglet");
        Assert.Contains(webCodes, code => code.StartsWith("FLETJS", StringComparison.Ordinal));
        Assert.Empty(await DiagnosticCodesAsync(client, native, "froglet"));
    }

    [Fact]
    public async Task Std_dom_and_std_json_are_known_to_every_file()
    {
        string path = Write("logic.flet", """
            include std.dom;
            include std.json as json;

            fun count() {
                const list = document.getElementById("list");
                print(list.childElementCount);
            }
            """);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "froglet", File.ReadAllText(path)));
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));

        Assert.True(published.GetProperty("diagnostics").GetArrayLength() == 0, Messages(published));
    }

    [Fact]
    public async Task A_fletx_file_is_analysed_as_froglet_and_says_its_markup_is_not_there_yet()
    {
        string path = Write("Card.fletx", "export fun title(): String { return 1; }\n");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string[] codes = await DiagnosticCodesAsync(client, path, "fletx");

        Assert.Contains("FROG2101", codes);
        // Still Froglet underneath: the type error is found.
        Assert.True(codes.Length >= 2, string.Join(", ", codes));
    }

    [Fact]
    public async Task A_moss_file_gets_moss_diagnostics_and_no_froglet_ones()
    {
        string path = Write("app.moss", "style card {\n    colour: #ff0000;\n}\n");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string[] codes = await DiagnosticCodesAsync(client, path, "moss");

        Assert.DoesNotContain(codes, code => code.StartsWith("FLET", StringComparison.Ordinal));
        Assert.True(codes.SequenceEqual(["LF1101"]) || codes.SequenceEqual(["FROG2102"]), string.Join(", ", codes));
    }

    [Fact]
    public async Task A_moss_file_answers_hover_completion_and_semantic_tokens()
    {
        const string source = "tokens {\n    color.text: #1d1d1f;\n}\n\nstyle card {\n    color: color.text;\n    \n}\n";
        string path = Write("app.moss", source);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);
        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "moss", source));
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));
        if (published.GetProperty("diagnostics").EnumerateArray()
            .Any(diagnostic => diagnostic.GetProperty("code").GetString() == "FROG2102"))
        {
            _output.WriteLine("This build of the server has no MOSS compiler (no LilyFrame tree): nothing more to check.");
            return;
        }
        Assert.True(published.GetProperty("diagnostics").GetArrayLength() == 0, Messages(published));

        // Hover on the token reference in `color: color.text;` (line 5).
        JsonElement hover = await client.RequestAsync("textDocument/hover", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 5, ["character"] = 14 },
        });
        string markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("#1d1d1f", markdown);

        // Completion on the empty line of the style (line 6): properties and states.
        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 6, ["character"] = 4 },
        });
        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        string[] labels = items.EnumerateArray().Select(item => item.GetProperty("label").GetString()!).ToArray();
        Assert.Contains("color", labels);
        Assert.Contains(":hover", labels);

        JsonElement tokens = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });
        Assert.NotEmpty(tokens.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task A_language_package_in_the_workspace_is_claimed_and_coloured_without_any_editor_knowing_it()
    {
        Write(".froglet/languages/toy/language.json", """
            {
              "schemaVersion": 1,
              "id": "toy",
              "kind": "language",
              "displayName": "Toy",
              "match": { "extensions": [".toy"] },
              "analyzer": "declarative",
              "semanticTokenTypes": [ { "id": "toyRune", "superType": "keyword", "description": "A rune." } ],
              "lexical": { "keywords": ["when", "then"], "lineComment": "#" }
            }
            """);
        string story = Write("story.toy", "when it rains # a comment\nthen sing\n");

        await using LspTestClient client = LspTestClient.Start();
        JsonElement capabilities = await client.InitializeAsync(_workspace);

        // The package was read before the capabilities were announced: its files and its token type are in them.
        JsonElement semantic = capabilities.GetProperty("semanticTokensProvider");
        string[] legend = semantic.GetProperty("legend").GetProperty("tokenTypes").EnumerateArray()
            .Select(type => type.GetString()!).ToArray();
        Assert.Contains("toyRune", legend);
        if (semantic.TryGetProperty("documentSelector", out JsonElement selector) && selector.ValueKind == JsonValueKind.Array)
        {
            Assert.Contains("**/*.toy", selector.EnumerateArray()
                .Select(filter => filter.TryGetProperty("pattern", out JsonElement pattern) ? pattern.GetString() : null));
        }

        JsonElement languages = await client.RequestAsync("froglet/languages", new JsonObject());
        JsonElement toy = languages.GetProperty("languages").EnumerateArray()
            .Single(entry => entry.GetProperty("id").GetString() == "toy");
        Assert.Equal("workspace", toy.GetProperty("source").GetString());
        Assert.Equal("declarative", toy.GetProperty("analyzer").GetString());

        // The editor knows nothing of .toy (plaintext); the server still colours it.
        string uri = DocumentUri.FromPath(story);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, "plaintext", File.ReadAllText(story)));
        await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));
        JsonElement tokens = await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });
        int[] data = tokens.GetProperty("data").EnumerateArray().Select(value => value.GetInt32()).ToArray();
        int keyword = Array.IndexOf(legend, "keyword");
        int comment = Array.IndexOf(legend, "comment");
        // when (keyword), # a comment (comment), then (keyword).
        Assert.Equal(3 * 5, data.Length);
        Assert.Equal([keyword, comment, keyword], [data[3], data[8], data[13]]);
    }

    [Fact]
    public async Task A_folder_given_on_the_command_line_adds_its_languages()
    {
        string packages = Path.Combine(_workspace, "packages");
        Write("packages/toy/language.json", """
            { "schemaVersion": 1, "id": "toy", "kind": "language", "displayName": "Toy",
              "match": { "extensions": [".toy"] }, "analyzer": "declarative" }
            """);

        await using LspTestClient client = LspTestClient.Start("--languages", packages);
        await client.InitializeAsync(Path.Combine(_workspace, "elsewhere"));

        JsonElement languages = await client.RequestAsync("froglet/languages", new JsonObject());
        JsonElement toy = languages.GetProperty("languages").EnumerateArray()
            .Single(entry => entry.GetProperty("id").GetString() == "toy");
        Assert.Equal("configured", toy.GetProperty("source").GetString());
    }
}
