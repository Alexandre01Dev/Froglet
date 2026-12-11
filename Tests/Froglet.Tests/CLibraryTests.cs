using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests;

/// <summary>
/// <c>frog build --lib</c>: a Froglet module's exports as a C library (Docs/froglet/c-abi.md). The mappings and the
/// refusals are checked on the generated header; the library itself is compiled with a real C compiler, under
/// ASan and UBSan, called from C, and its every answer compared with the virtual machine's.
/// </summary>
/// <remarks>
/// The tests that need a C compiler skip, passing, on a machine without one, as the other native tests do; every
/// process they start has a timeout.
/// </remarks>
public sealed partial class CLibraryTests(ITestOutputHelper output)
{
    private static FletHost Host => CBackendTests.Host;

    /// <summary>The tool, or null with the reason the test skips written to its output.</summary>
    private string? Need(string? tool, string what)
    {
        if (tool is null)
            output.WriteLine($"Skipped: no {what} on this machine.");
        return tool;
    }

    /// <summary>One function per mapping, and the shapes the ABI has to keep straight.</summary>
    private const string AbiSource = """
        /// The ABI test library: one function per mapping.

        /// A point on the board.
        record Point { x: Int, y: Float }
        record Box { from: Point, to: Point, tag: UInt8 }
        /// The three colours.
        enum Color { Red, Green, Blue }
        enum Shape { Circle(Float), Square(Float) }
        record Named { name: String, size: Int }
        class Counter {
            var count: Int = 0;
            fun bump(by: Int): Int {
                this.count = this.count + by;
                return this.count;
            }
        }

        Int started = 0;
        started = started + 1;

        /// Adds two numbers.
        /// Overflow is FLET2003.
        export fun add(a: Int, b: Int): Int { return a + b; }
        export fun half(x: Float): Float { return x / 2.0; }
        export fun both(a: Bool, b: Bool): Bool { return a && b; }
        export fun narrow(a: Int8, b: UInt16, c: Int32): Int { return a + b + c; }
        export fun big(d: UInt64): UInt64 { return d; }
        export fun single(e: Float32): Float32 { return e * 2.0; }
        export fun divide(a: Int, b: Int): Int { return a / b; }
        export fun shout(text: String): String { return text.toUpper() + "!"; }
        export fun size(text: String): Int { return text.length; }
        export fun echo(text: String): String { return text; }
        export fun move(p: Point, dx: Int): Point { return Point(x: p.x + dx, y: p.y * 2.0); }
        export fun span(b: Box): Int { return b.to.x - b.from.x + b.tag; }
        export fun next(c: Color): Color {
            if (c == Color.Red) { return Color.Green; }
            if (c == Color.Green) { return Color.Blue; }
            return Color.Red;
        }
        export fun parse(text: String): Result<Int, String> {
            if (text.length == 0) { return Err("empty"); }
            return Ok(text.length * 2);
        }
        export fun boom(n: Int): Int {
            if (n > 1) { throw Error("BOOM", "too big"); }
            return n;
        }
        export fun counter(start: Int): Counter {
            var made = Counter();
            made.count = start;
            return made;
        }
        export fun bump(c: Counter, by: Int): Int { return c.bump(by); }
        export fun circle(r: Float): Shape { return Shape.Circle(r); }
        export fun area(s: Shape): Float {
            return match (s) { Shape.Circle(r) => r * r * 3.0, Shape.Square(w) => w * w };
        }
        export fun named(name: String): Named { return Named(name: name, size: name.length); }
        export fun nameOf(n: Named): String { return n.name; }
        export fun squares(count: Int): List<Int> {
            List<Int> values = [];
            for (index in 0..count) { values.add(index * index); }
            return values;
        }
        export fun total(values: List<Int>): Int {
            Int sum = 0;
            for (value in values) { sum = sum + value; }
            return sum;
        }
        export fun startedCount(): Int { return started; }
        export fun nothing() { }
        fun helper(): Int { return 1; }
        """;

    /// <summary>Exported classes, an interface, a subclass, overloads and explicit symbols.</summary>
    private const string GeoSource = """
        /// Geometry for the class tests.

        /// A point in the plane.
        export class Point {
            var x: Float = 0.0;
            var y: Float = 0.0;
            readonly label: String = "point";
            private var secret: Int = 7;
            static var made: Int = 0;
            init(x: Float, y: Float) {
                this.x = x;
                this.y = y;
                Point.made = Point.made + 1;
            }
            /// A point at a distance on the x axis, or on the y axis at 90 degrees.
            init polar(radius: Float, degrees: Float) {
                if (degrees == 90.0) {
                    this.y = radius;
                } else {
                    this.x = radius;
                }
            }
            /// The squared distance to the origin.
            @symbol("geo_point_norm2")
            fun norm2(): Float { return this.x * this.x + this.y * this.y; }
            fun scale(by: Float): Point { return Point(this.x * by, this.y * by); }
            fun scale(by: String): String { return by + this.label; }
            fun moveBy(dx: Float) { this.x = this.x + dx; }
            static fun origin(): Point { return Point(0.0, 0.0); }
            fun maybe(x: Int?): Int { return 1; }
        }
        /// A point with a height.
        export class Point3 extends Point {
            var z: Float = 0.0;
            init(x: Float, y: Float, z: Float) {
                this.x = x;
                this.y = y;
                this.z = z;
            }
            fun volume(): Float { return this.x * this.y * this.z; }
        }
        export class Counter {
            var count: Int = 0;
            fun bump(): Int {
                this.count = this.count + 1;
                return this.count;
            }
        }
        export interface Shape {
            fun area(): Float
        }
        export class Square : Shape {
            var side: Float = 1.0;
            init(side: Float) { this.side = side; }
            fun area(): Float { return this.side * this.side; }
        }
        export fun sumX(a: Point, b: Point): Float { return a.x + b.x; }
        @symbol("geo_area_of_circle")
        export fun area(radius: Float): Float { return radius * radius * 3.0; }
        export fun area(width: Float, height: Float): Float { return width * height; }
        export struct Pair { var a: Int = 0; }
        """;

    private static (FletCLibraryResult Library, FletCompilationResult Compilation) BuildSource(string source, string name)
    {
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", name, Host,
            out FletCompilationResult compilation, name + ".flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        return (library, compilation);
    }

    private static string SymbolPrototype(FletCLibraryResult library, string symbol) =>
        Assert.Single(library.Functions, candidate => candidate.Symbol == symbol).Prototype;

    // ───────────────────────────── classes and explicit symbols ─────────────────────────────

    [Fact]
    public void AnExportedClassCrossesAsAHandleWithItsConstructorsMethodsStaticsAndFields()
    {
        (FletCLibraryResult library, _) = BuildSource(GeoSource, "geo");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        string header = library.Header!;
        Assert.Contains("typedef struct geo_Point geo_Point;", header);
        Assert.Contains("GEO_API geo_Point *geo_Point_retain(geo_Point *handle);", header);
        Assert.Contains("GEO_API void geo_Point_release(geo_Point *handle);", header);
        // The unnamed constructor is _new; a named one is its name; a class without init still has _new.
        Assert.Equal("geo_status geo_Point_new(geo_runtime *runtime, double x, double y, geo_Point **result)",
            SymbolPrototype(library, "geo_Point_new"));
        Assert.Equal("geo_status geo_Point_polar(geo_runtime *runtime, double radius, double degrees, geo_Point **result)",
            SymbolPrototype(library, "geo_Point_polar"));
        Assert.Equal("geo_status geo_Counter_new(geo_runtime *runtime, geo_Counter **result)", SymbolPrototype(library, "geo_Counter_new"));
        // Methods take the handle first; overloads carry the readable suffix; a Void method has no result.
        Assert.Equal("geo_status geo_Point_scale_float(geo_runtime *runtime, geo_Point *self, double by, geo_Point **result)",
            SymbolPrototype(library, "geo_Point_scale_float"));
        Assert.Equal("geo_status geo_Point_scale_string(geo_runtime *runtime, geo_Point *self, const char *by, size_t by_length, " +
            "geo_string *result)", SymbolPrototype(library, "geo_Point_scale_string"));
        Assert.Equal("geo_status geo_Point_moveBy(geo_runtime *runtime, geo_Point *self, double dx)", SymbolPrototype(library, "geo_Point_moveBy"));
        Assert.Equal("geo_status geo_Point_origin(geo_runtime *runtime, geo_Point **result)", SymbolPrototype(library, "geo_Point_origin"));
        // Fields: a getter each, a setter for var fields only, nothing for a private one; a static field has no handle.
        Assert.Equal("geo_status geo_Point_get_x(geo_runtime *runtime, geo_Point *self, double *result)", SymbolPrototype(library, "geo_Point_get_x"));
        Assert.Equal("geo_status geo_Point_set_x(geo_runtime *runtime, geo_Point *self, double value)", SymbolPrototype(library, "geo_Point_set_x"));
        Assert.Contains(library.Functions, function => function.Symbol == "geo_Point_get_label");
        Assert.DoesNotContain(library.Functions, function => function.Symbol == "geo_Point_set_label");
        Assert.DoesNotContain(library.Functions, function => function.Symbol.Contains("secret"));
        Assert.Equal("geo_status geo_Point_set_made(geo_runtime *runtime, int64_t value)", SymbolPrototype(library, "geo_Point_set_made"));
        // An interface's methods, called on any handle of a class that implements it.
        Assert.Equal("geo_status geo_Shape_area(geo_runtime *runtime, geo_Shape *self, double *result)", SymbolPrototype(library, "geo_Shape_area"));
        // A subclass converts to its base without a cast, in the header only: an upcast is no symbol.
        Assert.Contains("static inline geo_Point *geo_Point3_as_Point(geo_Point3 *handle) { return (geo_Point *)(void *)handle; }", header);
        Assert.Contains("static inline geo_Shape *geo_Square_as_Shape(geo_Square *handle)", header);
        Assert.DoesNotContain(library.ExportedSymbols, symbol => symbol.Contains("_as_"));
        // Doc comments and the Froglet declaration of each member.
        Assert.Contains(" * The squared distance to the origin.\n *\n * Froglet: fun Point.norm2(): Float\n */\nGEO_API geo_status geo_point_norm2(", header);
        Assert.Contains(" * Froglet: init Point.polar(radius: Float, degrees: Float)", header);
        Assert.Contains("A point in the plane.", header);
    }

    [Fact]
    public void WhatIsExportedButCannotCrossIsLeftOutByNameAndTheRestIsBuilt()
    {
        (FletCLibraryResult library, _) = BuildSource(GeoSource, "geo");
        Assert.True(library.IsSuccess);
        Assert.Contains(library.Warnings, warning => warning.Code == "FLETC1518" &&
            warning.Message.Contains("The method 'Point.maybe(x: Int?)' (line 30)") && warning.Message.Contains("parameter 'x'"));
        Assert.Contains(library.Warnings, warning => warning.Code == "FLETC1518" && warning.Message.Contains("The exported struct 'Pair'"));
        Assert.DoesNotContain(library.Functions, function => function.Symbol.Contains("maybe"));
        Assert.Contains(" * Exported but not in this library (FLETC1518):", library.Header);

        (FletCLibraryResult variable, _) = BuildSource("export Int total = 0;\nexport fun f(): Int { return total; }", "vars");
        Assert.True(variable.IsSuccess, string.Join("\n", variable.Diagnostics));
        Assert.Contains(variable.Warnings, warning => warning.Message.Contains("The exported variable 'total' (line 1)"));
    }

    [Fact]
    public void AnExplicitSymbolNamesTheExportAndIsCheckedForValidityAndCollisions()
    {
        (FletCLibraryResult library, _) = BuildSource(GeoSource, "geo");
        Assert.Equal("geo_status geo_area_of_circle(geo_runtime *runtime, double radius, double *result)",
            SymbolPrototype(library, "geo_area_of_circle"));
        Assert.Equal("geo_status geo_area_float_float(geo_runtime *runtime, double width, double height, double *result)",
            SymbolPrototype(library, "geo_area_float_float"));
        Assert.Contains("geo_point_norm2", library.ExportedSymbols);

        string Refusal(string source)
        {
            (FletCLibraryResult refused, _) = BuildSource(source, "lib");
            Assert.False(refused.IsSuccess);
            return Assert.Single(refused.Diagnostics, diagnostic => diagnostic.Code == "FLETC1516").Message;
        }
        Assert.Contains("@symbol(\"2bad\") on line 1 is not a symbol", Refusal("@symbol(\"2bad\")\nexport fun f(): Int { return 1; }"));
        Assert.Contains("is not a symbol", Refusal("@symbol(\"froglet_thing\")\nexport fun f(): Int { return 1; }"));
        string collision = Refusal("@symbol(\"lib_g\")\nexport fun f(): Int { return 1; }\nexport fun g(): Int { return 2; }");
        Assert.Contains("'lib_g'", collision);
        Assert.Contains("@symbol on line 1", collision);
        Assert.Contains("needs one string", Refusal("@symbol(42)\nexport fun f(): Int { return 1; }"));
        Assert.Contains("names nothing", Refusal("@symbol(\"lib_f\")\nfun f(): Int { return 1; }\nexport fun g(): Int { return 1; }"));
        Assert.Contains("names nothing", Refusal("export class Box {\n    @symbol(\"lib_size\")\n    var size: Int = 0;\n}"));
        Assert.Contains("'__flet_c_'", Refusal("fun __flet_c_0(): Int { return 1; }\nexport class Box { var size: Int = 0; }"));
        // A member collides like a function: a method named release would be the class's own release.
        Assert.Contains("'lib_Box_release'", Refusal("export class Box {\n    fun release(): Int { return 1; }\n}"));
    }

    [Fact]
    public void ASymbolAnnotationIsInvisibleToTheVirtualMachine()
    {
        // @symbol is built in: the VM compiles and runs a module that carries it, as it does @allow.
        FletCompilationResult compiled = FletCompilation.Create("""
            @symbol("lib_twice")
            export fun twice(n: Int): Int { return n * 2; }
            Int answer = twice(21);
            """).Compile(Host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine machine = new(compiled.Module!, Host);
        Assert.True(machine.Execute().IsSuccess);
        Assert.True(machine.TryGetGlobal("answer", out FletValue answer));
        Assert.Equal(42, answer.AsInteger());
    }

    /// <summary>
    /// The class shapes from C under ASan and UBSan: every constructor, methods and overloads, a static method and a
    /// static field, getters and setters, a subclass passed where its base is expected, an interface, handles retained
    /// and released, misuse; each answer compared with the virtual machine calling the same glue function, and no cell
    /// alive at the end.
    /// </summary>
    [Fact]
    public void ExportedClassesAnswerAsTheVirtualMachineDoesUnderSanitizers()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        (FletCLibraryResult library, FletCompilationResult compilation) = BuildSource(GeoSource, "geo");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        FletVirtualMachine machine = new(compilation.Module!, Host);
        Assert.True(machine.Execute().IsSuccess);
        Dictionary<string, FletValue> held = new(StringComparer.Ordinal);
        StringBuilder steps = new();
        List<string> expected = [];
        void Step(string label, string c, string vm)
        {
            steps.Append("    line(\"").Append(label).Append("\");\n    { ").Append(c).AppendLine(" }");
            expected.Add(label + ": " + vm);
        }
        FletValue Call(string symbol, params FletValue[] arguments)
        {
            FletExecutionResult call = machine.InvokeFunction(
                library.Functions.Single(function => function.Symbol == symbol).FunctionName, arguments);
            Assert.True(call.IsSuccess, $"{symbol}: {call.Error}");
            return call.Value;
        }
        string Keep(string name, FletValue value)
        {
            held[name] = value;
            return "ok handle";
        }

        Step("new", "if (report(geo_Point_new(rt, 3.0, 4.0, &p), 1)) printf(\"handle\\n\");", Keep("p", Call("geo_Point_new", F(3), F(4))));
        Step("norm2", "double r = 0; if (report(geo_point_norm2(rt, p, &r), 1)) print_f64(r);",
            "ok " + F64(Call("geo_point_norm2", held["p"]).AsFloat()));
        Step("set and get x", "double r = 0; if (report(geo_Point_set_x(rt, p, 10.5), 1) && report(geo_Point_get_x(rt, p, &r), 1)) print_f64(r);",
            $"ok ok {Ok(Call("geo_Point_set_x", held["p"], F(10.5)))}{F64(Call("geo_Point_get_x", held["p"]).AsFloat())}");
        Step("label", "geo_string r = {0}; if (report(geo_Point_get_label(rt, p, &r), 1)) print_text(&r);",
            "ok " + Hex(Call("geo_Point_get_label", held["p"]).AsString()));
        Step("polar", "double r = 0; if (report(geo_Point_polar(rt, 2.0, 90.0, &q), 1) && report(geo_Point_get_y(rt, q, &r), 1)) print_f64(r);",
            $"ok ok {F64(Call("geo_Point_get_y", Hold("q", Call("geo_Point_polar", F(2), F(90)))).AsFloat())}");
        Step("scale float", "geo_Point *s = NULL; double r = 0; if (report(geo_Point_scale_float(rt, p, 2.0, &s), 1) && " +
            "report(geo_Point_get_y(rt, s, &r), 1)) print_f64(r); geo_Point_release(s);",
            $"ok ok {F64(Call("geo_Point_get_y", Call("geo_Point_scale_float", held["p"], F(2))).AsFloat())}");
        Step("scale string", "geo_string r = {0}; if (report(geo_Point_scale_string(rt, p, \"a \", 2, &r), 1)) print_text(&r);",
            "ok " + Hex(Call("geo_Point_scale_string", held["p"], FletValue.FromString("a ")).AsString()));
        Step("moveBy", "double r = 0; if (report(geo_Point_moveBy(rt, p, -0.5), 1) && report(geo_Point_get_x(rt, p, &r), 1)) print_f64(r);",
            $"ok ok {Ok(Call("geo_Point_moveBy", held["p"], F(-0.5)))}{F64(Call("geo_Point_get_x", held["p"]).AsFloat())}");
        Step("origin", "geo_Point *o = NULL; double r = 0; if (report(geo_Point_origin(rt, &o), 1) && report(geo_point_norm2(rt, o, &r), 1)) " +
            "print_f64(r); geo_Point_release(o);",
            $"ok ok {F64(Call("geo_point_norm2", Call("geo_Point_origin")).AsFloat())}");
        Step("made", "int64_t r = 0; if (report(geo_Point_get_made(rt, &r), 1)) print_i64(r);", "ok " + I64(Call("geo_Point_get_made")));
        Step("set made", "int64_t r = 0; if (report(geo_Point_set_made(rt, 100), 1) && report(geo_Point_get_made(rt, &r), 1)) print_i64(r);",
            $"ok ok {Ok(Call("geo_Point_set_made", I(100)))}{I64(Call("geo_Point_get_made"))}");
        Step("point3", "double r = 0; if (report(geo_Point3_new(rt, 1.0, 2.0, 3.0, &p3), 1) && report(geo_Point3_volume(rt, p3, &r), 1)) print_f64(r);",
            $"ok ok {F64(Call("geo_Point3_volume", Hold("p3", Call("geo_Point3_new", F(1), F(2), F(3)))).AsFloat())}");
        Step("subclass as base", "double r = 0; if (report(geo_point_norm2(rt, geo_Point3_as_Point(p3), &r), 1)) print_f64(r);",
            "ok " + F64(Call("geo_point_norm2", held["p3"]).AsFloat()));
        Step("sumX", "double r = 0; if (report(geo_sumX(rt, p, geo_Point3_as_Point(p3), &r), 1)) print_f64(r);",
            "ok " + F64(machine.InvokeFunction("sumX", [held["p"], held["p3"]]).Value.AsFloat()));
        Step("counter", "geo_Counter *c = NULL; int64_t r = 0; if (report(geo_Counter_new(rt, &c), 1)) { geo_Counter *again = geo_Counter_retain(c); " +
            "geo_Counter_bump(rt, c, &r); geo_Counter_release(c); if (report(geo_Counter_bump(rt, again, &r), 1)) print_i64(r); " +
            "geo_Counter_release(again); }",
            "ok ok " + CounterTwice());
        Step("interface", "geo_Square *sq = NULL; double r = 0; if (report(geo_Square_new(rt, 2.5, &sq), 1) && " +
            "report(geo_Shape_area(rt, geo_Square_as_Shape(sq), &r), 1)) print_f64(r); geo_Square_release(sq);",
            $"ok ok {F64(Call("geo_Shape_area", Call("geo_Square_new", F(2.5))).AsFloat())}");
        Step("area of circle", "double r = 0; if (report(geo_area_of_circle(rt, 2.0, &r), 1)) print_f64(r);",
            "ok " + F64(machine.InvokeFunction("area(Float)", [F(2)]).Value.AsFloat()));
        Step("area float float", "double r = 0; if (report(geo_area_float_float(rt, 2.0, 3.0, &r), 1)) print_f64(r);",
            "ok " + F64(machine.InvokeFunction("area(Float,Float)", [F(2), F(3)]).Value.AsFloat()));
        Step("base as subclass", "double r = 0; report(geo_Point3_volume(rt, (geo_Point3 *)(void *)p, &r), 0);", "status 3 FLETC1517");
        Step("null self", "double r = 0; report(geo_point_norm2(rt, NULL, &r), 0);", "status 3 FLETC1517");

        string CounterTwice()
        {
            FletValue counter = Call("geo_Counter_new");
            Call("geo_Counter_bump", counter);
            return I64(Call("geo_Counter_bump", counter));
        }
        FletValue Hold(string name, FletValue value)
        {
            held[name] = value;
            return value;
        }
        // A call with no result prints only its "ok".
        static string Ok(FletValue _) => "";

        string main = CPrelude("geo") + $$"""
            int main(void) {
                geo_Point *p = NULL, *q = NULL;
                geo_Point3 *p3 = NULL;
                if (geo_runtime_create(&rt) != GEO_OK)
                    return 1;
            {{steps}}
                geo_Point_release(p);
                geo_Point_release(q);
                geo_Point3_release(p3);
                geo_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)geo_debug_live_cells());
                return 0;
            }
            """;
        string[] actual = BuildAndRun(compiler, library, main).Split('\n');
        expected.Add("live 0");
        Assert.Equal(expected, actual);
    }

    // ───────────────────────────── the mapping, on the header ─────────────────────────────

    [Fact]
    public void ScalarsAndExactWidthsMapToTheirStdintTypes()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Equal("abi_status abi_add(abi_runtime *runtime, int64_t a, int64_t b, int64_t *result)", Prototype(library, "add"));
        Assert.Equal("abi_status abi_half(abi_runtime *runtime, double x, double *result)", Prototype(library, "half"));
        Assert.Equal("abi_status abi_both(abi_runtime *runtime, bool a, bool b, bool *result)", Prototype(library, "both"));
        Assert.Equal("abi_status abi_narrow(abi_runtime *runtime, int8_t a, uint16_t b, int32_t c, int64_t *result)",
            Prototype(library, "narrow"));
        Assert.Equal("abi_status abi_big(abi_runtime *runtime, uint64_t d, uint64_t *result)", Prototype(library, "big"));
        Assert.Equal("abi_status abi_single(abi_runtime *runtime, float e, float *result)", Prototype(library, "single"));
        Assert.Equal("abi_status abi_nothing(abi_runtime *runtime)", Prototype(library, "nothing"));
        // Only exports cross: a private function is compiled in, never exported.
        Assert.DoesNotContain(library.Functions, function => function.FrogletName == "helper");
        Assert.DoesNotContain("abi_helper", library.Header);
    }

    [Fact]
    public void AStringIsPointerAndLengthInAndALibraryOwnedStringOut()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Equal("abi_status abi_shout(abi_runtime *runtime, const char *text, size_t text_length, abi_string *result)",
            Prototype(library, "shout"));
        Assert.Contains("typedef struct abi_string {\n    char *utf8;\n    size_t length;\n} abi_string;", library.Header);
        Assert.Contains("ABI_API void abi_string_free(abi_string *string);", library.Header);
    }

    [Fact]
    public void ARecordOfScalarsIsAStructByValueAndRecordsNest()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Contains("typedef struct abi_Point {\n    int64_t x;\n    double y;\n} abi_Point;", library.Header);
        // The record a record holds is declared first, and by value inside it.
        Assert.Contains("typedef struct abi_Box {\n    abi_Point from;\n    abi_Point to;\n    uint8_t tag;\n} abi_Box;", library.Header);
        Assert.True(library.Header!.IndexOf("} abi_Point;", StringComparison.Ordinal) <
            library.Header.IndexOf("} abi_Box;", StringComparison.Ordinal));
        Assert.Equal("abi_status abi_move(abi_runtime *runtime, abi_Point p, int64_t dx, abi_Point *result)", Prototype(library, "move"));
    }

    [Fact]
    public void AnEnumWithoutPayloadsIsAnInt32WithAConstantPerVariant()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Contains("typedef int32_t abi_Color;", library.Header);
        Assert.Contains("    abi_Color_Red = 0,\n    abi_Color_Green = 1,\n    abi_Color_Blue = 2\n", library.Header);
        Assert.Contains("The three colours.", library.Header);
        Assert.Equal("abi_status abi_next(abi_runtime *runtime, abi_Color c, abi_Color *result)", Prototype(library, "next"));
    }

    [Fact]
    public void EverythingElseIsAnOpaqueHandleWithRetainAndRelease()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        foreach (string handle in (string[])["abi_Counter", "abi_Shape", "abi_Named", "abi_List_Int"])
        {
            Assert.Contains($"typedef struct {handle} {handle};", library.Header);
            Assert.Contains($"ABI_API {handle} *{handle}_retain({handle} *handle);", library.Header);
            Assert.Contains($"ABI_API void {handle}_release({handle} *handle);", library.Header);
        }
        Assert.Equal("abi_status abi_counter(abi_runtime *runtime, int64_t start, abi_Counter **result)", Prototype(library, "counter"));
        Assert.Equal("abi_status abi_bump(abi_runtime *runtime, abi_Counter *c, int64_t by, int64_t *result)", Prototype(library, "bump"));
        Assert.Equal("abi_status abi_total(abi_runtime *runtime, abi_List_Int *values, int64_t *result)", Prototype(library, "total"));
    }

    [Fact]
    public void AResultReturnsItsOkValueAndErrBecomesAStatus()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Equal("abi_status abi_parse(abi_runtime *runtime, const char *text, size_t text_length, int64_t *result)",
            Prototype(library, "parse"));
        Assert.Contains("ABI_OK = 0,", library.Header);
        Assert.Contains("ABI_ERR = 1,", library.Header);
        Assert.Contains("ABI_FAILED = 2,", library.Header);
        Assert.Contains("ABI_MISUSE = 3", library.Header);
    }

    [Fact]
    public void TheHeaderHasGuardsExternCTheRuntimeAndTheModulesDocComments()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        string header = library.Header!;
        Assert.StartsWith("/*\n * abi.h — the C interface of the Froglet library \"abi\"", header);
        Assert.Contains("#ifndef ABI_H\n#define ABI_H\n", header);
        Assert.EndsWith("#endif /* ABI_H */\n", header);
        Assert.Contains("#ifdef __cplusplus\nextern \"C\" {\n#endif", header);
        Assert.Contains(" * The ABI test library: one function per mapping.", header);
        Assert.Contains(" * Adds two numbers.\n * Overflow is FLET2003.\n *\n * Froglet: fun add(a: Int, b: Int): Int\n", header);
        Assert.Contains("A point on the board.", header);
        Assert.Contains("ABI_API abi_status abi_runtime_create(abi_runtime **runtime);", header);
        Assert.Contains("ABI_API void abi_runtime_destroy(abi_runtime *runtime);", header);
        Assert.Contains("ABI_API const char *abi_error_code(const abi_runtime *runtime);", header);
        Assert.Contains("ABI_API const char *abi_error_message(const abi_runtime *runtime);", header);
        Assert.Contains($"#define ABI_ABI_VERSION {FletCLibrary.AbiVersion}", header);
        // The source is one translation unit with the runtime private to it.
        Assert.StartsWith("/*\n * abi.c", library.Source);
        Assert.Contains("#define FROGLET_RT_PRIVATE 1", library.Source);
        Assert.Contains("#include \"froglet-rt.c\"", library.Source);
        Assert.Equal(["froglet-rt-lib.h", "froglet-rt.c", "froglet-rt.h"], FletCLibraryResult.SupportFiles.Keys.Order());
    }

    [Fact]
    public void TheExportedSymbolsAreTheFunctionsTheRuntimeAndTheHandles()
    {
        FletCLibraryResult library = Build(AbiSource, "abi");
        Assert.Contains("abi_add", library.ExportedSymbols);
        Assert.Contains("abi_runtime_create", library.ExportedSymbols);
        Assert.Contains("abi_Counter_release", library.ExportedSymbols);
        Assert.Contains("abi_string_free", library.ExportedSymbols);
        Assert.Equal(library.ExportedSymbols.Order(StringComparer.Ordinal), library.ExportedSymbols);
        Assert.All(library.ExportedSymbols, symbol => Assert.StartsWith("abi_", symbol));
    }

    [Fact]
    public void TheOutputIsTheSameEveryTime()
    {
        FletCLibraryResult first = Build(AbiSource, "abi");
        FletCLibraryResult second = Build(AbiSource, "abi");
        Assert.Equal(first.Header, second.Header);
        Assert.Equal(first.Source, second.Source);
        // No path but the file's own name: a build elsewhere writes the same files.
        Assert.DoesNotContain(Path.GetTempPath(), first.Source);
    }

    [Theory]
    [InlineData("export fun f(x: Int?): Int { return 1; }", "parameter 'x' is 'Int?', a nullable type")]
    [InlineData("export fun f(x: Any): Int { return 1; }", "parameter 'x' is 'Any'")]
    [InlineData("export fun f(g: fun(Int): Int): Int { return g(1); }", "parameter 'g'")]
    [InlineData("export fun f(x): Int { return 1; }", "parameter 'x' has no declared type")]
    [InlineData("export fun f(ref x: Int): Int { return 1; }", "parameter 'x' is a 'ref' parameter")]
    [InlineData("export fun f<T>(x: T): Int { return 1; }", "is generic")]
    [InlineData("export fun f(r: Result<Int, String>): Int { return 1; }", "a Result crosses the C ABI only as a return type")]
    [InlineData("struct Pair { var a: Int = 0; }\nexport fun f(p: Pair): Int { return p.a; }", "the struct 'Pair'")]
    [InlineData("export fun f(): Int? { return null; }", "its return type is 'Int?'")]
    public void ASignatureThatCannotCrossIsRefusedNamingWhatCannot(string source, string expected)
    {
        FletCLibraryResult library = TryBuild(source, "refused");
        Assert.False(library.IsSuccess);
        FletCFallbackReason reason = Assert.Single(library.Diagnostics, diagnostic => diagnostic.Message.Contains(expected));
        Assert.Contains(reason.Code, (string[])["FLETC1515", "FLETC1501", "FLETC1503"]);
        Assert.Contains("'f'", reason.Message);
        Assert.Null(library.Header);
    }

    [Fact]
    public void EveryRefusedSignatureIsReportedNotOnlyTheFirst()
    {
        FletCLibraryResult library = TryBuild("""
            export fun first(x: Int?): Int { return 1; }
            export fun second(y: Any): Int { return 2; }
            """, "refused");
        Assert.Equal(2, library.Diagnostics.Count(diagnostic => diagnostic.Code == "FLETC1515"));
        Assert.Contains(library.Diagnostics, diagnostic => diagnostic.Message.Contains("parameter 'x'"));
        Assert.Contains(library.Diagnostics, diagnostic => diagnostic.Message.Contains("parameter 'y'"));
    }

    [Fact]
    public void AModuleWithoutExportsANameThatCollidesAndABadNameAreRefused()
    {
        FletCLibraryResult empty = TryBuild("fun f(): Int { return 1; }", "lib");
        Assert.Equal("FLETC1516", Assert.Single(empty.Diagnostics).Code);
        Assert.Contains("exports no function", empty.Diagnostics[0].Message);

        FletCLibraryResult collision = TryBuild("export fun runtime_create(): Int { return 1; }", "lib");
        Assert.Contains(collision.Diagnostics, diagnostic => diagnostic.Code == "FLETC1516" &&
            diagnostic.Message.Contains("lib_runtime_create"));

        FletCLibraryResult badName = TryBuild("export fun f(): Int { return 1; }", "2lib");
        Assert.Equal("FLETC1516", Assert.Single(badName.Diagnostics).Code);
        Assert.False(FletCLibrary.IsValidName("int"));
        Assert.False(FletCLibrary.IsValidName("froglet"));
        Assert.False(FletCLibrary.IsValidName("FLET_tools"));
        Assert.True(FletCLibrary.IsValidName("fletcher"));
        Assert.Equal("FLETC1516", Assert.Single(TryBuild("export fun f(): Int { return 1; }", "froglet").Diagnostics).Code);
        Assert.Equal("my_lib", FletCLibrary.TryNormalizeName("My-Lib"));
        Assert.Equal("_2d", FletCLibrary.TryNormalizeName("2d"));
        Assert.Null(FletCLibrary.TryNormalizeName("--"));
    }

    [Fact]
    public void ParameterNamesTheWrapperUsesAreRenamedRatherThanShadowed()
    {
        FletCLibraryResult library = Build(
            "export fun f(runtime: Int, result: Int, state: Int, flet_r: Int): Int { return runtime + result + state + flet_r; }",
            "lib");
        Assert.Equal("lib_status lib_f(lib_runtime *runtime, int64_t runtime_, int64_t result_, int64_t state_, " +
            "int64_t p_flet_r, int64_t *result)", Prototype(library, "f"));
    }

    // ───────────────────────────── the library, compiled and called ─────────────────────────────

    /// <summary>
    /// The differential test: every call made from C — and from C++, the same caller compiled as C++ through the
    /// header's <c>extern "C"</c> — under ASan and UBSan, gives the answer the virtual machine gives for the same
    /// call, the value or the failure with its code, and no cell is alive afterwards.
    /// </summary>
    [Theory]
    [InlineData("C")]
    [InlineData("C++")]
    public void TheLibraryAnswersAsTheVirtualMachineDoesUnderSanitizers(string language)
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string? cpp = null;
        if (language == "C++" && (cpp = Need(Find("clang++") ?? Find("g++"), "C++ compiler (clang++ or g++)")) is null)
            return;
        (BytecodeModule module, SyntaxTree tree) = Compile(AbiSource);
        FletCLibraryResult library = FletCLibrary.Compile(module, tree, "abi", Host, "abi.flet");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));

        FletVirtualMachine machine = new(module, Host);
        Assert.True(machine.Execute().IsSuccess);
        Dictionary<string, FletValue> handles = new(StringComparer.Ordinal);
        StringBuilder steps = new();
        List<string> expected = [];
        string text = "héllo, 世界 \U0001F438\u0000!";
        string escaped = CBytes(text);

        void Step(string label, string c, Func<string> vm)
        {
            steps.Append("    line(\"").Append(label).Append("\");\n    { ").Append(c).AppendLine(" }");
            expected.Add(label + ": " + vm());
        }
        string Vm(string function, Func<FletValue, string> render, bool exact, params FletValue[] arguments)
        {
            FletExecutionResult call = machine.InvokeFunction(function, arguments);
            if (!call.IsSuccess)
                return $"status 2 {call.Error!.Code}" + (exact ? "|" + call.Error.Message : "");
            return render(call.Value);
        }
        string Ok(string rendered) => "ok " + rendered;

        Step("add", "int64_t r = 0; if (report(abi_add(rt, 2, 40, &r), 0)) print_i64(r);",
            () => Vm("add", value => Ok(I64(value)), false, I(2), I(40)));
        Step("add overflow", "int64_t r = 0; if (report(abi_add(rt, INT64_MAX, 1, &r), 0)) print_i64(r);",
            () => Vm("add", value => Ok(I64(value)), false, I(long.MaxValue), I(1)));
        Step("half", "double r = 0; if (report(abi_half(rt, 5.0, &r), 0)) print_f64(r);",
            () => Vm("half", value => Ok(F64(value.AsFloat())), false, F(5.0)));
        Step("both", "bool r = 0; if (report(abi_both(rt, true, false, &r), 0)) print_bool(r);",
            () => Vm("both", value => Ok(value.AsBoolean() ? "true" : "false"), false, FletValue.True, FletValue.False));
        Step("narrow", "int64_t r = 0; if (report(abi_narrow(rt, -100, 65535, -2147483647, &r), 0)) print_i64(r);",
            () => Vm("narrow", value => Ok(I64(value)), false, I(-100), I(65535), I(-2147483647)));
        Step("big", "uint64_t r = 0; if (report(abi_big(rt, 9223372036854775807ull, &r), 0)) print_i64((int64_t)r);",
            () => Vm("big", value => Ok(I64(value)), false, I(long.MaxValue)));
        Step("single", "float r = 0; if (report(abi_single(rt, 1.5f, &r), 0)) print_f64(r);",
            () => Vm("single", value => Ok(F64(value.AsFloat())), false, F(1.5)));
        Step("divide by zero", "int64_t r = 0; if (report(abi_divide(rt, 1, 0, &r), 1)) print_i64(r);",
            () => Vm("divide", value => Ok(I64(value)), true, I(1), I(0)));
        Step("shout", $"abi_string r = {{0}}; if (report(abi_shout(rt, {escaped}, {Encoding.UTF8.GetByteCount(text)}, &r), 0)) print_text(&r);",
            () => Vm("shout", value => Ok(Hex(value.AsString())), false, FletValue.FromString(text)));
        Step("size", $"int64_t r = 0; if (report(abi_size(rt, {escaped}, {Encoding.UTF8.GetByteCount(text)}, &r), 0)) print_i64(r);",
            () => Vm("size", value => Ok(I64(value)), false, FletValue.FromString(text)));
        Step("echo empty", "abi_string r = {0}; if (report(abi_echo(rt, NULL, 0, &r), 0)) print_text(&r);",
            () => Vm("echo", value => Ok(Hex(value.AsString())), false, FletValue.FromString("")));
        Step("move", "abi_Point r = {0}; abi_Point p = { 3, 1.25 }; if (report(abi_move(rt, p, 4, &r), 0)) print_point(r);",
            () => Vm("move", value => Ok(Point(value)), false, PointValue(module, 3, 1.25), I(4)));
        Step("span", "int64_t r = 0; abi_Box b = { { 1, 0.0 }, { 10, 0.0 }, 200 }; if (report(abi_span(rt, b, &r), 0)) print_i64(r);",
            () => Vm("span", value => Ok(I64(value)), false, Record(module, "Box", PointValue(module, 1, 0.0),
                PointValue(module, 10, 0.0), I(200))));
        Step("next", "abi_Color r = -1; if (report(abi_next(rt, abi_Color_Green, &r), 0)) print_i64(r);",
            () => Vm("next", value => Ok(VariantIndex(module, value).ToString(CultureInfo.InvariantCulture)), false,
                EnumValue("Color", "Green")));
        Step("parse ok", "int64_t r = 0; if (report(abi_parse(rt, \"frog\", 4, &r), 0)) print_i64(r);",
            () => Vm("parse", ResultOk, false, FletValue.FromString("frog")));
        Step("parse err", "int64_t r = 0; if (report(abi_parse(rt, \"\", 0, &r), 1)) print_i64(r);",
            () => Vm("parse", ResultOk, false, FletValue.FromString("")));
        Step("boom", "int64_t r = 0; if (report(abi_boom(rt, 5, &r), 1)) print_i64(r);",
            () => Vm("boom", value => Ok(I64(value)), true, I(5)));
        Step("counter", "if (report(abi_counter(rt, 5, &counter), 0)) printf(\"handle\\n\");",
            () => Vm("counter", value => { handles["counter"] = value; return Ok("handle"); }, false, I(5)));
        Step("bump", "int64_t r = 0; if (report(abi_bump(rt, counter, 2, &r), 0)) print_i64(r);",
            () => Vm("bump", value => Ok(I64(value)), false, handles["counter"], I(2)));
        Step("bump again", "int64_t r = 0; abi_Counter *again = abi_Counter_retain(counter); abi_Counter_release(counter); " +
            "if (report(abi_bump(rt, again, 3, &r), 0)) print_i64(r); counter = again;",
            () => Vm("bump", value => Ok(I64(value)), false, handles["counter"], I(3)));
        Step("circle area", "abi_Shape *s = NULL; double r = 0; if (report(abi_circle(rt, 2.0, &s), 0) && " +
            "report(abi_area(rt, s, &r), 0)) print_f64(r); abi_Shape_release(s);",
            () => Vm("area", value => Ok(Ok(F64(value.AsFloat()))), false,
                machine.InvokeFunction("circle", [F(2.0)]).Value));
        Step("named", $"abi_Named *n = NULL; abi_string r = {{0}}; if (report(abi_named(rt, {escaped}, " +
            $"{Encoding.UTF8.GetByteCount(text)}, &n), 0) && report(abi_nameOf(rt, n, &r), 0)) print_text(&r); abi_Named_release(n);",
            () => Vm("nameOf", value => Ok(Ok(Hex(value.AsString()))), false,
                machine.InvokeFunction("named", [FletValue.FromString(text)]).Value));
        Step("squares total", "abi_List_Int *l = NULL; int64_t r = 0; if (report(abi_squares(rt, 10, &l), 0) && " +
            "report(abi_total(rt, l, &r), 0)) print_i64(r); abi_List_Int_release(l);",
            () => Vm("total", value => Ok(Ok(I64(value))), false, machine.InvokeFunction("squares", [I(10)]).Value));
        Step("startedCount", "int64_t r = 0; if (report(abi_startedCount(rt, &r), 0)) print_i64(r);",
            () => Vm("startedCount", value => Ok(I64(value)), false));
        Step("nothing", "if (report(abi_nothing(rt), 0)) printf(\"done\\n\");",
            () => Vm("nothing", _ => Ok("done"), false));
        // The contract's refusals, which the virtual machine has no counterpart for.
        Step("bad utf8", "abi_string r = {0}; report(abi_echo(rt, \"\\xC0\\x80\", 2, &r), 0);",
            () => "status 3 FLETC1517");
        Step("null with a length", "int64_t r = 0; report(abi_size(rt, NULL, 3, &r), 0);", () => "status 3 FLETC1517");
        Step("wrong handle", "double r = 0; report(abi_area(rt, (abi_Shape *)(void *)counter, &r), 0);", () => "status 3 FLETC1517");
        Step("null handle", "int64_t r = 0; report(abi_bump(rt, NULL, 1, &r), 0);", () => "status 3 FLETC1517");
        Step("bad enum", "abi_Color r = 0; report(abi_next(rt, 7, &r), 0);", () => "status 3 FLETC1517");
        Step("null runtime", "int64_t r = 0; printf(\"status %d\\n\", abi_add(NULL, 1, 2, &r));", () => "status 3");
        Step("second runtime", "abi_runtime *other = NULL; printf(\"status %d\\n\", abi_runtime_create(&other)); abi_runtime_destroy(other);",
            () => "status 3");
        Step("ignored result", "printf(\"status %d\\n\", abi_shout(rt, \"a\", 1, NULL));", () => "status 0");
        Step("abi version", "printf(\"%d\\n\", (int)abi_abi_version());", () => FletCLibrary.AbiVersion.ToString(CultureInfo.InvariantCulture));

        string main = CPrelude("abi") + $$"""
            static void print_point(abi_Point point) {
                uint64_t bits;
                memcpy(&bits, &point.y, sizeof bits);
                printf("%lld %016llx\n", (long long)point.x, (unsigned long long)bits);
            }

            int main(void) {
                abi_Counter *counter = NULL;
                if (abi_runtime_create(&rt) != ABI_OK) {
                    printf("create failed: %s\n", abi_error_message(rt));
                    return 1;
                }
            {{steps}}
                abi_Counter_release(counter);
                abi_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)abi_debug_live_cells());
                return 0;
            }
            """;
        string[] actual = BuildAndRun(compiler, library, main, cpp).Split('\n');
        expected.Add("live 0");
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// The helpers every C caller of these tests prints with, for library <paramref name="name"/>: a call's line is
    /// its label, then <c>ok</c> and the value, or the status and error code (and message when asked).
    /// </summary>
    private static string CPrelude(string name) => $$"""
        #include "{{name}}.h"
        #include <stdio.h>
        #include <string.h>

        /* Not every test calls every helper. */
        #define FLET_TEST_UNUSED __attribute__((unused))
        static {{name}}_runtime *rt;
        FLET_TEST_UNUSED static void line(const char *label) { printf("%s: ", label); }
        FLET_TEST_UNUSED static int report({{name}}_status status, int message) {
            if (status == 0) {
                printf("ok ");
                return 1;
            }
            printf("status %d %s", (int)status, {{name}}_error_code(rt));
            if (message)
                printf("|%s", {{name}}_error_message(rt));
            printf("\n");
            return 0;
        }
        FLET_TEST_UNUSED static void print_i64(int64_t value) { printf("%lld\n", (long long)value); }
        FLET_TEST_UNUSED static void print_f64(double value) {
            uint64_t bits;
            memcpy(&bits, &value, sizeof bits);
            printf("%016llx\n", (unsigned long long)bits);
        }
        FLET_TEST_UNUSED static void print_bool(bool value) { printf("%s\n", value ? "true" : "false"); }
        FLET_TEST_UNUSED static void print_text({{name}}_string *text) {
            for (size_t index = 0; index < text->length; index++)
                printf("%02x", (unsigned char)text->utf8[index]);
            printf("%s\n", text->utf8[text->length] == '\0' ? "" : " (no NUL)");
            {{name}}_string_free(text);
            {{name}}_string_free(text);
        }

        """;

    /// <summary>
    /// A Result whose Err text is built at run time is boxed rather than a value struct (the C backend holds an enum
    /// String payload in a struct only when every one is a literal): the wrapper reads it through its variant table.
    /// Also a regression test: a function named <c>check</c> was emitted as <c>flet_check_0</c>, the name of the
    /// unit's first type-check table, and the unit did not compile; <c>text</c> and <c>box</c> are table prefixes too.
    /// </summary>
    [Fact]
    public void ABoxedResultAnswersAsTheVirtualMachineDoes()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        (BytecodeModule module, SyntaxTree tree) = Compile("""
            record Pair { left: Int, right: Int }
            class Note { var text: String = ""; }
            export fun check(text: String): Result<Int, String> {
                if (text.length == 0) { return Err("empty: '" + text + "'"); }
                return Ok(text.length);
            }
            export fun doubled(text: String): Result<String, String> {
                if (text == "no") { return Err("refused " + text); }
                return Ok(text + text);
            }
            export fun pair(n: Int): Result<Pair, String> {
                if (n < 0) { return Err("negative " + str(n)); }
                return Ok(Pair(left: n, right: n * 2));
            }
            export fun note(text: String): Result<Note, String> {
                var made = Note();
                made.text = text;
                return Ok(made);
            }
            export fun noteText(n: Note): String { return n.text; }
            export fun ratio(a: Float, b: Float): Result<Float, String> {
                if (b == 0.0) { return Err("zero " + str(a)); }
                return Ok(a / b);
            }
            export fun text(n: Int): Int { return n + 1; }
            export fun box(n: Int): Int { return n * 2; }
            """);
        FletCLibraryResult library = FletCLibrary.Compile(module, tree, "boxed", Host, "boxed.flet");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("froglet_variant_index(flet_r", library.Source);

        FletVirtualMachine machine = new(module, Host);
        Assert.True(machine.Execute().IsSuccess);
        StringBuilder steps = new();
        List<string> expected = [];
        void Step(string label, string c, string function, Func<FletValue, string> ok, params FletValue[] arguments)
        {
            steps.Append("    line(\"").Append(label).Append("\");\n    { ").Append(c).AppendLine(" }");
            FletExecutionResult call = machine.InvokeFunction(function, arguments);
            Assert.True(call.IsSuccess, call.Error?.ToString());
            expected.Add(label + ": " + (call.Value.Kind == FletValueKind.Enum ? Result(call.Value, ok) : "ok " + ok(call.Value)));
        }
        static string Result(FletValue value, Func<FletValue, string> ok)
        {
            FletEnumValue result = value.AsEnum();
            return result.VariantName == "Ok" ? "ok " + ok(result.Payload[0]) : "status 1 |" + result.Payload[0].AsString();
        }
        FletValue S(string text) => FletValue.FromString(text);

        Step("check ok", "int64_t r = 0; if (report(boxed_check(rt, \"frog\", 4, &r), 1)) print_i64(r);", "check", I64, S("frog"));
        Step("check err", "int64_t r = 0; if (report(boxed_check(rt, \"\", 0, &r), 1)) print_i64(r);", "check", I64, S(""));
        Step("doubled ok", "boxed_string r = {0}; if (report(boxed_doubled(rt, \"ab\", 2, &r), 1)) print_text(&r);", "doubled",
            value => Hex(value.AsString()), S("ab"));
        Step("doubled err", "boxed_string r = {0}; if (report(boxed_doubled(rt, \"no\", 2, &r), 1)) print_text(&r);", "doubled",
            value => Hex(value.AsString()), S("no"));
        Step("pair ok", "boxed_Pair r = {0}; if (report(boxed_pair(rt, 4, &r), 1)) printf(\"%lld %lld\\n\", (long long)r.left, (long long)r.right);",
            "pair", value => $"{value.AsRecord().Fields[0].AsInteger()} {value.AsRecord().Fields[1].AsInteger()}", I(4));
        Step("pair err", "boxed_Pair r = {0}; if (report(boxed_pair(rt, -3, &r), 1)) printf(\"%lld\\n\", (long long)r.left);",
            "pair", I64, I(-3));
        Step("note", "boxed_Note *n = NULL; boxed_string r = {0}; if (report(boxed_note(rt, \"hi\", 2, &n), 1) && " +
            "report(boxed_noteText(rt, n, &r), 1)) print_text(&r); boxed_Note_release(n);",
            "noteText", value => "ok " + Hex(value.AsString()), machine.InvokeFunction("note", [S("hi")]).Value.AsEnum().Payload[0]);
        Step("ratio ok", "double r = 0; if (report(boxed_ratio(rt, 3.0, 2.0, &r), 1)) print_f64(r);", "ratio",
            value => F64(value.AsFloat()), F(3.0), F(2.0));
        Step("ratio err", "double r = 0; if (report(boxed_ratio(rt, 3.0, 0.0, &r), 1)) print_f64(r);", "ratio",
            value => F64(value.AsFloat()), F(3.0), F(0.0));
        Step("text", "int64_t r = 0; if (report(boxed_text(rt, 1, &r), 1)) print_i64(r);", "text", I64, I(1));
        Step("box", "int64_t r = 0; if (report(boxed_box(rt, 21, &r), 1)) print_i64(r);", "box", I64, I(21));

        string main = CPrelude("boxed") + $$"""
            int main(void) {
                if (boxed_runtime_create(&rt) != BOXED_OK)
                    return 1;
            {{steps}}
                boxed_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)boxed_debug_live_cells());
                return 0;
            }
            """;
        string[] actual = BuildAndRun(compiler, library, main).Split('\n');
        expected.Add("live 0");
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// The ABI from Rust: a crate with no dependency declares the functions in an <c>extern "C"</c> block, mirrors
    /// the record with <c>#[repr(C)]</c>, links the static library through <c>build.rs</c>, and is built with
    /// <c>cargo --offline</c> into a temporary target folder; each answer is compared with the virtual machine's.
    /// </summary>
    [Fact]
    public void TheLibraryAnswersFromRustAsTheVirtualMachineDoes()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler ||
            Need(OperatingSystem.IsWindows() ? null : Find("ar"), "ar (Unix archiver)") is not { } archiver ||
            Need(Find("cargo"), "cargo (Rust)") is not { } cargo)
            return;
        (BytecodeModule module, SyntaxTree tree) = Compile(AbiSource);
        FletCLibraryResult library = FletCLibrary.Compile(module, tree, "abi", Host, "abi.flet");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        FletVirtualMachine machine = new(module, Host);
        Assert.True(machine.Execute().IsSuccess);

        StringBuilder steps = new();
        List<string> expected = [];
        void Step(string label, string rust, string vm)
        {
            steps.Append("    line(\"").Append(label).Append("\");\n    unsafe { ").Append(rust).AppendLine(" }");
            expected.Add(label + ": " + vm);
        }
        string Vm(string function, Func<FletValue, string> render, bool exact, params FletValue[] arguments)
        {
            FletExecutionResult call = machine.InvokeFunction(function, arguments);
            return call.IsSuccess
                ? render(call.Value)
                : $"status 2 {call.Error!.Code}" + (exact ? "|" + call.Error.Message : "");
        }
        string text = "héllo, 世界 \U0001F438\u0000!";
        string bytes = "b\"" + string.Concat(Encoding.UTF8.GetBytes(text).Select(value => $"\\x{value:x2}")) + "\"";

        Step("add", "let mut r: i64 = 0; if report(rt, abi_add(rt, 2, 40, &mut r), false) { print_i64(r); }",
            Vm("add", value => "ok " + I64(value), false, I(2), I(40)));
        Step("add overflow", "let mut r: i64 = 0; if report(rt, abi_add(rt, i64::MAX, 1, &mut r), false) { print_i64(r); }",
            Vm("add", value => "ok " + I64(value), false, I(long.MaxValue), I(1)));
        Step("half", "let mut r: f64 = 0.0; if report(rt, abi_half(rt, 5.0, &mut r), false) { print_f64(r); }",
            Vm("half", value => "ok " + F64(value.AsFloat()), false, F(5.0)));
        Step("both", "let mut r = false; if report(rt, abi_both(rt, true, true, &mut r), false) { println!(\"{}\", r); }",
            Vm("both", value => "ok " + (value.AsBoolean() ? "true" : "false"), false, FletValue.True, FletValue.True));
        Step("narrow", "let mut r: i64 = 0; if report(rt, abi_narrow(rt, -100, 65535, -2147483647, &mut r), false) { print_i64(r); }",
            Vm("narrow", value => "ok " + I64(value), false, I(-100), I(65535), I(-2147483647)));
        Step("divide by zero", "let mut r: i64 = 0; if report(rt, abi_divide(rt, 1, 0, &mut r), true) { print_i64(r); }",
            Vm("divide", value => "ok " + I64(value), true, I(1), I(0)));
        Step("shout", $"let t: &[u8] = {bytes}; let mut r = AbiString {{ utf8: std::ptr::null_mut(), length: 0 }}; " +
            "if report(rt, abi_shout(rt, t.as_ptr().cast(), t.len(), &mut r), false) { print_text(&mut r); }",
            Vm("shout", value => "ok " + Hex(value.AsString()), false, FletValue.FromString(text)));
        Step("move", "let mut r = Point { x: 0, y: 0.0 }; " +
            "if report(rt, abi_move(rt, Point { x: 3, y: 1.25 }, 4, &mut r), false) { println!(\"{} {:016x}\", r.x, r.y.to_bits()); }",
            Vm("move", value => "ok " + Point(value), false, PointValue(module, 3, 1.25), I(4)));
        Step("next", "let mut r: i32 = -1; if report(rt, abi_next(rt, 1, &mut r), false) { println!(\"{}\", r); }",
            Vm("next", value => "ok " + VariantIndex(module, value).ToString(CultureInfo.InvariantCulture), false,
                EnumValue("Color", "Green")));
        Step("parse err", "let mut r: i64 = 0; if report(rt, abi_parse(rt, std::ptr::null(), 0, &mut r), true) { print_i64(r); }",
            Vm("parse", ResultOk, false, FletValue.FromString("")));
        Step("boom", "let mut r: i64 = 0; if report(rt, abi_boom(rt, 5, &mut r), true) { print_i64(r); }",
            Vm("boom", value => "ok " + I64(value), true, I(5)));
        FletValue counter = machine.InvokeFunction("counter", [I(5)]).Value;
        Step("counter bump", "let mut r: i64 = 0; if report(rt, abi_counter(rt, 5, &mut counter), false) && " +
            "report(rt, abi_bump(rt, counter, 2, &mut r), false) { print_i64(r); }",
            Vm("bump", value => "ok ok " + I64(value), false, counter, I(2)));
        Step("squares total", "let mut l: *mut Opaque = std::ptr::null_mut(); let mut r: i64 = 0; " +
            "if report(rt, abi_squares(rt, 10, &mut l), false) && report(rt, abi_total(rt, l, &mut r), false) { print_i64(r); } " +
            "abi_List_Int_release(l);",
            Vm("total", value => "ok ok " + I64(value), false, machine.InvokeFunction("squares", [I(10)]).Value));
        Step("bad utf8", "let t: &[u8] = b\"\\xc0\\x80\"; let mut r = AbiString { utf8: std::ptr::null_mut(), length: 0 }; " +
            "report(rt, abi_echo(rt, t.as_ptr().cast(), t.len(), &mut r), false);", "status 3 FLETC1517");
        Step("null handle", "let mut r: i64 = 0; report(rt, abi_bump(rt, std::ptr::null_mut(), 1, &mut r), false);",
            "status 3 FLETC1517");

        string main = $$"""
            //! Generated by CLibraryTests: calls the Froglet library "abi" through its C ABI.
            #![allow(non_snake_case)]
            use std::ffi::{c_char, CStr};

            #[repr(C)]
            struct Opaque {
                _private: [u8; 0],
            }
            #[repr(C)]
            #[derive(Clone, Copy)]
            struct Point {
                x: i64,
                y: f64,
            }
            #[repr(C)]
            struct AbiString {
                utf8: *mut c_char,
                length: usize,
            }

            extern "C" {
                fn abi_runtime_create(runtime: *mut *mut Opaque) -> i32;
                fn abi_runtime_destroy(runtime: *mut Opaque);
                fn abi_error_code(runtime: *const Opaque) -> *const c_char;
                fn abi_error_message(runtime: *const Opaque) -> *const c_char;
                fn abi_string_free(string: *mut AbiString);
                fn abi_debug_live_cells() -> u64;
                fn abi_add(runtime: *mut Opaque, a: i64, b: i64, result: *mut i64) -> i32;
                fn abi_half(runtime: *mut Opaque, x: f64, result: *mut f64) -> i32;
                fn abi_both(runtime: *mut Opaque, a: bool, b: bool, result: *mut bool) -> i32;
                fn abi_narrow(runtime: *mut Opaque, a: i8, b: u16, c: i32, result: *mut i64) -> i32;
                fn abi_divide(runtime: *mut Opaque, a: i64, b: i64, result: *mut i64) -> i32;
                fn abi_shout(runtime: *mut Opaque, text: *const c_char, text_length: usize, result: *mut AbiString) -> i32;
                fn abi_echo(runtime: *mut Opaque, text: *const c_char, text_length: usize, result: *mut AbiString) -> i32;
                fn abi_move(runtime: *mut Opaque, p: Point, dx: i64, result: *mut Point) -> i32;
                fn abi_next(runtime: *mut Opaque, c: i32, result: *mut i32) -> i32;
                fn abi_parse(runtime: *mut Opaque, text: *const c_char, text_length: usize, result: *mut i64) -> i32;
                fn abi_boom(runtime: *mut Opaque, n: i64, result: *mut i64) -> i32;
                fn abi_counter(runtime: *mut Opaque, start: i64, result: *mut *mut Opaque) -> i32;
                fn abi_bump(runtime: *mut Opaque, c: *mut Opaque, by: i64, result: *mut i64) -> i32;
                fn abi_Counter_release(handle: *mut Opaque);
                fn abi_squares(runtime: *mut Opaque, count: i64, result: *mut *mut Opaque) -> i32;
                fn abi_total(runtime: *mut Opaque, values: *mut Opaque, result: *mut i64) -> i32;
                fn abi_List_Int_release(handle: *mut Opaque);
            }

            fn line(label: &str) {
                print!("{}: ", label);
            }

            fn text(pointer: *const c_char) -> String {
                unsafe { CStr::from_ptr(pointer) }.to_string_lossy().into_owned()
            }

            fn report(runtime: *mut Opaque, status: i32, message: bool) -> bool {
                if status == 0 {
                    print!("ok ");
                    return true;
                }
                print!("status {} {}", status, text(unsafe { abi_error_code(runtime) }));
                if message {
                    print!("|{}", text(unsafe { abi_error_message(runtime) }));
                }
                println!();
                false
            }

            fn print_i64(value: i64) {
                println!("{}", value);
            }

            fn print_f64(value: f64) {
                println!("{:016x}", value.to_bits());
            }

            fn print_text(string: &mut AbiString) {
                let bytes = unsafe { std::slice::from_raw_parts(string.utf8.cast::<u8>(), string.length) };
                let hex: String = bytes.iter().map(|byte| format!("{:02x}", byte)).collect();
                let terminated = unsafe { *string.utf8.add(string.length) } == 0;
                println!("{}{}", hex, if terminated { "" } else { " (no NUL)" });
                unsafe { abi_string_free(string) };
            }

            fn main() {
                let mut rt: *mut Opaque = std::ptr::null_mut();
                if unsafe { abi_runtime_create(&mut rt) } != 0 {
                    println!("create failed");
                    return;
                }
                let mut counter: *mut Opaque = std::ptr::null_mut();
            {{steps}}
                unsafe {
                    abi_Counter_release(counter);
                    abi_runtime_destroy(rt);
                }
                println!("live {}", unsafe { abi_debug_live_cells() });
            }
            """;

        string work = Directory.CreateTempSubdirectory("froglet-c-library-rust").FullName;
        try
        {
            WriteLibrary(work, library);
            Run(compiler, ["-std=c11", "-O1", "-fvisibility=hidden", "-fPIC", "-DFROGLET_TRACK_ALLOCATIONS", "-c",
                library.SourceFileName, "-o", "abi.o"], work, 180);
            Run(archiver, ["rcs", "libabi.a", "abi.o"], work, 60);
            string crate = Path.Combine(work, "caller");
            Directory.CreateDirectory(Path.Combine(crate, "src"));
            File.WriteAllText(Path.Combine(crate, "Cargo.toml"), """
                [package]
                name = "abi-caller"
                version = "0.1.0"
                edition = "2021"
                publish = false

                [dependencies]
                """);
            File.WriteAllText(Path.Combine(crate, "build.rs"), $$"""
                fn main() {
                    // The archive by its path, so no linker prefers a shared library of the same name.
                    println!("cargo:rustc-link-arg-bins={{Path.Combine(work, "libabi.a").Replace("\\", "\\\\")}}");
                    if cfg!(all(unix, not(target_os = "macos"))) {
                        println!("cargo:rustc-link-arg-bins=-lm");
                    }
                }
                """);
            File.WriteAllText(Path.Combine(crate, "src", "main.rs"), main);
            string output = Run(cargo, ["run", "--offline", "--quiet"], crate, 300,
                new Dictionary<string, string> { ["CARGO_TARGET_DIR"] = Path.Combine(work, "target") });
            expected.Add("live 0");
            Assert.Equal(expected, output.Trim().Split('\n'));
        }
        finally
        {
            Delete(work);
        }
    }

    /// <summary>
    /// The ABI from Swift: the header imported as a bridging header (<c>swiftc -import-objc-header</c>), the library's
    /// object linked in; each answer is compared with the virtual machine's.
    /// </summary>
    [Fact]
    public void TheLibraryAnswersFromSwiftAsTheVirtualMachineDoes()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler || Need(Find("swiftc"), "swiftc (Swift)") is not { } swiftc)
            return;
        (BytecodeModule module, SyntaxTree tree) = Compile(AbiSource);
        FletCLibraryResult library = FletCLibrary.Compile(module, tree, "abi", Host, "abi.flet");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        FletVirtualMachine machine = new(module, Host);
        Assert.True(machine.Execute().IsSuccess);

        StringBuilder steps = new();
        List<string> expected = [];
        void Step(string label, string swift, string vm)
        {
            steps.Append("do { line(\"").Append(label).Append("\"); ").Append(swift).AppendLine(" }");
            expected.Add(label + ": " + vm);
        }
        string Vm(string function, Func<FletValue, string> render, bool exact, params FletValue[] arguments)
        {
            FletExecutionResult call = machine.InvokeFunction(function, arguments);
            return call.IsSuccess
                ? render(call.Value)
                : $"status 2 {call.Error!.Code}" + (exact ? "|" + call.Error.Message : "");
        }
        const string text = "héllo, 世界 \U0001F438\u0000!";

        Step("add", "var r: Int64 = 0; if report(abi_add(rt, 2, 40, &r), false) { print(r) }",
            Vm("add", value => "ok " + I64(value), false, I(2), I(40)));
        Step("add overflow", "var r: Int64 = 0; if report(abi_add(rt, Int64.max, 1, &r), false) { print(r) }",
            Vm("add", value => "ok " + I64(value), false, I(long.MaxValue), I(1)));
        Step("half", "var r = 0.0; if report(abi_half(rt, 5.0, &r), false) { print(bits(r)) }",
            Vm("half", value => "ok " + F64(value.AsFloat()), false, F(5.0)));
        Step("shout", "var r = abi_string(); if report(withBytes(\"héllo, 世界 \\u{1F438}\\u{0}!\") { abi_shout(rt, $0, $1, &r) }, false) " +
            "{ print(hex(&r)) }",
            Vm("shout", value => "ok " + Hex(value.AsString()), false, FletValue.FromString(text)));
        Step("move", "var r = abi_Point(); if report(abi_move(rt, abi_Point(x: 3, y: 1.25), 4, &r), false) { print(\"\\(r.x) \\(bits(r.y))\") }",
            Vm("move", value => "ok " + Point(value), false, PointValue(module, 3, 1.25), I(4)));
        Step("next", "var r: abi_Color = -1; if report(abi_next(rt, abi_Color(abi_Color_Green), &r), false) { print(r) }",
            Vm("next", value => "ok " + VariantIndex(module, value).ToString(CultureInfo.InvariantCulture), false,
                EnumValue("Color", "Green")));
        Step("parse err", "var r: Int64 = 0; if report(abi_parse(rt, nil, 0, &r), true) { print(r) }",
            Vm("parse", ResultOk, false, FletValue.FromString("")));
        Step("boom", "var r: Int64 = 0; if report(abi_boom(rt, 5, &r), true) { print(r) }",
            Vm("boom", value => "ok " + I64(value), true, I(5)));
        Step("counter bump", "var c: OpaquePointer? = nil; var r: Int64 = 0; " +
            "if report(abi_counter(rt, 5, &c), false) && report(abi_bump(rt, c, 2, &r), false) { print(r) }; abi_Counter_release(c)",
            Vm("bump", value => "ok ok " + I64(value), false, machine.InvokeFunction("counter", [I(5)]).Value, I(2)));
        Step("bad utf8", "var r = abi_string(); _ = report(abi_echo(rt, [CChar(bitPattern: 0xC0), CChar(bitPattern: 0x80)], 2, &r), false)",
            "status 3 FLETC1517");
        Step("null handle", "var r: Int64 = 0; _ = report(abi_bump(rt, nil, 1, &r), false)", "status 3 FLETC1517");

        string main = SwiftProgram("abi", steps.ToString());

        expected.Add("live 0");
        Assert.Equal(expected, BuildAndRunSwift(compiler, swiftc, library, main));
    }

    /// <summary>A Swift caller of library <paramref name="name"/>: the helpers its steps print with, the steps, the leak check.</summary>
    private static string SwiftProgram(string name, string steps) => $$"""
        // Generated by CLibraryTests: calls the Froglet library "{{name}}" through its C ABI.
        import Foundation

        var rt: OpaquePointer? = nil
        func line(_ label: String) { print("\(label): ", terminator: "") }
        func report(_ status: {{name}}_status, _ message: Bool) -> Bool {
            if status == 0 {
                print("ok ", terminator: "")
                return true
            }
            var text = "status \(status) \(String(cString: {{name}}_error_code(rt)))"
            if message { text += "|\(String(cString: {{name}}_error_message(rt)))" }
            print(text)
            return false
        }
        func bits(_ value: Double) -> String { String(format: "%016llx", value.bitPattern) }
        func hex(_ string: inout {{name}}_string) -> String {
            let text = UnsafeRawBufferPointer(start: string.utf8, count: string.length)
                .map { String(format: "%02x", $0) }.joined()
            {{name}}_string_free(&string)
            return text
        }
        func withBytes<T>(_ text: String, _ body: (UnsafePointer<CChar>?, Int) -> T) -> T {
            let bytes = Array(text.utf8)
            return bytes.withUnsafeBufferPointer { buffer in
                buffer.withMemoryRebound(to: CChar.self) { body($0.baseAddress, $0.count) }
            }
        }

        guard {{name}}_runtime_create(&rt) == 0 else {
            print("create failed")
            exit(1)
        }
        {{steps}}
        {{name}}_runtime_destroy(rt)
        print("live \({{name}}_debug_live_cells())")
        """;

    /// <summary>The library compiled as C, the Swift caller against its header as a bridging header; the output's lines.</summary>
    private static string[] BuildAndRunSwift(string compiler, string swiftc, FletCLibraryResult library, string main)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-library-swift").FullName;
        try
        {
            WriteLibrary(work, library);
            File.WriteAllText(Path.Combine(work, "main.swift"), main);
            Run(compiler, ["-std=c11", "-O1", "-fvisibility=hidden", "-DFROGLET_TRACK_ALLOCATIONS", "-c",
                library.SourceFileName, "-o", "library.o"], work, 180);
            Run(swiftc, ["-Xcc", "-DFROGLET_TRACK_ALLOCATIONS", "-import-objc-header", library.HeaderFileName,
                "main.swift", "library.o", "-o", "caller"], work, 300);
            return Run(Path.Combine(work, "caller"), [], work, 60).Trim().Split('\n');
        }
        finally
        {
            Delete(work);
        }
    }

    /// <summary>
    /// The class shapes from Swift: constructors, a method with an explicit symbol, a setter and getter, a String
    /// field, the header's upcast, retained and released handles, an interface; compared with the virtual machine.
    /// </summary>
    [Fact]
    public void ExportedClassesAnswerFromSwiftAsTheVirtualMachineDoes()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler || Need(Find("swiftc"), "swiftc (Swift)") is not { } swiftc)
            return;
        (FletCLibraryResult library, FletCompilationResult compilation) = BuildSource(GeoSource, "geo");
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        FletVirtualMachine machine = new(compilation.Module!, Host);
        Assert.True(machine.Execute().IsSuccess);
        FletValue Call(string symbol, params FletValue[] arguments) =>
            machine.InvokeFunction(library.Functions.Single(function => function.Symbol == symbol).FunctionName, arguments).Value;

        StringBuilder steps = new();
        List<string> expected = [];
        void Step(string label, string swift, string vm)
        {
            steps.Append("do { line(\"").Append(label).Append("\"); ").Append(swift).AppendLine(" }");
            expected.Add(label + ": " + vm);
        }
        FletValue point = Call("geo_Point_new", F(3), F(4));
        Step("norm2", "var p: OpaquePointer? = nil; var r = 0.0; if report(geo_Point_new(rt, 3, 4, &p), false) && " +
            "report(geo_point_norm2(rt, p, &r), false) { print(bits(r)) }; geo_Point_release(p)",
            "ok ok " + F64(Call("geo_point_norm2", point).AsFloat()));
        FletValue moved = Call("geo_Point_new", F(1), F(2));
        Call("geo_Point_set_x", moved, F(7.25));
        Step("set and get", "var p: OpaquePointer? = nil; var r = 0.0; _ = geo_Point_new(rt, 1, 2, &p); _ = geo_Point_set_x(rt, p, 7.25); " +
            "if report(geo_Point_get_x(rt, p, &r), false) { print(bits(r)) }; geo_Point_release(p)",
            "ok " + F64(Call("geo_Point_get_x", moved).AsFloat()));
        Step("label", "var p: OpaquePointer? = nil; var r = geo_string(); _ = geo_Point_polar(rt, 2, 90, &p); " +
            "if report(geo_Point_get_label(rt, p, &r), false) { print(hex(&r)) }; geo_Point_release(p)",
            "ok " + Hex(Call("geo_Point_get_label", Call("geo_Point_polar", F(2), F(90))).AsString()));
        Step("subclass as base", "var p3: OpaquePointer? = nil; var r = 0.0; _ = geo_Point3_new(rt, 1, 2, 3, &p3); " +
            "if report(geo_point_norm2(rt, geo_Point3_as_Point(p3), &r), false) { print(bits(r)) }; geo_Point3_release(p3)",
            "ok " + F64(Call("geo_point_norm2", Call("geo_Point3_new", F(1), F(2), F(3))).AsFloat()));
        FletValue counter = Call("geo_Counter_new");
        Call("geo_Counter_bump", counter);
        Step("counter", "var c: OpaquePointer? = nil; var r: Int64 = 0; _ = geo_Counter_new(rt, &c); let again = geo_Counter_retain(c); " +
            "_ = geo_Counter_bump(rt, c, &r); geo_Counter_release(c); if report(geo_Counter_bump(rt, again, &r), false) { print(r) }; " +
            "geo_Counter_release(again)",
            "ok " + I64(Call("geo_Counter_bump", counter)));
        Step("interface", "var s: OpaquePointer? = nil; var r = 0.0; _ = geo_Square_new(rt, 2.5, &s); " +
            "if report(geo_Shape_area(rt, geo_Square_as_Shape(s), &r), false) { print(bits(r)) }; geo_Square_release(s)",
            "ok " + F64(Call("geo_Shape_area", Call("geo_Square_new", F(2.5))).AsFloat()));
        Step("null self", "var r = 0.0; _ = report(geo_point_norm2(rt, nil, &r), false)", "status 3 FLETC1517");

        expected.Add("live 0");
        Assert.Equal(expected, BuildAndRunSwift(compiler, swiftc, library, SwiftProgram("geo", steps.ToString())));
    }

    [Fact]
    public void AnExportedOverloadSetGetsAReadableSymbolPerOverload()
    {
        // FROGLET_SPEC.md §10: a name declared once keeps its plain symbol; each overload's symbol carries a
        // readable suffix from its Froglet parameter types, and the header shows the Froglet signature.
        const string source = """
            record Circle { radius: Float }
            record Square { side: Float }
            export fun area(shape: Circle): Float { return shape.radius * shape.radius * 3.0; }
            export fun area(shape: Square): Float { return shape.side * shape.side; }
            export fun area(width: Float, height: Float): Float { return width * height; }
            export fun lone(value: Int): Int { return value + 1; }
            """;
        FletCLibraryResult library = Build(source, "geo");
        Assert.Equal(
            ["geo_area_circle", "geo_area_float_float", "geo_area_square", "geo_lone"],
            library.Functions.Select(function => function.Symbol).Order(StringComparer.Ordinal));
        Assert.Contains("area(Circle)", library.Functions.Select(function => function.FrogletName));
        Assert.Contains("Froglet: fun area(shape: Circle): Float", library.Header);
        Assert.Contains("Froglet: fun area(width: Float, height: Float): Float", library.Header);

        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string output = BuildAndRun(compiler, library, """
            #include "geo.h"
            #include <stdio.h>
            int main(void) {
                geo_runtime *rt = NULL;
                if (geo_runtime_create(&rt) != 0)
                    return 1;
                double circle = 0, square = 0, rectangle = 0;
                int64_t next = 0;
                geo_Circle c = { 2.0 };
                geo_Square s = { 3.0 };
                printf("%d %d %d %d\n", geo_area_circle(rt, c, &circle), geo_area_square(rt, s, &square),
                    geo_area_float_float(rt, 2.0, 5.0, &rectangle), geo_lone(rt, 41, &next));
                printf("%g %g %g %lld\n", circle, square, rectangle, (long long)next);
                geo_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)geo_debug_live_cells());
                return 0;
            }
            """);
        Assert.Equal("0 0 0 0\n12 9 10 42\nlive 0", output);
    }

    [Fact]
    public void TheTopLevelCodeRunsWithEachRuntimeAndItsFailureIsReported()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        FletCLibraryResult library = Build("""
            Int runs = 0;
            runs = runs + 1;
            export fun count(): Int { return runs; }
            """, "starts");
        string output = BuildAndRun(compiler, library, """
            #include "starts.h"
            #include <stdio.h>
            int main(void) {
                for (int round = 0; round < 2; round++) {
                    starts_runtime *rt = NULL;
                    int64_t runs = 0;
                    printf("%d ", starts_runtime_create(&rt));
                    int counted = starts_count(rt, &runs); /* before reading runs: C leaves argument order open */
                    printf("%d %lld\n", counted, (long long)runs);
                    starts_runtime_destroy(rt);
                }
                starts_runtime_destroy(NULL);
                printf("live %llu\n", (unsigned long long)starts_debug_live_cells());
                return 0;
            }
            """);
        // A runtime's globals are new each time: the top-level code runs again.
        Assert.Equal("0 0 1\n0 0 1\nlive 0", output);

        FletCLibraryResult failing = Build("""
            Int zero = 0;
            Int broken = 1 / zero;
            export fun value(): Int { return broken; }
            """, "fails");
        string failure = BuildAndRun(compiler, failing, """
            #include "fails.h"
            #include <stdio.h>
            int main(void) {
                fails_runtime *rt = NULL;
                int status = fails_runtime_create(&rt);
                printf("%d %s %s\n", status, fails_error_code(rt), rt != NULL ? "runtime" : "none");
                int64_t value = 0;
                printf("%d\n", fails_value(rt, &value));
                fails_runtime_destroy(rt);
                fails_runtime *again = NULL;
                printf("%d\n", fails_runtime_create(&again));
                fails_runtime_destroy(again);
                printf("live %llu\n", (unsigned long long)fails_debug_live_cells());
                return 0;
            }
            """);
        Assert.Equal("2 FLET2002 runtime\n3\n2\nlive 0", failure);
    }

    [Fact]
    public void HandlesOutliveTheirRuntimeOnlyAsShellsToRelease()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        FletCLibraryResult library = Build("""
            class Bag { var items: Int = 0; }
            export fun bag(): Bag { return Bag(); }
            export fun fill(bag: Bag, count: Int): Int { bag.items = bag.items + count; return bag.items; }
            """, "bags");
        string output = BuildAndRun(compiler, library, """
            #include "bags.h"
            #include <stdio.h>
            int main(void) {
                bags_runtime *rt = NULL;
                bags_runtime_create(&rt);
                bags_Bag *bag = NULL;
                int64_t items = 0;
                bags_bag(rt, &bag);
                bags_fill(rt, bag, 3, &items);
                printf("%lld live %llu\n", (long long)items, (unsigned long long)bags_debug_live_cells());
                bags_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)bags_debug_live_cells());
                bags_runtime_create(&rt);
                printf("%d %s\n", bags_fill(rt, bag, 1, &items), bags_error_code(rt));
                bags_Bag_release(bag);
                bags_runtime_destroy(rt);
                return 0;
            }
            """);
        Assert.Equal("3 live 1\nlive 0\n3 FLETC1517", output);
    }

    /// <summary>Only the exported functions are visible, in the object a static library holds and in the shared one.</summary>
    [Fact]
    public void OnlyTheExportedSymbolsAreVisible()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler ||
            Need(OperatingSystem.IsWindows() ? null : Find("nm"), "nm (Unix symbol lister)") is not { } nm)
            return;
        FletCLibraryResult library = Build(AbiSource, "abi");
        string work = Directory.CreateTempSubdirectory("froglet-c-library-nm").FullName;
        try
        {
            WriteLibrary(work, library);
            string[] flags = ["-std=c11", "-O2", "-fvisibility=hidden", "-fPIC"];
            Run(compiler, [.. flags, "-c", "abi.c", "-o", "abi.o"], work, 120);
            string shared = OperatingSystem.IsMacOS() ? "libabi.dylib" : "libabi.so";
            Run(compiler, [.. flags, "-shared", "abi.c", "-o", shared, "-lm"], work, 120);

            string[] expected = [.. library.ExportedSymbols];
            Assert.Equal(expected, DefinedGlobals(nm, "abi.o", work));
            Assert.Equal(expected, DefinedGlobals(nm, shared, work));
        }
        finally
        {
            Delete(work);
        }
    }

    [Fact]
    public void TheHeaderCompilesAsCAndAsCpp()
    {
        if (Need(CCompiler(), "C compiler") is null ||
            Need(Find("clang++") ?? Find("g++"), "C++ compiler (clang++ or g++)") is not { } cpp)
            return;
        FletCLibraryResult library = Build(AbiSource, "abi");
        string work = Directory.CreateTempSubdirectory("froglet-c-library-cpp").FullName;
        try
        {
            WriteLibrary(work, library);
            File.WriteAllText(Path.Combine(work, "use.cpp"), """
                #include "abi.h"
                int main() {
                    abi_runtime *runtime = nullptr;
                    abi_Point point = { 1, 2.0 };
                    (void)point;
                    return abi_runtime_create(&runtime) == ABI_OK ? 0 : 1;
                }
                """);
            Run(cpp, ["-std=c++17", "-Wall", "-Wextra", "-Werror", "-fsyntax-only", "use.cpp"], work, 120);
        }
        finally
        {
            Delete(work);
        }
    }

    /// <summary>
    /// Seeded random bytes through the UTF-8 decoder and encoder: a string .NET's strict decoder accepts crosses and
    /// comes back byte for byte, with its UTF-16 length; anything else is refused as misuse, never decoded loosely.
    /// </summary>
    [Fact]
    public void RandomBytesCrossExactlyWhenTheyAreUtf8()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        FletCLibraryResult library = Build("""
            export fun echo(text: String): String { return text; }
            export fun units(text: String): Int { return text.length; }
            """, "fuzz");
        Random random = new(20261121);
        UTF8Encoding strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        List<byte[]> inputs = [];
        List<string> expected = [];
        for (int index = 0; index < 600; index++)
        {
            byte[] bytes = index % 3 == 0 ? RandomBytes(random) : Mutate(random, ValidUtf8(random));
            string? decoded;
            try
            {
                decoded = strict.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                decoded = null;
            }
            inputs.Add(bytes);
            expected.Add(decoded is null
                ? "misuse misuse"
                : $"{Convert.ToHexString(bytes).ToLowerInvariant()} {decoded.Length}");
        }

        StringBuilder data = new();
        foreach (byte[] input in inputs)
            data.Append(Convert.ToHexString(input)).Append('\n');
        string main = """
            #include "fuzz.h"
            #include <stdio.h>
            #include <stdlib.h>
            #include <string.h>
            static int digit(int c) { return c <= '9' ? c - '0' : c - 'A' + 10; }
            int main(void) {
                fuzz_runtime *rt = NULL;
                if (fuzz_runtime_create(&rt) != FUZZ_OK)
                    return 1;
                FILE *file = fopen("inputs.txt", "r");
                char line[4096];
                unsigned char bytes[2048];
                while (fgets(line, sizeof line, file) != NULL) {
                    size_t length = strcspn(line, "\n") / 2;
                    for (size_t index = 0; index < length; index++)
                        bytes[index] = (unsigned char)(digit(line[2 * index]) * 16 + digit(line[2 * index + 1]));
                    /* A copy of exactly `length` bytes, so ASan sees a read past them. */
                    char *input = (char *)malloc(length == 0 ? 1 : length);
                    memcpy(input, bytes, length);
                    fuzz_string echoed = {0};
                    int64_t units = 0;
                    if (fuzz_echo(rt, input, length, &echoed) != FUZZ_OK) {
                        printf("misuse ");
                    } else {
                        for (size_t index = 0; index < echoed.length; index++)
                            printf("%02x", (unsigned char)echoed.utf8[index]);
                        printf(" ");
                        fuzz_string_free(&echoed);
                    }
                    if (fuzz_units(rt, input, length, &units) != FUZZ_OK)
                        printf("misuse\n");
                    else
                        printf("%lld\n", (long long)units);
                    free(input);
                }
                fclose(file);
                fuzz_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)fuzz_debug_live_cells());
                return 0;
            }
            """;
        string[] actual = BuildAndRun(compiler, library, main, files: [("inputs.txt", data.ToString())]).Split('\n');
        expected.Add("live 0");
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// Examples/Froglet/c_library: the library built from its .flet, then called from C (statically linked), from
    /// Python through ctypes and from Rust (shared and static library, no sanitizer: Python and cargo load them
    /// as they are). Each prints what the README says it prints.
    /// </summary>
    [Fact]
    public void TheExampleLibraryAnswersFromCPythonAndRustAsItsReadmeSays()
    {
        if (Need(CCompiler(), "C compiler") is not { } compiler ||
            Need(OperatingSystem.IsWindows() ? null : "ar", "Unix toolchain (this example builds with ar)") is null)
            return;
        string example = Path.Combine(RepositoryRoot(), "Examples", "Froglet", "c_library");
        string expected = string.Join('\n', [
            "first jump: 360 points",
            "best jump: 150 cm, 10 cm high",
            "medal: gold",
            "FROGGY: 360 points",
            "speed: 3 m/s",
            "card of froggy: 2 jumps, best 360 points",
            "score of a foul failed (status 2): JUMP_FOUL A jump cannot go backwards.",
            "average of no jumps failed (status 2): FLET2002 Division by zero."]);
        Assert.Contains("```text\n" + expected + "\n```", File.ReadAllText(Path.Combine(example, "README.md")).ReplaceLineEndings("\n"));

        string path = Path.Combine(example, "scoring.flet");
        FletCLibraryResult library = FletCLibrary.CompileSource(File.ReadAllText(path), path, "scoring", Host,
            out FletCompilationResult compiled, "scoring.flet");
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));

        string work = Directory.CreateTempSubdirectory("froglet-c-library-example").FullName;
        try
        {
            WriteLibrary(work, library);
            string[] flags = ["-std=c11", "-O2", "-fvisibility=hidden", "-fPIC"];
            Run(compiler, [.. flags, "-c", "scoring.c", "-o", "scoring.o"], work, 180);
            Run(Find("ar") ?? "ar", ["rcs", "libscoring.a", "scoring.o"], work, 60);
            string shared = OperatingSystem.IsMacOS() ? "libscoring.dylib" : "libscoring.so";
            Run(compiler, [.. flags, "-shared", "scoring.c", "-o", shared, "-lm"], work, 180);

            Run(compiler, ["-std=c11", "-Wall", "-Wextra", "-Werror", "-I", work, Path.Combine(example, "main.c"),
                "libscoring.a", "-lm", "-o", "scores"], work, 180);
            Assert.Equal(expected, Run(Path.Combine(work, "scores"), [], work, 60).Trim().ReplaceLineEndings("\n"));

            if (Need(Find("python3"), "python3: the Python caller is not run") is { } python)
            {
                Assert.Equal(expected, Run(python, ["-I", Path.Combine(example, "scoring.py"), Path.Combine(work, shared)],
                    work, 60).Trim().ReplaceLineEndings("\n"));
            }

            // cargo only when it is installed, offline, with its target in the temporary folder: never a download.
            if (Need(Find("cargo"), "cargo: the Rust caller is not run") is { } cargo)
            {
                string rust = Path.Combine(work, "rust");
                Directory.CreateDirectory(Path.Combine(rust, "src"));
                foreach (string file in (string[])["Cargo.toml", "build.rs", "src/main.rs"])
                    File.Copy(Path.Combine(example, "rust", file), Path.Combine(rust, file));
                string output = Run(cargo, ["run", "--offline", "--quiet"], rust, 300, new Dictionary<string, string>
                {
                    ["SCORING_LIB_DIR"] = work,
                    ["CARGO_TARGET_DIR"] = Path.Combine(work, "target")
                });
                Assert.Equal(expected, output.Trim().ReplaceLineEndings("\n"));
            }
        }
        finally
        {
            Delete(work);
        }
    }

    // ───────────────────────────── page scripts (std.dom, ABI 2) ─────────────────────────────

    private const string PageSource = """
        include std.dom;

        export fun start() {
            const button = document.getElementById("go");
            button.textContent = "ready " + str(button.childElementCount);
            button.addEventListener("click", fun(e: Event) {
                console.log("clicked " + e.type);
                e.currentTarget.classList.toggle("on", true);
            });
        }
        """;

    /// <summary>
    /// A function that makes a closure keeps its locals' declared types natively (FLETC1511 before): <c>id</c>, a
    /// String parameter the closure captures, and <c>z</c>, a local holding an Element, reach typed page calls as a
    /// String and an Element through their cells, as the virtual machine and the web build have them.
    /// </summary>
    [Fact]
    public void AClosureMakingFunctionKeepsItsCapturedLocalsTypes()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.dom;

            fun byId(id: String): Element {
                const e = document.getElementById(id);
                if (e != null) { return e; }
                return document.createElement("div");
            }

            fun popOut(id: String, delay: Int, scale: Float) {
                const z = byId("z" + id);
                z.id = "z" + id + "-gone";
                z.classList.add("leaving");
                setTimeout(fun() {
                    z.textContent = id + " " + str(scale * 2.0);
                    byId("z" + id + "-gone").remove();
                }, delay + 1);
            }

            export fun start() {
                popOut("1", 200, 1.5);
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
    }

    /// <summary>
    /// dom.bind and dom.list natively, under both include forms: the compiler's code for each record, Json, String and
    /// Int compiles to C; a bind is one host call (op 170) with the value's JSON, append of a String one call (160), and
    /// a Text or a fragment goes where a Node is taken. What the host does with them is LilyFrame's (froglet_dom.rs).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindAndListCompileNatively(bool aliased)
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        // (Under an alias std.dom's globals are not reached, document among them: that form gets its elements given.)
        string source = aliased ? """
            include std.dom as dom;
            include std.json as json;
            record Row { id: Int, name: String, tags: List<String> }

            fun draw(parent: Element, rows: List<Row>) {
                dom.list(parent, rows, fun(r: Row): String { return str(r.id); }, fun(r: Row): Element {
                    const li = parent.cloneNode(false);
                    dom.bind(li, r);
                    li.append(r.name);
                    return li;
                });
                dom.bind(parent, json.parse("{\"a\": 1}"));
            }

            export fun start() { }

            fun fill(parent: Element) {
                var none: List<Row> = [];
                draw(parent, none);
            }
            """ : """
            include std.dom;
            include std.json as json;
            record Due { day: String, at: Float }
            record Row { id: Int, name: String, link: String?, late: Bool, due: Due, tags: List<String> }

            fun draw(parent: Element, rows: List<Row>) {
                list(parent, rows, fun(r: Row): String { return str(r.id); }, fun(r: Row): Element {
                    const li = document.createElement("li");
                    li.dataset.set("rowId", str(r.id));
                    li.append(r.name);
                    li.prepend(document.createTextNode("#"));
                    bind(li, r);
                    return li;
                });
                list(parent, [1, 2], fun(n: Int): String { return str(n); }, fun(n: Int): Element {
                    return document.createElement("b");
                });
                list(parent, ["a"], fun(s: String): String { return s; }, fun(s: String): Element {
                    const f = document.createDocumentFragment();
                    f.append(s);
                    const e = document.createElement("i");
                    e.appendChild(f);
                    return e;
                });
                bind(parent, json.parse("{\"a\": 1}"));
            }

            export fun start() {
                var none: List<Row> = [];
                draw(document.createElement("ul"), none);
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        // (The aliased form has no document to reach its functions from start: it is checked to compile, not run.)
        if (aliased)
            return;
        Assert.Contains("call.op = 170u;", library.Source);
        Assert.Contains("call.op = 160u;", library.Source);
        Assert.Contains("call.op = 161u;", library.Source);
        Assert.Contains("call.op = 166u;", library.Source);
        Assert.Contains("call.op = 19u;", library.Source);
    }

    /// <summary>
    /// json.decode&lt;T&gt; natively: records holding typed lists and maps of records (checked against their element's
    /// definition when stored), optional members and elements, and the decoder's errors naming the failing member's
    /// path, as on the virtual machine and the web.
    /// </summary>
    [Fact]
    public void JsonDecodeReadsTypedRecordsAndNamesWhereItFails()
    {
        FletHost jsonHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.json as json;

            record Item { name: String, price: Float, tags: List<String>, note: String? }
            record Order { id: Int, items: List<Item>, paid: Bool, extra: Map<String, Int>, raw: Json?, parent: Order? }

            export fun count(text: String): Int {
                const order = json.decode<Order>(text);
                var total = 0;
                for (item in order.items) { total += item.tags.length; }
                return order.items.length * 100 + total;
            }

            export fun sum(text: String): Int {
                var total = 0;
                for (value in json.decode<List<Int?>>(text)) { total += value ?? 1000; }
                return total;
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "dec", jsonHost,
            out FletCompilationResult compilation, "dec.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("dec") + """
            static void count(const char *text) {
                int64_t value = 0;
                if (report(dec_count(rt, text, strlen(text), &value), 1)) print_i64(value);
            }
            int main(void) {
                if (dec_runtime_create(&rt) != DEC_OK)
                    return 1;
                count("{\"id\": 42, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": 1.5, \"tags\": [\"a\", \"b\"]}, {\"name\": \"ink\", \"price\": 2, \"tags\": [], \"note\": \"blue\"}], \"extra\": {\"x\": 1, \"y\": -2}, \"raw\": [1, {\"k\": null}], \"parent\": {\"id\": 1, \"paid\": false, \"items\": [], \"extra\": {}, \"parent\": null}}");
                count("{\"id\": 1, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": \"cheap\", \"tags\": []}], \"extra\": {}}");
                count("{\"id\": 1.5, \"paid\": true, \"items\": [], \"extra\": {}}");
                count("{\"id\": 1, \"items\": [], \"extra\": {}}");
                count("{\"id\": 1, \"paid\": true, \"items\": [], \"extra\": {\"a\": \"x\"}}");
                count("[1, 2]");
                count("{\"id\": 1, \"paid\": true, \"items\": [{\"name\": \"pen\", \"price\": 1, \"tags\": [1]}], \"extra\": {}}");
                int64_t value = 0;
                if (report(dec_sum(rt, "[1, null, 3]", 12, &value), 1)) print_i64(value);
                dec_runtime_destroy(rt);
                return 0;
            }
            """;
        // (Checked by hand with MinGW's gcc, without the sanitizers it has not got: the same lines.)
        Assert.Equal("""
            ok 202
            status 2 FLET2010|json.decode: at $.items[0].price: expected a Float, found a String.
            status 2 FLET2010|json.decode: at $.id: expected an Int, found the number 1.5.
            status 2 FLET2010|json.decode: $.paid is missing (expected a Bool).
            status 2 FLET2010|json.decode: at $.extra["a"]: expected an Int, found a String.
            status 2 FLET2010|json.decode: at $: expected an object (Order), found an array.
            status 2 FLET2010|json.decode: at $.items[0].tags[0]: expected a String, found the number 1.
            ok 1004
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// std.json natively holds every value one call reads until the call returns: a loop that parses again and again
    /// is bounded over the whole call (256 MiB of strings and numbers, four million values), failing closed with
    /// FLET3303, where its 32-bit stores used to wrap and write past their end. An object's distinct names (keys,
    /// length) are counted through a table, in linear time: half a million members took the old pairwise comparison
    /// hours. Repeated names, the empty one included, count once.
    /// </summary>
    [Fact]
    public void JsonHeldByOneCallIsBoundedAndNamesAreCountedInLinearTime()
    {
        FletHost jsonHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(JsonHeldSource, "<memory>", "held", jsonHost,
            out FletCompilationResult compilation, "held.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("FROGLET_JSON_MAX_HELD_BYTES", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        Assert.Equal(JsonHeldExpected.ReplaceLineEndings("\n"),
            BuildAndRun(compiler, library, CPrelude("held") + JsonHeldMain).ReplaceLineEndings("\n"));
    }

    internal const string JsonHeldSource = """
        include std.json as json;

        export fun held(text: String, times: Int): Int {
            var total = 0;
            var index = 0;
            while (index < times) {
                total += json.parse(text).length;
                index += 1;
            }
            return total;
        }

        export fun names(text: String): Int {
            const value = json.parse(text);
            return value.keys().length * 1000000 + value.length;
        }
        """;

    internal const string JsonHeldMain = """
        #include <stdlib.h>
        static void held(const char *text, size_t length, int64_t times) {
            int64_t value = 0;
            if (report(held_held(rt, text, length, times, &value), 1)) print_i64(value);
        }
        static void names(const char *text, size_t length) {
            int64_t value = 0;
            if (report(held_names(rt, text, length, &value), 1)) print_i64(value);
        }
        int main(void) {
            if (held_runtime_create(&rt) != HELD_OK)
                return 1;
            /* A string of 30 MiB with its quotes: 8 parses hold 240 MiB, a 9th would pass 256. */
            size_t big = 30u * 1024u * 1024u;
            char *text = (char *)malloc(big);
            if (text == NULL)
                return 1;
            memset(text, 'a', big);
            text[0] = text[big - 1] = '"';
            held(text, big, 8);
            held(text, big, 9);
            free(text);
            /* An array of a million values (999,999 zeros): four parses hold four million, a fifth would pass. */
            size_t count = 999999, length = 2 * count + 1;
            char *array = (char *)malloc(length + 2);
            if (array == NULL)
                return 1;
            array[0] = '[';
            for (size_t index = 0; index < count; index++) {
                array[1 + 2 * index] = '0';
                array[2 + 2 * index] = index + 1 < count ? ',' : ']';
            }
            held(array, length, 4);
            held(array, length, 5);
            /* One parse's own bounds: a million zeros (a million and one values), 32 MiB, 256 levels. */
            array[2 * count] = ',';
            array[2 * count + 1] = '0';
            array[2 * count + 2] = ']';
            held(array, length + 2, 1);
            free(array);
            size_t over = 32u * 1024u * 1024u + 1u;
            text = (char *)malloc(over);
            if (text == NULL)
                return 1;
            memset(text, 'a', over);
            text[0] = text[over - 1] = '"';
            held(text, over, 1);
            free(text);
            char nested[514];
            for (int index = 0; index < 257; index++) {
                nested[index] = '[';
                nested[257 + index] = ']';
            }
            held(nested + 1, 512, 1);
            held(nested, 514, 1);
            const char *repeated = "{\"a\":1,\"b\":2,\"a\":3,\"\":4,\"c\":5,\"\":6,\"d\":7,\"e\":8,\"f\":9,\"b\":10,\"g\":11}";
            names(repeated, strlen(repeated));
            /* Half a million distinct names less one, then each again: a million values with the object. */
            size_t members = 499999;
            char *object = (char *)malloc(members * 2 * 16 + 2);
            if (object == NULL)
                return 1;
            size_t at = 0;
            object[at++] = '{';
            for (size_t round = 0; round < 2; round++)
                for (size_t index = 0; index < members; index++)
                    at += (size_t)sprintf(object + at, "%s\"k%lu\":0", round + index > 0 ? "," : "", (unsigned long)index);
            object[at++] = '}';
            names(object, at);
            free(object);
            held_runtime_destroy(rt);
            return 0;
        }
        """;

    internal const string JsonHeldExpected = """
        ok 251658224
        status 2 FLET3303|The JSON read in one call holds more than 268435456 bytes.
        ok 3999996
        status 2 FLET3303|Not JSON: more than 4000000 values read in one call at 0.
        status 2 FLET3303|Not JSON: more than a million values at 1999999.
        status 2 FLET3303|The JSON text is longer than 33554432 bytes.
        ok 1
        status 2 FLET3303|Not JSON: nested deeper than 256 levels at 256.
        ok 8000008
        ok 499999499999
        """;

    /// <summary>
    /// json.tryParse, natively and on the virtual machine: null where parse fails with FLET3303 (not JSON, an empty
    /// text, text after the value, nested past 256 levels), the document otherwise. A refusal leaves nothing behind:
    /// the call reads on, and parse given the same text still fails.
    /// </summary>
    [Fact]
    public void JsonTryParseAnswersNullWhereParseFails()
    {
        StringWriter output = new();
        FletHost jsonHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCompilationResult onVm = FletCompilation.Create(JsonTryParseSource + JsonTryParseVmMain).Compile(jsonHost);
        Assert.True(onVm.IsSuccess, string.Join("\n", onVm.Diagnostics));
        FletExecutionResult run = new FletVirtualMachine(onVm.Module!, jsonHost).Execute();
        Assert.False(run.IsSuccess);
        Assert.Equal("FLET3303", run.Error!.Code);
        Assert.Equal("3\n-1\n-1\n-1\n-1\n-1\n1\n0\n2\n", output.ToString().ReplaceLineEndings("\n"));

        FletCLibraryResult library = FletCLibrary.CompileSource(JsonTryParseSource, "<memory>", "tries", jsonHost,
            out FletCompilationResult compilation, "tries.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("froglet_json_try_parse(", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        Assert.Equal("""
            ok 3
            ok -1
            ok -1
            ok -1
            ok -1
            ok -1
            ok 1
            ok 0
            ok 2
            status 2 FLET3303
            """.ReplaceLineEndings("\n"),
            BuildAndRun(compiler, library, CPrelude("tries") + JsonTryParseCMain).ReplaceLineEndings("\n"));
    }

    internal const string JsonTryParseSource = """
        include std.json as json;

        export fun tries(text: String): Int {
            const value = json.tryParse(text);
            if (value == null) { return -1; }
            const read: Json = value;
            return read.length;
        }

        export fun after(text: String): Int {
            if (json.tryParse("[1,") != null) { return -2; }
            return json.parse(text).length;
        }

        export fun deep(levels: Int): Int {
            var text = "0";
            var index = 0;
            while (index < levels) {
                text = "[" + text + "]";
                index += 1;
            }
            return tries(text);
        }

        """;

    private const string JsonTryParseVmMain = """
        for (text in ["[1,2,3]", "", "not json", "[1 2]", "{\"a\": 1} x"]) { print(tries(text)); }
        print(deep(257));
        print(deep(1));
        print(tries("null"));
        print(after("[1,2]"));
        print(after("[1,"));
        """;

    private const string JsonTryParseCMain = """
        static void tries(const char *text) {
            int64_t value = 0;
            if (report(tries_tries(rt, text, strlen(text), &value), 0)) print_i64(value);
        }
        static void after(const char *text) {
            int64_t value = 0;
            if (report(tries_after(rt, text, strlen(text), &value), 0)) print_i64(value);
        }
        int main(void) {
            if (tries_runtime_create(&rt) != TRIES_OK)
                return 1;
            tries("[1,2,3]");
            tries("");
            tries("not json");
            tries("[1 2]");
            tries("{\"a\": 1} x");
            int64_t value = 0;
            if (report(tries_deep(rt, 257, &value), 0)) print_i64(value);
            if (report(tries_deep(rt, 1, &value), 0)) print_i64(value);
            tries("null");
            after("[1,2]");
            after("[1,");
            tries_runtime_destroy(rt);
            return 0;
        }
        """;

    /// <summary>
    /// What a page script's library takes from its host stays within bounds: a refusal's reason longer than the
    /// library's buffer is cut to 255 bytes, and a listener index it never handed (0, negative, past its table, the
    /// extremes) is refused as misuse, for a dispatch, a message or a forget, before any table is read.
    /// </summary>
    [Fact]
    public void APageScriptReadsWhatItsHostGivesWithinBounds()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(PageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        Assert.Equal(PageBoundsExpected.ReplaceLineEndings("\n"),
            BuildAndRun(compiler, library, CPrelude("page") + PageBoundsMain).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A page script's listeners (FROGLET_DOM_MAX_LISTENERS, Docs/froglet/memory.md): each round adds a hundred
    /// listeners whose closures and the objects they capture hold each other, and removes them; the host forgets every
    /// index after the round (<c>_dom_forget</c>), as LilyFrame's does once nothing names it. The table's slots are
    /// taken again, the cells alive do not grow from one round to the next, and the runtime's destruction leaves none.
    /// A host that never forgets reaches the bound: FLET3306, not a crash, and destroy still frees everything.
    /// </summary>
    [Fact]
    public void APageScriptsListenersDoNotLeak()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.dom;

            class Panel { var clicks: Int = 0; var handlers: List<Any> = []; }

            export fun start(count: Int): Int {
                const button = document.getElementById("go");
                Int index = 0;
                while (index < count) {
                    Panel panel = Panel();
                    var listener = fun(e: Event) { panel.clicks += 1; };
                    panel.handlers.add(listener);
                    button.addEventListener("click", listener);
                    button.removeEventListener("click", listener);
                    index += 1;
                }
                return index;
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string output = BuildAndRun(compiler, library, CPrelude("page") + """
            #include <stdint.h>
            static int64_t handed[200];
            static int handed_count = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op == 1) result->value = 1000; /* the document */
                if (call->op == 10) result->value = 7;
                if (call->op == 30 && handed_count < 200) handed[handed_count++] = call->other;
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK || page_dom_attach(rt, host, NULL) != PAGE_OK)
                    return 1;
                uint64_t after_first = 0, after_last = 0;
                for (int round = 0; round < 50; round++) {
                    int64_t added = 0;
                    handed_count = 0;
                    if (page_start(rt, 100, &added) != PAGE_OK) { printf("round %d failed %s\n", round, page_error_code(rt)); return 1; }
                    for (int index = 0; index < handed_count; index++)
                        page_dom_forget(rt, handed[index]);
                    if (round == 0) after_first = page_debug_live_cells();
                    after_last = page_debug_live_cells();
                }
                printf("steady %d\n", after_last <= after_first);
                /* A host that never forgets: the table fills, and the call fails at the bound. */
                int64_t added = 0;
                page_status status = PAGE_OK;
                for (int round = 0; round < 700 && status == PAGE_OK; round++)
                    status = page_start(rt, 100, &added);
                printf("bound %s\n", status == PAGE_OK ? "never" : page_error_code(rt));
                page_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)page_debug_live_cells());
                return 0;
            }
            """);
        Assert.Equal("steady 1\nbound FLET3306\nlive 0", output.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A library's world (Docs/froglet/memory.md): created with a quota and a pressure mark, read through
    /// <c>_memory_stats</c>, collected by the host when idle (<c>_collect</c>), and told of the pressure between calls.
    /// </summary>
    [Fact]
    public void ALibrarysWorldIsReadSetAndCollectedByItsHost()
    {
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            var kept: List<String> = [];
            export fun churn(count: Int): Int {
                Int index = 0;
                while (index < count) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                return count;
            }
            export fun hold(count: Int): Int {
                Int index = 0;
                while (index < count) { kept.add("held " + str(index)); index += 1; }
                return kept.length;
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "world", Host,
            out FletCompilationResult compilation, "world.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("world_memory_stats", library.Header);
        Assert.Contains("FrogletWorldConfig", library.Header);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string output = BuildAndRun(compiler, library, CPrelude("world") + """
            #include <stdint.h>
            static int pressured = 0;
            static void on_pressure(void *context, uint64_t bytes, uint64_t quota) {
                (void)context;
                pressured = bytes * 2 >= quota;
            }
            int main(void) {
                FrogletWorldConfig config;
                memset(&config, 0, sizeof config);
                config.size = sizeof config;
                config.quota_bytes = 2u * 1024u * 1024u;
                config.pressure_percent = 50u;
                config.gc_idle_only = 1u;
                config.trim_threshold_bytes = 4096u;
                if (world_runtime_create_with(&rt, &config) != WORLD_OK) return 1;
                world_memory_on_pressure(rt, on_pressure, NULL);
                int64_t answer = 0;
                world_churn(rt, 1000, &answer);
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                world_memory_stats(rt, &stats);
                printf("quota %llu collections %llu trims %llu\n", (unsigned long long)stats.quota_bytes,
                    (unsigned long long)stats.collections, (unsigned long long)stats.trims);
                uint64_t waiting = world_memory_collect(rt, 0);
                world_memory_stats(rt, &stats);
                /* The collection freed far more than the 4 KiB threshold: the safe point that ends memory_collect gives it
                 * back at once (the host calls it because the world is idle: no later call would). */
                printf("waiting %llu freed %d trims %llu\n", (unsigned long long)waiting, stats.cycle_cells_freed >= 2000,
                    (unsigned long long)stats.trims);
                world_hold(rt, 20000, &answer);
                printf("trim %d\n", world_memory_trim(rt, 0) != UINT64_MAX);
                printf("pressured %d events %d\n", pressured, 1);
                stats.size = 16; /* an older host: only the first fields */
                world_memory_stats(rt, &stats);
                printf("old size %u\n", stats.size);
                printf("bad runtime %d\n", world_memory_stats(NULL, &stats));
                world_runtime_destroy(rt);
                printf("live %llu\n", (unsigned long long)world_debug_live_cells());
                return 0;
            }
            """);
        Assert.Equal("quota 2097152 collections 0 trims 0\nwaiting 0 freed 1 trims 1\ntrim 1\npressured 1 events 1\nold size 16\nbad runtime 3\nlive 0",
            output.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// The memory exports take what a host hands them and trust none of it (CONSIGNES §5, class A: the C ABI): a NULL or
    /// foreign runtime, a NULL struct, a size too small to hold anything, and settings at their extremes — a one-byte
    /// quota, every allocation failing, caps at UINT64_MAX — end in a status, never in a crash; AddressSanitizer and
    /// UBSan watch every call.
    /// </summary>
    [Fact]
    public void ALibrarysMemoryExportsRefuseWhatTheyAreNotGiven()
    {
        const string source = """
            var names: List<String> = ["a", "b"];
            export fun count(extra: Int): Int { names.add("n" + str(extra)); return names.length; }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "hostile", Host,
            out FletCompilationResult compilation, "hostile.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string output = BuildAndRun(compiler, library, CPrelude("hostile") + """
            #include <stdint.h>
            static void ignore(void *context, uint64_t bytes, uint64_t quota) { (void)context; (void)bytes; (void)quota; }
            static void attempt(const char *label, FrogletWorldConfig *config) {
                hostile_runtime *runtime = NULL;
                hostile_status status = hostile_runtime_create_with(&runtime, config);
                int64_t answer = 0;
                hostile_status call = status == HOSTILE_OK ? hostile_count(runtime, 1, &answer) : status;
                printf("%s: create %d call %d code %s\n", label, (int)status, (int)call,
                    runtime != NULL ? hostile_error_code(runtime) : "-");
                hostile_runtime_destroy(runtime);
                printf("%s: live %llu\n", label, (unsigned long long)hostile_debug_live_cells());
            }
            int main(void) {
                FrogletMemoryStats stats;
                memset(&stats, 0, sizeof stats);
                stats.size = sizeof stats;
                printf("stats NULL runtime %d\n", (int)hostile_memory_stats(NULL, &stats));
                printf("configure NULL runtime %d\n", (int)hostile_memory_configure(NULL, NULL));
                printf("collect NULL runtime %d\n", hostile_memory_collect(NULL, 0) == UINT64_MAX);
                printf("pressure NULL runtime %d\n", (int)hostile_memory_on_pressure(NULL, ignore, NULL));
                printf("trim NULL runtime %d\n", hostile_memory_trim(NULL, 0) == UINT64_MAX);
                printf("create NULL out %d\n", (int)hostile_runtime_create_with(NULL, NULL));
                if (hostile_runtime_create(&rt) != HOSTILE_OK) return 1;
                printf("stats NULL %d\n", (int)hostile_memory_stats(rt, NULL));
                stats.size = 4;
                printf("stats size 4 %d\n", (int)hostile_memory_stats(rt, &stats));
                stats.size = 0xFFFFFFFFu;
                int largest = (int)hostile_memory_stats(rt, &stats); /* before reading stats.size: C leaves argument order open */
                printf("stats size max %d size %d\n", largest, stats.size == sizeof stats);
                printf("configure NULL %d\n", (int)hostile_memory_configure(rt, NULL));
                FrogletWorldConfig tiny;
                memset(&tiny, 0, sizeof tiny);
                tiny.size = 1; /* too small to hold any field: nothing changes */
                tiny.quota_bytes = 1;
                printf("configure size 1 %d\n", (int)hostile_memory_configure(rt, &tiny));
                int64_t answer = 0;
                printf("still runs %d\n", (int)hostile_count(rt, 3, &answer));
                hostile_runtime_destroy(rt);
                rt = NULL;
                FrogletWorldConfig config;
                memset(&config, 0, sizeof config);
                config.size = sizeof config;
                config.quota_bytes = 1;
                attempt("one byte", &config);
                memset(&config, 0, sizeof config);
                config.size = sizeof config;
                config.fail_one_in = 1;
                attempt("every allocation fails", &config);
                memset(&config, 0, sizeof config);
                config.size = sizeof config;
                config.gc_threshold = UINT64_MAX;
                config.pool_capacity = UINT64_MAX;
                config.pressure_percent = 4000000000u;
                config.slowdown_percent = 0;
                config.gc_budget_ns = UINT64_MAX;
                attempt("extremes", &config);
                config.size = 0;
                attempt("size 0", &config);
                return 0;
            }
            """);
        Assert.Equal("""
            stats NULL runtime 3
            configure NULL runtime 3
            collect NULL runtime 1
            pressure NULL runtime 3
            trim NULL runtime 1
            create NULL out 3
            stats NULL 3
            stats size 4 3
            stats size max 0 size 1
            configure NULL 3
            configure size 1 0
            still runs 0
            one byte: create 2 call 2 code FLET9030
            one byte: live 0
            every allocation fails: create 2 call 2 code FLET9030
            every allocation fails: live 0
            extremes: create 0 call 0 code 
            extremes: live 0
            size 0: create 0 call 0 code 
            size 0: live 0
            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    internal const string PageBoundsMain = """
        #include <stdint.h>
        static int64_t listener = 0;
        static int refusing = 0;
        static char reason[1000];
        static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
            (void)context;
            memset(result, 0, sizeof *result);
            switch (call->op) {
                case 1: result->value = 1000; break;
                case 10: result->value = 7; break;
                case 30: listener = call->other; break;
                case 41:
                    if (refusing) {
                        result->status = 1;
                        result->text = reason;
                        result->text_length = sizeof reason;
                    }
                    break;
                default: break;
            }
        }
        int main(void) {
            memset(reason, 'x', sizeof reason);
            if (page_runtime_create(&rt) != PAGE_OK || page_dom_attach(rt, host, NULL) != PAGE_OK)
                return 1;
            line("start");
            if (report(page_start(rt), 1)) printf("listener %lld\n", (long long)listener);
            refusing = 1;
            line("a long refusal");
            if (report(page_start(rt), 0)) printf("taken\n");
            printf("its reason: %zu bytes\n", strlen(page_error_message(rt)));
            int64_t wrong[] = { 0, -1, 2, 1000, INT64_MAX, INT64_MIN };
            for (size_t index = 0; index < sizeof wrong / sizeof wrong[0]; index++) {
                printf("listener %lld: ", (long long)wrong[index]);
                report(page_dom_dispatch(rt, wrong[index], 55), 0);
                printf("  message: ");
                report(page_dom_message(rt, wrong[index], "c", 1, "p", 1), 0);
                printf("  forget: ");
                report(page_dom_forget(rt, wrong[index]), 0);
            }
            page_runtime_destroy(rt);
            return 0;
        }
        """;

    internal const string PageBoundsExpected = """
        start: ok listener 1
        a long refusal: status 2 FLET3305
        its reason: 255 bytes
        listener 0: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        listener -1: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        listener 2: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        listener 1000: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        listener 9223372036854775807: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        listener -9223372036854775808: status 3 FLETC1517
          message: status 3 FLETC1517
          forget: status 3 FLETC1517
        """;

    /// <summary>
    /// A logic that includes std.dom is a page script: its library exports <c>_dom_attach</c>, <c>_dom_dispatch</c> and
    /// <c>_dom_message</c> beside a <c>start</c> that returns nothing, and asks its host for every page call, the
    /// receiver's handle in <c>node</c>, Strings in <c>text</c>, a listener's number in <c>other</c>, a Bool in
    /// <c>number</c>; the host's answers come back as the members' values, and a listener it was handed runs when it
    /// dispatches an event to it. Compiled under ASan and UBSan, as the other libraries are.
    /// </summary>
    [Fact]
    public void APageScriptAsksItsHostForEveryPageCallAndRunsTheListenersItIsHanded()
    {
        // (The host frog build --lib compiles with: std.dom and std.json beside std.)
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(PageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        foreach (string symbol in (string[])["page_dom_attach", "page_dom_dispatch", "page_dom_message", "page_start"])
            Assert.Contains(symbol, library.ExportedSymbols);
        Assert.Contains("#define PAGE_ABI_VERSION 2", library.Header);
        Assert.Contains("FrogletDomHostFn", library.Header);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int64_t listener = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                printf("op %u node %lld", (unsigned)call->op, (long long)call->node);
                if (call->text != NULL)
                    printf(" text '%.*s'", (int)call->text_length, call->text);
                if (call->op == 30 || call->op == 102)
                    printf(" other %lld number %lld", (long long)call->other, (long long)call->number);
                printf("\n");
                switch (call->op) {
                    case 1: result->value = 1000; break;     /* document */
                    case 10: result->value = 7; break;       /* getElementById("go") */
                    case 70: result->value = 3; break;       /* childElementCount */
                    case 30: listener = call->other; break;  /* addEventListener */
                    case 120: result->has_text = 1; result->text = "click"; result->text_length = 5; break;
                    case 122: result->value = 7; break;      /* currentTarget */
                    case 102: result->value = 1; break;      /* classList.toggle */
                    default: break;
                }
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                line("attach");
                if (report(page_dom_attach(rt, host, NULL), 1)) printf("done\n");
                line("start");
                if (report(page_start(rt), 1)) printf("done\n");
                line("dispatch");
                if (report(page_dom_dispatch(rt, listener, 55), 1)) printf("done\n");
                line("unknown listener");
                report(page_dom_dispatch(rt, listener + 1, 55), 0);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        // (Checked by hand with MinGW's gcc, without the sanitizers it has not got: the same lines.)
        Assert.Equal("""
            attach: ok done
            start: op 1 node 0
            op 10 node 1000 text 'go'
            op 70 node 7
            op 41 node 7 text 'ready 3'
            op 30 node 7 text 'click' other 1 number -1
            ok done
            dispatch: op 120 node 55
            op 150 node 0 text 'clicked click'
            op 122 node 55
            op 102 node 7 text 'on' other 0 number 1
            ok done
            unknown listener: status 3 FLETC1517
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// Natively, an if among a component's children follows its state as on the virtual machine and the web: the
    /// library calls std.ui's fx_q (an effect that keeps the hole's place in the list the component receives), not
    /// fx_kON (the value read once), and builds under the C compiler's checks. The page's DOM is its host's
    /// (LilyFrame's): no host in these tests clones templates, so the clicks themselves are not run here.
    /// </summary>
    [Fact]
    public void AnIfAmongAComponentsChildrenFollowsItsStateNatively()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.dom;
            include std.ui;
            store { open: Bool = false }
            fun Box(children: List<Node>): Node { return <div id="box">{children}</div>; }
            fun Direct(): Node { return <div id="direct">{if (open()) <p id="direct-on">on</p>}</div>; }
            fun Wrapped(): Node { return <Box><span id="static">static</span>{if (open()) <p id="wrapped-on">on</p>}{if (!open()) <p id="wrapped-off">off</p>}</Box>; }
            export fun start() { document.body.append(<div><button id="toggle" onClick={fun(e: Event) { setOpen(!open()); }}>toggle</button><Direct/><Wrapped/></div>); }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, Path.Combine(Path.GetTempPath(), "page.fletx"), "page",
            pageHost, out FletCompilationResult compilation, "page.fletx");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("page_start", library.ExportedSymbols);
        // Every std.ui function is in the library: what tells is the calls, one per if among Wrapped's children.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(library.Source!, @"\bflet_fx_q_\d+\((?!FrogletValue )"));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                printf("created\n");
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("created", BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A store's accessors keep their fields' declared types natively, and toFixed on a Float or an Int field is a
    /// String: Kassina's settings view (`out.set("left", st.keyHelpX().toFixed(4) + "px")` into a
    /// Map&lt;String, String&gt;) was refused with FLETC1512, storing an 'Any'. Each field type is read into a typed
    /// local, passed to a typed parameter, stored in a typed Map or List, and has a method called on it. (A nullable
    /// field is left out: a store's accessors are exported, and a nullable crosses no C ABI yet, FLETC1515.)
    /// </summary>
    [Fact]
    public void AStoresFieldsKeepTheirTypesInTypedPlacesNatively()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.dom;
            include std.ui;
            record Spot { x: Float, y: Float }
            store {
                x: Float = 0.25
                n: Int = 3
                lit: Bool = true
                name: String = "kassina"
                words: List<String> = ["a", "b"]
                sizes: Map<String, Int> = {}
                spot: Spot = Spot(x: 1.5, y: 2.5)
            }
            fun px(value: Float): String { return value.toFixed(2) + "px"; }
            fun count(value: Int): Int { return value + 1; }
            fun flag(value: Bool): String {
                if (value) { return "on"; }
                return "off";
            }
            fun upper(value: String): String { return value.toUpper(); }
            fun box(): Map<String, String> {
                var out: Map<String, String> = {};
                out.set("left", x().toFixed(4) + "px");
                out["top"] = n().toFixed(1);
                out.set("width", px(x()));
                Float f = x();
                Int i = count(n());
                Bool b = lit();
                String s = name();
                List<String> w = words();
                Map<String, Int> m = sizes();
                Spot p = spot();
                out.set("f", f.toFixed(1));
                out.set("i", str(i));
                out.set("b", flag(b));
                out.set("s", upper(s) + name().substring(0, 2));
                out.set("w", w[0] + words()[1] + str(words().length));
                out.set("m", str(m.length + sizes().length));
                out.set("p", p.x.toFixed(1) + spot().y.toFixed(1));
                List<String> parts = [x().toFixed(0), name(), words()[0]];
                out.set("parts", parts[0] + parts[1] + parts[2]);
                return out;
            }
            export fun start() {
                setX(x() + 1.0);
                touchWords();
                document.body.append(<div style={box()}>store</div>);
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, Path.Combine(Path.GetTempPath(), "page.fletx"), "page",
            pageHost, out FletCompilationResult compilation, "page.fletx");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("page_start", library.ExportedSymbols);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                printf("created\n");
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("created", BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A component given a record made only of scalars (Kassina's Lines view, Station(g: Geom)): the record arrives
    /// by value (<c>flet_record_N_value p0</c>) and the component's body captures it, so its cell is filled from the
    /// struct's members. It was filled from the local of the same slot, never written for a by-value parameter: the
    /// cell held null and the first field read failed with FLET2005 "Expected record 'P'", leaving the view empty.
    /// </summary>
    [Fact]
    public void AComponentsCapturedScalarRecordParameterIsBoxedIntoItsCellNatively()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        const string source = """
            include std.dom;
            include std.ui;
            record P { w: Float, fold: Bool }
            fun F(g: P): Node { return <div>w = {g.w.toFixed(1)}</div>; }
            export fun start() { document.body.append(<div><F g={P(w: 1.0, fold: false)}/></div>); }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, Path.Combine(Path.GetTempPath(), "geom.fletx"), "geom",
            pageHost, out FletCompilationResult compilation, "geom.fletx");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        string component = FunctionDefinition(library.Source!, "static FrogletValue flet_F_");
        Assert.Matches(@"\(flet_record_\d+_value p0, FrogletStatus \*status\)", component);
        Assert.Contains("froglet_record_new_bare(&flet_record_", component);
        Assert.Contains("->f0 = p0.f0;", component);
        Assert.Contains("->f1 = p0.f1;", component);
        Assert.DoesNotContain("froglet_cell_assign(c0, v0)", component);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("geom") + """
            int main(void) {
                if (geom_runtime_create(&rt) != GEOM_OK)
                    return 1;
                printf("created\n");
                geom_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("created", BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>The definition (not the forward declaration) of the function whose signature starts with
    /// <paramref name="start"/>, up to its closing brace at the start of a line.</summary>
    private static string FunctionDefinition(string source, string start)
    {
        int at = -1;
        for (int from = 0; (from = source.IndexOf(start, from, StringComparison.Ordinal)) >= 0; from++)
        {
            int lineEnd = source.IndexOf('\n', from);
            if (lineEnd >= 0 && !source.AsSpan(from, lineEnd - from).TrimEnd().EndsWith(";"))
            {
                at = from;
                break;
            }
        }
        Assert.True(at >= 0, $"No definition starting with '{start}' in the emitted C.");
        int end = source.IndexOf("\n}", at, StringComparison.Ordinal);
        return source[at..(end < 0 ? source.Length : end)];
    }

    private const string TracePageSource = """
        include std.trace as trace;

        export fun start() {
            trace.mark("start");
            trace.mark("loaded", "42 rows");
            trace.measure("outer", fun() {
                trace.mark("inside");
                trace.measure("inner", fun() { trace.mark("deepest"); });
            });
        }

        export fun early(skip: Bool) {
            trace.measure("early", fun() {
                if (skip) { return; }
                trace.mark("worked");
            });
            trace.mark("after");
        }

        export fun fails(index: Int): Int {
            var found = 0;
            trace.measure("fails", fun() {
                var items: List<Int> = [1, 2];
                found = items[index];
            });
            return found;
        }

        export fun caught() {
            try {
                trace.measure("throws", fun() { throw Error("Boom", "it threw"); });
            }
            catch (error) {
                trace.mark("caught", error.message);
            }
        }

        export fun deep(levels: Int) {
            if (levels > 0) {
                trace.measure("level", fun() { deep(levels - 1); });
            }
        }

        export fun ask(reason: String): Bool {
            return trace.report(reason);
        }
        """;

    /// <summary>
    /// std.trace natively: trace.mark is the page host's operation 180 (the name in <c>text</c>, the detail in
    /// <c>text2</c>), a measure's begin 181 and its end 182, trace.report 183 (its answer the host's <c>value</c>). The
    /// end is sent on every way out of the measured block — its end, an early return, a failure that stops the call, an
    /// error caught around it — and in order. Without a host nothing is sent and report answers false; a host that
    /// refuses the operations (one older than the black box) fails nothing; of nested measures only the 64 innermost
    /// reach the host, each end matching its begin. Compiled under ASan and UBSan, as the other libraries are.
    /// </summary>
    [Fact]
    public void APageScriptTracesThroughItsHostAndEndsEveryMeasure()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(TracePageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("page_dom_attach", library.ExportedSymbols);
        Assert.Contains("froglet_trace_send(180u", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int refusing = 0;
            static int64_t answer = 1;
            static int depth = 0;
            static int deepest = 0;
            static int quiet = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op == 181 && !refusing && ++depth > deepest) deepest = depth;
                if (call->op == 182 && !refusing) depth--;
                if (quiet)
                    return;
                printf("[%u", (unsigned)call->op);
                if (call->text != NULL)
                    printf(" '%.*s'", (int)call->text_length, call->text);
                if (call->text2 != NULL)
                    printf(" '%.*s'", (int)call->text2_length, call->text2);
                printf("]");
                if (refusing)
                    result->status = 1;
                if (call->op == 183)
                    result->value = answer;
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                line("no host");
                if (report(page_start(rt), 1)) {
                    bool asked = true;
                    if (report(page_ask(rt, "why", 3, &asked), 1)) print_bool(asked);
                }
                if (!report(page_dom_attach(rt, host, NULL), 1)) return 1;
                printf("\n");
                line("start");
                if (report(page_start(rt), 1)) printf("\n");
                line("early return");
                if (report(page_early(rt, true), 1)) printf("\n");
                line("no early return");
                if (report(page_early(rt, false), 1)) printf("\n");
                line("failure");
                int64_t found = 0;
                report(page_fails(rt, 5, &found), 0);
                line("no failure");
                if (report(page_fails(rt, 1, &found), 1)) printf("%lld\n", (long long)found);
                line("caught");
                if (report(page_caught(rt), 1)) printf("\n");
                line("report");
                bool written = false;
                if (report(page_ask(rt, "slow click", 10, &written), 1)) print_bool(written);
                answer = 0;
                line("report refused");
                if (report(page_ask(rt, "again", 5, &written), 1)) print_bool(written);
                refusing = 1;
                answer = 1;
                line("refusing host");
                if (report(page_start(rt), 1)) printf("\n");
                line("refusing report");
                if (report(page_ask(rt, "no", 2, &written), 1)) print_bool(written);
                refusing = 0;
                quiet = 1;
                line("100 levels");
                if (report(page_deep(rt, 100), 1)) printf("deepest %d, open %d\n", deepest, depth);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            no host: ok ok false
            ok 
            start: [180 'start'][180 'loaded' '42 rows'][181 'outer'][180 'inside'][181 'inner'][180 'deepest'][182][182]ok 
            early return: [181 'early'][182][180 'after']ok 
            no early return: [181 'early'][180 'worked'][182][180 'after']ok 
            failure: [181 'fails'][182]status 2 FLET2501
            no failure: [181 'fails'][182]ok 2
            caught: [181 'throws'][182][180 'caught' 'it threw']ok 
            report: [183 'slow click']ok true
            report refused: [183 'again']ok false
            refusing host: [180 'start'][180 'loaded' '42 rows'][181 'outer'][180 'inside'][181 'inner'][180 'deepest']ok 
            refusing report: [183 'no']ok false
            100 levels: ok deepest 64, open 0
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    private const string TimersPageSource = """
        include std.dom;

        var clicks = 0;

        export fun start() {
            const button = document.getElementById("go");
            button.addEventListener("click", fun(e: Event) {
                clicks = clicks + 1;
                const label = "tick " + str(clicks);
                setTimeout(fun() { console.log(label); }, 10);
            });
        }
        """;

    /// <summary>
    /// A page script that sets a timer at every click (a closure over the click's own text, as scalpel v3 sets one at
    /// every pane move): the host lets each timer's index go once it ran (<c>_dom_forget</c>), and the library holds no
    /// more cells after a thousand clicks than after ten, hands the same slot again for the next timer, and refuses a
    /// listener let go (dispatched or forgotten again) as one it never handed. Before, every function given was kept
    /// until the runtime ended (and the 65,537th refused).
    /// </summary>
    [Fact]
    public void APageScriptLetsGoTheTimersItsHostForgets()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(TimersPageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("page_dom_forget", library.ExportedSymbols);
        Assert.Contains("page_dom_forget(page_runtime *runtime, int64_t listener);", library.Header);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int64_t listener = 0, timer = 0, timers = 0, logged = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                switch (call->op) {
                    case 1: result->value = 1000; break;                         /* document */
                    case 10: result->value = 7; break;                           /* getElementById("go") */
                    case 30: listener = call->other; break;                      /* addEventListener */
                    case 2: timer = call->other; result->value = ++timers; break; /* setTimeout */
                    case 150: logged++; break;                                   /* console.log */
                    default: break;
                }
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                if (page_dom_attach(rt, host, NULL) != PAGE_OK || page_start(rt) != PAGE_OK)
                    return 2;
                uint64_t at10 = 0;
                int64_t highest = 0;
                for (int click = 1; click <= 1000; click++) {
                    if (page_dom_dispatch(rt, listener, 55) != PAGE_OK || page_dom_dispatch(rt, timer, 0) != PAGE_OK)
                        return 3;
                    if (page_dom_forget(rt, timer) != PAGE_OK)
                        return 4;
                    if (timer > highest)
                        highest = timer;
                    if (click == 10)
                        at10 = page_debug_live_cells();
                }
                printf("timers %lld logged %lld, the highest index %lld\n", (long long)timers, (long long)logged,
                    (long long)highest);
                printf("cells after 10 clicks %s after 1000\n", at10 == page_debug_live_cells() ? "as many as" : "not as many as");
                line("a timer forgotten, dispatched");
                report(page_dom_dispatch(rt, timer, 0), 0);
                line("forgotten again");
                report(page_dom_forget(rt, timer), 0);
                line("the click listener forgotten");
                if (report(page_dom_forget(rt, listener), 0)) printf("done\n");
                line("and dispatched");
                report(page_dom_dispatch(rt, listener, 55), 0);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        // (Checked by hand with MinGW's gcc, without the sanitizers it has not got: the same lines.)
        Assert.Equal("""
            timers 1000 logged 1000, the highest index 2
            cells after 10 clicks as many as after 1000
            a timer forgotten, dispatched: status 3 FLETC1517
            forgotten again: status 3 FLETC1517
            the click listener forgotten: ok done
            and dispatched: status 3 FLETC1517
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A callback the host refuses (here every setTimeout, as a host at its bound of timers does) is let go at once:
    /// the host never holds it, so no <c>_dom_forget</c> would ever free it. The library holds no more cells after a
    /// thousand refused timers than after ten, the refused one's index is refused as one it never handed, and the next
    /// timer the host takes gets the same slot. Before, each refused closure stayed in the table until the runtime
    /// ended, and the 65,537th addEventListener or setTimeout was refused for good (FLET3306).
    /// </summary>
    [Fact]
    public void APageScriptLetsGoTheCallbacksItsHostRefuses()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(TimersPageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int64_t listener = 0, timer = 0, timers = 0;
            static int refusing = 1;
            static char reason[] = "More than 4096 timers at once.";
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                switch (call->op) {
                    case 1: result->value = 1000; break;                         /* document */
                    case 10: result->value = 7; break;                           /* getElementById("go") */
                    case 30: listener = call->other; break;                      /* addEventListener */
                    case 2:                                                      /* setTimeout */
                        if (refusing) {
                            result->status = 3;
                            result->text = reason;
                            result->text_length = strlen(reason);
                        } else {
                            timer = call->other;
                            result->value = ++timers;
                        }
                        break;
                    default: break;
                }
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                if (page_dom_attach(rt, host, NULL) != PAGE_OK || page_start(rt) != PAGE_OK)
                    return 2;
                uint64_t at10 = 0;
                int refused = 0;
                for (int click = 1; click <= 1000; click++) {
                    if (page_dom_dispatch(rt, listener, 55) != PAGE_OK)
                        refused++;
                    if (click == 10)
                        at10 = page_debug_live_cells();
                }
                printf("clicks whose timer was refused: %d of 1000\n", refused);
                printf("cells after 10 %s after 1000\n", at10 == page_debug_live_cells() ? "as many as" : "not as many as");
                line("the index a refused timer had, dispatched");
                report(page_dom_dispatch(rt, 2, 0), 0);
                refusing = 0;
                line("a timer taken");
                if (report(page_dom_dispatch(rt, listener, 55), 0))
                    printf("index %lld\n", (long long)timer);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            clicks whose timer was refused: 1000 of 1000
            cells after 10 as many as after 1000
            the index a refused timer had, dispatched: status 3 FLETC1517
            a timer taken: ok index 2
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    private const string SharedListenerPageSource = """
        include std.dom;

        export fun start() {
            const clicked = fun(e: Event) { console.log("clicked " + e.type); };
            document.getElementById("a").addEventListener("click", clicked);
            document.getElementById("b").addEventListener("click", clicked);
        }
        """;

    /// <summary>
    /// Only what the refused call itself added is let go: a listener the host already holds (on another element),
    /// given again and refused, stays in the table, and the host's dispatch still reaches it.
    /// </summary>
    [Fact]
    public void APageScriptKeepsTheListenerItsHostHoldsWhenAnotherAddIsRefused()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(SharedListenerPageSource, "<memory>", "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int64_t listener = 0, adds = 0, logged = 0;
            static char reason[] = "More than 262144 listeners at once.";
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                switch (call->op) {
                    case 1: result->value = 1000; break;                       /* document */
                    case 10: result->value = 7; break;                         /* getElementById */
                    case 30:                                                   /* addEventListener: the second refused */
                        if (++adds == 2) {
                            result->status = 3;
                            result->text = reason;
                            result->text_length = strlen(reason);
                        } else {
                            listener = call->other;
                        }
                        break;
                    case 150: logged++; break;                                 /* console.log */
                    default: break;
                }
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK || page_dom_attach(rt, host, NULL) != PAGE_OK)
                    return 1;
                line("start, the second add refused");
                report(page_start(rt), 0);
                line("the listener the first add gave, dispatched");
                if (report(page_dom_dispatch(rt, listener, 55), 0))
                    printf("logged %lld\n", (long long)logged);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            start, the second add refused: status 2 FLET3306
            the listener the first add gave, dispatched: ok logged 1
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root (Froglet.sln) was not found above the test binaries.");
    }

    private static (BytecodeModule Module, SyntaxTree Tree) Compile(string source)
    {
        FletCompilation compilation = FletCompilation.Create(source);
        FletCompilationResult result = compilation.Compile(Host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        return (result.Module!, compilation.SyntaxTree);
    }

    private static FletCLibraryResult TryBuild(string source, string name)
    {
        (BytecodeModule module, SyntaxTree tree) = Compile(source);
        return FletCLibrary.Compile(module, tree, name, Host, name + ".flet");
    }

    private static FletCLibraryResult Build(string source, string name)
    {
        FletCLibraryResult library = TryBuild(source, name);
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        return library;
    }

    private static string Prototype(FletCLibraryResult library, string function) =>
        Assert.Single(library.Functions, candidate => candidate.FrogletName == function).Prototype;

    private static FletValue I(long value) => FletValue.FromInteger(value);

    private static FletValue F(double value) => FletValue.FromFloat(value);

    private static string I64(FletValue value) => value.AsInteger().ToString(CultureInfo.InvariantCulture);

    private static string F64(double value) => BitConverter.DoubleToUInt64Bits(value).ToString("x16", CultureInfo.InvariantCulture);

    private static string Hex(string text) => Convert.ToHexString(Encoding.UTF8.GetBytes(text)).ToLowerInvariant();

    private static string Point(FletValue value)
    {
        IReadOnlyList<FletValue> fields = value.AsRecord().Fields;
        return $"{fields[0].AsInteger()} {F64(fields[1].AsFloat())}";
    }

    private static string ResultOk(FletValue value)
    {
        FletEnumValue result = value.AsEnum();
        return result.VariantName == "Ok"
            ? "ok " + I64(result.Payload[0])
            : "status 1 |" + result.Payload[0].AsString();
    }

    private static FletValue Record(BytecodeModule module, string name, params FletValue[] fields)
    {
        FletRecordDefinition definition = module.Records.Single(record => record.Name == name);
        return FletValue.FromRecord(definition, fields);
    }

    private static FletValue PointValue(BytecodeModule module, long x, double y) => Record(module, "Point", I(x), F(y));

    private static FletValue EnumValue(string enumeration, string variant) =>
        FletValue.FromEnumValue(new FletArrayEnumValue(enumeration, variant, []));

    private static int VariantIndex(BytecodeModule module, FletValue value)
    {
        FletEnumValue enumValue = value.AsEnum();
        return module.Enums.Single(definition => definition.Name == enumValue.EnumName).Variants.ToList()
            .FindIndex(variant => variant.Name == enumValue.VariantName);
    }

    /// <summary>A C string literal of the UTF-8 bytes, every byte as an octal escape.</summary>
    private static string CBytes(string text) =>
        "\"" + string.Concat(Encoding.UTF8.GetBytes(text).Select(value => "\\" + Convert.ToString(value, 8).PadLeft(3, '0'))) + "\"";

    private static byte[] RandomBytes(Random random)
    {
        byte[] bytes = new byte[random.Next(0, 24)];
        random.NextBytes(bytes);
        return bytes;
    }

    private static byte[] ValidUtf8(Random random)
    {
        StringBuilder builder = new();
        int count = random.Next(0, 12);
        for (int index = 0; index < count; index++)
        {
            int point = random.Next(4) switch
            {
                0 => random.Next(0, 0x80),
                1 => random.Next(0x80, 0x800),
                2 => random.Next(0x800, 0x10000),
                _ => random.Next(0x10000, 0x110000)
            };
            if (point is >= 0xD800 and <= 0xDFFF)
                point = 0xFFFD;
            builder.Append(char.ConvertFromUtf32(point));
        }
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    /// <summary>Half the time the valid bytes as they are; otherwise one byte changed, dropped or added.</summary>
    private static byte[] Mutate(Random random, byte[] bytes)
    {
        if (bytes.Length == 0 || random.Next(2) == 0)
            return bytes;
        List<byte> mutated = [.. bytes];
        int at = random.Next(mutated.Count);
        switch (random.Next(3))
        {
            case 0:
                mutated[at] = (byte)random.Next(256);
                break;
            case 1:
                mutated.RemoveAt(at);
                break;
            default:
                mutated.Insert(at, (byte)random.Next(0x80, 0x100));
                break;
        }
        return [.. mutated];
    }

    private static string? CCompiler() => CBackendTests.FindCCompiler();

    private static string? Find(string tool)
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (directory.Length > 0 && File.Exists(Path.Combine(directory, tool)))
                return Path.Combine(directory, tool);
        }
        return null;
    }

    private static void WriteLibrary(string work, FletCLibraryResult library)
    {
        File.WriteAllText(Path.Combine(work, library.HeaderFileName), library.Header);
        File.WriteAllText(Path.Combine(work, library.SourceFileName), library.Source);
        foreach ((string file, string text) in FletCLibraryResult.SupportFiles)
            File.WriteAllText(Path.Combine(work, file), text);
    }

    /// <summary>
    /// The library and a caller, compiled as C11 with every warning an error, ASan and UBSan (any UB report fatal),
    /// and the allocation counters; the caller's output, trimmed.
    /// </summary>
    private static string BuildAndRun(string compiler, FletCLibraryResult library, string main, string? cpp = null,
        (string Name, string Text)[]? files = null)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-library").FullName;
        try
        {
            WriteLibrary(work, library);
            foreach ((string name, string text) in files ?? [])
                File.WriteAllText(Path.Combine(work, name), text);
            string[] checks = ["-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, "-fsanitize=address,undefined",
                "-fno-sanitize-recover=undefined"), "-DFROGLET_TRACK_ALLOCATIONS"];
            if (cpp is null)
            {
                File.WriteAllText(Path.Combine(work, "main.c"), main);
                Run(compiler, ["-std=c11", .. checks, "-fvisibility=hidden", library.SourceFileName, "main.c", "-o", "caller", "-lm"],
                    work, 180);
            }
            else
            {
                // The library compiled as C, the caller as C++ against the same header, linked by the C++ driver.
                File.WriteAllText(Path.Combine(work, "main.cpp"), main);
                Run(compiler, ["-std=c11", .. checks, "-fvisibility=hidden", "-c", library.SourceFileName, "-o", "library.o"],
                    work, 180);
                // `= {0}` is C's zero initializer, which C++'s -Wextra reports field by field.
                Run(cpp, ["-std=c++17", .. checks, "-Wno-missing-field-initializers", "main.cpp", "library.o", "-o", "caller",
                    "-lm"], work, 180);
            }
            return Run(Path.Combine(work, "caller"), [], work, 60).Trim();
        }
        finally
        {
            Delete(work);
        }
    }

    private static string[] DefinedGlobals(string nm, string file, string work)
    {
        string[] arguments = OperatingSystem.IsMacOS() ? ["-g", "-U", "-j", file]
            : file.EndsWith(".so", StringComparison.Ordinal) ? ["-D", "--defined-only", "-g", file] : ["-g", "--defined-only", file];
        return Run(nm, arguments, work, 60)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ')[^1])
            .Select(symbol => OperatingSystem.IsMacOS() && symbol.StartsWith('_') ? symbol[1..] : symbol)
            .Where(symbol => !symbol.StartsWith("_init", StringComparison.Ordinal) && symbol is not ("_fini" or "_end" or "_edata" or "__bss_start"))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Runs a process to completion within <paramref name="seconds"/>, failing the test otherwise.</summary>
    private static string Run(string file, string[] arguments, string directory, int seconds,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // The callers print UTF-8; the console code page (850 on a French Windows) would garble it.
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
            info.ArgumentList.Add(argument);
        foreach ((string key, string value) in environment ?? new Dictionary<string, string>())
            info.Environment[key] = value;
        using Process process = Process.Start(info) ?? throw new InvalidOperationException($"'{file}' could not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(seconds)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"'{Path.GetFileName(file)}' did not finish within {seconds} s.");
        }
        Assert.True(process.ExitCode == 0,
            $"'{Path.GetFileName(file)} {string.Join(' ', arguments)}' failed ({process.ExitCode}):\n{error.Result}\n{output.Result}");
        // A C program's text-mode stdout ends its lines with \r\n on Windows. Only that is undone: the output may hold a
        // U+2028 or U+0085 that ReplaceLineEndings would turn into '\n'.
        return output.Result.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static void Delete(string work)
    {
        try
        {
            Directory.Delete(work, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary folder is not a test failure.
        }
    }
}
