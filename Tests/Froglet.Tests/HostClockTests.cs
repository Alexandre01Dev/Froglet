using System.Diagnostics;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The host clock behind <c>now()</c> and <c>sleep(duration)</c> (FROGLET_SPEC.md §10.3): timers kept by the VM and
/// fired on its scheduler, a test clock that jumps to the next timer once nothing else is runnable, and
/// <c>Future.cancel()</c> for a sleep nobody needs anymore.
/// </summary>
public sealed class HostClockTests
{
    [Fact]
    public void ATestClockFiresTimersByDeadlineThenByCreationWithoutWaiting()
    {
        Stopwatch wall = Stopwatch.StartNew();
        string output = AsyncLibraryTestKit.Run("""
            fun after(label: String, delay: Duration) {
                await sleep(delay);
                print(label, "at", now());
            }
            fun main() {
                print("start", now());
                var jobs = [after("c", 30ms), after("a", 10ms), after("b1", 20ms), after("b2", 20ms), after("long", 10min)];
                for (job in jobs) { await job; }
                print("end", now());
            }
            main().detach();
            """);

        Assert.Equal("start 0\na at 0.01\nb1 at 0.02\nb2 at 0.02\nc at 0.03\nlong at 600\nend 600\n", output);
        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(30), "A test clock jumps instead of sleeping.");
    }

    [Fact]
    public void ACancelledSleepNeverCompletesAndTheRunDoesNotWaitForIt()
    {
        string output = AsyncLibraryTestKit.Run("""
            fun main() {
                var stale = sleep(1min);
                stale.then(fun(result) { print("must not run"); });
                print("cancel", stale.cancel(), "again", stale.cancel());
                var done = sleep(5ms);
                await done;
                print("after a fired timer", done.cancel(), "other futures", Future.resolved(1).cancel());
                print("now", now());
            }
            main().detach();
            """);

        Assert.Equal("cancel true again false\nafter a fired timer false other futures false\nnow 0.005\n", output);
    }

    [Fact]
    public void ZeroAndNegativeSleepsWaitForTheNextTimerTurnAfterRunnableWork()
    {
        string output = AsyncLibraryTestKit.Run("""
            fun main() {
                var order = [];
                var zero = sleep(0s).then(fun(result) { order.add("zero"); });
                var negative = sleep(-1s).then(fun(result) { order.add("negative"); });
                await Future.resolved(0);
                order.add("runnable");
                await sleep(1ms);
                print(str(order), now());
            }
            main().detach();
            """);

        Assert.Equal("[runnable, zero, negative] 0.001\n", output);
    }

    [Fact]
    public void SleepRefusesADurationThatIsNotFinite()
    {
        FletExecutionResult execution = AsyncLibraryTestKit.Execute("""
            fun main() {
                var endless = 1s;
                for (i in 0..1100) { endless = endless * 2.0; }
                await sleep(endless);
            }
            main().detach();
            """, out _);

        Assert.False(execution.IsSuccess);
        Assert.Contains("FLET3002", execution.Error!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ATimerLoopUnderATestClockStillStopsAtTheInstructionBudget()
    {
        StringWriter output = new();
        FletHost host = AsyncLibraryTestKit.CreateHost(output);
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            fun forever() {
                while (true) { await sleep(1s); }
            }
            forever().detach();
            """, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = 20_000 });

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET5001", execution.Error!.Code);
    }

    [Fact]
    public void TheRealClockWaitsForTimersAndACancelledOneDoesNotHoldTheRun()
    {
        Stopwatch wall = Stopwatch.StartNew();
        string output = AsyncLibraryTestKit.Run("""
            fun after(label: String, delay: Duration) {
                await sleep(delay);
                print(label);
            }
            fun main() {
                var started = now();
                var forgotten = sleep(1min);
                var jobs = [after("second", 40ms), after("first", 20ms)];
                for (job in jobs) { await job; }
                print("waited", now() - started >= 40ms, "cancelled", forgotten.cancel());
            }
            main().detach();
            """, FletClock.System);

        Assert.Equal("first\nsecond\nwaited true cancelled true\n", output);
        Assert.True(wall.Elapsed < TimeSpan.FromSeconds(30), "A cancelled sleep must not keep the run waiting.");
    }

    /// <summary>
    /// A real clock that runs at half the speed of the wall: the operating system's sleeps and timers wake once the
    /// wall time has passed, before the clock reaches the deadline, as Linux wakes a fraction of a millisecond early
    /// (it drops the fraction of a 149.6 ms wait: the corpus program `async-sleep-timers` printed `waited false`).
    /// </summary>
    private sealed class HalfSpeedClock : FletClock
    {
        private readonly long _origin = Stopwatch.GetTimestamp();

        public override TimeSpan Now => Stopwatch.GetElapsedTime(_origin) / 2;
    }

    private const string SleepsThenMeasures = """
        fun main() {
            var started = now();
            await sleep(30ms);
            var first = now() - started;
            await sleep(10ms);
            print("waited", first >= 30ms, now() - started >= 40ms);
        }
        main().detach();
        """;

    [Fact]
    public void ASleepNeverEndsBeforeItsDurationHasPassedOnTheRealClock()
    {
        Assert.Equal("waited true true\n", AsyncLibraryTestKit.Run(SleepsThenMeasures, new HalfSpeedClock()));
        (string output, string? error) = AsyncLibraryTestKit.RunOnIl(SleepsThenMeasures, clock: new HalfSpeedClock());
        Assert.True(error is null, error + "\n--- output ---\n" + output);
        Assert.Equal("waited true true\n", output);
    }

    [Fact]
    public void WithAHostSchedulerARealTimerWokenEarlyWaitsForTheRestOfItsDuration()
    {
        FletEventLoop loop = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .UseScheduler(loop)
            .UseClock(new HalfSpeedClock())
            .Build();
        FletCompilationResult compilation = TypeSystemTestKit.Compile(SleepsThenMeasures, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.True(loop.RunUntil(() => output.ToString().Contains("waited", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30)));
        Assert.Equal("waited true true\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.Empty(vm.TakeAsyncFailures());
    }

    [Fact]
    public void WithAHostSchedulerRealTimersArePostedToItWhenDue()
    {
        FletEventLoop loop = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .UseScheduler(loop)
            .Build();
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            var finished = false;
            fun main() {
                await sleep(20ms);
                print("woke");
                finished = true;
            }
            main().detach();
            """, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(1, vm.PendingTimerCount);
        Assert.True(loop.RunUntil(() => output.ToString().Contains("woke", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30)));
        Assert.Equal(0, vm.PendingTimerCount);
        Assert.Empty(vm.TakeAsyncFailures());
    }

    [Fact]
    public void WithAHostSchedulerATestClockMovesOnlyWhenTheHostAdvancesIt()
    {
        FletQueueScheduler queue = new();
        FletTestClock clock = new();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .UseScheduler(queue)
            .UseClock(clock)
            .Build();
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            fun main() {
                await sleep(1s);
                print("one second", now());
                await sleep(1s);
                print("two seconds", now());
            }
            main().detach();
            """, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);

        Assert.True(vm.Execute().IsSuccess);
        queue.Drain();
        Assert.Equal(0, vm.RunDueTimers());
        clock.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Equal(0, vm.RunDueTimers());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, vm.RunDueTimers());
        queue.Drain();
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, vm.RunDueTimers());
        queue.Drain();

        Assert.Equal("one second 1\ntwo seconds 6\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void NowReadsTheHostClockOnTypedIlToo()
    {
        FletTestClock clock = new(TimeSpan.FromSeconds(42));
        StringWriter output = new();
        FletHost host = AsyncLibraryTestKit.CreateHost(output, clock);
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            Duration at = now();
            print(at == 42s);
            """, host);

        Froglet.Compilation.Il.FletIlModuleCompilationResult il =
            new Froglet.Compilation.Il.FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using Froglet.Compilation.Il.FletIlCompiledModule module = il.Module!;
        module.Initialize();
        Assert.Equal("true\n", output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AModuleThatSleepsRunsOnTypedIl() =>
        AsyncLibraryTestKit.AssertIlRuns("""
            fun main() { await sleep(1s); }
            main().detach();
            """);
}
