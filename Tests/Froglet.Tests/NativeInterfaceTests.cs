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

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new DocumentedModule())
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class DocumentedModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("documented", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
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
            module.NativeProperty("Widget", "x", GetX, true, false);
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
