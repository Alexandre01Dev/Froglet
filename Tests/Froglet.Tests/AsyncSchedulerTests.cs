using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A8 item 4: continuations always run on the scheduler — the host's when it supplies one, the VM's own queue
/// otherwise — and never synchronously, whichever thread completed the Future.
/// </summary>
public sealed class AsyncSchedulerTests
{
    private const string Program = """
        fun step(label: String): Int {
            print(label, "starts");
            var value = await Future.resolved(1);
            print(label, "resumes");
            return value;
        }
        step("a").detach();
        step("b").detach();
        print("module done");
        """;

    [Fact]
    public void AHostSchedulerReceivesEveryContinuationAndExecuteReturnsBeforeAnyRuns()
    {
        FletQueueScheduler scheduler = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .UseScheduler(scheduler)
            .Build();
        using FletVirtualMachine vm = new(TypeSystemTestKit.Compile(Program, host).Module!, host);

        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Same(scheduler, vm.Scheduler);
        Assert.Equal("a starts\nb starts\nmodule done\n", Normalize(output));
        Assert.Equal(2, scheduler.PendingCount);

        scheduler.Drain();
        Assert.Equal("a starts\nb starts\nmodule done\na resumes\nb resumes\n", Normalize(output));
        Assert.Empty(vm.TakeAsyncFailures());
    }

    [Fact]
    public void WithoutAHostSchedulerEachEntryPointSettlesWhatItQueued()
    {
        StringWriter output = new();
        FletHost host = TypeSystemTestKit.CreateHost(output);
        using FletVirtualMachine vm = new(TypeSystemTestKit.Compile(Program + """
            fun later(): Int { await Future.resolved(0); print("later resumes"); return 5; }
            event poke();
            on poke() async { await Future.resolved(0); print("handler resumes"); }
            """, host).Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("a starts\nb starts\nmodule done\na resumes\nb resumes\n", Normalize(output));

        FletExecutionResult invoked = vm.InvokeFunction("later");
        Assert.True(invoked.IsSuccess, invoked.Error?.ToString());
        Assert.True(invoked.Value.AsFuture().TryGetResult(out FletValue result));
        Assert.Equal("Ok(5)", result.ToDisplayString());

        Assert.True(vm.InvokeEvent("poke").IsSuccess);
        Assert.EndsWith("later resumes\nhandler resumes\n", Normalize(output), StringComparison.Ordinal);
    }

    [Fact]
    public void AFutureCompletedOnAnotherThreadResumesItsAwaiterOnTheThreadThatDrains()
    {
        // A native returns a pending Future and completes it from the thread pool, as an I/O completion would.
        FletEventLoop loop = new();
        StringWriter output = new();
        int completingThread = -1;
        int resumingThread = -1;
        FletModuleBuilderModule delays = new("delays", module =>
        {
            module.NativeFunction("delayed", 1, 1, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            {
                FletFuture future = new(loop, 1);
                FletValue value = arguments[0];
                Task.Run(() =>
                {
                    Thread.Sleep(20);
                    completingThread = Environment.CurrentManagedThreadId;
                    future.Complete(FletValue.FromEnumValue(new FletEnumValue(FletTypeFacts.Result, "Ok", [value])));
                });
                return FletCallResult.Success(FletValue.FromFuture(future));
            }, realTimeSafe: false, mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface("Completes later, elsewhere.", "Future<Int>",
                [new FletNativeParameterInfo("value", FletTypeFacts.Int, false, "The value.")]));
            module.NativeFunction("threadId", 0, 0, (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            {
                resumingThread = Environment.CurrentManagedThreadId;
                return FletCallResult.Success(FletValue.Null);
            }, realTimeSafe: true, mayAllocate: false,
            functionInterface: new FletNativeFunctionInterface("Records the thread.", FletTypeFacts.Void, []));
        });
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(delays, exposeGlobally: true)
            .UseScheduler(loop)
            .Build();
        using FletVirtualMachine vm = new(TypeSystemTestKit.Compile("""
            var done = false;
            fun wait(): Int {
                var value = await delayed(7);
                threadId();
                print("resumed with", value);
                done = true;
                return value;
            }
            wait().detach();
            """, host).Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        int drainingThread = Environment.CurrentManagedThreadId;
        bool finished = loop.RunUntil(() => vm.TryGetGlobal("done", out FletValue done) && done.AsBoolean(),
            TimeSpan.FromSeconds(10));

        Assert.True(finished, "The continuation never ran.");
        Assert.Equal("resumed with 7\n", Normalize(output));
        Assert.NotEqual(-1, completingThread);
        Assert.Equal(drainingThread, resumingThread);
        Assert.Empty(vm.TakeAsyncFailures());
    }

    [Fact]
    public void AHostCollectsAsyncFailuresItsSchedulerRan()
    {
        FletQueueScheduler scheduler = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .UseScheduler(scheduler)
            .Build();
        using FletVirtualMachine vm = new(TypeSystemTestKit.Compile("""
            fun broken(): Int { await Future.resolved(0); throw Error("Broken", "it broke"); }
            broken().detach();
            Future.resolved(1).then(fun(result) { throw Error("Callback", "callback broke"); });
            """, host).Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        scheduler.Drain();
        IReadOnlyList<FletRuntimeError> failures = vm.TakeAsyncFailures();

        Assert.Equal(["Callback", "FLET2032"], failures.Select(failure => failure.Code).ToArray());
        Assert.Contains("it broke", failures[1].Message, StringComparison.Ordinal);
        Assert.Empty(vm.TakeAsyncFailures());
    }

    private static string Normalize(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n");

    private sealed class FletModuleBuilderModule(string name, Action<FletModuleBuilder> register) : IFletModule
    {
        public FletModuleInfo Info { get; } = new(name, new Version(0, 1, 0), FletApiVersion.V1, $"{name}.fleti");

        public void Register(FletModuleBuilder module) => register(module);
    }
}
