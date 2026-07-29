using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Resolution across the whole project, not just the open file.
/// </summary>
/// <remarks>
/// This is what unblocked the plugin migrations. <c>Editors/PARITY.md</c> listed cross-file
/// definition, references and rename as the reason the existing plugins' own indexes could not
/// be deleted: the server was strictly worse at those three, so removing them would have lost
/// a capability.
/// </remarks>
public sealed class CrossFileTests : IDisposable
{
    private readonly string _project = Directory.CreateTempSubdirectory("froglet-lsp-cross-").FullName;

    public CrossFileTests()
    {
        File.WriteAllText(Path.Combine(_project, "froglet.fletproj"), "include std\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_project, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    private string Write(string name, string content)
    {
        string path = Path.Combine(_project, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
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

    private static JsonObject At(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
    };

    [Fact]
    public async Task Definition_jumps_into_another_file()
    {
        string library = Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        const string main = "var message = saluer(\"héros\")\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        // On `saluer`, which is declared in the other file entirely.
        JsonElement definition = await client.RequestAsync("textDocument/definition", At(uri, 0, 16));

        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
        Assert.Equal(DocumentUri.FromPath(library), location.GetProperty("uri").GetString());
        Assert.Equal(0, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(4, location.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task A_local_declaration_still_wins_over_one_in_another_file()
    {
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        const string main = "fun saluer(x) {\n    return x\n}\nvar m = saluer(1)\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        JsonElement definition = await client.RequestAsync("textDocument/definition", At(uri, 3, 10));
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;

        // Shadowing is the user's intent; jumping to the other file would be confidently wrong.
        Assert.Equal(uri, location.GetProperty("uri").GetString());
        Assert.Equal(0, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task References_span_every_file_of_the_project()
    {
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        Write("autre.flet", "var a = saluer(1)\nvar b = saluer(2)\n");
        const string main = "var message = saluer(\"héros\")\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        JsonElement references = await client.RequestAsync("textDocument/references", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 16 },
            ["context"] = new JsonObject { ["includeDeclaration"] = true },
        });

        // One declaration plus three uses, spread over three files.
        Assert.Equal(4, references.GetArrayLength());

        string[] files = references.EnumerateArray()
            .Select(reference => Path.GetFileName(DocumentUri.ToPath(reference.GetProperty("uri").GetString()!)))
            .Distinct()
            .Order()
            .ToArray();

        Assert.Equal(["autre.flet", "bibliotheque.flet", "principal.flet"], files);
    }

    [Fact]
    public async Task Rename_edits_every_file_at_once()
    {
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        Write("autre.flet", "var a = saluer(1)\n");
        const string main = "var message = saluer(\"héros\")\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        JsonElement edit = await client.RequestAsync("textDocument/rename", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 16 },
            ["newName"] = "accueillir",
        });

        JsonElement changes = edit.GetProperty("changes");

        // A rename that touched three files and reported one would leave the project half
        // renamed and compiling nowhere.
        Assert.Equal(3, changes.EnumerateObject().Count());
        Assert.All(
            changes.EnumerateObject().SelectMany(file => file.Value.EnumerateArray()),
            change => Assert.Equal("accueillir", change.GetProperty("newText").GetString()));
    }

    [Fact]
    public async Task An_unsaved_buffer_is_searched_instead_of_its_saved_version()
    {
        // The file on disk does not mention `saluer` at all. The buffer does. A rename that
        // read the disk would leave that use behind and break the project.
        string otherPath = Write("autre.flet", "var rien = 0\n");
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        const string main = "var message = saluer(1)\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string otherUri = DocumentUri.FromPath(otherPath);
        await client.NotifyAsync("textDocument/didOpen",
            OpenParams(otherUri, "var rien = 0\nvar tardif = saluer(9)\n"));

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        JsonElement references = await client.RequestAsync("textDocument/references", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 16 },
            ["context"] = new JsonObject { ["includeDeclaration"] = true },
        });

        string[] files = references.EnumerateArray()
            .Select(reference => Path.GetFileName(DocumentUri.ToPath(reference.GetProperty("uri").GetString()!)))
            .Distinct()
            .Order()
            .ToArray();

        Assert.Contains("autre.flet", files);
    }

    [Fact]
    public async Task A_change_to_an_open_buffer_is_seen_immediately()
    {
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        string otherPath = Write("autre.flet", "var rien = 0\n");
        const string main = "var message = saluer(1)\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string otherUri = DocumentUri.FromPath(otherPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(otherUri, "var rien = 0\n"));

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        // Type a new use into the other buffer, then ask straight away.
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = otherUri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray
            {
                new JsonObject { ["text"] = "var rien = 0\nvar frais = saluer(3)\n" },
            },
        });

        JsonElement references = await client.RequestAsync("textDocument/references", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 16 },
            ["context"] = new JsonObject { ["includeDeclaration"] = true },
        });

        // Caching by write time would have missed this: the file on disk never changed.
        Assert.Contains(
            "autre.flet",
            references.EnumerateArray()
                .Select(r => Path.GetFileName(DocumentUri.ToPath(r.GetProperty("uri").GetString()!))));
    }

    [Fact]
    public async Task Build_output_is_not_indexed()
    {
        Write(Path.Combine("obj", "genere.flet"), "fun saluer(x) {\n    return x\n}\n");
        Write("bibliotheque.flet", "fun saluer(nom) {\n    return nom\n}\n");
        const string main = "var message = saluer(1)\n";
        string mainPath = Write("principal.flet", main);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);

        string uri = DocumentUri.FromPath(mainPath);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, main));

        JsonElement definition = await client.RequestAsync("textDocument/definition", At(uri, 0, 16));
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;

        // Landing in build output would be a bad answer to a good question.
        Assert.Equal(
            "bibliotheque.flet",
            Path.GetFileName(DocumentUri.ToPath(location.GetProperty("uri").GetString()!)));
    }
}
