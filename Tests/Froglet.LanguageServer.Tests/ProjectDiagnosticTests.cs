using Froglet.ProjectSystem;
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
            Path.Combine(scripts, $"{FletProjectManifest.DefaultFileName}"), "include std\ninclude core_missing_for_test\n");

        string path = Path.Combine(scripts, "demo.flet");
        await File.WriteAllTextAsync(path, script);
        return path;
    }

    private static JsonObject OpenParams(string uri, string text) => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = "froglet",
            ["version"] = 1,
            ["text"] = text,
        },
    };

    [Fact]
    public async Task Diagnostics_come_back_under_the_exact_uri_the_client_sent()
    {
        const string script = "var absent = unknown\n";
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
        const string script = "var absent = unknown\n";
        string path = await CreateProjectAsync(script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, script));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        JsonElement diagnostic = parameters.GetProperty("diagnostics")[0];

        // Left on the manifest's own URI this was invisible — nobody has project.pad
        // open — while the script it silences looked perfectly fine.
        Assert.Contains($"{FletProjectManifest.DefaultFileName}", diagnostic.GetProperty("message").GetString()!);
    }

    [Fact]
    public async Task A_relocated_diagnostic_is_re_anchored_to_the_start_of_the_file()
    {
        // The manifest error carries offsets into the manifest. Applied to the script it
        // underlined whatever happened to sit at that offset — the word "var" in the middle of
        // line 7 of an unrelated function.
        const string script = """
            fun welcome(héros) {
                var message = héros
                return message
            }

            var greeting = welcome("🐸")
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
    public async Task A_manifest_problem_is_anchored_to_each_open_document_and_never_the_manifest_URI()
    {
        const string firstScript = "fun welcome(héros) {\n    return héros\n}\n";
        const string secondScript = "print(\"neighbour\")\n";
        string firstPath = await CreateProjectAsync(firstScript);
        string secondPath = Path.Combine(Path.GetDirectoryName(firstPath)!, "neighbour.flet");
        await File.WriteAllTextAsync(secondPath, secondScript);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string firstUri = DocumentUri.FromPath(firstPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(firstUri, firstScript));
        JsonElement first = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => parameters.GetProperty("uri").GetString() == firstUri
                && parameters.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(1, first.GetProperty("version").GetInt32());
        Assert.Equal(0, first.GetProperty("diagnostics")[0].GetProperty("range")
            .GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(0, first.GetProperty("diagnostics")[0].GetProperty("range")
            .GetProperty("start").GetProperty("character").GetInt32());
        Assert.Equal("FLET1504", first.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Contains($"{FletProjectManifest.DefaultFileName}", first.GetProperty("diagnostics")[0].GetProperty("message").GetString()!);

        // The first file remains open while the second one is analysed under the same manifest.
        string secondUri = DocumentUri.FromPath(secondPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(secondUri, secondScript));
        JsonElement second = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => parameters.GetProperty("uri").GetString() == secondUri
                && parameters.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(1, second.GetProperty("version").GetInt32());
        Assert.Equal("FLET1504", second.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Equal(0, second.GetProperty("diagnostics")[0].GetProperty("range")
            .GetProperty("start").GetProperty("character").GetInt32());

        string manifestUri = DocumentUri.FromPath(Path.Combine(Path.GetDirectoryName(firstPath)!, $"{FletProjectManifest.DefaultFileName}"));
        JsonElement[] notifications = client.GetNotificationHistory("textDocument/publishDiagnostics").ToArray();
        Assert.NotEmpty(notifications);
        Assert.All(notifications, parameters =>
            Assert.Contains(parameters.GetProperty("uri").GetString(), new[] { firstUri, secondUri }));
        Assert.DoesNotContain(notifications, parameters => parameters.GetProperty("uri").GetString() == manifestUri);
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
            fun welcome(héros) {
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
            "welcome",
            symbols.EnumerateArray().Select(symbol => symbol.GetProperty("name").GetString()));
    }
}
