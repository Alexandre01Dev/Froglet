using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ReferenceTests
{
    [Fact]
    public void Parse_PreservesRefAliasesParametersAndArguments()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun change(ref value: Int): Void {
                ref var alias = value;
                alias += 10;
            }
            Int test = 5;
            change(ref test);
            """);

        Assert.Empty(tree.Diagnostics);
        FunctionDeclarationSyntax function = Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.True(Assert.Single(function.Parameters).IsReference);
        VariableDeclarationSyntax alias = Assert.IsType<VariableDeclarationSyntax>(function.Body.Statements[0]);
        Assert.True(alias.IsReference);
        CallExpressionSyntax call = Assert.IsType<CallExpressionSyntax>(
            Assert.IsType<ExpressionStatementSyntax>(tree.Root.Statements[2]).Expression);
        Assert.IsType<ReferenceExpressionSyntax>(Assert.Single(call.Arguments));
    }

    [Fact]
    public void Execute_RefParameterMutatesGlobalVariable()
    {
        const string source = """
            Int test = 5;
            fun addTen(ref value: Int): Void {
                value += 10;
            }
            addTen(ref test);
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("test", out FletValue value));
        Assert.Equal(FletValue.FromInteger(15), value);
    }

    [Fact]
    public void Execute_RefAliasCanForwardAnotherReference()
    {
        const string source = """
            Int test = 5;
            fun addTen(ref value: Int): Void {
                value += 10;
            }
            fun forward(ref value: Int): Void {
                ref alias = value;
                addTen(ref alias);
            }
            forward(ref test);
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("test", out FletValue value));
        Assert.Equal(FletValue.FromInteger(15), value);
    }

    [Fact]
    public void Execute_RefArgumentCanTargetFrogletField()
    {
        const string source = """
            class Counter {
                var value: Int = 5;
            }
            fun addTen(ref value: Int): Void {
                value += 10;
            }
            Counter counter = Counter();
            addTen(ref counter.value);
            var result = counter.value;
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("result", out FletValue result));
        Assert.Equal(FletValue.FromInteger(15), result);
    }

    [Fact]
    public void Execute_RefAliasTargetsWritableNativePropertyInRealTimeEvent()
    {
        MutableBoxModule module = new();
        FletHost host = new FletHostBuilder().AddModule(module, exposeGlobally: true).Build();
        const string source = """
            Box box = createBox();
            on game.update(dt: Float) {
                ref value = box.value;
                value += 1;
            }
            """;
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletExecutionResult update = vm.InvokeEvent("game.update", [FletValue.FromFloat(1.0 / 60.0)]);

        Assert.True(update.IsSuccess, update.Error?.ToString());
        Assert.Equal(1, module.Value);
    }

    [Fact]
    public void Compile_ReportsInvalidRefUsage()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult missingModifier = FletCompilation.Create("""
            Int test = 5;
            fun change(ref value: Int): Void { value += 1; }
            change(test);
            """).Compile(host);
        FletCompilationResult extraModifier = FletCompilation.Create("""
            Int test = 5;
            fun read(value: Int): Int { return value; }
            read(ref test);
            """).Compile(host);
        FletCompilationResult constantTarget = FletCompilation.Create("""
            const Int test = 5;
            fun change(ref value: Int): Void { value += 1; }
            change(ref test);
            """).Compile(host);
        FletCompilationResult typeMismatch = FletCompilation.Create("""
            Int test = 5;
            fun change(ref value: Float): Void { value += 1; }
            change(ref test);
            """).Compile(host);

        Assert.Contains(missingModifier.Diagnostics, diagnostic => diagnostic.Code == "FLET1233");
        Assert.Contains(extraModifier.Diagnostics, diagnostic => diagnostic.Code == "FLET1233");
        Assert.Contains(constantTarget.Diagnostics, diagnostic => diagnostic.Code == "FLET1231");
        Assert.Contains(typeMismatch.Diagnostics, diagnostic => diagnostic.Code == "FLET1230");
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private sealed class MutableBoxModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("box", new Version(1, 0, 0), FletApiVersion.V1);

        public long Value { get; private set; }

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction(
                "createBox",
                0,
                0,
                CreateBox,
                false,
                true,
                new FletNativeFunctionInterface("Creates a mutable box.", "Box", []));
            module.NativeProperty(
                "Box",
                "value",
                GetValue,
                true,
                false,
                new FletNativeMemberInterface("Gets or sets the value.", FletTypeFacts.Int),
                SetValue);
        }

        private static FletCallResult CreateBox(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromNativeObject("Box", 1));

        private FletCallResult GetValue(
            ref FletCallContext context,
            ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromInteger(Value));

        private FletCallResult SetValue(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            Value = arguments[1].AsInteger();
            return FletCallResult.Success(FletValue.FromInteger(Value));
        }
    }
}
