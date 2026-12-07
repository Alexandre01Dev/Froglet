using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// <c>for (item in x?)</c>, the optional iteration source: hovering the source inside the body shows it narrowed to its
/// non-null type by the same analysis as an <c>if (x != null)</c>, an assignment in the body ends that and the hover says
/// so, and the compiler's FLET1474 for a source that is never null reaches the editor.
/// </summary>
public sealed class OptionalForSourceTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly string _workspace = TempPaths.CreateDirectory("froglet-lsp-optional-for-");

    private const string Source = """
        fun total(prices: Map<String, Int>?): Int {
            var sum = 0
            for (item in prices?) {
                sum += prices[item]
            }
            return sum
        }

        fun reassigned(names: List<String>?) {
            for (name in names?) {
                print(names)
                names = null
            }
        }
        """;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // Nothing useful to do about it in a test teardown.
        }
    }

    [Fact(Timeout = Timeout)]
    public async Task The_source_is_narrowed_inside_the_body_and_not_in_the_header()
    {
        (LspTestClient client, string uri) = await OpenAsync(Source);
        await using LspTestClient _ = client;

        string inside = await HoverAsync(client, uri, "sum += price", Source);
        Assert.Contains("parameter prices: Map<String, Int>", inside);
        Assert.Contains("Narrowed to `Map<String, Int>` by the test on line 3; declared `Map<String, Int>?`.", inside);

        string header = await HoverAsync(client, uri, "for (item in price", Source);
        Assert.DoesNotContain("Narrowed", header);
    }

    [Fact(Timeout = Timeout)]
    public async Task An_assignment_in_the_body_ends_the_narrowing_as_it_does_for_an_if()
    {
        (LspTestClient client, string uri) = await OpenAsync(Source);
        await using LspTestClient _ = client;

        string assigned = await HoverAsync(client, uri, "print(nam", Source);
        Assert.DoesNotContain("Narrowed to", assigned);
        Assert.Contains("Not narrowed here by the test on line 10: line 12 assigns it.", assigned);
    }

    [Fact(Timeout = Timeout)]
    public async Task A_source_that_is_never_null_is_flet1474_in_the_editor()
    {
        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);
        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "never.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri,
            "fun f(items: List<Int>) {\n    for (item in items?) {\n        print(item)\n    }\n}\n"));

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            candidate => candidate.GetProperty("uri").GetString() == uri
                && candidate.GetProperty("diagnostics").GetArrayLength() > 0);
        JsonElement first = parameters.GetProperty("diagnostics")[0];

        Assert.Equal("FLET1474", first.GetProperty("code").GetString());
        Assert.Equal(1, first.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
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

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string text)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);
        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "optional.flet"));
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, text));
        return (client, uri);
    }

    private static async Task<string> HoverAsync(LspTestClient client, string uri, string marker, string text)
    {
        int offset = text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.True(offset >= marker.Length, $"marker not found: {marker}");
        string before = text[..offset];
        int line = before.Count(character => character == '\n');
        int character = offset - (before.LastIndexOf('\n') + 1);
        JsonElement hover = await client.RequestAsync("textDocument/hover", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
        });
        Assert.Equal(JsonValueKind.Object, hover.ValueKind);
        return hover.GetProperty("contents").GetProperty("value").GetString()!;
    }
}
