using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>extern "library" { ... }</c> as the compiler sees it, without loading the library: the block, its handles and
/// its constants (FROGLET_SPEC.md §14.6.1–14.6.2). The foreign runs of handles — released once, refused after
/// dispose, on every tier under the sanitizers — are ForeignLibraryTests'.
/// </summary>
public sealed class ExternBlockTests
{
    private static FletHost CreateHost(StringWriter? output = null) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output ?? TextWriter.Null), exposeGlobally: true)
        .AllowNativeLibraries()
        .Build();

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "block.flet").Compile(CreateHost());

    /// <summary>
    /// A misuse is reported once, with its code, on the text the program wrote — never inside the code the
    /// compiler writes for a handle, which the program cannot see.
    /// </summary>
    [Theory]
    // A handle belongs to the library whose block declares it.
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nextern \"b\" {\n    fun take(h: H)\n}", "FLET1860", "H")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nextern \"b\" fun make(): H?", "FLET1860", "H?")]
    // A ref handle is filled in place: it is never null.
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun open(ref h: H?): Int32\n}", "FLET1860", "H?")]
    // A handle crosses only as itself.
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun all(hs: List<H>)\n}", "FLET1860", "List<H>")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun make(): H free \"release\"\n}", "FLET1860", "free")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    handle H close other\n}", "FLET1860", "H")]
    [InlineData("extern \"a\" {\n    handle String close h_close\n}", "FLET1860", "String")]
    // A refused extern is still declared, so a call to it is no second error.
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun all(hs: List<H>)\n}\nfun f(hs: List<H>) {\n    all(hs);\n}", "FLET1860", "List<H>")]
    [InlineData("extern \"a\" {\n    handle H close é_close\n}", "FLET1853", "é_close")]
    // Constants: literals of a scalar type, never NULL.
    [InlineData("extern \"a\" {\n    const A: Int32 = 1\n    const A: Int32 = 2\n}", "FLET1861", "A")]
    [InlineData("extern \"a\" {\n    const A: Int32 = \"one\"\n}", "FLET1861", "\"one\"")]
    [InlineData("extern \"a\" {\n    const A: UInt8 = 256\n}", "FLET1861", "256")]
    [InlineData("extern \"a\" {\n    const A: Int8 = -129\n}", "FLET1861", "-129")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 0\n}", "FLET1861", "0")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 1.5\n}", "FLET1861", "1.5")]
    [InlineData("extern \"a\" {\n    const A: List<Int> = 1\n}", "FLET1861", "1")]
    [InlineData("extern \"a\" {\n    const A: Int = 1 + 2\n}", "FLET1861", "1 + 2")]
    [InlineData("extern \"a\" {\n    const A: Float32 = 400000000000000000000000000000000000000.0\n}", "FLET1861", "400000000000000000000000000000000000000.0")]
    [InlineData("extern \"a\" {\n    const A: Float32 = -400000000000000000000000000000000000000.0\n}", "FLET1861", "-400000000000000000000000000000000000000.0")]
    // The code the compiler writes for a handle is not the program's to call.
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nfun f(h: H): Pointer {\n    return __ffi_live_H(h);\n}", "FLET1860", "__ffi_live_H")]
    [InlineData("extern \"a\" {\n    const A: Int32 = 1\n}\nfun f() {\n    A = 2;\n}", "FLET1206", "A")]
    // A list's count is an integer type, and only a list passed with its count has one.
    [InlineData("extern \"a\" {\n    fun f(x: Int32 count UInt8)\n}", "FLET1852", "count UInt8")]
    [InlineData("extern \"a\" {\n    fun f(ref bytes: List<UInt8> count UInt8)\n}", "FLET1852", "count UInt8")]
    [InlineData("extern \"a\" {\n    fun f(bytes: List<UInt8> count Float)\n}", "FLET1852", "Float")]
    [InlineData("extern \"a\" {\n    fun f(bytes: List<UInt8> count Bool)\n}", "FLET1852", "Bool")]
    [InlineData("extern \"a\" fun f(bytes: List<UInt8> count List<Int>)", "FLET1852", "List<Int>")]
    [InlineData("record P { x: Int32 }\nextern \"a\" fun f(p: P count UInt8)", "FLET1852", "count UInt8")]
    // The block's own grammar.
    [InlineData("fun f() {\n    extern \"a\" {\n        fun g()\n    }\n}", "FLET1854", null)]
    [InlineData("extern \"a\" {\n    handle H h_close\n}", "FLET1103", null)]
    [InlineData("extern \"a\" {\n    var x = 1\n}", "FLET1103", null)]
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nfun f(h: H): Pointer? {\n    return h.__ffi_pointer;\n}", null, "h.__ffi_pointer")]
    public void AMisusedBlockIsReportedOnTheProgramsOwnText(string source, string? code, string? text)
    {
        FletCompilationResult result = Compile(source);

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = code is null
            ? result.Diagnostics[0]
            : Assert.Single(result.Diagnostics, candidate => candidate.Code == code);
        Assert.True(diagnostic.Span.End <= source.Length, $"{diagnostic} points past the program's text.");
        if (text is not null)
            Assert.Equal(text, source.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        // Reported once: no second diagnostic from glue written for a refused declaration.
        Assert.True(result.Diagnostics.Count == 1, string.Join(Environment.NewLine, result.Diagnostics));
    }

    /// <summary>Each misuse says what is wrong and names what it is about.</summary>
    [Theory]
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nextern \"b\" {\n    fun take(h: H)\n}",
        "Handle 'H' belongs to library \"a\" and cannot be passed to or returned by a function of \"b\": declare the function in \"a\"'s extern block, or the handle in this one.")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun open(ref h: H?): Int32\n}",
        "A ref handle is filled in place, so it is never null: declare 'ref ...: H' and pass a handle, for example H(), which holds nothing until the library writes it.")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun all(hs: List<H>)\n}",
        "'List<H>' holds a handle, which crosses the C ABI only as itself: a parameter, a ref parameter or the result.")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun make(): H free \"release\"\n}",
        "A handle result is released by 'H.dispose()', not by 'free'.")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    fun take(h: H<Int>)\n}", "Handle 'H' takes no type arguments.")]
    [InlineData("extern \"a\" {\n    handle H close h_close\n    handle H close other\n}", "Handle 'H' is already declared in this module.")]
    [InlineData("extern \"a\" {\n    handle String close h_close\n}", "'String' is a built-in type and cannot name a handle.")]
    [InlineData("extern \"a\" {\n    const A: Int32 = 1\n    const A: Int32 = \"two\"\n}", "Extern constant 'A' conflicts with an existing declaration.")]
    [InlineData("class A {}\nextern \"a\" {\n    const A: Int32 = 1\n}", "Extern constant 'A' conflicts with an existing declaration.")]
    [InlineData("extern \"a\" {\n    const A: Int32 = \"one\"\n}", "Int32 constant 'A' needs an integer literal.")]
    [InlineData("extern \"a\" {\n    const A: Int32 = 1.5\n}", "Int32 constant 'A' needs an integer literal.")]
    [InlineData("extern \"a\" {\n    const A: UInt8 = 256\n}", "256 is outside the range of UInt8, the type of constant 'A'.")]
    [InlineData("extern \"a\" {\n    const A: Float32 = 400000000000000000000000000000000000000.0\n}", "4E+38 is outside the range of Float32, the type of constant 'A'.")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 0\n}",
        "Pointer constant 'A' cannot be 0, which is NULL: declare the parameter 'Pointer?' and pass null.")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 1.5\n}",
        "Pointer constant 'A' needs an integer literal: the sentinel address, such as -1.")]
    [InlineData("extern \"a\" {\n    const A: Bool = 1\n}", "Bool constant 'A' needs true or false.")]
    [InlineData("extern \"a\" {\n    const A: String = 1\n}", "String constant 'A' needs a string literal without interpolation.")]
    [InlineData("extern \"a\" {\n    const A: Float = \"x\"\n}", "Float constant 'A' needs a number literal.")]
    [InlineData("extern \"a\" {\n    const A: List<Int> = 1\n}",
        "Extern constant 'A' has type 'List<Int>'; a constant is a Bool, a number type, a String or a Pointer.")]
    public void AMisuseSaysWhatIsWrong(string source, string message)
    {
        FletCompilationResult result = Compile(source);

        Assert.False(result.IsSuccess);
        // H<Int> is also FLET1225, the type's own arity, on the same text.
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == message);
        Assert.All(result.Diagnostics, diagnostic => Assert.True(diagnostic.Message == message || diagnostic.Code == "FLET1225",
            diagnostic.ToString()));
    }

    [Fact]
    public void AnErrorInTheCodeWrittenForAHandleIsReportedOnTheDeclarationItWasWrittenFor()
    {
        // The glue copies the program's types; a type that does not exist fails there, and the failure is moved to
        // the program's own declaration — each one to its own, not to the last.
        const string source = """
            extern "a" {
                handle H close h_close
                fun first(h: H, x: Nope)
                fun second(h: H): Missing
            }
            """;
        FletCompilationResult result = Compile(source);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
        HashSet<string> texts = [.. result.Diagnostics.Select(diagnostic =>
        {
            Assert.True(diagnostic.Span.End <= source.Length, $"{diagnostic} points past the program's text.");
            return source.Substring(diagnostic.Span.Start, diagnostic.Span.Length);
        })];
        Assert.Equal(["first", "second"], texts.Order());
    }

    [Fact]
    public void TheProgramsTextCannotPassForTheCodeWrittenForAHandle()
    {
        // A default value is copied into the glue after its header and after an owner marker: the header and the
        // marker the program's literal spells are not the compiler's, so the error lands on 'second' still.
        const string source = """
            // @froglet-extern-glue
            extern "a" {
                handle H close h_close
                fun first(h: H, note: String = "// @froglet-extern-glue")
                fun second(h: H, note: String = "x // @froglet-glue-owner 0 2"): Missing
            }
            """;
        FletCompilationResult result = Compile(source);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Diagnostics);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.True(diagnostic.Span.End <= source.Length, $"{diagnostic} points past the program's text.");
            Assert.Equal("second", source.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        });
    }

    [Fact]
    public void AnExternBlockTakesNoAnnotation()
    {
        // '@platform' would reach the block's first member only, and blanking it would leave the rest as broken text.
        const string source = "@platform(linux)\nextern \"m\" {\n    fun cos(x: Float): Float\n    fun sin(x: Float): Float\n}";
        FletCompilationResult result = Compile(source);

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, candidate => candidate.Code == "FLET1114");
        Assert.Equal("@platform(linux)", source.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        Assert.Contains("'@platform'", diagnostic.Message);
        Assert.Contains("first member only", diagnostic.Message);
        // A one-line extern takes its own annotation.
        Assert.DoesNotContain(Compile("@platform(linux)\nextern \"m\" fun cos(x: Float): Float").Diagnostics,
            candidate => candidate.Code == "FLET1114");
    }

    [Fact]
    public void AnEmptyHandleIsRefusedAtTheProgramsOwnLine()
    {
        // FLET3107 is thrown by the code written for the handle; it is reported where the program declared it, not
        // past the program's last line.
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            extern "m" {
                handle H close cos
                fun sin(h: H): Float
            }
            print(sin(H()));
            """;
        FletCompilationResult compilation = FletCompilation.Create(source, "empty.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult execution = machine.Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET3107", execution.Error!.Code);
        Assert.InRange(execution.Error.Position.Line, 1, 5);
    }

    [Fact]
    public void AnErrorInAHandlesOwnGlueIsReportedOnTheHandle()
    {
        // A release function the program declares gives the glue its result type; a class of the handle's name
        // collides with the class the glue writes.
        const string closing = """
            extern "a" {
                handle H close h_close
            }
            extern "a" fun h_close(pointer: Pointer): Missing
            """;
        FletCompilationResult result = Compile(closing);
        Assert.False(result.IsSuccess);
        int symbol = closing.IndexOf("h_close", StringComparison.Ordinal);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Span.Start == symbol && diagnostic.Span.Length == "h_close".Length);
        Assert.All(result.Diagnostics, diagnostic => Assert.True(diagnostic.Span.End <= closing.Length, diagnostic.ToString()));

        const string colliding = """
            class H {}
            extern "a" {
                handle H close h_close
            }
            """;
        result = Compile(colliding);
        Assert.False(result.IsSuccess);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.True(diagnostic.Span.End <= colliding.Length, diagnostic.ToString());
            Assert.True(diagnostic.Span.Start >= colliding.IndexOf("handle", StringComparison.Ordinal), diagnostic.ToString());
        });
    }

    [Fact]
    public void EveryShapeOfAHandleExternCompiles()
    {
        // Nothing is called, so the library is never loaded: this is the glue for each shape, compiled.
        FletCompilationResult result = Compile("""
            extern "a" {
                handle H close h_close
                fun h_close(h: H)
                fun poke(h: H)
                fun fill(h: H, ref count: Int32, scale: Int32 = 3): Int32
                fun reopen(ref h: H)
                fun refill(ref h: H): Int32
                fun name(h: H): String free "h_free_name"
                fun make(): H as "h_make"
                fun maybe(other: H?): H?
            }

            fun run(): Int32 {
                H h = make();
                poke(h);
                Int32 count = 1;
                Int32 filled = fill(h, ref count);
                reopen(h);
                Int32 again = refill(h);
                String text = name(h);
                H? same = maybe(null);
                h_close(h);
                if (same == null) {
                    return filled + count + again + text.length;
                }
                return 0;
            }
            """);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [Fact]
    public void APrivateFieldStaysPrivateInAModuleWithoutHandles()
    {
        // The handle glue alone may read its class's private pointer; a module without glue gives no one that right.
        FletCompilationResult result = Compile("""
            class Box {
                private var secret: Int = 1
            }
            fun peek(box: Box): Int {
                return box.secret;
            }
            """);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void AnExportedHandleIsVisibleToAnotherModuleAndAPrivateOneIsNot()
    {
        using TypeSystemTestKit.TemporaryProject project = new();
        project.Write("lib/things.flet", """
            extern "a" {
                export handle Shared close shared_close
                handle Hidden close hidden_close
                export fun shared_make(): Shared?
                fun hidden_make(): Hidden?
            }
            """);
        string visible = project.Write("visible.flet", """
            include lib.things as things;
            fun keep(shared: things.Shared?): Bool {
                things.Shared? made = things.shared_make();
                return shared == null && made == null;
            }
            """);
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(visible), visible).Compile(CreateHost());
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));

        // Neither a private handle nor the pointer of an exported one: only the glue of its own module reads that.
        foreach (string body in (string[])[
            "fun keep(hidden: things.Hidden?) {}",
            "fun keep() { things.hidden_make(); }",
            "fun peek(shared: things.Shared): Pointer? { return shared.__ffi_pointer; }"])
        {
            string hidden = project.Write("hidden.flet", "include lib.things as things;\n" + body + "\n");
            result = FletCompilation.Create(File.ReadAllText(hidden), hidden).Compile(CreateHost());
            Assert.False(result.IsSuccess, body);
        }
    }

    [Fact]
    public void AHandleIsNotAPointerAndAPointerIsNotAHandle()
    {
        // Two handles of one library are two types, and neither is the Pointer it holds.
        const string prelude = """
            extern "a" {
                handle Database close db_close
                handle Statement close st_close
                fun db_use(database: Database)
                fun raw(pointer: Pointer)
            }

            """;
        foreach (string body in (string[])[
            "fun f(s: Statement) { db_use(s); }",
            "fun f(d: Database) { raw(d); }",
            "fun f(p: Pointer) { db_use(p); }",
            "fun f(): Database { return 1; }"])
        {
            FletCompilationResult result = Compile(prelude + body);
            Assert.False(result.IsSuccess, body);
            Assert.All(result.Diagnostics, diagnostic => Assert.True(diagnostic.Span.Start >= prelude.Length,
                $"{body}: {diagnostic} is not on the call."));
        }
    }

    [Fact]
    public void ConstantsAreTheirLiteralsAtEveryUse()
    {
        // Nothing here calls the library, so it is never loaded: the constants exist at compile time only.
        StringWriter output = new();
        FletCompilationResult compilation = FletCompilation.Create("""
            extern "does-not-exist" {
                const ROW: Int32 = 100
                const NEGATIVE: Int8 = -128
                const MASK: UInt64 = 18446744073709551
                const HALF: Float32 = 0.5
                const RATIO: Float = -2
                const SMALL: Float = -2.5
                const NAME: String = "sqlite"
                const ON: Bool = true
                const TRANSIENT: Pointer = -1
                fun unused(destructor: Pointer)
            }

            Int32 row = ROW;
            print(row, NEGATIVE, MASK, HALF, RATIO, NAME, ON, ROW + 1);
            fun shadow(): Int {
                Int ROW = 5;
                ROW = ROW + 1;
                return ROW;
            }
            print(shadow(), SMALL);
            const LOCAL: Int = 7;
            fun twice(x: Int): Int {
                return x * 2;
            }
            var apply = twice;
            print(LOCAL, apply(LOCAL));
            """, "constants.flet").Compile(CreateHost(output));
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, CreateHost(output));
        FletExecutionResult run = machine.Execute();
        Assert.True(run.IsSuccess, run.Error?.ToString());
        Assert.Equal("100 -128 18446744073709551 0.5 -2 sqlite true 101\n6 -2.5\n7 14\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AnUndeclaredNameInAModuleWithConstantsIsNotAConstant()
    {
        FletCompilationResult result = Compile("extern \"a\" {\n    const A: Int32 = 1\n}\nfun f() {\n    B = 2;\n}");

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1206");
    }

    [Fact]
    public void AnExportedConstantIsImportedAsTheSameLiteral()
    {
        // The module frog bind generates (a raw extern block) and the facade beside it: the facade reads the
        // library's numbers through an import, by wildcard, by name, or by an include without alias.
        string folder = Directory.CreateTempSubdirectory("froglet-extern-const").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "raw.flet"), """
                export extern "does-not-exist" {
                    const ROW: Int32 = 100
                    const NAME: String = "sqlite"
                    const TRANSIENT: Pointer = -1
                    fun unused(destructor: Pointer)
                }
                extern "does-not-exist" {
                    const HIDDEN: Int32 = 7
                }
                """);
            File.WriteAllText(Path.Combine(folder, "facade.flet"), """
                import raw.{ROW};
                export fun row(): Int32 {
                    return ROW + 1;
                }
                """);
            StringWriter output = new();
            FletHost host = CreateHost(output);
            FletCompilationResult compilation = FletCompilation.Create("""
                import raw.*;
                import facade.row;
                print(ROW, NAME, row());
                """, Path.Combine(folder, "main.flet")).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            using (FletVirtualMachine machine = new(compilation.Module!, host))
                Assert.True(machine.Execute().IsSuccess);
            Assert.Equal("100 sqlite 101\n", output.ToString().ReplaceLineEndings("\n"));

            FletCompilationResult included = FletCompilation.Create("include raw;\nprint(ROW);\n",
                Path.Combine(folder, "included.flet")).Compile(CreateHost());
            Assert.True(included.IsSuccess, string.Join(Environment.NewLine, included.Diagnostics));

            // Private stays private, an imported constant is still not a variable, and a taken name is a conflict.
            FletCompilationResult hidden = FletCompilation.Create("import raw.HIDDEN;\n",
                Path.Combine(folder, "hidden.flet")).Compile(CreateHost());
            Assert.Contains(hidden.Diagnostics, diagnostic => diagnostic.Code == "FLET1306");
            FletCompilationResult assigned = FletCompilation.Create("import raw.ROW;\nROW = 5;\n",
                Path.Combine(folder, "assigned.flet")).Compile(CreateHost());
            Assert.Contains(assigned.Diagnostics, diagnostic => diagnostic.Code == "FLET1206");
            FletCompilationResult taken = FletCompilation.Create("import raw.ROW;\nfun ROW(): Int { return 1; }\n",
                Path.Combine(folder, "taken.flet")).Compile(CreateHost());
            Assert.Contains(taken.Diagnostics, diagnostic => diagnostic.Code == "FLET1308");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheOneLineFormAndTheBlockDeclareTheSameFunction()
    {
        // `extern "m" { fun cos(...) }` is `extern "m" fun cos(...)`: two of them are one redeclaration.
        FletCompilationResult result = Compile("""
            extern "m" fun cos(x: Float): Float
            extern "m" {
                fun cos(x: Float): Float
            }
            """);

        Assert.False(result.IsSuccess);
        Diagnostic duplicate = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1207");
        Assert.Equal(3, duplicate.Position.Line);
    }

    [Fact]
    public void ABlockOfOnlyFunctionsCallsLibmOnTheVirtualMachine()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            extern "m" {
                fun cos(x: Float): Float
                fun root(x: Float): Float as "sqrt"
                const NINE: Float = 9
            }
            print(cos(0.0) + root(NINE));
            """, "libm.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, host);
        Assert.True(machine.Execute().IsSuccess);
        Assert.Equal("4\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Theory]
    // The C backend checks only the half of resize's range a length's type can fail: a C compiler with
    // -Wtype-limits refuses a comparison that is always false (a CULong is a UInt32 on Windows).
    [InlineData("Int", true, true)]
    [InlineData("Int32", true, true)]
    [InlineData("UInt32", false, true)]
    [InlineData("UInt64", false, true)]
    [InlineData("Int16", true, false)]
    [InlineData("UInt8", false, false)]
    public void AResizeLengthIsCheckedOnlyWhereItsTypeCanBeOutOfRange(string type, bool negative, bool tooLarge)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create($$"""
            fun kernel(length: {{type}}): Int {
                List<UInt8> bytes = [];
                bytes.resize(length, 0);
                bytes.truncate(length);
                return bytes.length;
            }
            """, "resize.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string[] checks = [.. emitted.Source!.Split('\n').Where(line =>
            line.TrimStart().StartsWith("if (", StringComparison.Ordinal) &&
            (line.Contains(" < 0", StringComparison.Ordinal) || line.Contains("INT64_C(2147483591)", StringComparison.Ordinal)))];
        Assert.Equal(negative || tooLarge ? 2 : 0, checks.Length);
        Assert.All(checks, line =>
        {
            Assert.Equal(negative, line.Contains(" < 0", StringComparison.Ordinal));
            Assert.Equal(tooLarge, line.Contains("INT64_C(2147483591)", StringComparison.Ordinal));
        });
    }

    [Theory]
    // A List<UInt8> parameter of the native library reads its argument's bytes as they are: only a value typed
    // List<UInt8> is passed natively, and an Any, whose list the C code cannot check, leaves the function to the VM.
    [InlineData("List<UInt8>", true)]
    [InlineData("Any", false)]
    public void FromUtf8IsNativeOnlyForAListTypedAsBytes(string type, bool native)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create($$"""
            fun kernel(extra: Int): Int {
                {{type}} bytes = toUtf8("hi");
                return fromUtf8(bytes).length + extra;
            }
            """, "decode.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess == native, emitted.FailureReason?.ToString());
        if (!native)
            Assert.Equal("FLETC1511", emitted.FailureReason?.Code);
    }

    [Fact]
    public void CountIsAWordOfExternParametersOnly()
    {
        // Outside an extern, `count` after a type is not part of the parameter; a parameter named count still is.
        Assert.False(Compile("fun f(bytes: List<UInt8> count UInt32) {}").IsSuccess);
        FletCompilationResult named = Compile(
            "extern \"a\" fun g(count: Int32, bytes: List<UInt8> count UInt32)\nfun f(count: Int): Int { return count; }");
        Assert.True(named.IsSuccess, string.Join(Environment.NewLine, named.Diagnostics));
    }

    [Theory]
    // The prototype spells the count as the header does, and only a count narrower than a list can be long is
    // checked before the call.
    [InlineData("", "uint8_t *, size_t)", null)]
    [InlineData(" count UInt32", "uint8_t *, uint32_t)", null)]
    [InlineData(" count CULong", "uint8_t *, unsigned long)", null)]
    [InlineData(" count CLong", "uint8_t *, long)", null)]
    [InlineData(" count Int64", "uint8_t *, int64_t)", null)]
    [InlineData(" count UInt8", "uint8_t *, uint8_t)", "> 255)")]
    [InlineData(" count Int16", "uint8_t *, int16_t)", "> 32767)")]
    public void TheCBackendPassesTheCountAsItsDeclaredCType(string count, string prototype, string? check)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create($$"""
            extern "a" fun crc(bytes: List<UInt8>{{count}}): Int32
            fun kernel(extra: Int): Int {
                List<UInt8> bytes = [1, 2, 3];
                return crc(bytes) + extra;
            }
            """, "count.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("flet_extern_crc(" + prototype, emitted.Source!.Replace("const uint8_t", "uint8_t"));
        string[] checks = [.. emitted.Source!.Split('\n').Where(line => line.Contains("is longer than its count"))];
        if (check is null)
            Assert.Empty(checks);
        else
            Assert.Contains(check, Assert.Single(checks));
    }

    [Fact]
    public void CLongAndCULongAreThePlatformsLong()
    {
        Assert.True(FletTypeFacts.TryGetNumericType(FletTypeFacts.CLong, out FletNumericType? signed));
        Assert.True(FletTypeFacts.TryGetNumericType(FletTypeFacts.CULong, out FletNumericType? unsigned));
        int bits = OperatingSystem.IsWindows() ? 32 : 64;
        Assert.Equal(bits, signed!.BitWidth);
        Assert.True(signed.IsSigned);
        Assert.Equal(bits, unsigned!.BitWidth);
        Assert.True(unsigned.IsUnsigned);
        Assert.Contains(FletTypeFacts.CLong, FletTypeFacts.BuiltInTypeNames);
    }
}
