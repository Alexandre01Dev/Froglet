using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A value thrown out of an exported method that C# calls through a handle. Froglet may throw any value, and typed
/// IL used to assume an Error: a thrown String escaped as an <see cref="InvalidOperationException"/> instead of
/// coming back as a failed <see cref="FletExecutionResult"/>, as it does on the virtual machine.
/// </summary>
public sealed class IlHostCallErrorTests
{
    private const string Source = """
        class SaveError extends Error {
            String slot;
        }

        export class Thrower {
            static fun text(): Int { throw "boom"; }
            static fun error(): Int { throw Error("BROKEN", "broken"); }
            static fun subclass(): Int { throw SaveError("slot-1"); }
            static fun fine(): Int { return 7; }
            fun method(): Int { throw "from a method"; }
        }

        export Thrower thrower = Thrower();
        """;

    [Theory]
    [InlineData("text")]
    [InlineData("error")]
    [InlineData("subclass")]
    public void ThrowingStaticMethod_FailsTheSameWayOnIlAsOnTheVm(string methodName)
    {
        using FletVirtualMachine vm = StartVm();
        using FletIlCompiledModule il = StartIl();

        FletExecutionResult onVm = vm.GetExportedType("Thrower").GetStaticMethod(methodName).Invoke([]);
        FletExecutionResult onIl = il.GetExportedType("Thrower").GetStaticMethod(methodName).Invoke([]);

        Assert.False(onVm.IsSuccess);
        Assert.False(onIl.IsSuccess);
        Assert.Equal(onVm.Error!.Code, onIl.Error!.Code);
        Assert.Equal(onVm.Error.Message, onIl.Error.Message);
    }

    [Fact]
    public void ThrowingInstanceMethod_FailsOnIl_AndTheModuleStaysUsable()
    {
        using FletVirtualMachine vm = StartVm();
        using FletIlCompiledModule il = StartIl();

        FletExecutionResult onVm = vm.GetExportedObject("thrower").GetMethod("method").Invoke([]);
        FletExecutionResult onIl = il.GetExportedObject("thrower").GetMethod("method").Invoke([]);

        Assert.Equal("FLET4000", onIl.Error?.Code);
        Assert.Equal("from a method", onIl.Error?.Message);
        Assert.Equal(onVm.Error?.Code, onIl.Error?.Code);
        Assert.Equal(onVm.Error?.Message, onIl.Error?.Message);
        Assert.Equal(7, il.GetExportedType("Thrower").GetStaticMethod("fine").Invoke([]).Value.AsInteger());
    }

    private static FletVirtualMachine StartVm()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(Source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return vm;
    }

    private static FletIlCompiledModule StartIl()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(Source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        il.Module!.Initialize();
        return il.Module;
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();
}
