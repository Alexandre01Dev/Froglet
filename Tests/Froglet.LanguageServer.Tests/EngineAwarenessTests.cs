using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Increment 7: what a generic language server cannot do.
/// </summary>
/// <remarks>
/// Every test here runs against a real Studio project: <c>Fixtures/first-game</c> is FrogEngine's
/// <c>Examples/StudioProjects/premier-jeu</c> as the Studio wrote it, with its names in English, not a fixture
/// invented for the occasion — the point is that the server understands the project format the engine actually
/// writes.
/// </remarks>
public sealed class EngineAwarenessTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-engine-").FullName;
    private readonly string _projectDirectory;

    public EngineAwarenessTests()
    {
        // first-game carries a .frogscene with named entities and real components.
        string source = Path.Combine(RepositoryLayout.Root, "Tests", "Froglet.LanguageServer.Tests", "Fixtures", "first-game");
        _projectDirectory = Path.Combine(_workspace, "first-game");
        CopyDirectory(source, _projectDirectory);
    }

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

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);

        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);

        foreach (string directory in Directory.GetDirectories(from))
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
    }

    private async Task<(LspTestClient Client, string Uri)> OpenScriptAsync(string source)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_projectDirectory);

        // Inside Scripts/, so the project is discovered by walking upward exactly as a real
        // script's would be.
        string path = Path.Combine(_projectDirectory, "Scripts", "probe.flet");
        string uri = DocumentUri.FromPath(path);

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

    private static string[] Labels(JsonElement completion)
    {
        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        return items.EnumerateArray().Select(item => item.GetProperty("label").GetString()!).ToArray();
    }

    private async Task<string[]> CompleteAsync(string source, string marker)
    {
        (LspTestClient client, string uri) = await OpenScriptAsync(source);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject
            {
                ["line"] = After(source, marker).Line,
                ["character"] = After(source, marker).Character,
            },
        });

        return Labels(completion);
    }

    /// <summary>Entity names the example scene really contains.</summary>
    private string[] SceneEntityNames()
    {
        string scene = Path.Combine(_projectDirectory, "Scenes", "level.frogscene");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(scene));

        return document.RootElement.GetProperty("entities").EnumerateArray()
            .Select(entity => entity.GetProperty("name").GetString()!)
            .ToArray();
    }

    [Fact]
    public void The_example_project_really_has_named_entities()
    {
        // Guards the tests below: if the example ever loses its entities, they would pass
        // vacuously and prove nothing.
        Assert.NotEmpty(SceneEntityNames());
    }

    [Fact]
    public async Task Completion_inside_find_offers_the_scenes_own_entities()
    {
        string[] labels = await CompleteAsync("var e = find(\"\")\n", "var e = find(\"");

        foreach (string entity in SceneEntityNames())
            Assert.Contains(entity, labels);
    }

    [Fact]
    public async Task Completion_inside_find_offers_only_entities_not_keywords()
    {
        string[] labels = await CompleteAsync("var e = find(\"\")\n", "var e = find(\"");

        // A string argument the engine understands has exactly one useful answer.
        Assert.DoesNotContain("class", labels);
        Assert.DoesNotContain("print", labels);
    }

    [Fact]
    public async Task Completion_of_a_component_argument_offers_the_projects_components()
    {
        string[] labels = await CompleteAsync("e.set(\"\", \"\", 1)\n", "e.set(\"");

        // Components the scene file actually uses, in the short form scripts are written with.
        Assert.Contains("TransformComponent", labels);
        Assert.Contains("SpriteComponent", labels);
    }

    [Fact]
    public async Task Completion_of_a_property_argument_narrows_to_the_named_component()
    {
        string[] labels = await CompleteAsync("e.set(\"TransformComponent\", \"\", 1)\n",
            "e.set(\"TransformComponent\", \"");

        Assert.Contains("X", labels);
        Assert.Contains("ScaleY", labels);
        // A property of a different component has no business being offered here.
        Assert.DoesNotContain("Layer", labels);
    }

    [Fact]
    public async Task Completion_of_a_texture_argument_offers_the_projects_assets()
    {
        string assets = Path.Combine(_projectDirectory, "Assets");
        Directory.CreateDirectory(assets);
        await File.WriteAllTextAsync(Path.Combine(assets, "frog.png"), "not really an image");

        string[] labels = await CompleteAsync("var s = createSprite(0, 0, \"\")\n",
            "var s = createSprite(0, 0, \"");

        Assert.Contains("Assets/frog.png", labels);
    }

    [Fact]
    public async Task Ordinary_completion_still_works_outside_an_engine_argument()
    {
        // The engine path must not swallow the general one.
        string[] labels = await CompleteAsync("var x = \n", "var x = ");

        Assert.Contains("fun", labels);
        Assert.Contains("print", labels);
    }

    [Fact]
    public async Task A_missing_asset_raises_a_diagnostic_naming_the_project()
    {
        (LspTestClient client, string uri) = await OpenScriptAsync(
            "var s = createSprite(0, 0, \"Assets/absent.png\")\n");
        await using LspTestClient _ = client;

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        // Searched rather than indexed: the compiler also reports `createSprite` as an
        // undefined name, because the server's host carries only the standard library. That
        // limitation is real and recorded in the handoff; it must not make this test lie.
        JsonElement diagnostic = parameters.GetProperty("diagnostics").EnumerateArray()
            .Single(candidate => candidate.GetProperty("code").GetString() == "FROG2001");

        string message = diagnostic.GetProperty("message").GetString()!;
        Assert.Contains("Assets/absent.png", message);
        Assert.Contains("cannot be found", message);
    }

    [Fact]
    public async Task Deleting_an_asset_makes_the_diagnostic_appear()
    {
        string assets = Path.Combine(_projectDirectory, "Assets");
        Directory.CreateDirectory(assets);
        string asset = Path.Combine(assets, "hero.png");
        await File.WriteAllTextAsync(asset, "not really an image");

        (LspTestClient client, string uri) = await OpenScriptAsync(
            "var s = createSprite(0, 0, \"Assets/hero.png\")\n");
        await using LspTestClient _ = client;

        // The asset exists: no complaint about it. (Other diagnostics may be present — see
        // the note above about the host — so this asserts the absence of ours specifically.)
        JsonElement clean = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", p => p.GetProperty("uri").GetString() == uri);
        Assert.DoesNotContain(
            clean.GetProperty("diagnostics").EnumerateArray(),
            candidate => candidate.GetProperty("code").GetString() == "FROG2001");

        // Now delete it, exactly as someone tidying their project would.
        File.Delete(asset);
        client.DrainNotifications();

        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray
            {
                new JsonObject { ["text"] = "var s = createSprite(0, 0, \"Assets/hero.png\")\n// touched\n" },
            },
        });

        JsonElement broken = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri
                && p.GetProperty("diagnostics").EnumerateArray()
                    .Any(candidate => candidate.GetProperty("code").GetString() == "FROG2001"));

        JsonElement missing = broken.GetProperty("diagnostics").EnumerateArray()
            .Single(candidate => candidate.GetProperty("code").GetString() == "FROG2001");
        Assert.Contains("Assets/hero.png", missing.GetProperty("message").GetString()!);
    }

    [Fact]
    public async Task A_file_outside_any_studio_project_gets_no_engine_completion_and_no_crash()
    {
        string loose = Path.Combine(_workspace, "loose.flet");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(loose);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = "var e = find(\"\")\n",
            },
        });

        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 14 },
        });

        // No project, so nothing engine-specific to offer — and no failure either.
        Assert.Empty(Labels(completion));
    }
}
