using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Actors;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.actors (FROGLET_SPEC.md §10.4): typed mailboxes, send with backpressure, call with a timeout, supervisors
/// with OneForOne and OneForAll and a restart budget, the local registry, and errors that always land somewhere.
/// Every program runs on the VM under a test clock; typed IL refuses each one with the async code only.
/// </summary>
public sealed class StandardActorsTests
{
    private const string Imports =
        "import std.actors.{ ActorRef, Reply, Supervisor, Strategy, SupervisorEvent, spawn, send, trySend, call, " +
        "answer, stop, exited, isRunning, restartCount, lookup, registered }\n";

    // A counter actor most tests share: Add and Get, a message that fails, one that waits, one never answered.
    private const string Counter = Imports + """
        enum Counter { Add(Int), Get(Reply<Int>), Fail(String), Slow(Duration), Ignore(Reply<Int>) }

        async fun count(total: Int, message: Counter): Int {
            match (message) {
                Counter.Add(n) => { return total + n; }
                Counter.Get(reply) => {
                    answer(reply, total);
                    return total;
                }
                Counter.Fail(why) => { throw Error("Boom", why); }
                Counter.Slow(delay) => {
                    await sleep(delay);
                    return total;
                }
                Counter.Ignore(reply) => { return total; }
            }
        }

        fun get(counter: ActorRef<Counter>): Int {
            Int total = await call<Counter, Int>(counter, fun(reply) => Counter.Get(reply), timeout: 1s);
            return total;
        }

        """;

    [Fact]
    public void EveryHostWithStdOffersStdActorsAsFrogletSource()
    {
        FletHost host = TypeSystemTestKit.CreateHost(TextWriter.Null);
        Assert.IsType<StandardActorsModule>(host.GeneratedModuleProviders[StandardActorsModule.Name]);
        Assert.Contains("export class Supervisor", StandardActorsModule.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnActorHandlesItsMessagesOneAtATimeInTheOrderTheyWereSent()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            enum Log { Write(String), Read(Reply<List<String>>) }
            async fun keep(lines: PersistentList, message: Log): PersistentList {
                match (message) {
                    Log.Write(line) => {
                        await sleep(1ms);
                        return lines.add(line);
                    }
                    Log.Read(reply) => {
                        List<String> copy = [];
                        for (line in lines) { copy.add(line); }
                        answer(reply, copy);
                        return lines;
                    }
                }
            }
            fun writer(log: ActorRef<Log>, name: String) {
                for (i in 0..3) { await send(log, Log.Write("${name}${i}")); }
            }
            fun main() {
                var log = spawn(name: "log", initial: PersistentList(), handle: keep);
                var a = writer(log, "a");
                var b = writer(log, "b");
                await a;
                await b;
                List<String> lines = await call<Log, List<String>>(log, fun(reply) => Log.Read(reply));
                print(str(lines), "at", now());
            }
            main().detach();
            """, "[a0, b0, a1, b1, a2, b2] at 0.006\n");
    }

    [Fact]
    public void MessagesAndRepliesAreCheckedAgainstTheActorsTypesAtCompileTime()
    {
        Assert.Contains("FLET1216", TypeSystemTestKit.CompileErrors(Counter + """
            enum Other { Ping }
            fun main() {
                var counter = spawn(name: "c", initial: 0, handle: count);
                await send(counter, Other.Ping);
            }
            main().detach();
            """));
        Assert.Contains("FLET1216", TypeSystemTestKit.CompileErrors(Counter + """
            fun main() {
                var counter = spawn(name: "c", initial: 0, handle: count);
                await send(counter, "Add 1");
            }
            main().detach();
            """));
        // The handler's match is exhaustive: a forgotten message is a compile error, not a run-time surprise.
        Assert.Contains("FLET1254", TypeSystemTestKit.CompileErrors(Imports + """
            enum Counter { Add(Int), Get(Reply<Int>) }
            async fun count(total: Int, message: Counter): Int {
                match (message) {
                    Counter.Add(n) => { return total + n; }
                }
                return total;
            }
            var counter = spawn(name: "c", initial: 0, handle: count);
            """));
    }

    [Fact]
    public void SendWaitsWhileTheMailboxIsFullSoAFastSenderSlowsToTheActorsPace()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var counter = spawn(name: "slow", initial: 0, handle: count, capacity: 2);
                var trace = [];
                for (i in 0..5) {
                    await send(counter, Counter.Slow(10ms));
                    trace.add("sent ${i} at ${now()}");
                }
                print(str(trace));
                print("try while full", trySend(counter, Counter.Add(1)));
                print("total", await get(counter), "at", now());
            }
            main().detach();
            """,
            // The first message is taken at once, two wait in the mailbox, so the fourth send waits for the
            // first message to be handled (10ms), the fifth for the second (20ms).
            "[sent 0 at 0, sent 1 at 0, sent 2 at 0, sent 3 at 0.01, sent 4 at 0.02]\n" +
            "try while full false\ntotal 0 at 0.05\n");
    }

    [Fact]
    public void CallReturnsTheAnswerAndTimesOutWhenNoneComes()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var counter = spawn(name: "c", initial: 0, handle: count);
                await send(counter, Counter.Add(4));
                print("answered", await get(counter));
                var started = now();
                try {
                    Int never = await call<Counter, Int>(counter, fun(reply) => Counter.Ignore(reply), timeout: 250ms);
                } catch (error) {
                    print(error.code, error.message, "after", now() - started);
                }
                print("still serving", await get(counter));
            }
            main().detach();
            """,
            "answered 4\nCallTimeout Actor 'c' did not answer within 250ms. after 0.25\nstill serving 4\n");
    }

    [Fact]
    public void ACallWhoseMessageMakesTheHandlerFailGetsThatErrorAtOnce()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            enum Ask { Divide(Int, Reply<Int>) }
            async fun divide(state: Int, message: Ask): Int {
                match (message) {
                    Ask.Divide(by, reply) => {
                        if (by == 0) { throw Error("DivideByZero", "cannot divide 100 by zero"); }
                        answer(reply, 100 / by);
                        return state;
                    }
                }
            }
            fun main() {
                var rooms = Supervisor("math", Strategy.OneForOne);
                var math = spawn(name: "math", initial: 0, handle: divide, supervisor: rooms);
                Int four = await call<Ask, Int>(math, fun(reply) => Ask.Divide(25, reply));
                print("100 / 25 =", four);
                try {
                    Int never = await call<Ask, Int>(math, fun(reply) => Ask.Divide(0, reply), timeout: 10s);
                } catch (error) {
                    print(error.code, error.message, "at", now());
                }
                print("restarted", restartCount(math), "and still answers", await call<Ask, Int>(math, fun(reply) => Ask.Divide(50, reply)));
            }
            main().detach();
            """,
            "100 / 25 = 4\nDivideByZero cannot divide 100 by zero at 0\nrestarted 1 and still answers 2\n");
    }

    [Fact]
    public void OneForOneRestartsOnlyTheActorThatFailedFromItsInitialStateKeepingItsMailbox()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var supervisor = Supervisor("counters", Strategy.OneForOne, maxRestarts: 3, period: 5s);
                supervisor.onEvent(fun(happened) { print("event", happened); });
                var a = spawn(name: "a", initial: 10, handle: count, supervisor: supervisor);
                var b = spawn(name: "b", initial: 20, handle: count, supervisor: supervisor);
                await send(a, Counter.Add(1));
                await send(b, Counter.Add(2));
                await send(a, Counter.Fail("first"));
                await send(a, Counter.Add(5));
                print("a", await get(a), "b", await get(b));
                print("restarts", restartCount(a), restartCount(b), supervisor.restarts(), "same handle", isRunning(a));
                print(str(supervisor.childNames()));
            }
            main().detach();
            """,
            "event Started(a)\nevent Started(b)\nevent Restarted(a, Error(Boom): first)\na 15 b 22\n" +
            "restarts 1 0 1 same handle true\n[a, b]\n");
    }

    [Fact]
    public void OneForAllRestartsEverySiblingAndDropsWhatAnInterruptedHandlerReturns()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var supervisor = Supervisor("counters", Strategy.OneForAll);
                supervisor.onEvent(fun(happened) { print("event", happened); });
                var a = spawn(name: "a", initial: 10, handle: count, supervisor: supervisor);
                var b = spawn(name: "b", initial: 20, handle: count, supervisor: supervisor);
                await send(a, Counter.Add(1));
                await send(b, Counter.Add(2));
                await send(b, Counter.Slow(50ms));
                await sleep(10ms);
                await send(a, Counter.Fail("first"));
                print("a", await get(a), "b", await get(b), "at", now());
                print("restarts", restartCount(a), restartCount(b), supervisor.restarts());
            }
            main().detach();
            """,
            // b was waiting inside its handler when a failed: the state that handler returns after the restart is
            // dropped, so b answers from its initial state.
            "event Started(a)\nevent Started(b)\nevent Restarted(a, Error(Boom): first)\n" +
            "event Restarted(b, Error(Boom): first)\na 10 b 20 at 0.05\nrestarts 1 1 1\n");
    }

    [Fact]
    public void ASupervisorGivesUpAfterMaxRestartsWithinThePeriodAndStopsItsActors()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var supervisor = Supervisor("counters", Strategy.OneForOne, maxRestarts: 2, period: 1s);
                supervisor.onEvent(fun(happened) { print("event", happened); });
                var a = spawn(name: "a", initial: 0, handle: count, supervisor: supervisor);
                var b = spawn(name: "b", initial: 0, handle: count, supervisor: supervisor);
                await send(a, Counter.Fail("one"));
                await send(a, Counter.Fail("two"));
                await send(a, Counter.Add(1));
                await send(a, Counter.Fail("three"));
                try {
                    await supervisor.exited();
                } catch (error) {
                    print(error.code, "|", error.message);
                }
                print("running", supervisor.isRunning(), isRunning(a), isRunning(b), "registered", str(registered()));
                try { await send(b, Counter.Add(1)); } catch (error) { print("send", error.code, error.message); }
                try { Int total = await get(a); } catch (error) { print("call", error.code); }
            }
            main().detach();
            """,
            "event Started(a)\nevent Started(b)\nevent Restarted(a, Error(Boom): one)\n" +
            "event Restarted(a, Error(Boom): two)\n" +
            "event GaveUp(Error(SupervisorGaveUp): Supervisor 'counters' gave up after 2 restarts within 1s: " +
            "actor 'a' failed with Boom: three)\nevent Stopped(a)\nevent Stopped(b)\n" +
            "SupervisorGaveUp | Supervisor 'counters' gave up after 2 restarts within 1s: actor 'a' failed with " +
            "Boom: three\nrunning false false false registered []\nsend ActorStopped Actor 'b' has stopped.\n" +
            "call ActorStopped\n");
    }

    [Fact]
    public void RestartsOlderThanThePeriodNoLongerCountAgainstTheBudget()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var supervisor = Supervisor("counters", Strategy.OneForOne, maxRestarts: 1, period: 100ms);
                var a = spawn(name: "a", initial: 0, handle: count, supervisor: supervisor);
                for (i in 0..4) {
                    await send(a, Counter.Fail("tick ${i}"));
                    await sleep(150ms);
                }
                print("restarts", restartCount(a), "running", supervisor.isRunning(), "at", now());
                await send(a, Counter.Fail("quick one"));
                await send(a, Counter.Fail("quick two"));
                try { await supervisor.exited(); } catch (error) { print(error.code, "at", now()); }
            }
            main().detach();
            """, "restarts 4 running true at 0.6\nSupervisorGaveUp at 0.6\n");
    }

    [Fact]
    public void AnUnsupervisedActorThatFailsFailsTheRunUnlessSomethingAwaitsItsExit()
    {
        FletExecutionResult unobserved = AsyncLibraryTestKit.Execute(Counter + """
            fun main() {
                var lonely = spawn(name: "lonely", initial: 0, handle: count);
                await send(lonely, Counter.Fail("nobody watches"));
                print("sent");
            }
            main().detach();
            """, out string output);
        Assert.False(unobserved.IsSuccess);
        Assert.Equal("FLET2032", unobserved.Error!.Code);
        Assert.Contains("Boom: nobody watches", unobserved.Error.Message, StringComparison.Ordinal);
        Assert.Equal("sent\n", output);

        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var watched = spawn(name: "watched", initial: 0, handle: count);
                await send(watched, Counter.Fail("handled"));
                try { await exited(watched); } catch (error) { print("exited with", error.code, error.message); }
                print("running", isRunning(watched), "registered", str(registered()));
            }
            main().detach();
            """, "exited with Boom handled\nrunning false registered []\n");
    }

    [Fact]
    public void ASupervisorThatGivesUpUnobservedFailsTheRun()
    {
        FletExecutionResult execution = AsyncLibraryTestKit.Execute(Counter + """
            fun main() {
                var supervisor = Supervisor("strict", Strategy.OneForOne, maxRestarts: 0);
                var a = spawn(name: "a", initial: 0, handle: count, supervisor: supervisor);
                await send(a, Counter.Fail("once"));
            }
            main().detach();
            """, out _);

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2032", execution.Error!.Code);
        Assert.Contains("SupervisorGaveUp", execution.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StopDrainsTheMailboxThenRefusesNewMessages()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var counter = spawn(name: "c", initial: 0, handle: count);
                await send(counter, Counter.Add(1));
                await send(counter, Counter.Slow(20ms));
                var asked = get(counter);
                var stopped = stop(counter);
                print("asked before the stop", await asked);
                await stopped;
                print("stopped at", now(), "running", isRunning(counter));
                try { await send(counter, Counter.Add(1)); } catch (error) { print(error.code); }
                print("trySend", trySend(counter, Counter.Add(1)));
            }
            main().detach();
            """, "asked before the stop 1\nstopped at 0.02 running false\nActorStopped\ntrySend false\n");
    }

    [Fact]
    public void TheRegistryFindsRunningActorsByNameAndFreesTheNameWhenOneEnds()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            fun main() {
                var first = spawn(name: "counter", initial: 7, handle: count);
                var anonymous = spawn(name: "", initial: 0, handle: count);
                print(str(registered()));
                ActorRef<Counter>? found = lookup("counter");
                if (found != null) { print("found", found == first, await get(found)); }
                print("missing", lookup("nobody") == null);
                try {
                    var twin = spawn(name: "counter", initial: 0, handle: count);
                } catch (error) { print(error.code, error.message); }
                await stop(first);
                print("after stop", str(registered()));
                var second = spawn(name: "counter", initial: 9, handle: count);
                print("reused", await get(second), first == second);
            }
            main().detach();
            """,
            "[counter]\nfound true 7\nmissing true\nActorNameTaken An actor named 'counter' is already running.\n" +
            "after stop []\nreused 9 false\n");
    }

    [Fact]
    public void AnswerCountsOnlyOnceAndALateAnswerIsDropped()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Imports + """
            enum Ask { Twice(Reply<String>), Later(Reply<String>) }
            var kept = [];
            async fun reply(state: Int, message: Ask): Int {
                match (message) {
                    Ask.Twice(reply) => {
                        print("first answer", answer(reply, "one"), "second", answer(reply, "two"));
                    }
                    Ask.Later(reply) => { kept.add(reply); }
                }
                return state;
            }
            fun main() {
                var echo = spawn(name: "echo", initial: 0, handle: reply);
                String text = await call<Ask, String>(echo, fun(reply) => Ask.Twice(reply));
                print("caller got", text);
                try {
                    String late = await call<Ask, String>(echo, fun(reply) => Ask.Later(reply), timeout: 5ms);
                } catch (error) { print(error.code); }
                Reply<String> slot = kept[0];
                print("late answer delivered", answer(slot, "too late"));
            }
            main().detach();
            """, "first answer true second false\ncaller got one\nCallTimeout\nlate answer delivered false\n");
    }

    [Fact]
    public void ConstructorsAndSpawnRefuseImpossibleSettings()
    {
        AsyncLibraryTestKit.AssertVmPrintsAndIlStaysOnVm(Counter + """
            try { var s = Supervisor("x", Strategy.OneForOne, maxRestarts: -1); } catch (error) { print(error.code, error.message); }
            try { var s = Supervisor("x", Strategy.OneForOne, period: 0s); } catch (error) { print(error.code, error.message); }
            try { var c = spawn(name: "c", initial: 0, handle: count, capacity: 0); } catch (error) { print(error.code, error.message); }
            var done = Supervisor("done", Strategy.OneForOne);
            fun main() {
                await done.stop();
                try { var c = spawn(name: "late", initial: 0, handle: count, supervisor: done); } catch (error) { print(error.code, error.message, str(registered())); }
            }
            main().detach();
            """,
            "ActorError A Supervisor allows zero or more restarts.\n" +
            "ActorError A Supervisor counts its restarts over a period longer than 0s.\n" +
            "ActorError An actor's mailbox holds at least one message.\n" +
            "SupervisorStopped Supervisor 'done' has stopped. []\n");
    }
}
