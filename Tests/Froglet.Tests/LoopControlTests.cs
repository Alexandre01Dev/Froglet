using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class LoopControlTests
{
    [Fact]
    public void Parse_PreservesBreakAndContinueStatements()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            while (true) {
                continue;
                break;
            }
            """);

        Assert.Empty(tree.Diagnostics);
        WhileStatementSyntax statement = Assert.IsType<WhileStatementSyntax>(tree.Root.Statements[0]);
        BlockStatementSyntax body = statement.Body;
        Assert.IsType<ContinueStatementSyntax>(body.Statements[0]);
        Assert.IsType<BreakStatementSyntax>(body.Statements[1]);
    }

    [Fact]
    public void Execute_SupportsBreakAndContinueInWhileAndRangeLoops()
    {
        const string source = """
            var whileTotal = 0;
            var count = 0;
            while (count < 6) {
                count = count + 1;
                if (count == 2) {
                    continue;
                }
                if (count == 5) {
                    break;
                }
                whileTotal = whileTotal + count;
            }

            var rangeTotal = 0;
            for (i in 0..6) {
                if (i == 1) {
                    continue;
                }
                if (i == 4) {
                    break;
                }
                rangeTotal = rangeTotal + i;
            }
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "loop-control.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "whileTotal", FletValue.FromInteger(8));
        AssertGlobal(vm, "rangeTotal", FletValue.FromInteger(5));
    }

    [Fact]
    public void Execute_SupportsBreakAndContinueInCollectionLoops()
    {
        const string source = """
            List values = [1, 2, 3, 4];
            var total = 0;
            for (value in values) {
                if (value == 2) {
                    continue;
                }
                if (value == 4) {
                    break;
                }
                total = total + value;
            }
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation
            .Create(source, "collection-loop-control.flet")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "total", FletValue.FromInteger(4));
    }

    [Theory]
    [InlineData("break;", "FLET1222")]
    [InlineData("continue;", "FLET1223")]
    public void Compile_RejectsLoopControlOutsideLoops(string source, string expectedCode)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(CreateHost());

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal(expectedCode, diagnostic.Code);
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
