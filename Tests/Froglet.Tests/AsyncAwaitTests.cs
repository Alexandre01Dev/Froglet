using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A8 items 2 and 3: <c>await</c> as an expression, async inferred from it (T becomes Future&lt;T&gt;), the ignored
/// Future diagnostic, and the AsyncLowerer that keeps every control construct correct across an await.
/// </summary>
public sealed class AsyncAwaitTests
{
    private const string Helpers = """
        fun later(value): Future<Any> { return Future.resolved(value); }
        fun fail(code: String): Future<Int> { return Future.failed(Error(code, "failed " + code)); }
        fun show(label, future) { future.then(fun(result) { print(label, result); }); }

        """;

    // ------------------------------------------------------------------------------------------------- parsing

    [Fact]
    public void AwaitParsesAsAPrefixOperatorWhoseTrailingQuestionMarkPropagatesTheAwaitedResult()
    {
        SyntaxTree tree = SyntaxTree.Parse("fun f(): Result<Int, Error> { var value = await load()?; return Ok(value); }");
        Assert.Empty(tree.Diagnostics);
        FunctionDeclarationSyntax function = Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        VariableDeclarationSyntax declaration =
            Assert.IsType<VariableDeclarationSyntax>(function.Body!.Statements[0]);
        ResultPropagationExpressionSyntax propagation =
            Assert.IsType<ResultPropagationExpressionSyntax>(declaration.Initializer);
        AwaitExpressionSyntax awaitExpression = Assert.IsType<AwaitExpressionSyntax>(propagation.Expression);
        Assert.IsType<CallExpressionSyntax>(awaitExpression.Operand);
    }

    [Fact]
    public void AsyncAndAwaitStayOrdinaryNamesWhereTheNewReadingCannotApply()
    {
        // Both were reserved words the lexer read as identifiers; a program that used them as names keeps working.
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            var await = 2;
            var async = await + 1;
            fun twice(x) { return x * 2; }
            print(await, async, twice(await));
            """);

        Assert.Equal("2 3 4\n", output);
    }

    [Fact]
    public void AsyncModifiersParseOnFunctionsMethodsLambdasAndHandlers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            async fun ready(): Int { return 1; }
            class Box { async fun open(): Int { return 2; } }
            var lambda = async fun() => 3;
            event tick();
            on tick() async { print(1); }
            """);

        Assert.Empty(tree.Diagnostics);
        Assert.True(Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]).IsAsync);
        ClassDeclarationSyntax box = Assert.IsType<ClassDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.True(Assert.IsType<FunctionDeclarationSyntax>(box.Members[0]).IsAsync);
        VariableDeclarationSyntax lambda = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]);
        Assert.True(Assert.IsType<AnonymousFunctionExpressionSyntax>(lambda.Initializer).IsAsync);
        Assert.True(Assert.IsType<EventDeclarationSyntax>(tree.Root.Statements[4]).IsAsync);
    }

    // ---------------------------------------------------------------------------------------- inference

    [Fact]
    public void AFunctionThatAwaitsReturnsAFutureOfItsDeclaredType()
    {
        Assert.Equal(["FLET1215"], TypeSystemTestKit.CompileErrors("""
            fun answer(): Int { await Future.resolved(0); return 42; }
            var direct: Int = answer();
            """));

        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            fun answer(): Int { await Future.resolved(0); return 42; }
            async fun declared(): Int { return 7; }
            var future: Future<Int> = answer();
            future.then(fun(result) { print("awaited", result); });
            declared().then(fun(result) { print("declared async", result); });
            """);
        Assert.Equal("declared async Ok(7)\nawaited Ok(42)\n", output);
    }

    [Fact]
    public void TheCodeBeforeTheFirstAwaitRunsAtOnceAndTheRestAlwaysLater()
    {
        // Even an await on a Future that is already complete gives the caller the floor first.
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            fun work(): Int {
                print("1 before the await");
                var value = await Future.resolved(41);
                print("3 after the await");
                return value + 1;
            }
            show("4 result", work());
            print("2 caller continues");
            """);

        Assert.Equal("1 before the await\n2 caller continues\n3 after the await\n4 result Ok(42)\n", output);
    }

    // ---------------------------------------------------------------------------------------- lowering

    [Fact]
    public void BranchesLoopsAndCollectionsAwaitInsideThem()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            fun branches(flag: Bool): String {
                var label = "start";
                if (flag) { label = await later("yes"); } else { label = "no"; }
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
            fun nested(): String {
                var cells = [];
                for (row in 0..3) {
                    for (col in 0..2) {
                        if (col == 1 && row == 1) { continue; }
                        cells.add(str(row) + str(await later(col)));
                    }
                }
                return str(cells);
            }
            fun loopReturn(): Int {
                var i = 0;
                while (true) {
                    i = i + 1;
                    if (await later(i) == 4) { return i * 10; }
                }
            }
            show("yes", branches(true));
            show("no", branches(false));
            show("loops", loops());
            show("collections", collections());
            show("nested", nested());
            show("loopReturn", loopReturn());
            """);

        Assert.Contains("yes Ok(yes!)\n", output, StringComparison.Ordinal);
        Assert.Contains("no Ok(no!)\n", output, StringComparison.Ordinal);
        Assert.Contains("loops Ok(25)\n", output, StringComparison.Ordinal);
        Assert.Contains("collections Ok(abc024)\n", output, StringComparison.Ordinal);
        Assert.Contains("nested Ok([00, 01, 10, 20, 21])\n", output, StringComparison.Ordinal);
        Assert.Contains("loopReturn Ok(40)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ALoopWhoseIterationsRarelySuspendDoesNotGrowTheStack()
    {
        // Iterations that finish without suspending repeat inside the trampoline instead of recursing.
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            fun many(): Int {
                var count = 0;
                var i = 0;
                while (i < 3000) {
                    i = i + 1;
                    if (i % 1000 == 0) { await later(0); }
                    count = count + 1;
                }
                return count;
            }
            show("many", many());
            """);

        Assert.Equal("many Ok(3000)\n", output);
    }

    [Fact]
    public void TryCatchFinallyDeferAndUsingStayCorrectAcrossAwait()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            class SaveError extends Error {}
            class Resource : Disposable {
                var name: String = "";
                init(name: String) { this.name = name; }
                fun dispose() { print("disposed", this.name); }
            }
            fun guarded(): String {
                var trace = "";
                try {
                    trace = trace + "try;";
                    var value = await fail("nope");
                    trace = trace + "unreachable;";
                } catch (error) {
                    trace = trace + "caught " + error.message + ";";
                    await later(1);
                    trace = trace + "after await in catch;";
                } finally {
                    trace = trace + "finally;";
                }
                return trace;
            }
            fun typedCatch(): String {
                var trace = "";
                try {
                    try { await fail("one"); } catch (error: SaveError) { trace = trace + "wrong;"; }
                } catch (error) {
                    trace = trace + "outer " + error.code + ";";
                }
                try {
                    try { await fail("two"); } catch (error) { trace = trace + "inner;"; throw; }
                } catch (error) {
                    trace = trace + "rethrown " + error.code + ";";
                }
                return trace;
            }
            fun finallyAwaits(): String {
                var trace = "";
                var i = 0;
                while (i < 3) {
                    i = i + 1;
                    try {
                        if (i == 2) { break; }
                        trace = trace + "body" + str(i) + ";";
                    } finally {
                        trace = trace + "cleanup" + str(await later(i)) + ";";
                    }
                }
                return trace;
            }
            fun earlyReturn(): String {
                try {
                    await later(1);
                    return "returned";
                } finally {
                    print("finally runs before the return completes");
                }
            }
            fun deferred(): String {
                var trace = [];
                fun note(x) { trace.add(x); }
                {
                    defer note("deferred");
                    note("before");
                    await later(1);
                    note("after");
                }
                note("end");
                return str(trace);
            }
            fun usingAwaits(): String {
                using var resource = Resource("file") {
                    await later(1);
                    print("using body");
                }
                return "done";
            }
            show("guarded", guarded());
            show("typedCatch", typedCatch());
            show("finallyAwaits", finallyAwaits());
            show("earlyReturn", earlyReturn());
            show("deferred", deferred());
            show("using", usingAwaits());
            """);

        Assert.Contains("guarded Ok(try;caught failed nope;after await in catch;finally;)\n", output,
            StringComparison.Ordinal);
        Assert.Contains("typedCatch Ok(outer one;inner;rethrown two;)\n", output, StringComparison.Ordinal);
        Assert.Contains("finallyAwaits Ok(body1;cleanup1;cleanup2;)\n", output, StringComparison.Ordinal);
        Assert.Contains("finally runs before the return completes\n", output, StringComparison.Ordinal);
        Assert.Contains("earlyReturn Ok(returned)\n", output, StringComparison.Ordinal);
        Assert.Contains("deferred Ok([before, after, deferred, end])\n", output, StringComparison.Ordinal);
        Assert.Contains("using body\ndisposed file\n", output, StringComparison.Ordinal);
        Assert.True(output.IndexOf("disposed file", StringComparison.Ordinal) <
            output.IndexOf("using Ok(done)", StringComparison.Ordinal), output);
    }

    [Fact]
    public void QuestionMarkAndErrorsPropagateThroughTheFutures()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            fun propagate(flag: Bool): Result<Int, String> {
                fun source(): Future<Result<Int, String>> {
                    return Future.resolved(if (flag) Ok(5) else Err("bad"));
                }
                var value = await source()?;
                return Ok(value * 2);
            }
            fun propagatesFailure(): Int {
                var value = await fail("deep");
                return value + 1;
            }
            show("ok", propagate(true));
            show("err", propagate(false));
            show("failure", propagatesFailure());
            """);

        Assert.Contains("ok Ok(Ok(10))\n", output, StringComparison.Ordinal);
        Assert.Contains("err Ok(Err(bad))\n", output, StringComparison.Ordinal);
        Assert.Contains("failure Err(Error(deep): failed deep)\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortCircuitsConditionalsAndMatchesEvaluateAwaitsOnlyWhenTheyWould()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            fun shortCircuit(): String {
                var calls = 0;
                fun bump(v) { calls = calls + 1; return Future.resolved(v); }
                var a = false && await bump(true);
                var b = true || await bump(false);
                var c = true && await bump(true);
                var d = null ?? await bump("filled");
                var e = if (calls > 0) await bump("then") else "else";
                var f = match (calls) { 0 => "zero", _ => await bump("many") };
                return str([a, b, c, d, e, f, calls]);
            }
            fun order(): String {
                var trace = [];
                fun step(label) { trace.add(label); return label; }
                var joined = step("a") + await later(step("b")) + step("c");
                return joined + " " + str(trace);
            }
            show("shortCircuit", shortCircuit());
            show("order", order());
            """);

        Assert.Contains("shortCircuit Ok([false, true, true, filled, then, many, 4])\n", output,
            StringComparison.Ordinal);
        Assert.Contains("order Ok(abc [a, b, c])\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void MethodsLambdasAndLocalFunctionsAreAsyncWhenTheyAwait()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine(Helpers + """
            class Counter {
                var count: Int = 0;
                fun bump(by: Int): Int {
                    var step = await later(by);
                    this.count = this.count + step;
                    return this.count;
                }
            }
            fun methods(): Int {
                var counter = Counter();
                await counter.bump(2);
                return await counter.bump(3);
            }
            fun lambdas(): String {
                var twice = fun(x: Int): Int { return (await later(x)) * 2; };
                var arrow = fun(x) => await later(x + 1);
                fun localAsync(s: String): String { return await later(s) + "!"; }
                return str([await twice(4), await arrow(1), await localAsync("hi")]);
            }
            show("methods", methods());
            show("lambdas", lambdas());
            """);

        Assert.Contains("methods Ok(5)\n", output, StringComparison.Ordinal);
        Assert.Contains("lambdas Ok([8, 2, hi!])\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsyncEventHandlerRunsItsBodyAcrossAwaits()
    {
        string output = TypeSystemTestKit.RunOnVirtualMachine("""
            event tick();
            on tick() async {
                var value = await Future.resolved(2);
                print("tick", value);
            }
            emit tick();
            print("emitted");
            """);

        Assert.Equal("emitted\ntick 2\n", output);
    }

    // ---------------------------------------------------------------------------------------- diagnostics

    [Fact]
    public void AwaitIsRefusedWhereNoFunctionCanBecomeAsync()
    {
        TypeSystemTestKit.AssertOnlyError("var x = await Future.resolved(1);", "FLET1962");
        TypeSystemTestKit.AssertOnlyError("event tick(); on tick() { await Future.resolved(1); }", "FLET1965");
        TypeSystemTestKit.AssertOnlyError("class A { init() { await Future.resolved(1); } }", "FLET1966");
        TypeSystemTestKit.AssertOnlyError("fun f() { var x = await 5; }", "FLET1960");
        TypeSystemTestKit.AssertOnlyError("event tick(); on tick() async { await Future.resolved(2); return 3; }",
            "FLET1266");
        TypeSystemTestKit.AssertOnlyError("fun f(): Int { var r = await Future.resolved(Ok(1)); return r?; }",
            "FLET1268");
        TypeSystemTestKit.AssertOnlyError("fun f(): String { await Future.resolved(1); return 5; }", "FLET1217");
    }

    [Fact]
    public void ARedeclarationAcrossAnAwaitIsStillReported()
    {
        // The lowering nests what follows an await into a closure, where shadowing would be legal.
        TypeSystemTestKit.AssertOnlyError(
            "fun f() { var x = 1; await Future.resolved(0); var x = 2; }", "FLET1201");
    }

    [Fact]
    public void AnIgnoredFutureIsAWarningInTheGradualEdition()
    {
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            fun answer(): Future<Int> { return Future.resolved(1); }
            answer();
            answer().detach();
            var kept = answer();
            answer().then(fun(result) { print(result); });
            """);

        Diagnostic warning = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1961", warning.Code);
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(2, warning.Position.Line);
    }

    [Fact]
    public void AnIgnoredFutureIsAnErrorInAStrictFile()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            strict;
            fun answer(): Future<Int> { return Future.resolved(1); }
            answer();
            """).Compile(TypeSystemTestKit.CreateHost(TextWriter.Null));

        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1961" && diagnostic.Severity == FletDiagnosticSeverity.Error);
    }

    [Fact]
    public void AFailingAsyncFunctionNobodyAwaitsMakesTheRunFail()
    {
        StringWriter writer = new();
        FletHost host = TypeSystemTestKit.CreateHost(writer);
        FletCompilationResult compilation = TypeSystemTestKit.Compile("""
            fun main() {
                await Future.resolved(0);
                throw Error("Main", "main failed");
            }
            main().detach();
            """, host);
        using FletVirtualMachine vm = new(compilation.Module!, host);

        FletExecutionResult execution = vm.Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2032", execution.Error!.Code);
        Assert.Contains("main failed", execution.Error.Message, StringComparison.Ordinal);
    }
}
