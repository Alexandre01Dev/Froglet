using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Gpu.Runtime;

namespace Froglet.Gpu.Tests;

/// <summary>
/// Every rejection of the GPU subset, one by one: its code, its line, and its whole message. The source is
/// `use frog.gpu;`, a blank line, then the function: the annotation is line 3, `fun` line 4, the body from line 5.
/// </summary>
[Collection("gpu")]
public sealed class GpuRejectionTests
{
    private const string L = "xs: List<Float32>";

    private static string Kernel(string body, string parameters = L, string head = "@gpu", string signature = "fun k") =>
        $"{head}\n{signature}({parameters}) {{\n{body}\n}}\n";

    private static string InLoop(string statement, string parameters = L) =>
        Kernel($"    for (i in 0..xs.length) {{\n        {statement}\n    }}", parameters);

    public static TheoryData<string, string, string, int, string> Cases => new()
    {
        // ---- The function -----------------------------------------------------------------------------------------
        { "generic", Kernel("    for (i in 0..1) { }", signature: "fun k<T>"), "FLET1940", 4,
            "A @gpu function cannot be generic." },
        { "return type", "@gpu\nfun k(xs: List<Float32>): Int {\n    for (i in 0..1) { }\n}\n", "FLET1942", 4,
            "A @gpu function does not return a value (type 'Int'): it writes its results into its lists." },
        { "no parallel loop", Kernel("    var a = 1;"), "FLET1940", 4,
            "A @gpu function must contain a `for (i in a..b)` loop: it is the loop that runs in parallel." },
        { "statement before the loop", Kernel("    xs[0] = 1.0;\n    for (i in 0..1) { }"), "FLET1940", 5,
            "The body of a @gpu function is made of local declarations followed by a `for (i in a..b)` loop, the " +
            "parallel loop; this statement does not belong there." },
        { "statement after the loop", Kernel("    for (i in 0..1) { }\n    var after = 2;"), "FLET1940", 6,
            "Nothing follows the parallel loop of a @gpu function: every iteration is independent, and the end of " +
            "the computation is not ordered." },
        { "step on the parallel loop", Kernel("    for (i in 0..10 step 2) { }"), "FLET1940", 5,
            "The parallel loop has no `step`: every index of a..b is one iteration." },

        // ---- Parameters ---------------------------------------------------------------------------------------------
        { "ref parameter", Kernel("    for (i in 0..1) { }", "ref n: Int"), "FLET1941", 4,
            "A `ref` parameter does not exist on the GPU." },
        { "untyped parameter", Kernel("    for (i in 0..1) { }", "n"), "FLET1941", 4,
            "Parameter 'n' of a @gpu function must have an explicit type." },
        { "nullable parameter", Kernel("    for (i in 0..1) { }", "n: Int?"), "FLET1941", 4,
            "A parameter of a @gpu function cannot be nullable." },
        { "List<Float64>", Kernel("    for (i in 0..1) { }", "xs: List<Float64>"), "FLET1941", 4,
            "`List<Float64>` cannot enter a kernel: the GPU computes in 32 bits. Write `List<Float32>`." },
        { "List<Number>", Kernel("    for (i in 0..1) { }", "xs: List<Number>"), "FLET1941", 4,
            "`List<Number>` cannot enter a kernel: the GPU computes in 32 bits. Write `List<Float32>`." },
        { "List<Bool>", Kernel("    for (i in 0..1) { }", "xs: List<Bool>"), "FLET1941", 4,
            "`List<Bool>` cannot enter a kernel: only lists of Int, Int32, UInt32 and Float32 can." },
        { "List<List<Int>>", Kernel("    for (i in 0..1) { }", "xs: List<List<Int>>"), "FLET1941", 4,
            "`List<List<Int>>` cannot enter a kernel: only lists of Int, Int32, UInt32 and Float32 can." },
        { "Map parameter", Kernel("    for (i in 0..1) { }", "m: Map<Int, Int>"), "FLET1941", 4,
            "Parameter 'm' is a collection other than a list of numbers, which does not exist on the GPU. Allowed: " +
            "Int, Int32, UInt32, Float32, Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray." },
        { "Set parameter", Kernel("    for (i in 0..1) { }", "m: Set<Int>"), "FLET1941", 4,
            "Parameter 'm' is a collection other than a list of numbers, which does not exist on the GPU. Allowed: " +
            "Int, Int32, UInt32, Float32, Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray." },
        { "Deque parameter", Kernel("    for (i in 0..1) { }", "m: Deque<Int>"), "FLET1941", 4,
            "Parameter 'm' is a collection other than a list of numbers, which does not exist on the GPU. Allowed: " +
            "Int, Int32, UInt32, Float32, Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray." },
        { "object parameter", Kernel("    for (i in 0..1) { }", "p: Point"), "FLET1941", 4,
            "Parameter 'p' is the type 'Point', which does not exist on the GPU. Allowed: Int, Int32, UInt32, " +
            "Float32, Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray." },
        { "string parameter", Kernel("    for (i in 0..1) { }", "s: String"), "FLET1943", 4,
            "Parameter 's' is a string, which does not exist on the GPU. Allowed: Int, Int32, UInt32, Float32, " +
            "Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray." },

        // ---- Declarations -----------------------------------------------------------------------------------------
        { "duplicate local", Kernel("    for (i in 0..xs.length) {\n        var a = 1;\n        var a = 2;\n    }"),
            "FLET1950", 7, "'a' is already declared in this block." },
        { "uninitialized local", InLoop("Int a;"), "FLET1950", 6,
            "'a' must be initialized where it is declared in a kernel." },
        { "list-typed local", InLoop("List<Int> a = xs;"), "FLET1944", 6,
            "A local of type 'List<Int>' does not exist in a kernel: only numbers and Bool." },
        { "object-typed local", InLoop("Point a = 1;"), "FLET1944", 6,
            "A local of type 'Point' does not exist in a kernel: only numbers and Bool." },

        // ---- Statements -------------------------------------------------------------------------------------------
        { "for over a list", InLoop("for (x in xs) { }"), "FLET1947", 6,
            "In a kernel, a `for` loop iterates over a range `a..b`; for a list, `for (k in 0..list.length)`." },
        { "for await", InLoop("for await (j in 0..3) { }"), "FLET1947", 6, "`for await` does not exist in a kernel." },
        { "variable step", InLoop("for (j in 0..4 step n) { }", "xs: List<Float32>, n: Int"), "FLET1950", 6,
            "The step of a loop in a kernel must be an integer constant." },
        { "zero step", InLoop("for (j in 0..4 step 0) { }"), "FLET1950", 6, "The step of a loop cannot be 0." },
        { "return without value", InLoop("return;"), "FLET1940", 6,
            "`return` would stop all the following iterations, which has no meaning in parallel: use `continue` to " +
            "finish an iteration." },
        { "return with value", InLoop("return 1;"), "FLET1942", 6, "A @gpu function does not return a value." },
        { "local function", InLoop("fun inner() { }"), "FLET1946", 6,
            "A local function (a closure) does not exist in a kernel." },
        { "try", InLoop("try { } catch (e) { }"), "FLET1947", 6, "The statement 'try' does not exist in a GPU kernel." },
        { "throw", InLoop("throw \"x\";"), "FLET1947", 6, "The statement 'throw' does not exist in a GPU kernel." },
        { "break", InLoop("break;"), "FLET1940", 6,
            "`break` cannot stop the parallel loop: its iterations run at the same time." },

        // ---- Assignments ------------------------------------------------------------------------------------------
        { "undeclared", InLoop("zz = 3;"), "FLET1950", 6, "'zz' is not declared." },
        { "parameter write", InLoop("n = 3;", "xs: List<Float32>, n: Int"), "FLET1949", 6,
            "Parameter 'n' is shared by all iterations: writing it would be a race." },
        { "outer local write", Kernel("    var t = 0.0;\n    for (i in 0..xs.length) {\n        t += 1.0;\n    }"),
            "FLET1949", 7,
            "'t' is declared outside the parallel loop: all iterations would write it at the same time (a race). " +
            "Declare it inside the loop, or write the result into a list at the iteration's index." },
        { "index a local", InLoop("var a = 1;\n        a[0] = 2;"), "FLET1950", 7,
            "In a kernel, only a list received as a parameter can be indexed, directly." },
        { "float into an Int list", InLoop("ys[i] = 1.5;", "xs: List<Float32>, ys: List<Int>"), "FLET1950", 6,
            "A float does not implicitly become a Int: write `Int(…)`." },
        { "float into an Int32 local", InLoop("Int32 a = 1.5;"), "FLET1950", 6,
            "A float does not implicitly become a Int32: write `Int(…)`." },
        { "Int32 is not a conversion", InLoop("var a = Int32(1.5);"), "FLET1944", 6,
            "`Int32(…)` constructs an object: a kernel does not allocate." },

        // ---- Expressions ------------------------------------------------------------------------------------------
        { "string", InLoop("var s = \"text\";"), "FLET1943", 6, "A string does not exist on the GPU." },
        { "interpolated string", InLoop("var s = \"a${i}\";"), "FLET1943", 6, "A string does not exist on the GPU." },
        { "null", InLoop("var a = null;"), "FLET1950", 6, "`null` does not exist in a kernel." },
        { "bare list", InLoop("var a = xs;"), "FLET1950", 6, "The list 'xs' is used indexed (`xs[i]`) or through `xs.length`." },
        { "global", InLoop("var a = someGlobal;"), "FLET1950", 6,
            "'someGlobal' is neither a parameter nor a local of the function: a kernel does not read globals." },
        { "other member", InLoop("var a = xs.first;"), "FLET1950", 6,
            "The member 'first' does not exist in a kernel (only `list.length`)." },
        { "minus on a Bool", InLoop("var a = -true;"), "FLET1950", 6, "The operator '-' does not apply to Bool." },
        { "not on a number", InLoop("var a = !3;"), "FLET1950", 6, "A Int value is not a Bool: write the comparison." },
        { "if on a number", InLoop("if (1) { }"), "FLET1950", 6, "A Int value is not a Bool: write the comparison." },
        { "list literal", InLoop("var l = [1, 2, 3];"), "FLET1944", 6,
            "A kernel does not allocate: no list, map or object is created during the computation." },
        { "lambda", InLoop("var f = fun(x: Int): Int => x + 1;"), "FLET1946", 6,
            "An anonymous function (a closure) does not exist in a kernel." },
        { "Bool arithmetic", InLoop("var a = true + false;"), "FLET1950", 6,
            "'Add' does not apply to Bool and Bool in a kernel." },
        { "Bool ordering", InLoop("var a = true < false;"), "FLET1950", 6, "Bool and Bool cannot be compared in a kernel." },
        { "number and Bool equality", InLoop("var a = 1 == true;"), "FLET1950", 6,
            "Int and Bool cannot be compared in a kernel." },
        { "named argument", InLoop("var a = sqrt(x: 2.0);"), "FLET1950", 6,
            "The built-in functions of a kernel take positional arguments." },
        { "unary with two arguments", InLoop("var a = sqrt(1.0, 2.0);"), "FLET1950", 6, "`sqrt` takes 1 argument(s)." },
        { "conversion with two arguments", InLoop("var a = Int(1.0, 2.0);"), "FLET1950", 6, "`Int` takes 1 argument(s)." },
        { "binary with one argument", InLoop("var a = pow(2.0);"), "FLET1950", 6, "`pow` takes 2 argument(s)." },
        { "clamp with two arguments", InLoop("var a = clamp(1, 2);"), "FLET1950", 6, "`clamp` takes 3 argument(s)." },
        { "Bool argument", InLoop("var a = sqrt(true);"), "FLET1950", 6, "`sqrt` takes numbers." },

        // ---- Calls ------------------------------------------------------------------------------------------------
        { "recursion", InLoop("k(xs);"), "FLET1945", 6, "`k` calls itself: recursion does not exist on the GPU." },
        { "recursion in an expression", InLoop("var a = k(xs);"), "FLET1945", 6,
            "`k` calls itself: recursion does not exist on the GPU." },
        { "print", InLoop("print(xs[i]);"), "FLET1948", 6,
            "`print` performs input/output, which does not exist in a GPU kernel: write the result into a list, and " +
            "print it after the call." },
        { "println", InLoop("println(1);"), "FLET1948", 6,
            "`println` performs input/output, which does not exist in a GPU kernel: write the result into a list, " +
            "and print it after the call." },
        { "readLine", InLoop("readLine();"), "FLET1948", 6,
            "`readLine` performs input/output, which does not exist in a GPU kernel: write the result into a list, " +
            "and print it after the call." },
        { "log", InLoop("log(\"x\");"), "FLET1948", 6,
            "`log` performs input/output, which does not exist in a GPU kernel: write the result into a list, and " +
            "print it after the call." },
        { "trace", InLoop("trace(1);"), "FLET1948", 6,
            "`trace` performs input/output, which does not exist in a GPU kernel: write the result into a list, and " +
            "print it after the call." },
        { "sleep", InLoop("sleep(1);"), "FLET1948", 6,
            "`sleep` performs input/output, which does not exist in a GPU kernel: write the result into a list, and " +
            "print it after the call." },
        { "now", InLoop("now();"), "FLET1948", 6,
            "`now` performs input/output, which does not exist in a GPU kernel: write the result into a list, and " +
            "print it after the call." },
        { "spawn", InLoop("spawn(1);"), "FLET1947", 6, "`spawn` (actors, workers, futures) does not exist in a kernel." },
        { "send", InLoop("send(1);"), "FLET1947", 6, "`send` (actors, workers, futures) does not exist in a kernel." },
        { "ask", InLoop("ask(1);"), "FLET1947", 6, "`ask` (actors, workers, futures) does not exist in a kernel." },
        { "join", InLoop("join(1);"), "FLET1947", 6, "`join` (actors, workers, futures) does not exist in a kernel." },
        { "joinBlocking", InLoop("joinBlocking(1);"), "FLET1947", 6,
            "`joinBlocking` (actors, workers, futures) does not exist in a kernel." },
        { "constructor", InLoop("var p = Point(1);"), "FLET1944", 6,
            "`Point(…)` constructs an object: a kernel does not allocate." },
        { "method call", InLoop("xs.add(1.0);"), "FLET1945", 6,
            "A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, abs, floor, ceil, " +
            "min, max, clamp) and the conversions; `add` is neither." },
        { "other function", InLoop("var a = helper(1);"), "FLET1945", 6,
            "A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, abs, floor, ceil, " +
            "min, max, clamp) and the conversions; `helper` is neither." },
        { "member of another receiver", InLoop("var a = math.sqrt(1.0);"), "FLET1945", 6,
            "A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, abs, floor, ceil, " +
            "min, max, clamp) and the conversions; `sqrt` is neither." },

        // ---- @gpu arguments ---------------------------------------------------------------------------------------
        { "mode", Kernel("    for (i in 0..1) { }", head: "@gpu(mode: \"fast\")"), "FLET1951", 3,
            "@gpu(mode: \"fast\"): the mode must be \"auto\", \"gpu\", \"cpu\" or \"required\"." },
        { "workgroup 0", Kernel("    for (i in 0..1) { }", head: "@gpu(workgroup: 0)"), "FLET1951", 3,
            "@gpu(workgroup) must be a power of two between 1 and 1024 (64 by default)." },
        { "workgroup 2048", Kernel("    for (i in 0..1) { }", head: "@gpu(workgroup: 2048)"), "FLET1951", 3,
            "@gpu(workgroup) must be a power of two between 1 and 1024 (64 by default)." },
        { "workgroup 96", Kernel("    for (i in 0..1) { }", head: "@gpu(workgroup: 96)"), "FLET1951", 3,
            "@gpu(workgroup) must be a power of two between 1 and 1024 (64 by default)." },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsRefusedAtItsLineWithItsMessage(string name, string function, string code, int line, string message)
    {
        IReadOnlyList<Diagnostic> diagnostics = Compile(function, out bool success);
        Assert.False(success, $"{name}: the compilation should have failed");
        Assert.True(diagnostics.Any(d => d.Code == code && d.Position.Line == line && d.Message == message),
            $"{name}: expected {code} at line {line}: {message}\ngot:\n" +
            string.Join("\n", diagnostics.Select(d => $"{d.Code} line {d.Position.Line}: {d.Message}")));
    }

    /// <summary>A rejected kernel is not rewritten: no kernel diagnostic, no call. An accepted one compiles clean.</summary>
    public static TheoryData<string, string> Accepted => new()
    {
        { "scalar spellings", Kernel("    for (i in 0..1) { }",
            "a: Int64, b: Int16, c: Int8, d: UInt16, e: UInt8, f: Byte, g: Float64, h: Float, j: Bool, k2: Int32, " +
            "l: UInt32, m: Float32") },
        { "list spellings", Kernel("    for (i in 0..xs.count) { }",
            "xs: ReadList<Float32>, b: List<Int64>, c: List<Int16>, d: List<UInt8>, e: List<Byte>, f: GpuArray") },
        { "block, else if, continue, inner break", InLoop(
            "{ var a = 1; }\n        if (i == 0) { continue; } else if (i == 1) { xs[i] = 2.0; } else { xs[i] = 3.0; }\n" +
            "        for (j in 10..0 step -2) { if (j == 4) { break; } }\n        while (false) { continue; }") },
        { "void return type", "@gpu\nfun k(xs: List<Float32>): Void {\n    for (i in 0..xs.length) { }\n}\n" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void IsAccepted(string name, string function)
    {
        IReadOnlyList<Diagnostic> diagnostics = Compile(function, out bool success);
        Assert.True(success, $"{name}:\n" + string.Join("\n", diagnostics.Select(d => $"{d.Code} line {d.Position.Line}: {d.Message}")));
    }

    [Fact]
    public void AnnotationAboveSomethingElseIsRefused()
    {
        IReadOnlyList<Diagnostic> diagnostics = Compile("@gpu\nclass C { }\n", out bool success);
        Assert.False(success);
        Assert.Contains(diagnostics, d => d.Code == "FLET1713" && d.Position.Line == 3); // by Froglet, before the handler
    }

    [Fact]
    public void SeveralRejectionsAreAllReported()
    {
        IReadOnlyList<Diagnostic> diagnostics = Compile(
            InLoop("var s = \"a\";\n        print(1);\n        var l = [1];"), out _);
        Assert.Contains(diagnostics, d => d.Code == "FLET1943" && d.Position.Line == 6);
        Assert.Contains(diagnostics, d => d.Code == "FLET1948" && d.Position.Line == 7);
        Assert.Contains(diagnostics, d => d.Code == "FLET1944" && d.Position.Line == 8);
    }

    private static IReadOnlyList<Diagnostic> Compile(string function, out bool success)
    {
        FletCompilationResult result = GpuTestHost.Compile("use frog.gpu;\n\n" + function, out GpuRuntime runtime);
        runtime.Dispose();
        success = result.IsSuccess;
        return result.Diagnostics;
    }
}
