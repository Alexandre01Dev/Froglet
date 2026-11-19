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
    public void Il_LowersAClosureThatCapturesALocal()
    {
        // This test asserted FLETIL1405 while any capture forced the function onto the VM. Typed IL now
        // holds a captured local in a shared FletReferenceCell, as the VM holds it, so the function and the
        // closure read one storage. The function that captures is still not an IL entry point: it is only
        // reachable through the function value that carries its cells.
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun make() { var x = 1; return fun() => x; }
            var f = make();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompiler compiler = new(compilation.Module!, host);
        Assert.True(compiler.CompileFunction("make").IsSuccess);
        Assert.True(compiler.CompileModuleInitializer().IsSuccess);
        FletIlModuleCompilationResult module = compiler.CompileModule();
        Assert.True(module.IsSuccess, module.Reason?.ToString());
        module.Module!.Dispose();
    }

    [Theory]
    // A counter: the closure writes the cell its enclosing frame created, and keeps writing it after the
    // frame is gone. A second instance has its own cell.
    [InlineData("""
        fun make() {
            var n = 0;
            return fun() { n += 1; return n; };
        }
        var first = make();
        var second = make();
        print(first(), first(), second(), first());
        """, "1 2 1 3")]
    // Two closures over one local: one writes, one reads, and they see the same value.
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
    // The captured global. This is the case that forbade lowering: typed IL keeps globals in static fields
    // and the VM keeps a captured one in a cell, so a closure would have read a second copy. The global and
    // the closure must now read and write one storage, in both directions.
    [InlineData("""
        var total = 0;
        var bump = fun() { total += 1; return total; };
        print(bump(), total);
        total = 10;
        print(bump(), total);
        """, "1 1\n11 11")]
    // A captured global read and written from a named function as well as from the closure.
    [InlineData("""
        var seen = 0;
        fun record(value) { seen = seen + value; return seen; }
        var observe = fun() => seen;
        print(record(2), observe(), record(3), observe());
        """, "2 2 5 5")]
    // A fresh cell per iteration: the three closures must not share the loop binding.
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
    // The same, at the top level, where the loop binding is a captured global rather than a local.
    [InlineData("""
        List values = [];
        for (i in 0..3) { values.add(fun() => i); }
        var a = values[0]; var b = values[1]; var c = values[2];
        print(a(), b(), c());
        """, "0 1 2")]
    // A transitive capture: the inner closure reaches the cell through the outer closure's environment.
    [InlineData("""
        fun make() {
            var n = 40;
            return fun() { return fun() { n += 1; return n; }; };
        }
        var outer = make();
        var inner = outer();
        print(inner(), inner());
        """, "41 42")]
    // The cell outlives the frame even when the frame leaves by throwing. The holding global starts as a
    // function value rather than null, because a global inferred as Null is refused by an unrelated typed
    // IL limitation (FLETIL1317) that has nothing to do with captures.
    [InlineData("""
        var callback = fun() => 0;
        fun setup() {
            var value = 7;
            callback = fun() => value;
            throw Error("done");
        }
        try { setup(); } catch (e: Error) { }
        print(callback());
        """, "7")]
    // A captured local reached through a ref parameter of another function: the ref is the cell itself.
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
    // A named nested function that recurses and captures.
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
    public void Il_LowersSharedCellsAndAgreesWithTheVm(string source, string expected)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = Host(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join("\n", vmCompilation.Diagnostics));
        FletExecutionResult vmResult = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());
        Assert.Equal(
            expected.ReplaceLineEndings("\n") + "\n",
            vmOutput.ToString().ReplaceLineEndings("\n"));

        StringWriter ilOutput = new();
        FletHost ilHost = Host(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join("\n", ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        // Asserted, not tolerated: a fallback here would compare the virtual machine with itself.
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();
        Assert.Equal(
            vmOutput.ToString().ReplaceLineEndings("\n"),
            ilOutput.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Il_SharesOneStorageBetweenAClosureAndAnExportedGlobal()
    {
        // A captured global is held in a cell, and a host reading or writing the export must reach that
        // cell, not a second copy: the export and the closure are two views of one Froglet global.
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            export Int total = 0;
            var bump = fun() { total += 1; return total; };
            export Int observed = bump();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));

        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetExportedValue("total", out FletValue vmExported));
        Assert.Equal(FletValue.FromInteger(1), vmExported);

        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();
        Assert.True(ilModule.TryGetExportedValue("total", out FletValue exported));
        Assert.Equal(FletValue.FromInteger(1), exported);
        Assert.True(ilModule.TryGetExportedValue("observed", out FletValue observed));
        Assert.Equal(FletValue.FromInteger(1), observed);
    }

    [Fact]
    public void Il_RefusesARefArgumentOnAFunctionValueCall()
    {
        // The generated dispatch hands a function value its arguments as plain Froglet values and cannot
        // bind one to a byref parameter, so the function stays on the VM instead of being lowered into a
        // call that would fail at runtime. This has nothing to do with captures: the callee captures
        // nothing here.
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun alter(ref x: Int): Void { x += 1; }
            var f = alter;
            var x = 41;
            f(ref x);
            print(x);
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.False(il.IsSuccess);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, il.Reason?.Code);

        StringWriter vmOutput = new();
        FletHost vmHost = Host(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create("""
            fun alter(ref x: Int): Void { x += 1; }
            var f = alter;
            var x = 41;
            f(ref x);
            print(x);
            """).Compile(vmHost);
        Assert.True(new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute().IsSuccess);
        Assert.Equal("42", vmOutput.ToString().ReplaceLineEndings("\n").TrimEnd('\n'));
    }

    [Fact]
    public void Il_RefusesAFunctionThatCapturesAsAnEntryPoint()
    {
        // A generated function that captures takes its environment as a trailing argument, which only a
        // function value can supply. Exposed as an entry point it would be called without one, so an event
        // handler or an exported method that captures keeps the whole module on the VM.
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun make() { var x = 1; return fun() => x; }
            var f = make();
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompiler compiler = new(compilation.Module!, host);
        string capturingName = Assert
            .Single(compilation.Module!.Functions, function => function.Captures.Count != 0).Name;
        FletIlCompilationResult result = compiler.CompileFunction(capturingName);
        Assert.False(result.IsSuccess);
        Assert.Equal(FletIlFallbackCode.ClosureUnsupported, result.Reason?.Code);
    }

    [Fact]
    public void Il_LowersFunctionTypesInSignaturesAndEnforcesTheirContract()
    {
        // A function type in a signature used to refuse the function with FLETIL1405. It is lowered now:
        // the value is dynamic and its contract - the arity and the module that owns the value - is checked
        // at the argument and return boundaries, where the virtual machine checks it.
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            fun identity(f: fun(Int): Int): fun(Int): Int { return f; }
            fun plain(x: Int): Int { return x + 1; }
            fun apply(f: fun(Int): Int, x: Int): Int { return f(x); }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompiler compiler = new(compilation.Module!, host);
        Assert.True(compiler.CompileFunction("identity").IsSuccess);
        Assert.True(compiler.CompileFunction("plain").IsSuccess);

        FletIlCompilationResult apply = compiler.CompileFunction("apply");
        Assert.True(apply.IsSuccess, apply.Reason?.ToString());
        // A function value built by the virtual machine belongs to that machine, so it satisfies no
        // contract of this IL module; the VM refuses the mirror case with the same code.
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult vmValue = vm.InvokeFunction("identity", [FletValue.Null]);
        Assert.False(vmValue.IsSuccess);
        Assert.Equal("FLET2005", vmValue.Error?.Code);
        Exception failure = Assert.ThrowsAny<Exception>(() => apply.Function!.InvokeFletValues(
            FletValue.FromString("not a function"), FletValue.FromInteger(1)));
        Assert.Contains("FLET2005", failure.ToString(), StringComparison.Ordinal);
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
