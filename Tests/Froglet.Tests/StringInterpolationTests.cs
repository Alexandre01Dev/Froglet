using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class StringInterpolationTests
{
    [Fact]
    public void Parse_BuildsAnInterpolatedStringExpressionWithTextAndExpressionParts()
    {
        SyntaxTree tree = SyntaxTree.Parse("var message = \"hello ${name}!\";");

        Assert.Empty(tree.Diagnostics);
        InterpolatedStringExpressionSyntax interpolation = Assert.IsType<InterpolatedStringExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]).Initializer);
        Assert.Collection(
            interpolation.Parts,
            part => Assert.Equal("hello ", Assert.IsType<InterpolatedStringTextPartSyntax>(part).Value),
            part => Assert.IsType<NameExpressionSyntax>(
                Assert.IsType<InterpolatedStringExpressionPartSyntax>(part).Expression),
            part => Assert.Equal("!", Assert.IsType<InterpolatedStringTextPartSyntax>(part).Value));
    }

    [Fact]
    public void Execute_InterpolatesValuesAndSupportsNestedStringsAndBraces()
    {
        const string source = """
            var name: String = "Frog";
            var nested = "hello ${name}";
            var value = "${{"outer": {"inner": 42}}["outer"]["inner"]} / ${nested}";
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "value", "42 / hello Frog");
    }

    [Fact]
    public void Execute_TreatsEscapedAndBareDollarSignsAsLiteralText()
    {
        const string source = """
            var number = 7;
            var value = "\$cash $ \${literal} ${number}";
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "value", "$cash $ ${literal} 7");
    }

    [Fact]
    public void Execute_UsesStandardDisplayConversionForNullAndNumbers()
    {
        const string source = """
            var maybe: String? = null;
            var value = "${maybe}|${42}|${2.5}|${true}";
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "value", "null|42|2.5|true");
    }

    [Fact]
    public void Il_ExecutesInterpolatedStringWithTheSameDisplayConversionAsVm()
    {
        const string source = "fun render(value: Any): String { return \"result=${value}\"; }";
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host)
            .CompileFunction("render");

        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        Func<FletValue, string> render = ilCompilation.Function!.CreateDelegate<Func<FletValue, string>>();
        Assert.Equal("result=12.5", render(FletValue.FromFloat(12.5)));
    }

    [Fact]
    public void Compile_ReportsAnEmptyInterpolation()
    {
        SyntaxTree tree = SyntaxTree.Parse("var value = \"${}\";");

        Assert.Equal("FLET1109", Assert.Single(tree.Diagnostics).Code);
    }

    [Fact]
    public void Compile_ReportsAnUnterminatedInterpolation()
    {
        SyntaxTree tree = SyntaxTree.Parse("var value = \"before ${value\";");

        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1006");
    }

    /// <summary>`var value = "${"${ ... 1 ... }"}";` with <paramref name="levels"/> interpolations, each inside the last.</summary>
    internal static string NestedInterpolations(int levels, bool closed = true) =>
        "var value = " + string.Concat(Enumerable.Repeat("\"${", levels)) + "1" +
        (closed ? string.Concat(Enumerable.Repeat("}\"", levels)) : string.Empty) + ";";

    [Fact]
    public void Parse_AcceptsInterpolationsNestedToTheLimit()
    {
        SyntaxTree tree = SyntaxTree.Parse(NestedInterpolations(Lexing.Lexer.MaxInterpolationDepth));

        Assert.Empty(tree.Diagnostics);
    }

    [Fact]
    public void Parse_ReportsInterpolationsNestedPastTheLimit()
    {
        SyntaxTree tree = SyntaxTree.Parse(NestedInterpolations(Lexing.Lexer.MaxInterpolationDepth + 1));

        Assert.Single(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1007");
    }

    /// <summary>
    /// Each nested interpolation was lexed by a lexer called from the one around it, so a string nesting deep enough
    /// overflowed the stack and killed the process (a DoS on any input lexed, a package's manifest included). Before
    /// the limit, this test crashed the test host.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Parse_ReportsADeeplyNestedInterpolationInsteadOfOverflowingTheStack(bool closed)
    {
        SyntaxTree tree = SyntaxTree.Parse(NestedInterpolations(100_000, closed));

        Assert.Contains(tree.Diagnostics, diagnostic => diagnostic.Code == "FLET1007");
    }

    [Fact]
    public void Execute_PreservesExistingStringEscapes()
    {
        const string source = "var value = \"line\\nquote\\\"slash\\\\\";";
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "value", "line\nquote\"slash\\");
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, string expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue value));
        Assert.Equal(FletValue.FromString(expected), value);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
