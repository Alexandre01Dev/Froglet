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
            OpCode.CopyValue,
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

    [Fact]
    public void CompileAndExecute_DeferAndUsingCleanResourcesInLifoOrder()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class Resource : Disposable {
                fun dispose(): Int {
                    print("disposed");
                    return 0;
                }
            }

            fun value(): Int {
                defer print("first");
                defer print("second");
                return 7;
            }

            using Resource resource = Resource() {
                print("using");
            }

            print(value());
            """, "cleanup.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"using{Environment.NewLine}disposed{Environment.NewLine}second{Environment.NewLine}" +
            $"first{Environment.NewLine}7{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_DeferAndUsingCleanResourcesDuringExceptionUnwinding()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class Resource : Disposable {
                fun dispose(): Int {
                    print("disposed");
                    return 0;
                }
            }

            try {
                defer print("outer cleanup");
                using Resource resource = Resource() {
                    defer print("inner cleanup");
                    throw Error("FAILED", "operation failed");
                }
            }
            catch (error: Error) {
                print("caught", error.code);
            }
            """, "exception-cleanup.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"inner cleanup{Environment.NewLine}disposed{Environment.NewLine}" +
            $"outer cleanup{Environment.NewLine}caught FAILED{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_DeferRunsBeforeBreakAndContinueLeaveALoopScope()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun countCleanups(): Int {
                Int count = 0;
                for (value in 0..4) {
                    defer count += 1;
                    if (value == 1) {
                        continue;
                    }
                    if (value == 2) {
                        break;
                    }
                }
                return count;
            }

            print(countCleanups());
            """, "loop-cleanup.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"3{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_CatchesThrownErrorsAcrossFunctionCalls()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun fail() {
                throw "missing player";
            }

            fun run(): Int {
                try {
                    fail();
                    return 1;
                }
                catch (error: Error) {
                    print(error.code, error.message);
                    return 2;
                }
            }

            print(run());
            """, "errors.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"FLET4000 missing player{Environment.NewLine}2{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Execute_DispatchesUncaughtErrorsToTheGlobalRuntimeErrorEvent()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            on runtime.error(error: Error) {
                print("global", error.code, error.message);
            }

            throw "window unavailable";
            """, "global-errors.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET4000", execution.Error?.Code);
        Assert.Equal(
            $"global FLET4000 window unavailable{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void Execute_PreservesCustomErrorTypeForTheGlobalRuntimeErrorEvent()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            on runtime.error(error: Error) {
                print(error is SaveError, error.code, error.message);
            }

            throw SaveError("saves/slot-3.json");
            """, "global-custom-error.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("SaveError", execution.Error?.Code);
        Assert.Equal(
            $"true SaveError saves/slot-3.json{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_CatchesVmRuntimeErrorsLocally()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun run(): Int {
                try {
                    List<Int> values = [];
                    Int value = values[0];
                    return value;
                }
                catch (error: Error) {
                    print(error.code);
                    return 3;
                }
            }

            print(run());
            """, "caught-runtime-error.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"FLET2501{Environment.NewLine}3{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_RethrowsTheOriginalCaughtError()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            try {
                try {
                    throw "connection lost";
                }
                catch (error: Error) {
                    throw;
                }
            }
            catch (error: Error) {
                print(error.code, error.message);
            }
            """, "rethrow.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"FLET4000 connection lost{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_ConstructsStructuredErrors()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            try {
                throw Error("VALUE_REQUIRED", "value is required");
            }
            catch (error: Error) {
                print(error.code, error.message);
            }
            """, "structured-error.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"VALUE_REQUIRED value is required{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_UsesThrowAsANullCoalescingFallback()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun requireValue(value: Int?): Int {
                Int required = value ?? throw Error("VALUE_REQUIRED", "value is required");
                return required;
            }

            print(requireValue(12));
            try {
                Int missing = requireValue(null);
            }
            catch (error: Error) {
                print(error.code, error.message);
            }
            """, "coalescing-throw.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"12{Environment.NewLine}VALUE_REQUIRED value is required{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_PreservesCustomErrorObjectsInTypedCatches()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            try {
                throw SaveError("saves/slot-1.json");
            }
            catch (error: SaveError) {
                print(error.savePath);
            }

            try {
                throw SaveError("saves/slot-2.json");
            }
            catch (error: Error) {
                print(error is SaveError, error.code, error.message);
            }
            """, "custom-error.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"saves/slot-1.json{Environment.NewLine}true SaveError saves/slot-2.json{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_TypeTestsErrorsAndSkipsNonMatchingCatches()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            try {
                try {
                    throw Error("NETWORK", "offline");
                }
                catch (error: SaveError) {
                    print("wrong");
                }
            }
            catch (error: Error) {
                print(error is Error, error is SaveError, error.code);
            }
            """, "typed-catches.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"true false NETWORK{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_TypeTestBindingsExposeTheNarrowedValue()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            fun describe(error: Error): String {
                if (error is SaveError saveError) {
                    return saveError.savePath;
                }
                return error.code;
            }

            print(describe(SaveError("slot-3.json")));
            print(describe(Error("NETWORK", "offline")));
            """, "is-binding.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"slot-3.json{Environment.NewLine}NETWORK{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_SafeMemberAccessShortCircuitsNullableReceivers()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class Player {
                String name = "frog";

                fun label(): String {
                    return this.name + " player";
                }
            }

            Player? player;
            print(player?.name ?? "Unknown");
            print(player?.label() ?? "No player");
            player = Player();
            print(player?.name ?? "Unknown");
            print(player?.label() ?? "No player");
            if (player != null) {
                print(player.name, player.label());
            }
            """, "safe-access.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"Unknown{Environment.NewLine}No player{Environment.NewLine}" +
            $"frog{Environment.NewLine}frog player{Environment.NewLine}" +
            $"frog frog player{Environment.NewLine}",
            output.ToString());
    }

    [Fact]
    public void CompileAndExecute_SupportsMultipleCatchesAndFinallyOnEveryExit()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            class SaveError extends Error {
                String savePath;
            }

            String trace = "";

            fun run(mode: Int): Int {
                try {
                    trace += "T";
                    if (mode == 1) {
                        throw SaveError("slot.flet");
                    }
                    if (mode == 2) {
                        throw Error("OTHER", "other failure");
                    }
                    return 10;
                }
                catch (error: SaveError) {
                    trace += "S";
                    return 20;
                }
                catch (error: Error) {
                    trace += "E";
                    return 30;
                }
                finally {
                    trace += "F";
                }
            }

            print(run(0), run(1), run(2), trace);
            """, "finally.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal($"10 20 30 TFTSFTEF{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void CompileAndExecute_SupportsStructValueSemanticsAndStaticMembers()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            struct Point {
                Int x = 0;
                Int y = 0;
                fun move(dx: Int, dy: Int): Void {
                    this.x += dx;
                    this.y += dy;
                }
            }

            class Sequence {
                private static Int value = 0;
                static fun next(): Int {
                    Sequence.value += 1;
                    return Sequence.value;
                }
            }

            fun moveCopy(value: Point): Void { value.move(10, 10); }
            fun moveRef(ref value: Point): Void { value.move(2, 3); }

            Point original;
            original.move(1, 1);
            Point copy = original;
            Any boxed = original;
            Map saved = {(original): "saved"};
            List<Point> points = [copy];
            for (point in points) { point.move(20, 20); }
            for (key in saved) {
                if (key is Point pointKey) { pointKey.move(30, 30); }
            }
            original.move(5, 5);
            moveCopy(original);
            Point boxedCopy = boxed;
            Point stored = points[0];
            print(original.x, original.y, copy.x, copy.y, boxedCopy.x, boxedCopy.y, stored.x, stored.y, saved[copy]);
            moveRef(ref original);
            print(original.x, original.y, original == copy, copy == Point());
            print(Sequence.next(), Sequence.next());
            """, "struct-static.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            $"6 6 1 1 1 1 1 1 saved{Environment.NewLine}8 9 false false{Environment.NewLine}1 2{Environment.NewLine}",
            output.ToString());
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
