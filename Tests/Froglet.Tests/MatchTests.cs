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
            var first = match (true) { false => 4, _ => 3 };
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
    public void Il_LowersAMatchMixingAFunctionValueCallAndATypedArm()
    {
        // The history of this one test traces the whole increment. It first refused the arm for being a
        // closure, then for the dynamic result of calling a function value meeting an Int, and now the
        // merged slot widens and both arms are lowered.
        FletCompilationResult compilation = Compile("""
            fun choose(n: Int): Int { return match (n) { 1 => (fun() => 5)(), _ => 6 }; }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("choose");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = Start(compilation);
        foreach (long input in new long[] { 1, 2 })
        {
            FletValue subject = FletValue.FromInteger(input);
            FletValue expected = vm.InvokeFunction("choose", [subject]).Value;
            Assert.Equal(expected.ToDisplayString(), Display(il.Function!.InvokeFletValues(subject)));
        }

        Assert.Equal("5", Display(il.Function!.InvokeFletValues(FletValue.FromInteger(1))));
        Assert.Equal("6", Display(il.Function!.InvokeFletValues(FletValue.FromInteger(2))));
    }

    [Fact]
    public void Il_MatchArmsThatBothCallFunctionValuesAreLoweredAndAgreeWithTheVm()
    {
        // The companion of the test above: when every arm pushes the same dynamic shape there is nothing
        // to merge, so the function is lowered and must answer exactly what the VM answers.
        FletCompilationResult compilation = Compile("""
            fun choose(n: Int): Int { return match (n) { 1 => (fun() => 5)(), _ => (fun() => 6)() }; }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("choose");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = Start(compilation);
        foreach (int input in new[] { 1, 2 })
        {
            FletValue expected = vm.InvokeFunction("choose", [FletValue.FromInteger(input)]).Value;
            // The function returns Int, so the typed method hands back a long rather than a FletValue.
            long actual = Assert.IsType<long>(il.Function!.InvokeFletValues(FletValue.FromInteger(input)));
            Assert.Equal(expected.AsInteger(), actual);
        }
    }

    [Fact]
    public void Il_LowersANullableMatchJoinAndAgreesWithTheVm()
    {
        // One arm pushes an Int and the other a null: the merged slot widens to the dynamic
        // representation and the Int arm converts on its own edge.
        FletCompilationResult compilation = Compile(
            "fun pick(flag: Bool): Int? { return match (flag) { true => 7, false => null }; }");
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = Start(compilation);
        foreach (FletValue flag in new[] { FletValue.True, FletValue.False })
        {
            FletValue expected = vm.InvokeFunction("pick", [flag]).Value;
            Assert.Equal(expected.ToDisplayString(), Display(il.Function!.InvokeFletValues(flag)));
        }

        Assert.Equal("7", Display(il.Function!.InvokeFletValues(FletValue.True)));
        Assert.Equal("null", Display(il.Function!.InvokeFletValues(FletValue.False)));
    }

    [Fact]
    public void Execute_PlainEnumsAreTypedComparableAndDisplayTheirVariantName()
    {
        using FletVirtualMachine vm = Start(Compile("""
            enum Direction { North, South, East, West }
            Direction north = Direction.North;
            var equal = north == Direction.North;
            var label = str(north);
            """));
        AssertGlobal(vm, "equal", FletValue.True);
        AssertGlobal(vm, "label", FletValue.FromString("North"));
        Assert.True(vm.TryGetGlobal("north", out FletValue value));
        Assert.Equal("North", value.ToDisplayString());
        Assert.Equal("Direction", FletTypeFacts.GetTypeName(value));
    }

    [Fact]
    public void Execute_EnumContextualShorthandFlowsThroughStorageArgumentsAndReturns()
    {
        using FletVirtualMachine vm = Start(Compile("""
            enum Direction { North, South, East, West }
            class Compass {
                Direction heading;
                init() { this.heading = .North; }
            }
            fun turn(direction: Direction): Direction { return .South; }
            fun home(): Direction { return .North; }
            fun score(direction: Direction): Int {
                return match (direction) { .North => 1, .South => 2, .East => 3, .West => 4 };
            }
            Direction start = .North;
            var changed = turn(.East);
            var returned = home();
            var scoreValue = score(.West);
            var compass = Compass();
            compass.heading = .West;
            var fieldValue = compass.heading;
            """));
        Assert.True(vm.TryGetGlobal("start", out FletValue start));
        Assert.Equal("North", start.ToDisplayString());
        Assert.True(vm.TryGetGlobal("changed", out FletValue changed));
        Assert.Equal("South", changed.ToDisplayString());
        Assert.True(vm.TryGetGlobal("returned", out FletValue returned));
        Assert.Equal("North", returned.ToDisplayString());
        AssertGlobal(vm, "scoreValue", FletValue.FromInteger(4));
        Assert.True(vm.TryGetGlobal("fieldValue", out FletValue fieldValue));
        Assert.Equal("West", fieldValue.ToDisplayString());
    }

    [Theory]
    [InlineData("enum Direction { North, South }\nfun pick(d: Direction): String { return match (d) { Direction.North => \"n\" }; }", "FLET1254")]
    [InlineData("enum Direction { North, South }\nfun pick(d: Direction): Int { return match (d) { Direction.North => 1, Direction.North => 2, Direction.South => 3 }; }", "FLET1255")]
    [InlineData("enum Direction { North, South }\nfun pick(d: Direction): Int { return match (d) { Direction.North => 1, Direction.East => 2, _ => 3 }; }", "FLET1253")]
    [InlineData("enum Load { Ready(Int) }\nfun pick(v: Load): Int { return match (v) { Load.Ready() => 1 }; }", "FLET1256")]
    [InlineData("var x = match (1) { _ => 2, 1 => 3 };", "FLET1255")]
    [InlineData("var x = match (true) { true => 1, true => 2, false => 3 };", "FLET1255")]
    public void Compile_ReportsEnumMatchDiagnostics(string source, string code)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.Null(result.Module);
    }

    [Fact]
    public void Execute_DataEnumsMatchNestedPatternsAndBindPayloads()
    {
        using FletVirtualMachine vm = Start(Compile("""
            enum Inner { Value(Int) }
            enum Load { Idle, Ready(Int), Failed(String), Nested(Inner) }
            fun describe(load: Load): String {
                return match (load) {
                    Load.Idle => "idle",
                    Load.Ready(value) => str(value),
                    Load.Failed(message) => message,
                    Load.Nested(Inner.Value(7)) => "seven",
                    Load.Nested(other) => str(other)
                };
            }
            fun numeric(load: Load): Int {
                return match (load) {
                    Load.Idle => 0,
                    Load.Ready(value) => value,
                    Load.Failed(_) => -1,
                    Load.Nested(_) => -2
                };
            }
            var ready = describe(Load.Ready(42));
            var failed = describe(Load.Failed("oops"));
            var nested = describe(Load.Nested(Inner.Value(7)));
            var idle = describe(Load.Idle);
            var extracted = numeric(Load.Ready(13));
            var sameValue = Load.Ready(13) == Load.Ready(13);
            var differentValue = Load.Ready(13) != Load.Ready(14);
            """));
        AssertGlobal(vm, "ready", FletValue.FromString("42"));
        AssertGlobal(vm, "failed", FletValue.FromString("oops"));
        AssertGlobal(vm, "nested", FletValue.FromString("seven"));
        AssertGlobal(vm, "idle", FletValue.FromString("idle"));
        AssertGlobal(vm, "extracted", FletValue.FromInteger(13));
        AssertGlobal(vm, "sameValue", FletValue.True);
        AssertGlobal(vm, "differentValue", FletValue.True);
    }

    [Fact]
    public void Execute_EnumStatementArmsDestructureAndPreserveSingleEvaluation()
    {
        using FletVirtualMachine vm = Start(Compile("""
            enum Load { Idle, Ready(Int), Failed(String) }
            var trace = 0;
            fun getLoad(): Load { trace += 1; return Load.Ready(9); }
            match (getLoad()) {
                Load.Idle => { trace = 99; },
                Load.Ready(number) => { trace += number; },
                Load.Failed(message) => { trace = 100; }
            }
            """));
        AssertGlobal(vm, "trace", FletValue.FromInteger(10));
    }

    [Theory]
    [InlineData("North", 1L)]
    [InlineData("South", 2L)]
    public void Il_PlainEnumMatchMatchesVm(string variant, long expected)
    {
        FletCompilationResult compilation = Compile("""
            enum Direction { North, South }
            Direction north = Direction.North;
            Direction south = Direction.South;
            fun pick(direction: Direction): Int {
                return match (direction) { Direction.North => 1, Direction.South => 2 };
            }
            """);
        using FletVirtualMachine vm = Start(compilation);
        Assert.True(vm.TryGetGlobal(variant.ToLowerInvariant(), out FletValue argument));
        FletExecutionResult value = vm.InvokeFunction("pick", [argument]);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.True(value.IsSuccess, value.Error?.ToString());
        Assert.True(il.IsSuccess, il.FailureReason);
        Assert.Equal(expected, value.Value.AsInteger());
        Assert.Equal(expected, il.Function!.CreateDelegate<Func<FletValue, long>>()(argument));
    }

    [Fact]
    public void Il_LowersDataEnumOperationsAndAgreesWithTheVm()
    {
        FletCompilationResult compilation = Compile("""
            enum Load { Idle, Ready(Int) }
            fun idle(): Load { return Load.Idle; }
            fun ready(size: Int): Load { return Load.Ready(size); }
            fun pick(load: Load): Int { return match (load) { Load.Idle => 0, Load.Ready(_) => 1 }; }
            fun carried(load: Load): Int { return match (load) { Load.Idle => -1, Load.Ready(size) => size }; }
            """);

        // Asserted, not tolerated: without this the comparison below could pass without reaching the IL tier.
        FletIlCompilationResult pick = new FletIlCompiler(compilation.Module!, Host).CompileFunction("pick");
        Assert.True(pick.IsSuccess, pick.Reason?.ToString());

        using FletVirtualMachine vm = Start(compilation);
        // The subjects are built by the language itself rather than by a runtime factory, so the test only
        // uses what a Froglet program can produce.
        FletValue[] subjects =
        [
            vm.InvokeFunction("idle", []).Value,
            vm.InvokeFunction("ready", [FletValue.FromInteger(7)]).Value,
        ];

        foreach (FletValue subject in subjects)
        {
            FletValue expected = vm.InvokeFunction("pick", [subject]).Value;
            long actual = Assert.IsType<long>(pick.Function!.InvokeFletValues(subject));
            Assert.Equal(expected.AsInteger(), actual);
        }

        // An arm that yields a payload pushes a dynamic value and the other pushes an Int: the merged slot
        // widens, so this lowers too now.
        FletIlCompilationResult carried = new FletIlCompiler(compilation.Module!, Host).CompileFunction("carried");
        Assert.True(carried.IsSuccess, carried.Reason?.ToString());
        foreach (FletValue subject in subjects)
        {
            FletValue expected = vm.InvokeFunction("carried", [subject]).Value;
            Assert.Equal(expected.ToDisplayString(), Display(carried.Function!.InvokeFletValues(subject)));
        }

        Assert.Equal("7", Display(carried.Function!.InvokeFletValues(subjects[1])));
        Assert.Equal("-1", Display(carried.Function!.InvokeFletValues(subjects[0])));
    }

    /// <summary>
    /// Renders what a lowered function returned, whichever representation it used: a widened slot comes back
    /// as a FletValue, a fully typed one as its CLR value.
    /// </summary>
    private static string Display(object? result) => result switch
    {
        FletValue value => value.ToDisplayString(),
        null => "null",
        _ => result.ToString() ?? "null",
    };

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
