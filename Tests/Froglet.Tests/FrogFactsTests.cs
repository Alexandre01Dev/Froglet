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
    public void A_file_that_starts_with_a_byte_order_mark_compiles()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        File.WriteAllText(Path.Combine(_root, "bom.flet"), "fun one(): Int {\n    return 1\n}\n\nprint(one())\n", new System.Text.UTF8Encoding(true));
        FrogFactFile file = Collect("bom.flet").Single();
        Assert.True(file.Compiled, file.Diagnostic);
        Assert.Equal("one", Assert.Single(file.Declarations).Name);
    }

    [Fact]
    public void Under_a_sources_folder_modules_are_named_and_resolved_from_it()
    {
        Write("project.pad", "project {\n    include std\n    sources = \"src\"\n}\n");
        Write("src/model/tree.flet", "export fun leaf(): Int {\n    return 1\n}\n");
        Write("src/main.flet", "include model.tree as tree;\nprint(tree.leaf())\n");
        Write("tests/tree_test.flet", "include model.tree as tree;\nfun testLeaf() {\n    assert(tree.leaf() == 1, \"leaf\")\n}\n");
        IReadOnlyList<FrogFactFile> facts = Collect("src/main.flet", "src/model/tree.flet", "tests/tree_test.flet");
        Assert.Equal(["main", "model.tree", "tests.tree_test"], facts.Select(file => file.Module));
        Assert.Equal("src/model/tree.flet", Assert.Single(facts[0].Imports).File);
        Assert.Equal("src/model/tree.flet", Assert.Single(facts[2].Imports).File);
        Assert.True(facts[0].Compiled, facts[0].Diagnostic);
        Assert.Contains(facts[0].Uses, use => use.To == "src/model/tree.flet#leaf");
    }

    [Fact]
    public void A_component_file_is_described_and_an_include_finds_it()
    {
        Write("project.pad", "project {\n    include std\n    sources = \"src\"\n}\n");
        Write("src/views/badge.fletx", "/// The badge's text.\nexport fun label(n: Int): String {\n    return str(n)\n}\n");
        Write("src/main.flet", "include views.badge as badge;\nprint(badge.label(3))\n");
        IReadOnlyList<FrogFactFile> facts = Collect("src/main.flet", "src/views/badge.fletx");
        Assert.Equal("src/views/badge.fletx", Assert.Single(facts[0].Imports).File);
        Assert.Equal("views.badge", facts[1].Module);
        Assert.Equal("label", Assert.Single(facts[1].Declarations).Name);
        Assert.True(facts[1].Compiled, facts[1].Diagnostic);
    }

    [Fact]
    public void A_package_includes_its_own_modules_by_its_full_name()
    {
        Write("project.pad", "project acme.rules {\n    version = \"0.1.0\"\n    froglet = \"0.1\"\n    include std\n    sources = \"src\"\n}\n");
        Write("src/rules/engine/graph.flet", "export fun size(): Int {\n    return 2\n}\n");
        Write("src/rules.flet", "include acme.rules.engine.graph as g;\nprint(g.size())\n");
        FrogFactFile main = Collect("src/rules.flet").Single();
        Assert.Equal("src/rules/engine/graph.flet", Assert.Single(main.Imports).File);
    }

    [Fact]
    public void An_installed_package_is_read_under_its_sources_folder_and_short_name()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write(".frog/packages/alice.text/project.pad", "project alice.text {\n    version = \"1.0.0\"\n    froglet = \"0.1\"\n    sources = \"src\"\n}\n");
        Write(".frog/packages/alice.text/src/text/case/upper.flet", "export fun upper(s: String): String {\n    return s\n}\n");
        Write("app.flet", "include alice.text.case.upper as up;\nprint(up.upper(\"a\"))\n");
        FrogFactFile app = FrogFacts.Collect(_root, [Path.Combine(_root, "app.flet")], Host, compile: false).Single();
        Assert.Equal(".frog/packages/alice.text/src/text/case/upper.flet", Assert.Single(app.Imports).File);
        FrogFactFile upper = FrogFacts.Collect(_root, [Path.Combine(_root, ".frog/packages/alice.text/src/text/case/upper.flet")], Host,
            compile: false).Single();
        Assert.Equal("alice.text.case.upper", upper.Module);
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
    [InlineData(".add", "add")]
    [InlineData("(1)", "")]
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

    [Theory]
    [InlineData("tools/build", "tools.build")]
    [InlineData(".frog/packages/alice.text", ".frog.packages.alice.text")]
    public void A_path_without_the_flet_suffix_or_a_package_folder_keeps_its_whole_name(string relative, string module)
    {
        Assert.Equal(module, FrogFacts.ModuleName(relative));
        Assert.Null(FrogFacts.PackageOf(relative));
    }

    [Fact]
    public void Every_kind_of_declaration_has_its_one_line_signature()
    {
        Write("kinds.flet", """
            /// Something with a name.
            export interface Named {
                fun name(): String
            }

            ///tight
            ///  indented
            record Point { x: Int, y: Int }

            enum Color { Red, Green }

            type UserId = Int

            extern "z" {
                fun crc32(crc: Int, length: Int): Int
                fun adler(a: Int): Int as "adler32"
            }

            extern "m" fun cosine(x: Float): Float as "cos"

            fun  spread(first:   Int,  second: Int):   Int   {
                return first + second
            }
            """);
        FrogFactFile kinds = FrogFacts.Collect(_root, [Path.Combine(_root, "kinds.flet")], Host, compile: false).Single();
        FrogFactDeclaration Get(string id) => kinds.Declarations.Single(declaration => declaration.Id == "kinds.flet#" + id);

        // The opening `///` lines run into a declaration: they are its doc, not the file's.
        Assert.Null(kinds.Doc);
        Assert.Equal(("interface", "export interface Named", "Something with a name.", true, 2, 4),
            (Get("Named").Kind, Get("Named").Signature, Get("Named").Doc, Get("Named").Exported, Get("Named").Line, Get("Named").EndLine));
        // A member follows its type's export without writing it.
        Assert.Equal(("method", "Named", "fun name(): String", true),
            (Get("Named.name").Kind, Get("Named.name").Container, Get("Named.name").Signature, Get("Named.name").Exported));
        Assert.Equal(("record", "record Point", "tight\n indented", false),
            (Get("Point").Kind, Get("Point").Signature, Get("Point").Doc, Get("Point").Exported));
        Assert.Equal(("enum", "enum Color", (string?)null), (Get("Color").Kind, Get("Color").Signature, Get("Color").Doc));
        Assert.Equal(("type", "type UserId = Int"), (Get("UserId").Kind, Get("UserId").Signature));
        Assert.Equal(("extern", "z", "crc32", "fun crc32(crc: Int, length: Int): Int"),
            (Get("crc32").Kind, Get("crc32").ExternLibrary, Get("crc32").ExternSymbol, Get("crc32").Signature));
        Assert.Equal(("z", "adler32"), (Get("adler").ExternLibrary, Get("adler").ExternSymbol));
        Assert.Equal(("extern", "m", "cos"), (Get("cosine").Kind, Get("cosine").ExternLibrary, Get("cosine").ExternSymbol));
        Assert.Null(Get("cosine").CPrototype);
        Assert.Equal(("fun spread(first: Int, second: Int): Int", 21, 23),
            (Get("spread").Signature, Get("spread").Line, Get("spread").EndLine));
    }

    [Fact]
    public void A_file_doc_ends_at_a_blank_line_or_the_end_and_a_long_signature_is_cut()
    {
        string parameters = string.Join(", ", Enumerable.Range(0, 60).Select(index => $"p{index:00}: Int"));
        Write("long.flet", $"///Tight file doc.\n/// Second line.\n\nfun big({parameters}): Int {{\n    return 0\n}}\n");
        Write("only.flet", "/// Only a comment.\n");
        Write("bare.flet", "/// No newline at the end.");
        IReadOnlyList<FrogFactFile> facts = FrogFacts.Collect(_root,
            [Path.Combine(_root, "long.flet"), Path.Combine(_root, "only.flet"), Path.Combine(_root, "bare.flet")], Host, compile: false);

        Assert.Equal("Tight file doc.\nSecond line.", facts[0].Doc);
        FrogFactDeclaration big = Assert.Single(facts[0].Declarations);
        Assert.Null(big.Doc);
        Assert.Equal(501, big.Signature.Length);
        Assert.EndsWith("…", big.Signature, StringComparison.Ordinal);
        Assert.StartsWith("fun big(p00: Int, p01: Int", big.Signature, StringComparison.Ordinal);
        // The end of the file closes a doc as a blank line does.
        Assert.Equal("Only a comment.", facts[1].Doc);
        Assert.Equal("No newline at the end.", facts[2].Doc);

        // 500 characters exactly are kept whole.
        Write("exact.flet", $"fun {new string('n', 489)}(): Int {{\n    return 0\n}}\n");
        FrogFactDeclaration exact = FrogFacts.Collect(_root, [Path.Combine(_root, "exact.flet")], Host, compile: false).Single().Declarations.Single();
        Assert.Equal(500, exact.Signature.Length);
        Assert.EndsWith("(): Int", exact.Signature, StringComparison.Ordinal);
    }

    [Fact]
    public void A_use_on_a_line_a_type_and_its_member_share_belongs_to_the_member()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write("one.flet", "fun g(): Int {\n    return 1\n}\nclass A { fun f(): Int { return g() } }\nprint(A().f())\n");
        FrogFactFile one = Collect("one.flet").Single();
        Assert.True(one.Compiled, one.Diagnostic);
        Assert.Contains(one.Uses, use => use is { From: "one.flet#A.f", To: "one.flet#g", Kind: "call", Line: 4 });
    }

    [Fact]
    public void Includes_by_path_by_package_and_to_nothing()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write("lib/util.flet", "export fun one(): Int {\n    return 1\n}\n");
        Write("lib/near.flet", "export fun two(): Int {\n    return 2\n}\n");
        Write(".frog/packages/alice.text/alice.text.flet", "export fun shout(s: String): String {\n    return s\n}\n");
        Write(".frog/packages/alice.text.extra/extra.flet", "export fun more(s: String): String {\n    return s\n}\n");
        Write("lib/app.flet", """
            include "util.flet" as u;
            include "../lib/near.flet";
            include "missing/file.flet" as m;
            include alice.text as text;
            include alice.text.extra as extra;
            include near as sibling;
            include bob.nothing as nothing;
            include alice.textual as textual;
            """);
        FrogFactFile app = FrogFacts.Collect(_root, [Path.Combine(_root, "lib/app.flet")], Host, compile: false).Single();
        Assert.Equal(
        [
            new FrogFactImport("util.flet", "u", 1, "lib/util.flet", false),
            new FrogFactImport("../lib/near.flet", null, 2, "lib/near.flet", false),
            new FrogFactImport("missing/file.flet", "m", 3, null, false),
            new FrogFactImport("alice.text", "text", 4, ".frog/packages/alice.text/alice.text.flet", false),
            new FrogFactImport("alice.text.extra", "extra", 5, ".frog/packages/alice.text.extra/extra.flet", false),
            new FrogFactImport("near", "sibling", 6, "lib/near.flet", false),
            new FrogFactImport("bob.nothing", "nothing", 7, null, false),
            // A package's name is a whole prefix: alice.text holds alice.text.x, not alice.textual.
            new FrogFactImport("alice.textual", "textual", 8, null, false),
        ], app.Imports);
    }

    [Fact]
    public void Paths_relative_to_the_root()
    {
        string parent = Path.GetDirectoryName(_root)!;
        Assert.Null(FrogFacts.Relative(_root, _root));
        Assert.Null(FrogFacts.Relative(_root, parent));
        Assert.Null(FrogFacts.Relative(_root, Path.Combine(parent, "x.flet")));
        Assert.Equal("..notes.flet", FrogFacts.Relative(_root, Path.Combine(_root, "..notes.flet")));
        Assert.Equal("a/b.flet", FrogFacts.Relative(_root, Path.Combine(_root, "a", "b.flet")));
    }

    [Fact]
    public void Json_writes_the_optional_fields_when_they_are_known()
    {
        Write("project.pad", "project {\n    include std\n}\n");
        Write(".frog/packages/alice.text/text.flet", "/// Text helpers.\n\nexport class Box {\n    fun open(): Int {\n        return 1\n    }\n}\n");
        Write("broken.flet", "include alice.text as text;\nfun bad(): Int {\n    return missing()\n}\n");
        Write("native.flet", "extern \"m\" fun cosine(x: Float): Float as \"cos\"\n");
        IReadOnlyList<FrogFactFile> facts = FrogFacts.Collect(_root,
            [Path.Combine(_root, ".frog/packages/alice.text/text.flet"), Path.Combine(_root, "broken.flet"), Path.Combine(_root, "native.flet")],
            Host, compile: false);
        facts[1].Diagnostic = "it does not compile";
        using MemoryStream stream = new();
        FrogFacts.Write(stream, _root, "9.9.9", facts);
        using JsonDocument json = JsonDocument.Parse(stream.ToArray());
        JsonElement[] files = json.RootElement.GetProperty("files").EnumerateArray().ToArray();

        JsonElement package = files[0];
        Assert.Equal(["path", "sha256", "module", "package", "compiled", "doc", "declarations", "imports", "uses"],
            package.EnumerateObject().Select(property => property.Name));
        Assert.Equal(("alice.text", "alice.text", "Text helpers."),
            (package.GetProperty("module").GetString(), package.GetProperty("package").GetString(), package.GetProperty("doc").GetString()));
        JsonElement open = package.GetProperty("declarations")[1];
        Assert.Equal(("Box", "fun open(): Int"), (open.GetProperty("container").GetString(), open.GetProperty("signature").GetString()));
        Assert.Equal((4, 6, true), (open.GetProperty("line").GetInt32(), open.GetProperty("endLine").GetInt32(), open.GetProperty("exported").GetBoolean()));

        JsonElement broken = files[1];
        Assert.Equal("it does not compile", broken.GetProperty("diagnostic").GetString());
        Assert.False(broken.GetProperty("compiled").GetBoolean());
        JsonElement import = broken.GetProperty("imports")[0];
        Assert.Equal(["module", "alias", "line", "file", "host"], import.EnumerateObject().Select(property => property.Name));
        Assert.Equal(("alice.text", "text", 1), (import.GetProperty("module").GetString(), import.GetProperty("alias").GetString(), import.GetProperty("line").GetInt32()));

        JsonElement external = files[2].GetProperty("declarations")[0].GetProperty("extern");
        Assert.Equal(["library", "symbol"], external.EnumerateObject().Select(property => property.Name));
        Assert.Equal("cos", external.GetProperty("symbol").GetString());
        // One line, for a reader that reads lines.
        Assert.DoesNotContain((byte)'\n', stream.ToArray());
    }

    [Fact]
    public void Json_writes_an_extern_that_knows_only_its_symbol()
    {
        FrogFactFile file = new() { Path = "a.flet", Sha256 = new string('0', 64), Module = "a" };
        file.Declarations.Add(new FrogFactDeclaration("a.flet#f", "extern", "f", null, 1, 1, "extern fun f()", null, false) { ExternSymbol = "f_c" });
        file.Declarations.Add(new FrogFactDeclaration("a.flet#g", "function", "g", null, 2, 2, "fun g()", null, false));
        using MemoryStream stream = new();
        FrogFacts.Write(stream, _root, "9.9.9", [file]);
        using JsonDocument json = JsonDocument.Parse(stream.ToArray());
        JsonElement[] declarations = json.RootElement.GetProperty("files")[0].GetProperty("declarations").EnumerateArray().ToArray();
        Assert.Equal(["symbol"], declarations[0].GetProperty("extern").EnumerateObject().Select(property => property.Name));
        Assert.False(declarations[1].TryGetProperty("extern", out _));
    }
}
