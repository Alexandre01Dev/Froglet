using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// The shared corpus (LILYFRAME_FLETX_MOSS_PLAN.md A16): Editors/Languages/&lt;id&gt;/corpus/expect.json says, for each
/// file beside it, what language and options it resolves to and which diagnostic codes the server gives it. The same
/// file is read by generate.mjs --check (resolution, in JavaScript) and the Neovim test (filetypes): one corpus for
/// every editor and the server.
/// </summary>
public sealed class LanguageCorpusTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-corpus-").FullName;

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

    private static string LanguagesFolder => Path.Combine(RepositoryLayout.Root, "Editors", "Languages");

    public static IEnumerable<object[]> Corpora() => Directory
        .EnumerateFiles(LanguagesFolder, "expect.json", SearchOption.AllDirectories)
        .Select(path => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)))!)
        .Order(StringComparer.Ordinal)
        .Select(id => new object[] { id });

    private static JsonElement Expectations(string id) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(LanguagesFolder, id, "corpus", "expect.json"))).RootElement;

    [Theory]
    [MemberData(nameof(Corpora))]
    public void Every_corpus_file_resolves_to_its_language_and_options(string id)
    {
        LanguageRegistry registry = LanguageRegistry.Load([(LanguagesFolder, LanguageSource.Builtin)]);

        foreach (JsonProperty file in Expectations(id).GetProperty("files").EnumerateObject())
        {
            ResolvedLanguage? resolved = registry.Resolve(file.Name);
            Assert.True(resolved is not null, $"{id}/corpus/{file.Name} resolves to no language");
            Assert.Equal(file.Value.GetProperty("language").GetString(), resolved.Entry.Id);
            Dictionary<string, string> options = file.Value.GetProperty("options").EnumerateObject()
                .ToDictionary(option => option.Name, option => option.Value.GetString()!);
            Assert.Equal(options.OrderBy(pair => pair.Key), resolved.Options.OrderBy(pair => pair.Key));
        }
    }

    [Theory]
    [MemberData(nameof(Corpora))]
    public async Task Every_corpus_file_gets_the_diagnostic_codes_it_expects(string id)
    {
        string corpus = Path.Combine(LanguagesFolder, id, "corpus");
        foreach (string source in Directory.EnumerateFiles(corpus).Where(path => Path.GetFileName(path) != "expect.json"))
            File.Copy(source, Path.Combine(_workspace, Path.GetFileName(source)));

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        List<string> failures = [];
        foreach (JsonProperty file in Expectations(id).GetProperty("files").EnumerateObject())
        {
            string path = Path.Combine(_workspace, file.Name);
            string uri = DocumentUri.FromPath(path);
            await client.NotifyAsync("textDocument/didOpen", new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["uri"] = uri,
                    ["languageId"] = file.Value.GetProperty("editorLanguage").GetString(),
                    ["version"] = 1,
                    ["text"] = File.ReadAllText(path),
                },
            });
            JsonElement published = await client.WaitForNotificationAsync(
                "textDocument/publishDiagnostics", parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));

            string[] actual = published.GetProperty("diagnostics").EnumerateArray()
                .Select(diagnostic => diagnostic.GetProperty("code").GetString()!)
                .Order(StringComparer.Ordinal)
                .ToArray();
            string[] expected = file.Value.GetProperty("diagnostics").EnumerateArray()
                .Select(code => code.GetString()!)
                .Order(StringComparer.Ordinal)
                .ToArray();
            // A build without LilyFrame's MOSS compiler says so once per file instead of checking it.
            if (actual.SequenceEqual(["FROG2102"]))
                continue;
            if (!actual.SequenceEqual(expected))
            {
                string messages = string.Join(" | ", published.GetProperty("diagnostics").EnumerateArray()
                    .Select(diagnostic => $"{diagnostic.GetProperty("code")}: {diagnostic.GetProperty("message")}"));
                failures.Add($"{file.Name}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}] ({messages})");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
