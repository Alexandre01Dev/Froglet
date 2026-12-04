using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A native method that returns a new list needs the object runtime from its call context. The VM always passed it;
/// typed IL did not for native methods (IlDynamicOperations.InvokeNative), so such a method failed there only.
/// </summary>
public sealed class IlNativeRuntimeTests
{
    private const string Source = """
        var bag = makeBag(3);
        var items = bag.items();
        print(items, items.length);
        Bag typed = makeBag(2);
        print(typed.items());
        print(numbers(4));
        """;

    // [0, 1, 2] 3 — then [0, 1] — then [0, 1, 2, 3] from a native function, which always had the runtime.
    private const string Expected = "[0, 1, 2] 3\n[0, 1]\n[0, 1, 2, 3]\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANativeMethodReturnsANewListOnTheVmAndOnTypedIl(bool useIl)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new BagModule(), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(Source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        if (useIl)
        {
            FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
            Assert.True(il.IsSuccess, il.FailureReason);
            using FletIlCompiledModule module = il.Module!;
            try
            {
                module.Initialize();
            }
            catch (System.Reflection.TargetInvocationException exception) when (exception.InnerException is not null)
            {
                throw exception.InnerException;
            }
        }
        else
        {
            FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();
            Assert.True(execution.IsSuccess, execution.Error?.ToString());
        }
        Assert.Equal(Expected, output.ToString().ReplaceLineEndings("\n"));
    }

    private sealed class BagModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("bags", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeObjectType<Bag>("Bag", "Holds a count.");
            module.NativeFunction("makeBag", 1, 1,
                (ref FletCallContext context, ReadOnlySpan<FletValue> a) =>
                    FletCallResult.Success(context.RegisterNativeObject("Bag", new Bag(a[0].AsInteger()))),
                functionInterface: new FletNativeFunctionInterface("Creates a bag.", "Bag",
                    [new FletNativeParameterInfo("count", FletTypeFacts.Int)]));
            module.NativeFunction("numbers", 1, 1,
                (ref FletCallContext context, ReadOnlySpan<FletValue> a) => Range(ref context, a[0].AsInteger()),
                functionInterface: new FletNativeFunctionInterface("0, 1, … n - 1.", "List<Int>",
                    [new FletNativeParameterInfo("n", FletTypeFacts.Int)]));
            module.NativeMethod("Bag", "items", 0, 0,
                (ref FletCallContext context, ReadOnlySpan<FletValue> a) =>
                    Range(ref context, context.ResolveNativeObject<Bag>("Bag", a[0]).Count),
                memberInterface: new FletNativeMemberInterface("0, 1, … count - 1, as a new list.", "List<Int>"));
        }

        private static FletCallResult Range(ref FletCallContext context, long n)
        {
            if (context.Runtime is not { } runtime)
                return FletCallResult.Failure("FLET2001", "no object runtime in the call context");
            FletValue[] items = new FletValue[n];
            for (int i = 0; i < n; i++)
                items[i] = FletValue.FromInteger(i);
            return FletCallResult.Success(runtime.AdoptList(items));
        }
    }

    private sealed class Bag(long count)
    {
        public long Count { get; } = count;
    }
}
