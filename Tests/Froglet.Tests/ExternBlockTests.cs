using Froglet.Compilation;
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
    // Constants: literals of a scalar type, never NULL.
    [InlineData("extern \"a\" {\n    const A: Int32 = 1\n    const A: Int32 = 2\n}", "FLET1861", "A")]
    [InlineData("extern \"a\" {\n    const A: Int32 = \"one\"\n}", "FLET1861", "\"one\"")]
    [InlineData("extern \"a\" {\n    const A: UInt8 = 256\n}", "FLET1861", "256")]
    [InlineData("extern \"a\" {\n    const A: Int8 = -129\n}", "FLET1861", "-129")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 0\n}", "FLET1861", "0")]
    [InlineData("extern \"a\" {\n    const A: Pointer = 1.5\n}", "FLET1861", "1.5")]
    [InlineData("extern \"a\" {\n    const A: List<Int> = 1\n}", "FLET1861", "1")]
    [InlineData("extern \"a\" {\n    const A: Int = 1 + 2\n}", "FLET1861", "1 + 2")]
    [InlineData("extern \"a\" {\n    const A: Int32 = 1\n}\nfun f() {\n    A = 2;\n}", "FLET1206", "A")]
    // The block's own grammar.
    [InlineData("fun f() {\n    extern \"a\" {\n        fun g()\n    }\n}", "FLET1854", null)]
    [InlineData("extern \"a\" {\n    handle H h_close\n}", "FLET1103", null)]
    [InlineData("extern \"a\" {\n    var x = 1\n}", "FLET1103", null)]
    [InlineData("extern \"a\" {\n    handle H close h_close\n}\nfun f(h: H): Int {\n    return h.__ffi_pointer;\n}", null, "h.__ffi_pointer")]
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
                const NAME: String = "sqlite"
                const ON: Bool = true
                const TRANSIENT: Pointer = -1
                fun unused(destructor: Pointer)
            }

            Int32 row = ROW;
            print(row, NEGATIVE, MASK, HALF, RATIO, NAME, ON, ROW + 1);
            fun shadow(): Int {
                Int ROW = 5;
                return ROW;
            }
            print(shadow());
            """, "constants.flet").Compile(CreateHost(output));
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine machine = new(compilation.Module!, CreateHost(output));
        FletExecutionResult run = machine.Execute();
        Assert.True(run.IsSuccess, run.Error?.ToString());
        Assert.Equal("100 -128 18446744073709551 0.5 -2 sqlite true 101\n5\n", output.ToString().ReplaceLineEndings("\n"));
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
