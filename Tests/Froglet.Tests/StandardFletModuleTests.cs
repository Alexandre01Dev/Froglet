using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class StandardFletModuleTests
{
    [Fact]
    public void Str_ExposesItsDisplaySignatureAndRuntimeSafetyMetadata()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();

        NativeFunctionDescriptor function = Assert.Single(
            host.GetFunctionsForModule("std"), candidate => candidate.Name == "str");

        Assert.Equal("str(value: Any): String", function.Signature);
        Assert.False(function.RealTimeSafe);
        Assert.True(function.MayAllocate);

        FletCompilationResult compilation = FletCompilation.Create("var rendered = str(42);").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(vm.TryGetGlobal("rendered", out FletValue rendered));
        Assert.Equal(FletValue.FromString("42"), rendered);
    }
}
