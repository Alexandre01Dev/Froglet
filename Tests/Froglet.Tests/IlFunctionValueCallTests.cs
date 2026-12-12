using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The direct paths of typed IL's function values: a call site that calls a closure of this module by its id, a
/// prologue that answers a function contract from the function a closure points at, and a closure built inline.
/// Each must behave as the general path (CallFunctionValue, EnsureParameterType) and the virtual machine do.
/// </summary>
public sealed class IlFunctionValueCallTests
{
    [Theory]
    // One call site, closures of several signatures: the typed ones meet an Int argument directly, the others take
    // the general path, which converts as it always has.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        var double = fun(x: Int): Int => x * 2;
        var shout = fun(s: String): String => s + "!";
        var same = fun(x) => x;
        var half = fun(x: Float): Float => x / 2.0;
        var negate = fun(b: Bool): Bool => !b;
        print(apply(double, 21), shout("hi"), same(3), same("three"), half(3.0), negate(true));
        List functions = [double, same];
        for (f in functions) { print(f(5)); }
        """, "42 hi! 3 three 1.5 false\n10\n5")]
    // A captured variable written after the capture, and written by the closure itself.
    [InlineData("""
        fun make(): fun(Int): Int {
            var n = 1;
            var add = fun(x: Int): Int { n += x; return n; };
            n = 10;
            return add;
        }
        var add = make();
        print(add(1), add(2));
        """, "11 13")]
    // A fresh capture per iteration, called through one call site.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        Int total = 0;
        Int index = 0;
        while (index < 5) {
            Int bias = index;
            var shift = fun(x: Int): Int => x + bias;
            total += apply(shift, 100);
            index += 1;
        }
        print(total);
        """, "510")]
    // Recursion through function values, a named function passed as a value.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        fun down(n: Int): Int {
            if (n == 0) { return 0; }
            return 1 + apply(down, n - 1);
        }
        print(down(500));
        """, "500")]
    // A Void function value, whose result is null.
    [InlineData("""
        var log = fun(x: Int): Void { print(x); };
        var result = log(3);
        print(result == null);
        """, "3\ntrue")]
    // A closure that captures nothing, built many times: every value is its own.
    [InlineData("""
        List functions = [];
        for (i in 0..3) { functions.add(fun(x: Int): Int => x + 1); }
        var first = functions[0];
        var second = functions[1];
        print(first(1), second(2), first == second, first == first);
        """, "2 3 false true")]
    public void Il_CallsFunctionValuesDirectlyAndAgreesWithTheVm(string source, string expected)
    {
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", RunVm(source));
        Assert.Equal(RunVm(source), RunIl(source));
    }

    [Theory]
    // A value of another signature, through Any: the contract fails in the prologue.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        Any other = fun(s: String): String => s;
        print(apply(other, 1));
        """)]
    // A value of another kind through Any.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        Any number = 1;
        print(apply(number, 1));
        """)]
    // An overflow inside a function value called directly.
    [InlineData("""
        var square = fun(x: Int): Int => x * x;
        print(square(4000000000));
        """)]
    public void Il_FailsAsTheVmDoesThroughDirectFunctionValueCalls(string source)
    {
        FletHost vmHost = Host(TextWriter.Null);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join("\n", vmCompilation.Diagnostics));
        FletExecutionResult vmResult = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.False(vmResult.IsSuccess);
        string code = vmResult.Error!.Code;

        FletHost ilHost = Host(TextWriter.Null);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        Assert.Equal(code, ilModule.DescribeFailure(failure, "main.flet").Code);
    }

    [Fact]
    public void Il_CallsAFunctionValueTheHostHandsBackDirectly()
    {
        // A closure the module built, read by the host and handed back to another function of the module: it is
        // the module's own, so the direct path takes it; one the virtual machine built is refused as before.
        const string source = """
            fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
            export var increment = fun(x: Int): Int => x + 1;
            print(apply(increment, 0));
            """;
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        ilModule.Initialize();
        Assert.True(ilModule.TryGetExportedValue("increment", out FletValue increment));
        FletExecutionResult applied = ilModule.InvokeFunction("apply", [increment, FletValue.FromInteger(41)]);
        Assert.True(applied.IsSuccess, applied.Error?.ToString());
        Assert.Equal(FletValue.FromInteger(42), applied.Value);

        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("increment", out FletValue foreign));
        FletExecutionResult refused = ilModule.InvokeFunction("apply", [foreign, FletValue.FromInteger(41)]);
        Assert.False(refused.IsSuccess);
        Assert.Equal("FLET2028", refused.Error?.Code);

        // Null where a function is expected, which only a host can pass: refused as the virtual machine does.
        string? vmNull = vm.InvokeFunction("apply", [FletValue.Null, FletValue.FromInteger(41)]).Error?.Code;
        Assert.NotNull(vmNull);
        Assert.Equal(vmNull, ilModule.InvokeFunction("apply", [FletValue.Null, FletValue.FromInteger(41)]).Error?.Code);
    }

    private static string RunVm(string source)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static string RunIl(string source)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        // Asserted, not tolerated: a fallback here would compare the virtual machine with itself.
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static FletHost Host(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
