using Froglet.Compilation;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Iterator chains (FROGLET_SPEC.md §8.1): what a real-time callback may chain, and the in-place terminals'
/// diagnostics. Their output on every tier is the corpus's iter-* programs.
/// </summary>
public sealed class IteratorChainTests
{
    private static FletCompilationResult Compile(string source)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new TestGameFletModule(), exposeGlobally: true).Build();
        return FletCompilation.Create(source).Compile(host);
    }

    [Fact]
    public void ARealTimeCallbackMayFoldAChainOfInlineLambdas()
    {
        FletCompilationResult result = Compile("""
            List<Int> xs = [1, 2, 3, 4, 5, 6];
            on game.update(dt) {
                Int total = xs.filter(x -> x % 2 == 0).map(x -> x * x).sum();
                Bool any = xs.enumerate().any((i, x) -> i == x);
                xs.forEach(ref x -> x += 1);
                xs.retain(x -> x < 100);
            }
            """);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
    }

    [Theory]
    [InlineData("List<Int> ys = xs.map(x -> x + 1).collect();")]
    [InlineData("List<Int> ys = xs.filter(x -> x > 1).toList();")]
    [InlineData("Int n = xs.flatMap(x -> [x, x]).count();")]
    [InlineData("fun(Int): Bool keep = fun(x: Int): Bool => x > 1; Int n = xs.filter(keep).count();")]
    public void ARealTimeCallbackMayNotAllocateOrCallAFunctionValue(string statement)
    {
        FletCompilationResult result = Compile($$"""
            List<Int> xs = [1, 2, 3];
            on game.update(dt) {
                {{statement}}
            }
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET5004");
    }

    [Theory]
    [InlineData("ReadList<Int> view = xs; view.retain(x -> x > 1);", "FLET1352")]
    [InlineData("xs.map(x -> x + 1).forEach(ref x -> x += 1);", "FLET1352")]
    [InlineData("xs.filter(x -> x > 1).replaceAll(x -> x * 2);", "FLET1352")]
    [InlineData("Map<String, Int> m = {}; m.retain((k, v) -> v > 1);", "FLET1352")]
    [InlineData("Int n = xs.map(ref x -> x + 1).sum();", "FLET1353")]
    [InlineData("xs.replaceAll(x -> \"text\");", "FLET1215")]
    public void AnInPlaceTerminalRefusesWhatItCannotChange(string statement, string code)
    {
        FletCompilationResult result = Compile($$"""
            List<Int> xs = [1, 2, 3];
            {{statement}}
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == code);
    }

    [Fact]
    public void ARefChainParameterMayNotBeCaptured()
    {
        FletCompilationResult result = Compile("""
            List<Int> xs = [1, 2, 3];
            xs.forEach(ref x -> { var f = fun(): Int => x; x = f(); });
            """);
        Assert.Contains(result.Diagnostics, d => d.Code is "FLET1287" or "FLET1353");
    }
}
