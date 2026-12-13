using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// `worker fun` parameters (FROGLET_SPEC.md §10.6): the argument is checked where the library is called (FLET1981,
/// FLET1982, FLET1983), the parameter crosses to a worker as a spawn entry, a spawn argument or a channel value, a
/// capture that turns out mutable stops it (FLET2046), and `worker` stands nowhere else (FLET1992). Also
/// `WorkerChannel(closeWhenIdle: true)`, which lets a pool's workers end with the program.
/// </summary>
public sealed class WorkerFunctionTests
{
    private const string Library = """
        fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
        fun onWorker(f: worker fun(Int): Int, x: Int): Int {
            return Worker.spawn(apply, f, x).joinBlocking();
        }
        fun asEntry(f: worker fun(Int): Int, x: Int): Int {
            return Worker.spawn(f, x).joinBlocking();
        }
        fun viaChannel(f: worker fun(Int): Int, x: Int): Int {
            WorkerChannel<Any> channel = WorkerChannel<Any>();
            channel.sendBlocking(f);
            return Worker.spawn(fun(c: WorkerChannel<Any>, v: Int): Int { Any g = c.receiveBlocking(); return g(v); },
                channel, x).joinBlocking();
        }
        fun forwarded(f: worker fun(Int): Int, x: Int): Int { return onWorker(f, x); }
        fun first(tasks: List<worker fun(): Int>): Int { return Worker.spawn(tasks[0]).joinBlocking(); }
        fun double(n: Int): Int { return n * 2; }
        const offset = 10;
        const table = PersistentList<Int>([1, 2, 3]);

        """;

    private static void AssertOnly(string code, string source)
    {
        IReadOnlyList<string> codes = Errors(source);
        Assert.True(codes.Count > 0 && codes.All(actual => actual == code),
            $"Expected only {code}, got: {string.Join(", ", Messages(source))}");
    }

    [Fact(Timeout = TestTimeout)]
    public async Task AWorkerFunctionCrossesAsAnArgumentAnEntryAndAChannelValue()
    {
        string output = await Run(Library + """
            fun main() {
                const local = 7;
                print(onWorker(double, 21));
                print(onWorker(fun(n: Int): Int { return n * local + table[1]; }, 3));
                print(asEntry(fun(n: Int): Int { return n + offset; }, 1));
                print(viaChannel(fun(n: Int): Int { return n - offset; }, 50));
                print(forwarded(double, 4));
                print(first([fun(): Int { return 5; }, fun(): Int { return 6; }]));
            }
            main();
            """);

        Assert.Equal("42\n23\n11\n40\n8\n5\n", output);
    }

    [Theory(Timeout = TestTimeout)]
    [InlineData("var d = fun(n: Int): Int { return n; }; print(onWorker(d, 1));")]
    [InlineData("List<fun(): Int> tasks = [fun(): Int { return 1; }]; print(first(tasks));")]
    public Task AFunctionValueIsRefusedWhereTheLibraryIsCalled(string body) =>
        Bounded(() => AssertOnly("FLET1981", Library + "fun main() { " + body + " }\nmain();"));

    [Fact(Timeout = TestTimeout)]
    public Task AnOrdinaryFunctionParameterCannotBeForwarded() =>
        Bounded(() => AssertOnly("FLET1981",
            Library + "fun plain(f: fun(Int): Int): Int { return onWorker(f, 1); }\nprint(plain(double));"));

    [Fact(Timeout = TestTimeout)]
    public Task ALambdaCapturingAVariableIsRefused() =>
        Bounded(() =>
        {
            AssertOnly("FLET1982",
                Library + "fun main() { var m = 3; print(onWorker(fun(n: Int): Int { return n * m; }, 1)); }\nmain();");
            Assert.Contains(Messages(Library +
                    "fun main() { var m = 3; print(onWorker(fun(n: Int): Int { return n * m; }, 1)); }\nmain();"),
                message => message.Contains("parameter 'f'", StringComparison.Ordinal));
        });

    [Fact(Timeout = TestTimeout)]
    public Task ALambdaReachingAMutableStaticIsRefused() =>
        Bounded(() => AssertOnly("FLET1983",
            Library + "var counter = 0;\nprint(onWorker(fun(n: Int): Int { return n + counter; }, 1));"));

    [Theory(Timeout = TestTimeout)]
    [InlineData("record Job { run: worker fun(Int): Int }")]
    [InlineData("fun make(): worker fun(Int): Int { return double; }")]
    [InlineData("fun main() { var f: worker fun(Int): Int = double; }")]
    [InlineData("fun keep(f: Map<String, worker fun(): Int>) { }")]
    public Task WorkerMarksOnlyAParameter(string declaration) =>
        Bounded(() => AssertOnly("FLET1992", Library + declaration + "\n"));

    [Fact(Timeout = TestTimeout)]
    public async Task ACaptureThatTurnsOutMutableStopsTheCrossing()
    {
        (Froglet.Runtime.FletExecutionResult execution, _) = await Execute(Library + """
            fun main() {
                const values: Any = [10, 20, 30];
                print(onWorker(fun(i: Int): Int { List<Int> list = values; return list[i]; }, 1));
            }
            main();
            """);

        Assert.Equal("FLET2046", execution.Error?.Code);
    }

    [Fact(Timeout = TestTimeout)]
    public async Task WorkersWaitingOnAnIdleChannelEndWithTheProgram()
    {
        string output = await Run("""
            async fun serve(inbox: WorkerChannel<Int>, outbox: WorkerChannel<Int>): Int {
                var served = 0;
                for await (n in inbox) {
                    await outbox.send(n * n);
                    served = served + 1;
                }
                return served;
            }
            fun main() {
                WorkerChannel<Int> inbox = WorkerChannel<Int>(closeWhenIdle: true);
                WorkerChannel<Int> outbox = WorkerChannel<Int>();
                var worker = Worker.spawn(serve, inbox, outbox);
                inbox.sendBlocking(3);
                print(outbox.receiveBlocking());
            }
            main();
            """);

        Assert.Equal("9\n", output);
    }
}
