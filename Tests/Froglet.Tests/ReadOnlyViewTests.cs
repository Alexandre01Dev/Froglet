using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary><c>ReadList&lt;T&gt;</c> and <c>ReadMap&lt;K, V&gt;</c> read-only views (phase A7).</summary>
public sealed class ReadOnlyViewTests
{
    [Fact]
    public void Views_ReadLikeTheirCollectionAndSeeItsLaterChangesOnBothBackends()
    {
        const string source = """
            fun total(values: ReadList<Int>): Int {
                var sum = 0;
                for (value in values) {
                    sum += value;
                }
                return sum;
            }
            fun describe(scores: ReadMap<String, Int>): String {
                var text = "";
                for (name in scores) {
                    text = text + name + "=" + str(scores[name]) + " ";
                }
                return text + str(scores.get("zed", -1)) + " " + str(scores.containsKey("ada"));
            }
            var numbers = [1, 2, 3];
            ReadList<Int> view = numbers;
            numbers.add(4);
            var copy = view[1:3];
            copy.add(9);
            Map<String, Int> scores = { ada: 3, bob: 5 };
            ReadList<Int> empty;
            print(str(total(view)));
            print(str(view.length) + " " + str(view[-1]) + " " + str(view.contains(2)) + " " + str(view.indexOf(3)));
            print(str(copy));
            print(str(numbers));
            print(describe(scores));
            print(str(empty.length));
            """;

        AssertBothBackendsPrint(source, "10\n4 4 true 2\n[2, 3, 9]\n[1, 2, 3, 4]\nada=3 bob=5 -1 true\n0\n");
    }

    [Fact]
    public void Views_AreCovariantWhereThatIsSound()
    {
        const string source = """
            enum Tree<T> { Leaf(T), Empty }
            fun largest(values: ReadList<Number>): Number {
                Number best = 0;
                for (value in values) {
                    if (value > best) {
                        best = value;
                    }
                }
                return best;
            }
            var ints = [3, 9, 4];
            ReadList<Number> widened = ints;
            ReadMap<String, Number> prices = { tea: 2, cake: 5 };
            ReadList<Tree<Number>> trees = [Tree.Leaf(1), Tree.Empty];
            ReadList<Int?> optional = ints;
            print(str(largest(ints)));
            print(str(widened.length + prices.length + trees.length + optional.length));
            """;

        AssertBothBackendsPrint(source, "9\n10\n");
        Assert.Contains("FLET1215", CompileErrors("""
            ReadList<Number> wide = [1.5];
            ReadList<Int> narrow = wide;
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            Map<Int, Int> counts = { };
            ReadMap<Number, Int> keys = counts;
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            ReadList<Int?> maybe = [1, null];
            ReadList<Int> sure = maybe;
            """));
    }

    [Theory]
    [InlineData("view.add(4);")]
    [InlineData("view.removeAt(0);")]
    [InlineData("view.clear();")]
    [InlineData("view.pop();")]
    [InlineData("view[0] = 5;")]
    [InlineData("view[0] += 5;")]
    [InlineData("maybe?.add(4);")]
    [InlineData("scores.set(\"cat\", 1);")]
    [InlineData("scores.remove(\"ada\");")]
    [InlineData("scores.clear();")]
    [InlineData("scores[\"ada\"] = 7;")]
    public void Views_RefuseMutationStatically(string mutation)
    {
        AssertOnlyError($$"""
            var numbers = [1, 2, 3];
            ReadList<Int> view = numbers;
            ReadList<Int>? maybe = numbers;
            ReadMap<String, Int> scores = { ada: 3 };
            {{mutation}}
            """, "FLET1289");
    }

    [Fact]
    public void Views_RefuseRefElementsAndConversionBackToTheMutableCollection()
    {
        AssertOnlyError("""
            fun bump(ref value: Int) { value += 1; }
            ReadList<Int> view = [1];
            bump(ref view[0]);
            """, "FLET1289");
        Assert.Contains("FLET1215", CompileErrors("""
            ReadList<Int> view = [1];
            List<Int> back = view;
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            ReadList<Int> view = [1];
            List raw = view;
            """));
        Assert.Contains("FLET1216", CompileErrors("""
            fun grow(values: List<Int>) { values.add(1); }
            ReadList<Int> view = [1];
            grow(view);
            """));
        Assert.Contains("FLET1215", CompileErrors("""
            ReadMap<String, Int> view = { a: 1 };
            Map<String, Int> back = view;
            """));
        Assert.Contains("FLET1225", CompileErrors("fun take(values: ReadList): Int { return 0; }"));
        Assert.Contains("FLET1225", CompileErrors("fun take(values: ReadMap<String>): Int { return 0; }"));
    }

    [Fact]
    public void ErasedViews_CheckOnlyTheCollectionKindAtDynamicBoundariesLikeARawCollection()
    {
        const string accepted = """
            fun count(values: ReadList<Int>): Int { return values.length; }
            fun pick(): Any { return ["a", "b"]; }
            print(str(count(pick())));
            """;
        AssertBothBackendsPrint(accepted, "2\n");

        (string? vmCode, string ilFailure) view = RunRefused("""
            fun count(values: ReadList<Int>): Int { return values.length; }
            fun pick(): Any { return 5; }
            var broken = count(pick());
            """);
        (string? vmCode, string ilFailure) raw = RunRefused("""
            fun count(values: List): Int { return values.length; }
            fun pick(): Any { return 5; }
            var broken = count(pick());
            """);
        Assert.Equal("FLET2005", view.vmCode);
        Assert.Equal(raw.vmCode, view.vmCode);
        Assert.Equal(raw.ilFailure, view.ilFailure);
    }

    private static (string? VmCode, string IlFailure) RunRefused(string source)
    {
        FletCompilationResult compilation = Compile(source);
        FletHost host = CreateHost(TextWriter.Null);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult vmResult = vm.Execute();
        Assert.False(vmResult.IsSuccess);

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        return (vmResult.Error?.Code, (failure.InnerException ?? failure).Message);
    }
}
