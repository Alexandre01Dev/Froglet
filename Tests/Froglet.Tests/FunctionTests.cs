using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class FunctionTests
{
    [Fact]
    public void InvokeFunction_ValidatesInitializationArgumentsAndTypes()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(
            "fun add(left: Int, right: Int): Int { return left + right; }")
            .Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult beforeInitialization = vm.InvokeFunction(
            "add",
            [FletValue.FromInteger(20), FletValue.FromInteger(22)]);
        Assert.Equal("FLET4001", beforeInitialization.Error?.Code);
        Assert.True(vm.Execute().IsSuccess);

        FletExecutionResult invocation = vm.InvokeFunction(
            "add",
            [FletValue.FromInteger(20), FletValue.FromInteger(22)]);
        FletExecutionResult wrongArity = vm.InvokeFunction("add", [FletValue.FromInteger(20)]);
        FletExecutionResult wrongType = vm.InvokeFunction(
            "add",
            [FletValue.FromString("twenty"), FletValue.FromInteger(22)]);
        FletExecutionResult missing = vm.InvokeFunction("missing");

        Assert.True(invocation.IsSuccess, invocation.Error?.ToString());
        Assert.Equal(FletValue.FromInteger(42), invocation.Value);
        Assert.Equal("FLET4010", wrongArity.Error?.Code);
        Assert.Equal("FLET2005", wrongType.Error?.Code);
        Assert.Equal("FLET4008", missing.Error?.Code);
    }

    [Fact]
    public void InvokeFunction_EnforcesAnIndependentInstructionBudget()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(
            "fun forever(): Void { while (true) { } }")
            .Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletExecutionResult invocation = vm.InvokeFunction(
            "forever",
            new FletExecutionOptions { InstructionBudget = 100 });

        Assert.False(invocation.IsSuccess);
        Assert.Equal("FLET5001", invocation.Error?.Code);
        Assert.Equal(100, invocation.ExecutedInstructionCount);
        Assert.True(vm.IsInitialized);
    }

    [Fact]
    public void Execute_FunctionUsesParametersLocalsAndReturnValue()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            fun add(left, right) {
                var result = left + right;
                return result;
            }

            print(add(20, 22));
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        BytecodeModule module = Assert.IsType<BytecodeModule>(compilation.Module);

        FletExecutionResult execution = new FletVirtualMachine(module, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}", output.ToString());
        Assert.Single(module.Functions);
        Assert.Equal(3, module.Functions[0].LocalCount);
        Assert.Contains(module.Instructions, instruction => instruction.OpCode == OpCode.CallFlet);
        Assert.Contains(module.Instructions, instruction => instruction.OpCode == OpCode.LoadLocal);
        Assert.Contains(module.Instructions, instruction => instruction.OpCode == OpCode.StoreLocal);
        Assert.Contains(module.Instructions, instruction => instruction.OpCode == OpCode.Return);
    }

    [Fact]
    public void Execute_SupportsForwardCallsAndRecursiveFunctions()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            print(factorial(6));

            fun factorial(value) {
                if (value <= 1) {
                    return 1;
                }
                return value * factorial(value - 1);
            }
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"720{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_SupportsMutuallyRecursiveFunctions()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            fun isEven(value) {
                if (value == 0) {
                    return true;
                }
                return isOdd(value - 1);
            }

            fun isOdd(value) {
                if (value == 0) {
                    return false;
                }
                return isEven(value - 1);
            }

            print(isEven(10), isOdd(10));
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"true false{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_GrowsAndReusesCallFrameStorageForDeepRecursion()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            fun descend(value) {
                if (value == 0) {
                    return value;
                }
                return descend(value - 1);
            }

            print(descend(80), descend(80));
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host, initialCallFrameCapacity: 4);

        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"0 0{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_FunctionCanReadAndUpdateAGlobalVariable()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            var count = 0;
            fun increment() {
                count = count + 1;
                return count;
            }

            print(increment(), increment());
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"1 2{Environment.NewLine}", output.ToString());
        Assert.True(vm.TryGetGlobal("count", out FletValue count));
        Assert.Equal(FletValue.FromInteger(2), count);
    }

    [Fact]
    public void Execute_FunctionWithoutExplicitReturnProducesNull()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("fun noValue() { var temporary = 1; }\nprint(noValue());")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"null{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_ReportsFrogletFunctionArityBeforeExecution()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("fun add(a, b) { return a + b; }\nadd(1);")
            .Compile(CreateHost(TextWriter.Null));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1205", diagnostic.Code);
        Assert.Contains("expects 2 argument(s), but received 1", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ReportsReturnOutsideAFunction()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("return 42;")
            .Compile(CreateHost(TextWriter.Null));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1210", diagnostic.Code);
        Assert.Equal("A return statement can only be used inside a function.", diagnostic.Message);
    }

    [Fact]
    public void Compile_ReportsDuplicateParameters()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("fun outer(value, value) { return value; }")
            .Compile(CreateHost(TextWriter.Null));

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1209");
    }

    [Fact]
    public void Execute_NestedFunctionCapturesOuterParameter()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun outer(value) {
                fun inner() { return value; }
                return inner;
            }
            var f = outer(42);
            print(f());
            """).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}", output.ToString());
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
