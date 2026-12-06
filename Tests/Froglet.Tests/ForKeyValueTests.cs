using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>for (key, value in map)</c>: the parser's second name, the checker's typing of both names from the map's type
/// and its FLET1473 over anything that yields one item per step, and the loop run on the virtual machine and the
/// typed IL tier (the native backend's runs are in CBackendTests.ForKeyValue.cs).
/// </summary>
public sealed class ForKeyValueTests
{
    // ------------------------------------------------------------------------------------------------- parsing

    [Fact]
    public void TheSecondNameParsesAsTheValueIdentifier()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (name, score in scores) { print(name, score); }");

        Assert.Empty(tree.Diagnostics);
        ForStatementSyntax loop = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        Assert.Equal("name", loop.Identifier.Text);
        Assert.Equal(SyntaxKind.CommaToken, Assert.Single(loop.CommaTokens).Kind);
        Assert.Equal("score", Assert.Single(loop.AdditionalIdentifiers).Text);
        Assert.Equal("score", loop.GetValueIdentifier()!.Text);
        Assert.IsType<NameExpressionSyntax>(loop.Collection);
    }

    [Fact]
    public void OneNameLeavesNoValueIdentifier()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (name in scores) { print(name); }");

        Assert.Empty(tree.Diagnostics);
        ForStatementSyntax loop = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        Assert.Empty(loop.CommaTokens);
        Assert.Empty(loop.AdditionalIdentifiers);
        Assert.Null(loop.GetValueIdentifier());
    }

    [Fact]
    public void AnyCountOfNamesParsesInOrder()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (a, b, c, d in rows) { }");

        ForStatementSyntax loop = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        Assert.Equal("a", loop.Identifier.Text);
        Assert.Equal(["b", "c", "d"], loop.AdditionalIdentifiers.Select(name => name.Text));
        Assert.Equal(3, loop.CommaTokens.Count);
        Assert.Null(loop.GetValueIdentifier());
        Assert.IsType<BlockStatementSyntax>(loop.Body);
    }

    [Theory]
    [InlineData("for (a, b, c in rows) { }", 3)]
    [InlineData("for (a, b, c, d in rows) { }", 4)]
    public void MoreThanTwoNamesAreFlet1473NamingWhatIsSupported(string source, int count)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);

        Diagnostic diagnostic = Assert.Single(tree.Diagnostics);
        Assert.Equal("FLET1473", diagnostic.Code);
        Assert.Contains($"names {count} variables", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("for (key, value in map)", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(source.IndexOf('a'), diagnostic.Span.Start);
        Assert.Equal(source.IndexOf(" in ", StringComparison.Ordinal), diagnostic.Span.End);
    }

    [Theory]
    [InlineData("for (i, x in 0..10) { }")]
    [InlineData("for (i, x in 0..10 step 2) { }")]
    [InlineData("async fun f(source) { for await (a, b in source) { } }")]
    [InlineData("for (k, k in scores) { }")]
    [InlineData("for (a, b, c in 0..3) { }")]
    public void SeveralNamesWhereTheTreeShowsThemWrongAreFlet1473(string source)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);

        Assert.Equal(new[] { "FLET1473" }, tree.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void ThreeNamesOverAMapCompileToTheParserErrorAlone()
    {
        FletCompilationResult compilation = Compile("Map<String, Int> m = {a: 1};\nfor (a, b, c in m) { print(a); }");

        Assert.Equal(new[] { "FLET1473" }, compilation.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void AMissingSecondNameIsAParseError()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (k, in scores) { }");

        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1103");
    }

    // ------------------------------------------------------------------------------------------------ checking

    [Theory]
    [InlineData("Map<String, Int> m = {a: 1};", "String s = k; Int n = v;")]
    [InlineData("var m = SortedMap<Int, String>();", "Int n = k; String s = v;")]
    [InlineData("var m = PersistentMap<String, Float>();", "String s = k; Float f = v;")]
    [InlineData("Map<String, List<Int>> m = {a: [1]};", "String s = k; Int first = v[0];")]
    public void BothNamesAreTypedFromTheMap(string declaration, string body)
    {
        FletCompilationResult compilation = Compile($"{declaration}\nfor (k, v in m) {{ {body} }}");

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Theory]
    [InlineData("Map<String, Int> m = {a: 1};", "String s = v;")]
    [InlineData("Map<String, Int> m = {a: 1};", "Int n = k;")]
    [InlineData("var m = SortedMap<Int, String>();", "Int n = v;")]
    [InlineData("var m = PersistentMap<String, Float>();", "Bool b = v;")]
    public void AValueUsedAsAnotherTypeIsATypeError(string declaration, string body)
    {
        FletCompilationResult compilation = Compile($"{declaration}\nfor (k, v in m) {{ {body} }}");

        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Theory]
    [InlineData("List<Int> c = [1, 2];", "List<Int>")]
    [InlineData("var c = Set<Int>();", "Set<Int>")]
    [InlineData("var c = Deque<String>();", "Deque<String>")]
    [InlineData("var c = SortedSet<Int>();", "SortedSet<Int>")]
    [InlineData("var c = PersistentList<Int>();", "PersistentList<Int>")]
    public void TwoNamesOverACollectionOfItemsAreFlet1473(string declaration, string shown)
    {
        FletCompilationResult compilation = Compile($"{declaration}\nfor (a, b in c) {{ print(a, b); }}");

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1473", diagnostic.Code);
        Assert.Contains($"'{shown}' yields one item per step", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoNamesOverAValueThatIsNotIterableAreOnlyFlet1219()
    {
        FletCompilationResult compilation = Compile("for (a, b in 42) { print(a, b); }");

        Assert.Equal(new[] { "FLET1219" }, compilation.Diagnostics.Select(diagnostic => diagnostic.Code));
    }

    [Fact]
    public void TwoNamesOverAListInALoopThatAwaitsAreFlet1473()
    {
        FletCompilationResult compilation = Compile("""
            fun later(value): Future<Any> { return Future.resolved(value); }
            fun f(xs: List<Int>) {
                for (a, b in xs) { await later(a); }
            }
            """);

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1473");
    }

    [Fact]
    public void AKeyValueLoopIsAllowedInARealTimeCallback()
    {
        FletCompilationResult compilation = CollectionTypeTests.CompileWithGame("""
            Map<String, Int> values = {a: 1, b: 2};
            on game.update(dt) {
                for (key, value in values) {
                    var current = value + key.length;
                }
            }
            """);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    // ------------------------------------------------------------------------------------- the VM and the IL tier

    [Fact]
    public void AMapYieldsItsEntriesInInsertionOrder()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            Map<String, Int> scores = {a: 1, b: 2, c: 3, d: 4};
            scores.remove("b");
            scores.set("e", 5);
            scores.remove("a");
            scores["c"] = 30;
            scores.set("a", 6);
            var total = 0;
            for (name, score in scores) {
                print(name, score);
                total = total + score;
            }
            print(total);
            """, "c 30\nd 4\ne 5\na 6\n45\n");
    }

    [Fact]
    public void ASortedMapYieldsItsEntriesInKeyOrderAndAPersistentMapAllOfThem()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            var timeline = SortedMap<Int, String>();
            for (i in 0..200) { timeline[(i * 37) % 211] = "e" + str(i); }
            var previous = -1;
            var ordered = true;
            var letters = 0;
            for (time, what in timeline) {
                ordered = ordered && time > previous;
                previous = time;
                letters = letters + what.length;
            }
            print(timeline.length, ordered, letters);
            var prices = PersistentMap<String, Int>();
            for (i in 0..50) { prices = prices.set("item" + str(i), i); }
            var sum = 0;
            var lengths = 0;
            for (item, price in prices) {
                sum = sum + price;
                lengths = lengths + item.length;
            }
            print(sum, lengths);
            """, "200 true 690\n1225 290\n");
    }

    [Fact]
    public void AMapWhoseTypeIsNotKnownYieldsItsEntriesToo()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            Map loose = {frog: 1, toad: "two"};
            for (key, value in loose) { print(key, value); }
            fun show(map) {
                for (key, value in map) { print("shown", key, value); }
            }
            show({newt: 3.5});
            show([1, 2]);
            """, "frog 1\ntoad two\nshown newt 3.5\n", "FLET2503");
    }

    [Fact]
    public void BreakContinueAndRecordValuesBehaveAsInAnyLoop()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            record Point { x: Int, y: Int }
            Map<String, Point> points = {a: Point(x: 1, y: 2), b: Point(x: 3, y: 4), c: Point(x: 5, y: 6)};
            for (name, point in points) {
                if (name == "a") { continue; }
                print(name, point.x + point.y);
                if (point.x == 3) { break; }
            }
            """, "b 7\n");
    }

    [Fact]
    public void ChangingTheMapDuringIterationIsFlet2504()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            Map<String, Int> stock = {apples: 1, pears: 2};
            for (fruit, count in stock) {
                print(fruit, count);
                stock[fruit] = count + 1;
            }
            """, "apples 1\n", "FLET2504");
    }

    [Fact]
    public void EachIterationHasItsOwnKeyAndValueForClosures()
    {
        CollectionTypeTests.AssertSameOnVmAndIl("""
            Map<String, Int> scores = {frog: 1, toad: 2};
            List<fun(): String> later = [];
            for (name, score in scores) {
                later.add(fun(): String => name + "=" + str(score));
            }
            for (f in later) { print(f()); }
            """, "frog=1\ntoad=2\n");
    }

    [Fact]
    public void AKeyValueLoopThatAwaitsRunsAsTheOrdinaryLoopDoes()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun later(value): Future<Any> { return Future.resolved(value); }
            fun show(label, future) { future.then(fun(result) { print(label, result); }); }
            fun describe(scores: Map<String, Int>): String {
                var text = "";
                for (name, score in scores) {
                    Int doubled = await later(score * 2);
                    text = text + name + str(doubled);
                }
                return text;
            }
            show("described", describe({frog: 1, toad: 2}));
            """);

        Assert.Equal("described Ok(frog2toad4)\n", output);
    }

    [Fact]
    public void AKeyValueLoopAllocatesNothingPerIterationInTheVirtualMachine()
    {
        FletHost host = CollectionTypeTests.CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            Map<Int, Int> map = {};
            var sorted = SortedMap<Int, Int>();
            for (i in 0..64) {
                map[i * 7] = i;
                sorted[i * 11] = i;
            }
            fun churn(n: Int): Int {
                var total = 0;
                for (i in 0..n) {
                    for (key, value in map) { total = total + key + value; }
                    for (key, value in sorted) { total = total - key + value; }
                }
                return total;
            }
            """, "churn.flet").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletValue[] shortRun = [FletValue.FromInteger(100)];
        FletValue[] longRun = [FletValue.FromInteger(300)];
        FletExecutionOptions unbounded = new() { InstructionBudget = long.MaxValue };
        for (int warmup = 0; warmup < 3; warmup++)
        {
            Assert.True(vm.InvokeFunction("churn", shortRun, unbounded).IsSuccess);
            Assert.True(vm.InvokeFunction("churn", longRun, unbounded).IsSuccess);
        }

        long shortBytes = CollectionTypeTests.MeasureAllocatedBytes(() => vm.InvokeFunction("churn", shortRun, unbounded));
        long longBytes = CollectionTypeTests.MeasureAllocatedBytes(() => vm.InvokeFunction("churn", longRun, unbounded));
        Assert.Equal(shortBytes, longBytes);
    }

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "for-key-value.flet").Compile(new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build());

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
