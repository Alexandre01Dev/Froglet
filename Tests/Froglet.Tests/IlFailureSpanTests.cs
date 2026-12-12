using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Typed IL fails as the virtual machine does: a failure inside a small function it calls directly (a function, a
/// method, a closure called by its id) on the line the virtual machine reports, and a return contract with the
/// return's error.
/// </summary>
public sealed class IlFailureSpanTests
{
    // The JIT inlines small generated callees, which then have no stack frame for IlSourceMap to read: the failure
    // is reported on the caller's call line. Marking them NoInlining fixes four of these five but slows closures
    // and structs by a third; the emitter would have to inline them itself with their own source offsets.
    [Theory(Skip = "A failure in a callee the JIT inlined is reported on the caller's line.")]
    // A closure called by id through a function value parameter.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        fun run(): Int {
            Int total = 0;
            Int index = 0;
            while (index < 3) {
                Int bias = 9223372036854775800 + index;
                var shift = fun(x: Int): Int {
                    return x + bias;
                };
                total += apply(shift, 5);
                index += 1;
            }
            return total;
        }
        print(run());
        """)]
    // A closure called by id at the site that holds it.
    [InlineData("""
        var square = fun(x: Int): Int {
            return x * x;
        };
        print(square(4000000000));
        """)]
    // A small function called directly.
    [InlineData("""
        fun square(x: Int): Int {
            return x * x;
        }
        fun run(value: Int): Int {
            return square(value) + 1;
        }
        print(run(4000000000));
        """)]
    // A small method of a class.
    [InlineData("""
        class Counter {
            var value: Int = 9223372036854775800;
            fun add(amount: Int): Int {
                this.value = this.value + amount;
                return this.value;
            }
        }
        Counter counter = Counter();
        Int index = 0;
        while (index < 10) {
            counter.add(index);
            index += 1;
        }
        """)]
    // A mutating method of a struct.
    [InlineData("""
        struct Vec2 {
            Int x = 9223372036854775800;
            fun translate(dx: Int): Void {
                this.x += dx;
            }
        }
        Vec2 position = Vec2();
        Int index = 0;
        while (index < 10) {
            position.translate(index);
            index += 1;
        }
        """)]
    public void Il_ReportsAFailureInADirectlyCalledFunctionOnTheVmLine(string source)
    {
        (FletRuntimeError vm, FletRuntimeError il) = Fail(source);
        Assert.Equal((vm.Code, vm.Position.Line), (il.Code, il.Position.Line));
    }

    [Theory]
    // A dynamic value returned where the declared type is a scalar fails the return's contract, not a type contract.
    [InlineData("""
        fun f(): Int { Any t = "x"; return t; }
        print(f());
        """)]
    [InlineData("""
        fun f(): Bool { Any t = 1; return t; }
        print(f());
        """)]
    [InlineData("""
        fun f(): Float { Any t = "x"; return t; }
        print(f());
        """)]
    [InlineData("""
        fun f(): Int32 { Any t = 2.5; return t; }
        print(f());
        """)]
    [InlineData("""
        fun f(): String { Any t = 1; return t; }
        print(f());
        """)]
    public void Il_FailsAReturnContractWithTheVmError(string source)
    {
        (FletRuntimeError vm, FletRuntimeError il) = Fail(source);
        Assert.Equal((vm.Code, vm.Message), (il.Code, il.Message));
    }

    private static (FletRuntimeError Vm, FletRuntimeError Il) Fail(string source)
    {
        FletHost vmHost = Host();
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join("\n", vmCompilation.Diagnostics));
        FletExecutionResult vmResult = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.False(vmResult.IsSuccess);

        FletHost ilHost = Host();
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule ilModule = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(() => ilModule.Initialize());
        return (vmResult.Error!, ilModule.DescribeFailure(failure, vmResult.Error!.FilePath));
    }

    private static FletHost Host() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();
}
