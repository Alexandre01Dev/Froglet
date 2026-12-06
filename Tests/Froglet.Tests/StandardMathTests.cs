using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.math (FROGLET_SPEC.md §13.8) on the virtual machine, typed IL and natively: the same checks, IEEE 754's special
/// cases and std.math's own choices (round half away from zero, C's pow) included, pass on every backend. The web
/// build's are in WebBuildTests (StdMath_*).
/// </summary>
public sealed class StandardMathTests
{
    /// <summary>
    /// Each line is a check; the kernel returns the number of the first that fails, 0 when all pass. The exact
    /// functions are compared with ==, the others within a few ulps (two math libraries may differ in the last bit).
    /// Negative zero is told by atan2, which gives -PI for (-0.0, -1.0): Froglet's == finds -0.0 equal to 0.0.
    /// </summary>
    private const string Checks = """
        include std.math as math;

        fun isNegativeZero(x: Float): Bool { return x == 0.0 && math.atan2(x, -1.0) < 0.0; }
        fun near(a: Float, b: Float): Bool { return math.abs(a - b) <= math.abs(b) * 0.000000000000001; }
        fun check(failed: Int, index: Int, ok: Bool): Int {
            if (failed == 0 && !ok) { return index; }
            return failed;
        }

        fun kernel(iterations: Int): Int {
            Float one = Float(iterations);
            Float nan = math.sqrt(-one);
            Float inf = math.exp(1000.0 * one);
            Float ninf = -inf;
            Int f = 0;
            f = check(f, 1, math.sqrt(16.0 * one) == 4.0);
            f = check(f, 2, math.sqrt(16) == 4.0 && math.sqrt(iterations) == 1.0);
            f = check(f, 3, math.isNaN(math.sqrt(-2.0 * one)));
            f = check(f, 4, isNegativeZero(math.sqrt(-0.0 * one)) && math.sqrt(inf) == inf);
            f = check(f, 5, math.sqrt(2.0 * one) == 1.4142135623730951);
            f = check(f, 6, math.abs(-2.5 * one) == 2.5 && math.abs(-3) == 3.0 && math.abs(ninf) == inf);
            f = check(f, 7, math.abs(-0.0 * one) == 0.0 && !isNegativeZero(math.abs(-0.0 * one)));
            f = check(f, 8, math.floor(-2.5 * one) == -3.0 && math.ceil(-2.5 * one) == -2.0);
            f = check(f, 9, isNegativeZero(math.ceil(-0.5 * one)) && math.floor(2.0 * one) == 2.0);
            f = check(f, 10, math.ceil(2.0000001 * one) == 3.0 && math.floor(ninf) == ninf && math.isNaN(math.ceil(nan)));
            f = check(f, 11, math.round(2.5 * one) == 3.0 && math.round(-2.5 * one) == -3.0);
            f = check(f, 12, math.round(0.5 * one) == 1.0 && math.round(1.5 * one) == 2.0 && math.round(-1.5 * one) == -2.0);
            f = check(f, 13, math.round(2.4 * one) == 2.0 && math.round(-2.6 * one) == -3.0 && math.round(-0.5 * one) == -1.0);
            f = check(f, 14, isNegativeZero(math.round(-0.4 * one)) && isNegativeZero(math.round(-0.0 * one)));
            f = check(f, 15, math.round(0.49999999999999994 * one) == 0.0 && math.round(4503599627370497.0 * one) == 4503599627370497.0);
            f = check(f, 16, math.isNaN(math.round(nan)) && math.round(inf) == inf && math.round(ninf) == ninf);
            f = check(f, 17, math.sin(0.0 * one) == 0.0 && isNegativeZero(math.sin(-0.0 * one)) && math.cos(0.0 * one) == 1.0);
            f = check(f, 18, near(math.sin(one), 0.8414709848078965) && near(math.cos(one), 0.5403023058681398));
            f = check(f, 19, near(math.tan(one), 1.5574077246549023) && math.isNaN(math.sin(inf)) && math.isNaN(math.cos(nan)));
            f = check(f, 20, math.atan2(0.0, -one) == math.PI && math.atan2(-0.0, -one) == -math.PI);
            f = check(f, 21, math.atan2(one, 0.0) == math.PI / 2.0 && near(math.atan2(one, one), math.PI / 4.0));
            f = check(f, 22, math.exp(0.0 * one) == 1.0 && math.exp(ninf) == 0.0 && inf > 1.0 && math.isNaN(math.exp(nan)));
            f = check(f, 23, near(math.exp(one), math.E) && near(math.exp(-one), 0.36787944117144233));
            f = check(f, 24, math.log(one) == 0.0 && math.log(0.0 * one) == ninf && math.isNaN(math.log(-one)));
            f = check(f, 25, near(math.log(math.E * one), 1.0) && near(math.log(10.0 * one), 2.302585092994046));
            f = check(f, 26, near(math.log10(1000.0 * one), 3.0) && math.log10(one) == 0.0 && math.log10(0.0 * one) == ninf);
            f = check(f, 27, math.isNaN(math.log10(-one)) && near(math.log10(2.0 * one), 0.3010299956639812));
            f = check(f, 28, math.pow(2.0 * one, 10.0) == 1024.0 && math.pow(2, 10) == 1024.0 && math.pow(iterations, iterations) == 1.0);
            f = check(f, 29, math.pow(one, nan) == 1.0 && math.pow(nan, 0.0 * one) == 1.0);
            f = check(f, 30, math.pow(-one, inf) == 1.0 && math.pow(-one, ninf) == 1.0);
            f = check(f, 31, math.isNaN(math.pow(-8.0 * one, 1.0 / 3.0)) && math.pow(0.0 * one, -one) == inf);
            f = check(f, 32, near(math.pow(2.0 * one, 0.5), math.sqrt(2.0)) && math.pow(-2.0 * one, 3.0) == -8.0);
            f = check(f, 33, math.hypot(3.0 * one, 4.0) == 5.0 && math.hypot(3, 4) == 5.0);
            f = check(f, 34, math.hypot(inf, nan) == inf && math.hypot(nan, ninf) == inf && math.isNaN(math.hypot(nan, one)));
            Float big = math.pow(10.0 * one, 200.0);
            f = check(f, 35, math.isFinite(math.hypot(big, big)) && near(math.hypot(big, big) / big, math.sqrt(2.0)));
            f = check(f, 36, math.isNaN(nan) && !math.isNaN(one) && !math.isNaN(inf) && !math.isNaN(ninf));
            f = check(f, 37, math.isFinite(one) && math.isFinite(-0.0) && !math.isFinite(inf) && !math.isFinite(ninf) && !math.isFinite(nan));
            f = check(f, 38, math.PI == 3.141592653589793 && math.E == 2.718281828459045);
            Float tau = 2.0 * math.PI;
            f = check(f, 39, tau == 6.283185307179586 && near(math.sin(math.PI / 6.0 * one), 0.5));
            f = check(f, 40, Int(math.round(2.5 * one)) == 3 && Int(math.floor(-0.5 * one)) == -1);
            return f;
        }
        """;

    [Fact]
    public void EveryCheckPassesOnTheVirtualMachineAndTypedIl()
    {
        BytecodeModule module = CBackendTests.Compile(Checks);
        Assert.Equal("ok 0", CBackendTests.RunOnVirtualMachine(module, 1));
        Assert.Equal("ok 0", CBackendTests.RunOnIl(module, 1));
    }

    [Fact]
    public void EveryCheckPassesNatively()
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;

        BytecodeModule module = CBackendTests.Compile(Checks);
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal("ok 0", CBackendTests.BuildAndRun(compiler, emitted, 1));
    }

    /// <summary>What print writes for std.math's results on the virtual machine: NaN, the infinities and -0 included.</summary>
    [Fact]
    public void ResultsPrintAsFloats()
    {
        using StringWriter output = new() { NewLine = "\n" };
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            include std.math as math;
            print(math.PI, math.E, math.sqrt(2.25), math.sqrt(16), math.abs(-3), math.round(-2.5), math.round(-0.4));
            print(math.floor(-0.5), math.ceil(-0.5), math.sqrt(-1.0), math.log(0.0), math.exp(1000.0), math.pow(2, 10));
            print(math.hypot(3, 4), math.isNaN(math.sqrt(-1.0)), math.isFinite(1.0), typeOf(math.abs(-3)));
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(
            "3.141592653589793 2.718281828459045 1.5 4 3 -3 -0\n" +
            "-1 -0 NaN -Infinity Infinity 1024\n" +
            "5 true true Float\n",
            output.ToString());
    }

    /// <summary>An argument that is not a number is refused when the program is compiled.</summary>
    [Theory]
    [InlineData("math.sqrt(\"4\")")]
    [InlineData("math.pow(2.0)")]
    [InlineData("math.abs(true)")]
    public void ANonNumberIsRefused(string call)
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compilation =
            FletCompilation.Create("include std.math as math;\nprint(" + call + ");").Compile(host);
        Assert.False(compilation.IsSuccess);
    }
}
