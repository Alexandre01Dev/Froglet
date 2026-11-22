using System.Runtime.CompilerServices;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Runs the std.workers programs (FROGLET_SPEC.md §10.6): on the virtual machine, with workers on the virtual machine or
/// on typed IL, always under a deadline, since a program with threads that misbehaves hangs rather than fails.
/// </summary>
internal static class WorkerTestKit
{
    public const int TestTimeout = 120_000;
    public const long Budget = 200_000_000;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    public const string Imports = "import std.workers.{ Affinity, Band, bands }\n";

    public static FletHost CreateHost(TextWriter output, FletWorkerTier tier = FletWorkerTier.VirtualMachine) =>
        new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new ProbeModule(), exposeGlobally: true)
            .RunWorkersOn(tier)
            .Build();

    /// <summary>Runs a program that must succeed and returns what it printed.</summary>
    public static async Task<string> Run(string source, FletWorkerTier tier = FletWorkerTier.VirtualMachine)
    {
        (FletExecutionResult execution, string output) = await Execute(source, tier);
        Assert.True(execution.IsSuccess, execution.Error + "\n--- output ---\n" + output);
        return output;
    }

    /// <summary>Runs a program and returns its result and output, failing the test if it outlives the deadline.</summary>
    public static Task<(FletExecutionResult Execution, string Output)> Execute(
        string source,
        FletWorkerTier tier = FletWorkerTier.VirtualMachine) =>
        Bounded(() =>
        {
            StringWriter writer = new();
            FletHost host = CreateHost(writer, tier);
            FletCompilationResult compilation = TypeSystemTestKit.Compile(Imports + source, host);
            using FletVirtualMachine vm = new(compilation.Module!, host);
            FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = Budget });
            return (execution, writer.ToString().ReplaceLineEndings("\n"));
        });

    /// <summary>The diagnostic codes of a program that must not compile.</summary>
    public static IReadOnlyList<string> Errors(string source)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(Imports + source).Compile(host);
        Assert.False(compilation.IsSuccess, "The program was expected not to compile.");
        return compilation.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray();
    }

    /// <summary>The diagnostics of a program that must not compile, as "CODE: message" lines.</summary>
    public static IReadOnlyList<string> Messages(string source)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(Imports + source).Compile(host);
        return compilation.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}").ToArray();
    }

    /// <summary>Asserts that a program compiles, without running it.</summary>
    public static void Compiles(string source)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(Imports + source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
    }

    public static async Task<T> Bounded<T>(Func<T> work)
    {
        Task<T> task = Task.Factory.StartNew(work, TaskCreationOptions.LongRunning);
        return await task.WaitAsync(Deadline);
    }

    /// <summary>Runs a check on its own thread under the deadline, so a test that would hang fails instead.</summary>
    public static async Task Bounded(Action work)
    {
        Task task = Task.Factory.StartNew(work, TaskCreationOptions.LongRunning);
        await task.WaitAsync(Deadline);
    }

    /// <summary>
    /// <c>identity(value)</c>: a number for the .NET object behind a value. <c>trackedChannel()</c>: a WorkerChannel
    /// holding one List the host made; <c>isTracked(value)</c>: whether a value is that very List. Together they show
    /// that a moved List is the same object on the other side, not a copy, without the program ever sharing it.
    /// </summary>
    private sealed class ProbeModule : IFletModule
    {
        private object? _tracked;

        public FletModuleInfo Info { get; } = new("probe", new Version(1, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("identity", 1, 1,
                (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletCallResult.Success(
                    FletValue.FromInteger(arguments[0].RawReference is { } reference
                        ? RuntimeHelpers.GetHashCode(reference)
                        : 0)),
                realTimeSafe: true, mayAllocate: false,
                new FletNativeFunctionInterface("The identity of the object behind a value.", "Int",
                    [new FletNativeParameterInfo("value", "Any", false, "Any value.")]));
            module.NativeFunction("trackedChannel", 0, 0,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                {
                    FletList list = new(1, [FletValue.FromFloat(1), FletValue.FromFloat(2), FletValue.FromFloat(3)]);
                    _tracked = list;
                    Froglet.Runtime.Workers.FletWorkerChannel channel = new(0);
                    channel.Send(FletValue.FromList(list), null);
                    return FletCallResult.Success(FletValue.FromShared(channel));
                },
                realTimeSafe: false, mayAllocate: true,
                new FletNativeFunctionInterface("A channel holding one List the host remembers.", "WorkerChannel",
                    []));
            module.NativeFunction("isTracked", 1, 1,
                (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletCallResult.Success(
                    FletValue.FromBoolean(_tracked is not null && ReferenceEquals(arguments[0].RawReference, _tracked))),
                realTimeSafe: true, mayAllocate: false,
                new FletNativeFunctionInterface("Whether the value is the List trackedChannel made.", "Bool",
                    [new FletNativeParameterInfo("value", "Any", false, "Any value.")]));
        }
    }
}
