using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Hover after a cast and inside a type-pattern arm shows the narrowed type: <c>var e = thing as Enemy</c> is an
/// <c>Enemy</c>, <c>as?</c> an <c>Enemy?</c>, a pattern's binding its type, and the subject variable of the match is
/// that type within the arm.
/// </summary>
public sealed class CastHoverTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-casts-").FullName;

    private const string Source = """
        class Base { var hp: Int = 1; }
        class Enemy extends Base { var dmg: Int = 7; }

        fun describe(thing: Any): Int {
            var direct = thing as Enemy
            var maybe = thing as? Enemy
            if (thing is Base tested) {
                print(tested.hp)
            }
            return match (thing) {
                Enemy found => found.dmg + thing.hp,
                _ => 0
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
    public async Task A_variable_initialized_by_a_cast_has_the_cast_type()
    {
        (LspTestClient client, string uri) = await OpenAsync();
        await using LspTestClient _ = client;

        Assert.Contains("var direct: Enemy", await HoverAsync(client, uri, "var direc"));
        string maybe = await HoverAsync(client, uri, "var mayb");
        Assert.Contains("var maybe: Enemy?", maybe);
    }

    [Fact(Timeout = Timeout)]
    public async Task A_type_pattern_binding_and_an_is_binding_have_the_tested_type()
    {
        (LspTestClient client, string uri) = await OpenAsync();
        await using LspTestClient _ = client;

        Assert.Contains("var found: Enemy", await HoverAsync(client, uri, "=> foun"));
        Assert.Contains("var found: Enemy", await HoverAsync(client, uri, "Enemy foun"));
        Assert.Contains("var tested: Base", await HoverAsync(client, uri, "print(teste"));
    }

    [Fact(Timeout = Timeout)]
    public async Task The_subject_is_narrowed_inside_its_arm_only()
    {
        (LspTestClient client, string uri) = await OpenAsync();
        await using LspTestClient _ = client;

        string inside = await HoverAsync(client, uri, "found.dmg + thin");
        Assert.Contains("parameter thing: Enemy", inside);
        Assert.Contains("Narrowed to `Enemy`", inside);
        Assert.Contains("declared `Any`", inside);

        string outside = await HoverAsync(client, uri, "var direct = thin");
        Assert.Contains("parameter thing: Any", outside);
        Assert.DoesNotContain("Narrowed", outside);
    }

    [Fact(Timeout = Timeout)]
    public async Task Definition_of_a_pattern_binding_is_the_pattern()
    {
        (LspTestClient client, string uri) = await OpenAsync();
        await using LspTestClient _ = client;

        JsonElement definition = await client.RequestAsync(
            "textDocument/definition", PositionParams(uri, After(Source, "=> foun")));
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? definition[0] : definition;
        JsonElement start = location.GetProperty("range").GetProperty("start");
        // The binding `found` of `Enemy found =>`.
        (int expectedLine, int afterBinding) = After(Source, "Enemy found");
        Assert.Equal(expectedLine, start.GetProperty("line").GetInt32());
        Assert.Equal(afterBinding - "found".Length, start.GetProperty("character").GetInt32());
    }

    private const string SmartCasts = """
        class Base { var hp: Int = 1; }
        class Enemy extends Base { var dmg: Int = 7; }

        fun smart(thing: Base): Int {
            if (thing is Enemy) {
                return thing.dmg
            }
            return 0
        }

        fun early(other: Base): Int {
            if (!(other is Enemy)) {
                return 0
            }
            var first = other.dmg
            other = Base()
            return first + other.hp
        }
        """;

    [Fact(Timeout = Timeout)]
    public async Task A_smart_cast_and_a_narrowing_after_an_exit_show_the_narrowed_type()
    {
        (LspTestClient client, string uri) = await OpenAsync(SmartCasts);
        await using LspTestClient _ = client;

        string branch = await HoverAsync(client, uri, "return thin", SmartCasts);
        Assert.Contains("parameter thing: Enemy", branch);
        Assert.Contains("Narrowed to `Enemy` by the test on line 5; declared `Base`.", branch);

        string afterExit = await HoverAsync(client, uri, "var first = othe", SmartCasts);
        Assert.Contains("parameter other: Enemy", afterExit);
        Assert.Contains("by the test on line 12", afterExit);

        // The assignment on line 16 ends it: the next use is the declared type, and the hover says why.
        string afterAssignment = await HoverAsync(client, uri, "first + othe", SmartCasts);
        Assert.Contains("parameter other: Base", afterAssignment);
        Assert.Contains("Not narrowed here by the test on line 12: line 16 assigns it.", afterAssignment);

        string outside = await HoverAsync(client, uri, "if (thin", SmartCasts);
        Assert.Contains("parameter thing: Base", outside);
        Assert.DoesNotContain("Narrowed", outside);
    }

    private Task<(LspTestClient Client, string Uri)> OpenAsync() => OpenAsync(Source);

    private async Task<(LspTestClient Client, string Uri)> OpenAsync(string text)
    {
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(Path.Combine(_workspace, "casts.flet"));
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

        return (client, uri);
    }

    private static async Task<string> HoverAsync(LspTestClient client, string uri, string marker, string? text = null)
    {
        JsonElement hover = await client.RequestAsync("textDocument/hover",
            PositionParams(uri, After(text ?? Source, marker)));
        Assert.Equal(JsonValueKind.Object, hover.ValueKind);
        return hover.GetProperty("contents").GetProperty("value").GetString()!;
    }

    /// <summary>Zero-based line and character of the position just after <paramref name="marker"/>.</summary>
    private static (int Line, int Character) After(string source, string marker)
    {
        int offset = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.True(offset >= marker.Length, $"marker not found: {marker}");

        string before = source[..offset];
        int line = before.Count(character => character == '\n');
        int lineStart = before.LastIndexOf('\n') + 1;
        return (line, offset - lineStart);
    }

    private static JsonObject PositionParams(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };
}
