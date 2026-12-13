using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// std.workers at run time (FROGLET_SPEC.md §10.6, LILYFRAME_PLAN.md Part F2 and Part G): one isolated runtime per
/// worker, values that cross by copy or by move, results and failures that come back through join, channels between
/// workers, affinity, and a deadlock that ends in an error instead of a hang. Every test runs under a deadline.
/// </summary>
public sealed class WorkerTests
{
    private const string SumRange = """
        fun sumRange(start: Int, end: Int): Int {
            var total = 0;
            for (i in start..end) { total = total + i * i; }
            return total;
        }

        """;

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerRunsAFunctionOnItsOwnThreadAndJoinGivesItsResult()
    {
        string output = await Run(SumRange + """
            fun main() {
                var worker = Worker.spawn(sumRange, 0, 1000);
                Int total = await worker.join();
                print(total, worker.isRunning());
            }
            main().detach();
            """);

        Assert.Equal("332833500 false\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ResultsDoNotDependOnSchedulingAcrossRunsAndWorkerCounts()
    {
        const string program = SumRange + """
            fun parallel(parts: Int): Int {
                var workers = [];
                for (band in bands(100000, parts)) { workers.add(Worker.spawn(sumRange, band.start, band.end)); }
                var total = 0;
                for (worker in workers) { total = total + await worker.join(); }
                return total;
            }
            fun main() {
                var expected = sumRange(0, 100000);
                for (parts in [1, 2, 3, 4, 7, 8]) {
                    print(parts, await parallel(parts) == expected);
                }
            }
            main().detach();
            """;
        string first = await Run(program);
        Assert.Equal("1 true\n2 true\n3 true\n4 true\n7 true\n8 true\n", first);
        for (int run = 0; run < 3; run++)
            Assert.Equal(first, await Run(program));
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ChannelResultsCombinedInOrderOfArrivalGiveTheSameChecksumEveryRun()
    {
        // Workers finish in any order; the parent combines with an order-independent sum and sorts what it prints.
        const string program = SumRange + """
            fun produce(band: Band, results: WorkerChannel<Int>) {
                await results.send(sumRange(band.start, band.end));
            }
            fun main() {
                var results = WorkerChannel<Int>();
                var workers = [];
                for (band in bands(20000, 6)) { workers.add(Worker.spawn(produce, band, results)); }
                List<Int> parts = [];
                for (i in 0..6) { parts.add(await results.receive()); }
                for (worker in workers) { await worker.join(); }
                var total = 0;
                for (part in parts) { total = total + part; }
                print(total == sumRange(0, 20000), parts.length);
            }
            main().detach();
            """;
        for (int run = 0; run < 4; run++)
            Assert.Equal("true 6\n", await Run(program));
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AnErrorThrownInAWorkerComesBackThroughJoinWithItsCodeAndMessage()
    {
        string output = await Run("""
            fun fails(n: Int): Int {
                if (n > 2) { throw Error("Boom", "n was ${n}"); }
                return n;
            }
            fun main() {
                var worker = Worker.spawn(fails, 5);
                try {
                    await worker.join();
                    print("not reached");
                } catch (error) {
                    print("caught", error.code, error.message);
                }
                var fine = Worker.spawn(fails, 1);
                print("fine", await fine.join());
            }
            main().detach();
            """);

        Assert.Equal("caught Boom n was 5\nfine 1\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ARuntimeErrorInAWorkerKeepsItsCode()
    {
        string output = await Run("""
            fun outOfRange(index: Int): Int {
                List<Int> items = [1, 2, 3];
                return items[index];
            }
            fun main() {
                try { await Worker.spawn(outOfRange, 10).join(); } catch (error) { print(error.code); }
            }
            main().detach();
            """);

        Assert.StartsWith("FLET", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerFailureNothingJoinsFailsTheRunAsAnUnobservedFutureDoes()
    {
        (FletExecutionResult execution, _) = await Execute("""
            fun fails(): Int { throw Error("Lost", "nobody joins me"); }
            fun main() {
                var worker = Worker.spawn(fails);
                print("spawned");
            }
            main();
            """);

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2041", execution.Error!.Code);
        Assert.Contains("Lost: nobody joins me", execution.Error.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task JoinBlockingReturnsTheResultOrThrowsTheErrorWithoutAScheduler()
    {
        string output = await Run(SumRange + """
            fun fails(): Int { throw Error("Boom", "blocking"); }
            var total = Worker.spawn(sumRange, 0, 10).joinBlocking();
            print(total);
            try { Worker.spawn(fails).joinBlocking(); } catch (error) { print(error.code, error.message); }
            """);

        Assert.Equal("285\nBoom blocking\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerReadsChannelsWithForAwaitUntilTheyAreClosed()
    {
        string output = await Run("""
            fun squares(jobs: WorkerChannel<Int>, results: WorkerChannel<Int>): Int {
                var count = 0;
                for await (n in jobs) {
                    await results.send(n * n);
                    count = count + 1;
                }
                results.close();
                return count;
            }
            fun main() {
                var jobs = WorkerChannel<Int>(capacity: 2);
                var results = WorkerChannel<Int>();
                var worker = Worker.spawn(squares, jobs, results);
                for (i in 1..6) { await jobs.send(i); }
                jobs.close();
                var total = 0;
                for await (square in results) { total = total + square; }
                print(total, await worker.join(), jobs.isClosed(), results.size());
            }
            main().detach();
            """);

        Assert.Equal("55 5 true 0\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AClosedChannelRefusesSendsAndEndsReceivesOnceDrained()
    {
        string output = await Run("""
            fun main() {
                var channel = WorkerChannel<Int>(capacity: 4);
                await channel.send(1);
                print("try", channel.trySend(2));
                channel.close();
                try { await channel.send(3); } catch (error) { print("send", error.code); }
                print("drain", await channel.receive(), await channel.receive());
                try { await channel.receive(); } catch (error) { print("receive", error.code); }
                print("try after close", channel.trySend(4));
            }
            main().detach();
            """);

        Assert.Equal("try true\nsend ChannelClosed\ndrain 1 2\nreceive ChannelClosed\ntry after close false\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ABoundedChannelMakesAFastProducerWaitForItsConsumer()
    {
        string output = await Run("""
            fun produce(channel: WorkerChannel<Int>): Int {
                for (i in 0..50) { channel.sendBlocking(i); }
                channel.close();
                return 50;
            }
            fun main() {
                var channel = WorkerChannel<Int>(capacity: 1);
                var producer = Worker.spawn(produce, channel);
                var count = 0;
                var ordered = true;
                for await (value in channel) {
                    if (value != count) { ordered = false; }
                    count = count + 1;
                    if (channel.size() > 1) { ordered = false; }
                }
                print(count, ordered, await producer.join());
            }
            main().detach();
            """);

        Assert.Equal("50 true 50\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AMovedListIsTheSameObjectInTheWorkerNotACopy()
    {
        // trackedChannel() holds one List the host made and remembers; isTracked(x) says whether x is that object.
        // The parent never passes the List anywhere but to the move, so the move is allowed, and the worker sees it.
        string output = await Run("""
            fun fill(values: List<Float>): List<Float> {
                for (i in 0..values.length) { values[i] = values[i] * 2.0; }
                print("worker has the same object", isTracked(values));
                return values;
            }
            fun main() {
                var channel = trackedChannel();
                List<Float> buffer = await channel.receive();
                buffer.add(4.0);
                var worker = Worker.spawn(fill, move buffer);
                List<Float> back = await worker.join();
                print(back, "back is the same object", isTracked(back));
            }
            main().detach();
            """);

        Assert.Equal("worker has the same object true\n[2, 4, 6, 8] back is the same object true\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkersMutableResultComesBackWithoutACopy()
    {
        string output = await Run("""
            fun build(): List<Int> {
                List<Int> values = [1, 2, 3];
                print("worker", identity(values));
                return values;
            }
            fun main() {
                List<Int> back = await Worker.spawn(build).join();
                print("parent", identity(back));
            }
            main().detach();
            """);

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(lines[0]["worker ".Length..], lines[1]["parent ".Length..]);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AMovedBufferTravelsOnAChannelAndBackWithoutACopy()
    {
        string output = await Run("""
            fun double(inbox: WorkerChannel<List<Float>>, outbox: WorkerChannel<List<Float>>) {
                for await (item in inbox) {
                    for (i in 0..item.length) { item[i] = item[i] * 2.0; }
                    await outbox.send(move item);
                }
                outbox.close();
            }
            fun main() {
                var inbox = WorkerChannel<List<Float>>();
                var outbox = WorkerChannel<List<Float>>();
                var worker = Worker.spawn(double, inbox, outbox);
                var tracked = trackedChannel();
                List<Float> first = await tracked.receive();
                await inbox.send(move first);
                List<Float> second = [10.0, 20.0];
                await inbox.send(move second);
                inbox.close();
                List<Float> got = await outbox.receive();
                print(got, isTracked(got));
                print(await outbox.receive());
                await worker.join();
            }
            main().detach();
            """);

        Assert.Equal("[2, 4, 6] true\n[20, 40]\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AMovedObjectBelongsToTheWorkerThatReceivesIt()
    {
        string output = await Run("""
            class Counter {
                var count: Int = 0;
                fun bump(): Int { this.count = this.count + 1; return this.count; }
                fun toString(): String { return "Counter(${this.count})"; }
            }
            fun consume(counter: Counter): Counter {
                counter.bump();
                counter.bump();
                print("in worker", counter);
                return counter;
            }
            fun main() {
                var counter = Counter();
                counter.bump();
                var worker = Worker.spawn(consume, move counter);
                var back = await worker.join();
                print("back", back, back.bump());
            }
            main().detach();
            """);

        // print evaluates its arguments first: back.bump() runs before back is shown.
        Assert.Equal("in worker Counter(3)\nback Counter(4) 4\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerGetsCopiesOfTheConstsItReadsAndRunsWithStaticsOfItsOwn()
    {
        string output = await Run("""
            const SCALE = 3;
            const LABEL = "scaled";
            record Settings { factor: Int, name: String }
            const DEFAULTS = Settings(factor: 2, name: "defaults");
            fun scale(n: Int): String { return "${LABEL} ${n * SCALE * DEFAULTS.factor} ${DEFAULTS.name}"; }
            fun main() {
                print(await Worker.spawn(scale, 7).join());
            }
            main().detach();
            """);

        Assert.Equal("scaled 42 defaults\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ALambdaCapturingConstValuesRunsInAWorker()
    {
        string output = await Run("""
            record Point { x: Int, y: Int }
            fun main() {
                const offset = 10;
                const origin = Point(x: 1, y: 2);
                var worker = Worker.spawn(fun(n: Int): Int { return n + offset + origin.x + origin.y; }, 5);
                print(await worker.join());
            }
            main().detach();
            """);

        Assert.Equal("18\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task WorkersSpawnWorkersAndTheParentWaitsForAllOfThem()
    {
        string output = await Run(SumRange + """
            fun splitAgain(start: Int, end: Int): Int {
                var middle = (start + end) / 2;
                var left = Worker.spawn(sumRange, start, middle);
                var right = Worker.spawn(sumRange, middle, end);
                return await left.join() + await right.join();
            }
            fun main() {
                var top = Worker.spawn(splitAgain, 0, 2000);
                print(await top.join() == sumRange(0, 2000));
            }
            main().detach();
            """);

        Assert.Equal("true\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task EveryRuntimeWaitingForAChannelNobodyFeedsIsADeadlockNotAHang()
    {
        (FletExecutionResult execution, _) = await Execute("""
            fun waits(channel: WorkerChannel<Int>): Int { return await channel.receive(); }
            fun main() {
                var channel = WorkerChannel<Int>();
                var worker = Worker.spawn(waits, channel);
                print(await worker.join());
            }
            main().detach();
            """);

        // FLET2042 itself, not the FLET2032 of the worker's own deadlock failure reaching the joiner first.
        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2042", execution.Error!.Code);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task APureAsyncWorkerFunctionIsAwaitedInsideTheWorker()
    {
        string output = await Run("""
            fun later(n: Int): Int {
                await sleep(1ms);
                return n * 2;
            }
            fun main() {
                print(await Worker.spawn(later, 21).join());
            }
            main().detach();
            """);

        Assert.Equal("42\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AffinityIsHonestPerPlatform()
    {
        string output = await Run("""
            fun id(n: Int): Int { return n; }
            fun main() {
                var any = Worker.spawn(id, 1);
                var fast = Worker.spawn(id, 2, affinity: Affinity.Performance);
                var slow = Worker.spawn(id, 3, affinity: Affinity.Efficiency);
                print(await any.join() + await fast.join() + await slow.join());
                print(any.placement());
                print(fast.placement());
                print(slow.placement());
                try {
                    var pinned = Worker.spawn(id, 4, affinity: Affinity.Core(0));
                    print("pinned", await pinned.join(), pinned.placement());
                } catch (error) {
                    print("refused", error.code);
                }
            }
            main().detach();
            """);

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("6", lines[0]);
        Assert.Equal("any core", lines[1]);
        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal("performance cores first (QoS user-interactive)", lines[2]);
            Assert.Equal("efficiency cores (QoS background)", lines[3]);
            Assert.Equal("refused WorkerAffinity", lines[4]);
        }
        else
        {
            Assert.StartsWith("pinned 4", lines[4], StringComparison.Ordinal);
        }
    }

    [Fact(Timeout = TestTimeout)]
    public async Task OnLinuxEveryPlacementIsAppliedNotRefused()
    {
        if (!OperatingSystem.IsLinux())
            return;
        // Each placement goes through libc (sched_setaffinity, or setpriority on gettid's thread): a call the system
        // refuses, or one that does not bind, shows as "the system refused the placement".
        string output = await Run("""
            fun id(n: Int): Int { return n; }
            fun main() {
                var fast = Worker.spawn(id, 1, affinity: Affinity.Performance);
                var slow = Worker.spawn(id, 2, affinity: Affinity.Efficiency);
                var pinned = Worker.spawn(id, 3, affinity: Affinity.Core(0));
                print(await fast.join() + await slow.join() + await pinned.join());
                print(fast.placement());
                print(slow.placement());
                print(pinned.placement());
            }
            main().detach();
            """);

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("6", lines[0]);
        Assert.All(lines[1..], line => Assert.DoesNotContain("refused", line, StringComparison.Ordinal));
        Assert.Equal("core 0", lines[3]);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task ACoreThatDoesNotExistIsRefusedBeforeAThreadStarts()
    {
        string output = await Run("""
            fun id(n: Int): Int { return n; }
            fun main() {
                try { Worker.spawn(id, 1, affinity: Affinity.Core(100000)); } catch (error) { print(error.code); }
            }
            main();
            """);

        Assert.Equal("WorkerAffinity\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AValueTypedAnyIsCheckedWhenItCrosses()
    {
        string output = await Run("""
            fun count(values: Any): Int { return 0; }
            fun main() {
                Any sneaky = [1, 2, 3];
                try { Worker.spawn(count, sneaky); } catch (error) { print(error.code); }
                Any channelValue = {a: 1};
                var channel = WorkerChannel<Any>();
                try { await channel.send(channelValue); } catch (error) { print(error.code); }
                Any fine = "text";
                print(await Worker.spawn(count, fine).join());
            }
            main().detach();
            """);

        Assert.Equal("FLET2040\nFLET2040\n0\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerResultThatIsAFunctionCannotComeBack()
    {
        (FletExecutionResult execution, string output) = await Execute("""
            fun makes(): Any { return fun(n: Int): Int { return n; }; }
            fun main() {
                try { await Worker.spawn(makes).join(); } catch (error) { print(error.code); }
            }
            main().detach();
            """);

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal("FLET2040\n", output);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task EveryWorkerHasEndedWhenTheEntryPointReturnsEvenUnjoined()
    {
        bool anyRunning = await Bounded(() =>
        {
            FletHost host = CreateHost(TextWriter.Null);
            Froglet.Compilation.FletCompilationResult compilation = TypeSystemTestKit.Compile(Imports + SumRange + """
                var started = [];
                fun main() {
                    for (i in 0..8) { started.add(Worker.spawn(sumRange, 0, 200000)); }
                }
                main();
                fun anyRunning(): Bool {
                    for (worker in started) { if (worker.isRunning()) { return true; } }
                    return false;
                }
                """, host);
            using FletVirtualMachine vm = new(compilation.Module!, host);
            FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = Budget });
            Assert.True(execution.IsSuccess, execution.Error?.ToString());
            FletExecutionResult probe = vm.InvokeFunction("anyRunning");
            Assert.True(probe.IsSuccess, probe.Error?.ToString());
            return probe.Value.AsBoolean();
        });

        Assert.False(anyRunning, "An entry point returns only once the workers it spawned have ended.");
    }

    [Fact(Timeout = TestTimeout)]
    public async Task OnTypedIlATypedWorkerFunctionRunsThereAndGivesTheSameResult()
    {
        const string program = SumRange + """
            fun fill(count: Int): List<Float> {
                List<Float> values = [];
                for (i in 0..count) { values.add(Float(i) * 0.25); }
                return values;
            }
            fun main() {
                var typed = Worker.spawn(sumRange, 0, 3000);
                var list = Worker.spawn(fill, 4);
                const extra = 1;
                var capturing = Worker.spawn(fun(n: Int): Int { return n + extra; }, 41);
                print(await typed.join(), typed.tier());
                print(await list.join(), list.tier());
                print(await capturing.join(), capturing.tier());
            }
            main().detach();
            """;
        string onIl = await Run(program, FletWorkerTier.TypedIl);
        string[] lines = onIl.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("8995500500 typed IL", lines[0]);
        Assert.Equal("[0, 0.25, 0.5, 0.75] typed IL", lines[1]);
        Assert.StartsWith("42 virtual machine (typed IL refused: it captures values)", lines[2], StringComparison.Ordinal);

        string onVm = await Run(program);
        Assert.Equal("8995500500 virtual machine\n[0, 0.25, 0.5, 0.75] virtual machine\n42 virtual machine\n", onVm);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AnErrorInATypedIlWorkerComesBackWithItsCode()
    {
        string output = await Run("""
            fun fails(n: Int): Int {
                if (n > 1) { throw Error("Boom", "typed"); }
                return n;
            }
            fun main() {
                var worker = Worker.spawn(fails, 3);
                try { await worker.join(); } catch (error) { print(error.code, error.message, worker.tier()); }
            }
            main().detach();
            """, FletWorkerTier.TypedIl);

        Assert.Equal("Boom typed typed IL\n", output);
    }
}
