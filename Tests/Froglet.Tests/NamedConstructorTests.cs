using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Named constructors (<c>init polar(...)</c>, called <c>Point.polar(...)</c>), <c>super(...)</c> and
/// <c>super.name(...)</c>, and named constructors as function values (FROGLET_SPEC.md §10). Programs that run are
/// run on the virtual machine, as typed IL and as native C, and must give the same answer on all three.
/// </summary>
public sealed class NamedConstructorTests
{
    private const int Timeout = 120_000;

    private const string PointClass = """
        class Point {
            var x: Int
            var y: Int
            init(x: Int, y: Int) { this.x = x; this.y = y; }
            init origin() { this.x = 0; this.y = 0; }
            init diagonal(size: Int) { this.x = size; this.y = size; }
            init scaled(other: Point, factor: Int = 2) {
                this.x = other.x * factor
                this.y = other.y * factor
            }
        }
        """;

    [Fact(Timeout = Timeout)]
    public Task TheParserKeepsTheNameOfANamedConstructor() => Run(() =>
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            class Point {
                init() {}
                init polar(radius: Float, degrees: Float) {}
            }
            """);
        Assert.Empty(tree.Diagnostics);
        ClassDeclarationSyntax point = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[0]);
        ConstructorDeclarationSyntax unnamed = Assert.IsType<ConstructorDeclarationSyntax>(point.Members[0]);
        ConstructorDeclarationSyntax polar = Assert.IsType<ConstructorDeclarationSyntax>(point.Members[1]);
        Assert.Null(unnamed.NameToken);
        Assert.Equal("polar", polar.NameToken?.Text);
        Assert.Equal(2, polar.Parameters.Count);
    });

    [Fact(Timeout = Timeout)]
    public Task NamedConstructorsBuildInstancesOnEveryTier() => Run(() => AssertTiersAgree($$"""
        {{PointClass}}
        fun kernel(iterations: Int): Int {
            var a = Point(iterations, 2)
            var b = Point.origin()
            var c = Point.diagonal(3)
            var d = Point.scaled(c)
            var e = Point.scaled(factor: 10, other: a)
            return a.x + a.y * 10 + b.x + c.y * 100 + d.x * 1000 + e.x * 10000 + e.y * 100000
        }
        """, 5, "ok 2506325"));

    [Fact(Timeout = Timeout)]
    public Task MetadataListsEveryConstructorWithItsName() => Run(() =>
    {
        BytecodeModule module = Compile(PointClass);
        FletClass point = Assert.Single(module.Classes);
        Assert.NotNull(point.Constructor);
        Assert.Null(point.Constructor!.Name);
        Assert.Equal([null, "origin", "diagonal", "scaled"], point.Constructors.Select(constructor => constructor.Name));
        Assert.Equal("Point.diagonal", module.Functions[point.Constructors[2].FunctionId].Name);
    });

    [Fact(Timeout = Timeout)]
    public Task AClassWithOnlyNamedConstructorsHasNoUnnamedOne() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Color {
                var rgb: Int = 0
                init hex(value: Int) { this.rgb = value; }
            }
            var red = Color.hex(16711680)
            var unset = Color()
            """);
        FletClass color = Assert.Single(module.Classes);
        Assert.Null(color.Constructor);
        Assert.Equal("hex", Assert.Single(color.Constructors).Name);
        Assert.Equal("ok 16711680 0", Execute(module, "red.rgb", "unset.rgb"));
    });

    [Fact(Timeout = Timeout)]
    public Task EachNamedConstructorMustAssignRequiredFieldsOnEveryPath() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            class Owner {
                init(id: Int) {}
            }
            class Point {
                var owner: Owner
                init(owner: Owner) { this.owner = owner; }
                init maybe(flag: Bool) {
                    if (flag) { this.owner = Owner(1); }
                }
            }
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1433", diagnostic.Code);
        Assert.Contains("Point.maybe", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task ANamedConstructorMayWriteReadonlyFields() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Tag {
                readonly label: String = "none"
                init named(label: String) { this.label = label; }
            }
            var tag = Tag.named("frog")
            """);
        Assert.Equal("ok frog", Execute(module, "tag.label"));
    });

    [Theory(Timeout = Timeout)]
    [InlineData("init polar() {}\n static fun polar(): Int { return 1; }")]
    [InlineData("static fun polar(): Int { return 1; }\n init polar() {}")]
    [InlineData("static var polar: Int = 1\n init polar() {}")]
    [InlineData("init polar() {}\n fun polar(): Int { return 1; }")]
    [InlineData("var polar: Int = 1\n init polar() {}")]
    [InlineData("init polar() {}\n init polar() {}")]
    public Task ANamedConstructorSharesTheStaticNamespace(string members) => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            class Point {
                {{members}}
            }
            """);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1402");
    });

    [Fact(Timeout = Timeout)]
    public Task AnUnknownNamedConstructorIsReported() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            {{PointClass}}
            var p = Point.polar(1, 2)
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1438", diagnostic.Code);
        Assert.Contains("named constructor", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task ArityAndTypeMistakesNameTheNamedConstructor() => Run(() =>
    {
        FletCompilationResult arity = CompileWith($$"""
            {{PointClass}}
            var p = Point.diagonal(1, 2)
            """);
        Diagnostic diagnostic = Assert.Single(arity.Diagnostics);
        Assert.Equal("FLET1205", diagnostic.Code);
        Assert.Contains("Point.diagonal", diagnostic.Message, StringComparison.Ordinal);

        FletCompilationResult type = CompileWith($$"""
            {{PointClass}}
            var p = Point.diagonal("three")
            """);
        Assert.Contains(type.Diagnostics, candidate => candidate.Code == "FLET1216");
    });

    [Fact(Timeout = Timeout)]
    public Task AnAbstractClassCannotBeBuiltThroughANamedConstructor() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            abstract class Shape {
                init unit() {}
            }
            var s = Shape.unit()
            """);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1428");
    });

    [Fact(Timeout = Timeout)]
    public Task SuperRunsTheBaseConstructorsOnEveryTier() => Run(() => AssertTiersAgree("""
        class Base {
            var a: Int = 0
            var b: Int = 0
            init(a: Int) { this.a = a; }
            init both(a: Int, b: Int) { this.a = a; this.b = b; }
        }
        class Derived extends Base {
            var c: Int = 0
            init(a: Int, c: Int) {
                super(a)
                this.c = c
            }
            init all(a: Int, b: Int, c: Int) {
                super.both(a, b)
                this.c = c
            }
            init noBase(c: Int) { this.c = c; }
        }
        fun kernel(iterations: Int): Int {
            var one = Derived(iterations, 3)
            var two = Derived.all(1, 2, 3)
            var three = Derived.noBase(9)
            return one.a + one.c * 10 + two.a * 100 + two.b * 1000 + two.c * 10000 + three.a * 100000 +
                three.c * 1000000
        }
        """, 7, "ok 9032137"));

    [Fact(Timeout = Timeout)]
    public Task SuperWithoutArgumentsIsAllowedWhenTheBaseDeclaresNoConstructor() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Base { var a: Int = 4 }
            class Derived extends Base {
                init() { super(); }
            }
            var d = Derived()
            """);
        Assert.Equal("ok 4", Execute(module, "d.a"));

        FletCompilationResult withArguments = CompileWith("""
            class Base { var a: Int = 4 }
            class Derived extends Base {
                init() { super(1); }
            }
            """);
        Assert.Contains(withArguments.Diagnostics, diagnostic => diagnostic.Code == "FLET1205");
    });

    [Theory(Timeout = Timeout)]
    [InlineData("init(a: Int) { this.c = a; super(a); }")]
    [InlineData("init(a: Int) { super(a); super(a); }")]
    [InlineData("init(a: Int) { if (a > 0) { super(a); } }")]
    [InlineData("init(a: Int) { var f = fun() { super(a); }; }")]
    [InlineData("fun reset(): Void { super(1); }")]
    [InlineData("fun reset(): Void { super.both(1, 2); }")]
    public Task SuperConstructorCallsAreOnlyAllowedFirst(string member) => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            class Base {
                var a: Int = 0
                init(a: Int) { this.a = a; }
                init both(a: Int, b: Int) { this.a = a + b; }
            }
            class Derived extends Base {
                var c: Int = 0
                {{member}}
            }
            """);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1446");
    });

    [Fact(Timeout = Timeout)]
    public Task SuperNeedsAUserBaseClass() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            class Alone {
                init() { super(); }
            }
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1446", diagnostic.Code);
        Assert.Contains("does not extend", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task ANamedConstructorIsAFunctionValueOnEveryTier() => Run(() => AssertTiersAgree($$"""
        {{PointClass}}
        fun build(make: fun(Int): Point, size: Int): Point { return make(size); }
        fun kernel(iterations: Int): Int {
            var diagonal: fun(Int): Point = Point.diagonal
            var first = diagonal(iterations)
            var second = build(Point.diagonal, 4)
            var make = Point.origin
            var third = make()
            return first.x + second.y * 10 + third.x * 100
        }
        """, 3, "ok 43"));

    [Fact(Timeout = Timeout)]
    public Task ANamedConstructorValueHasAFunctionType() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            {{PointClass}}
            var wrong: fun(String): Point = Point.diagonal
            """);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    });

    [Fact(Timeout = Timeout)]
    public Task ANamedConstructionAllocatesSoRealTimeCallbacksRefuseIt() => Run(() =>
    {
        FletCompilationResult compilation = FletCompilation.Create($$"""
            {{PointClass}}
            on game.update(dt: Float) {
                var p = Point.origin();
            }
            """).Compile(new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build());
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("allocates", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task TheReadmeExampleRuns() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Point {
                var x: Float = 0.0
                var y: Float = 0.0
                init(x: Float, y: Float) { this.x = x; this.y = y; }
                init origin() {}
                init onAxis(x: Float) { this.x = x; }
            }

            class Pixel extends Point {
                var color: Int = 0
                init lit(x: Float, color: Int) {
                    super.onAxis(x)
                    this.color = color
                }
            }

            var p = Point.onAxis(2.0)
            var make: fun(Float): Point = Point.onAxis
            var q = make(3.0)
            var pixel = Pixel.lit(4.0, 7)
            """);
        Assert.Equal("ok 2 3 4 7", Execute(module, "p.x", "q.x", "pixel.x", "pixel.color"));
    });

    // ---------------------------------------------------------------------------------------------------

    private static Task Run(Action body) => Task.Run(body);

    private static FletCompilationResult CompileWith(string source) =>
        FletCompilation.Create(source, "constructors.flet").Compile(CBackendTests.Host);

    private static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = CompileWith(source);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    /// <summary>Runs the module, then reads globals, written as fields of globals (<c>red.rgb</c>).</summary>
    private static string Execute(BytecodeModule module, params string[] reads)
    {
        using FletVirtualMachine machine = new(module, CBackendTests.Host);
        FletExecutionResult execution = machine.Execute();
        if (!execution.IsSuccess)
            return $"error {execution.Error?.Code}";
        List<string> values = [];
        foreach (string read in reads)
        {
            string[] path = read.Split('.');
            Assert.True(machine.TryGetGlobal(path[0], out FletValue value), $"No global '{path[0]}'.");
            for (int index = 1; index < path.Length; index++)
                Assert.True(value.AsObject().TryGetField(path[index], out value), $"No field '{path[index]}'.");
            values.Add(value.ToString());
        }
        return "ok " + string.Join(" ", values);
    }

    /// <summary>
    /// Compiles <c>kernel(iterations: Int): Int</c> and checks the VM, typed IL and native C give
    /// <paramref name="expected"/>. Native C is skipped only when no C compiler is installed.
    /// </summary>
    internal static void AssertTiersAgree(string source, long argument, string expected)
    {
        BytecodeModule module = CBackendTests.Compile(source);
        Assert.Equal(expected, CBackendTests.RunOnVirtualMachine(module, argument));
        Assert.Equal(expected, CBackendTests.RunOnIl(module, argument));
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is { } compiler)
            Assert.Equal(expected, CBackendTests.BuildAndRun(compiler, emitted, argument));
    }
}
