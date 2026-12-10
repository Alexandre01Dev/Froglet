using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Futures and async functions natively: each program runs on the virtual machine, on typed IL and as a native binary
/// (every cell accounted for), and all three print the same lines in the same order and end the same way. A Future is
/// a counted cell of the runtime, its continuations are posted to the world's queue, and the program's entry point runs
/// that queue, and sleep's timers, to the end before it returns, as the virtual machine's Execute does.
/// </summary>
public sealed partial class CBackendTests
{
    private const string FutureHelpers = """
        fun later(value): Future<Any> { return Future.resolved(value); }
        fun fail(code: String): Future<Int> { return Future.failed(Error(code, "failed " + code)); }
        fun show(label, future) { future.then(fun(result) { print(label, result); }); }

        """;

    public static TheoryData<string, string> FuturePrograms => new()
    {
        {
            "a resolved Future's continuation runs after the code that attached it", """
            var f: Future<Int> = Future.resolved(1);
            f.then(fun(r) { print("then", r); });
            print("before");
            """
        },
        {
            "ordering of continuations", FutureHelpers + """
            var f = later(1);
            f.then(fun(r) { print("first", r); });
            f.then(fun(r) { print("second", r); });
            print("before");
            Future.resolved(2).then(fun(r) { print("third", r); });
            """
        },
        {
            "branches and loops", FutureHelpers + """
            fun branches(flag: Bool): String {
                var label = "";
                if (flag) { label = await later("yes"); } else { label = await later("no"); }
                return label + "!";
            }
            fun loops(): Int {
                var total = 0;
                var i = 0;
                while (i < 10) {
                    i = i + 1;
                    if (i == 3) { continue; }
                    if (i == 8) { break; }
                    if (i % 2 == 0) { total = total + await later(i); } else { total = total + i; }
                }
                return total;
            }
            show("yes", branches(true));
            show("no", branches(false));
            show("loops", loops());
            print("sync done");
            """
        },
        {
            "Future.from and a completer kept for later", """
            var keep: List<fun(Result<Int, Error>): Void> = [];
            var f = Future.from(fun(complete: fun(Result<Int, Error>): Void) { keep.add(complete); });
            f.then(fun(r) { print("got", r); });
            print("pending");
            async fun finish() { await Future.resolved(0); keep[0](Ok(7)); }
            finish();
            """
        },
        {
            "errors across await", FutureHelpers + """
            fun guarded(): String {
                try {
                    var v = await fail("E1");
                    return "unreachable " + str(v);
                } catch (e) {
                    return "caught " + e.code;
                } finally {
                    print("finally");
                }
            }
            fun propagated(): Int { var v = await fail("E2"); return v; }
            show("guarded", guarded());
            show("propagated", propagated());
            """
        },
        {
            "sleep orders the timers by their deadlines", """
            async fun tick(name: String, ms: Int) {
                await sleep(ms * 1ms);
                print(name);
            }
            tick("b", 20);
            tick("a", 10);
            tick("c", 10);
            print("started");
            """
        },
        {
            "a deep chain of awaits", FutureHelpers + """
            fun count(n: Int): Int {
                var total = 0;
                var i = 0;
                while (i < n) {
                    total = total + await later(1);
                    i = i + 1;
                }
                return total;
            }
            show("count", count(500));
            """
        },
        {
            "a continuation that throws ends the program with its error", """
            Future.resolved(1).then(fun(r) { throw Error("E9", "in a continuation"); });
            print("queued");
            """
        },
        {
            "a failed Future nothing awaited is reported", """
            var f: Future<Int> = Future.failed(Error("E7", "nobody listens"));
            print("made");
            """
        },
        {
            "completing a Future twice fails", """
            var f = Future.from(fun(complete: fun(Result<Int, Error>): Void) { complete(Ok(1)); complete(Ok(2)); });
            """
        },
        {
            "detach and a cancelled sleep", """
            async fun work(): Int { await Future.resolved(0); print("worked"); return 1; }
            work().detach();
            var timer = sleep(5ms);
            print("cancelled", timer.cancel());
            print("again", timer.cancel());
            """
        },
    };

    [Theory]
    [MemberData(nameof(FuturePrograms))]
    public void AnAsyncProgramRunsNativelyAsOnTheVirtualMachine(string name, string source)
    {
        _ = name;
        AssertTiersAgree(source, requireIl: true);
    }
}
