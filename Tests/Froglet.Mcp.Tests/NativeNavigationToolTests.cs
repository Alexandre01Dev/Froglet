using Froglet.ProjectSystem;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Froglet.LanguageServer.Mcp;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// frog_definition and frog_references on natives and packages land where an editor's Ctrl/Cmd-click lands: a
/// native on the declaration line of its <c>.fleti</c> contract, a package's name in the package's real source,
/// and a native's references are the names that resolve to it rather than every name spelled the same.
/// </summary>
/// <remarks>
/// Each project is a fresh temporary folder outside the repository, so the contracts in play are the ones a test
/// writes, or the host's rendered into the project's <c>obj/Froglet/language-server</c>. The assertions read
/// the expected line from whichever contract the answer names, so they hold for a file on disk and a rendered one.
/// </remarks>
public sealed class NativeNavigationToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public NativeNavigationToolTests() => _folder.Write($"{FletProjectManifest.DefaultFileName}", "include std\n");

    public void Dispose() => _folder.Dispose();

    private McpTestClient Client() =>
        McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions { WorkingDirectory = _folder.Path }));

    private static async Task<JsonObject> DefinitionAsync(McpTestClient client, string file, (int Line, int Column) at) =>
        await client.CallToolStructuredAsync("frog_definition", new JsonObject
        {
            ["file"] = file, ["line"] = at.Line, ["column"] = at.Column,
        });

    private static async Task<JsonObject> ReferencesAsync(
        McpTestClient client, string file, (int Line, int Column) at, bool includeDeclaration) =>
        await client.CallToolStructuredAsync("frog_references", new JsonObject
        {
            ["file"] = file, ["line"] = at.Line, ["column"] = at.Column, ["includeDeclaration"] = includeDeclaration,
        });

    /// <summary>The 1-based line and column of the <paramref name="occurrence"/>-th <paramref name="needle"/>.</summary>
    private static (int Line, int Column) Find(string text, string needle, int occurrence = 0)
    {
        int index = -1;
        for (int seen = 0; seen <= occurrence; seen++)
        {
            index = text.IndexOf(needle, index + 1, StringComparison.Ordinal);
            Assert.True(index >= 0, $"'{needle}' #{occurrence} is not in the text");
        }

        int lineStart = index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        return (text[..index].Count(character => character == '\n') + 1, index - lineStart + 1);
    }

    /// <summary>
    /// Where <paramref name="name"/> is declared on the first declaration line of a contract containing
    /// <paramref name="declaration"/>, at or after the line declaring the type <paramref name="inType"/>.
    /// </summary>
    private static (int Line, int Column) DeclarationIn(string contract, string declaration, string name, string? inType = null)
    {
        string[] lines = File.ReadAllLines(contract);
        int start = 0;
        if (inType is not null)
        {
            Regex type = new($@"native type {Regex.Escape(inType)}\b");
            start = Array.FindIndex(lines, line => type.IsMatch(line));
            Assert.True(start >= 0, $"no 'native type {inType}' in {contract}");
        }

        int index = Array.FindIndex(lines, start, line =>
            line.TrimStart().StartsWith("native ", StringComparison.Ordinal) &&
            line.Contains(declaration, StringComparison.Ordinal));
        Assert.True(index >= 0, $"no '{declaration}' in {contract}");
        return (index + 1, lines[index].IndexOf(name, lines[index].IndexOf(declaration, StringComparison.Ordinal), StringComparison.Ordinal) + 1);
    }

    private static void AssertAt(JsonNode? location, string file, (int Line, int Column) expected)
    {
        Assert.NotNull(location);
        Assert.Equal(file, location["file"]!.GetValue<string>());
        Assert.Equal(expected, (location["line"]!.GetValue<int>(), location["column"]!.GetValue<int>()));
    }

    private static JsonObject SingleDefinition(JsonObject result)
    {
        Assert.True(result["found"]!.GetValue<bool>());
        Assert.False(result["ambiguous"]!.GetValue<bool>());
        return (JsonObject)Assert.Single(result["definitions"]!.AsArray())!;
    }

    private static string FileOf(JsonObject location) => location["file"]!.GetValue<string>();

    [Fact]
    public async Task DefinitionOfAStdFunctionOpensItsLineInTheStdContract()
    {
        string text = "print(\"hello\")\nvar n = len(\"abc\")\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await DefinitionAsync(client, "main.flet", Find(text, "print"));
        Assert.Equal("print", result["symbol"]!.GetValue<string>());
        Assert.Null(result["library"]);
        JsonObject print = SingleDefinition(result);
        string contract = FileOf(print);
        Assert.Equal("std.fleti", Path.GetFileName(contract));
        Assert.True(File.Exists(contract), contract);
        Assert.Equal("contract", print["origin"]!.GetValue<string>());
        Assert.Equal("std", print["native"]!["module"]!.GetValue<string>());
        Assert.Equal("function", print["native"]!["kind"]!.GetValue<string>());
        Assert.Equal("print", print["native"]!["name"]!.GetValue<string>());
        AssertAt(print, contract, DeclarationIn(contract, "native fun print(", "print"));
        Assert.Contains("native fun print(", print["lineText"]!.GetValue<string>());

        JsonObject len = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "len(")));
        AssertAt(len, contract, DeclarationIn(contract, "native fun len(", "len"));
    }

    [Fact]
    public async Task ANativeNoContractFileDeclaresOpensARenderedReadOnlyCopyInTheProject()
    {
        string text = "print(1)\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject print = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "print")));

        // Nothing above a temporary folder declares std, and the MCP server ships no contracts beside itself.
        Assert.True(print["rendered"]!.GetValue<bool>());
        Assert.Equal(_folder.Full("obj/Froglet/language-server/std.fleti"), FileOf(print));
        Assert.True(File.GetAttributes(FileOf(print)).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public async Task DefinitionOfAListMemberOpensListNotTheOtherTypesDeclaringIt()
    {
        string text =
            "List<Int> numbers = [1, 2]\n" +
            "numbers.add(3)\n" +
            "var names = [\"a\"]\n" +
            "names.add(\"b\")\n" +
            "var size = numbers.length\n" +
            "Set<Int> seen = Set<Int>()\n" +
            "seen.add(1)\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        // Typed by its annotation, then by a list literal.
        JsonObject annotated = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "add", 0)));
        string contract = FileOf(annotated);
        (int, int) listAdd = DeclarationIn(contract, "native fun add(", "add", inType: "List");
        AssertAt(annotated, contract, listAdd);
        Assert.Equal("member", annotated["native"]!["kind"]!.GetValue<string>());
        Assert.Equal("List", annotated["native"]!["type"]!.GetValue<string>());
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "add", 1))), contract, listAdd);

        // A property, then a Set: the receiver decides.
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "length"))),
            contract, DeclarationIn(contract, "length", "length", inType: "List"));
        JsonObject setAdd = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "add", 2)));
        AssertAt(setAdd, contract, DeclarationIn(contract, "native fun add(", "add", inType: "Set"));
        Assert.Equal("Set", setAdd["native"]!["type"]!.GetValue<string>());

        // The type in the annotation opens the type itself.
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "List"))),
            contract, DeclarationIn(contract, "native type List", "List"));
    }

    [Fact]
    public async Task AMemberWhoseReceiverIsUntypedListsEveryNativeTypeDeclaringIt()
    {
        string text = "fun fill(items) {\n    items.add(1)\n}\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await DefinitionAsync(client, "main.flet", Find(text, "add"));

        Assert.True(result["ambiguous"]!.GetValue<bool>());
        JsonArray candidates = result["definitions"]!.AsArray();
        Assert.True(candidates.Count >= 2, $"expected several candidates, got {candidates.Count}");
        string contract = FileOf((JsonObject)candidates[0]!);
        Assert.All(candidates, candidate => Assert.Equal("contract", candidate!["origin"]!.GetValue<string>()));
        Assert.Contains(candidates, candidate =>
            candidate!["line"]!.GetValue<int>() == DeclarationIn(contract, "native fun add(", "add", inType: "List").Line);
    }

    [Fact]
    public async Task ALocalDeclarationShadowsTheNativeOfThatName()
    {
        string text = "fun print(value) {\n    return value\n}\nprint(1)\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject local = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "print", 1)));

        Assert.Equal("local", local["origin"]!.GetValue<string>());
        AssertAt(local, _folder.Full("main.flet"), Find(text, "print", 0));
        Assert.Null(local["native"]);
    }

    [Fact]
    public async Task APackageWrittenInFrogletOpensItsRealSource()
    {
        string package = _folder.Write(".frog/packages/json/json.flet",
            "export fun quote(value: String): String {\n    return value\n}\n\n" +
            "export fun field(name: String, value: String): String {\n    return quote(name) + value\n}\n");
        string format = _folder.Write(".frog/packages/json/json/format.flet",
            "export fun object(first: String): String {\n    return first\n}\n");
        _folder.Write($".frog/packages/json/{FletProjectManifest.DefaultFileName}", "name json\nversion 1.0.0\n");
        // A project file declaring the same name must not win over the import.
        _folder.Write("other.flet", "fun field(a, b) {\n    return a\n}\n");
        string text =
            "import json.{field};\n" +
            "import json.format.{object};\n" +
            "var report = object(field(\"city\", \"Lyon\"))\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        string packageText = File.ReadAllText(package);

        // The use, then the imported name itself.
        JsonObject use = SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "field", 1)));
        Assert.Equal("import", use["origin"]!.GetValue<string>());
        AssertAt(use, package, Find(packageText, "field"));
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "field", 0))),
            package, Find(packageText, "field"));

        // A sub-module's export, and the module path of the import.
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "object", 1))),
            format, Find(File.ReadAllText(format), "object"));
        AssertAt(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "format"))), format, (1, 1));
    }

    [Fact]
    public async Task HttpTypesConstructorsAndMembersOpenTheProjectsHttpContract()
    {
        // What a project whose build generated its contracts has; frog mcp's own host registers std only.
        string contract = _folder.Write("obj/Froglet/interfaces/http.fleti",
            File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Bundled", "std.http", "interfaces", "http.fleti")));
        string text =
            "HttpServer server = HttpServer()\n" +
            "server.listen(8080)\n";
        _folder.Write("server.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject type = SingleDefinition(await DefinitionAsync(client, "server.flet", Find(text, "HttpServer", 0)));
        AssertAt(type, contract, DeclarationIn(contract, "native type HttpServer", "HttpServer"));
        Assert.Equal("std.http", type["native"]!["module"]!.GetValue<string>());
        Assert.Null(type["rendered"]);

        JsonObject constructor = SingleDefinition(await DefinitionAsync(client, "server.flet", Find(text, "HttpServer", 1)));
        AssertAt(constructor, contract, DeclarationIn(contract, "native init(", "init", inType: "HttpServer"));
        Assert.Equal("constructor", constructor["native"]!["kind"]!.GetValue<string>());

        AssertAt(SingleDefinition(await DefinitionAsync(client, "server.flet", Find(text, "listen"))),
            contract, DeclarationIn(contract, "native fun listen(", "listen", inType: "HttpServer"));
    }

    [Fact]
    public async Task ReferencesOfANativeAreTheNamesThatResolveToIt()
    {
        string other = _folder.Write("other.flet", "fun greet() {\n    print(\"hi\")\n}\n");
        string text =
            "print(\"hello\")\n" +
            "List<Int> numbers = []\n" +
            "numbers.add(1)\n" +
            "Set<Int> seen = Set<Int>()\n" +
            "seen.add(2)\n";
        string main = _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        string contract = FileOf(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "print"))));

        // print: its contract declaration first, then both files' calls.
        JsonObject prints = await ReferencesAsync(client, "main.flet", Find(text, "print"), includeDeclaration: true);
        Assert.Equal("resolution", prints["matchedBy"]!.GetValue<string>());
        Assert.Equal("print", prints["native"]!["name"]!.GetValue<string>());
        Assert.Equal(3, prints["count"]!.GetValue<int>());
        JsonArray printHits = prints["references"]!.AsArray();
        AssertAt(printHits[0], contract, DeclarationIn(contract, "native fun print(", "print"));
        Assert.Equal([main, other], printHits.Skip(1).Select(hit => hit!["file"]!.GetValue<string>()).Order().ToArray());

        // List.add: the List's call only, never the Set's add.
        JsonObject adds = await ReferencesAsync(client, "main.flet", Find(text, "add", 0), includeDeclaration: false);
        Assert.Equal("List", adds["native"]!["type"]!.GetValue<string>());
        AssertAt(Assert.Single(adds["references"]!.AsArray()), main, Find(text, "add", 0));

        JsonObject withDeclaration = await ReferencesAsync(client, "main.flet", Find(text, "add", 0), includeDeclaration: true);
        Assert.Equal(2, withDeclaration["count"]!.GetValue<int>());
        AssertAt(withDeclaration["references"]![0], contract, DeclarationIn(contract, "native fun add(", "add", inType: "List"));
    }

    [Fact]
    public async Task ReferencesFromAContractDeclarationListItsUses()
    {
        string other = _folder.Write("other.flet", "fun greet() {\n    print(\"hi\")\n}\n");
        string text =
            "print(\"hello\")\n" +
            "List<Int> numbers = []\n" +
            "numbers.add(1)\n" +
            "Set<Int> seen = Set<Int>()\n" +
            "seen.add(2)\n";
        string main = _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        // Where frog_definition sends an agent is where the agent asks next.
        string contract = FileOf(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "print"))));

        (int, int) printDeclaration = DeclarationIn(contract, "native fun print(", "print");
        JsonObject prints = await ReferencesAsync(client, contract, printDeclaration, includeDeclaration: true);
        Assert.Equal("resolution", prints["matchedBy"]!.GetValue<string>());
        Assert.Equal(3, prints["count"]!.GetValue<int>());
        AssertAt(prints["references"]![0], contract, printDeclaration);
        Assert.Contains(prints["references"]!.AsArray(), hit => hit!["file"]!.GetValue<string>() == other);

        JsonObject adds = await ReferencesAsync(client, contract,
            DeclarationIn(contract, "native fun add(", "add", inType: "List"), includeDeclaration: false);
        AssertAt(Assert.Single(adds["references"]!.AsArray()), main, Find(text, "add", 0));
    }

    [Fact]
    public async Task DefinitionInsideAContractOpensATypeNamedInASignature()
    {
        string text = "var evens = range(0, 10, 2)\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();
        string contract = FileOf(SingleDefinition(await DefinitionAsync(client, "main.flet", Find(text, "range"))));

        string[] lines = File.ReadAllLines(contract);
        int range = Array.FindIndex(lines, line => line.Contains("native fun range(", StringComparison.Ordinal));
        Assert.True(range >= 0, $"no range in {contract}");
        int returned = lines[range].LastIndexOf("List", StringComparison.Ordinal);
        Assert.True(returned >= 0, lines[range]);

        JsonObject list = SingleDefinition(await DefinitionAsync(client, contract, (range + 1, returned + 2)));
        Assert.Equal("List", list["native"]!["name"]!.GetValue<string>());
        AssertAt(list, contract, DeclarationIn(contract, "native type List", "List"));
    }

    [Fact]
    public async Task AProjectNameIsStillMatchedByName()
    {
        _folder.Write("game/math.flet", "export fun isOdd(value: Int): Bool {\n    return value % 2 != 0\n}\n");
        string text = "import game.math.isOdd\nprint(isOdd(3))\n";
        _folder.Write("main.flet", text);
        await using McpTestClient client = Client();
        await client.InitializeAsync();

        JsonObject result = await ReferencesAsync(client, "main.flet", Find(text, "isOdd", 1), includeDeclaration: true);

        Assert.Equal("name", result["matchedBy"]!.GetValue<string>());
        Assert.Null(result["native"]);
        // The declaration and the call; the import's path is not a use.
        Assert.Equal([_folder.Full("game/math.flet"), _folder.Full("main.flet")],
            result["references"]!.AsArray().Select(hit => hit!["file"]!.GetValue<string>()).Order().ToArray());
    }
}
