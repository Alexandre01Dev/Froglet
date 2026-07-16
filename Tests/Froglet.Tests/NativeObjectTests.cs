using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class NativeObjectTests
{
    [Fact]
    public void CompileAndExecute_SupportsNativeMethodsAndProperties()
    {
        CounterModule module = new();
        FletHost host = CreateHost(module);
        FletCompilationResult compilation = FletCompilation
            .Create("var counter = createCounter(); counter.add(2); var result = counter.value;")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(2), result);
        Assert.Equal(2, module.Value);
    }

    [Fact]
    public void Execute_ReportsMemberAccessOnNonNativeValues()
    {
        FletHost host = CreateHost(new CounterModule());
        FletCompilationResult compilation = FletCompilation
            .Create("var number = 42; var result = number.value;", "member-error.flet")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET3004", execution.Error?.Code);
        Assert.Equal("Type 'Int' has no property 'value'.", execution.Error?.Message);
    }

    [Fact]
    public void Compile_ReportsUnknownMembersAndInvalidMethodArity()
    {
        FletHost host = CreateHost(new CounterModule());
        FletCompilationResult unknownMember = FletCompilation
            .Create("var counter = createCounter(); counter.missing();")
            .Compile(host);
        FletCompilationResult invalidArity = FletCompilation
            .Create("var counter = createCounter(); counter.add();")
            .Compile(host);

        var unknownDiagnostic = Assert.Single(unknownMember.Diagnostics);
        Assert.Equal("FLET1213", unknownDiagnostic.Code);
        Assert.Equal("Undefined native method 'missing'.", unknownDiagnostic.Message);
        var arityDiagnostic = Assert.Single(invalidArity.Diagnostics);
        Assert.Equal("FLET1205", arityDiagnostic.Code);
        Assert.Contains("expects 1 argument", arityDiagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_RejectsUnsafeNativeMembersInsideRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("var counter = createCounter(); on game.update(dt) { counter.reset(); }")
            .Compile(CreateHost(new CounterModule()));

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("counter.Counter.reset", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FletValue_PreservesNativeObjectIdentity()
    {
        FletValue first = FletValue.FromNativeObject("Counter", 7);
        FletValue same = FletValue.FromNativeObject("Counter", 7);
        FletValue otherType = FletValue.FromNativeObject("Sprite", 7);

        Assert.Equal(FletValueKind.NativeObject, first.Kind);
        Assert.Equal("Counter", first.NativeTypeName);
        Assert.Equal(7, first.AsNativeHandle());
        Assert.Equal("<Counter #7>", first.ToDisplayString());
        Assert.Equal(first, same);
        Assert.NotEqual(first, otherType);
        Assert.True(first.IsTruthy());
    }

    private static FletHost CreateHost(CounterModule module) => new FletHostBuilder()
        .AddModule(module, exposeGlobally: true)
        .AddModule(new TestGameFletModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class CounterModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("counter", new Version(1, 0, 0), FletApiVersion.V1);

        public long Value { get; private set; }

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("createCounter", 0, 0, CreateCounter, false, true);
            module.NativeProperty("Counter", "value", GetValue, true, false);
            module.NativeMethod("Counter", "add", 1, 1, Add, true, false);
            module.NativeMethod("Counter", "reset", 0, 0, Reset, false, false);
        }

        private static FletCallResult CreateCounter(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("Counter", 1));

        private FletCallResult GetValue(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(Value));

        private FletCallResult Add(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            Value += arguments[1].AsInteger();
            return FletCallResult.Success(FletValue.Null);
        }

        private FletCallResult Reset(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            Value = 0;
            return FletCallResult.Success(FletValue.Null);
        }
    }
}
