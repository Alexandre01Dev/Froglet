using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Opening a folder must never run its code: the language server, started in a hostile folder (see
/// <see cref="HostileProject"/>), analyses every file in it and answers editor requests on them, and the operating
/// system then confirms it started no process and mapped no library or assembly of that folder. Part H of
/// LILLYFRAME_PLAN.md (§7d); the audit is in Docs/froglet/security.md.
/// </summary>
public sealed class HostileProjectTests
{
    /// <summary>
    /// The inspection the next test relies on really sees what a process loads and starts: a test of "nothing was
    /// loaded" that could not see a load would pass blind.
    /// </summary>
    [Fact]
    public void TheInspectionSeesALibraryAnAssemblyAndAChildThisProcessLoadsAndStarts()
    {
        if (!ProcessInspection.IsSupported)
            return;

        string folder = Directory.CreateTempSubdirectory("froglet-inspection-").FullName;
        AssemblyLoadContext? context = null;
        try
        {
            string library = Path.Combine(folder, HostileProject.NativeFileName("canary"));
            File.Copy(HostileProject.LoadableLibrarySource(), library);
            string assembly = Path.Combine(folder, "Canary.dll");
            File.Copy(HostileProject.LoadableAssemblySource(), assembly);

            Assert.Empty(ProcessInspection.MappedFilesInside(Environment.ProcessId, folder)!);

            NativeLibrary.Load(library);
            context = new AssemblyLoadContext("canary", isCollectible: true);
            context.LoadFromAssemblyPath(assembly);

            IReadOnlyList<string> mapped = ProcessInspection.MappedFilesInside(Environment.ProcessId, folder)!;
            Assert.Contains(mapped, path => path.EndsWith(Path.GetFileName(library), StringComparison.Ordinal));
            Assert.Contains(mapped, path => path.EndsWith("Canary.dll", StringComparison.Ordinal));

            using Process child = Process.Start(new ProcessStartInfo("/bin/sleep", "30") { UseShellExecute = false })!;
            try
            {
                Assert.Contains(ProcessInspection.Children(Environment.ProcessId)!,
                    line => line.StartsWith(child.Id + " ", StringComparison.Ordinal));
            }
            finally
            {
                child.Kill();
            }
        }
        finally
        {
            context?.Unload();
        }
    }

    [Fact]
    public async Task OpeningAHostileFolderStartsNothingAndLoadsNothing()
    {
        using HostileProject hostile = HostileProject.Create();
        await using LspTestClient client = LspTestClient.StartIn(hostile.Root);
        await client.InitializeAsync(hostile.Root);

        Dictionary<string, JsonElement> diagnostics = [];
        foreach (string file in hostile.SourceFiles)
        {
            string uri = DocumentUri.FromPath(file);
            string text = await File.ReadAllTextAsync(file);
            await client.NotifyAsync("textDocument/didOpen", new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["uri"] = uri,
                    ["languageId"] = "froglet",
                    ["version"] = 1,
                    ["text"] = text,
                },
            });
            diagnostics[file] = (await client.WaitForNotificationAsync(
                "textDocument/publishDiagnostics",
                parameters => parameters.GetProperty("uri").GetString() == uri)).GetProperty("diagnostics").Clone();
        }

        // Every editor feature, on the lines that name the planted library: hover, definition, references, completion,
        // symbols, semantic tokens, signature help.
        string main = DocumentUri.FromPath(hostile.MainFile);
        foreach ((int line, int character) in new[] { (2, 18), (6, 8), (7, 10), (0, 24) })
        {
            JsonObject position = Position(main, line, character);
            await client.RequestAsync("textDocument/hover", position);
            await client.RequestAsync("textDocument/definition", Position(main, line, character));
            await client.RequestAsync("textDocument/typeDefinition", Position(main, line, character));
            await client.RequestAsync("textDocument/completion", Position(main, line, character));
            await client.RequestAsync("textDocument/signatureHelp", Position(main, line, character));
            JsonObject references = Position(main, line, character);
            references["context"] = new JsonObject { ["includeDeclaration"] = true };
            await client.RequestAsync("textDocument/references", references);
        }
        await client.RequestAsync("textDocument/documentSymbol", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = main } });
        await client.RequestAsync("textDocument/semanticTokens/full", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = main } });

        // The server did look: the externs, the handler and the manifest all came back as diagnostics.
        Assert.Contains(Codes(diagnostics[hostile.MainFile]), code => code.StartsWith("FLET185", StringComparison.Ordinal));
        Assert.Contains("FLET1715", Codes(diagnostics[hostile.PayloadFile]));
        Assert.Contains("FLET1501", Codes(diagnostics[hostile.AssembliesMainFile]));

        // And it did nothing else.
        Assert.Empty(hostile.Markers);
        if (ProcessInspection.IsSupported)
        {
            Assert.Empty(ProcessInspection.Children(client.ProcessId)!);
            IReadOnlyList<string> mapped = ProcessInspection.MappedFilesInside(client.ProcessId, hostile.Root)!;
            Assert.DoesNotContain(mapped, IsCode);
        }
    }

    /// <summary>A file that would mean code from the folder entered the process.</summary>
    private static bool IsCode(string path) =>
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        !Path.HasExtension(path);

    private static IEnumerable<string> Codes(JsonElement diagnostics) =>
        diagnostics.EnumerateArray()
            .Select(diagnostic => diagnostic.TryGetProperty("code", out JsonElement code) ? code.ToString() : "")
            .ToArray();

    private static JsonObject Position(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
    };
}
