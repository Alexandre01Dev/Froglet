using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Increment 2, second half: document synchronisation over the real wire.
/// </summary>
/// <remarks>
/// Every assertion here goes through a spawned server process, so what is checked is what an
/// editor would actually get — including that the server believes the buffer over the file.
/// </remarks>
public sealed class DocumentSyncTests
{
    private const string HeroSource = "« héros 🐸 »";

    private static JsonObject TextDocumentItem(string uri, string text, int version = 1) => new()
    {
        ["uri"] = uri,
        ["languageId"] = "froglet",
        ["version"] = version,
        ["text"] = text,
    };

    private static async Task<JsonElement> IntrospectAsync(
        LspTestClient client, string uri, int? line = null, int? character = null)
    {
        JsonObject parameters = new() { ["uri"] = uri };
        if (line is not null && character is not null)
        {
            parameters["line"] = line;
            parameters["character"] = character;
        }

        return await client.RequestAsync("froglet/introspect/document", parameters);
    }

    [Fact]
    public async Task Capabilities_announce_full_text_synchronisation()
    {
        await using LspTestClient client = LspTestClient.Start();

        JsonElement capabilities = await client.InitializeAsync(RepositoryLayout.Root);

        JsonElement sync = capabilities.GetProperty("textDocumentSync");
        // 1 is TextDocumentSyncKind.Full in the protocol.
        Assert.Equal(1, sync.GetProperty("change").GetInt32());
        Assert.True(sync.GetProperty("openClose").GetBoolean());
    }

    [Fact]
    public async Task DidOpen_makes_the_buffer_the_servers_truth()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "jamais-ecrit.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, HeroSource),
        });

        JsonElement state = await IntrospectAsync(client, uri);

        // The file does not exist on disk at all — the server can only know this text from
        // the buffer.
        Assert.True(state.GetProperty("open").GetBoolean());
        Assert.Equal(HeroSource, state.GetProperty("content").GetString());
        Assert.Equal(1, state.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task DidChange_replaces_the_buffer_and_bumps_the_version()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "modifie.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "premier"),
        });

        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 7 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = "second 🐸" } },
        });

        JsonElement state = await IntrospectAsync(client, uri);

        Assert.Equal("second 🐸", state.GetProperty("content").GetString());
        Assert.Equal(7, state.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task An_older_change_does_not_replace_a_newer_buffer_version()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "versions.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "version cinq", version: 5),
        });
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 7 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = "version sept" } },
        });
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 6 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = "ancienne version six" } },
        });

        JsonElement state = await IntrospectAsync(client, uri);

        Assert.Equal(7, state.GetProperty("version").GetInt32());
        Assert.Equal("version sept", state.GetProperty("content").GetString());
    }

    [Fact]
    public async Task DidClose_forgets_the_document()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "ferme.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "quelque chose"),
        });
        Assert.True((await IntrospectAsync(client, uri)).GetProperty("open").GetBoolean());

        await client.NotifyAsync("textDocument/didClose", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        Assert.False((await IntrospectAsync(client, uri)).GetProperty("open").GetBoolean());
    }

    [Fact]
    public async Task Closing_and_reopening_the_same_URI_and_version_uses_the_reopened_snapshot()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "reopen-same-version.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "print(ancien_nom)", version: 1),
        });
        await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => parameters.GetProperty("uri").GetString() == uri
                && parameters.GetProperty("diagnostics").GetArrayLength() > 0);

        await client.NotifyAsync("textDocument/didClose", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });
        await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => parameters.GetProperty("uri").GetString() == uri
                && parameters.GetProperty("diagnostics").GetArrayLength() == 0);

        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "print(nouveau_nom)", version: 1),
        });
        JsonElement reopened = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => parameters.GetProperty("uri").GetString() == uri
                && parameters.GetProperty("diagnostics").GetArrayLength() > 0);

        Assert.Equal(1, reopened.GetProperty("version").GetInt32());
        Assert.Equal(
            "Undefined name 'nouveau_nom'.",
            reopened.GetProperty("diagnostics")[0].GetProperty("message").GetString());
    }

    [Fact]
    public async Task DidSave_leaves_the_buffer_alone()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "sauve.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, "avant"),
        });
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = "apres, non sauvegarde" } },
        });

        await client.NotifyAsync("textDocument/didSave", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
        });

        JsonElement state = await IntrospectAsync(client, uri);
        Assert.Equal("apres, non sauvegarde", state.GetProperty("content").GetString());
    }

    [Fact]
    public async Task An_unsaved_buffer_wins_over_the_file_on_disk()
    {
        string path = Path.Combine(Path.GetTempPath(), $"froglet-{Guid.NewGuid():N}.flet");
        await File.WriteAllTextAsync(path, "ce que le disque contient");

        try
        {
            await using LspTestClient client = LspTestClient.Start();
            await client.InitializeAsync(RepositoryLayout.Root);

            string uri = DocumentUri.FromPath(path);
            await client.NotifyAsync("textDocument/didOpen", new JsonObject
            {
                ["textDocument"] = TextDocumentItem(uri, "ce que l'utilisateur voit"),
            });

            JsonElement state = await IntrospectAsync(client, uri);

            Assert.Equal("ce que l'utilisateur voit", state.GetProperty("content").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Positions_survive_the_round_trip_through_the_protocol()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "heros.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, HeroSource),
        });

        // Character 8 of « héros 🐸 » is the frog, counted in UTF-16 code units.
        JsonElement state = await IntrospectAsync(client, uri, line: 0, character: 8);

        Assert.Equal("utf-16", state.GetProperty("encoding").GetString());
        Assert.Equal("🐸", state.GetProperty("characterAtOffset").GetString());
        Assert.Equal(0, state.GetProperty("roundTripLine").GetInt32());
        Assert.Equal(8, state.GetProperty("roundTripCharacter").GetInt32());
    }

    [Fact]
    public async Task Positions_on_a_later_line_account_for_earlier_accents()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        // If line offsets were counted in UTF-8 bytes anywhere, the accents and the frog on
        // line 0 would push everything on line 1 out of place.
        const string source = "// « héros 🐸 »\nlet réponse = 42\n";
        string uri = DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "deux-lignes.flet"));
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = TextDocumentItem(uri, source),
        });

        JsonElement state = await IntrospectAsync(client, uri, line: 1, character: 4);

        Assert.Equal("r", state.GetProperty("characterAtOffset").GetString());
        Assert.Equal(source.IndexOf("réponse", StringComparison.Ordinal), state.GetProperty("offset").GetInt32());
    }

    [Fact]
    public async Task An_unknown_document_reports_itself_closed_rather_than_failing()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(RepositoryLayout.Root);

        JsonElement state = await IntrospectAsync(
            client, DocumentUri.FromPath(Path.Combine(RepositoryLayout.Root, "inconnu.flet")));

        Assert.False(state.GetProperty("open").GetBoolean());
    }
}
