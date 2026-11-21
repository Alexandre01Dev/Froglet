using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Runs the programs of the std.actors, std.streams and host-clock tests: on the virtual machine, by default under a
/// <see cref="FletTestClock"/> so that timed code runs instantly and in one order, and on typed IL, which refuses
/// them with exactly the async code (FLETIL1407) so the module stays on the VM.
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

    /// <summary>
    /// Asserts that the program prints <paramref name="expected"/> on the VM and that typed IL refuses it for being
    /// async, and for nothing else: the libraries use nothing typed IL lacks but its scheduler.
    /// </summary>
    public static void AssertVmPrintsAndIlStaysOnVm(string source, string expected, string? path = null)
    {
        Assert.Equal(expected.ReplaceLineEndings("\n"), Run(source, path: path));
        AssertIlRefusesForAsyncOnly(source, path);
    }

    public static void AssertIlRefusesForAsyncOnly(string source, string? path = null)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host, path);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.False(il.IsSuccess, "Typed IL was expected to refuse an async module.");
        Assert.Equal("FLETIL1407", il.Reason!.Id);
    }
}
