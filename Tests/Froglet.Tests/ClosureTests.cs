using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Xunit;

namespace Froglet.Tests;

public sealed class ClosureTests
{
    [Fact]
    public void Parse_PreservesLambdaBodiesAndFunctionTypes()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            var f: fun(Int, String): Int = fun(x: Int, s: String): Int => x;
            var g = fun(): Int { return 7; };
            fun(Int): Int h = fun(x: Int): Int => x;
            """);
        Assert.Empty(tree.Diagnostics);
        VariableDeclarationSyntax f = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.Equal("fun(Int, String): Int", f.Type!.Name);
        Assert.Equal(2, f.Type.TypeArguments.Count);
        AnonymousFunctionExpressionSyntax lambda = Assert.IsType<AnonymousFunctionExpressionSyntax>(f.Initializer);
        Assert.NotNull(lambda.ArrowToken);
        Assert.NotNull(lambda.ExpressionBody);
        Assert.Contains(lambda.ExpressionBody, lambda.DescendantsAndSelf());
        VariableDeclarationSyntax g = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.NotNull(Assert.IsType<AnonymousFunctionExpressionSyntax>(g.Initializer).Body);
        VariableDeclarationSyntax h = Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[2]);
        Assert.Equal("fun(Int): Int", h.Type!.Name);
    }

    [Theory]
    [InlineData("""
        class Counter {
            private Int count = 0;
            fun make() { return fun() { this.count += 1; return this.count; }; }
        }
        var c = Counter();
        var f = c.make();
        print(f(), f());
        """, "1 2")]
    [InlineData("""
        class Base { fun value(): Int { return 41; } }
        class Child extends Base { fun make() { return fun() => super.value() + 1; } }
        var child = Child();
        var f = child.make();
        print(f());
        """, "42")]
    [InlineData("""
        fun make() {
            var n = 0;
            return fun() { n += 1; return n; };
        }
        var counter = make();
        print(counter(), counter());
        """, "1 2")]
    [InlineData("""
        fun make() {
            var n = 0;
            var inc = fun() { n += 1; return n; };
            var get = fun() => n;
            return [inc, get];
        }
        var pair = make();
        var inc = pair[0];
        var get = pair[1];
        print(inc(), get(), inc(), get());
        """, "1 1 2 2")]
    [InlineData("""
        fun make() {
            List values = [];
            for (i in 0..3) { values.add(fun() => i); }
            return values;
        }
        var values = make();
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "0 1 2")]
    [InlineData("""
        fun make() {
            List values = [];
            for (i in [3, 4, 5]) { values.add(fun() => i); }
            return values;
        }
        var values = make();
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "3 4 5")]
    [InlineData("""
        List values = [];
        for (i in 0..3) { values.add(fun() => i); }
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "0 1 2")]
    [InlineData("""
        fun make() {
            List values = [];
            for (i in 0..3) {
                var local = i;
                values.add(fun() => local);
            }
            return values;
        }
        var values = make();
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "0 1 2")]
    [InlineData("""
        fun outer() {
            fun factorial(n) {
                if (n <= 1) { return 1; }
                return n * factorial(n - 1);
            }
            return factorial;
        }
        var f = outer();
        print(f(5));
        """, "120")]
    [InlineData("""
        fun twice(x) { return x * 2; }
        fun apply(f, x) { return f(x); }
        var f = twice;
        print(apply(f, 21), apply(fun(x) => x + 1, 41));
        """, "42 42")]
    [InlineData("""
        fun apply(f: fun(Int): Int, x: Int): Int { return f(x); }
        var f: fun(Int): Int = fun(x: Int): Int => x + 1;
        print(apply(f, 41));
        """, "42")]
    [InlineData("""
        var callback = null;
        fun setup() {
            var value = 7;
            callback = fun() => value;
            throw Error("done");
        }
        try { setup(); } catch (e: Error) { }
        print(callback());
        """, "7")]
    [InlineData("""
        fun make() {
            List values = [];
            for (i in 0..3) {
                try { throw Error(str(i)); }
                catch (e: Error) { values.add(fun() => e.message); }
            }
            return values;
        }
        var values = make();
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "0 1 2")]
    [InlineData("""
        fun alter(ref x: Int): Void { x += 1; }
        var f = alter;
        var x = 41;
        f(ref x);
        print(x);
        """, "42")]
    [InlineData("""
        fun alter(ref x: Int) { x += 2; }
        fun make() {
            var x = 1;
            var f = fun() { alter(ref x); return x; };
            alter(ref x);
            return f;
        }
        var f = make();
        print(f(), f());
        """, "5 7")]
    [InlineData("""
        List values = [];
        for (i in 0..3) {
            var local = i;
            fun next(n) { if (n == 0) { return local; }; return next(n - 1); }
            values.add(next);
        }
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(1), b(1), c(1));
        """, "0 1 2")]
    [InlineData("""
        fun make(n: Int): fun(Int): Int { return fun(x: Int): Int => x + n; }
        var f = make(40);
        print(f(2));
        """, "42")]
    [InlineData("""
        List<fun(Int): Int> fs = [fun(x: Int): Int => x + 1];
        print(fs[0](41));
        """, "42")]
    [InlineData("""
        var f: fun(Int): Int? = fun(x: Int): Int? => if (x == 0) null else x;
        print(f(0) ?? 0, f(1) ?? 0);
        """, "0 1")]
    [InlineData("""
        var f: Optional<fun(Int): Int> = fun(x: Int): Int => x + 1;
        var g = f ?? fun(x: Int): Int => x;
        print(g(41));
        """, "42")]
    [InlineData("""
        fun make() {
            var n = 40;
            return fun() { return fun() { n += 1; return n; }; };
        }
        var outer = make();
        var inner = outer();
        print(inner(), inner());
        """, "41 42")]
    public void Execute_Closures(string source, string expected)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(expected + Environment.NewLine, output.ToString());
    }

    [Theory]
    [InlineData("fun outer(ref x: Int) { return fun() => x; }")]
    [InlineData("fun outer(ref x: Int) { return fun() => fun() => x; }")]
    [InlineData("fun outer() { var x = 1; ref var y = x; return fun() => y; }")]
    public void Compile_RejectsCapturedRefAliases(string source)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host(TextWriter.Null));
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1287");
    }

    [Theory]
    [InlineData("var f = 1; f();", "FLET2028")]
    [InlineData("fun a(x) { return x; }; var f = a; f();", "FLET2029")]
    public void Execute_RejectsInvalidFunctionCalls(string source, string code)
    {
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.Equal(code, result.Error?.Code);
    }

    [Theory]
    [InlineData("var f: fun(Int): Int = fun(x: Int): Int => x; f();", "FLET1205")]
    [InlineData("var f: fun(Int): Int = fun(x: Int): Int => x; f(\"bad\");", "FLET1215")]
    [InlineData("var f = fun(x) => x; f(x: 1);", "FLET1294")]
    [InlineData("var f = fun(x = 1) => x;", "FLET1298")]
    public void Compile_RejectsUnsupportedFunctionValueCalls(string source, string code)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host(TextWriter.Null));
        Assert.Contains(result.Diagnostics, d => d.Code == code);
    }

    [Fact]
    public void Runtime_RejectsFunctionsFromAnotherVm()
    {
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun invoke(f) { return f(); }
            var callback = fun() => 42;
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine first = new(compilation.Module!, host);
        using FletVirtualMachine second = new(compilation.Module!, host);
        Assert.True(first.Execute().IsSuccess);
        Assert.True(second.Execute().IsSuccess);
        Assert.True(first.TryGetGlobal("callback", out FletValue callback));
        Assert.Equal("FLET2028", second.InvokeFunction("invoke", [callback]).Error?.Code);
    }

    [Fact]
    public void Runtime_ChecksGradualFunctionTypeBoundary()
    {
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            var value: Any = fun(x: String): String => x;
            var f: fun(Int): Int = value;
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.Equal("FLET2005", result.Error?.Code);
    }

    [Fact]
    public void Compile_OnlyPromotesCapturedLocalSlots()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            fun make() {
                var captured = 1;
                var ordinary = 2;
                var f = fun() => captured;
                return f;
            }
            """).Compile(Host(TextWriter.Null));
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        var make = compilation.Module!.Functions.Single(function => function.Name == "make");
        Assert.Equal(3, make.LocalCount);
        Assert.Equal([0], make.CapturedLocals);
    }

    [Fact]
    public void Event_InvokesStoredClosureAfterCreatingFrameHasReturned()
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new TestGameFletModule(), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun make() { var n = 0; return fun() { n += 1; return n; }; }
            var callback = make();
            on game.start() { print(callback()); }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult first = vm.InvokeEvent(TestFletEventNames.GameStart);
        FletExecutionResult second = vm.InvokeEvent(TestFletEventNames.GameStart);
        Assert.True(first.IsSuccess, first.Error?.ToString());
        Assert.True(second.IsSuccess, second.Error?.ToString());
        Assert.Equal($"1{Environment.NewLine}2{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_RejectsIndirectCallsFromRealtimeCallbacks()
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new TestGameFletModule(), exposeGlobally: true).Build();
        FletCompilationResult result = FletCompilation.Create("""
            fun apply(f) { f(); }
            fun action() { }
            on game.update(dt) { apply(action); }
            """).Compile(host);
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET5004");
    }

    [Fact]
    public void Compile_RejectsIncompatibleFunctionSignature()
    {
        FletCompilationResult result = FletCompilation.Create("""
            var f: fun(Int): Int = fun(x: String): String => x;
            """).Compile(Host(TextWriter.Null));
        Assert.Contains(result.Diagnostics, d => d.Code == "FLET1215");
    }

    [Fact]
    public void Il_ExplicitlyFallsBackForClosures()
    {
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun make() { var x = 1; return fun() => x; }
            var f = make();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompiler compiler = new(compilation.Module!, host);
        FletIlCompilationResult result = compiler.CompileFunction("make");
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, result.Reason?.Code);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, compiler.CompileModuleInitializer().Reason?.Code);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, compiler.CompileModule().Reason?.Code);
    }

    [Fact]
    public void Il_RejectsFunctionSignaturesButStillCompilesUnrelatedFunctions()
    {
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun identity(f: fun(Int): Int): fun(Int): Int { return f; }
            fun plain(x: Int): Int { return x + 1; }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompiler compiler = new(compilation.Module!, host);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, compiler.CompileFunction("identity").Reason?.Code);
        Assert.True(compiler.CompileFunction("plain").IsSuccess);
    }

    [Fact]
    public void Il_LowersFunctionValuesThatCaptureNothingAndAgreesWithTheVm()
    {
        const string source = """
            var twice = fun(x: Int): Int => x * 2;
            var add = fun(a: Int, b: Int): Int { return a + b; };
            print(str(twice(21)));
            print(str(add(2, 3)));
            print(str(twice(add(4, 6))));
            """;

        StringWriter vmOutput = new();
        FletHost vmHost = Host(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join("\n", vmCompilation.Diagnostics));
        FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        StringWriter ilOutput = new();
        FletHost ilHost = Host(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join("\n", ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();

        Assert.Equal("42\n5\n20\n", vmOutput.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(
            vmOutput.ToString().ReplaceLineEndings("\n"),
            ilOutput.ToString().ReplaceLineEndings("\n"));
    }

    private static FletHost Host(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
