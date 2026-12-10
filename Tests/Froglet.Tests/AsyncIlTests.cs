using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Futures and async functions on typed IL, against the virtual machine: the same program prints the same lines in the
/// same order on both, and fails with the same code. A Future, its continuations and <c>sleep</c>'s timers live in the
/// IL module's execution context, posted to the host's scheduler or to a queue of the module's own that every entry
/// point runs to the end, as the virtual machine's does.
/// </summary>
public sealed class AsyncIlTests
{
    private const string Helpers = """
        fun later(value): Future<Any> { return Future.resolved(value); }
        fun fail(code: String): Future<Int> { return Future.failed(Error(code, "failed " + code)); }
        fun show(label, future) { future.then(fun(result) { print(label, result); }); }

        """;

    public static TheoryData<string, string> Programs => new()
    {
        {
            "branches and loops", Helpers + """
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
            fun collections(): String {
                var text = "";
                for (item in ["a", "b", "c"]) { text = text + await later(item); }
                for (n in 0..6 step 2) { text = text + str(await later(n)); }
                return text;
            }
            show("yes", branches(true));
            show("no", branches(false));
            show("loops", loops());
            show("collections", collections());
            print("sync done");
            """
        },
        {
            "ordering of continuations", Helpers + """
            var f = later(1);
            f.then(fun(r) { print("first", r); });
            f.then(fun(r) { print("second", r); });
            print("before");
            Future.resolved(2).then(fun(r) { print("third", r); });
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
            "errors across await", Helpers + """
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
            "sleep under a test clock", """
            async fun tick(name: String, ms: Int) {
                await sleep(ms * 1ms);
                print(name, now());
            }
            tick("b", 20);
            tick("a", 10);
            tick("c", 10);
            print("started");
            """
        },
        {
            "a deep chain of awaits", Helpers + """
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
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void AnAsyncProgramPrintsTheSameOnTypedIlAsOnTheVirtualMachine(string name, string source)
    {
        _ = name;
        (string vmOutput, string? vmError) = RunOnVirtualMachine(source);
        Assert.Null(vmError);
        (string ilOutput, string? ilError) = RunOnIl(source);
        Assert.Null(ilError);
        Assert.Equal(vmOutput, ilOutput);
    }

    [Theory]
    // A continuation that throws fails the run, with the error it threw.
    [InlineData("""
        Future.resolved(1).then(fun(r) { throw Error("E9", "in a continuation"); });
        print("queued");
        """)]
    // A Future that failed and that nothing awaited is reported (FLET2032).
    [InlineData("""
        var f: Future<Int> = Future.failed(Error("E7", "nobody listens"));
        print("made");
        """)]
    // Completing a Future twice (FLET2031).
    [InlineData("""
        var f = Future.from(fun(complete: fun(Result<Int, Error>): Void) { complete(Ok(1)); complete(Ok(2)); });
        """)]
    public void AnAsyncFailureIsTheSameOnTypedIlAsOnTheVirtualMachine(string source)
    {
        (string vmOutput, string? vmError) = RunOnVirtualMachine(source);
        Assert.NotNull(vmError);
        (string ilOutput, string? ilError) = RunOnIl(source);
        Assert.Equal(vmError, ilError);
        Assert.Equal(vmOutput, ilOutput);
    }

    [Fact]
    public void AnAsyncModuleIsNoLongerRefusedByTypedIl()
    {
        FletHost host = AsyncLibraryTestKit.CreateHost(TextWriter.Null);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(Helpers + "show(\"x\", later(1));", host);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
    }

    private static (string Output, string? Error) RunOnVirtualMachine(string source)
    {
        FletExecutionResult result = AsyncLibraryTestKit.Execute(source, out string output);
        return (output, result.IsSuccess ? null : result.Error?.Code);
    }

    private static (string Output, string? Error) RunOnIl(string source) => AsyncLibraryTestKit.RunOnIl(source);
}
