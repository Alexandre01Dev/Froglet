using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>Default parameter values and named arguments (phase A3).</summary>
public sealed class NamedArgumentTests
{
    [Fact]
    public void Defaults_FillOmittedTrailingArguments()
    {
        string output = Run("""
            fun greet(name: String, greeting: String = "Hello", times: Int = 1): String {
                var result = "";
                for (i in 0..times) { result = result + greeting + " " + name + ";"; }
                return result;
            }
            print(greet("Kat"));
            print(greet("Kat", "Hi"));
            print(greet("Kat", "Hi", 2));
            """);

        Assert.Equal("Hello Kat;\nHi Kat;\nHi Kat;Hi Kat;\n", output);
    }

    [Fact]
    public void NamedArguments_BindByNameInAnyOrder()
    {
        string output = Run("""
            fun move(x: Int, y: Int, dx: Int = 0, dy: Int = 0): Int {
                return (x + dx) * 100 + (y + dy);
            }
            print(move(1, 2, dy: -5));
            print(move(dy: 3, x: 10, y: 20));
            print(move(1, y: 2, dx: 4));
            """);

        Assert.Equal("97\n1023\n502\n", output);
    }

    [Fact]
    public void NegativeAndNullDefaultsAreConstants()
    {
        string output = Run("""
            fun pick(a: Int = -3, label: String? = null): Int {
                if (label == null) { return a; }
                return 0;
            }
            print(pick());
            print(pick(label: "x"));
            """);

        Assert.Equal("-3\n0\n", output);
    }

    [Fact]
    public void ListAndMapDefaults_AreFreshAtEveryCall()
    {
        string output = Run("""
            fun collect(value: Int, into: List = []): Int {
                into.add(value);
                return into.length;
            }
            print(collect(1));
            print(collect(2));
            fun config(options: Map = {debug: false}): Bool { return options["debug"]; }
            print(config());
            """);

        Assert.Equal("1\n1\nfalse\n", output);
    }

    [Fact]
    public void MethodsConstructorsAndStaticMethods_AcceptDefaultsAndNames()
    {
        string output = Run("""
            class Box {
                var width: Int = 0;
                var height: Int = 0;
                init(width: Int = 1, height: Int = 1) {
                    this.width = width;
                    this.height = height;
                }
                fun area(scale: Int = 1): Int { return this.width * this.height * scale; }
                static fun square(side: Int = 2): Box { return Box(side, side); }
            }
            print(Box().area());
            print(Box(height: 3).area());
            print(Box(2, 3).area(scale: 10));
            print(Box.square().area());
            print(Box.square(side: 5).area());
            """);

        Assert.Equal("1\n3\n60\n4\n25\n", output);
    }

    [Fact]
    public void UnknownName_ReportsSuggestion()
    {
        FletCompilationResult result = Compile("""
            fun move(x: Int, dx: Int = 0): Int { return x + dx; }
            move(1, dz: 2);
            """);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1290");
        Assert.Contains("Did you mean 'dx'?", diagnostic.Message);
    }

    [Fact]
    public void DuplicatePositionalAfterNamedAndMissingRequired_AreReported()
    {
        Assert.Contains(Compile("""
            fun f(a: Int, b: Int = 0): Int { return a + b; }
            f(1, a: 2);
            """).Diagnostics, d => d.Code == "FLET1291");

        Assert.Contains(Compile("""
            fun f(a: Int, b: Int = 0): Int { return a + b; }
            f(b: 1, 2);
            """).Diagnostics, d => d.Code == "FLET1292");

        FletCompilationResult missing = Compile("""
            fun f(a: Int, b: Int, c: Int = 0): Int { return a + b + c; }
            f(c: 1, a: 2);
            """);
        Diagnostic diagnostic = Assert.Single(missing.Diagnostics, d => d.Code == "FLET1293");
        Assert.Contains("'b'", diagnostic.Message);
        Assert.DoesNotContain(missing.Diagnostics, d => d.Code == "FLET1205");
    }

    [Fact]
    public void ArityError_DescribesTheAcceptedRange()
    {
        FletCompilationResult result = Compile("""
            fun f(a: Int, b: Int = 0): Int { return a + b; }
            f(1, 2, 3);
            """);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1205");
        Assert.Contains("between 1 and 2", diagnostic.Message);
    }

    [Fact]
    public void Declarations_RejectNonConstantMisplacedRefAndMistypedDefaults()
    {
        Assert.Contains(Compile("""
            var base = 3;
            fun f(a: Int = base): Int { return a; }
            """).Diagnostics, d => d.Code == "FLET1295");

        Assert.Contains(Compile("""
            fun f(a: Int = 1, b: Int): Int { return a + b; }
            """).Diagnostics, d => d.Code == "FLET1296");

        Assert.Contains(Compile("""
            fun f(ref a: Int = 1): Void { }
            """).Diagnostics, d => d.Code == "FLET1298");

        Assert.Contains(Compile("""
            fun f(a: Int = "one"): Int { return 0; }
            """).Diagnostics, d => d.Code == "FLET1216");
    }

    [Fact]
    public void NamedArgumentsToNativesAndCollections_AreRejected()
    {
        Assert.Contains(Compile("print(value: 1);").Diagnostics, d => d.Code == "FLET1294");
        Assert.Contains(Compile("""
            var items = [];
            items.add(value: 1);
            """).Diagnostics, d => d.Code == "FLET1297");
    }

    [Fact]
    public void ExistingPositionalCalls_AreUnchanged()
    {
        string output = Run("""
            fun add(a: Int, b: Int): Int { return a + b; }
            print(add(20, 22));
            """);

        Assert.Equal("42\n", output);
        Assert.Contains(Compile("""
            fun add(a: Int, b: Int): Int { return a + b; }
            add(1);
            """).Diagnostics, d => d.Code == "FLET1205");
    }

    [Fact]
    public void IlBackend_RunsBoundCallsLikeTheVm()
    {
        const string source = """
            fun move(x: Int, y: Int = 0, dy: Int = 0): Int { return x + y + dy; }
            print(move(1));
            print(move(dy: 5, x: 1));
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, Format(compilation));

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();

        Assert.Equal("1\n6\n", output.ToString().ReplaceLineEndings("\n"));
    }

    private static string Run(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, Format(compilation));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source).Compile(CreateHost(TextWriter.Null));

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
