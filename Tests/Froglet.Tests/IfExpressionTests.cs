using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class IfExpressionTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    [Fact]
    public void Parse_DistinguishesBlocksFromExpressionsAndBindsElseToTheNearestIf()
    {
        const string source = """
            if (true)
            { 1; }
            else if (false) { 2; }
            if (true) 3 else 4;
            var value = if (true) if (false) 5 else 6 else 7;
            """;
        SyntaxTree tree = SyntaxTree.Parse(source);

        Assert.Empty(tree.Diagnostics);
        Assert.IsType<IfStatementSyntax>(Assert.IsType<IfStatementSyntax>(tree.Root.Statements[0]).ElseStatement);
        Assert.IsType<IfExpressionSyntax>(Assert.IsType<ExpressionStatementSyntax>(tree.Root.Statements[1]).Expression);
        IfExpressionSyntax conditional = Assert.IsType<IfExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]).Initializer);
        IfExpressionSyntax inner = Assert.IsType<IfExpressionSyntax>(conditional.ThenExpression);
        Assert.Equal(6L, Assert.IsType<LiteralExpressionSyntax>(inner.ElseExpression).Value);
        Assert.Equal(7L, Assert.IsType<LiteralExpressionSyntax>(conditional.ElseExpression).Value);
        Assert.Equal(SyntaxKind.ElseKeyword, conditional.ElseKeyword.Kind);
        Assert.Contains(inner.Condition, conditional.DescendantsAndSelf());
    }

    [Fact]
    public void Execute_UsesConditionalValuesInReturnInitializerNamedArgumentMapAndInterpolation()
    {
        const string source = """
            fun choose(flag: Bool): Int {
                return if (flag) 11 else if (true) 22 else 33;
            }
            fun add(a: Int, b: Int): Int { return a + b; }
            var initializer = if (true) choose(true) else choose(false);
            var argument = add(10, b: if (false) choose(true) else choose(false));
            var map = if (true) {count: 9} else {count: 1};
            var mapped = map["count"];
            var message = "result=${if (false) 3 else 4}";
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "initializer", FletValue.FromInteger(11));
        AssertGlobal(vm, "argument", FletValue.FromInteger(32));
        AssertGlobal(vm, "mapped", FletValue.FromInteger(9));
        AssertGlobal(vm, "message", FletValue.FromString("result=4"));
    }

    [Fact]
    public void Execute_AcceptsMultilineClausesAndPreservesGradualTruthiness()
    {
        const string source = """
            var present = if (
                2
            )
                6 +
                    7
            else
                22
            var absent = if (
                true &&
                    false
            ) 22
            else 44
            var empty = if ("") 100 else 200
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "present", FletValue.FromInteger(13));
        AssertGlobal(vm, "absent", FletValue.FromInteger(44));
        AssertGlobal(vm, "empty", FletValue.FromInteger(200));
    }

    [Fact]
    public void Execute_EvaluatesConditionOnceAndOnlyTheSelectedBranch()
    {
        const string source = """
            var trace = 0;
            fun test(flag: Bool): Bool { trace = trace * 10 + 1; return flag; }
            fun mark(digit: Int): Int { trace = trace * 10 + digit; return digit; }
            var first = if (test(true)) mark(2) else mark(3);
            var second = if (test(false)) mark(2) else mark(3);
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "trace", FletValue.FromInteger(1213));
        AssertGlobal(vm, "first", FletValue.FromInteger(2));
        AssertGlobal(vm, "second", FletValue.FromInteger(3));
    }

    [Fact]
    public void Execute_InfersNullableBranchesAndRefinesThenValues()
    {
        const string source = """
            Int? present = if (true) 5 else null;
            Int absentValue = (if (false) 5 else null) ?? 9;
            Int presentValue = if (present != null) present else 9;
            Int bound = if (present is Int item) item + 1 else 0;
            var nonNull = if (true) 4 else throw Error("unused");
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "absentValue", FletValue.FromInteger(9));
        AssertGlobal(vm, "presentValue", FletValue.FromInteger(5));
        AssertGlobal(vm, "bound", FletValue.FromInteger(6));
        AssertGlobal(vm, "nonNull", FletValue.FromInteger(4));
    }

    [Theory]
    [InlineData("1", "\"wrong\"", "Int", "String")]
    [InlineData("true", "[1]", "Bool", "List<Int>")]
    [InlineData("\"wrong\"", "1", "String", "Int")]
    public void Compile_ReportsIncompatibleBranchesEvenWhenOneIsUnreachable(
        string thenValue, string elseValue, string thenType, string elseType)
    {
        FletCompilationResult result = FletCompilation.Create($"var x = if (true) {thenValue} else {elseValue};")
            .Compile(Host);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1299", diagnostic.Code);
        Assert.Contains($"'{thenType}' and '{elseType}'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Null(result.Module);
    }

    [Fact]
    public void Compile_ChecksBothBranchBodiesEvenWhenTheConditionIsConstant()
    {
        const string source = "var x = if (false) missingLeft else missingRight;";
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);

        Assert.Collection(result.Diagnostics,
            diagnostic => Assert.Contains("missingLeft", diagnostic.Message, StringComparison.Ordinal),
            diagnostic => Assert.Contains("missingRight", diagnostic.Message, StringComparison.Ordinal));
        Assert.Null(result.Module);
    }

    [Fact]
    public void Parse_MissingElseDoesNotConsumeTheFollowingStatement()
    {
        SyntaxTree tree = SyntaxTree.Parse("var x = if (true) 1\nvar y = 2;");

        Diagnostic diagnostic = Assert.Single(tree.Diagnostics);
        Assert.Equal("FLET1110", diagnostic.Code);
        Assert.Contains("requires an 'else' branch", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(2, tree.Root.Statements.Count);
    }

    [Theory]
    [InlineData("var x = if () 1 else 2;", "FLET1102")]
    [InlineData("var x = if (true 1 else 2;", "FLET1103")]
    [InlineData("var x = if (true) else 2;", "FLET1102")]
    [InlineData("var x = if (true) 1 else;", "FLET1102")]
    public void Parse_ReportsMalformedConditionalParts(string source, string code)
    {
        SyntaxTree tree = SyntaxTree.Parse(source);

        Assert.Equal(code, Assert.Single(tree.Diagnostics).Code);
    }

    [Theory]
    [InlineData("1", "Int")]
    [InlineData("null", "Null")]
    [InlineData("value", "Bool?")]
    public void Compile_RequiresBoolConditionsInStrictSource(string condition, string type)
    {
        FletCompilationResult result = FletCompilation.Create(
            $"strict; Bool? value = null; var result = if ({condition}) 2 else 3;").Compile(Host);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1801", diagnostic.Code);
        Assert.Contains($"'{type}'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Null(result.Module);
    }

    [Fact]
    public void Compile_ValidatesBothBranchesForRealTimeSafety()
    {
        FletHost host = new FletHostBuilder().AddModule(new TestGameFletModule()).Build();
        const string source = "on game.update(dt) { var values = if (true) [1] else [2]; }";
        FletCompilationResult result = FletCompilation.Create(source).Compile(host);

        Assert.False(result.IsSuccess);
        Assert.Equal(2, result.Diagnostics.Count);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal("FLET5004", diagnostic.Code));
    }

    [Theory]
    [InlineData(true, 13)]
    [InlineData(false, 23)]
    public void Il_ProducesTheSameValueAsVmForBothPaths(bool flag, long expected)
    {
        const string source = """
            strict;
            fun pick(flag: Bool): Int { return 3 + (if (flag) 10 else 20); }
            """;
        FletCompilationResult compilation = Compile(source);
        using FletVirtualMachine vm = StartVm(compilation);
        FletExecutionResult vmResult = vm.InvokeFunction("pick", [FletValue.FromBoolean(flag)]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");

        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, vmResult.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<bool, long>>()(flag));
    }

    [Theory]
    [InlineData(true, 1.5)]
    [InlineData(false, 1.75)]
    public void Il_WidensIntegerBranchesBeforeTheJoinedValueIsUsed(bool flag, double expected)
    {
        const string source = "fun divide(flag: Bool): Float { return (if (flag) 3 else 3.5) / 2; }";
        FletCompilationResult compilation = Compile(source);
        using FletVirtualMachine vm = StartVm(compilation);
        FletExecutionResult vmResult = vm.InvokeFunction("divide", [FletValue.FromBoolean(flag)]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("divide");

        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, vmResult.Value.AsFloat());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<bool, double>>()(flag));
    }

    [Fact]
    public void Il_JoinsAnIntAndNullFromAnIfExpressionAsTheVirtualMachineDoes()
    {
        // The branches leave an Int and a null, which the IL holds differently; both edges into the join convert.
        const string source = "fun pick(flag: Bool): Int? { return if (flag) 7 else null; }";
        FletCompilationResult compilation = Compile(source);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");

        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Assert.Equal(FletValue.FromInteger(7), AsValue(il.Function!.Invoke(true)));
        Assert.Equal(FletValue.Null, AsValue(il.Function!.Invoke(false)));
        using FletVirtualMachine vm = StartVm(compilation);
        Assert.Equal(FletValue.FromInteger(7), vm.InvokeFunction("pick", [FletValue.True]).Value);
        Assert.Equal(FletValue.Null, vm.InvokeFunction("pick", [FletValue.False]).Value);
    }

    private static FletValue AsValue(object? result) => result switch
    {
        FletValue value => value,
        long integer => FletValue.FromInteger(integer),
        null => FletValue.Null,
        _ => throw new InvalidOperationException($"Unexpected IL result {result.GetType()}.")
    };

    [Fact]
    public void CompileAndExecute_CoalescingEvaluatesLeftOnceAndFallsBackOnlyOnNull()
    {
        const string source = """
            var trace = 0;
            fun left(value: Int?): Int? { trace = trace * 10 + 1; return value; }
            fun fallback(): Int { trace = trace * 10 + 2; return 7; }
            Int present = left(0) ?? fallback();
            Int absent = left(null) ?? fallback();
            Bool? off = false;
            Bool preserved = off ?? true;
            var literal = null ?? false;
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "trace", FletValue.FromInteger(112));
        AssertGlobal(vm, "present", FletValue.FromInteger(0));
        AssertGlobal(vm, "absent", FletValue.FromInteger(7));
        AssertGlobal(vm, "preserved", FletValue.False);
        AssertGlobal(vm, "literal", FletValue.False);
    }

    [Fact]
    public void CompileAndExecute_CoalescingPreservesNullabilityUntilTheFallbackIsNonNull()
    {
        const string source = """
            Int? missing = null;
            Int? maybe = null;
            var stillNullable = missing ?? maybe;
            var alsoNullable = missing ?? null;
            Int inferred = (missing ?? maybe) ?? 7;
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));
        FletCompilationResult invalid = FletCompilation.Create(source + "\nInt bad = missing ?? maybe;").Compile(Host);
        FletCompilationResult redundant = FletCompilation.Create(source + "\nvar bad = (missing ?? 7) ?? 8;")
            .Compile(Host);

        AssertGlobal(vm, "stillNullable", FletValue.Null);
        AssertGlobal(vm, "alsoNullable", FletValue.Null);
        AssertGlobal(vm, "inferred", FletValue.FromInteger(7));
        Assert.Equal("FLET1215", Assert.Single(invalid.Diagnostics).Code);
        Assert.Equal("FLET1236", Assert.Single(redundant.Diagnostics).Code);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 7)]
    public void Il_CoalescingMatchesVmForNullableAndNonNullValues(bool present, long expected)
    {
        const string source = "fun pick(value: Int?, fallback: Int?): Int { return value ?? fallback ?? 7; }";
        FletCompilationResult compilation = Compile(source);
        FletValue value = present ? FletValue.FromInteger(0) : FletValue.Null;
        using FletVirtualMachine vm = StartVm(compilation);
        FletExecutionResult vmResult = vm.InvokeFunction("pick", [value, FletValue.Null]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");

        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, vmResult.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<FletValue, FletValue, long>>()(value, FletValue.Null));
    }

    [Fact]
    public void CompileAndExecute_CoalescingDoesNotInferTheFallbackTypeForADynamicLeftValue()
    {
        const string source = """
            fun dynamic() { return "selected"; }
            String text = dynamic() ?? 1;
            """;
        using FletVirtualMachine vm = StartVm(Compile(source));

        AssertGlobal(vm, "text", FletValue.FromString("selected"));
    }

    private static FletCompilationResult Compile(string source)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }

    private static FletVirtualMachine StartVm(FletCompilationResult compilation)
    {
        FletVirtualMachine vm = new(compilation.Module!, Host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return vm;
    }

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }
}
