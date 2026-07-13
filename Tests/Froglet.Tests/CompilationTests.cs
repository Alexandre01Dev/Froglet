using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class CompilationTests
{
    [Fact]
    public void CompileAndExecute_UsesOperatorPrecedenceAndNativePrint()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("var result = 2 + 3 * 4; print(result);", "main.flet")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.NotNull(compilation.Module);

        FletVirtualMachine vm = new(compilation.Module, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"14{Environment.NewLine}", output.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(14), result);
    }

    [Fact]
    public void Compile_EmitsExpectedBytecodeForTheFirstVerticalSlice()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("var result = 2 + 3 * 4; print(result);")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        OpCode[] opCodes = compilation.Module!.Instructions
            .Select(instruction => instruction.OpCode)
            .ToArray();

        Assert.Equal(
        [
            OpCode.LoadConstant,
            OpCode.LoadConstant,
            OpCode.LoadConstant,
            OpCode.Multiply,
            OpCode.Add,
            OpCode.StoreGlobal,
            OpCode.LoadGlobal,
            OpCode.CallNative,
            OpCode.Pop,
            OpCode.Halt
        ], opCodes);
    }

    [Fact]
    public void Compile_AssignmentStatementDoesNotPreserveAnUnusedValue()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("Int value = 1; value += 2;")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        OpCode[] opCodes = compilation.Module!.Instructions
            .Select(instruction => instruction.OpCode)
            .ToArray();

        Assert.Equal(
        [
            OpCode.LoadConstant,
            OpCode.CheckType,
            OpCode.StoreGlobal,
            OpCode.LoadGlobal,
            OpCode.LoadConstant,
            OpCode.Add,
            OpCode.StoreGlobal,
            OpCode.Halt
        ], opCodes);
    }

    [Fact]
    public void Compile_ReportsUndefinedNamesBeforeExecution()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("print(missing);", "undefined.flet")
            .Compile(host);

        Assert.False(compilation.IsSuccess);
        Assert.Null(compilation.Module);
        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1202", diagnostic.Code);
        Assert.Equal("Undefined name 'missing'.", diagnostic.Message);
        Assert.Equal("undefined.flet", diagnostic.FilePath);
    }

    [Fact]
    public void Compile_DoesNotExposeAVariableInsideItsOwnInitializer()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("var value = value;")
            .Compile(host);

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1202", diagnostic.Code);
        Assert.Equal("Undefined name 'value'.", diagnostic.Message);
    }

    [Fact]
    public void CompileAndExecute_AcceptsNewLinesAsStatementSeparators()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("var value = (2 + 3) * 4\nprint(value)\n")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"20{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_ReportsInvalidNativeFunctionArity()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("print(); doubleValue();")
            .Compile(host);

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1205", diagnostic.Code);
        Assert.Contains("expects 1 argument", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_ReportsDivisionByZeroAtTheSourceLocation()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("var value = 10 / 0;", "division.flet")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.NotNull(execution.Error);
        Assert.Equal("FLET2002", execution.Error.Code);
        Assert.Equal("Division by zero.", execution.Error.Message);
        Assert.Equal("division.flet", execution.Error.FilePath);
        Assert.Equal(1, execution.Error.Position.Line);
    }

    [Fact]
    public void ExternalModule_CanExposeAFunctionWithoutCoreDependency()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("var answer = doubleValue(21); print(answer);")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_SupportsStringsAndFloatingPointValues()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("print(\"speed\", 1.5 * 2);")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"speed 3{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_SupportsIntegerAndFloatingPointModulo()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            var integer = 10 % 4;
            var decimal = 10.5 % 4;
            """).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("integer", out FletValue integer));
        Assert.True(vm.TryGetGlobal("decimal", out FletValue decimalValue));
        Assert.Equal(FletValue.FromInteger(2), integer);
        Assert.Equal(FletValue.FromFloat(2.5), decimalValue);
    }

    [Fact]
    public void CompileAndExecute_SupportsWhileAndConditionalControlFlow()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            var count = 0;
            while (count < 3) {
                print(count);
                count = count + 1;
            }
            if (count == 3 && true) {
                print("done");
            } else {
                print("failed");
            }
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        string expected = $"0{Environment.NewLine}1{Environment.NewLine}2{Environment.NewLine}" +
            $"done{Environment.NewLine}";
        Assert.Equal(expected, output.ToString());
    }

    [Fact]
    public void CompileAndExecute_UsesLexicalScopesAndShadowing()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        const string source = """
            var value = 1;
            {
                const value = 2;
                print(value);
            }
            print(value);
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"2{Environment.NewLine}1{Environment.NewLine}", output.ToString());
        Assert.False(vm.TryGetGlobal("$local:1:value", out _));
    }

    [Fact]
    public void Compile_ReportsAssignmentsToConstants()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("const speed = 4; speed = 5;")
            .Compile(CreateHost(TextWriter.Null));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1206", diagnostic.Code);
        Assert.Equal("Cannot assign to constant 'speed'.", diagnostic.Message);
    }

    [Fact]
    public void Compile_ReportsNamesUsedOutsideTheirBlock()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("if (true) { var hidden = 1; }\nprint(hidden);")
            .Compile(CreateHost(TextWriter.Null));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1202", diagnostic.Code);
        Assert.Equal("Undefined name 'hidden'.", diagnostic.Message);
    }

    [Fact]
    public void Execute_AssignmentExpressionReturnsTheAssignedValue()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation
            .Create("var score = 1; print(score = score + 4);")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"5{Environment.NewLine}", output.ToString());
        Assert.True(vm.TryGetGlobal("score", out FletValue score));
        Assert.Equal(FletValue.FromInteger(5), score);
    }

    [Fact]
    public void Execute_LogicalOperatorsShortCircuitNativeCalls()
    {
        CounterModule counter = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(counter, exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation
            .Create("""
                print(false && tick());
                print(true || tick());
                print(true && tick());
                print(false || tick());
                """)
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        string expected = $"false{Environment.NewLine}true{Environment.NewLine}" +
            $"true{Environment.NewLine}true{Environment.NewLine}";
        Assert.Equal(expected, output.ToString());
        Assert.Equal(2, counter.CallCount);
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new TestMathModule(), exposeGlobally: true)
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class TestMathModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("testMath", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction(
                "doubleValue",
                minimumArguments: 1,
                maximumArguments: 1,
                DoubleValue,
                realTimeSafe: true,
                mayAllocate: false);
        }

        private static FletCallResult DoubleValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments)
        {
            FletValue value = arguments[0];
            return value.Kind switch
            {
                FletValueKind.Integer => FletCallResult.Success(
                    FletValue.FromInteger(checked(value.AsInteger() * 2))),
                FletValueKind.Float => FletCallResult.Success(
                    FletValue.FromFloat(value.AsFloat() * 2)),
                _ => FletCallResult.Failure("FLET3002", "doubleValue expects a numeric argument.")
            };
        }
    }

    private sealed class CounterModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("counter", new Version(1, 0, 0), FletApiVersion.V1);

        public int CallCount { get; private set; }

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction(
                "tick",
                minimumArguments: 0,
                maximumArguments: 0,
                Tick,
                realTimeSafe: true,
                mayAllocate: false);
        }

        private FletCallResult Tick(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            CallCount++;
            return FletCallResult.Success(FletValue.True);
        }
    }
}
