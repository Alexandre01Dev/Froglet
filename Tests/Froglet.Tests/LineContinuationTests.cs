using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A line break where the grammar still needs a token — after a binary operator, after a call's '(' and around
/// the ',' between its arguments — continues the statement instead of ending it.
/// </summary>
public sealed partial class LineContinuationTests
{
    [Theory]
    [InlineData("""
        Int total = 1 +
            2 *
            3;
        String text = "frog" +
            "let";
        Bool both = true &&
            false;
        print(total, text, both);
        """, "7 froglet false")]
    [InlineData("""
        fun add(a: Int, b: Int, c: Int): Int { return a + b + c; }
        Int positional = add(
            1,
            2,
            3
        );
        Int named = add(a: 10,
            b: 20,
            c: 30);
        print(positional, named);
        """, "6 60")]
    [InlineData("""
        String page = "<p>" +
            str(1 +
                2) +
            "</p>";
        print(
            page
        );
        """, "<p>3</p>")]
    [InlineData("""
        fun apply(f: fun(Int): Int, x: Int): Int { return f(x); }
        print(apply(
            fun(x: Int): Int {
                Int doubled = x * 2;
                return doubled + 1;
            },
            4
        ));
        """, "9")]
    [InlineData("""
        event scored(points: Int, by: String);
        on scored(points, by) { print(points, by); }
        emit scored(
            3,
            "frog"
        );
        """, "3 frog")]
    public void ContinuedLines_ParseAndRunTheSameOnTheVmAndIl(string source, string expected)
    {
        Assert.Equal(expected + Environment.NewLine, RunOnVm(source));
        Assert.Equal(expected + Environment.NewLine, RunOnIl(source));
    }

    [Fact]
    public void ALineStartingWithAnOperator_IsAStatementOfItsOwn()
    {
        const string source = """
            var x = 1
            -2
            print(x)
            """;

        Assert.Equal("1" + Environment.NewLine, RunOnVm(source));
    }

    [Fact]
    public void AnUnclosedCall_IsStillReportedOnItsOwnLine()
    {
        const string source = """
            print(1, 2
            print(3);
            """;
        FletCompilationResult compilation = FletCompilation.Create(source, "unclosed.flet")
            .Compile(CreateHost(TextWriter.Null));

        Assert.False(compilation.IsSuccess);
        string first = compilation.Diagnostics.First().ToString();
        Assert.Matches(UnclosedCallDiagnostic(), first);
    }

    private static string RunOnVm(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return output.ToString();
    }

    private static string RunOnIl(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        return output.ToString();
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    [GeneratedRegex(@"unclosed\.flet:1:\d+ FLET1103: Expected CloseParenthesisToken")]
    private static partial Regex UnclosedCallDiagnostic();
}
