using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class EventTests
{
    [Fact]
    public void Events_PreserveModuleStateAcrossEngineCallbacks()
    {
        string filePath = Path.Combine(AppContext.BaseDirectory, "Examples", "events.flet");
        string source = File.ReadAllText(filePath);
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.Equal(3, compilation.Module!.EventHandlers.Count);
        FletVirtualMachine vm = new(compilation.Module, host);

        FletExecutionResult beforeInitialization = vm.InvokeEvent(TestFletEventNames.GameStart);
        Assert.Equal("FLET4001", beforeInitialization.Error?.Code);

        FletExecutionResult initialization = vm.Execute();
        Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        Assert.True(vm.IsInitialized);

        FletExecutionResult start = vm.InvokeEvent(TestFletEventNames.GameStart);
        Assert.True(start.IsSuccess, start.Error?.ToString());

        FletValue[] updateArguments = [FletValue.FromFloat(0.25)];
        FletExecutionResult firstUpdate = vm.InvokeEvent(TestFletEventNames.GameUpdate, updateArguments);
        updateArguments[0] = FletValue.FromFloat(0.75);
        FletExecutionResult secondUpdate = vm.InvokeEvent(TestFletEventNames.GameUpdate, updateArguments);
        Assert.True(firstUpdate.IsSuccess, firstUpdate.Error?.ToString());
        Assert.True(secondUpdate.IsSuccess, secondUpdate.Error?.ToString());

        FletValue[] fixedUpdateArguments = [FletValue.FromFloat(1.0 / 60.0)];
        for (int index = 0; index < 2; index++)
        {
            FletExecutionResult fixedUpdate = vm.InvokeEvent(
                TestFletEventNames.GameFixedUpdate,
                fixedUpdateArguments);
            Assert.True(fixedUpdate.IsSuccess, fixedUpdate.Error?.ToString());
        }

        Assert.True(vm.TryGetGlobal("elapsed", out FletValue elapsed));
        Assert.Equal(FletValue.FromFloat(1.0), elapsed);
        Assert.True(vm.TryGetGlobal("fixedSteps", out FletValue fixedSteps));
        Assert.Equal(FletValue.FromInteger(2), fixedSteps);
        string expected = $"Game started{Environment.NewLine}Update 0.25{Environment.NewLine}" +
            $"Update 1{Environment.NewLine}Fixed update 1 step 0.016666666666666666{Environment.NewLine}" +
            $"Fixed update 2 step 0.016666666666666666{Environment.NewLine}";
        Assert.Equal(expected, output.ToString());
    }

    [Fact]
    public void InvokeEvent_ValidatesArityAndIgnoresMissingHandlers()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("on game.update(dt) { return; }")
            .Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletExecutionResult invalidArity = vm.InvokeEvent(TestFletEventNames.GameUpdate);
        FletExecutionResult missing = vm.InvokeEvent("window.resize");

        Assert.Equal("FLET4002", invalidArity.Error?.Code);
        Assert.Contains("expects 1 argument", invalidArity.Error?.Message, StringComparison.Ordinal);
        Assert.True(missing.IsSuccess, missing.Error?.ToString());
        Assert.Equal(0, missing.ExecutedInstructionCount);
    }

    [Fact]
    public void InvokeEvent_EnforcesAnIndependentInstructionBudget()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create("on game.update(dt) { while (true) { } }")
            .Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletExecutionResult execution = vm.InvokeEvent(
            TestFletEventNames.GameUpdate,
            [FletValue.FromFloat(0.016)],
            new FletExecutionOptions { InstructionBudget = 100 });

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET5001", execution.Error?.Code);
        Assert.Equal(100, execution.ExecutedInstructionCount);
        Assert.True(vm.IsInitialized);
    }

    [Fact]
    public void Compile_RejectsUnsafeNativeCallsInRealTimeEvents()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new UnsafeTestModule(), exposeGlobally: true)
            .Build();
        const string source = """
            on test.start() {
                blockingCall();
            }

            fun helper() {
                blockingCall();
            }

            on test.update(dt) {
                helper();
            }
            """;

        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("is not allowed in a real-time callback", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InvokeEvent_RunsMultipleHandlersInDeclarationOrder()
    {
        const string source = """
            Int sequence = 0;

            on game.start() {
                sequence = sequence * 10 + 1;
            }

            on game.start() {
                sequence = sequence * 10 + 2;
            }
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation
            .Create(source)
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.Equal(2, compilation.Module!.EventHandlers.Count);
        using FletVirtualMachine vm = new(compilation.Module, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.InvokeEvent(TestFletEventNames.GameStart).IsSuccess);
        Assert.True(vm.TryGetGlobal("sequence", out FletValue sequence));
        Assert.Equal(FletValue.FromInteger(12), sequence);
    }

    [Fact]
    public void InvokeEvent_UsesQualifiedNativeModuleAliases()
    {
        const string source = """
            include testGame as engine;
            Int starts = 0;

            on engine.game.start() {
                starts += 1;
            }
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.InvokeEvent("engine.game.start").IsSuccess);
        Assert.True(vm.TryGetGlobal("starts", out FletValue starts));
        Assert.Equal(FletValue.FromInteger(1), starts);
    }

    [Fact]
    public void Compile_RejectsDuplicateEventContracts()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("event changed(); event changed();")
            .Compile(new FletHostBuilder().Build());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1260", diagnostic.Code);
        Assert.Equal("Event contract 'changed' is already declared.", diagnostic.Message);
    }

    [Fact]
    public void SourceEvent_EmitsTypedValuesAndInfersHandlerParameterTypes()
    {
        const string source = """
            Int total = 0;
            Int evaluations = 0;

            export event scored(points: Int);

            fun nextScore(): Int {
                evaluations += 1;
                return evaluations;
            }

            on scored(points) {
                total = total * 10 + points;
            }

            on scored(points) {
                total = total * 10 + points;
            }

            emit scored(nextScore());
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("total", out FletValue total));
        Assert.Equal(FletValue.FromInteger(11), total);
        Assert.True(vm.TryGetGlobal("evaluations", out FletValue evaluations));
        Assert.Equal(FletValue.FromInteger(1), evaluations);
    }

    [Fact]
    public void Compile_RequiresVisibleEventContractsAndProtectsNativeEmitters()
    {
        FletCompilationResult missing = FletCompilation
            .Create("on game.update(dt: Float) { }")
            .Compile(new FletHostBuilder().Build());
        FletCompilationResult nativeEmit = FletCompilation
            .Create("emit game.update(0.016);")
            .Compile(CreateHost(TextWriter.Null));

        Assert.Contains(missing.Diagnostics, diagnostic => diagnostic.Code == "FLET1262");
        Assert.Contains(nativeEmit.Diagnostics, diagnostic => diagnostic.Code == "FLET1265");
    }

    [Fact]
    public void Compile_ValidatesSourceEventSignatures()
    {
        const string source = """
            event damaged(amount: Int);
            on damaged(amount: String) { }
            emit damaged("wrong");
            """;

        FletCompilationResult compilation = FletCompilation
            .Create(source)
            .Compile(new FletHostBuilder().Build());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1264");
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Fact]
    public void Compile_RejectsValuesReturnedByEventHandlers()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("event changed(); on changed() { return 1; }")
            .Compile(new FletHostBuilder().Build());

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1266");
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new TestGameFletModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class UnsafeTestModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("unsafeTest", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeEvent(
                "test.start",
                new FletNativeEventInterface("Starts the test module.", []));
            module.NativeEvent(
                "test.update",
                new FletNativeEventInterface(
                    "Updates the test module.",
                    [new FletNativeParameterInfo("dt", FletTypeFacts.Float)],
                    isRealTime: true,
                    mayAllocate: false));
            module.NativeFunction(
                "blockingCall",
                minimumArguments: 0,
                maximumArguments: 0,
                BlockingCall,
                realTimeSafe: false,
                mayAllocate: false);
        }

        private static FletCallResult BlockingCall(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);
    }
}
