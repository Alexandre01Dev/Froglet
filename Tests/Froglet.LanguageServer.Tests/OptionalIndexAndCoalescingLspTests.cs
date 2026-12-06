using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class OptionalIndexAndCoalescingLspTests : IDisposable
{
    private const int Timeout = 120_000;
    private readonly string _workspace = TempPaths.CreateDirectory("froglet-lsp-optidx-");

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

    [Fact]
    public async Task Analyzer_and_publisher_preserve_document_uri_when_path_casing_differs()
    {
        string canonicalPath = Path.Combine(_workspace, "casing.flet");
        const string source = """
            fun main(): Void {
                var m: Map<String, Int>? = null;
                m["a"] = 1;
            }
            """;
        File.WriteAllText(canonicalPath, source);

        // Simulate a client URI whose drive letter/segment casing differs from Path.GetFullPath (as on Windows).
        string alternatePath = OperatingSystem.IsWindows()
            ? char.ToLowerInvariant(canonicalPath[0]) + canonicalPath[1..]
            : canonicalPath;
        string alternateUri = DocumentUri.FromPath(alternatePath);

        DocumentStore store = new();
        TextDocumentState document = store.Open(alternateUri, alternatePath, "froglet", 1, source);
        AnalysisResult analysis = new FrogletAnalyzer().Analyze(document, CancellationToken.None);

        Assert.True(analysis.DiagnosticsByFile.ContainsKey(document.FilePath));
        Assert.Contains(analysis.DiagnosticsByFile[document.FilePath], d => d.Code == "FLET1245");

        List<OmniSharp.Extensions.LanguageServer.Protocol.Models.PublishDiagnosticsParams> published = [];
        await using DiagnosticsPublisher publisher = new(store, (parameters, _) =>
        {
            published.Add(parameters);
            return Task.CompletedTask;
        });
        await publisher.PublishAsync(analysis, CancellationToken.None);

        var entry = Assert.Single(published);
        Assert.Equal(alternateUri, entry.Uri.ToString());
        Assert.Equal(1, entry.Version);
        Assert.Contains(entry.Diagnostics, d => d.Code?.String == "FLET1245");
    }

    [Fact(Timeout = Timeout)]
    public async Task Hover_and_completion_understand_optional_indexing_and_narrowing()
    {
        const string source = """
            class Frog {
                var name: String = "Kermit";
                fun croak(): String { return this.name; }
            }

            fun inspect(items: List<String>?, frogs: Map<String, Frog>?): Void {
                var first = items?[0];
                if (first != null) {
                    print(first.length);
                }
                var frog = frogs?["k"];
                print(frogs?["k"]?.name);
                print(items?[0]?.length);
            }
            """;

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string filePath = Path.Combine(_workspace, "inspect.flet");
        File.WriteAllText(filePath, source);
        string uri = DocumentUri.FromPath(filePath);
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

        string declHover = await HoverAsync(client, uri, source, "var firs");
        Assert.Contains("var first: String?", declHover);

        string narrowedHover = await HoverAsync(client, uri, source, "print(firs");
        Assert.Contains("var first: String", narrowedHover);
        Assert.Contains("Narrowed to `String`", narrowedHover);
        Assert.Contains("declared `String?`", narrowedHover);

        string fieldHover = await HoverAsync(client, uri, source, "frogs?[\"k\"]?.nam");
        Assert.Contains("field name: String", fieldHover);

        string nativeHover = await HoverAsync(client, uri, source, "items?[0]?.lengt");
        Assert.Contains("length", nativeHover);

        // Completion after `frogs?["k"]?.` offers Frog's members, and after `items?[0]?.` offers String's members.
        const string completionSource = """
            class Frog {
                var name: String = "Kermit";
                fun croak(): String { return this.name; }
            }

            fun complete(items: List<String>?, frogs: Map<String, Frog>?): Void {
                frogs?["k"]?.
            }
            """;
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 2 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = completionSource } },
        });
        JsonElement frogCompletion = await client.RequestAsync("textDocument/completion",
            PositionParams(uri, After(completionSource, "frogs?[\"k\"]?.")));
        string[] frogLabels = ExtractLabels(frogCompletion);
        Assert.Contains("name", frogLabels);
        Assert.Contains("croak", frogLabels);
        Assert.DoesNotContain("startsWith", frogLabels);

        const string strCompletionSource = """
            fun complete(items: List<String>?): Void {
                items?[0]?.
            }
            """;
        await client.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = 3 },
            ["contentChanges"] = new JsonArray { new JsonObject { ["text"] = strCompletionSource } },
        });
        JsonElement strCompletion = await client.RequestAsync("textDocument/completion",
            PositionParams(uri, After(strCompletionSource, "items?[0]?.")));
        string[] strLabels = ExtractLabels(strCompletion);
        Assert.Contains("length", strLabels);
        Assert.Contains("trim", strLabels);
    }

    [Fact(Timeout = Timeout)]
    public async Task Quick_fix_offers_optional_indexing_for_reads_and_coalescing_but_not_regular_writes()
    {
        const string source = """
            fun demo(items: List<String>?, map: Map<String, String>?): Void {
                print(items[0]);
                map["key"] ??= "fallback";
                map["write"] = "value";
            }
            """;

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string filePath = Path.Combine(_workspace, "fixes.flet");
        File.WriteAllText(filePath, source);
        string uri = DocumentUri.FromPath(filePath);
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

        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            parameters => DocumentUri.Same(parameters.GetProperty("uri").GetString(), uri));
        JsonElement[] diagnostics = published.GetProperty("diagnostics")
            .EnumerateArray().Select(d => d.Clone()).ToArray();
        Assert.Equal(3, diagnostics.Count(d => d.GetProperty("code").GetString() == "FLET1245"));

        // Read `items[0]` (line 1) -> offers `Use optional indexing '?['`.
        JsonElement[] readFixes = await RequestFixesAsync(client, uri, diagnostics[0]);
        JsonElement optReadFix = Assert.Single(readFixes, f => f.GetProperty("title").GetString() == "Use optional indexing '?['");
        string fixedRead = ApplyEdit(source, uri, optReadFix);
        Assert.Contains("items?[0]", fixedRead);

        // Coalescing `map["key"] ??= "fallback"` (line 2) -> offers `Use optional indexing '?['`.
        JsonElement[] coalesceFixes = await RequestFixesAsync(client, uri, diagnostics[1]);
        JsonElement optCoalesceFix = Assert.Single(coalesceFixes, f => f.GetProperty("title").GetString() == "Use optional indexing '?['");
        string fixedCoalesce = ApplyEdit(source, uri, optCoalesceFix);
        Assert.Contains("map?[\"key\"] ??= \"fallback\"", fixedCoalesce);

        // Regular write `map["write"] = "value"` (line 3) -> must NOT offer `Use optional indexing '?['`.
        JsonElement[] writeFixes = await RequestFixesAsync(client, uri, diagnostics[2]);
        Assert.DoesNotContain(writeFixes, f => f.GetProperty("title").GetString() == "Use optional indexing '?['");
    }

    private static async Task<JsonElement[]> RequestFixesAsync(LspTestClient client, string uri, JsonElement diagnostic)
    {
        JsonElement response = await client.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["range"] = JsonNode.Parse(diagnostic.GetProperty("range").GetRawText()),
            ["context"] = new JsonObject
            {
                ["diagnostics"] = new JsonArray(JsonNode.Parse(diagnostic.GetRawText())),
            },
        });
        return response.EnumerateArray().Select(action => action.Clone()).ToArray();
    }

    private static string ApplyEdit(string source, string uri, JsonElement action)
    {
        JsonElement edit = action.GetProperty("edit").GetProperty("changes").GetProperty(uri)[0];
        TextCoordinates coords = new(Froglet.Text.SourceText.From(source, uri), PositionEncoding.Utf16);
        int start = coords.ToOffset(
            edit.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32(),
            edit.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
        int end = coords.ToOffset(
            edit.GetProperty("range").GetProperty("end").GetProperty("line").GetInt32(),
            edit.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32());
        return source[..start] + edit.GetProperty("newText").GetString() + source[end..];
    }

    private static string[] ExtractLabels(JsonElement completion)
    {
        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        return items.EnumerateArray().Select(item => item.GetProperty("label").GetString()!).ToArray();
    }

    private static async Task<string> HoverAsync(LspTestClient client, string uri, string source, string marker)
    {
        JsonElement hover = await client.RequestAsync("textDocument/hover", PositionParams(uri, After(source, marker)));
        Assert.Equal(JsonValueKind.Object, hover.ValueKind);
        return hover.GetProperty("contents").GetProperty("value").GetString()!;
    }

    private static (int Line, int Character) After(string source, string marker)
    {
        int offset = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.True(offset >= marker.Length, $"marker not found: {marker}");
        string before = source[..offset];
        return (before.Count(c => c == '\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };
}
