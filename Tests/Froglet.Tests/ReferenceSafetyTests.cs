using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Reference safety without lifetimes (LILLYFRAME_PLAN.md, Part F1): FLET1211 (a ref stored or returned),
/// FLET1232 (two references that may alias), FLET1239 (a reference into a container passed with the container)
/// and FLET1241 (a ref alias used after its container was resized or replaced).
/// </summary>
public sealed class ReferenceSafetyTests
{
    private const string Prelude = """
        fun swap(ref a: Int, ref b: Int): Void {
            Int t = a;
            a = b;
            b = t;
        }
        class Point {
            var x: Int = 1;
            var y: Int = 2;
            var items: List<Int> = [];
            fun bump(ref value: Int): Void { value += 1; }
        }
        fun keep(point: Point, ref value: Int): Void { value += 100; }
        fun keepList(items: List<Int>, ref value: Int): Void { value += 100; }
        fun replace(ref point: Point, ref value: Int): Void { value += 1; }
        fun resetList(ref items: List<Int>, ref value: Int): Void { value += 1; }
        fun resetRows(ref rows: List<Int>): Void { rows = [0]; }
        """;

    // ---- FLET1211: a ref that would be stored or returned --------------------------------------------------------

    [Theory]
    [InlineData("fun f(ref v: Int): Int { return ref v; }", "returned")]
    [InlineData("var lambda = fun(ref v: Int) => ref v;", "returned")]
    [InlineData("fun f(ref v: Int): Void { var copy = ref v; }", "variable 'copy'")]
    [InlineData("fun f(ref v: Int): Void { Int typed = ref v; }", "variable 'typed'")]
    [InlineData("Int top = 1;\nvar global = ref top;", "global 'global'")]
    [InlineData("fun f(ref v: Int): Void { var copy = 0; copy = ref v; }", "assignment: 'copy'")]
    [InlineData("class Holder { var value: Int = 0; }\nfun f(ref v: Int): Void { Holder h = Holder(); h.value = ref v; }",
        "assignment: 'h.value'")]
    [InlineData("List<Int> store = [0];\nfun f(ref v: Int): Void { store[0] = ref v; }", "assignment: 'store[0]'")]
    [InlineData("fun f(ref v: Int): Void { var items = [ref v, 2]; }", "collection")]
    [InlineData("fun f(ref v: Int): Void { var map = {a: ref v}; }", "collection")]
    public void Compile_RejectsStoredOrReturnedRef(string source, string fragment)
    {
        FletCompilationResult result = Compile(source);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1211");
        Assert.Contains(fragment, diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1233");
        Assert.NotNull(diagnostic.Help);
        Assert.Contains(diagnostic.Fixes, fix => fix.Title is "Copy the value" or "Return the value");
    }

    [Fact]
    public void Compile_StoredRefOffersAMechanicalAliasFix()
    {
        const string source = """
            fun change(ref v: Int): Void {
                var copy = ref v;
                copy += 1;
            }
            Int value = 1;
            change(ref value);
            """;
        Diagnostic diagnostic = Assert.Single(Compile(source).Diagnostics, d => d.Code == "FLET1211");
        FletDiagnosticFix aliasFix = Assert.Single(diagnostic.Fixes, fix => fix.Title == "Declare a ref alias");
        FletDiagnosticFix copyFix = Assert.Single(diagnostic.Fixes, fix => fix.Title == "Copy the value");

        string aliased = ApplyFix(source, aliasFix);
        string copied = ApplyFix(source, copyFix);

        Assert.Contains("ref var copy = v;", aliased, StringComparison.Ordinal);
        Assert.Contains("var copy = v;", copied, StringComparison.Ordinal);
        Assert.DoesNotContain("= ref v", copied, StringComparison.Ordinal);
        Assert.Equal("2", RunAndRead(aliased + "\nprint(value);"));
        Assert.Equal("1", RunAndRead(copied + "\nprint(value);"));
    }

    [Fact]
    public void Compile_ConstantStoredRefOffersOnlyTheCopyFix()
    {
        Diagnostic diagnostic = Assert.Single(
            Compile("fun f(ref v: Int): Void { const fixed = ref v; }").Diagnostics,
            d => d.Code == "FLET1211");
        Assert.Equal("Copy the value", Assert.Single(diagnostic.Fixes).Title);
    }

    [Fact]
    public void Compile_RefInAnOrdinaryOperandKeepsTheGeneralDiagnostic()
    {
        FletCompilationResult result = Compile("fun f(ref v: Int): Int { return 1 + ref v; }");

        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1233");
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "FLET1211");
    }

    [Fact]
    public void Execute_ValuesReadThroughARefStayValid()
    {
        const string source = """
            fun read(ref v: Int): Int {
                ref var alias = v;
                var copy = alias;
                return alias + copy;
            }
            Int value = 4;
            print(read(ref value));
            """;
        Assert.Equal("8", RunAndRead(source));
    }

    // ---- FLET1232: two references that may alias -----------------------------------------------------------------

    [Theory]
    [InlineData("Int a = 1;\nswap(ref a, ref a);", "passed twice")]
    [InlineData("fun f(): Void { Int a = 1; ref var r = a; swap(ref r, ref a); }", "both refer to 'a'")]
    [InlineData("fun f(ref x: Int): Void { swap(ref x, ref x); }", "passed twice")]
    [InlineData("List<Int> l = [1, 2];\nInt i = 0;\nswap(ref l[i], ref l[i]);", "passed twice")]
    [InlineData("List<Int> l = [1, 2];\nInt i = 0;\nInt j = 1;\nswap(ref l[i], ref l[j]);", "may refer to the same element")]
    [InlineData("List<Int> l = [1, 2];\nInt i = 0;\nswap(ref l[i], ref l[i + 1]);", "may refer to the same element")]
    [InlineData("List<Int> l = [1, 2, 3];\nswap(ref l[-1], ref l[2]);", "may refer to the same element")]
    [InlineData("Map<String, Int> m = {a: 1};\nswap(ref m[\"a\"], ref m[\"a\"]);", "passed twice")]
    [InlineData("Point p = Point();\nswap(ref p.x, ref p.x);", "passed twice")]
    [InlineData("Point p = Point();\nInt a = 1;\np.bump(ref a);\nfun g(ref u: Int, ref w: Int): Void { }\ng(w: ref a, u: ref a);",
        "passed twice")]
    [InlineData("var g = swap;\nInt a = 1;\ng(ref a, ref a);", "passed twice")]
    [InlineData("class Pair { init(ref a: Int, ref b: Int) { a += b; } }\nInt a = 1;\nPair(ref a, ref a);", "passed twice")]
    [InlineData("List<List<Int>> grid = [[1, 2]];\nInt i = 0;\nswap(ref grid[i][1], ref grid[0][1]);",
        "may refer to the same element")]
    public void Compile_RejectsAliasingReferenceArguments(string body, string fragment)
    {
        FletCompilationResult result = Compile(Prelude + "\n" + body);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1232", diagnostic.Code);
        Assert.Contains(fragment, diagnostic.Message, StringComparison.Ordinal);
        Assert.NotNull(diagnostic.Help);
    }

    [Fact]
    public void Execute_AcceptsReferencesThatCannotAlias()
    {
        const string body = """
            List<Int> list = [1, 2, 3];
            swap(ref list[0], ref list[2]);
            swap(ref list[-1], ref list[-2]);
            Point p = Point();
            swap(ref p.x, ref p.y);
            Map<String, Int> m = {a: 1, b: 2};
            swap(ref m["a"], ref m["b"]);
            List<List<Int>> grid = [[1, 2], [3, 4]];
            swap(ref grid[0][1], ref grid[1][0]);
            Int i = 0;
            Int j = 1;
            swap(ref grid[i][0], ref grid[j][1]);
            Int a = 1;
            Int b = 2;
            swap(ref a, ref b);
            print(list, p.x, p.y, m, grid, a, b);
            """;
        Assert.Equal("[3, 1, 2] 2 1 {a: 2, b: 1} [[4, 3], [2, 1]] 2 1", RunAndRead(Prelude + "\n" + body));
    }

    // ---- FLET1239: a reference into a container passed together with the container ------------------------------

    [Theory]
    [InlineData("List<Int> list = [1];\nresetList(ref list, ref list[0]);", "also receives by ref")]
    [InlineData("Point p = Point();\nreplace(ref p, ref p.x);", "also receives by ref")]
    [InlineData("List<Int> list = [1];\nkeepList(list, ref list[0]);", "which this call also receives:")]
    [InlineData("Point p = Point();\np.items.add(1);\nkeep(p, ref p.items[0]);", "which this call also receives:")]
    [InlineData("Point p = Point();\np.items.add(1);\np.bump(ref p.items[0]);", "the receiver of this call")]
    public void Compile_RejectsAReferenceIntoAContainerPassedWithIt(string body, string fragment)
    {
        FletCompilationResult result = Compile(Prelude + "\n" + body);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1239", diagnostic.Code);
        Assert.Contains(fragment, diagnostic.Message, StringComparison.Ordinal);
        Assert.NotNull(diagnostic.Help);
    }

    [Fact]
    public void Compile_RejectsAMethodLendingItsOwnElement()
    {
        FletCompilationResult result = Compile("""
            class Bag {
                var items: List<Int> = [];
                fun bump(ref value: Int): Void { value += 1; }
                fun bumpFirst(): Void { this.bump(ref this.items[0]); }
            }
            """);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1239", diagnostic.Code);
        Assert.Contains("'this', the receiver of this call", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fun f(): Void { List<List<Int>> grid = [[1, 2]]; ref var row = grid[0]; swap2(ref grid, ref row); }")]
    [InlineData("fun f(): Void { List<List<Int>> grid = [[1, 2]]; swap2(ref grid[0], ref grid[0][1]); }")]
    public void Compile_RejectsANestedContainerAndItsElement(string body)
    {
        const string helper = "fun swap2(ref a: Any, ref b: Any): Void { }";
        FletCompilationResult result = Compile(helper + "\n" + body);

        Assert.Equal("FLET1239", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Execute_AcceptsAnObjectWithAReferenceToOneOfItsOwnFields()
    {
        const string source = """
            class Counter {
                var value: Int = 1;
                fun add(ref target: Int): Void { this.value = 10; target += 1; }
            }
            fun touch(counter: Counter, ref target: Int): Void { target += 100; }
            fun keepEach(items: List<Int>, ref first: List<Int>): Void { first.add(9); }
            Counter counter = Counter();
            touch(counter, ref counter.value);
            counter.add(ref counter.value);
            List<Int> list = [1];
            keepEach(list, ref list);
            print(counter.value, list);
            """;
        Assert.Equal("11 [1, 9]", RunAndRead(source));
    }

    // ---- FLET1241: a ref alias used after its container was resized or replaced ---------------------------------

    [Theory]
    [InlineData("""
        List<Int> items = [1, 2, 3];
        ref var e = items[0];
        items.clear();
        e = 5;
        """, "'items.clear()' resizes 'items'")]
    [InlineData("""
        List<Int> items = [1, 2, 3];
        ref var e = items[2];
        items.clear();
        items.add(10);
        items.add(20);
        items.add(30);
        e = 5;
        """, "'items.clear()' resizes 'items'")]
    [InlineData("""
        List<Int> items = [1, 2, 3];
        ref var e = items[1];
        for (i in 0..3) {
            e += 1;
            if (i == 1) {
                items.removeAt(0);
            }
        }
        """, "'items.removeAt(0)' resizes 'items'")]
    [InlineData("""
        Map<String, Int> m = {a: 1};
        ref var e = m["a"];
        m.remove("a");
        e = 5;
        """, "'m.remove(\"a\")' resizes 'm'")]
    [InlineData("""
        Point p = Point();
        ref var x = p.x;
        p = Point();
        x = 42;
        """, "This assignment replaces 'p'")]
    [InlineData("""
        List<List<Int>> grid = [[1, 2]];
        ref var cell = grid[0][1];
        grid[0] = [7, 8];
        cell = 3;
        """, "This assignment replaces 'grid[0]'")]
    [InlineData("""
        List<Int> rows = [1];
        ref var first = rows[0];
        resetRows(ref rows);
        first = 2;
        """, "Passing 'ref rows' lets the callee replace 'rows'")]
    [InlineData("""
        List<Int> items = [1];
        ref var e = items[0];
        ref var all = items;
        all.pop();
        e = 2;
        """, "'all.pop()' resizes 'items'")]
    [InlineData("""
        List<Int> items = [1];
        ref var e = items[0];
        defer e = 2;
        items.clear();
        """, "'items.clear()' resizes 'items'")]
    [InlineData("""
        List<Int> items = [1];
        ref var e = items[0];
        try {
            items.clear();
            throw Error("stop");
        } catch (error: Error) {
            e = 2;
        }
        """, "'items.clear()' resizes 'items'")]
    public void Compile_RejectsAnAliasUsedAfterItsContainerChanged(string body, string fragment)
    {
        string source = Prelude + "\nfun main(): Void {\n" + body + "\n}";
        FletCompilationResult result = Compile(source);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1241", diagnostic.Code);
        Assert.Contains(fragment, diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("is used again on line", diagnostic.Message, StringComparison.Ordinal);
        Assert.NotNull(diagnostic.Help);
        Assert.Single(diagnostic.Notes);
    }

    [Fact]
    public void Execute_AcceptsAnAliasWhoseContainerChangesOnlyAfterItsLastUse()
    {
        const string body = """
            fun before(): String {
                List<Int> items = [1, 2, 3];
                ref var first = items[0];
                first += 10;
                items.add(4);
                items[1] = 7;
                return str(items);
            }
            fun early(flag: Bool): Int {
                List<Int> items = [1, 2, 3];
                ref var first = items[0];
                if (flag) {
                    items.clear();
                    return 0;
                }
                first = 5;
                return items[0];
            }
            fun afterLoop(): String {
                List<Int> items = [1, 2, 3];
                ref var first = items[0];
                for (k in 0..3) {
                    first += k;
                }
                items.clear();
                return str(items);
            }
            fun rows(): String {
                List<List<Int>> grid = [[1], [2]];
                ref var row = grid[0];
                row.add(5);
                grid[1].add(6);
                row.add(7);
                return str(grid);
            }
            fun shadowed(): String {
                List<Int> items = [1, 2];
                ref var first = items[0];
                if (true) {
                    List<Int> items = [9];
                    items.clear();
                }
                first = 3;
                return str(items);
            }
            fun breakOut(): String {
                List<Int> items = [1, 2];
                ref var first = items[0];
                while (true) {
                    first += 1;
                    if (first > 3) {
                        break;
                    }
                }
                items.clear();
                return str(items);
            }
            fun redeclared(): String {
                List<Int> items = [1, 2];
                if (true) {
                    ref var first = items[0];
                    first = 7;
                }
                items.clear();
                items.add(3);
                ref var again = items[0];
                again += 1;
                return str(items);
            }
            print(before(), early(false), early(true), afterLoop(), rows(), shadowed(), breakOut(), redeclared());
            """;
        Assert.Equal("[11, 7, 3, 4] 5 0 [] [[1, 5, 7], [2, 6]] [3, 2] [] [4]", RunAndRead(Prelude + "\n" + body));
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "ref-safety.flet").Compile(Host(TextWriter.Null));

    private static string RunAndRead(string source)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = Host(output);
        FletCompilationResult compilation = FletCompilation.Create(source, "ref-safety.flet").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return output.ToString().TrimEnd('\n');
    }

    private static string ApplyFix(string source, FletDiagnosticFix fix)
    {
        string result = source;
        foreach (FletDiagnosticEdit edit in fix.Edits.OrderByDescending(edit => edit.Span.Start))
            result = result.Remove(edit.Span.Start, edit.Span.Length).Insert(edit.Span.Start, edit.NewText);
        return result;
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static FletHost Host(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
