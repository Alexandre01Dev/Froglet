using Froglet.ProjectSystem;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Reading the engine's generated <c>.fleti</c> declarations.
/// </summary>
/// <remarks>
/// This is what stopped a Studio project being one long red underline: the compiler asks the
/// host whether a name exists, and the host knew only the standard library.
/// </remarks>
public sealed class InterfaceFileTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("froglet-lsp-fleti-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // Teardown has nothing better to do.
        }
    }

    private static string CoreInterfacePath => Path.Combine(
        RepositoryLayout.Root, "Editors", "VSCode", "interfaces", "core.fleti");

    [Fact]
    public void Its_patterns_run_in_bounded_time()
    {
        foreach (Type owner in new[] { typeof(InterfaceFileReader), typeof(Froglet.LanguageServer.Registry.LanguageManifest),
                     typeof(Froglet.LanguageServer.Registry.FileNamePattern) })
        {
            System.Text.RegularExpressions.Regex[] patterns = owner
                .GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Where(field => field.FieldType == typeof(System.Text.RegularExpressions.Regex))
                .Select(field => (System.Text.RegularExpressions.Regex)field.GetValue(null)!)
                .ToArray();
            Assert.NotEmpty(patterns);
            Assert.All(patterns, pattern => Assert.True(
                (pattern.Options & System.Text.RegularExpressions.RegexOptions.NonBacktracking) != 0 ||
                pattern.MatchTimeout != System.Text.RegularExpressions.Regex.InfiniteMatchTimeout,
                $"{owner.Name}: {pattern} is unbounded."));
        }
    }

    [Fact]
    public void A_line_that_stalls_a_pattern_is_skipped_not_thrown()
    {
        System.Text.RegularExpressions.Regex catastrophic = new("^(a+)+$", System.Text.RegularExpressions.RegexOptions.None,
            TimeSpan.FromMilliseconds(20));
        System.Text.RegularExpressions.Match match = InterfaceFileReader.MatchLine(catastrophic, new string('a', 64) + "!");
        Assert.False(match.Success);
        Assert.True(InterfaceFileReader.MatchLine(catastrophic, "aaa").Success);
    }

    [Fact]
    public void The_real_core_interface_file_parses()
    {
        InterfaceModule? module = InterfaceFileReader.Read(CoreInterfacePath);

        Assert.NotNull(module);
        Assert.Equal("core", module.ModuleName);

        LibraryEntry? createSprite = module.Globals
            .FirstOrDefault(entry => entry.Name == "createSprite");

        Assert.NotNull(createSprite);
        Assert.Equal(LibraryEntryKind.Function, createSprite.Kind);
        Assert.Contains("texture", createSprite.Signature);
        // The doc comment above the declaration becomes hover documentation.
        Assert.Contains("sprite", createSprite.Summary!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Standard_interface_reader_preserves_all_current_declarations_and_signatures(bool windowsLineEndings)
    {
        string path = Path.Combine(RepositoryLayout.Root, "Bundled", "std.core", "interfaces", "std.fleti");
        string source = File.ReadAllText(path).Replace("\r\n", "\n");
        if (windowsLineEndings)
        {
            source = source.Replace("\n", "\r\n");
        }
        InterfaceModule parsed = InterfaceFileReader.Parse(source, "unexpected");
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null)).Build();
        IReadOnlyList<NativeFunctionDescriptor> functions = host.GetFunctionsForModule("std");
        IReadOnlyList<NativeTypeDescriptor> types = host.GetTypesForModule("std");
        IReadOnlyList<NativeMemberDescriptor> members = host.GetMembersForModule("std");

        Assert.Equal("std", parsed.ModuleName);
        LibraryEntry print = Assert.Single(parsed.Globals, item => item.Name == "print");
        Assert.StartsWith("Writes values to the host output separated by spaces.", print.Summary);
        Assert.DoesNotContain("Library version:", print.Summary!);
        Assert.DoesNotContain("Froglet API:", print.Summary!);
        Assert.Equal(functions.Where(item => !item.IsConstructor).Select(item => item.Signature)
                .Order(StringComparer.Ordinal),
            parsed.Globals.Where(item => item.Kind == LibraryEntryKind.Function).Select(item => item.Signature)
                .Order(StringComparer.Ordinal));
        Assert.Equal(types.Select(item => item.Name).Order(StringComparer.Ordinal),
            parsed.Globals.Where(item => item.Kind == LibraryEntryKind.Type).Select(item => item.Name)
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(parsed.Globals, item => item.Kind == LibraryEntryKind.Event);
        Assert.Empty(host.GetEventsForModule("std"));
        // std's only constructors are the two of std.workers, which Worker.spawn and WorkerChannel<T>(…) compile to.
        Assert.Equal([FletTypeFacts.Worker, FletTypeFacts.WorkerChannel],
            functions.Where(item => item.IsConstructor).Select(item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal(members.Select(item => (item.TypeName, item.Name, item.Signature,
                    Kind: item.Kind == NativeMemberKind.Property ? LibraryEntryKind.Property : LibraryEntryKind.Method))
                .OrderBy(item => item.TypeName, StringComparer.Ordinal).ThenBy(item => item.Name, StringComparer.Ordinal),
            parsed.MembersByType.SelectMany(pair => pair.Value.Where(item => item.Name != "init").Select(item =>
                    (TypeName: pair.Key, item.Name, item.Signature, item.Kind)))
                .OrderBy(item => item.TypeName, StringComparer.Ordinal).ThenBy(item => item.Name, StringComparer.Ordinal));
        // The reader lists a constructor as a member named init; std's are exactly those two.
        Assert.Equal([FletTypeFacts.Worker, FletTypeFacts.WorkerChannel],
            parsed.MembersByType.Where(pair => pair.Value.Any(item => item.Name == "init")).Select(pair => pair.Key)
                .Order(StringComparer.Ordinal));
        // The server reader does not expose version, safety, writable, ref or variadic metadata as
        // typed fields. The renderer/descriptor equality test covers those facts without pretending
        // this reader can round-trip them.
    }

    [Fact]
    public void Optional_parameters_are_read_as_optional()
    {
        // `texture?: Any` must lift the maximum arity without lifting the minimum, otherwise
        // a perfectly ordinary createSprite(x, y) becomes an arity error.
        InterfaceModule module = InterfaceFileReader.Parse(
            "module probe;\nnative fun f(a: Int, b?: Int): Void;\n", "probe");

        LibraryEntry entry = module.Globals.Single(candidate => candidate.Name == "f");
        Assert.Contains("b?", entry.Signature);
    }

    [Fact]
    public void A_parameter_of_function_type_keeps_its_commas()
    {
        // Splitting on every comma read `get(path, handler: fun(HttpRequest, HttpResponse): Void)` as three
        // parameters, and the old `[^)]*` did not even match the line: `server.get` did not exist.
        InterfaceModule module = InterfaceFileReader.Parse(
            File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Bundled", "std.http", "interfaces", "http.fleti")), "http");

        IReadOnlyList<InterfaceParameter> get = module.ParametersByName["HttpServer.get"];
        Assert.Equal(["path", "handler"], get.Select(parameter => parameter.Name));
        Assert.Equal("fun(HttpRequest, HttpResponse): Void", get[1].TypeName);
        Assert.Equal("Route path such as /frogs/{name}.", get[0].Description);
        Assert.Equal(3, module.ParametersByName["HttpServer.route"].Count);
        Assert.Single(module.ParametersByName["HttpServer.notFound"]);
        Assert.Contains(module.MembersByType["HttpServer"], member => member.Name == "post");
        Assert.True(module.Declarations.ContainsKey("HttpServer.get"));
    }

    [Fact]
    public void Parameter_markers_are_read_and_a_nullable_type_is_not_an_optional_parameter()
    {
        InterfaceModule module = InterfaceFileReader.Parse(
            "module probe;\nnative fun f(a: String?, b?: Int, c: Int = 1, ref d: Int, e: Map<String, Int>, f?: Any...): Void;\n",
            "probe");

        Assert.Equal(
            [
                new InterfaceParameter("a", "String?", false, null),
                new InterfaceParameter("b", "Int", true, null),
                new InterfaceParameter("c", "Int", true, null),
                new InterfaceParameter("d", "Int", false, null, IsReference: true),
                new InterfaceParameter("e", "Map<String, Int>", false, null),
                new InterfaceParameter("f", "Any", true, null, IsVariadic: true),
            ],
            module.ParametersByName["f"]);
    }

    [Fact]
    public void A_constructor_is_read_under_Type_init_with_its_parameters_and_documentation()
    {
        InterfaceModule module = InterfaceFileReader.Parse("""
            module probe;
            native type Counter {
                /// Creates a counter.
                /// @param start First value.
                native init(start?: Int);

                /// Adds one.
                native fun add(step: Int): Void;

                /// Current value.
                /// Writable: yes.
                native property value: Int;

                /// Values seen.
                /// Writable: no.
                native property history: List<Int>;
            }

            native fun after(other: Int): Void;
            """, "probe");

        Assert.Equal(NativeTargetKind.Constructor, module.Declarations["Counter.init"].Kind);
        Assert.Equal([new InterfaceParameter("start", "Int", true, "First value.")], module.ParametersByName["Counter.init"]);
        Assert.Equal("Creates a counter.", module.SummaryByName["Counter.init"]);

        // `@param start` belongs to init alone: not to add's `step`, nor to the function after the block.
        Assert.Null(Assert.Single(module.ParametersByName["Counter.add"]).Description);
        Assert.Null(Assert.Single(module.ParametersByName["after"]).Description);

        Assert.Equal(["Counter.value"], module.WritableProperties);
        LibraryEntry history = Assert.Single(module.MembersByType["Counter"], member => member.Name == "history");
        Assert.Equal(LibraryEntryKind.Property, history.Kind);
        Assert.Equal("List<Int>", history.ReturnTypeName);
    }

    [Fact]
    public void A_line_of_spaces_does_not_stop_the_contract_being_read()
    {
        // Found by the seeded mutation test: a whitespace-only line threw from the line-span arithmetic, and the
        // project's analysis lost every native the contract declares.
        InterfaceModule module = InterfaceFileReader.Parse(
            "module probe;\n    \nnative type Box {\n  \t \n    native init();\n}\n   \nnative fun f(): Void;\n", "probe");

        Assert.Equal(NativeTargetKind.Constructor, module.Declarations["Box.init"].Kind);
        Assert.Contains(module.Globals, entry => entry.Name == "f");
    }

    [Fact]
    public void Doc_comments_stop_at_the_declaration_they_belong_to()
    {
        InterfaceModule module = InterfaceFileReader.Parse("""
            module probe;

            /// Première.
            native fun one(): Void;

            native fun two(): Void;
            """, "probe");

        Assert.Equal("Première.", module.Globals.Single(e => e.Name == "one").Summary);
        // `two` has no doc comment and must not inherit the previous one.
        Assert.Null(module.Globals.Single(e => e.Name == "two").Summary);
    }

    [Fact]
    public async Task Engine_calls_stop_being_reported_as_undefined_names()
    {
        // A project laid out the way the engine lays one out, with its generated interfaces.
        string scripts = Path.Combine(_workspace, "Scripts");
        string interfaces = Path.Combine(_workspace, "obj", "Froglet", "interfaces");
        Directory.CreateDirectory(scripts);
        Directory.CreateDirectory(interfaces);

        File.Copy(CoreInterfacePath, Path.Combine(interfaces, "core.fleti"));
        await File.WriteAllTextAsync(Path.Combine(scripts, $"{FletProjectManifest.DefaultFileName}"), "include std\ninclude core\n");

        const string script = """
            Sprite player = createSprite(100, 100);
            player.setSize(48, 48);
            if (keyDown("LEFT")) { print("left"); }
            var absent = unknown
            """;

        string path = Path.Combine(scripts, "demo.flet");
        await File.WriteAllTextAsync(path, script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = script,
            },
        });

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics",
            p => p.GetProperty("uri").GetString() == uri && p.GetProperty("diagnostics").GetArrayLength() > 0);

        JsonElement[] diagnostics = parameters.GetProperty("diagnostics").EnumerateArray().ToArray();

        // Exactly one complaint, and it is the only genuine mistake in the file. Before the
        // interfaces were read, createSprite, keyDown, setSize and Sprite were all errors and
        // the manifest's `include core` failed outright.
        Assert.Single(diagnostics);
        Assert.Equal("FLET1202", diagnostics[0].GetProperty("code").GetString());
        Assert.Contains("unknown", diagnostics[0].GetProperty("message").GetString()!);
    }

    [Fact]
    public async Task Engine_functions_are_offered_in_completion_and_described_on_hover()
    {
        string scripts = Path.Combine(_workspace, "Scripts");
        string interfaces = Path.Combine(_workspace, "obj", "Froglet", "interfaces");
        Directory.CreateDirectory(scripts);
        Directory.CreateDirectory(interfaces);
        File.Copy(CoreInterfacePath, Path.Combine(interfaces, "core.fleti"));

        const string script = "var x = createSprite\n";
        string path = Path.Combine(scripts, "demo.flet");
        await File.WriteAllTextAsync(path, script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = script,
            },
        });

        JsonElement completion = await client.RequestAsync("textDocument/completion", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 8 },
        });

        JsonElement items = completion.ValueKind == JsonValueKind.Array
            ? completion
            : completion.GetProperty("items");

        string[] labels = items.EnumerateArray()
            .Select(item => item.GetProperty("label").GetString()!)
            .ToArray();

        Assert.Contains("createSprite", labels);
        Assert.Contains("keyDown", labels);

        JsonElement hover = await client.RequestAsync("textDocument/hover", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = 12 },
        });

        Assert.Contains("createSprite", hover.GetProperty("contents").GetProperty("value").GetString()!);
    }

    [Fact]
    public async Task A_project_without_interfaces_still_works()
    {
        // No .fleti anywhere: the plain standard-library host, exactly as before.
        string path = Path.Combine(_workspace, "alone.flet");
        const string script = "print(\"hello\")\n";
        await File.WriteAllTextAsync(path, script);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_workspace);

        string uri = DocumentUri.FromPath(path);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri,
                ["languageId"] = "froglet",
                ["version"] = 1,
                ["text"] = script,
            },
        });

        JsonElement parameters = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", p => p.GetProperty("uri").GetString() == uri);

        Assert.Equal(0, parameters.GetProperty("diagnostics").GetArrayLength());
    }
}
