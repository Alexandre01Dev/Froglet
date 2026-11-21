using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Sync;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The start of std.sync (Part F2, after A8): a Semaphore whose permits work with <c>using</c>, a Channel bounded or
/// not, and <c>for await</c> over it — written in Froglet and served with std.
/// </summary>
public sealed class StandardSyncTests
{
    private const string Imports = "import std.sync.{ Semaphore, Permit, Channel, Received }\n";

    [Fact]
    public void EveryHostWithStdOffersStdSyncAsFrogletSource()
    {
        FletHost withStd = TypeSystemTestKit.CreateHost(TextWriter.Null);
        Assert.IsType<StandardSyncModule>(withStd.GeneratedModuleProviders[StandardSyncModule.Name]);
        Assert.Contains("export class Semaphore", StandardSyncModule.Text, StringComparison.Ordinal);

        FletHost bare = new FletHostBuilder().Build();
        Assert.False(bare.GeneratedModuleProviders.ContainsKey(StandardSyncModule.Name));
    }

    [Fact]
    public void ASemaphoreLetsAtMostItsPermitsThroughAndServesWaitersInOrder()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            var gate = Semaphore(2);
            var active = 0;
            var peak = 0;
            var order = [];
            fun worker(name: String) {
                using var permit = await gate.acquire() {
                    order.add(name);
                    active = active + 1;
                    if (active > peak) { peak = active; }
                    await Future.resolved(0);
                    await Future.resolved(0);
                    active = active - 1;
                }
            }
            fun main() {
                var jobs = [worker("a"), worker("b"), worker("c"), worker("d"), worker("e")];
                for (job in jobs) { await job; }
                print(str(order), "peak", peak, "free", gate.permits(), "waiting", gate.waiting());
            }
            main().detach();
            """);

        Assert.Equal("[a, b, c, d, e] peak 2 free 2 waiting 0\n", output);
    }

    [Fact]
    public void APermitIsReleasedOnEveryWayOutOfItsUsingBlockAndOnlyOnce()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            var gate = Semaphore(1);
            fun failing() {
                using var permit = await gate.acquire() {
                    await Future.resolved(0);
                    throw Error("Work", "the work failed");
                }
            }
            fun main() {
                try { await failing(); } catch (error) { print("caught", error.code); }
                print("free after a failure", gate.permits());
                Permit? held = gate.tryAcquire();
                print("try while free", held != null, "free", gate.permits());
                print("try while taken", gate.tryAcquire() == null);
                if (held != null) {
                    held.release();
                    held.release();
                }
                print("released twice, free", gate.permits());
            }
            main().detach();
            """);

        Assert.Equal(
            "caught Work\nfree after a failure 1\ntry while free true free 0\ntry while taken true\n" +
            "released twice, free 1\n",
            output);
    }

    [Fact]
    public void AnUnboundedChannelDeliversInOrderAndForAwaitEndsWhenItCloses()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            var channel = Channel();
            fun consume(): String {
                var seen = [];
                for await (item in channel) {
                    if (item == 2) { continue; }
                    seen.add(item);
                }
                return str(seen);
            }
            fun main() {
                var result = consume();
                for (n in 0..5) { await channel.send(n); }
                print("buffered", channel.size());
                channel.close();
                print("consumed", await result, "closed", channel.isClosed());
            }
            main().detach();
            """);

        Assert.Equal("buffered 0\nconsumed [0, 1, 3, 4] closed true\n", output);
    }

    [Fact]
    public void ABoundedChannelMakesSendWaitForRoom()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            var channel = Channel(capacity: 2);
            var trace = [];
            fun produce() {
                for (n in 0..4) {
                    await channel.send(n);
                    trace.add("sent " + str(n));
                }
            }
            fun main() {
                var producer = produce();
                await Future.resolved(0);
                await Future.resolved(0);
                trace.add("buffered " + str(channel.size()));
                trace.add("got " + str(await channel.receive()));
                trace.add("got " + str(await channel.receive()));
                await producer;
                print(str(trace));
                print("trySend", channel.trySend(9), channel.trySend(10), "size", channel.size());
            }
            main().detach();
            """);

        // A receive that frees room admits the longest-waiting sender first: its continuation is queued before
        // the receive's own, so "sent 2" comes before "got 0".
        Assert.Equal(
            "[sent 0, sent 1, buffered 2, sent 2, got 0, sent 3, got 1]\ntrySend false false size 2\n",
            output);
    }

    [Fact]
    public void ClosingAChannelFailsWaitingSendersAndLaterReceives()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            var channel = Channel(capacity: 1);
            fun main() {
                await channel.send("kept");
                var blocked = channel.send("blocked");
                channel.close();
                try { await blocked; } catch (error) { print("waiting send", error.code); }
                try { await channel.send("late"); } catch (error) { print("late send", error.code); }
                print("drained", await channel.receive());
                try { await channel.receive(); } catch (error) { print("empty receive", error.code); }
            }
            main().detach();
            """);

        Assert.Equal(
            "waiting send ChannelClosed\nlate send ChannelClosed\ndrained kept\nempty receive ChannelClosed\n",
            output);
    }

    [Fact]
    public void ForAwaitReadsAnySourceWhoseNextYieldsDoneAndValue()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            class Countdown {
                var left: Int = 0;
                init(from: Int) { this.left = from; }
                fun next(): Future<Received> {
                    if (this.left == 0) { return Future.resolved(Received(value: null, done: true)); }
                    this.left = this.left - 1;
                    return Future.resolved(Received(value: this.left + 1, done: false));
                }
            }
            fun main() {
                var seen = [];
                for await (n in Countdown(3)) { seen.add(n); }
                print(str(seen));
            }
            main().detach();
            """);

        Assert.Equal("[3, 2, 1]\n", output);
    }

    [Fact]
    public void ForAwaitIsRefusedWhereNothingCanBecomeAsync()
    {
        TypeSystemTestKit.AssertOnlyError(Imports + """
            var channel = Channel();
            for await (item in channel) { print(item); }
            """, "FLET1962");
    }

    [Fact]
    public void ConstructorsRefuseNegativeSizes()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Imports + """
            try { var gate = Semaphore(-1); } catch (error) { print(error.code, error.message); }
            try { var channel = Channel(capacity: -1); } catch (error) { print(error.code); }
            """);

        Assert.Equal("SyncError A Semaphore starts with zero or more permits.\nSyncError\n", output);
    }
}
