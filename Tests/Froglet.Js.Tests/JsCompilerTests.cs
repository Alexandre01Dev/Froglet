using System.ComponentModel;
using System.Diagnostics;
using System.Text;

using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Js.Tests;

public sealed class JsCompilerTests
{
    [Theory]
    [InlineData("compilation-l18")]
    [InlineData("compilation-l123")]
    [InlineData("compilation-l249")]
    [InlineData("compilation-l299")]
    public async Task SelectedCorpusPrograms_MatchVmAndRecordedOutput(string id)
    {
        string corpus = Path.Combine(AppContext.BaseDirectory, "Corpus");
        string source = File.ReadAllText(Path.Combine(corpus, $"{id}.flet"));
        string recorded = File.ReadAllText(Path.Combine(corpus, $"{id}.out")).ReplaceLineEndings("\n");
        await AssertMatchesVm(source, recorded);
    }

    [Fact]
    public async Task Print_UsesRawDisplayTextAndOneLineFeedPerCall() => await AssertMatchesVm(
        """
        var absent = null
        print()
        print("a\r\nb\t", true, false, absent, "", 12, -5)
        print(print("inner"), "last")
        """,
        "\na\r\nb\t true false null  12 -5\ninner\nnull last\n");

    [Fact]
    public async Task Integers_UseSignedExactArithmeticAndStrictScalarEquality() => await AssertMatchesVm(
        """
        print(9007199254740991, -9007199254740991)
        print(9007199254740990 + 1, -9007199254740990 - 1, 3 * 3002399751580330)
        print(-7 / 3, 7 / -3, -7 / -3, -7 % 3, 7 % -3, -0, -1 / 2, -6 % 3)
        print(9007199254740991 / 2, -9007199254740991 % 2, 9007199254740991 > 9007199254740990)
        print(2 < 3, 3 <= 3, 4 >= 3, 1 == true, 0 == false, "0" == 0, null == null, "" != null)
        print("hé" + "llo", "é" == "é", "x" == "x")
        """,
        "9007199254740991 -9007199254740991\n9007199254740991 -9007199254740991 9007199254740990\n" +
        "-2 -2 2 -1 1 0 0 0\n4503599627370495 -1 true\n" +
        "true true true false false false true true\nhéllo false true\n");

    [Fact]
    public async Task Conditions_UseFrogletTruthinessAndShortCircuitToBool() => await AssertMatchesVm(
        """
        check(false); check(null); check(0); check(""); check(true); check(-1); check("0"); check(" ")
        print(0 && mark(), "0" || mark(), 1 && mark(), null || mark(), !"", !"0")
        fun check(value) {
            if (value) { print("yes"); }
            else if (value == null) { print("null"); }
            else { print("no"); }
        }
        fun mark() { print("mark"); return 1; }
        """,
        "no\nnull\nno\nno\nyes\nyes\nyes\nyes\nmark\nmark\nfalse true true true true false\n");

    [Fact]
    public async Task FunctionsAndScopes_PreserveHoistingShadowingAndEvaluationOrder() => await AssertMatchesVm(
        """
        print(read(), change(1))
        const status = "ready"
        var balance = 10
        print(read(), status, balance)
        {
            var balance = balance + 2
            print(balance = balance + 1, change(4), balance)
        }
        print(balance, combine(stamp("a", 8), stamp("b", 3)), bare(), fallThrough())
        fun read() { return status == null; }
        fun change(amount) { balance = amount; return balance; }
        fun combine(value, other) {
            var value = value - other
            return value
        }
        fun stamp(label, value) { print(label); return value; }
        fun bare() { return; }
        fun fallThrough() { var x = 1; }
        """,
        "true 1\nfalse ready 10\n13 4 13\na\nb\n4 5 null null\n");

    [Fact]
    public async Task Overloads_ByArity_EachGetTheirOwnBinding() => await AssertMatchesVm(
        """
        fun area(side) { return side * side }
        fun area(width, height) { return width * height }
        print(area(3), area(2, 5))
        """,
        "9 10\n");

    [Fact]
    public async Task FunctionNamedPrint_UsesCompilerBindingNotBuiltinSpelling() => await AssertMatchesVm(
        """
        var value = print("a")
        fun print(value) { return value + "!"; }
        if (value != "a!") { var zero = 0; 1 / zero; }
        """,
        "");

    [Fact]
    public async Task StringsAndNames_CannotInjectOrCollideWithJavaScript()
    {
        const string source = """
        fun yield(eval) {
            var let = eval
            var __proto__ = "\"); process.exit(99); // </script> ` \${oops} \\"
            var hé = "𐐷"
            return let + __proto__ + hé
        }
        var arguments = "test: "
        var createRuntime = yield(arguments)
        """ + "\nprint(createRuntime, \"A\u2028B\u2029C\")";
        await AssertMatchesVm(source,
            "test: \"); process.exit(99); // </script> ` ${oops} \\𐐷 A\u2028B\u2029C\n");
        Assert.DoesNotContain("</script>", Compile(source));
    }

    [Fact]
    public async Task Run_IsCallableAndStartsFreshOnEveryInvocation()
    {
        const string source = "read(); var count = 1; read(); fun read() { print(count); }";
        NodeRun js = await RunNode(source, times: 2);
        Assert.Equal(0, js.ExitCode);
        Assert.Equal("null\n1\nnull\n1\n", js.Output);
        Assert.Empty(js.Error);
    }

    [Theory]
    [InlineData("class Player { }", "FLETJS002")]
    [InlineData("import std.print; print(1)", "FLETJS002")]
    [InlineData("include \"neighbour.flet\"", "FLETJS002")]
    [InlineData("use custom.syntax", "FLETJS002")]
    [InlineData("export fun name() { }", "FLETJS002")]
    [InlineData("strict; print(true)", "FLETJS002")]
    [InlineData("str(1)", "FLETJS001")]
    [InlineData("std.print(1)", "FLETJS001")]
    [InlineData("gameSpawn()", "FLETJS001")]
    [InlineData("Error(\"failure\")", "FLETJS001")]
    [InlineData("print(1.0)", "FLETJS002")]
    [InlineData("print(22px)", "FLETJS002")]
    [InlineData("print(30ms)", "FLETJS002")]
    [InlineData("print(Ok(1))", "FLETJS001")]
    [InlineData("fun f(value) { return value?; }", "FLETJS002")]
    [InlineData("fun f(value) { return fun() { return value; }; }", "FLETJS002")]
    [InlineData("fun f() { fun inner() { return 0; }; return inner(); }", "FLETJS002")]
    [InlineData("fun f() { }; var value = f", "FLETJS002")]
    [InlineData("fun f() { }; { var f = 1; f(); }", "FLETJS001")]
    [InlineData("fun f() { f(); }", "FLETJS002")]
    [InlineData("fun f() { g(); }; fun g() { f(); }", "FLETJS002")]
    [InlineData("fun f(x) { return x; }; print(f(x: 1))", "FLETJS002")]
    [InlineData("fun f(x = 1) { return x; }; print(f())", "FLETJS002")]
    [InlineData("var x: Int? = null", "FLETJS002")]
    [InlineData("const x: Int = 0", "FLETJS002")]
    [InlineData("var x = null; print(x ?? 0)", "FLETJS002")]
    [InlineData("var x = null; print(x?.length)", "FLETJS002")]
    [InlineData("try { throw \"no\"; } finally { print(1); }", "FLETJS002")]
    [InlineData("while (false) { print(1); }", "FLETJS002")]
    [InlineData("for (value in [1]) { print(value); }", "FLETJS002")]
    [InlineData("var x = if (true) 1 else 2", "FLETJS002")]
    [InlineData("print([1])", "FLETJS002")]
    [InlineData("print({\"a\": 1})", "FLETJS002")]
    [InlineData("print(\"hello ${1}\")", "FLETJS002")]
    [InlineData("var x = 0; x += 1", "FLETJS002")]
    [InlineData("fun f() { }; if (false) { str(9); }", "FLETJS001")]
    [InlineData("print(1)\0print(2)", "FLETJS002")]
    public void UnsupportedSource_NeverExposesJavaScript(string source, string code) => AssertRejected(source, code);

    [Theory]
    [InlineData("print(9007199254740992)", "FLETJS003")]
    [InlineData("print(-9007199254740992)", "FLETJS003")]
    [InlineData("var max = 9223372036854775807", "FLETJS003")]
    [InlineData("print(9223372036854775808)", "FLET1002")]
    [InlineData("print(-9223372036854775808)", "FLET1002")]
    public void UnsafeIntegerLiteral_IsRejectedBeforeEmission(string source, string code) =>
        AssertRejected(source, code);

    [Fact]
    public void InvalidUtf16_IsNotSilentlyReplaced() => AssertRejected("print(\"\ud800\")", "FLETJS002");

    [Theory]
    [InlineData("var x = 1; print(unknown)", "FLET1202")]
    [InlineData("const x = 1; x = 2", "FLET1206")]
    [InlineData("fun f(x) { return x; }; f()", "FLET1205")]
    [InlineData("return 1", "FLET1210")]
    [InlineData("var = 3", "FLET1103")]
    [InlineData("print(null)", "FLET1216")]
    public void FrogletCompilerStillValidatesSupportedSyntax(string source, string code) =>
        AssertRejected(source, code);

    [Theory]
    [InlineData("print(9007199254740991 + 1)", "9007199254740992")]
    [InlineData("print(-9007199254740991 - 1)", "-9007199254740992")]
    [InlineData("print(-9007199254740991 * 2)", "-18014398509481982")]
    [InlineData("print((9007199254740991 + 1) - 1)", "9007199254740991")]
    public async Task EveryUnsafeIntermediateInt_IsRejectedAtRuntime(string statement, string vmResult)
    {
        string source = "print(\"before\"); " + statement + "; print(\"after\")";
        VmRun vm = RunVm(source);
        Assert.Null(vm.Error);
        Assert.Equal($"before\n{vmResult}\nafter\n", vm.Output);
        AssertNodeError(await RunNode(source), "before\n", "FLETJS004");
    }

    [Theory]
    [InlineData("print(1 / identity(0))", "FLET2002")]
    [InlineData("print(1 % identity(0))", "FLET2002")]
    [InlineData("print(identity(true) - identity(7))", "FLET2001")]
    [InlineData("var absent = null; print(absent > identity(7))", "FLET2001")]
    [InlineData("print(identity(null))", "FLET2006")]
    [InlineData("fun f(flag) { if (flag) { return 1; } }; print(f(false))", "FLET2006")]
    [InlineData("fun f() { var x = \"s\"; x = 1; return x; }; print(f())", "FLET2006")]
    [InlineData("print(identity(\"text\") + identity(7))", "FLET2001")]
    [InlineData("print(-identity(\"text\"))", "FLET2001")]
    [InlineData("print(9007199254740991 * 1025)", "FLET2003")]
    public async Task RuntimeErrors_MatchVmAndPreserveOutputBeforeFailure(string statement, string code)
    {
        string source = "fun identity(x) { print(x); return x; }; print(\"before\"); " +
            statement + "; print(\"after\")";
        VmRun vm = RunVm(source);
        Assert.Equal(code, vm.Error?.Code);
        NodeRun js = await RunNode(source);
        AssertNodeError(js, vm.Output, code);
        Assert.Equal($"{code}: {vm.Error!.Message}\n", js.Error);
    }

    private static void AssertRejected(string source, string code)
    {
        FletJsCompilationResult result = FletJsCompiler.Compile(source);
        Assert.False(result.IsSuccess);
        Assert.Null(result.JavaScript);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    private static async Task AssertMatchesVm(string source, string expected)
    {
        VmRun vm = RunVm(source);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
        NodeRun js = await RunNode(source);
        Assert.True(js.ExitCode == 0, js.Error);
        Assert.Empty(js.Error);
        Assert.Equal(vm.Output, js.Output);
    }

    private static void AssertNodeError(NodeRun js, string output, string code)
    {
        Assert.Equal(1, js.ExitCode);
        Assert.Equal(output, js.Output);
        Assert.StartsWith(code + ": ", js.Error);
    }

    private static VmRun RunVm(string source)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult artifact = FletCompilation.Create(source).Compile(host);
        Assert.True(artifact.IsSuccess, string.Join("\n", artifact.Diagnostics));
        using FletVirtualMachine vm = new(artifact.Module!, host);
        FletExecutionResult execution = vm.Execute();
        return new(output.ToString(), execution.Error);
    }

    private static string Compile(string source)
    {
        FletJsCompilationResult result = FletJsCompiler.Compile(source);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        return Assert.IsType<string>(result.JavaScript);
    }

    private static async Task<NodeRun> RunNode(string source, int times = 1)
    {
        const string invoke = "run(chunk => process.stdout.write(chunk));\n";
        string harness = "\ntry {\n" + string.Concat(Enumerable.Repeat(invoke, times)) + """
            } catch (error) {
                const message = error?.message ?? String(error);
                const isCoded = typeof error?.code === "string" && message.startsWith(error.code + ": ");
                process.stderr.write((isCoded ? message : "Uncoded JavaScript error: " + message) + "\n");
                process.exitCode = 1;
            }
            """;
        string script = Compile(source) + harness;
        ProcessStartInfo start = new("node")
        {
            ArgumentList = { "--input-type=module", "-" },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        start.Environment.Remove("NODE_OPTIONS");
        using Process process = StartNode(start);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.StandardInput.WriteAsync(script.AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return new(await stdout, await stderr, process.ExitCode);
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException("Node did not finish the differential test within 15 seconds.", exception);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static Process StartNode(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("The differential tests require Node.js (node on PATH).", exception);
        }
    }

    private sealed record VmRun(string Output, FletRuntimeError? Error);

    private sealed record NodeRun(string Output, string Error, int ExitCode);
}
