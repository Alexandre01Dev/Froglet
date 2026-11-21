using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Streams;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.streams (FROGLET_SPEC.md §10.5): typed streams over bounded channels, real backpressure, errors downstream
/// and cancellation upstream, and the operators map, filter, mapAsync, take, merge, debounce and throttle, timed
/// by a test clock. Every program runs on the VM; typed IL refuses each one with the async code only.
/// </summary>
public sealed class StandardStreamsTests
{
    private const string Imports =
        "import std.sync.{ Received }\n" +
        "import std.streams.{ Stream, Sink, streamOf, generate, push, fromChannel, collect, forEach, cancel, map, " +
        "filter, mapAsync, take, merge, debounce, throttle }\n";

    // A producer of (value, delay before it) pairs, and a log of when each item reaches the consumer.
    private const string Timed = Imports + """
        record Beat { value: String, after: Duration }

        fun beats(items: List<Beat>): Stream<String> {
            Stream<String> stream = generate(fun(sink: Sink<String>) {
                for (beat in items) {
                    await sleep(beat.after);
                    await push(sink, beat.value);
                }
            });
            return stream;
        }

        fun timeline(stream: Stream<String>): String {
            var seen = [];
            await forEach(stream, fun(item) { seen.add("${item}@${now()}"); });
            return str(seen);
        }

        """;

    [Fact]
    public void EveryHostWithStdOffersStdStreamsAsFrogletSource()
    {
        FletHost host = TypeSystemTestKit.CreateHost(TextWriter.Null);
        Assert.IsType<StandardStreamsModule>(host.GeneratedModuleProviders[StandardStreamsModule.Name]);
        Assert.Contains("export fun debounce", StandardStreamsModule.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void MapFilterAndTakeKeepTheOrderOfTheItems()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            fun main() {
                var numbers = streamOf([1, 2, 3, 4, 5, 6, 7, 8]);
                var even = filter(numbers, fun(n: Int) => n % 2 == 0);
                var labels = map(even, fun(n: Int) => "#${n}");
                var firstThree = take(labels, 3);
                print(str(await collect(firstThree)));
                print("none", str(await collect(take(streamOf([1, 2]), 0))));
                var total = 0;
                for await (n in streamOf([10, 20, 30])) { total = total + n; }
                print("for await", total);
            }
            main().detach();
            """, "[#2, #4, #6]\nnone []\nfor await 60\n");
    }

    [Fact]
    public void ASlowConsumerSuspendsTheProducer()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            var produced = 0;
            var consumed = 0;
            var widest = 0;
            fun main() {
                var numbers = generate(fun(sink: Sink<Int>) {
                    for (i in 0..100) {
                        await push(sink, i);
                        produced = produced + 1;
                    }
                }, capacity: 2);
                await forEach(numbers, fun(n) {
                    await sleep(1ms);
                    consumed = consumed + 1;
                    if (produced - consumed > widest) { widest = produced - consumed; }
                });
                print("produced", produced, "consumed", consumed, "never more than", widest, "ahead, at", now());
            }
            main().detach();
            """,
            // Counted once the consumer is done with an item: the two the stream holds are all the producer has
            // over it, and its next push waits.
            "produced 100 consumed 100 never more than 2 ahead, at 0.1\n");
    }

    [Fact]
    public void BackpressureReachesThroughEveryStage()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            var produced = 0;
            fun main() {
                var numbers = generate(fun(sink: Sink<Int>) {
                    for (i in 0..1000) {
                        await push(sink, i);
                        produced = produced + 1;
                    }
                }, capacity: 4);
                var doubled = map(numbers, fun(n: Int) => n * 2);
                var kept = filter(doubled, fun(n: Int) => n >= 0);
                await sleep(1s);
                print("produced before anyone reads", produced);
                var firstFive = await collect(take(kept, 5));
                await sleep(1s);
                print(str(firstFive), "produced in all", produced);
            }
            main().detach();
            """,
            // The source holds 4, map and filter 16 each plus one item in hand apiece: 4 + 1 + 16 + 1 + 16 = 38.
            // Once take has its five it cancels upstream, and the producer stops at its next push.
            "produced before anyone reads 38\n[0, 2, 4, 6, 8] produced in all 43\n");
    }

    [Fact]
    public void MapAsyncRunsAtMostItsConcurrencyAndKeepsTheOrder()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            var running = 0;
            var peak = 0;
            async fun slowSquare(n: Int): Int {
                running = running + 1;
                if (running > peak) { peak = running; }
                await sleep(Float(10 - n) * 1ms);
                running = running - 1;
                return n * n;
            }
            fun main() {
                var squares = mapAsync(streamOf([1, 2, 3, 4, 5, 6]), slowSquare, 3);
                print(str(await collect(squares)), "peak", peak, "at", now());
            }
            main().detach();
            """, "[1, 4, 9, 16, 25, 36] peak 3 at 0.015\n");
    }

    [Fact]
    public void MergeInterleavesItemsAsTheyComeAndEndsWhenAllHaveEnded()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Timed + """
            fun main() {
                var left = beats([Beat(value: "a", after: 10ms), Beat(value: "b", after: 20ms), Beat(value: "c", after: 20ms)]);
                var right = beats([Beat(value: "x", after: 15ms), Beat(value: "y", after: 30ms)]);
                print(await timeline(merge([left, right])));
                List<Stream<String>> none = [];
                print("empty", str(await collect(merge(none))));
            }
            main().detach();
            """, "[a@0.01, x@0.015, b@0.03, y@0.045, c@0.05]\nempty []\n");
    }

    [Fact]
    public void DebounceLetsThroughTheLastItemOfEachBurstOnceTheStreamIsQuiet()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Timed + """
            fun main() {
                var typing = beats([
                    Beat(value: "h", after: 0ms), Beat(value: "he", after: 10ms), Beat(value: "hel", after: 10ms),
                    Beat(value: "help", after: 100ms),
                    Beat(value: "help!", after: 60ms),
                    Beat(value: "help!!", after: 10ms)
                ]);
                print(await timeline(debounce(typing, 50ms)));
            }
            main().detach();
            """,
            // "hel" at 20ms is quiet until 70ms; "help" at 120ms until 170ms; "help!" at 180ms is followed after
            // 10ms, and the stream ends at 190ms with "help!!" waiting, which comes out at once.
            "[hel@0.07, help@0.17, help!!@0.19]\n");
    }

    [Fact]
    public void ThrottleLetsThroughOneItemPerIntervalAndDropsTheRest()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            fun main() {
                var ticks = generate(fun(sink: Sink<Int>) {
                    for (i in 0..10) {
                        await push(sink, i);
                        await sleep(30ms);
                    }
                });
                var seen = [];
                await forEach(throttle(ticks, 100ms), fun(n) { seen.add("${n}@${now()}"); });
                print(str(seen));
            }
            main().detach();
            """, "[0@0, 4@0.12, 8@0.24]\n");
    }

    [Fact]
    public void AnErrorTravelsDownstreamAndStopsTheProducer()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            var produced = 0;
            fun main() {
                var numbers = generate(fun(sink: Sink<Int>) {
                    for (i in 0..1000) {
                        await push(sink, i);
                        produced = produced + 1;
                    }
                }, capacity: 1);
                var checked = map(numbers, fun(n: Int) {
                    if (n == 3) { throw Error("BadItem", "3 is not allowed"); }
                    return n;
                });
                var seen = [];
                try {
                    await forEach(checked, fun(n) { seen.add(n); });
                } catch (error) {
                    print("consumer got", error.code, error.message, "after", str(seen));
                }
                await sleep(1s);
                print("producer stopped after", produced);
            }
            main().detach();
            """, "consumer got BadItem 3 is not allowed after [0, 1, 2]\nproducer stopped after 5\n");
    }

    [Fact]
    public void AProducerThatFailsEndsItsStreamWithItsError()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            fun main() {
                var broken = generate(fun(sink: Sink<String>) {
                    await push(sink, "ok");
                    throw Error("Source", "the sensor went away");
                });
                try {
                    for await (item in broken) { print("read", item); }
                } catch (error) {
                    print("ended with", error.code, error.message);
                }
            }
            main().detach();
            """, "read ok\nended with Source the sensor went away\n");
    }

    [Fact]
    public void CancellingAStreamStopsWhatProducesIt()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            import std.sync.{ Channel }
            var produced = 0;
            var ended = "";
            fun main() {
                var endless = generate(fun(sink: Sink<Int>) {
                    try {
                        while (true) {
                            await push(sink, produced);
                            produced = produced + 1;
                        }
                    } catch (error) {
                        ended = error.code;
                    }
                }, capacity: 2);
                print(str(await collect(take(endless, 3))));
                await sleep(1s);
                print("produced", produced, "ended with", ended);

                var channel = Channel();
                Stream<String> messages = fromChannel(channel);
                await channel.send("hello");
                channel.close();
                print(str(await collect(messages)));
                var other = Channel();
                cancel(fromChannel(other));
                print("cancel closes the channel", other.isClosed());
            }
            main().detach();
            """,
            // take read 0, 1 and 2; 3 and 4 sat in the stream and the push of 5 was waiting when take cancelled it.
            "[0, 1, 2]\nproduced 5 ended with StreamCancelled\n[hello]\ncancel closes the channel true\n");
    }

    [Fact]
    public void OperatorsRefuseImpossibleSettings()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            async fun same(n: Int): Int { return n; }
            try { var s = take(streamOf([1]), -1); } catch (error) { print(error.code, error.message); }
            try { var s = mapAsync(streamOf([1]), same, 0); } catch (error) { print(error.code, error.message); }
            try { var s = debounce(streamOf([1]), 0s); } catch (error) { print(error.code, error.message); }
            try { var s = throttle(streamOf([1]), -1s); } catch (error) { print(error.code, error.message); }
            try { var s = streamOf([1], capacity: 0); } catch (error) { print(error.code, error.message); }
            """,
            "StreamError take keeps zero or more items.\n" +
            "StreamError mapAsync runs at least one transform at a time.\n" +
            "StreamError debounce waits for a quiet period longer than 0s.\n" +
            "StreamError throttle lets items through at an interval longer than 0s.\n" +
            "StreamError A stream holds at least one item.\n");
    }

    [Fact]
    public void AStreamFeedsAnActor()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            import std.actors.{ ActorRef, Reply, spawn, send, call, answer }
            enum Total { Add(Int), Get(Reply<Int>) }
            async fun sum(total: Int, message: Total): Int {
                match (message) {
                    Total.Add(n) => { return total + n; }
                    Total.Get(reply) => {
                        answer(reply, total);
                        return total;
                    }
                }
            }
            fun main() {
                var adder = spawn(name: "adder", initial: 0, handle: sum, capacity: 1);
                await forEach(map(streamOf([1, 2, 3, 4]), fun(n: Int) => Total.Add(n)), fun(message) { await send(adder, message); });
                Int total = await call<Total, Int>(adder, fun(reply) => Total.Get(reply));
                print("total", total);
            }
            main().detach();
            """, "total 10\n");
    }
}
