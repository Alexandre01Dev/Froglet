using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class MatchTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    [Fact]
    public void Parse_PreservesMatchArmsAndAllowsExistingMatchCalls()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun match(x) { return x; }
            var call = match(1);
            var selected = match (call) { 1 => 2, _ => 3 };
            match (selected) { 2 => { print(2); }, _ => print(3) }
            """);
        Assert.Empty(tree.Diagnostics);
        var expression = Assert.IsType<MatchExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]).Initializer);
        Assert.Equal(2, expression.Arms.Count);
        Assert.Contains(expression.Arms[0].Pattern!, expression.DescendantsAndSelf());
        var statement = Assert.IsType<MatchStatementSyntax>(tree.Root.Statements[3]);
        Assert.NotNull(statement.Arms[0].Body);
        Assert.NotNull(statement.Arms[1].Value);
    }

    [Fact]
    public void Execute_LiteralWildcardNestedAndSingleEvaluation()
    {
        const string source = """
            var trace = 0;
            fun subject(): Int { trace = trace * 10 + 1; return 2; }
            fun mark(x: Int): Int { trace = trace * 10 + x; return x; }
            var result = match (subject()) {
                1 => mark(3),
                2 => match (false) { true => mark(4), false => mark(5) },
                _ => mark(6)
            };
            match (result) {
                5 => { trace = trace * 10 + 7; },
                _ => { trace = 99; }
            }
            var negative = match (-1) { -1 => "yes", _ => "no" };
            var missing = match (null) { null => "null", _ => "other" };
            """;
        using FletVirtualMachine vm = Start(Compile(source));
        AssertGlobal(vm, "trace", FletValue.FromInteger(157));
        AssertGlobal(vm, "result", FletValue.FromInteger(5));
        AssertGlobal(vm, "negative", FletValue.FromString("yes"));
        AssertGlobal(vm, "missing", FletValue.FromString("null"));
    }

    [Fact]
    public void Execute_ExpressionTypeJoiningAndUnreachableArms()
    {
        using FletVirtualMachine vm = Start(Compile("""
            var first = match (true) { _ => 3, true => 4 };
            Float widened = match (true) { true => 3, false => 4.5 };
            Int? maybe = match (false) { true => 7, false => null };
            """));
        AssertGlobal(vm, "first", FletValue.FromInteger(3));
        AssertGlobal(vm, "widened", FletValue.FromFloat(3));
        AssertGlobal(vm, "maybe", FletValue.Null);
    }

    [Theory]
    [InlineData("var x = match (1) { 1 => 2 };", "FLET1250")]
    [InlineData("var x = match (true) { true => 2 };", "FLET1250")]
    [InlineData("var x = match (true) { true => 2, false => \"x\" };", "FLET1251")]
    [InlineData("var x = match (1) { 1 => 2, other => 3 };", "FLET1111")]
    public void Compile_ReportsMatchErrors(string source, string code)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.Contains(result.Diagnostics, d => d.Code == code);
        Assert.Null(result.Module);
    }

    [Fact]
    public void Compile_ChecksEveryArmEvenAfterWildcard()
    {
        FletCompilationResult result = FletCompilation.Create(
            "var x = match (1) { _ => 2, 1 => missing }; ").Compile(Host);
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1202");
    }

    [Theory]
    [InlineData(true, 7L)]
    [InlineData(false, 9L)]
    public void Il_MatchesVmOnExhaustiveBool(bool flag, long expected)
    {
        FletCompilationResult compilation = Compile(
            "fun pick(flag: Bool): Int { return match (flag) { true => 7, false => 9 }; }");
        using FletVirtualMachine vm = Start(compilation);
        FletExecutionResult value = vm.InvokeFunction("pick", [FletValue.FromBoolean(flag)]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.True(value.IsSuccess, value.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, value.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<bool, long>>()(flag));
    }

    [Fact]
    public void Compile_GradualUntypedSubjectRequiresWildcardEvenForBothBooleanLiterals()
    {
        const string source = """
            var flag = true;
            flag = "changed";
            var value = match (flag) { true => 1, false => 2 };
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        Assert.Contains(compilation.Diagnostics, d => d.Code == "FLET1250");
    }

    [Fact]
    public void Execute_StatementArmsPreserveLoopControlDeferAndClosures()
    {
        using FletVirtualMachine vm = Start(Compile("""
            var trace = 0;
            fun run(): Int {
                var captured = 10;
                var f = fun() => captured;
                for (i in 0..4) {
                    match (i) {
                        0 => { continue; },
                        2 => { break; },
                        _ => { defer trace += 1; trace += f(); }
                    }
                }
                return trace;
            }
            var result = run();
            """));
        AssertGlobal(vm, "result", FletValue.FromInteger(11));
    }

    [Fact]
    public void Compile_AnalyzesWildcardArmsForConstructorAssignment()
    {
        using FletVirtualMachine vm = Start(Compile("""
            class Person {
                String name;
                init(n: Int) {
                    match (n) { 0 => { this.name = "zero"; }, _ => { this.name = "other"; } }
                }
            }
            var person = Person(0);
            var value = person.name;
            """));
        AssertGlobal(vm, "value", FletValue.FromString("zero"));
        FletCompilationResult invalid = FletCompilation.Create("""
            class Person {
                String name;
                init(n: Int) { match (n) { 0 => { this.name = "zero"; }, _ => { } } }
            }
            """).Compile(Host);
        Assert.False(invalid.IsSuccess);
    }

    [Fact]
    public void Parse_PreservesMatchNamedFunctionWithChildBlock()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun match(x, children: List) { return x; }
            var value = match(1) { 2; 3; };
            """);
        Assert.Empty(tree.Diagnostics);
        Assert.IsType<CallExpressionSyntax>(Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]).Initializer);
        using FletVirtualMachine vm = Start(Compile(tree.Text.ToString()));
        AssertGlobal(vm, "value", FletValue.FromInteger(1));
    }

    [Theory]
    [InlineData(0L, 10L)]
    [InlineData(2L, 20L)]
    [InlineData(5L, 30L)]
    public void Il_LiteralStatementMatchesVm(long input, long expected)
    {
        FletCompilationResult compilation = Compile("""
            fun pick(n: Int): Int {
                Int value = 0;
                match (n) { 0 => { value = 10; }, 2 => { value = 20; }, _ => { value = 30; } }
                return value;
            }
            """);
        using FletVirtualMachine vm = Start(compilation);
        FletExecutionResult value = vm.InvokeFunction("pick", [FletValue.FromInteger(input)]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.True(value.IsSuccess, value.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, value.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<long, long>>()(input));
    }

    [Theory]
    [InlineData(0L, 10L)]
    [InlineData(2L, 20L)]
    public void Il_ExpressionWithWildcardMatchesVm(long input, long expected)
    {
        FletCompilationResult compilation = Compile(
            "fun pick(n: Int): Int { return match (n) { 0 => 10, _ => 20 }; }");
        using FletVirtualMachine vm = Start(compilation);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        FletExecutionResult value = vm.InvokeFunction("pick", [FletValue.FromInteger(input)]);
        Assert.True(value.IsSuccess, value.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, value.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<long, long>>()(input));
    }

    [Theory]
    [InlineData("match (1) { 1 => { var x = [1]; }, _ => { } }")]
    [InlineData("var x = match (1) { 1 => [1], _ => [2] };")]
    public void Compile_RealTimeValidationTraversesArms(string statement)
    {
        FletHost host = new FletHostBuilder().AddModule(new TestGameFletModule(), exposeGlobally: true).Build();
        FletCompilationResult result = FletCompilation.Create($"on game.update(dt) {{ {statement} }}").Compile(host);
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET5004");
    }

    [Fact]
    public void Il_ClosureInMatchUsesExistingExplicitFallback()
    {
        FletCompilationResult compilation = Compile("""
            fun choose(n: Int): Int { return match (n) { 1 => (fun() => 5)(), _ => 6 }; }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("choose");
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, il.Reason?.Code);
        using FletVirtualMachine vm = Start(compilation);
        Assert.Equal(FletValue.FromInteger(5), vm.InvokeFunction("choose", [FletValue.FromInteger(1)]).Value);
    }

    [Fact]
    public void Il_ProvidesStructuredFallbackForNullableMatchJoin()
    {
        FletCompilationResult compilation = Compile(
            "fun pick(flag: Bool): Int? { return match (flag) { true => 7, false => null }; }");
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.ControlFlowStackMismatch, il.Reason?.Code);
        using FletVirtualMachine vm = Start(compilation);
        Assert.Equal(FletValue.FromInteger(7), vm.InvokeFunction("pick", [FletValue.True]).Value);
        Assert.Equal(FletValue.Null, vm.InvokeFunction("pick", [FletValue.False]).Value);
    }

    private static FletCompilationResult Compile(string source)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }

    private static FletVirtualMachine Start(FletCompilationResult compilation)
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
