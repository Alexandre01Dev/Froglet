using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The three defects a blank-config Neovim session found, and nothing else had.
/// </summary>
/// <remarks>
/// All three conspired to make a real Studio project show <b>no diagnostics at all</b> — the
/// editor looked healthy and was completely silent. Each is pinned here so it cannot return.
/// </remarks>
public sealed class ProjectDiagnosticTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-proj-").FullName;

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

    /// <summary>A project whose manifest asks for a module the server's host does not have.</summary>
    private async Task<string> CreateProjectAsync(string script)
    {
        string scripts = Path.Combine(_workspace, "Scripts");
        Directory.CreateDirectory(scripts);

        await File.WriteAllTextAsync(
            Path.Combine(scripts, "froglet.fletproj"), "include std\ninclude core_missing_for_test\n");

        string path = Path.Combine(scripts, "demo.flet");
        await File.WriteAllTextAsync(path, script);
        return path;
    }

    private static JsonObject OpenParams(string uri, string text, int version = 1) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = "froglet",
            ["version"] = version,
            ["text"] = text,
        },
    };

    private static JsonObject ChangeParams(string uri, string text, int version) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version },
        ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = text } },
    };

    [Fact]
    public async Task Diagnostics_come_back_under_the_exact_uri_the_client_sent()
    {
        const string script = "var absent = inconnu\n";
        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        // A URI spelled the way a client may legitimately spell it, rather than the way the
        // server would rebuild it from the path. Rebuilding it looked equivalent and was not:
        // clients match diagnostics to buffers by exact URI, so a rebuilt one silently
        // addressed a buffer nobody had open.
        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(uri, parameters.GetProperty("uri").GetString());
    }

    [Fact]
    public async Task A_manifest_problem_is_shown_on_the_file_the_user_has_open()
    {
        const string script = "var absent = inconnu\n";
        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        JsonElement diagnostic = parameters.GetProperty("diagnostics")[0];

        // Left on the manifest's own URI this was invisible — nobody has froglet.fletproj
        // open — while the script it silences looked perfectly fine.
        Assert.Contains("froglet.fletproj", diagnostic.GetProperty("message").GetString()!);
    }

    [Fact]
    public async Task A_relocated_diagnostic_is_re_anchored_to_the_start_of_the_file()
    {
        // The manifest error carries offsets into the manifest. Applied to the script it
        // underlined whatever happened to sit at that offset — the word "var" in the middle of
        // line 7 of an unrelated function.
        const string script = """
            fun accueillir(héros) {
                var message = héros
                return message
            }

            var principal = accueillir("🐸")
            """;

        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        JsonElement range = parameters.GetProperty("diagnostics")[0].GetProperty("range");

        Assert.Equal(0, range.GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(0, range.GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Relocated_manifest_diagnostics_follow_open_documents_and_cancel_superseded_versions()
    {
        const string brokenSource = "fun f( {\n";
        const string correctedSource = "print(\"corrigé\")\n";
        string path = await CreateProjectAsync(brokenSource);
        string siblingPath = Path.Combine(Path.GetDirectoryName(path)!, "sibling.flet");
        await File.WriteAllTextAsync(siblingPath, "print(\"voisin\")\n");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, brokenSource, version: 1));
        await client.NotifyAsync("textDocument/didChange", ChangeParams(uri, correctedSource, version: 2));

        // The v1 syntax error is superseded before the debounce expires. The manifest error is
        // still real, but it must be reported against the latest buffer and its exact URI.
        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(2, parameters.GetProperty("version").GetInt32());
        JsonElement[] diagnostics = parameters.GetProperty("diagnostics").EnumerateArray().ToArray();
        Assert.Contains(diagnostics, diagnostic => diagnostic.GetProperty("code").GetString() == "FLET1504");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetProperty("code").GetString() == "FLET1103");
        Assert.All(diagnostics, diagnostic =>
        {
            JsonElement start = diagnostic.GetProperty("range").GetProperty("start");
            Assert.Equal(0, start.GetProperty("line").GetInt32());
            Assert.Equal(0, start.GetProperty("character").GetInt32());
        });
        Assert.Contains("froglet.fletproj", diagnostics[0].GetProperty("message").GetString()!);

        // Keep the first buffer open while the sibling is analysed. The relocated manifest
        // finding must be anchored to the sibling's own open snapshot, not published back to the
        // first URI or translated with its coordinates.
        string siblingUri = DocumentUri.FromPath(siblingPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(siblingUri, "print(\"voisin\")\n", version: 7));

        JsonElement sibling = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == siblingUri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(7, sibling.GetProperty("version").GetInt32());
        JsonElement siblingDiagnostic = sibling.GetProperty("diagnostics")[0];
        Assert.Equal("FLET1504", siblingDiagnostic.GetProperty("code").GetString());
        Assert.Equal(0, siblingDiagnostic.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(0, siblingDiagnostic.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task A_broken_manifest_does_not_silence_the_files_own_syntax_errors()
    {
        // Gating analysis on a spotless parse result meant one bad manifest silenced every
        // diagnostic in every file of the project. Syntax is the file's own business.
        const string script = "fun f( {\n";
        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        string[] codes = parameters.GetProperty("diagnostics").EnumerateArray()
            .Select(diagnostic => diagnostic.GetProperty("code").GetString()!)
            .ToArray();

        Assert.Contains("FLET1103", codes);
    }

    [Fact]
    public async Task Editor_features_still_work_inside_a_project_the_host_cannot_satisfy()
    {
        // The manifest cannot be satisfied, but the file itself is fine and everything that
        // reads the tree must keep working.
        const string script = """
            fun accueillir(héros) {
                var message = héros
                return message
            }
            """;

        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement symbols = await client.RequestAsync("textDocument/documentSymbol", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        Assert.Contains(
            "accueillir",
            symbols.EnumerateArray().Select(symbol => symbol.GetProperty("name").GetString()));
    }
}
