using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class NativeInterfaceTests
{
    [Fact]
    public void Host_ExposesDocumentedNativeInterfaces()
    {
        FletHost host = CreateHost();

        NativeFunctionDescriptor function = Assert.Single(host.GetFunctionsForModule("documented"));
        Assert.Equal("Creates a widget with the requested X coordinate.", function.Summary);
        Assert.Equal("Widget", function.ReturnTypeName);
        Assert.Equal("createWidget(x: Number): Widget", function.Signature);
        FletNativeParameterInfo parameter = Assert.Single(function.Parameters);
        Assert.Equal("Initial X coordinate.", parameter.Description);

        NativeEventDescriptor nativeEvent = Assert.Single(host.GetEventsForModule("documented"));
        Assert.Equal("documented.changed", nativeEvent.Name);
        Assert.True(nativeEvent.IsRealTime);
        Assert.False(nativeEvent.MayAllocate);
        Assert.Equal("documented host", nativeEvent.Emitter);
    }

    [Fact]
    public void CompileAndExecute_UsesNativeInterfaceTypes()
    {
        const string source = """
            import documented.createWidget;

            Widget widget = createWidget(42);
            Int result = widget.x;
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "native-interface.flet").Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(42), result);
    }

    [Fact]
    public void Compile_ReportsNativeParameterTypeMismatches()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("import documented.createWidget; createWidget(\"wrong\");", "native-type-error.flet")
            .Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1216", diagnostic.Code);
        Assert.Contains("native parameter 'x'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InterfaceGenerator_EmitsNavigableDocumentedDeclarations()
    {
        FletHost host = CreateHost();

        Assert.True(host.TryGetModuleInfo("documented", out FletModuleInfo? module));
        Assert.Equal("documented.fleti", module?.InterfaceFileName);
        string source = FletLibraryInterfaceGenerator.Generate(host, "documented");

        Assert.Contains("module documented;", source, StringComparison.Ordinal);
        Assert.Contains("/// Creates a widget with the requested X coordinate.", source, StringComparison.Ordinal);
        Assert.Contains("/// @param x Initial X coordinate.", source, StringComparison.Ordinal);
        Assert.Contains("native fun createWidget(x: Number): Widget;", source, StringComparison.Ordinal);
        Assert.Contains("native event documented.changed(widget: Widget);", source, StringComparison.Ordinal);
        Assert.Contains("/// Real-time: yes. Allocation during delivery: none.", source, StringComparison.Ordinal);
        Assert.Contains("/// Emitter: documented host.", source, StringComparison.Ordinal);
        Assert.Contains("native type Widget {", source, StringComparison.Ordinal);
        Assert.Contains("native property x: Int;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeEventInterface_RejectsOptionalAndDuplicateParameters()
    {
        Assert.Throws<ArgumentException>(() => new FletNativeEventInterface(
            "Invalid optional event.",
            [new FletNativeParameterInfo("value", FletTypeFacts.Int, IsOptional: true)]));
        Assert.Throws<ArgumentException>(() => new FletNativeEventInterface(
            "Invalid duplicate event.",
            [
                new FletNativeParameterInfo("value", FletTypeFacts.Int),
                new FletNativeParameterInfo("value", FletTypeFacts.Int)
            ]));
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new DocumentedModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class DocumentedModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new(
            "documented",
            new Version(1, 0, 0),
            FletApiVersion.V1,
            "documented.fleti");

        public void Register(FletModuleBuilder module)
        {
            module.NativeEvent(
                "documented.changed",
                new FletNativeEventInterface(
                    "Runs after a documented widget changes.",
                    [new FletNativeParameterInfo("widget", "Widget", Description: "Changed widget.")],
                    isRealTime: true,
                    mayAllocate: false,
                    emitter: "documented host"));
            module.NativeFunction(
                "createWidget",
                1,
                1,
                CreateWidget,
                realTimeSafe: false,
                mayAllocate: true,
                functionInterface: new FletNativeFunctionInterface(
                    "Creates a widget with the requested X coordinate.",
                    "Widget",
                    [new FletNativeParameterInfo("x", FletTypeFacts.Number, false, "Initial X coordinate.")]));
            module.NativeProperty(
                "Widget",
                "x",
                GetX,
                true,
                false,
                new FletNativeMemberInterface("Returns the Widget X coordinate.", FletTypeFacts.Int));
        }

        private static FletCallResult CreateWidget(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("Widget", (long)arguments[0].AsFloat()));

        private static FletCallResult GetX(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(arguments[0].AsNativeHandle()));
    }
}
