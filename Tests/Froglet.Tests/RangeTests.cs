using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class RangeTests
{
    [Fact]
    public void Parse_PreservesRangeBoundsAndStep()
    {
        SyntaxTree tree = SyntaxTree.Parse("for (i in 0..items.length step 2) { print(i); }");

        Assert.Empty(tree.Diagnostics);
        ForStatementSyntax statement = Assert.IsType<ForStatementSyntax>(tree.Root.Statements[0]);
        RangeExpressionSyntax range = Assert.IsType<RangeExpressionSyntax>(statement.Collection);
        Assert.Equal(0L, Assert.IsType<LiteralExpressionSyntax>(range.Start).Value);
        Assert.IsType<MemberAccessExpressionSyntax>(range.End);
        Assert.Equal("step", range.StepToken?.Text);
        Assert.Equal(2L, Assert.IsType<LiteralExpressionSyntax>(range.Step).Value);
    }

    [Fact]
    public void Execute_IteratesLengthAndExplicitSteps()
    {
        const string source = """
            List items = ["frog", "toad"];
            for (i in 0..items.length) {
                print("item", i, items[i]);
            }
            for (i in 1..6 step 2) {
                print("up", i);
            }
            for (i in 5..0 step -2) {
                print("down", i);
            }
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, "ranges.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        const string expected = "item 0 frog\nitem 1 toad\nup 1\nup 3\nup 5\ndown 5\ndown 3\ndown 1\n";
        Assert.Equal(expected.ReplaceLineEndings(), output.ToString());
    }

    [Fact]
    public void Execute_EvaluatesRangeBoundsOnce()
    {
        const string source = """
            var calls = 0;
            fun limit(): Int {
                calls = calls + 1;
                return 4;
            }
            var total = 0;
            for (i in 0..limit()) {
                total = total + i;
            }
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source, "range-bound.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "calls", FletValue.FromInteger(1));
        AssertGlobal(vm, "total", FletValue.FromInteger(6));
    }

    [Theory]
    [InlineData("for (i in 0.5..3) { }", "FLET1220")]
    [InlineData("for (i in 0..3.5) { }", "FLET1220")]
    [InlineData("for (i in 0..3 step 1.5) { }", "FLET1220")]
    [InlineData("for (i in 0..3 step 0) { }", "FLET1221")]
    public void Compile_RejectsInvalidStaticRanges(string source, string expectedCode)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost(TextWriter.Null));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal(expectedCode, diagnostic.Code);
    }

    [Theory]
    [InlineData("run(3, 0);", "FLET2505")]
    [InlineData("run(\"three\", 1);", "FLET2005")]
    public void Execute_RejectsInvalidDynamicRanges(string invocation, string expectedCode)
    {
        string source = $$"""
            fun run(end, step) {
                for (i in 0..end step step) { }
            }
            {{invocation}}
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal(expectedCode, execution.Error?.Code);
    }

    [Fact]
    public void Compile_AllowsPreallocatedLengthRangesInRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            List values = [1, 2, 3];
            on game.update(dt) {
                for (i in 0..values.length) {
                    var current = values[i];
                }
            }
            """).Compile(CreateHost(TextWriter.Null));

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new TestGameFletModule())
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
