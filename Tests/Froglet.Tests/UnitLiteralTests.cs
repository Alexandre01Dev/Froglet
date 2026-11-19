using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Lexing;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using System.IO;
using System.Globalization;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class UnitLiteralTests
{
    [Theory]
    [InlineData("1px", "px", UnitLiteralDimension.Length, 1d)]
    [InlineData("1em", "em", UnitLiteralDimension.Length, 1d)]
    [InlineData("1rem", "rem", UnitLiteralDimension.Length, 1d)]
    [InlineData("1vw", "vw", UnitLiteralDimension.Length, 1d)]
    [InlineData("1vh", "vh", UnitLiteralDimension.Length, 1d)]
    [InlineData("1%", "%", UnitLiteralDimension.Length, 1d)]
    [InlineData("1fr", "fr", UnitLiteralDimension.Length, 1d)]
    [InlineData("1ms", "ms", UnitLiteralDimension.Duration, 0.001d)]
    [InlineData("1s", "s", UnitLiteralDimension.Duration, 1d)]
    [InlineData("1min", "min", UnitLiteralDimension.Duration, 60d)]
    [InlineData("180deg", "deg", UnitLiteralDimension.Angle, Math.PI)]
    [InlineData("1.5rad", "rad", UnitLiteralDimension.Angle, 1.5d)]
    [InlineData("0.5turn", "turn", UnitLiteralDimension.Angle, Math.PI)]
    public void Lexer_PreservesUnitSpellingAndNormalizedValue(
        string source,
        string expectedUnit,
        UnitLiteralDimension expectedDimension,
        double expectedValue)
    {
        Lexer lexer = new(SourceText.From(source));
        SyntaxToken token = Assert.Single(lexer.LexAll(), item => item.Kind != SyntaxKind.EndOfFileToken);
        UnitLiteralTokenValue value = Assert.IsType<UnitLiteralTokenValue>(token.Value);

        Assert.Equal(SyntaxKind.UnitNumberToken, token.Kind);
        Assert.Equal(source, token.Text);
        Assert.Equal(expectedUnit, value.Unit);
        Assert.Equal(expectedDimension, value.Dimension);
        Assert.Equal(
            double.Parse(source[..^expectedUnit.Length], CultureInfo.InvariantCulture),
            value.OriginalValue);
        Assert.Equal(expectedValue, value.NormalizedValue, 12);
        Assert.Empty(lexer.Diagnostics);
    }

    [Fact]
    public void Parser_DoesNotTreatAnIdentifierSuffixAsPartOfANumericLiteral()
    {
        Lexer lexer = new(SourceText.From("12pxfoo"));
        SyntaxToken[] tokens = lexer.LexAll().Where(token => token.Kind != SyntaxKind.EndOfFileToken).ToArray();
        Assert.Equal([SyntaxKind.NumberToken, SyntaxKind.IdentifierToken], tokens.Select(token => token.Kind));

        FletCompilationResult compilation = FletCompilation.Create("var size = 12pxfoo;")
            .Compile(new FletHostBuilder().Build());
        Assert.False(compilation.IsSuccess);
    }

    [Fact]
    public void Lexer_RecognizesSignedAndFractionalUnitNumbersAsNumberThenUnaryMinus()
    {
        Lexer lexer = new(SourceText.From("-3s 1.5rem 50%"));
        SyntaxToken[] tokens = lexer.LexAll().Where(token => token.Kind != SyntaxKind.EndOfFileToken).ToArray();

        Assert.Equal(
            [SyntaxKind.MinusToken, SyntaxKind.UnitNumberToken, SyntaxKind.UnitNumberToken, SyntaxKind.UnitNumberToken],
            tokens.Select(token => token.Kind));
        Assert.Equal("3s", tokens[1].Text);
        Assert.Equal("1.5rem", tokens[2].Text);
    }

    [Theory]
    [InlineData("5 % 2", 1)]
    [InlineData("5%2", 1)]
    [InlineData("5%foo", 1)]
    [InlineData("5%(x)", 1)]
    public void Modulo_LookaheadAndWhitespaceKeepModuloSyntax(string expression, long expected)
    {
        string source = $"var foo = 2; var x = 2; var result = {expression};";
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue value));
        Assert.Equal(expected, value.AsInteger());
    }

    [Fact]
    public void Lexer_LeavesPercentAsModuloWhenItsLookaheadIsAnOperand()
    {
        string[] sources = ["5 % 2", "5%2", "5%foo", "5%(x)"];
        foreach (string source in sources)
        {
            Lexer lexer = new(SourceText.From(source));
            SyntaxKind[] kinds = lexer.LexAll().Select(token => token.Kind).ToArray();
            Assert.Contains(SyntaxKind.PercentToken, kinds);
            Assert.DoesNotContain(SyntaxKind.UnitNumberToken, kinds);
            Assert.Empty(lexer.Diagnostics);
        }
    }

    [Fact]
    public void Compiler_NormalizesDurationAndAngleAndPreservesLengthUnits()
    {
        const string source = """
            var milliseconds = 250ms;
            var seconds = 2s;
            var minutes = 0.5min;
            var degrees = 180deg;
            var radians = 1.25rad;
            var turns = 0.5turn;
            var negativeDuration = -3s;
            var negativeLength = -1.5rem;
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.Contains(compilation.Module!.Constants, value =>
            value.Kind == FletValueKind.Float && value.AsFloat() == 0.25);
        Assert.Contains(compilation.Module!.Constants, value =>
            value.Kind == FletValueKind.Length && value.AsLength() == new Length(1.5, LengthUnit.Rem));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        AssertFloat(vm, "milliseconds", 0.25);
        AssertFloat(vm, "seconds", 2);
        AssertFloat(vm, "minutes", 30);
        AssertFloat(vm, "degrees", Math.PI);
        AssertFloat(vm, "radians", 1.25);
        AssertFloat(vm, "turns", Math.PI);
        AssertFloat(vm, "negativeDuration", -3);
        Assert.True(vm.TryGetGlobal("negativeLength", out FletValue lengthValue));
        Assert.Equal(new Length(-1.5, LengthUnit.Rem), lengthValue.AsLength());
    }

    [Fact]
    public void Compiler_UsesDistinctStaticDurationAngleAndFloatTypes()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult valid = FletCompilation.Create(
            "Duration elapsed = 2s; Angle rotation = 90deg; Float scalar = 2.0;").Compile(host);

        Assert.True(valid.IsSuccess, FormatDiagnostics(valid));
        FletVirtualMachine vm = new(valid.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("elapsed", out FletValue elapsed));
        Assert.Equal(FletValueKind.Float, elapsed.Kind);
        Assert.Equal(2, elapsed.AsFloat());
        Assert.False(FletTypeFacts.IsTypeAssignableTo(FletTypeFacts.Duration, FletTypeFacts.Angle));
        Assert.False(FletTypeFacts.IsTypeAssignableTo(FletTypeFacts.Duration, FletTypeFacts.Float));
        Assert.True(FletTypeFacts.IsValueAssignableTo(elapsed, FletTypeFacts.Duration));

        FletCompilationResult invalid = FletCompilation.Create(
            "Duration elapsed = 2s; Angle rotation = 90deg; Float scalar = elapsed; " +
            "Angle wrongAngle = elapsed; Duration wrongDuration = rotation;").Compile(host);

        Assert.False(invalid.IsSuccess);
        Assert.Contains(invalid.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Fact]
    public void Arithmetic_SupportsSameUnitsAndScalingAndRejectsMismatches()
    {
        const string source = """
            var sum = 2px + 3px;
            var difference = 5em - 2em;
            var scaledLeft = 2rem * 3;
            var scaledRight = 3 * 2vw;
            var divided = 6vh / 2;
            var durationSum = 1s + 500ms;
            var durationScaled = 2s * 3;
            var durationDivided = 6s / 2;
            var angleSum = 90deg + 0.25turn;
            var angleScaled = 90deg * 2;
            var scalarAngle = 2 * 45deg;
            var angleDivided = 180deg / 2;
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertLength(vm, "sum", 5, LengthUnit.Px);
        AssertLength(vm, "difference", 3, LengthUnit.Em);
        AssertLength(vm, "scaledLeft", 6, LengthUnit.Rem);
        AssertLength(vm, "scaledRight", 6, LengthUnit.Vw);
        AssertLength(vm, "divided", 3, LengthUnit.Vh);
        AssertFloat(vm, "durationSum", 1.5);
        AssertFloat(vm, "durationScaled", 6);
        AssertFloat(vm, "durationDivided", 3);
        AssertFloat(vm, "angleSum", Math.PI);
        AssertFloat(vm, "angleScaled", Math.PI);
        AssertFloat(vm, "scalarAngle", Math.PI / 2);
        AssertFloat(vm, "angleDivided", Math.PI / 2);

        FletCompilationResult mismatches = FletCompilation.Create(
            "const Length pixels = 1px; const Length ems = 1em; var mixed = pixels + ems; " +
            "var invalidAdd = 1px + 2; var invalidProduct = 1px * 2em; " +
            "var crossDimension = 1s + 1rad;").Compile(host);

        Assert.False(mismatches.IsSuccess);
        Assert.Contains(mismatches.Diagnostics, diagnostic => diagnostic.Code == "FLET1246");
        Assert.Contains(mismatches.Diagnostics, diagnostic => diagnostic.Code == "FLET1247");

        FletCompilationResult dynamicUnits = FletCompilation.Create(
            "var pixels = 1px; var ems = 1em; var mixed = pixels + ems;").Compile(host);
        Assert.True(dynamicUnits.IsSuccess, FormatDiagnostics(dynamicUnits));
        FletExecutionResult dynamicExecution = new FletVirtualMachine(dynamicUnits.Module!, host).Execute();
        Assert.False(dynamicExecution.IsSuccess);
        Assert.Equal("FLET2001", dynamicExecution.Error?.Code);
    }

    [Fact]
    public void Length_ExposesItsValueAndUnitAsAnInlineStructValue()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(
            "Length defaultExtent; var extent = 12.5vw; var numericValue = extent.value; var unit = extent.unit;")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        AssertLength(vm, "defaultExtent", 0, LengthUnit.Px);
        AssertLength(vm, "extent", 12.5, LengthUnit.Vw);
        AssertFloat(vm, "numericValue", 12.5);
        Assert.True(vm.TryGetGlobal("unit", out FletValue unit));
        Assert.Equal(LengthUnit.Vw, unit.AsLengthUnit());
        Assert.Equal("LengthUnit", FletTypeFacts.GetTypeName(unit));
    }

    [Fact]
    public void UnitLiteralOverflowIsDiagnosedAndLengthArithmeticChecksRange()
    {
        Lexer overflowLexer = new(SourceText.From(new string('9', 400) + ".0min"));
        overflowLexer.LexAll();
        Assert.Contains(overflowLexer.Diagnostics, diagnostic => diagnostic.Code == "FLET1002");

        Lexer integerRangeLexer = new(SourceText.From("9223372036854775808px"));
        integerRangeLexer.LexAll();
        Assert.Contains(integerRangeLexer.Diagnostics, diagnostic => diagnostic.Code == "FLET1002");

        Lexer normalizedOverflowLexer = new(SourceText.From("1" + new string('0', 307) + ".0min"));
        normalizedOverflowLexer.LexAll();
        Assert.Contains(normalizedOverflowLexer.Diagnostics, diagnostic => diagnostic.Code == "FLET1002");

        string largeFiniteLiteral = "1" + new string('0', 307) + ".0px";
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(
            $"var large = {largeFiniteLiteral}; var overflow = large * 1000;").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2003", execution.Error?.Code);
    }

    [Fact]
    public void TypedIl_DynamicValueOperationsMatchVmLengthArithmetic()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(
            "fun add(left, right) { return left + right; }").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("add");
        Assert.True(il.IsSuccess, il.FailureReason);
        FletValue result = Assert.IsType<FletValue>(il.Function!.InvokeFletValues(
            FletValue.FromLength(new Length(2, LengthUnit.Vh)),
            FletValue.FromLength(new Length(3, LengthUnit.Vh))));
        Assert.Equal(new Length(5, LengthUnit.Vh), result.AsLength());
    }

    [Fact]
    public void TypedIl_LowersDimensionalConstantsAndAgreesWithTheVm()
    {
        const string source = """
            Length defaultExtent;
            var sum = 4px + 2px;
            var difference = 5em - 2em;
            var scaled = 1.5rem * 4;
            var scalarFirst = 2 * 3vw;
            var divided = 9vh / 3;
            var extent = 12.5vw;
            print(str(defaultExtent));
            print(str(sum));
            print(str(difference));
            print(str(scaled));
            print(str(scalarFirst));
            print(str(divided));
            print(str(extent.value));
            print(str(extent.unit));
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, FormatDiagnostics(vmCompilation));
        FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        AssertLength(vm, "sum", 6, LengthUnit.Px);
        AssertLength(vm, "scaled", 6, LengthUnit.Rem);
        AssertLength(vm, "divided", 3, LengthUnit.Vh);

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, FormatDiagnostics(ilCompilation));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();

        Assert.Equal(
            vmOutput.ToString().ReplaceLineEndings("\n"),
            ilOutput.ToString().ReplaceLineEndings("\n"));
        Assert.Contains("6px", ilOutput.ToString());
        Assert.Contains("vw", ilOutput.ToString());
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private static void AssertFloat(FletVirtualMachine vm, string name, double expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue value));
        Assert.Equal(FletValueKind.Float, value.Kind);
        Assert.Equal(expected, value.AsFloat(), 12);
    }

    private static void AssertLength(FletVirtualMachine vm, string name, double expectedValue, LengthUnit expectedUnit)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue value));
        Assert.Equal(new Length(expectedValue, expectedUnit), value.AsLength());
    }

    private static string FormatDiagnostics(FletCompilationResult compilation) =>
        string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
