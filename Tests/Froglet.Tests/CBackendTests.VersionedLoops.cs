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
    [Fact]
    public void CountedBlockGuardsPreserveLateOverflowAndStridedTails() => AssertTiersAgree("""
        fun totalStride(values: List<Int>, end: Int): Int {
            Int index = 0;
            Int total = 0;
            while (index < end) {
                total += values[index];
                index += 3;
            }
            return total;
        }
        fun totalAll(values: List<Int>): Int {
            Int sum = 0;
            for (value in values) { sum += value; }
            return sum;
        }
        List<Int> values = [];
        Int index = 0;
        while (index < 4101) { values.add(index % 17); index += 1; }
        print(totalAll(values));
        print(totalStride(values, 2047));
        print(totalStride(values, 2048));
        print(totalStride(values, 4101));
        try { print(totalStride(values, 4102)); } catch (e: Error) { print(e.code); }
        values[4098] = 9223372036854775807;
        try { print(totalStride(values, 4101)); } catch (e: Error) { print(e.code); }
        try { print(totalAll(values)); } catch (e: Error) { print(e.code); }
        """);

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

    private const string IntKernels = """
        fun scale(ys: List<Int>, xs: List<Int>, k: Int) {
            Int i = 0;
            while (i < ys.length) {
                ys[i] = xs[i] * k + 1;
                i += 1;
            }
        }

        fun total(xs: List<Int>): Int {
            Int s = 0;
            Int i = 0;
            while (i < xs.length) {
                s += xs[i];
                i += 1;
            }
            return s;
        }

        fun totalUntil(xs: List<Int>, stop: Int): Int {
            Int s = 0;
            Int i = 0;
            while (i < xs.length) {
                if (xs[i] == stop) { break; }
                s += xs[i] - 1;
                i += 1;
            }
            return s + i;
        }

        fun pull(xs: List<Int>, count: Int) {
            Int i = 0;
            while (i < count) {
                xs[i] = xs[i + 1] * 2;
                i += 1;
            }
        }

        """;

    /// <summary>
    /// Int element arithmetic and sums: the guard bounds the elements by their min and max and runs the copy without
    /// overflow checks only when no turn can overflow. A list written while another is read must be another list.
    /// </summary>
    [Fact]
    public void IntElementLoopsGiveTheVirtualMachinesResultsAndFailures() => AssertTiersAgree(IntKernels + """
        List<Int> xs = [5, -3, 7, 0, 12, -40, 9];
        List<Int> ys = [0, 0, 0, 0, 0, 0, 0];
        scale(ys, xs, 3);
        print(ys);
        print(total(xs));
        print(totalUntil(xs, 12));
        scale(xs, xs, -2);
        print(xs);
        pull(xs, 6);
        print(xs);

        List<Int> big = [1, 2, 4611686018427387904, 3];
        List<Int> out = [0, 0, 0, 0];
        try { scale(out, big, 3); } catch (e: Error) { print(e.code); }
        print(out);
        try { scale(big, big, 2); } catch (e: Error) { print(e.code); }
        print(big);
        List<Int> high = [9223372036854775000, 500, 300, 1];
        try { print(total(high)); } catch (e: Error) { print(e.code); }
        List<Int> low = [-9223372036854775000, -500, -300];
        try { print(total(low)); } catch (e: Error) { print(e.code); }
        print(totalUntil(high, 300));
        List<Int> empty = [];
        print(total(empty));
        """);

    /// <summary>
    /// A for loop's Int sum is bounded like a counted loop's; a Float sum() adds in eight lanes, in the order the
    /// language fixes, on every tier: the lanes computed by hand give the same Float, bit for bit.
    /// </summary>
    [Fact]
    public void ForLoopSumsAndFloatLaneSumsGiveTheVirtualMachinesResults() => AssertTiersAgree("""
        fun total(xs: List<Int>): Int {
            Int s = 0;
            for (x in xs) { s += x; }
            return s;
        }

        fun lanes(xs: List<Float>): Float {
            List<Float> lane = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0];
            Int i = 0;
            while (i < xs.length) { lane[i % 8] = lane[i % 8] + xs[i]; i += 1; }
            return ((lane[0] + lane[4]) + (lane[2] + lane[6])) + ((lane[1] + lane[5]) + (lane[3] + lane[7]));
        }

        print(total([1, 2, 3, -10]));
        List<Int> none = [];
        print(total(none));
        try { print(total([9223372036854775000, 900])); } catch (e: Error) { print(e.code); }
        try { print(total([-9223372036854775000, -900])); } catch (e: Error) { print(e.code); }

        List<Float> fs = [];
        Int n = 0;
        while (n < 21) {
            print(fs.sum() == lanes(fs));
            if (n % 3 == 0) { fs.add(10000000000000000.0); } else if (n % 3 == 1) { fs.add(1.0); } else { fs.add(-10000000000000000.0 + 0.5); }
            n += 1;
        }
        print(fs.sum());
        print(fs.map((v) -> v * 0.5).sum());
        print(fs.filter((v) -> v > 0.0).sum());
        List<Float> negativeZero = [-0.0];
        print(negativeZero.sum());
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
