using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The Froglet surface of <c>Future&lt;T&gt;</c> (A8, item 1): <c>Future.resolved</c>, <c>Future.failed</c>,
/// <c>Future.from</c> and <c>then</c>, checked statically, run on the VM, and refused explicitly by the other tiers.
/// </summary>
public sealed class FutureSurfaceTests
{
    [Fact]
    public void ThenCallbacksRunAfterTheCodeThatRegisteredThemInRegistrationOrder()
    {
        // A callback handed to a future that is already complete is still queued, never run inline: "b" prints
        // before any callback although every future here is ready when then is called.
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            print("a");
            var ready = Future.resolved(41);
            ready.then(fun(result) {
                match (result) {
                    Ok(value) => { print("first", value + 1); },
                    Err(error) => { print("unexpected", error.message); }
                }
            });
            var failed: Future<Int> = Future.failed(Error("boom"));
            failed.then(fun(result: Result<Int, Error>) {
                match (result) {
                    Ok(value) => { print("unexpected", value); },
                    Err(error) => { print("second", error.message); }
                }
            });
            ready.then(fun(result) { print("third", result); });
            print("b");
            """);

        Assert.Equal("a\nb\nfirst 42\nsecond boom\nthird Ok(41)\n", output);
    }

    [Fact]
    public void AllGivesEveryValueInTheOrderOfTheListAndAnyTheFirstToSucceed()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            var keep = [];
            fun later(): Future<String> {
                return Future.from(fun(complete: fun(Result<String, Error>): Void) { keep.add(complete); });
            }
            async fun run(): Int {
                var a = later();
                var b = later();
                var both = Future.all([a, b]);
                var first = Future.any([later(), Future.resolved("ready")]);
                keep[1](Ok("second"));
                keep[0](Ok("first"));
                List<String> values = await both;
                print(values, values.length);
                print(await first);
                List<Int> none = await Future.all(List<Future<Int>>());
                print(none);
                Future<Int> lost = Future.failed(Error("Lost", "one failed"));
                try {
                    print(await Future.all([Future.resolved(1), lost]));
                } catch (error) {
                    print("all", error.code, error.message);
                }
                try {
                    print(await Future.any([Future.failed(Error("A", "first")), Future.failed(Error("B", "second"))]));
                } catch (error) {
                    print("any", error.code, error.message);
                }
                try {
                    print(await Future.any(List<Future<Int>>()));
                } catch (error) {
                    print("empty", error.code);
                }
                keep[2](Ok("late"));
                return 0;
            }
            run().detach();
            """);

        Assert.Equal(
            "[first, second] 2\nready\n[]\nall Lost one failed\nany A first\nempty FutureEmpty\n", output);
    }

    [Fact]
    public void AllAndAnyAreTypedByTheFuturesTheyCombine()
    {
        IReadOnlyList<string> codes = TypeSystemTestKit.CompileErrors("""
            async fun run(): Int {
                String wrong = await Future.all([Future.resolved(1)]);
                String fine = await Future.any([Future.resolved("x")]);
                return 0;
            }
            run().detach();
            """);

        Assert.Equal(["FLET1215"], codes);
    }

    [Fact]
    public void FromHandsItsExecutorACompleterThatMayBeKeptAndCalledLater()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            var saved = null;
            var later = Future.from(fun(complete) {
                print("executor runs at once");
                saved = complete;
            });
            later.then(fun(result) { print("completed with", result); });
            print("before completing");
            saved(Ok("done"));
            print("after completing");
            """);

        Assert.Equal(
            "executor runs at once\nbefore completing\nafter completing\ncompleted with Ok(done)\n", output);
    }

    [Fact]
    public void ACompleterAnnotationNamesTheAwaitedTypeOfFutureFrom()
    {
        IReadOnlyList<string> codes = TypeSystemTestKit.CompileErrors("""
            var typed = Future.from(fun(complete: fun(Result<Int, Error>): Void) { complete(Ok(1)); });
            var wrong: Future<String> = typed;
            """);

        Assert.Equal(["FLET1215"], codes);
    }

    [Fact]
    public void FuturesAreWritableTypesAndCovariantInWhatTheyCarry()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun answer(): Future<Int> { return Future.resolved(42); }
            fun widened(): Future<Number> { return answer(); }
            fun unknown(): Future<Int> { return Future.failed(Error("not yet")); }
            widened().then(fun(result) { print("widened", result); });
            unknown().then(fun(result) {
                match (result) { Ok(_) => { print("no"); }, Err(error) => { print("failed", error.message); } }
            });
            """);

        Assert.Equal("widened Ok(42)\nfailed not yet\n", output);
    }

    [Fact]
    public void AReceiverTypedAnyReachesThenAndDetachThroughTheStandardModule()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun hide(value) { return value; }
            var future = hide(Future.resolved(3));
            future.then(fun(result) { print("dynamic", result); });
            future.detach();
            print("registered");
            """);

        Assert.Equal("registered\ndynamic Ok(3)\n", output);
    }

    [Fact]
    public void TheCompilerChecksWhatAFutureCarriesAndWhatItsCallbacksReceive()
    {
        Assert.Equal(["FLET1215"], TypeSystemTestKit.CompileErrors(
            "var wrong: Future<String> = Future.resolved(1);"));
        Assert.Equal(["FLET1970"], TypeSystemTestKit.CompileErrors(
            "var wrong = Future.failed(\"not an error\");"));
        Assert.Equal(["FLET1971"], TypeSystemTestKit.CompileErrors(
            "var wrong = Future.from(3);"));
        Assert.Equal(["FLET1972"], TypeSystemTestKit.CompileErrors("""
            var ready = Future.resolved(1);
            ready.then(fun(value: String) { print(value); });
            """));
        Assert.Equal(["FLET1205"], TypeSystemTestKit.CompileErrors("var wrong = Future.resolved(1, 2);"));
    }

    [Fact]
    public void CompletingAFutureTwiceIsACatchableRuntimeError()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            var future = Future.from(fun(complete) {
                complete(Ok(1));
                try { complete(Ok(2)); } catch (error) { print("caught", error.code); }
            });
            future.then(fun(result) { print(result); });
            """);

        Assert.Equal("caught FLET2031\nOk(1)\n", output);
    }

    [Fact]
    public void AFailureNothingObservesMakesTheRunFailInsteadOfBeingLost()
    {
        FletExecutionResult execution = Run("""
            var lost = Future.failed(Error("Nobody", "nobody listens"));
            print("ran");
            """, out string output);

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2032", execution.Error!.Code);
        Assert.Contains("nobody listens", execution.Error.Message, StringComparison.Ordinal);
        Assert.Equal("ran\n", output);
    }

    [Fact]
    public void ACallbackThatThrowsFailsTheRunWithItsOwnError()
    {
        FletExecutionResult execution = Run("""
            Future.resolved(1).then(fun(result) { throw Error("Callback", "broken callback"); });
            print("registered");
            """, out string output);

        Assert.False(execution.IsSuccess);
        Assert.Equal("Callback", execution.Error!.Code);
        Assert.Equal("registered\n", output);
    }

    [Fact]
    public void ContinuationsShareTheRunsInstructionBudget()
    {
        FletExecutionResult execution = Run("""
            var future = Future.resolved(0);
            future.then(fun(result) { var i = 0; while (true) { i = i + 1; } });
            """, out _, new FletExecutionOptions { InstructionBudget = 5_000 });

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET5001", execution.Error!.Code);
    }

    [Fact]
    public void TypedIlRunsFuturesAsTheVirtualMachineDoes() =>
        AsyncLibraryTestKit.AssertVmAndIlPrint("""
            fun answer(): Future<Int> { return Future.resolved(42); }
            answer().then(fun(result) { print(result); });
            print("first");
            """, "first\nOk(42)\n");

    [Fact]
    public void TheCBackendRefusesFuturesWithACode()
    {
        BytecodeModule module = TypeSystemTestKit.Compile("""
            fun answer(): Future<Int> { return Future.resolved(42); }
            """).Module!;

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("answer");

        Assert.False(emitted.IsSuccess);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code, StringComparison.Ordinal);
    }

    private static FletExecutionResult Run(string source, out string output, FletExecutionOptions? options = null)
    {
        StringWriter writer = new();
        FletHost host = TypeSystemTestKit.CreateHost(writer);
        FletCompilationResult compilation = TypeSystemTestKit.Compile(source, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute(options);
        output = writer.ToString().ReplaceLineEndings("\n");
        return execution;
    }
}
