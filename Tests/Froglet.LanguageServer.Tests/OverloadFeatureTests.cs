using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Overloads and named constructors in the editor (FROGLET_SPEC.md §10): signature help lists every overload and
/// marks the one the arguments select; hover and go to definition follow that overload.
/// </summary>
public sealed class OverloadFeatureTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-overloads-").FullName;

    private const string Sample = """
        class Point {
            var x: Int = 0
            var y: Int = 0
            init() {}
            init(x: Int, y: Int) { this.x = x; this.y = y; }
            init polar(radius: Int, quarter: Int) { this.x = radius; }
            init polar(label: String) { this.x = 1; }
            fun move(dx: Int): Int { return dx; }
            fun move(label: String): Int { return 0; }
        }

        fun describe(value: Int): String { return "int"; }
        fun describe(value: String): String { return "string"; }

        var name: String = "frog"
        var a = describe(1)
        var b = describe(name)
        var p = Point.polar("north")
        var q = Point(3, 4)
        var moved = q.move("left")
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
    public async Task Signature_help_lists_every_overload_and_marks_the_active_one()
    {
        const string source = Sample + "\nvar c = describe(\"x\", ";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(source, "var c = describe(\"x")));

        JsonElement signatures = help.GetProperty("signatures");
        Assert.Equal(2, signatures.GetArrayLength());
        Assert.Equal("describe(value: Int): String", signatures[0].GetProperty("label").GetString());
        Assert.Equal("describe(value: String): String", signatures[1].GetProperty("label").GetString());
        // A String literal selects the second overload.
        Assert.Equal(1, help.GetProperty("activeSignature").GetInt32());
    }

    [Fact(Timeout = Timeout)]
    public async Task Signature_help_follows_a_typed_variable()
    {
        const string source = Sample + "\nvar c = describe(name";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(source, "var c = describe(name")));

        Assert.Equal(1, help.GetProperty("activeSignature").GetInt32());
    }

    [Fact(Timeout = Timeout)]
    public async Task Signature_help_lists_the_unnamed_constructors_of_a_class()
    {
        const string source = Sample + "\nvar r = Point(1, ";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(source, "var r = Point(1, ")));
        Assert.Equal(["Point()", "Point(x: Int, y: Int)"],
            help.GetProperty("signatures").EnumerateArray().Select(signature => signature.GetProperty("label").GetString()));
        // Two arguments rule out init().
        Assert.Equal(1, help.GetProperty("activeSignature").GetInt32());
        Assert.Equal(1, help.GetProperty("activeParameter").GetInt32());
    }

    [Fact(Timeout = Timeout)]
    public async Task Signature_help_lists_the_overloads_of_a_named_constructor()
    {
        const string source = Sample + "\nvar s = Point.polar(";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement help = await client.RequestAsync(
            "textDocument/signatureHelp", PositionParams(uri, After(source, "var s = Point.polar(")));
        Assert.Equal(["Point.polar(radius: Int, quarter: Int)", "Point.polar(label: String)"],
            help.GetProperty("signatures").EnumerateArray().Select(signature => signature.GetProperty("label").GetString()));
    }

    [Fact(Timeout = Timeout)]
    public async Task Definition_goes_to_the_overload_the_call_reaches()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        Assert.Equal(Line(Sample, "fun describe(value: Int)"),
            await DefinitionLineAsync(client, uri, After(Sample, "var a = descr")));
        Assert.Equal(Line(Sample, "fun describe(value: String)"),
            await DefinitionLineAsync(client, uri, After(Sample, "var b = descr")));
        Assert.Equal(Line(Sample, "init polar(label: String)"),
            await DefinitionLineAsync(client, uri, After(Sample, "var p = Point.pol")));
        Assert.Equal(Line(Sample, "fun move(label: String)"),
            await DefinitionLineAsync(client, uri, After(Sample, "var moved = q.mo")));
    }

    [Fact(Timeout = Timeout)]
    public async Task Hover_describes_the_overload_the_call_reaches()
    {
        (LspTestClient client, string uri) = await OpenAsync(Sample);
        await using LspTestClient _ = client;

        JsonElement hover = await client.RequestAsync(
            "textDocument/hover", PositionParams(uri, After(Sample, "var b = descr")));

        string markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("describe(value: String): String", markdown);
        Assert.Contains("2 overloads", markdown);
    }

    [Fact(Timeout = Timeout)]
    public async Task Completion_offers_an_overloaded_name_once()
    {
        const string source = Sample + "\nvar c = descr";
        (LspTestClient client, string uri) = await OpenAsync(source);
        await using LspTestClient _ = client;

        JsonElement completion = await client.RequestAsync(
            "textDocument/completion", PositionParams(uri, After(source, "var c = descr")));
        JsonElement items = completion.ValueKind == JsonValueKind.Array ? completion : completion.GetProperty("items");
        JsonElement[] describe = items.EnumerateArray()
            .Where(item => item.GetProperty("label").GetString() == "describe")
            .ToArray();
        JsonElement entry = Assert.Single(describe);
        Assert.Contains("+1 overload", entry.GetProperty("detail").GetString());
    }

    // ---------------------------------------------------------------------------------------------------

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string source)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "overloads.flet"));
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

    private static async Task<int> DefinitionLineAsync(LspTestClient client, string uri, (int Line, int Character) at)
    {
        JsonElement definition = await client.RequestAsync("textDocument/definition", PositionParams(uri, at));
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
        JsonElement range = location.TryGetProperty("range", out JsonElement direct)
            ? direct
            : location.GetProperty("targetSelectionRange");
        return range.GetProperty("start").GetProperty("line").GetInt32();
    }

    private static int Line(string source, string marker) =>
        source[..source.IndexOf(marker, StringComparison.Ordinal)].Count(character => character == '\n');

    private static (int Line, int Character) After(string source, string marker)
    {
        int offset = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        string before = source[..offset];
        return (before.Count(c => c == '\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };
}
