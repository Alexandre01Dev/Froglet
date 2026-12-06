using Froglet.ProjectSystem;
using System.Text.Json;
using System.Text.Json.Nodes;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Tests.Harness;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// A module read from a <c>.fleti</c> contract registers <c>native init(…)</c> as the type's constructor and
/// <c>native property x: T</c> as a property, so the editor checks a program the way <c>frog check</c> does
/// with the real module.
/// </summary>
/// <remarks>
/// Found while testing go-to-definition on natives: <c>HttpServer server = HttpServer()</c> was "Undefined
/// function 'HttpServer'" in every editor, <c>server.port</c> "Undefined native property", and
/// <c>server.get("/", handler)</c> an error too, in a program that compiles and runs. The comparison
/// tests set the contract-backed host beside the real one: what the real http module registers and what it
/// reports on a program are what the editor must register and report.
/// </remarks>
public sealed class ContractConstructorTests : IDisposable
{
    private readonly string _project = Directory.CreateTempSubdirectory("froglet-lsp-constructor-").FullName;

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

    private static string HttpContract =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Bundled", "std.http", "interfaces", "http.fleti"));

    /// <summary>The host the language server builds for a project whose contracts declare <paramref name="contract"/>.</summary>
    private static FletHost ContractHost(string contract, string moduleName) =>
        new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new InterfaceBackedModule(InterfaceFileReader.Parse(contract, moduleName)), exposeGlobally: true)
            .Build();

    /// <summary>The host <c>frog check</c> compiles with: the standard library and the real http module.</summary>
    private static FletHost RealHost(HttpFletModule http) =>
        new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(http)
            .Build();

    private static string[] Codes(FletHost host, string source) =>
        FletCompilation.Create(source, "/virtual/main.flet").Compile(host).Diagnostics
            .Select(diagnostic => $"{diagnostic.Code} {diagnostic.Message}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void The_http_contract_registers_what_the_real_http_module_registers()
    {
        using HttpFletModule http = new(new FletEventLoop());
        FletHost real = RealHost(http);
        FletHost contract = ContractHost(HttpContract, "std.http");

        Assert.Equal(
            real.GetTypesForModule("http").Select(type => type.Name).Order(StringComparer.Ordinal),
            contract.GetTypesForModule("http").Select(type => type.Name).Order(StringComparer.Ordinal));

        // Constructors: same type, same arity, same declared parameters, and the type they return.
        static string[] Constructors(FletHost host) => host.GetFunctionsForModule("http")
            .Where(function => function.IsConstructor)
            .Select(function =>
                $"{function.Name} {function.DeclaringTypeName} {function.MinimumArguments}..{function.MaximumArguments} " +
                $"-> {function.ReturnTypeName} " +
                string.Join(", ", function.Parameters.Select(parameter =>
                    $"{(parameter.IsReference ? "ref " : "")}{parameter.Name}{(parameter.IsOptional ? "?" : "")}: {parameter.TypeName}")) +
                (function.Interface?.IsVariadic == true ? "..." : ""))
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] constructors = Constructors(real);
        Assert.Contains("HttpServer HttpServer 0..0 -> HttpServer ", constructors);
        Assert.Equal(constructors, Constructors(contract));

        static string[] Functions(FletHost host) => host.GetFunctionsForModule("http")
            .Where(function => !function.IsConstructor)
            .Select(function => $"{function.Name} {function.MinimumArguments}..{function.MaximumArguments}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(Functions(real), Functions(contract));

        // Members: properties are properties, of their declared type and writability; methods have the real arity
        // — `get(path, handler: fun(HttpRequest, HttpResponse): Void)` takes two arguments, not three.
        static string[] Members(FletHost host) => host.GetMembersForModule("http")
            .Select(member =>
                $"{member.TypeName}.{member.Name} {member.Kind} {member.MinimumArguments}..{member.MaximumArguments}" +
                (member.Kind == NativeMemberKind.Property ? $": {member.ReturnTypeName} writable={member.IsWritable}" : ""))
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] members = Members(real);
        Assert.Contains("HttpServer.port Property 0..0: Int writable=False", members);
        Assert.Contains("HttpServer.get Method 2..2", members);
        Assert.Equal(members, Members(contract));
    }

    [Theory]
    [InlineData("HttpServer server = HttpServer();\nserver.listen(8080);\n", false)]
    [InlineData("var server = HttpServer();\nserver.listen(8080, \"127.0.0.1\");\nprint(server.port + 1);\nprint(server.url.length);\nprint(server.listening);\n", false)]
    [InlineData("fun home(request: HttpRequest, response: HttpResponse): Void {\n    response.status(200).text(request.path);\n}\nHttpServer server = HttpServer();\nserver.get(\"/\", home);\nserver.route(\"PUT\", \"/x\", home);\nserver.notFound(home);\n", false)]
    // The errors the real module reports, the editor reports too: a constructor argument it does not take,
    // a member HttpServer does not have (so `var server` is typed HttpServer), a property of the wrong type,
    // a method given one argument too many.
    [InlineData("HttpServer server = HttpServer(8080);\n", true)]
    [InlineData("var server = HttpServer();\nserver.nothing();\n", true)]
    [InlineData("String port = HttpServer().port;\n", true)]
    [InlineData("HttpServer server = HttpServer();\nserver.notFound(1, 2);\n", true)]
    public void A_program_gets_the_diagnostics_the_real_http_module_gives_it(string body, bool isWrong)
    {
        string source = "include http;\n" + body;
        using HttpFletModule http = new(new FletEventLoop());
        string[] real = Codes(RealHost(http), source);

        Assert.Equal(isWrong, real.Length > 0);
        Assert.Equal(real, Codes(ContractHost(HttpContract, "std.http"), source));
    }

    [Fact]
    public void The_web_server_example_compiles_without_a_diagnostic_against_the_contract()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "Examples", "Froglet", "web_server", "server.flet"));
        using HttpFletModule http = new(new FletEventLoop());

        Assert.Empty(Codes(RealHost(http), source));
        Assert.Empty(Codes(ContractHost(HttpContract, "std.http"), source));
    }

    private const string Counters = """
        module counters;

        /// A counter.
        native type Counter {

            /// Creates a counter.
            /// @param start First value.
            native init(start?: Int);

            /// The current value.
            /// Writable: yes.
            native property value: Int;

            /// A label.
            /// Writable: no.
            native property label: String;

            /// Values seen so far.
            native property history: List<Int>;
        }

        native type Named {
            native init(name: String?);
        }

        native type Bag {
            native init(first: Int, rest?: Int...);
        }

        /// A constructor the platform refuses as written: a required parameter after an optional one.
        native type Odd {
            native init(a?: Int, b: Int);
        }
        """;

    [Fact]
    public void A_writable_property_is_accepted_by_ref_and_a_read_only_one_is_refused()
    {
        FletHost host = ContractHost(Counters, "counters");
        const string bump = "fun bump(ref value: Int): Void { value += 1; }\nCounter counter = Counter(1);\n";

        Assert.Empty(Codes(host, bump + "bump(ref counter.value);\n"));
        Assert.Contains(Codes(host, bump + "fun touch(ref text: String): Void { text += \"!\"; }\ntouch(ref counter.label);\n"),
            code => code.StartsWith("FLET1231", StringComparison.Ordinal));
    }

    [Fact]
    public void Constructor_parameters_keep_their_optionality_nullability_and_variadic_tail()
    {
        FletHost host = ContractHost(Counters, "counters");

        Assert.Empty(Codes(host, "Counter a = Counter();\nCounter b = Counter(3);\nInt sum = a.value + b.history.length;\n"));
        Assert.Empty(Codes(host, "Named named = Named(null);\nNamed other = Named(\"frog\");\n"));
        Assert.Empty(Codes(host, "Bag one = Bag(1);\nBag many = Bag(1, 2, 3, 4);\n"));

        // A nullable parameter is still required, and its type is still checked.
        Assert.NotEmpty(Codes(host, "Named named = Named();\n"));
        Assert.NotEmpty(Codes(host, "Counter counter = Counter(\"three\");\n"));
        Assert.NotEmpty(Codes(host, "Bag none = Bag();\n"));
    }

    [Fact]
    public void A_constructor_the_platform_refuses_is_still_a_constructor_with_nothing_checked()
    {
        FletHost host = ContractHost(Counters, "counters");
        NativeFunctionDescriptor odd = Assert.Single(host.GetFunctionsForModule("counters"), function => function.Name == "Odd");

        Assert.True(odd.IsConstructor);
        Assert.Equal("Odd", odd.ReturnTypeName);
        Assert.Equal((0, 2), (odd.MinimumArguments, odd.MaximumArguments));
        Assert.Empty(Codes(host, "Odd a = Odd();\nOdd b = Odd(1, \"anything\");\n"));
    }

    [Fact]
    public void A_second_native_init_does_not_cost_the_module_its_other_declarations()
    {
        FletHost host = ContractHost("""
            module twice;
            native type Twice {
                native init();
                native init(value: Int);
                native fun poke(): Void;
            }
            native fun ping(): Void;
            """, "twice");

        Assert.Empty(Codes(host, "Twice twice = Twice();\ntwice.poke();\nping();\n"));
    }

    [Fact]
    public void A_member_method_named_init_stays_a_method()
    {
        FletHost host = ContractHost("""
            module engine;
            native type Engine {
                native fun init(): Void;
            }
            """, "engine");

        Assert.DoesNotContain(host.GetFunctionsForModule("engine"), function => function.IsConstructor);
        Assert.Contains(host.GetMembersForModule("engine"), member => member.Name == "init" && member.Kind == NativeMemberKind.Method);
    }

    /// <summary>
    /// The editor-facing proof: a project that includes http, opened over stdio with only the contracts bundled
    /// beside the server, gets no diagnostic — and Ctrl/Cmd-click on <c>HttpServer()</c> still opens the
    /// <c>native init</c> line.
    /// </summary>
    [Fact]
    public async Task An_http_program_opened_in_an_editor_has_no_diagnostic()
    {
        File.WriteAllText(Path.Combine(_project, $"{FletProjectManifest.DefaultFileName}"), "include std\ninclude http\n");
        const string source = "HttpServer server = HttpServer()\nserver.listen(8080)\n";
        string main = Path.Combine(_project, "main.flet");
        File.WriteAllText(main, source);

        await using LspTestClient client = LspTestClient.Start();
        await client.InitializeAsync(_project);
        string uri = DocumentUri.FromPath(main);
        await client.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject
            {
                ["uri"] = uri, ["languageId"] = "froglet", ["version"] = 1, ["text"] = source,
            },
        });

        JsonElement published = await client.WaitForNotificationAsync(
            "textDocument/publishDiagnostics", parameters => parameters.GetProperty("uri").GetString() == uri);
        Assert.True(published.GetProperty("diagnostics").GetArrayLength() == 0, published.GetProperty("diagnostics").ToString());

        string contract = Path.Combine(Path.GetDirectoryName(RepositoryLayout.ServerAssemblyPath)!, "interfaces", "http.fleti");
        string contractText = File.ReadAllText(contract);
        int typeAt = contractText.IndexOf("native type HttpServer", StringComparison.Ordinal);
        int initLine = contractText[..contractText.IndexOf("native init(", typeAt, StringComparison.Ordinal)]
            .Count(character => character == '\n');

        JsonElement definition = await client.RequestAsync("textDocument/definition", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = 0, ["character"] = source.IndexOf("HttpServer()", StringComparison.Ordinal) + 2 },
        });
        JsonElement location = definition.ValueKind == JsonValueKind.Array ? Assert.Single(definition.EnumerateArray()) : definition;
        Assert.Equal(DocumentUri.FromPath(contract), location.GetProperty("uri").GetString());
        Assert.Equal(initLine, location.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
    }

    /// <summary>
    /// Contracts come from installed packages too, so the reader and the module built from it meet text nobody
    /// checked. Mutated copies of the http contract never throw from the reader, and the host either builds or
    /// refuses with the exceptions the analyzer catches (it then analyses without that module).
    /// </summary>
    [Fact]
    public void Mutated_contracts_never_escape_the_reader_or_the_registration()
    {
        string original = HttpContract;
        string[] lines = original.Split('\n');
        const string alphabet = "(),:?<>[]{};.=  \nnative fun init property ref ... Int String? fun(";
        Random random = new(20261122);

        string Cut()
        {
            int at = random.Next(original.Length);
            return original.Remove(at, Math.Min(random.Next(1, 40), original.Length - at));
        }

        for (int round = 0; round < 400; round++)
        {
            string mutated = (round % 4) switch
            {
                0 => Cut(),
                1 => original.Insert(random.Next(original.Length), alphabet.Substring(random.Next(alphabet.Length - 8), random.Next(1, 8))),
                2 => string.Join('\n', lines.Select(line => random.Next(6) == 0 ? lines[random.Next(lines.Length)] : line)),
                _ => new string(original.Select(character => random.Next(60) == 0 ? alphabet[random.Next(alphabet.Length)] : character).ToArray()),
            };

            InterfaceModule module = InterfaceFileReader.Parse(mutated, "http");
            try
            {
                new FletHostBuilder()
                    .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                    .AddModule(new InterfaceBackedModule(module), exposeGlobally: true)
                    .Build();
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                // Refused the way FrogletAnalyzer.HostFor expects: the file is analysed without this module.
            }
        }
    }
}
