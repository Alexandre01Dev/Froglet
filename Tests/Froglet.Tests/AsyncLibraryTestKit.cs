using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Runs the programs of the std.actors, std.streams and host-clock tests: on the virtual machine, by default under a
/// <see cref="FletTestClock"/> so that timed code runs instantly and in one order, and on typed IL, which must print
/// the same: its futures follow the VM's rules (IlDynamicOperations.Futures.cs).
/// </summary>
internal static class AsyncLibraryTestKit
{
    public const long Budget = 50_000_000;

    public static FletHost CreateHost(TextWriter output, FletClock? clock = null) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .UseClock(clock ?? new FletTestClock())
        .Build();

    /// <summary>Runs <paramref name="source"/> on the VM and returns what it printed; the run must succeed.</summary>
    public static string Run(string source, FletClock? clock = null, string? path = null)
    {
        FletExecutionResult execution = Execute(source, out string output, clock, path);
        Assert.True(execution.IsSuccess, execution.Error?.ToString() + "\n--- output ---\n" + output);
        return output;
    }

    /// <summary>Runs <paramref name="source"/> on the VM and returns the result and what it printed.</summary>
    public static FletExecutionResult Execute(string source, out string output, FletClock? clock = null,
        string? path = null)
    {
        StringWriter writer = new();
        FletHost host = CreateHost(writer, clock);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host, path);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = Budget });
        output = writer.ToString().ReplaceLineEndings("\n");
        return execution;
    }

    /// <summary>Asserts that the program prints <paramref name="expected"/> on the VM and on typed IL alike.</summary>
    public static void AssertVmAndIlPrint(string source, string expected, string? path = null)
    {
        string wanted = expected.ReplaceLineEndings("\n");
        Assert.Equal(wanted, Run(source, path: path));
        (string output, string? error) = RunOnIl(source, path);
        Assert.True(error is null, error + "\n--- output ---\n" + output);
        Assert.Equal(wanted, output);
    }

    /// <summary>Asserts that typed IL compiles the program and runs it, its queue and timers included, without error.</summary>
    public static void AssertIlRuns(string source, string? path = null)
    {
        (string output, string? error) = RunOnIl(source, path);
        Assert.True(error is null, error + "\n--- output ---\n" + output);
    }

    /// <summary>
    /// Runs <paramref name="source"/> on typed IL, under a test clock unless <paramref name="clock"/> is given, and
    /// returns what it printed and the code of the error it failed with, if any; typed IL must compile it.
    /// </summary>
    public static (string Output, string? Error) RunOnIl(string source, string? path = null, FletClock? clock = null)
    {
        StringWriter writer = new();
        FletHost host = CreateHost(writer, clock);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host, path);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule module = il.Module!;
        string? error = null;
        try
        {
            module.Initialize();
        }
        catch (Exception exception)
        {
            error = module.DescribeFailure(exception, path ?? "<memory>").Code;
        }
        return (writer.ToString().ReplaceLineEndings("\n"), error);
    }
}
