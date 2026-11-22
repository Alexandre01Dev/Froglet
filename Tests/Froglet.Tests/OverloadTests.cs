using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Disjoint overloads (FROGLET_SPEC.md §10): functions, methods, static methods and constructors may share a name
/// when no call can fit two of them. One test per overlap rule and per error, the user's own cases, the bytecode
/// names, and programs run on the VM, typed IL and native C, including gradual arguments chosen at run time.
/// </summary>
public sealed class OverloadTests
{
    private const int Timeout = 120_000;

    private const string Types = """
        interface Named { fun name(): String }
        interface Sized { fun size(): Int }
        class Shape { var id: Int = 0 }
        class Circle extends Shape { var radius: Int = 1 }
        class Square extends Shape { var side: Int = 2 }
        class Other { var value: Int = 3 }
        struct Plain { var a: Int = 0 }
        struct Labelled : Named {
            var label: String = "l"
            fun name(): String { return this.label; }
        }
        record Pair { left: Int, right: Int }
        record Range { low: Int, high: Int }
        enum Mode { On, Off }
        enum Level { Low, High }
        """;

    // ---------------------------------------------------------------------------------------------------
    // Declarations: one case per overlap rule
    // ---------------------------------------------------------------------------------------------------

    [Theory(Timeout = Timeout)]
    // The user's own cases.
    [InlineData("init()", "init(x: Any)", true)]
    [InlineData("init(x: Any)", "init(x: Int)", false)]
    [InlineData("init(a: Any, b: Int)", "init(a: Any, b: String)", true)]
    // Any, and an untyped parameter, overlap every type.
    [InlineData("init(x: Any)", "init(x: String)", false)]
    [InlineData("init(x)", "init(x: Circle)", false)]
    [InlineData("init(x: Any)", "init(x: List<Int>)", false)]
    // Every numeric type overlaps every other, units included.
    [InlineData("init(x: Int)", "init(x: Float)", false)]
    [InlineData("init(x: Int32)", "init(x: Int64)", false)]
    [InlineData("init(x: UInt8)", "init(x: Float32)", false)]
    [InlineData("init(x: Float)", "init(x: Duration)", false)]
    [InlineData("init(x: Int)", "init(x: Angle)", false)]
    // T overlaps T?, two nullable types overlap through null, and T? does not overlap an unrelated U.
    [InlineData("init(x: Int)", "init(x: Int?)", false)]
    [InlineData("init(x: Int?)", "init(x: String?)", false)]
    [InlineData("init(x: Int?)", "init(x: String)", true)]
    // A class overlaps its subclasses; unrelated classes are disjoint.
    [InlineData("init(x: Shape)", "init(x: Circle)", false)]
    [InlineData("init(x: Circle)", "init(x: Square)", true)]
    [InlineData("init(x: Circle)", "init(x: Other)", true)]
    // A class overlaps every interface; a struct only the interfaces it implements; two interfaces overlap.
    [InlineData("init(x: Named)", "init(x: Other)", false)]
    [InlineData("init(x: Named)", "init(x: Sized)", false)]
    [InlineData("init(x: Named)", "init(x: Plain)", true)]
    [InlineData("init(x: Named)", "init(x: Labelled)", false)]
    [InlineData("init(x: Plain)", "init(x: Other)", true)]
    // Two instantiations of one generic type overlap; different containers do not.
    [InlineData("init(x: List<Int>)", "init(x: List<String>)", false)]
    [InlineData("init(x: List<Int>)", "init(x: Map<String, Int>)", true)]
    [InlineData("init(x: fun(Int): Int)", "init(x: fun(String): Int)", false)]
    // String, Bool, numbers, each record and each enum are disjoint from each other.
    [InlineData("init(x: String)", "init(x: Bool)", true)]
    [InlineData("init(x: String)", "init(x: Int)", true)]
    [InlineData("init(x: Bool)", "init(x: Float)", true)]
    [InlineData("init(x: Pair)", "init(x: Range)", true)]
    [InlineData("init(x: Mode)", "init(x: Level)", true)]
    [InlineData("init(x: Pair)", "init(x: Mode)", true)]
    [InlineData("init(x: Pair)", "init(x: Int)", true)]
    // Arity: different counts are disjoint, unless a default lets one accept the other's count.
    [InlineData("init(a: Int)", "init(a: Int, b: Int)", true)]
    [InlineData("init(a: Int)", "init(a: Int, b: Int = 0)", false)]
    [InlineData("init(a: Int, b: String = \"\")", "init(a: Int, b: Bool)", true)]
    // Named arguments: (a: Int, b: String) and (b: String, a: Int) differ by position, but f(a: 1, b: "x") fits both.
    [InlineData("init(a: Int, b: String)", "init(b: String, a: Int)", false)]
    [InlineData("init(a: Int, b: String)", "init(c: String, d: Int)", true)]
    // A ref parameter only accepts a ref argument.
    [InlineData("init(ref x: Int)", "init(x: Int)", true)]
    public Task TwoConstructorsCoexistOnlyWhenDisjoint(string first, string second, bool allowed) => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            {{Types}}
            class Subject {
                {{first}} {}
                {{second}} {}
            }
            """);
        if (allowed)
        {
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            return;
        }
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1442", diagnostic.Code);
        Assert.Contains("Subject.init", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task TheOverlapMessageNamesBothDeclarations() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            fun area(size: Int): Int { return size; }
            fun area(size: Float): Int { return 2; }
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1442", diagnostic.Code);
        Assert.Contains("area(size: Float)", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("area(size: Int)", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("line 1", diagnostic.Message, StringComparison.Ordinal);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("fun f(x: Int): Int { return 1; }\nfun f(x: Int): Int { return 2; }", "FLET1207")]
    [InlineData("fun f(x: Int): Int { return 1; }\nfun f(y: Int): String { return \"\"; }", "FLET1207")]
    [InlineData("fun f<T>(x: T): T { return x; }\nfun f(x: Int): Int { return 1; }", "FLET1445")]
    [InlineData("fun f(x: Int): Int { return 1; }\nfun f<T>(x: T): T { return x; }", "FLET1445")]
    [InlineData("class C {\n init(x: Int) {}\n init(y: Int) {}\n}", "FLET1402")]
    [InlineData("class C {\n init make(x: Int) {}\n init make(y: Int) {}\n}", "FLET1402")]
    [InlineData("class C {\n fun m(x: Int): Int { return 1; }\n fun m(y: Int): Int { return 2; }\n}", "FLET1402")]
    [InlineData("class C {\n fun m(x: Int): Int { return 1; }\n static fun m(x: String): Int { return 2; }\n}", "FLET1402")]
    [InlineData("class C {\n fun toString(): String { return \"\"; }\n fun toString(x: Int): String { return \"\"; }\n}", "FLET1444")]
    [InlineData("class C {\n fun dispose(): Void {}\n fun dispose(x: Int): Void {}\n}", "FLET1444")]
    [InlineData("class C {\n static fun m(x: Int): Int { return 1; }\n static fun m(x: Float): Int { return 2; }\n}", "FLET1442")]
    [InlineData("class C {\n init named(x: Any) {}\n init named(x: String) {}\n}", "FLET1442")]
    public Task DeclarationsThatCannotFormAnOverloadSetAreReported(string declarations, string code) => Run(() =>
    {
        FletCompilationResult compilation = CompileWith(declarations);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Fact(Timeout = Timeout)]
    public Task AMethodOverridesTheInheritedOverloadWithItsParameterTypes() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Base {
                fun describe(): String { return "base"; }
                fun describe(label: String): String { return "base " + label; }
            }
            class Derived extends Base {
                override fun describe(label: String): String { return "derived " + label; }
                fun describe(count: Int): String { return "count"; }
            }
            """);
        FletClass derived = module.Classes.Single(definition => definition.Name == "Derived");
        // Base declares two overloads, so both carry their types; the override keeps the inherited name.
        Assert.Equal(["describe()", "describe(Int)", "describe(String)"],
            derived.Methods.Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.All(derived.Methods, method => Assert.Equal("describe", method.SourceName));
        FletMethod overriding = derived.Methods.Single(method => method.Name == "describe(String)");
        Assert.Equal("Derived.describe(String)", module.Functions[overriding.FunctionId].Name);
    });

    [Theory(Timeout = Timeout)]
    // Overlapping an inherited overload without matching it is neither an override nor an overload.
    [InlineData("fun describe(x: Float): String { return \"\"; }", "FLET1425")]
    [InlineData("fun describe(x: Any): String { return \"\"; }", "FLET1425")]
    // Same parameters, another return type.
    [InlineData("fun describe(x: Int): Int { return 1; }", "FLET1425")]
    // override with no inherited overload of these types.
    [InlineData("override fun describe(x: String): String { return \"\"; }", "FLET1425")]
    [InlineData("override fun other(x: String): String { return \"\"; }", "FLET1430")]
    public Task InheritanceRulesForOverloads(string member, string code) => Run(() =>
    {
        FletCompilationResult compilation = CompileWith($$"""
            class Base {
                fun describe(x: Int): String { return "int"; }
            }
            class Derived extends Base {
                {{member}}
            }
            """);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Fact(Timeout = Timeout)]
    public Task ADisjointMethodInADerivedClassIsANewOverload() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Base {
                fun describe(x: Int): String { return "int"; }
            }
            class Derived extends Base {
                fun describe(x: String): String { return "string"; }
            }
            var d = Derived()
            var a = d.describe(1)
            var b = d.describe("one")
            """);
        Assert.Equal("ok int string", Execute(module, "a", "b"));
        // The base class keeps its plain name; only the new overload is named by its types.
        Assert.Equal("describe", Assert.Single(module.Classes.Single(definition => definition.Name == "Base").Methods).Name);
    });

    // ---------------------------------------------------------------------------------------------------
    // Names
    // ---------------------------------------------------------------------------------------------------

    [Fact(Timeout = Timeout)]
    public Task ANameDeclaredOnceKeepsItsPlainName() => Run(() =>
    {
        BytecodeModule module = Compile("""
            fun lone(x: Int): Int { return x; }
            fun pair(x: Int): Int { return x; }
            fun pair(x: String, y: Bool = true): Int { return 0; }
            class Point {
                init(x: Int) {}
                init origin() {}
                init polar(r: Float, d: Float) {}
                init polar(text: String) {}
                static fun make(): Point { return Point.origin(); }
            }
            """);
        string[] names = module.Functions.Select(function => function.Name).ToArray();
        Assert.Contains("lone", names);
        Assert.Contains("pair(Int)", names);
        Assert.Contains("pair(String,Bool)", names);
        Assert.Contains("Point.init", names);
        Assert.Contains("Point.origin", names);
        Assert.Contains("Point.polar(Float,Float)", names);
        Assert.Contains("Point.polar(String)", names);
        Assert.Contains("Point.make", names);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("area(Circle)", "area", "circle", "area_circle")]
    [InlineData("place(Int,String)", "place", "int_string", "place_int_string")]
    [InlineData("sum(List<Int>)", "sum", "list_int", "sum_list_int")]
    [InlineData("Point.polar(Float,Float)", "Point.polar", "float_float", "Point_polar_float_float")]
    [InlineData("reset()", "reset", "none", "reset_none")]
    [InlineData("swap(ref Int,Int?)", "swap", "ref_int_int", "swap_ref_int_int")]
    [InlineData("lone", "lone", null, "lone")]
    [InlineData("Point.init", "Point.init", null, "Point_init")]
    public Task ReadableNamesComeFromTheParameterTypes(string name, string source, string? suffix, string identifier) =>
        Run(() =>
        {
            Assert.Equal(suffix is not null, FletOverloadNames.IsOverloadName(name));
            Assert.Equal(source, FletOverloadNames.SourceName(name));
            Assert.Equal(suffix, FletOverloadNames.ReadableSuffix(name));
            Assert.Equal(identifier, FletOverloadNames.ReadableIdentifier(name));
        });

    // ---------------------------------------------------------------------------------------------------
    // Calls
    // ---------------------------------------------------------------------------------------------------

    [Fact(Timeout = Timeout)]
    public Task ACallThatFitsNoOverloadListsThemAll() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            fun show(value: Int): String { return "int"; }
            fun show(value: String): String { return "string"; }
            var shown = show(true)
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1441", diagnostic.Code);
        Assert.Contains("(Bool)", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("show(value: Int) (line 1)", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("show(value: String) (line 2)", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task NamedArgumentsAndDefaultsSelectAnOverload() => Run(() =>
    {
        BytecodeModule module = Compile("""
            fun place(x: Int, y: Int = 0): String { return "xy"; }
            fun place(label: String, size: Int = 1): String { return "label"; }
            var a = place(1)
            var b = place(label: "frog")
            var c = place(y: 2, x: 1)
            var d = place("frog", size: 3)
            """);
        Assert.Equal("ok xy label xy label", Execute(module, "a", "b", "c", "d"));
    });

    [Fact(Timeout = Timeout)]
    public Task TheReturnTypeIsTheChosenOverloads() => Run(() =>
    {
        FletCompilationResult compilation = CompileWith("""
            fun parse(text: String): Int { return 1; }
            fun parse(flag: Bool): String { return "b"; }
            Int number = parse("1")
            String word = parse(true)
            Int wrong = parse(false)
            """);
        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1215", diagnostic.Code);
        Assert.Contains("wrong", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task AGradualArgumentIsChosenAtRunTime() => Run(() =>
    {
        BytecodeModule module = Compile("""
            fun show(value: Int): String { return "int"; }
            fun show(value: String): String { return "string"; }
            fun show(value: Bool, extra: Int = 0): String { return "bool"; }
            Any number = 3
            Any text = "t"
            Any flag = false
            var a = show(number)
            var b = show(text)
            var c = show(flag)
            """);
        Assert.Equal("ok int string bool", Execute(module, "a", "b", "c"));
    });

    [Fact(Timeout = Timeout)]
    public Task AGradualArgumentNoOverloadAcceptsIsTheOrdinaryRuntimeTypeError() => Run(() =>
    {
        BytecodeModule module = Compile("""
            fun show(value: Int): String { return "int"; }
            fun show(value: String): String { return "string"; }
            Any list = [1, 2]
            var shown = show(list)
            """);
        // The same error a call to a single show(value: String) reports for that value.
        BytecodeModule single = Compile("""
            fun show(value: String): String { return "string"; }
            Any list = [1, 2]
            var shown = show(list)
            """);
        string expected = Execute(single, "shown");
        Assert.StartsWith("error FLET", expected);
        Assert.Equal(expected, Execute(module, "shown"));
    });

    [Fact(Timeout = Timeout)]
    public Task ArgumentsAreEvaluatedOnceInSourceOrderBeforeTheChoice() => Run(() =>
    {
        BytecodeModule module = Compile("""
            var log = ""
            fun note(text: String, value: Any): Any { log = log + text; return value; }
            fun pick(a: Any, b: Int): String { return "int"; }
            fun pick(a: Any, b: String): String { return "string"; }
            var chosen = pick(b: note("b", "x"), a: note("a", 1))
            """);
        Assert.Equal("ok string ba", Execute(module, "chosen", "log"));
    });

    [Fact(Timeout = Timeout)]
    public Task AnExpectedFunctionTypePicksTheOverloadOfAReference() => Run(() =>
    {
        BytecodeModule module = Compile("""
            fun show(value: Int): String { return "int"; }
            fun show(value: String): String { return "string"; }
            fun apply(f: fun(String): String, value: String): String { return f(value); }
            var byInt: fun(Int): String = show
            var a = byInt(1)
            var b = apply(show, "s")
            """);
        Assert.Equal("ok int string", Execute(module, "a", "b"));

        FletCompilationResult untyped = CompileWith("""
            fun show(value: Int): String { return "int"; }
            fun show(value: String): String { return "string"; }
            var f = show
            """);
        Diagnostic diagnostic = Assert.Single(untyped.Diagnostics);
        Assert.Equal("FLET1443", diagnostic.Code);
        Assert.Contains("show(value: Int)", diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task AnOverloadedNamedConstructorValueNeedsAType() => Run(() =>
    {
        BytecodeModule module = Compile("""
            class Point {
                var x: Int = 0
                init at(x: Int) { this.x = x; }
                init at(text: String) { this.x = 99; }
            }
            var make: fun(Int): Point = Point.at
            var p = make(4)
            """);
        Assert.Equal("ok 4", Execute(module, "p.x"));

        FletCompilationResult untyped = CompileWith("""
            class Point {
                init at(x: Int) {}
                init at(text: String) {}
            }
            var make = Point.at
            """);
        Assert.Contains(untyped.Diagnostics, diagnostic => diagnostic.Code == "FLET1443");
    });

    [Fact(Timeout = Timeout)]
    public Task OnlyExportedOverloadsCrossAModuleBoundary() => Run(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), $"froglet-overloads-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "shapes.flet"), """
                export fun area(side: Int): Int { return side * side; }
                export fun area(label: String): Int { return 0; }
                fun area(flag: Bool): Int { return -1; }
                """);
            string entry = Path.Combine(root, "main.flet");
            File.WriteAllText(entry, """
                import shapes.area;
                var a = area(3)
                var b = area("x")
                """);
            FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry)
                .Compile(CBackendTests.Host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            Assert.Equal("ok 9 0", Execute(compilation.Module!, "a", "b"));

            File.WriteAllText(entry, """
                import shapes.area;
                var c = area(true)
                """);
            FletCompilationResult privateOverload = FletCompilation.Create(File.ReadAllText(entry), entry)
                .Compile(CBackendTests.Host);
            Assert.Contains(privateOverload.Diagnostics, diagnostic => diagnostic.Code == "FLET1441");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    });

    // ---------------------------------------------------------------------------------------------------
    // The three tiers
    // ---------------------------------------------------------------------------------------------------

    [Fact(Timeout = Timeout)]
    public Task StaticChoicesAgreeOnEveryTier() => Run(() => NamedConstructorTests.AssertTiersAgree("""
        class Point {
            var x: Int = 0
            var y: Int = 0
            init() {}
            init(x: Int, y: Int) { this.x = x; this.y = y; }
            init(other: Point) { this.x = other.x + 1; this.y = other.y + 1; }
            init polar(r: Int, quarter: Int) { this.x = r * quarter; this.y = r; }
            init polar(r: Int, axis: Bool) { this.y = 5; if (axis) { this.x = r; } }
            fun move(dx: Int): Int { this.x = this.x + dx; return this.x; }
            fun move(dx: Int, dy: Int): Int { this.y = this.y + dy; return this.move(dx); }
            fun move(by: Point): Int { return this.move(by.x, by.y); }
            static fun sum(a: Int, b: Int): Int { return a + b; }
            static fun sum(a: Point): Int { return a.x + a.y; }
        }
        fun weigh(value: Int): Int { return value * 2; }
        fun weigh(value: Bool): Int { return if (value) 1 else 0; }
        fun weigh(a: Int, b: Int): Int { return a * 100 + b; }
        fun kernel(iterations: Int): Int {
            var p = Point(iterations, 2)
            var q = Point(p)
            var r = Point.polar(3, 4)
            var s = Point.polar(3, true)
            var origin = Point()
            var moved = p.move(1) + p.move(1, 1) + q.move(origin)
            return weigh(iterations) + weigh(true) + weigh(1, 2) + moved * 1000 + r.x * 100000 +
                s.y * 10000000 + Point.sum(1, 2) + Point.sum(q) * 100000000
        }
        """, 5, "ok 951219116"));

    [Fact(Timeout = Timeout)]
    public Task InheritedOverloadsDispatchAlikeOnEveryTier() => Run(() => NamedConstructorTests.AssertTiersAgree("""
        interface Scaler {
            fun scale(by: Int): Int
            fun scale(flag: Bool): Int
        }
        class Base : Scaler {
            var value: Int = 1
            fun scale(by: Int): Int { return this.value * by; }
            fun scale(flag: Bool): Int { return if (flag) 100 else 200; }
        }
        class Derived extends Base {
            override fun scale(by: Int): Int { return super.scale(by) * 10; }
            fun scale(a: Int, b: Int): Int { return this.scale(a) + this.scale(b); }
        }
        fun kernel(iterations: Int): Int {
            var d = Derived()
            Base asBase = d
            Scaler asScaler = d
            return d.scale(iterations) + asBase.scale(2) + asScaler.scale(true) + asScaler.scale(3) * 1000 +
                d.scale(1, 2) * 100000
        }
        """, 4, "ok 3030160"));
    // d.scale(4) = 40; asBase.scale(2) = 20; asScaler.scale(true) = 100; asScaler.scale(3) = 30 -> 30000;
    // d.scale(1, 2) = 10 + 20 = 30 -> 3000000. Total 3030160.

    [Fact(Timeout = Timeout)]
    public Task GradualArgumentsAreChosenAtRunTimeOnEveryTier() => Run(() =>
    {
        BytecodeModule module = CBackendTests.Compile("""
            fun weigh(value: Int): Int { return value * 2; }
            fun weigh(value: Bool): Int { return if (value) 1 else 0; }
            fun weigh(a: Any, b: Int): Int { return 1000; }
            fun weigh(a: Any, b: Bool): Int { return 2000; }
            fun kernel(iterations: Int): Int {
                Any number = iterations
                Any flag = iterations > 3
                return weigh(number) + weigh(flag) * 10 + weigh(number, 1) + weigh(flag, flag)
            }
            """);
        Assert.Equal("ok 3018", CBackendTests.RunOnVirtualMachine(module, 4));
        Assert.Equal("ok 3018", CBackendTests.RunOnIl(module, 4));
        Froglet.Compilation.C.FletCCompilationResult emitted =
            new Froglet.Compilation.C.FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is { } compiler)
            Assert.Equal("ok 3018", CBackendTests.BuildAndRun(compiler, emitted, 4));
    });

    [Fact(Timeout = Timeout)]
    public Task AGradualValueNoOverloadAcceptsFailsAlikeOnEveryTier() => Run(() =>
    {
        // The harness first runs kernel(1), which must succeed; kernel(3) passes an Int no overload accepts.
        const string kernel = """
            fun kernel(iterations: Int): Int {
                Any value = "text"
                if (iterations > 1) { value = iterations; }
                return weigh(value)
            }
            """;
        // The failure is the one a single, non-overloaded function reports for that value, on every tier: the
        // parameter contract's FLET2005. (Typed IL used to report it as FLET4000; regression test for that fix.)
        const string expected = "error FLET2005";
        NamedConstructorTests.AssertTiersAgree("fun weigh(value: Bool): Int { return 2; }\n" + kernel, 3, expected);
        NamedConstructorTests.AssertTiersAgree(
            "fun weigh(value: String): Int { return 1; }\nfun weigh(value: Bool): Int { return 2; }\n" + kernel,
            3, expected);
    });

    [Fact(Timeout = Timeout)]
    public Task AnIsTestOnAGradualValueAgreesOnEveryTier() => Run(() => NamedConstructorTests.AssertTiersAgree("""
        fun kernel(iterations: Int): Int {
            Any number = iterations
            Any flag = iterations > 2
            Int total = 0
            if (number is Int) { total += 1; }
            if (number is String) { total += 10; }
            if (flag is Bool) { total += 100; }
            if (flag is Int?) { total += 1000; }
            return total
        }
        """, 3, "ok 101"));

    // ---------------------------------------------------------------------------------------------------

    private static Task Run(Action body) => Task.Run(body);

    private static FletCompilationResult CompileWith(string source) =>
        FletCompilation.Create(source, "overloads.flet").Compile(CBackendTests.Host);

    private static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = CompileWith(source);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string Execute(BytecodeModule module, params string[] reads)
    {
        using Froglet.Runtime.FletVirtualMachine machine = new(module, CBackendTests.Host);
        Froglet.Runtime.FletExecutionResult execution = machine.Execute();
        if (!execution.IsSuccess)
            return $"error {execution.Error?.Code}";
        List<string> values = [];
        foreach (string read in reads)
        {
            string[] path = read.Split('.');
            Assert.True(machine.TryGetGlobal(path[0], out Froglet.Runtime.FletValue value), $"No global '{path[0]}'.");
            for (int index = 1; index < path.Length; index++)
                Assert.True(value.AsObject().TryGetField(path[index], out value), $"No field '{path[index]}'.");
            values.Add(value.ToString());
        }
        return "ok " + string.Join(" ", values);
    }
}
