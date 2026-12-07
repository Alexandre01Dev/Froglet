using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>for (item in x?)</c>, the optional iteration source (FROGLET_SPEC.md §9): a nullable <c>x</c> is iterated when it
/// is not null and skipped when it is; the postfix <c>?</c> keeps its Result meaning in every other place, and over a
/// Result operand. The parse, the typing (the operand's type decides the reading), the narrowing of <c>x</c> in the
/// body, the diagnostics, the same answers on the virtual machine and the typed IL tier (native C is in
/// CBackendTests.OptionalForSource.cs) and the async lowering.
/// </summary>
public sealed class OptionalForSourceTests
{
    // ------------------------------------------------------------------------------------------------- parsing

    [Theory]
    [InlineData("for (k in m?) { print(k); }")]
    [InlineData("for (k, v in m?) { print(k, v); }")]
    [InlineData("for (_, v in m?) { print(v); }")]
    public void TheSourceIsAPostfixQuestionMarkOnTheOperand(string source)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);

        Assert.Empty(tree.Diagnostics);
        ForStatementSyntax loop = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        ResultPropagationExpressionSyntax propagation = Assert.IsType<ResultPropagationExpressionSyntax>(loop.Collection);
        Assert.Equal("m", Assert.IsType<NameExpressionSyntax>(propagation.Expression).IdentifierToken.Text);
    }

    // ----------------------------------------------------------------------------------------------- running

    [Fact]
    public void ANullSourceRunsNothingAndAMapIsIteratedInTheOrderOfThePlainLoop()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            enum Key { WORLD, FROG }
            fun show(greetings: Map<Key, String>?) {
                for (key in greetings?) { print(greetings[key]); }
                for (_, value in greetings?) { print(value); }
                for (key, value in greetings?) { print(key == Key.WORLD, value); }
                print("end");
            }
            show(null);
            Map<Key, String> filled = {};
            filled[Key.FROG] = "frog";
            filled[Key.WORLD] = "world";
            show(filled);
            Map<Key, String> empty = {};
            show(empty);
            """, "end\nfrog\nworld\nfrog\nworld\nfalse frog\ntrue world\nend\nend\n");
    }

    [Fact]
    public void ListsSetsDequesAndSortedMapsAreIteratedAsThePlainLoopDoes()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun lists(xs: List<Int>?) { for (x in xs?) { print(x); }; print("list"); }
            fun sets(xs: Set<String>?) { for (x in xs?) { print(x); }; print("set"); }
            fun deques(xs: Deque<Int>?) { for (x in xs?) { print(x); }; print("deque"); }
            fun sorted(xs: SortedMap<Int, String>?) { for (k, v in xs?) { print(k, v); }; print("sorted"); }
            List<Int> none = [];
            lists([3, 1, 2]); lists(none); lists(null);
            Set<String> s = Set<String>(); s.add("b"); s.add("a"); s.add("b");
            sets(s); sets(null);
            Deque<Int> d = Deque<Int>(); d.pushBack(2); d.pushFront(1);
            deques(d); deques(null);
            var m = SortedMap<Int, String>(); m[9] = "nine"; m[3] = "three";
            sorted(m); sorted(null);
            """, "3\n1\n2\nlist\nlist\nlist\nb\na\nset\nset\n1\n2\ndeque\ndeque\n3 three\n9 nine\nsorted\nsorted\n");
    }

    [Fact]
    public void BreakContinueAndReturnBehaveAsInAnyLoop()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun walk(xs: List<Int>?): Int {
                var seen = 0;
                for (x in xs?) {
                    if (x == 1) { continue; }
                    if (x == 4) { break; }
                    if (x == 9) { return -9; }
                    seen += x;
                }
                return seen;
            }
            print(walk([1, 2, 3, 4, 5]), walk([2, 9, 3]), walk(null));
            """, "5 -9 0\n");
    }

    [Fact]
    public void NestedOptionalLoopsSkipIndependently()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun cells(rows: List<Int>?, columns: List<Int>?) {
                for (row in rows?) {
                    for (column in columns?) { print(row * 10 + column); }
                    print("row", row);
                }
            }
            cells([1, 2], [3, 4]);
            cells([5], null);
            cells(null, [6]);
            """, "13\n14\nrow 1\n23\n24\nrow 2\nrow 5\n");
    }

    [Fact]
    public void TheSourceIsEvaluatedOnceWhetherOrNotItIsNull()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun some(): List<Int>? { print("some"); return [1, 2]; }
            fun nothing(): List<Int>? { print("nothing"); return null; }
            for (x in some()?) { print(x); }
            for (x in nothing()?) { print(x); }
            """, "some\n1\n2\nnothing\n");
    }

    [Fact]
    public void ResultPropagationInTheBodyAndOverAResultSourceKeepsItsMeaning()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun body(xs: List<Int>?, r: Result<Int, String>): Result<Int, String> {
                for (x in xs?) {
                    var value = r?;
                    print(x + value);
                }
                return Ok(1);
            }
            fun source(r: Result<List<Int>, String>): Result<Int, String> {
                for (x in r?) { print(x); }
                return Ok(2);
            }
            print(str(body([1, 2], Ok(10))), str(body([1], Err("stopped"))), str(body(null, Err("unused"))));
            print(str(source(Ok([7]))), str(source(Err("bad"))));
            """, "11\n12\nOk(1) Err(stopped) Ok(1)\n7\nOk(2) Err(bad)\n");
    }

    [Fact]
    public void ANullableValueTakenOutOfAResultIsAnOptionalSource()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun f(r: Result<List<Int>?, String>): Result<Int, String> {
                var xs = r?;
                for (x in xs?) { print(x); }
                return Ok(0);
            }
            print(str(f(Ok([1]))), str(f(Ok(null))), str(f(Err("e"))));
            """, "1\nOk(0) Ok(0) Err(e)\n");
    }

    [Fact]
    public void ABodyThatClosesOverTheLoopVariableAndTheSourceStillWorks()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun make(m: Map<String, Int>?) {
                List<fun(): String> later = [];
                for (k in m?) { later.add(fun(): String => k + str(m[k])); }
                return later;
            }
            Map<String, Int> scores = {a: 1, b: 2};
            for (f in make(scores)) { print(f()); }
            print(make(null).length);
            """, "a1\nb2\n0\n");
    }

    [Fact]
    public void ARangeBoundKeepsTheResultMeaningOfTheQuestionMark()
    {
        FletCompilationResult compilation = Compile("""
            fun f(n: Int?) {
                for (i in 0..n?) { print(i); }
            }
            """);

        Assert.Equal(new[] { "FLET1268", "FLET1268" }, compilation.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    // --------------------------------------------------------------------------------------------- narrowing

    [Fact]
    public void TheSourceIsNotNullInTheBody()
    {
        FletCompilationResult compilation = Compile("""
            fun f(m: Map<String, Int>?, xs: List<Int>?, p: Point?) {
                for (k in m?) { print(m.get(k)); print(m[k]); }
                for (x in xs?) { print(xs.length); var copy: List<Int> = xs; }
                for (x in p?) { print(p.x); }
            }
            record Point { x: Int }
            """);

        Assert.Empty(compilation.Diagnostics.Where(diagnostic => diagnostic.Code is "FLET1245" or "FLET1215"));
    }

    [Fact]
    public void WithoutTheQuestionMarkTheBodyIsNotNarrowed()
    {
        FletCompilationResult compilation = Compile("""
            fun f(m: Map<String, Int>?) {
                for (k in m) { print(m.get(k)); }
            }
            """);

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1245");
    }

    [Fact]
    public void AnAssignmentOfNullInTheBodyIsRefusedAsItIsInAnIf()
    {
        FletCompilationResult loop = Compile("""
            fun f(xs: List<Int>?) {
                for (x in xs?) { print(xs.length); xs = null; }
            }
            """);
        FletCompilationResult conditional = Compile("""
            fun f(xs: List<Int>?) {
                if (xs != null) { print(xs.length); xs = null; }
            }
            """);

        Assert.Equal(new[] { "FLET1215" }, loop.Diagnostics.Select(diagnostic => diagnostic.Code));
        Assert.Equal(conditional.Diagnostics.Select(diagnostic => diagnostic.Message),
            loop.Diagnostics.Select(diagnostic => diagnostic.Message));
    }

    [Fact]
    public void ATopLevelVariableIsRefinedAsInAnIf()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            List<Int>? xs = [1, 2];
            for (x in xs?) { print(x, xs.length); }
            xs = null;
            for (x in xs?) { print("never"); }
            """, "1 2\n2 2\n");
    }

    [Fact]
    public void ALoopVariableOfTheSameNameIsTheLoopsOwn()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            fun f(xs: List<Int?>?) {
                for (xs in xs?) { print(xs ?? -1); }
            }
            List<Int?> values = [1, null];
            f(values);
            """, "1\n-1\n");
    }

    [Fact]
    public void AClosureThatAssignsTheSourceIsHeldAsAnIfHoldsIt()
    {
        string[] Codes(string header, string footer) => Compile($$"""
            fun f(xs: List<Int>?) {
                var reset = fun() { xs = null; };
                {{header}} print(xs.length); {{footer}}
            }
            """).Diagnostics.Select(diagnostic => diagnostic.Code).ToArray();

        Assert.Equal(Codes("if (xs != null) {", "}"), Codes("for (x in xs?) {", "}"));
    }

    // --------------------------------------------------------------------------------------------- diagnostics

    [Theory]
    [InlineData("fun f(xs: List<Int>) { for (x in xs?) { print(x); } }", "'xs' is never null here ('List<Int>')")]
    [InlineData("fun f() { for (x in [1, 2]?) { print(x); } }", "This value is never null here ('List<Int>')")]
    [InlineData("fun f(xs: List<Int>?) { if (xs != null) { for (x in xs?) { print(x); } } }",
        "'xs' is never null here ('List<Int>')")]
    [InlineData("fun f() { for (x in null?) { print(x); } }", "'null?' never runs")]
    public void AnOperandThatIsNeverNullIsFlet1474AndNothingElse(string source, string text)
    {
        FletCompilationResult compilation = Compile(source);

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1474", diagnostic.Code);
        Assert.Contains(text, diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AResultOperandInAFunctionThatDoesNotReturnOneKeepsFlet1268()
    {
        FletCompilationResult compilation = Compile("""
            fun f(r: Result<List<Int>, String>) {
                for (x in r?) { print(x); }
            }
            """);

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1268", diagnostic.Code);
        Assert.Contains("enclosing function with an explicit Result<T, E> return type", diagnostic.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ADynamicOperandKeepsItsResultMeaning()
    {
        FletCompilationResult outside = Compile("fun f(a: Any) { for (x in a?) { print(x); } }");
        FletCompilationResult inside = Compile("fun f(a: Any): Result<Int, String> {\n for (x in a?) { print(x); }\n return Ok(1);\n}");

        Assert.Equal(new[] { "FLET1268" }, outside.Diagnostics.Select(diagnostic => diagnostic.Code));
        Assert.Empty(inside.Diagnostics);
    }

    [Fact]
    public void ANullableOperandInAnOrdinaryExpressionKeepsFlet1268()
    {
        FletCompilationResult compilation = Compile("""
            fun f(xs: List<Int>?) {
                var copy = xs?;
            }
            """);

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1268");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1474");
    }

    [Fact]
    public void AnOptionalSourceIsNotIterableWhenItsValueIsNot()
    {
        FletCompilationResult compilation = Compile("fun f(n: Int?) { for (x in n?) { print(x); } }");

        Assert.Equal(new[] { "FLET1219" }, compilation.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void TwoNamesOverAnOptionalListAreFlet1473()
    {
        FletCompilationResult compilation = Compile("fun f(xs: List<Int>?) { for (a, b in xs?) { print(a, b); } }");

        Assert.Equal(new[] { "FLET1473" }, compilation.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    // ------------------------------------------------------------------------------------------ debug info

    [Fact]
    public void TheLoopAndItsBodyKeepTheirLinesForTheDebugger()
    {
        FletCompilationResult compilation = Compile("""
            fun f(xs: List<Int>?) {
                for (x in xs?) {
                    print(x);
                }
                print("after");
            }
            f([1]);
            """);

        IReadOnlyList<FletSequencePoint> points = compilation.Module!.DebugInfo.SequencePoints;
        Assert.Contains(points, point => point.Line == 2);
        Assert.Contains(points, point => point.Line == 3);
        Assert.Contains(points, point => point.Line == 5);
    }

    [Fact]
    public void ARuntimeErrorInTheBodyIsReportedOnItsOwnLine()
    {
        (string output, string? code) = CollectionTypeTests.RunOnVm("""
            fun f(xs: List<Int>?) {
                for (x in xs?) {
                    print(10 / x);
                }
            }
            f([5, 0]);
            """);

        Assert.Equal("2\n", output);
        Assert.Equal("FLET2002", code);
    }

    [Fact]
    public void AChildBlockLoopTakesAnOptionalSourceToo()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun column(children: List): List { return children; }
            fun items(xs: List<Int>?): List { return column() { for (i in xs?) { [i, i + 10]; }; 99; }; }
            print(items([1, 2]));
            print(items(null));
            """);

        Assert.Equal("[1, 11, 2, 12, 99]\n[99]\n", output);
    }

    // ---------------------------------------------------------------------------------------------------- async

    [Fact]
    public void ABodyThatAwaitsIsLoweredAsAnyOtherLoopIs()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun later(value): Future<Any> { return Future.resolved(value); }
            fun show(label, future) { future.then(fun(result) { print(label, result); }); }
            fun total(xs: List<Int>?): Int {
                var sum = 0;
                for (x in xs?) {
                    var y = await later(x);
                    if (y == 2) { continue; }
                    if (y == 9) { break; }
                    sum += y;
                }
                return sum;
            }
            fun names(m: Map<String, Int>?): String {
                var text = "";
                for (k, v in m?) { var w = await later(v); text = text + k + str(w); }
                return text;
            }
            Map<String, Int> scores = {a: 1, b: 2};
            show("total", total([1, 2, 3, 4]));
            show("stopped", total([1, 9, 3]));
            show("null", total(null));
            show("names", names(scores));
            show("none", names(null));
            """);

        Assert.Equal(
            ["names Ok(a1b2)", "none Ok()", "null Ok(0)", "stopped Ok(1)", "total Ok(8)"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order().ToArray());
    }

    [Fact]
    public void AnAwaitInTheSourceItselfIsLoweredBeforeTheQuestionMarkIsRead()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun later(value): Future<Any> { return Future.resolved(value); }
            fun show(label, future) { future.then(fun(result) { print(label, result); }); }
            fun maybe(xs: List<Int>?): Future<List<Int>?> { return Future.resolved(xs); }
            fun total(xs: List<Int>?): Int {
                var sum = 0;
                for (x in (await maybe(xs))?) { sum += await later(x); }
                return sum;
            }
            show("some", total([4, 5]));
            show("null", total(null));
            """);

        Assert.Equal(["null Ok(0)", "some Ok(9)"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order().ToArray());
    }

    [Fact]
    public void AResultSourceInAnAsyncFunctionStillPropagatesAcrossAnAwait()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun later(value): Future<Any> { return Future.resolved(value); }
            fun show(label, future) { future.then(fun(result) { print(label, result); }); }
            fun f(r: Result<List<Int>, String>): Result<Int, String> {
                var sum = 0;
                for (x in r?) { sum += await later(x); }
                return Ok(sum);
            }
            show("ok", f(Ok([1, 2])));
            show("err", f(Err("bad")));
            """);

        Assert.Equal(["err Ok(Err(bad))", "ok Ok(Ok(3))"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order().ToArray());
    }

    // ------------------------------------------------------------------------------------------------ helpers

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "optional-for.flet").Compile(new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build());
}
