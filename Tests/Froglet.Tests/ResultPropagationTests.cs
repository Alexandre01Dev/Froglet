using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ResultPropagationTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    [Fact]
    public void Parse_PostfixQuestionAsResultPropagationExpression()
    {
        SyntaxTree tree = SyntaxTree.Parse("var value = get()?;");
        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax declaration = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.IsType<ResultPropagationExpressionSyntax>(declaration.Initializer);
    }

    [Fact]
    public void Execute_OkAndErrConstructorsMatchAndPropagateOnce()
    {
        using FletVirtualMachine vm = Start(Compile("""
            var trace = 0;
            fun source(flag: Bool): Result<Int, String> {
                trace += 1;
                if (flag) { return Ok(7); }
                return Err("failed");
            }
            fun forward(flag: Bool): Result<Int, String> {
                defer trace += 10;
                var value = source(flag)?;
                trace += 100;
                return Ok(value);
            }
            fun describe(result: Result<Int, String>): String {
                return match (result) {
                    Ok(value) => str(value),
                    Err(message) => message
                };
            }
            var success = forward(true);
            var successTrace = trace;
            trace = 0;
            var failure = forward(false);
            var failureTrace = trace;
            var successDescription = describe(success);
            var failureDescription = describe(failure);
            var calls = 0;
            fun once(): Result<Int, String> { calls += 1; return Ok(9); }
            fun unwrapOnce(): Result<Int, String> {
                var value = once()?;
                return Ok(value);
            }
            var onceResult = unwrapOnce();
            var onceValue = match (onceResult) { Ok(value) => value, Err(_) => -1 };
            var inferredOk = Ok(8);
            var inferredOkValue = match (inferredOk) {
                Ok(value) => value,
                Err(_) => -1
            };
            var inferredErr = Err("inferred");
            var inferredError = match (inferredErr) {
                Ok(_) => "unexpected",
                Err(message) => message
            };
            """));

        AssertGlobal(vm, "successTrace", FletValue.FromInteger(111));
        AssertGlobal(vm, "failureTrace", FletValue.FromInteger(11));
        AssertGlobal(vm, "successDescription", FletValue.FromString("7"));
        AssertGlobal(vm, "failureDescription", FletValue.FromString("failed"));
        AssertGlobal(vm, "calls", FletValue.FromInteger(1));
        AssertGlobal(vm, "onceValue", FletValue.FromInteger(9));
        AssertGlobal(vm, "inferredOkValue", FletValue.FromInteger(8));
        AssertGlobal(vm, "inferredError", FletValue.FromString("inferred"));
    }

    [Fact]
    public void Execute_PropagationWorksThroughFinallyAndDeferAndNestedCalls()
    {
        using FletVirtualMachine vm = Start(Compile("""
            var trace = 0;
            fun inner(): Result<Int, String> { return Err("stop"); }
            fun nested(): Result<Int, String> {
                var value = inner()?;
                return Ok(value);
            }
            fun cleanup(): Result<Int, String> {
                try {
                    defer trace = trace * 10 + 1;
                    defer trace = trace * 10 + 2;
                    var value = nested()?;
                    trace = trace * 10 + 2;
                    return Ok(value);
                } finally {
                    trace = trace * 10 + 3;
                }
            }
            var result = cleanup();
            var message = match (result) { Ok(value) => "ok", Err(error) => error };
            """));

        AssertGlobal(vm, "trace", FletValue.FromInteger(213));
        AssertGlobal(vm, "message", FletValue.FromString("stop"));
    }

    [Fact]
    public void Execute_DynamicAnyOperandUsesRuntimeResultCheck()
    {
        using FletVirtualMachine vm = Start(Compile("""
            fun dynamicResult(): Any { return Ok(33); }
            fun read(): Result<Int, String> {
                var value = dynamicResult()?;
                return Ok(value);
            }
            var result = read();
            var value = match (result) { Ok(number) => number, Err(_) => -1 };
            """));

        AssertGlobal(vm, "value", FletValue.FromInteger(33));
    }

    [Fact]
    public void Execute_ResultMatchSupportsStatementArmsAndExpressionTypeJoins()
    {
        using FletVirtualMachine vm = Start(Compile("""
            fun choose(flag: Bool): Result<Int, String> {
                return match (flag) { true => Ok(12), false => Err("no") };
            }
            fun read(result: Result<Int, String>): Int {
                var value = 0;
                match (result) {
                    Ok(number) => { value = number; },
                    Err(message) => { value = -1; }
                }
                return value;
            }
            var success = read(choose(true));
            var failure = read(choose(false));
            var widenedResult = match (true) { true => Ok(1), false => Ok(2.5) };
            var widenedValue = match (widenedResult) { Ok(number) => number, Err(_) => 0.0 };
            """));

        AssertGlobal(vm, "success", FletValue.FromInteger(12));
        AssertGlobal(vm, "failure", FletValue.FromInteger(-1));
        AssertGlobal(vm, "widenedValue", FletValue.FromFloat(1));
    }

    [Theory]
    [InlineData("fun invalid(): Int { return Ok(1)?; }", "FLET1268")]
    [InlineData("var invalid = Ok(1)?;", "FLET1268")]
    [InlineData("fun invalid(): Result<Int, String> { var value = 1?; return Ok(value); }", "FLET1268")]
    [InlineData("fun source(): Result<Int, String> { return Err(\"bad\"); }\n" +
        "fun invalid(): Result<Int, Int> { var value = source()?; return Ok(value); }", "FLET1269")]
    [InlineData("enum Result { Ok, Err }", "FLET1257")]
    [InlineData("fun invalid(value: Result<Int>): Void {}", "FLET1258")]
    [InlineData("var invalid = Ok();", "FLET1253")]
    [InlineData("var invalid = Result.Ok(1);", "FLET1253")]
    public void Compile_ReportsResultDiagnostics(string source, string code)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.Null(compilation.Module);
    }

    [Fact]
    public void Compile_ResultMatchRequiresBothVariantsOrWildcard()
    {
        FletCompilationResult missingVariant = FletCompilation.Create("""
            fun choose(result: Result<Int, String>): Int {
                return match (result) { Ok(value) => value };
            }
            """).Compile(Host);
        Assert.Contains(missingVariant.Diagnostics, diagnostic => diagnostic.Code == "FLET1254");

        FletCompilationResult wildcard = FletCompilation.Create("""
            fun choose(result: Result<Int, String>): Int {
                return match (result) { Ok(value) => value, _ => 0 };
            }
            """).Compile(Host);
        Assert.True(wildcard.IsSuccess, string.Join(Environment.NewLine, wildcard.Diagnostics));
    }

    [Fact]
    public void Il_ResultDataEnumMatchUsesExplicitOpcodeFallback()
    {
        FletCompilationResult compilation = Compile("""
            fun inspect(value: Any): Int {
                return match (value) {
                    Result.Ok(_) => 1,
                    Result.Err(_) => 0,
                    _ => -1
                };
            }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("inspect");

        // Data-enum operations are lowered now, so this no longer stops at the opcode gate. It stops one
        // step later, on a structural limit the lowering revealed rather than caused: matching the built-in
        // Result against an Any subject emits a jump outside this function's bytecode body, which the flow
        // analysis refuses by design. The VM still answers.
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.InvalidJumpTarget, il.Reason?.Code);
    }

    [Fact]
    public void Il_LowersResultPropagationAndAgreesWithTheVm()
    {
        FletCompilationResult compilation = Compile("""
            fun source(ok: Bool): Result<Int, String> {
                if (ok) {
                    return Ok(5);
                }
                return Err("no");
            }
            fun read(ok: Bool): Result<Int, String> {
                var value = source(ok)?;
                return Ok(value * 2);
            }
            """);
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, Host).CompileFunction("read");
        Assert.True(il.IsSuccess, il.Reason?.ToString());

        using FletVirtualMachine vm = Start(compilation);
        foreach (bool ok in new[] { true, false })
        {
            FletValue subject = FletValue.FromBoolean(ok);
            string expected = vm.InvokeFunction("read", [subject]).Value.ToDisplayString();
            FletValue actual = Assert.IsType<FletValue>(il.Function!.InvokeFletValues(subject));
            Assert.Equal(expected, actual.ToDisplayString());
        }

        // Both arms of the propagation, so the early return is exercised too.
        Assert.Equal("Ok(10)", vm.InvokeFunction("read", [FletValue.FromBoolean(true)]).Value.ToDisplayString());
        Assert.Equal("Err(no)", vm.InvokeFunction("read", [FletValue.FromBoolean(false)]).Value.ToDisplayString());
    }

    private static FletCompilationResult Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation;
    }

    private static FletVirtualMachine Start(FletCompilationResult compilation)
    {
        FletVirtualMachine vm = new(compilation.Module!, Host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return vm;
    }

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual), $"Global '{name}' was not found.");
        Assert.Equal(expected, actual);
    }
}
