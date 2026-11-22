using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Fory;
using Froglet.Fory.Codecs;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>Runs one Froglet program with the fory and codec modules on the virtual machine and on typed IL.</summary>
internal static class ForyTestRunner
{
    public static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddForyModules()
        .Build();

    public static string RunVm(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString() + Environment.NewLine + output);
        return output.ToString();
    }

    /// <summary>Runs on typed IL and fails if the module fell back to the virtual machine.</summary>
    public static string RunIl(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using (FletIlCompiledModule module = il.Module!)
            module.Initialize();
        return output.ToString();
    }

    /// <summary>The output of both tiers, which must agree.</summary>
    public static string RunBoth(string source)
    {
        string vm = RunVm(source);
        string il = RunIl(source);
        Assert.Equal(vm, il);
        return vm;
    }

    public static IReadOnlyList<string> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
}
