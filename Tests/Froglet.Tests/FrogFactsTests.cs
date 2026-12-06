using System.Text.Json;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary><c>frog facts</c>: declarations, includes and uses of a project's files (FrogFacts).</summary>
public sealed class FrogFactsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-facts-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string text)
    {
        string path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    private static FletHost Host(string _) => new FletHostBuilder()
        .AddStandardLoweringHandlers()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
        .AllowNativeLibraries()
        .Build();

    private string Shop()
    {
        Write("project.pad", "project {\n    include std\n    native clock\n}\n");
        Write("shop/price.flet", """
            /// Prices of the shop.

            /// The price of n units, with the bulk discount.
            export fun price(units: Int): Int {
                if (units >= 100) {
                    return discounted(units)
                }
                return units * 3
            }

            fun discounted(units: Int): Int {
                return units * 2
            }

            export class Cart {
                var total = 0
                fun add(units: Int) {
                    this.total = this.total + price(units)
                }
            }
            """);
        Write("native/clock.flet", """
            extern "clock" fun clock_now(): Int
            """);
        return Write("main.flet", """
            include shop.price as shop;

            fun run(): Int {
                var cart = shop.Cart()
                cart.add(3)
                print(shop.price(120))
                return cart.total
            }

            print(run())
            """);
    }

    private IReadOnlyList<FrogFactFile> Collect(params string[] files) =>
        FrogFacts.Collect(_root, files.Select(file => Path.Combine(_root, file)).ToArray(), Host);

    [Fact]
    public void Declarations_carry_ids_lines_signatures_docs_and_export()
    {
        Shop();
        FrogFactFile price = Collect("shop/price.flet").Single();

        Assert.Equal("shop/price.flet", price.Path);
        Assert.Equal("shop.price", price.Module);
        Assert.Null(price.Package);
        Assert.Equal("Prices of the shop.", price.Doc);
        FrogFactDeclaration exported = price.Declarations.Single(declaration => declaration.Id == "shop/price.flet#price");
        Assert.Equal("function", exported.Kind);
        Assert.Equal(4, exported.Line);
        Assert.Equal(9, exported.EndLine);
        Assert.Equal("export fun price(units: Int): Int", exported.Signature);
        Assert.Equal("The price of n units, with the bulk discount.", exported.Doc);
        Assert.True(exported.Exported);
        Assert.False(price.Declarations.Single(declaration => declaration.Name == "discounted").Exported);
        FrogFactDeclaration add = price.Declarations.Single(declaration => declaration.Id == "shop/price.flet#Cart.add");
        Assert.Equal("method", add.Kind);
        Assert.Equal("Cart", add.Container);
        Assert.Equal("class", price.Declarations.Single(declaration => declaration.Id == "shop/price.flet#Cart").Kind);
    }

    [Fact]
    public void Uses_are_resolved_by_the_compiler_across_files()
    {
        Shop();
        IReadOnlyList<FrogFactFile> facts = Collect("main.flet", "shop/price.flet");
        FrogFactFile main = facts.Single(file => file.Path == "main.flet");
        FrogFactFile price = facts.Single(file => file.Path == "shop/price.flet");

        Assert.True(main.Compiled, main.Diagnostic);
        Assert.True(price.Compiled, price.Diagnostic);
        Assert.Contains(main.Uses, use => use is { From: "main.flet#run", To: "shop/price.flet#price", Kind: "call", Line: 6 });
        Assert.Contains(main.Uses, use => use is { From: "main.flet#run", To: "method:add", Kind: "method" });
        Assert.Contains(main.Uses, use => use is { From: "main.flet#run", To: "host:print", Kind: "host" } ||
                                          use is { From: "main.flet#run", Kind: "host" } && use.To.EndsWith(".print", StringComparison.Ordinal));
        Assert.Contains(main.Uses, use => use is { From: "main.flet#", To: "main.flet#run", Kind: "call", Line: 10 });
        Assert.Contains(price.Uses, use => use is { From: "shop/price.flet#price", To: "shop/price.flet#discounted", Kind: "call", Line: 6 });
        Assert.Contains(price.Uses, use => use is { From: "shop/price.flet#Cart.add", To: "shop/price.flet#price", Kind: "call" });
        // A file's facts hold only the uses its own code makes.
        Assert.DoesNotContain(price.Uses, use => use.From.StartsWith("main.flet", StringComparison.Ordinal));
    }

    [Fact]
    public void Includes_name_the_file_they_resolve_to()
    {
        Shop();
        FrogFactFile main = Collect("main.flet").Single();
        FrogFactImport import = Assert.Single(main.Imports);
        Assert.Equal(new FrogFactImport("shop.price", "shop", 1, "shop/price.flet", false), import);
    }

    [Fact]
    public void A_host_module_is_an_include_without_a_file()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write("uses_json.flet", "include std.json as json;\nprint(1)\n");
        FrogFactFile file = Collect("uses_json.flet").Single();
        FrogFactImport import = Assert.Single(file.Imports);
        Assert.Null(import.File);
        Assert.Equal("std.json", import.Module);
        Assert.True(file.Compiled, file.Diagnostic);
        Assert.True(import.Host);
    }

    [Fact]
    public void An_extern_has_its_library_symbol_and_compiled_prototype()
    {
        Shop();
        FrogFactFile clock = Collect("native/clock.flet").Single();
        FrogFactDeclaration native = Assert.Single(clock.Declarations);
        Assert.Equal("extern", native.Kind);
        Assert.Equal("clock", native.ExternLibrary);
        Assert.Equal("clock_now", native.ExternSymbol);
        Assert.True(clock.Compiled, clock.Diagnostic);
        Assert.Equal("int64_t clock_now(void)", native.CPrototype);
    }

    [Fact]
    public void A_file_that_does_not_compile_keeps_its_declarations_and_says_why()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write("broken.flet", "fun ok(): Int {\n    return 1\n}\nfun bad(): Int {\n    return missing()\n}\n");
        FrogFactFile broken = Collect("broken.flet").Single();
        Assert.False(broken.Compiled);
        Assert.NotNull(broken.Diagnostic);
        Assert.Contains("missing", broken.Diagnostic);
        Assert.Equal(["broken.flet#ok", "broken.flet#bad"], broken.Declarations.Select(declaration => declaration.Id));
        Assert.Empty(broken.Uses);
    }

    [Fact]
    public void Syntax_only_reads_no_uses()
    {
        Shop();
        FrogFactFile main = FrogFacts.Collect(_root, [Path.Combine(_root, "main.flet")], Host, compile: false).Single();
        Assert.False(main.Compiled);
        Assert.Null(main.Diagnostic);
        Assert.Empty(main.Uses);
        Assert.Single(main.Imports);
    }

    [Fact]
    public void Files_outside_the_root_or_missing_are_left_out()
    {
        Shop();
        string outside = Path.Combine(Path.GetTempPath(), "frog-facts-outside-" + Guid.NewGuid().ToString("N") + ".flet");
        File.WriteAllText(outside, "print(1)\n");
        try
        {
            IReadOnlyList<FrogFactFile> facts = FrogFacts.Collect(_root,
                [outside, Path.Combine(_root, "nope.flet"), Path.Combine(_root, "main.flet")], Host);
            Assert.Equal(["main.flet"], facts.Select(file => file.Path));
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void Package_files_carry_their_package_and_module()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write(".frog/packages/alice.text/text.flet", "export fun shout(s: String): String {\n    return s\n}\n");
        Write(".frog/packages/alice.text/case/upper.flet", "export fun upper(s: String): String {\n    return s\n}\n");
        IReadOnlyList<FrogFactFile> facts = FrogFacts.Collect(_root,
            [Path.Combine(_root, ".frog/packages/alice.text/text.flet"), Path.Combine(_root, ".frog/packages/alice.text/case/upper.flet")],
            Host, compile: false);
        Assert.Equal(["alice.text", "alice.text"], facts.Select(file => file.Package));
        Assert.Equal(["alice.text", "alice.text.case.upper"], facts.Select(file => file.Module));
    }

    [Fact]
    public void An_include_of_a_package_module_resolves_into_dot_frog_packages()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write(".frog/packages/alice.text/case/upper.flet", "export fun upper(s: String): String {\n    return s\n}\n");
        Write("app.flet", "include alice.text.case.upper as up;\nprint(up.upper(\"a\"))\n");
        FrogFactFile app = FrogFacts.Collect(_root, [Path.Combine(_root, "app.flet")], Host, compile: false).Single();
        Assert.Equal(".frog/packages/alice.text/case/upper.flet", Assert.Single(app.Imports).File);
    }

    [Fact]
    public void Json_follows_the_schema()
    {
        Shop();
        IReadOnlyList<FrogFactFile> facts = Collect("main.flet", "shop/price.flet", "native/clock.flet");
        using MemoryStream stream = new();
        FrogFacts.Write(stream, _root, "9.9.9", facts);
        using JsonDocument json = JsonDocument.Parse(stream.ToArray());
        JsonElement root = json.RootElement;
        Assert.Equal("frog-facts/1", root.GetProperty("$schema").GetString());
        Assert.Equal("9.9.9", root.GetProperty("frog").GetString());
        Assert.Equal(Path.GetFullPath(_root).Replace('\\', '/'), root.GetProperty("root").GetString());
        JsonElement[] files = root.GetProperty("files").EnumerateArray().ToArray();
        Assert.Equal(["main.flet", "shop/price.flet", "native/clock.flet"], files.Select(file => file.GetProperty("path").GetString()));
        JsonElement main = files[0];
        Assert.Equal(64, main.GetProperty("sha256").GetString()!.Length);
        Assert.True(main.GetProperty("compiled").GetBoolean());
        Assert.False(main.TryGetProperty("package", out _));
        JsonElement import = main.GetProperty("imports")[0];
        Assert.Equal("shop/price.flet", import.GetProperty("file").GetString());
        Assert.False(import.GetProperty("host").GetBoolean());
        JsonElement use = main.GetProperty("uses").EnumerateArray().First(item => item.GetProperty("kind").GetString() == "call");
        Assert.Equal(["from", "to", "kind", "line"], use.EnumerateObject().Select(property => property.Name));
        JsonElement price = files[1].GetProperty("declarations").EnumerateArray().First(item => item.GetProperty("name").GetString() == "price");
        Assert.Equal(["id", "kind", "name", "line", "endLine", "signature", "doc", "exported"], price.EnumerateObject().Select(property => property.Name));
        JsonElement external = files[2].GetProperty("declarations")[0].GetProperty("extern");
        Assert.Equal("clock", external.GetProperty("library").GetString());
        Assert.Equal("int64_t clock_now(void)", external.GetProperty("cPrototype").GetString());
    }

    [Theory]
    [InlineData("add", "add")]
    [InlineData("add(2)", "add")]
    [InlineData("Cart.add", "add")]
    [InlineData("Cart.add(1)", "add")]
    public void Method_names_drop_their_type_and_arity(string runtime, string expected) =>
        Assert.Equal(expected, FrogFacts.MethodName(runtime));

    [Theory]
    [InlineData("main.flet", "main", null)]
    [InlineData("shop/price.flet", "shop.price", null)]
    [InlineData(".frog/packages/alice.text/text.flet", "alice.text", "alice.text")]
    [InlineData(".frog/packages/alice.text/alice.text.flet", "alice.text", "alice.text")]
    [InlineData(".frog/packages/alice.text/case/upper.flet", "alice.text.case.upper", "alice.text")]
    [InlineData(".frog/packages/x.flet", ".frog.packages.x", null)]
    public void Module_and_package_names(string relative, string module, string? package)
    {
        Assert.Equal(module, FrogFacts.ModuleName(relative));
        Assert.Equal(package, FrogFacts.PackageOf(relative));
    }
}
