using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Native functions with reified type parameters: the compiler resolves each type argument at the call and
/// passes its runtime type name as a hidden leading String, on every tier.
/// </summary>
public sealed class ReifiedNativeTests
{
    private sealed class ProbeModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("probe", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("typeOf", 1, 1,
                (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromString(Visible(arguments[0].AsString()))),
                functionInterface: new FletNativeFunctionInterface("The type argument.", "String", [],
                    typeParameters: ["T"]));
            module.NativeFunction("echo", 2, 2,
                (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(arguments[1]),
                functionInterface: new FletNativeFunctionInterface("The value, typed T.", "T",
                    [new FletNativeParameterInfo("value", "T")], typeParameters: ["T"]));
            module.NativeFunction("describe", 2, 2,
                (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromString(Visible(arguments[0].AsString()))),
                functionInterface: new FletNativeFunctionInterface("The static type of value.", "String",
                    [new FletNativeParameterInfo("value", "T")], typeParameters: ["T"]));
            module.NativeFunction("make", 1, 1,
                (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(FletValue.FromEnumOwning(FletTypeFacts.Result, "Err",
                    [
                        FletValue.FromError(new FletRuntimeError("PROBE", Visible(arguments[0].AsString()),
                            context.FilePath, context.Span, default))
                    ])),
                functionInterface: new FletNativeFunctionInterface("Pretends to build a T.", "Result<T, Error>", [],
                    typeParameters: ["T"]));
        }

        // Record names carry their nominal runtime key; the tests compare the visible part.
        private static string Visible(string runtimeType)
        {
            System.Text.StringBuilder text = new();
            bool inKey = false;
            foreach (char c in runtimeType)
            {
                if (c == '\u001F')
                    inKey = true;
                else if (c == '\u001E')
                    inKey = false;
                else if (!inKey)
                    text.Append(c);
            }
            return text.ToString();
        }
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new ProbeModule())
        .Build();

    private static string RunBoth(string source)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletExecutionResult vm = new FletVirtualMachine(compilation.Module!, vmHost).Execute();
        Assert.True(vm.IsSuccess, vm.Error?.ToString());

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using (FletIlCompiledModule module = il.Module!)
            module.Initialize();
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
        return vmOutput.ToString();
    }

    [Fact]
    public void TypeArguments_ComeFromTheCallTheArgumentsOrTheExpectedType()
    {
        string output = RunBoth("""
            record Point { x: Int }
            print(probe.typeOf<Int>(), probe.typeOf<List<Point>>(), probe.typeOf<Map<String, Float?>>());
            print(probe.describe(3), probe.describe([1.5]), probe.describe(Point(x: 1)));
            Int32 small = 4;
            print(probe.describe(small), probe.echo(small) + 1);
            Result<Point, Error> made = probe.make();
            print(made);
            print(probe.typeOf());
            """);
        Assert.Equal(
            "Int List<Point> Map<String, Float?>\nInt List<Float> Point\nInt32 5\nErr(Error(PROBE): Point)\nAny\n",
            output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void TheResultType_IsInstantiated()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create("""
            String text = probe.echo(3);
            """).Compile(host);
        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Fact]
    public void ArityAndTypeArgumentCount_AreChecked()
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult tooMany = FletCompilation.Create("print(probe.echo(1, 2));").Compile(host);
        Assert.Contains(tooMany.Diagnostics, diagnostic => diagnostic.Code == "FLET1205");
        FletCompilationResult wrongCount = FletCompilation.Create("print(probe.typeOf<Int, Int>());").Compile(host);
        Assert.Contains(wrongCount.Diagnostics, diagnostic => diagnostic.Code == "FLET1278");
    }

    [Fact]
    public void Registration_CountsTheHiddenArguments()
    {
        FletModuleBuilder.ValidateForTests(1, 1,
            new FletNativeFunctionInterface("x", "T", [], typeParameters: ["T"]));
        Assert.Throws<ArgumentException>(() => FletModuleBuilder.ValidateForTests(0, 0,
            new FletNativeFunctionInterface("x", "T", [], typeParameters: ["T"])));
        Assert.Throws<ArgumentException>(() => new FletNativeFunctionInterface("x", "T",
            [new FletNativeParameterInfo("values", "Any")], isVariadic: true, typeParameters: ["T"]));
        Assert.Throws<ArgumentException>(() => new FletNativeFunctionInterface("x", "T", [],
            typeParameters: ["T", "T"]));
    }

    [Fact]
    public void TheInterfaceFile_ShowsTheTypeParameters()
    {
        FletHost host = CreateHost(TextWriter.Null);
        string contract = FletLibraryInterfaceGenerator.Generate(host, "probe");
        Assert.Contains("native fun echo<T>(value: T): T;", contract);
        Assert.Contains("native fun make<T>(): Result<T, Error>;", contract);
    }

    [Fact]
    public void ANativeModuleName_QualifiesItsFunctions_UnlessAVariableShadowsIt()
    {
        Assert.Equal("Int\n", RunBoth("print(probe.typeOf<Int>());").Replace("\r\n", "\n"));
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult shadowed = FletCompilation.Create("""
            Map<String, Int> probe = { describe: 1 };
            print(probe.length);
            """).Compile(host);
        Assert.True(shadowed.IsSuccess, string.Join(Environment.NewLine, shadowed.Diagnostics));
    }
}
