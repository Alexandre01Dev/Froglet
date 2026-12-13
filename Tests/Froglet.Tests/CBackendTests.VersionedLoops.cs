using Froglet.Bytecode;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Versioned counted loops (CFunctionEmitter.Versioning.cs): a loop whose indices are the counter plus something the
/// loop does not change runs a copy without bounds and overflow checks when a guard proves none can fail, and the
/// checked loop otherwise. Either way a program prints what the virtual machine prints, failures included, and the
/// elements written before a failure are the same.
/// </summary>
public sealed partial class CBackendTests
{
    private const string VersionedKernels = """
        fun blur(dst: List<Float>, src: List<Float>, first: Int, last: Int) {
            Int i = first;
            while (i < last) {
                dst[i] = (src[i - 2] + src[i - 1] + src[i] + src[i + 1] + src[i + 2]) * 0.2;
                i += 1;
            }
        }

        fun jacobi(dst: List<Float>, src: List<Float>, n: Int) {
            Int y = 1;
            while (y < n - 1) {
                Int row = y * n;
                Int x = 1;
                while (x < n - 1) {
                    Int c = row + x;
                    dst[c] = 0.25 * (src[c - 1] + src[c + 1] + src[c - n] + src[c + n]);
                    x += 1;
                }
                y += 1;
            }
        }

        fun matmul(c: List<Float>, a: List<Float>, b: List<Float>, n: Int) {
            Int i = 0;
            while (i < n) {
                Int k = 0;
                while (k < n) {
                    Float aik = a[i * n + k];
                    Int j = 0;
                    while (j < n) {
                        c[i * n + j] = c[i * n + j] + aik * b[k * n + j];
                        j += 1;
                    }
                    k += 1;
                }
                i += 1;
            }
        }

        fun shifted(dst: List<Int>, src: List<Int>, offset: Int, count: Int) {
            Int i = 0;
            while (i < count) {
                dst[i] = src[i + offset] * 2;
                i += 1;
            }
        }

        fun floats(n: Int, step: Float): List<Float> {
            List<Float> xs = [];
            Int i = 0;
            while (i < n) { xs.add(Float(i % 7) * step); i += 1; }
            return xs;
        }

        fun ints(n: Int): List<Int> {
            List<Int> xs = [];
            Int i = 0;
            while (i < n) { xs.add(i * 3); i += 1; }
            return xs;
        }

        """;

    [Fact]
    public void VersionedLoopsThatCannotFailGiveTheVirtualMachinesResults() => AssertTiersAgree(VersionedKernels + """
        List<Float> src = floats(40, 0.5);
        List<Float> dst = floats(40, 0.0);
        blur(dst, src, 2, 38);
        print(dst);
        blur(dst, src, 30, 10);
        print(dst[5]);

        List<Float> a = floats(36, 0.25);
        List<Float> b = floats(36, 0.25);
        jacobi(b, a, 6);
        print(b);

        List<Float> ma = floats(9, 1.0);
        List<Float> mb = floats(9, 0.5);
        List<Float> mc = floats(9, 0.0);
        matmul(mc, ma, mb, 3);
        print(mc);

        List<Int> si = ints(10);
        List<Int> di = ints(10);
        shifted(di, si, 3, 7);
        print(di);
        """);

    /// <summary>
    /// The guard fails, so the checked loop runs: the first out-of-range index fails as it does on the virtual machine,
    /// after the same elements were written.
    /// </summary>
    [Fact]
    public void VersionedLoopsThatFailFailAtTheSameElementAsTheVirtualMachine() => AssertTiersAgree(VersionedKernels + """
        List<Float> src = floats(20, 0.5);
        List<Float> dst = floats(20, 0.0);
        try { blur(dst, src, 2, 19); } catch (e: Error) { print(e.code); }
        print(dst);
        try { blur(dst, src, 1, 10); } catch (e: Error) { print(e.code); }
        print(dst);

        List<Int> si = ints(10);
        List<Int> di = ints(10);
        try { shifted(di, si, 4, 7); } catch (e: Error) { print(e.code); }
        print(di);
        try { shifted(di, si, 9223372036854775800, 3); } catch (e: Error) { print(e.code); }
        print(di);
        try { shifted(di, si, -1, 3); } catch (e: Error) { print(e.code); }
        print(di);

        List<Float> small = floats(8, 1.0);
        List<Float> wide = floats(9, 1.0);
        try { matmul(small, wide, wide, 3); } catch (e: Error) { print(e.code); }
        print(small);
        try { matmul(wide, wide, wide, 3037000500); } catch (e: Error) { print(e.code); }
        """);

    [Fact]
    public void ACountedLoopOverListsIsEmittedTwiceBehindOneGuard()
    {
        BytecodeModule module = FletCompilationForTests(VersionedKernels + """
            List<Float> src = floats(40, 0.5);
            List<Float> dst = floats(40, 0.0);
            blur(dst, src, 2, 38);
            print(dst[3]);
            """);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, $"{emitted.FailureReason}");
        Assert.Contains("froglet_counted_within(", emitted.Source);
        Assert.Matches(@"L\d+_v:;", emitted.Source!);
        Assert.DoesNotContain("FLET_FAST_", emitted.Source);
    }

    private static BytecodeModule FletCompilationForTests(string source)
    {
        RunWholeProgramOnVm(source, out BytecodeModule module);
        return module;
    }
}
