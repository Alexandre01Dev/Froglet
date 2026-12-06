using Froglet.ProjectSystem;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Ctrl/Cmd-click on a native — go to definition, peek, go to type definition — opens its declaration in the
/// <c>.fleti</c> contract that declares it; a package written in Froglet opens its real source; and
/// find-references works from inside a contract.
/// </summary>
/// <remarks>
/// Driven over stdio like a real editor. Each project is a fresh temporary folder, so the only contracts in
/// play are the ones a test writes plus the first-party ones bundled beside the server.
/// </remarks>
public sealed class NativeNavigationTests : IDisposable
{
    private readonly string _project = Directory.CreateTempSubdirectory("froglet-lsp-native-").FullName;

    public NativeNavigationTests()
    {
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\n");
    }

    public void Dispose()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(_project, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_project, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    /// <summary>The contracts the server ships beside itself — what a fresh project's natives open.</summary>
    private static string BundledContract(string name) =>
        Path.Combine(Path.GetDirectoryName(RepositoryLayout.ServerAssemblyPath)!, "interfaces", name);

    private string Write(string relative, string content)
    {
        string path = Path.Combine(_project, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static JsonObject OpenParams(string uri, string text, string languageId = "froglet") => new()
    {
        ["textDocument"] = new JsonObject
        {
            ["uri"] = uri,
            ["languageId"] = languageId,
            ["version"] = 1,
            ["text"] = text,
        },
    };

    private static JsonObject At(string uri, (int Line, int Character) position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };

    private static JsonObject ReferencesAt(string uri, (int Line, int Character) position, bool includeDeclaration)
    {
        JsonObject parameters = At(uri, position);
        parameters["context"] = new JsonObject { ["includeDeclaration"] = includeDeclaration };
        return parameters;
    }

    /// <summary>The line and column of the <paramref name="occurrence"/>-th <paramref name="needle"/>, plus <paramref name="delta"/> columns.</summary>
    private static (int Line, int Character) Find(string text, string needle, int occurrence = 0, int delta = 0)
    {
        int index = -1;
        for (int seen = 0; seen <= occurrence; seen++)
        {
            index = text.IndexOf(needle, index + 1, StringComparison.Ordinal);
            Assert.True(index >= 0, $"'{needle}' (occurrence {occurrence}) is not in the text.");
        }

        string before = text[..index];
        int line = before.Count(character => character == '\n');
        int column = index - (before.LastIndexOf('\n') + 1);
        return (line, column + delta);
    }

    /// <summary>Where a declaration's name sits in a contract, searched after an anchor such as <c>native type List {</c>.</summary>
    private static (int Line, int Character) DeclarationIn(string path, string declaration, string name, string? after = null)
    {
        string text = File.ReadAllText(path);
        int from = after is null ? 0 : text.IndexOf(after, StringComparison.Ordinal);
        Assert.True(from >= 0, $"'{after}' is not in {path}.");
        int index = text.IndexOf(declaration, from, StringComparison.Ordinal);
        Assert.True(index >= 0, $"'{declaration}' is not in {path}.");
        index = text.IndexOf(name, index, StringComparison.Ordinal);

        string before = text[..index];
        return (before.Count(character => character == '\n'), index - (before.LastIndexOf('\n') + 1));
    }

    private static List<JsonElement> Locations(JsonElement result) => result.ValueKind switch
    {
        JsonValueKind.Array => result.EnumerateArray().ToList(),
        JsonValueKind.Object => [result],
        _ => [],
    };

    private static void AssertAt(JsonElement location, string path, (int Line, int Character) start)
    {
        Assert.Equal(DocumentUri.FromPath(path), location.GetProperty("uri").GetString());
        JsonElement range = location.GetProperty("range").GetProperty("start");
        Assert.Equal(start.Line, range.GetProperty("line").GetInt32());
        Assert.Equal(start.Character, range.GetProperty("character").GetInt32());
    }

    private async Task<(LspTestClient Client, string Uri, string Text)> OpenAsync(string relative, string text)
    {
        string path = Write(relative, text);
        LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);
        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(uri, text));
        return (client, uri, text);
    }

    [Fact]
    public async Task Definition_on_a_std_function_opens_its_line_in_the_std_contract()
    {
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", "print(\"hello\")\nvar n = len(\"abc\")\n");
        await using LspTestClient owned = client;
        string contract = BundledContract("std.fleti");

        JsonElement print = await client.RequestAsync("textDocument/definition", At(uri, Find(text, "print", delta: 2)));
        AssertAt(Assert.Single(Locations(print)), contract, DeclarationIn(contract, "native fun print(", "print"));

        JsonElement len = await client.RequestAsync("textDocument/definition", At(uri, Find(text, "len(")));
        AssertAt(Assert.Single(Locations(len)), contract, DeclarationIn(contract, "native fun len(", "len"));
    }

    [Fact]
    public async Task Definition_on_a_List_member_opens_List_not_the_other_types_declaring_it()
    {
        const string source =
            "List<Int> numbers = [1, 2]\n" +
            "numbers.add(3)\n" +
            "var names = [\"a\"]\n" +
            "names.add(\"b\")\n" +
            "var size = numbers.length\n" +
            "Set<Int> seen = Set<Int>()\n" +
            "seen.add(1)\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;
        string contract = BundledContract("std.fleti");
        (int, int) listAdd = DeclarationIn(contract, "native fun add(", "add", after: "native type List {");

        // Typed by its annotation, then by a list literal.
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "add", 0))))),
            contract, listAdd);
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "add", 1))))),
            contract, listAdd);

        // A property, and a Set: the receiver decides.
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "length"))))),
            contract, DeclarationIn(contract, "native property length:", "length", after: "native type List {"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "add", 2))))),
            contract, DeclarationIn(contract, "native fun add(", "add", after: "native type Set {"));

        // The type in the annotation opens the type itself.
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "List"))))),
            contract, DeclarationIn(contract, "native type List", "List"));
    }

    [Fact]
    public async Task A_member_whose_receiver_is_untyped_lists_every_native_type_declaring_it()
    {
        (LspTestClient client, string uri, string text) =
            await OpenAsync("main.flet", "fun fill(items) {\n    items.add(1)\n}\n");
        await using LspTestClient owned = client;
        string contract = BundledContract("std.fleti");

        List<JsonElement> candidates = Locations(
            await client.RequestAsync("textDocument/definition", At(uri, Find(text, "add"))));

        Assert.True(candidates.Count >= 2, $"expected several candidates, got {candidates.Count}");
        Assert.All(candidates, location => Assert.Equal(DocumentUri.FromPath(contract), location.GetProperty("uri").GetString()));
        Assert.Contains(candidates, location =>
            location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32() ==
            DeclarationIn(contract, "native fun add(", "add", after: "native type List {").Line);
    }

    [Fact]
    public async Task A_project_class_member_is_not_taken_for_the_one_native_member_of_that_name()
    {
        // Only HttpServer declares a native `listen`; a typed receiver of the project's own class must still open
        // the project's method, whichever file declares it.
        string socket = Write("socket.flet", "class Socket {\n    fun listen(port) {\n        return port\n    }\n}\n");
        const string source =
            "Socket socket = Socket()\n" +
            "socket.listen(9000)\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "listen"))))),
            socket, Find(File.ReadAllText(socket), "listen"));
    }

    [Fact]
    public async Task Http_types_constructors_and_members_open_the_http_contract()
    {
        const string source =
            "HttpServer server = HttpServer()\n" +
            "server.listen(8080)\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("server.flet", source);
        await using LspTestClient owned = client;
        string contract = BundledContract("http.fleti");

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "HttpServer", 0))))),
            contract, DeclarationIn(contract, "native type HttpServer", "HttpServer"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "HttpServer", 1))))),
            contract, DeclarationIn(contract, "native init(", "init", after: "native type HttpServer"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "listen"))))),
            contract, DeclarationIn(contract, "native fun listen(", "listen", after: "native type HttpServer"));
    }

    [Fact]
    public async Task Type_definition_opens_the_native_type_of_a_variable_or_a_call()
    {
        const string source =
            "var evens = range(0, 10, 2)\n" +
            "print(evens)\n" +
            "var label = \"frog\"\n" +
            "print(label)\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;
        string contract = BundledContract("std.fleti");

        Assert.True(client.InitializeResult.GetProperty("capabilities").TryGetProperty("typeDefinitionProvider", out _),
            "the server must advertise go-to-type-definition");

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/typeDefinition", At(uri, Find(text, "evens", 1))))),
            contract, DeclarationIn(contract, "native type List", "List"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/typeDefinition", At(uri, Find(text, "range"))))),
            contract, DeclarationIn(contract, "native type List", "List"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/typeDefinition", At(uri, Find(text, "label", 1))))),
            contract, DeclarationIn(contract, "native type String", "String"));
    }

    [Fact]
    public async Task A_host_module_opens_the_projects_generated_contract_events_included()
    {
        string generated = Write(Path.Combine("obj", "Froglet", "interfaces", "noise.fleti"),
            "module noise;\n\n" +
            "/// Returns a smooth random value.\n" +
            "native fun wobble(x: Float): Float;\n\n" +
            "/// Fired every frame.\n" +
            "native event noise.tick(dt: Float);\n\n" +
            "native type Wave {\n" +
            "    native property amplitude: Float;\n" +
            "}\n");
        const string source =
            "var w = wobble(1.0)\n" +
            "on noise.tick(dt: Float) {\n" +
            "    print(dt)\n" +
            "}\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "wobble"))))),
            generated, DeclarationIn(generated, "native fun wobble(", "wobble"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "tick"))))),
            generated, DeclarationIn(generated, "native event noise.tick(", "noise.tick"));
    }

    [Fact]
    public async Task Two_contracts_declaring_one_module_neither_silence_the_file_nor_split_navigation()
    {
        // A repository root sees both copies, as FrogEngine's own root sees Froglet/Interfaces and
        // Editors/VSCode/interfaces: registering both used to make the host refuse to build.
        const string contract = "module twin;\n\nnative fun twinValue(): Int;\n";
        string first = Write(Path.Combine("Editors", "VSCode", "interfaces", "twin.fleti"), contract);
        Write(Path.Combine("Froglet", "Interfaces", "twin.fleti"), contract);
        Write($"{FletProjectManifest.DefaultFileName}", "include std\ninclude twin\n");
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", "var v = twinValue()\nprint(missing)\n");
        await using LspTestClient owned = client;

        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => parameters.GetProperty("uri").GetString() == uri);
        string[] messages = published.GetProperty("diagnostics").EnumerateArray()
            .Select(diagnostic => diagnostic.GetProperty("message").GetString() ?? string.Empty).ToArray();
        Assert.True(messages.Length == 1 && messages[0].Contains("missing"), string.Join(" | ", messages));

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "twinValue"))))),
            first, DeclarationIn(first, "native fun twinValue(", "twinValue"));
    }

    [Fact]
    public async Task An_installed_package_contract_is_registered_and_opened()
    {
        string shipped = Write(Path.Combine(".frog", "packages", "sensors", "interfaces", "sensors.fleti"),
            "module sensors;\n\n/// Degrees Celsius.\nnative fun temperature(): Float;\n");
        Write(Path.Combine(".frog", "packages", "sensors", $"{FletProjectManifest.DefaultFileName}"), "name sensors\nversion 1.0.0\n");
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", "var t = temperature()\n");
        await using LspTestClient owned = client;

        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "temperature"))))),
            shipped, DeclarationIn(shipped, "native fun temperature(", "temperature"));

        JsonElement hover = await client.RequestAsync("textDocument/hover", At(uri, Find(text, "temperature")));
        Assert.Contains("temperature", hover.GetProperty("contents").GetProperty("value").GetString());
    }

    [Fact]
    public async Task A_package_written_in_Froglet_opens_its_real_source()
    {
        string package = Write(Path.Combine(".frog", "packages", "json", "json.flet"),
            "export fun quote(value: String): String {\n    return value\n}\n\n" +
            "export fun field(name: String, value: String): String {\n    return quote(name) + value\n}\n");
        string format = Write(Path.Combine(".frog", "packages", "json", "json", "format.flet"),
            "export fun object(first: String): String {\n    return first\n}\n");
        Write(Path.Combine(".frog", "packages", "json", $"{FletProjectManifest.DefaultFileName}"), "name json\nversion 1.0.0\n");
        // A project file declaring the same name must not win over the import.
        Write("other.flet", "fun field(a, b) {\n    return a\n}\n");
        const string source =
            "import json.{field};\n" +
            "import json.format.{object};\n" +
            "var report = object(field(\"city\", \"Lyon\"))\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;
        string packageText = File.ReadAllText(package);

        // The use, then the imported name itself.
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "field", 1))))),
            package, Find(packageText, "field"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "field", 0))))),
            package, Find(packageText, "field"));

        // A sub-module's export, and the module path of the import.
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "object", 1))))),
            format, Find(File.ReadAllText(format), "object"));
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(uri, Find(text, "format"))))),
            format, (0, 0));
    }

    [Fact]
    public async Task Find_references_from_a_contract_declaration_lists_the_workspace_uses()
    {
        string other = Write("other.flet", "fun greet() {\n    print(\"hi\")\n}\n");
        const string source =
            "print(\"hello\")\n" +
            "List<Int> numbers = []\n" +
            "numbers.add(1)\n" +
            "Set<Int> seen = Set<Int>()\n" +
            "seen.add(2)\n";
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", source);
        await using LspTestClient owned = client;
        string contract = BundledContract("std.fleti");
        string contractText = File.ReadAllText(contract);
        string contractUri = DocumentUri.FromPath(contract);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(contractUri, contractText, "froglet-interface"));

        // From `native fun print`: both files' calls, and the declaration first when asked for.
        List<JsonElement> prints = Locations(await client.RequestAsync("textDocument/references",
            ReferencesAt(contractUri, DeclarationIn(contract, "native fun print(", "print"), includeDeclaration: true)));
        AssertAt(prints[0], contract, DeclarationIn(contract, "native fun print(", "print"));
        Assert.Contains(prints, location => location.GetProperty("uri").GetString() == uri);
        Assert.Contains(prints, location => location.GetProperty("uri").GetString() == DocumentUri.FromPath(other));
        Assert.Equal(3, prints.Count);

        // From List.add: the List's call only, not the Set's.
        List<JsonElement> adds = Locations(await client.RequestAsync("textDocument/references",
            ReferencesAt(contractUri, DeclarationIn(contract, "native fun add(", "add", after: "native type List {"), includeDeclaration: false)));
        AssertAt(Assert.Single(adds), Path.Combine(_project, "main.flet"), Find(text, "add", 0));

        // The same answer starting from the use.
        List<JsonElement> fromUse = Locations(await client.RequestAsync("textDocument/references",
            ReferencesAt(uri, Find(text, "add", 0), includeDeclaration: true)));
        Assert.Equal(2, fromUse.Count);
        AssertAt(fromUse[0], contract, DeclarationIn(contract, "native fun add(", "add", after: "native type List {"));
    }

    [Fact]
    public async Task An_opened_contract_is_a_read_only_document_not_Froglet_source()
    {
        (LspTestClient client, _, _) = await OpenAsync("main.flet", "print(1)\n");
        await using LspTestClient owned = client;
        string contract = BundledContract("http.fleti");
        string contractText = File.ReadAllText(contract);
        string contractUri = DocumentUri.FromPath(contract);
        await client.NotifyAsync("textDocument/didOpen", OpenParams(contractUri, contractText, "froglet-interface"));

        // No Froglet syntax errors on `native fun …`.
        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => parameters.GetProperty("uri").GetString() == contractUri);
        Assert.Equal(0, published.GetProperty("diagnostics").GetArrayLength());

        // The outline comes from the contract reader: module, types, members.
        JsonElement symbols = await client.RequestAsync("textDocument/documentSymbol", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = contractUri },
        });
        JsonElement module = Assert.Single(symbols.EnumerateArray());
        Assert.Equal("std.http", module.GetProperty("name").GetString());
        JsonElement server = module.GetProperty("children").EnumerateArray()
            .Single(symbol => symbol.GetProperty("name").GetString() == "HttpServer");
        Assert.Contains(server.GetProperty("children").EnumerateArray(), member => member.GetProperty("name").GetString() == "listen");

        // A type named in a signature opens that type's declaration, here in the same contract.
        (int, int) inSignature = Find(contractText, "HttpResponse): Void", delta: 2);
        AssertAt(Assert.Single(Locations(await client.RequestAsync("textDocument/definition", At(contractUri, inSignature)))),
            contract, DeclarationIn(contract, "native type HttpResponse", "HttpResponse"));

        // Rename is refused with a reason rather than editing a contract.
        (int Line, int Character) listen = DeclarationIn(contract, "native fun listen(", "listen");
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RequestAsync("textDocument/rename", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = contractUri },
                ["position"] = new JsonObject { ["line"] = listen.Line, ["character"] = listen.Character },
                ["newName"] = "serve",
            }));
        Assert.Contains("read-only", refused.Message);
    }

    [Fact]
    public async Task Renaming_a_native_from_Froglet_code_is_refused()
    {
        (LspTestClient client, string uri, string text) = await OpenAsync("main.flet", "print(1)\nprint(2)\n");
        await using LspTestClient owned = client;

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RequestAsync("textDocument/rename", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri },
                ["position"] = new JsonObject { ["line"] = 0, ["character"] = 2 },
                ["newName"] = "show",
            }));
        Assert.Contains("native module 'std'", refused.Message);
        Assert.StartsWith("print", text);
    }
}
