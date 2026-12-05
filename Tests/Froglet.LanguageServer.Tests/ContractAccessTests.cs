using Froglet.ProjectSystem;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Which <c>.fleti</c> contracts open read-only: the ones the user does not own. Bundled, generated, rendered and
/// installed-package contracts are read-only; a contract that is a source file of the workspace stays editable.
/// </summary>
public sealed class ContractAccessTests : IDisposable
{
    private readonly string _project = Directory.CreateTempSubdirectory("froglet-lsp-access-").FullName;
    private readonly string _bundled = Path.Combine(Path.GetTempPath(), "froglet-lsp-server-under-test", "interfaces");

    public ContractAccessTests()
    {
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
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

    private ContractAccessInfo Classify(string relative) =>
        ContractAccess.Classify(Path.Combine(_project, relative), _bundled);

    [Fact]
    public void Contracts_the_user_does_not_own_are_read_only_with_their_owner()
    {
        Assert.Equal(ContractOwner.Bundled, ContractAccess.Classify(Path.Combine(_bundled, "std.fleti"), _bundled).Owner);
        Assert.Equal(ContractOwner.Generated, Classify(Path.Combine("obj", "Froglet", "interfaces", "core.fleti")).Owner);
        Assert.Equal(ContractOwner.Rendered, Classify(Path.Combine("obj", "Froglet", NativeContractLocator.CacheFolderName, "probe.fleti")).Owner);
        Assert.Equal(ContractOwner.Rendered, ContractAccess.Classify(
            Path.Combine(ContractAccess.RenderedDirectory, "0123456789ab", "probe.fleti"), _bundled).Owner);

        ContractAccessInfo package = Classify(Path.Combine(".frog", "packages", "sensors", "interfaces", "sensors.fleti"));
        Assert.Equal(ContractOwner.Package, package.Owner);
        Assert.Contains("'sensors'", package.Reason);

        foreach (ContractAccessInfo info in new[]
                 {
                     ContractAccess.Classify(Path.Combine(_bundled, "std.fleti"), _bundled),
                     Classify(Path.Combine("obj", "Froglet", "interfaces", "core.fleti")),
                     Classify(Path.Combine(".frog", "packages", "sensors", "sensors.fleti")),
                 })
        {
            Assert.True(info.IsReadOnly);
            Assert.False(string.IsNullOrWhiteSpace(info.Reason));
        }
    }

    [Fact]
    public void A_contract_written_in_the_workspace_stays_editable()
    {
        // A library author's own contract, wherever it sits in the workspace.
        foreach (string relative in new[]
                 {
                     "mine.fleti",
                     Path.Combine("interfaces", "garden.fleti"),
                     Path.Combine("Bundled", "std.core", "interfaces", "std.fleti"),
                     // Folders that merely resemble the read-only ones.
                     Path.Combine("objects", "Froglet", "x.fleti"),
                     Path.Combine("frog", "packages", "x", "x.fleti"),
                 })
        {
            ContractAccessInfo info = Classify(relative);
            Assert.False(info.IsReadOnly, relative);
            Assert.Equal(ContractOwner.User, info.Owner);
        }

        // And Froglet source is never a contract, even under obj/.
        Assert.False(Classify(Path.Combine("obj", "Froglet", "interfaces", "notes.flet")).IsReadOnly);
    }

    /// <summary>
    /// The rendered contracts' folder is this server's own: a fresh random name under the temporary folder, made
    /// atomically, 0700 on Unix; never the fixed, shared <c>&lt;temp&gt;/froglet-lsp</c> it used to be.
    /// </summary>
    [Fact]
    public void The_rendered_folder_is_private_random_and_stable_for_the_process()
    {
        string rendered = ContractAccess.RenderedDirectory;
        Assert.Equal(rendered, ContractAccess.RenderedDirectory);
        Assert.Equal("contracts", Path.GetFileName(rendered));

        string root = Path.GetDirectoryName(rendered)!;
        Assert.True(Directory.Exists(root), root);
        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(root));
        string name = Path.GetFileName(root);
        Assert.StartsWith("froglet-lsp-", name, StringComparison.Ordinal);
        Assert.True(name.Length >= "froglet-lsp-".Length + 6, name);

        // Each folder is new: no two share a name, so none can be one somebody else created first.
        string first = ContractAccess.CreatePrivateTemporaryDirectory("froglet-lsp-test-");
        string second = ContractAccess.CreatePrivateTemporaryDirectory("froglet-lsp-test-");
        try
        {
            Assert.NotEqual(first, second);
            Assert.Empty(Directory.EnumerateFileSystemEntries(first));
            if (!OperatingSystem.IsWindows())
            {
                const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Assert.Equal(Private, File.GetUnixFileMode(root));
                Assert.Equal(Private, File.GetUnixFileMode(first));
            }
        }
        finally
        {
            Directory.Delete(first);
            Directory.Delete(second);
        }
    }

    [Fact]
    public void Both_spellings_of_the_macOS_temporary_folder_are_the_same_folder()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        string rendered = Path.Combine(ContractAccess.RenderedDirectory, "0123456789ab", "probe.fleti");
        string other = rendered.StartsWith("/private/", StringComparison.Ordinal) ? rendered["/private".Length..] : "/private" + rendered;
        Assert.True(ContractAccess.Classify(other, _bundled).IsReadOnly, other);
    }

    [Fact]
    public async Task The_server_announces_and_answers_contract_access()
    {
        string own = Path.Combine(_project, "interfaces", "garden.fleti");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.WriteAllText(own, "module garden;\n\nnative fun bloom(): Int;\n");
        string bundled = Path.Combine(Path.GetDirectoryName(RepositoryLayout.ServerAssemblyPath)!, "interfaces", "std.fleti");

        await using LspTestClient client = LspTestClient.Start();
        JsonElement capabilities = await client.InitializeAsync(_project);
        Assert.True(capabilities.GetProperty("experimental").GetProperty("frogletContractAccess").GetBoolean());

        JsonElement reply = await client.RequestAsync("froglet/contractAccess", new JsonObject
        {
            ["uris"] = new JsonArray(DocumentUri.FromPath(bundled), DocumentUri.FromPath(own), DocumentUri.FromPath(Path.Combine(_project, "main.flet"))),
        });

        JsonElement[] contracts = reply.GetProperty("contracts").EnumerateArray().ToArray();
        Assert.Equal(3, contracts.Length);
        Assert.True(contracts[0].GetProperty("readOnly").GetBoolean());
        Assert.Equal("bundled", contracts[0].GetProperty("owner").GetString());
        Assert.Equal(DocumentUri.FromPath(bundled), contracts[0].GetProperty("uri").GetString());
        Assert.False(contracts[1].GetProperty("readOnly").GetBoolean());
        Assert.Equal("user", contracts[1].GetProperty("owner").GetString());
        Assert.False(contracts[2].GetProperty("readOnly").GetBoolean());
    }

    [Fact]
    public async Task An_edited_contract_buffer_changes_nothing_the_server_navigates_or_analyses()
    {
        string contract = Path.Combine(Path.GetDirectoryName(RepositoryLayout.ServerAssemblyPath)!, "interfaces", "http.fleti");
        string onDisk = File.ReadAllText(contract);
        // `HttpServer()` too: the interface-backed module registers `native init` as the type's constructor.
        const string source = "HttpServer server = HttpServer()\nserver.listen(8080)\n";
        string main = Path.Combine(_project, "main.flet");
        File.WriteAllText(main, source);
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\ninclude http\n");

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);
        string contractUri = DocumentUri.FromPath(contract);
        string mainUri = DocumentUri.FromPath(main);

        // The contract is open in an editor and its buffer is rewritten: lines inserted above everything, `listen`
        // and the HttpServer type deleted. The file on disk is untouched.
        string edited = "// edited\n// in the buffer only\n" + onDisk
            .Replace("native fun listen(", "native fun gone(", StringComparison.Ordinal)
            .Replace("native type HttpServer", "native type Elsewhere", StringComparison.Ordinal);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = contractUri, ["languageId"] = "froglet-interface", ["version"] = 1, ["text"] = edited,
            },
        });
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = mainUri, ["languageId"] = "froglet", ["version"] = 1, ["text"] = source,
            },
        });

        // Analysis still knows HttpServer, its constructor and listen.
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => parameters.GetProperty("uri").GetString() == mainUri);
        Assert.True(published.GetProperty("diagnostics").GetArrayLength() == 0, published.GetProperty("diagnostics").ToString());

        // Navigation still lands on the line the file on disk has.
        int listenLine = onDisk[..onDisk.IndexOf("native fun listen(", StringComparison.Ordinal)].Count(character => character == '\n');
        JsonElement definition = await client.RequestAsync("textDocument/definition", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = mainUri },
            ["position"] = new JsonObject { ["line"] = 1, ["character"] = 9 },
        });
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
        Assert.Equal(contractUri, location.GetProperty("uri").GetString());
        Assert.Equal(listenLine, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        Assert.Equal(onDisk, File.ReadAllText(contract));
    }
}
