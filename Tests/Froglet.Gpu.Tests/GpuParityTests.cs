using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The same program on three tiers: the VM runs the original body (the sequential reference), the CPU fallback runs
/// in parallel, the GPU (lavapipe on the VM). The outputs are compared number by number, with a tolerance for
/// floating point (the GPU and the CPU compute in 32 bits, the VM in 64).
/// </summary>
[Collection("gpu")]
public sealed class GpuParityTests(ITestOutputHelper log)
{
    internal const string Saxpy = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun saxpy(a: Float32, xs: List<Float32>, ys: List<Float32>) {
            for (i in 0..xs.length) {
                ys[i] = a * xs[i] + ys[i];
            }
        }

        List<Float32> xs = [];
        List<Float32> ys = [];
        for (i in 0..5000) {
            xs.add(Float(i) * 0.25);
            ys.add(Float(i % 7));
        }
        saxpy(2.0, xs, ys);
        print(ys[0], ys[1], ys[2], ys[777], ys[4999]);
        """;

    internal const string Blur = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun blur(src: List<Float32>, dst: List<Float32>, w: Int, h: Int) {
            for (p in 0..w * h) {
                var x = p % w;
                var y = p / w;
                Float32 sum = 0.0;
                var count = 0;
                for (dy in -1..2) {
                    for (dx in -1..2) {
                        var sx = clamp(x + dx, 0, w - 1);
                        var sy = clamp(y + dy, 0, h - 1);
                        sum += src[sy * w + sx];
                        count += 1;
                    }
                }
                dst[p] = sum / Float(count);
            }
        }

        var w = 97;
        var h = 61;
        List<Float32> src = [];
        List<Float32> dst = [];
        for (i in 0..w * h) {
            src.add(Float((i * 37) % 101) / 100.0);
            dst.add(0.0);
        }
        blur(src, dst, w, h);
        print(dst[0], dst[1], dst[w], dst[w * h / 2], dst[w * h - 1]);
        """;

    internal const string Integers = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun collatz(steps: List<Int>, offset: Int) {
            for (i in 0..steps.length) {
                var n = i + offset;
                var k = 0;
                while (n != 1) {
                    if (n % 2 == 0) {
                        n = n / 2;
                    } else {
                        n = 3 * n + 1;
                    }
                    k += 1;
                }
                steps[i] = k;
            }
        }

        List<Int> steps = [];
        for (i in 0..3000) {
            steps.add(0);
        }
        collatz(steps, 1);
        print(steps[0], steps[1], steps[26], steps[2999]);
        """;

    internal const string MathKernel = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun waves(out: List<Float32>, scale: Float32, flip: Bool) {
            var n = out.length;
            for (i in 0..n) {
                var t = Float(i) * scale;
                var v = sin(t) * cos(t * 0.5) + sqrt(t + 1.0) - exp(-t) + pow(t, 1.5) / 100.0 + abs(-t) * 0.001;
                if (flip && i % 3 == 0) {
                    v = -v;
                }
                out[i] = floor(v * 1000.0) / 1000.0 + Float(i % 5) + Float(Int(t + 0.5) % 3);
            }
        }

        List<Float32> out = [];
        for (i in 0..4096) {
            out.add(0.0);
        }
        waves(out, 0.01, true);
        print(out[0], out[1], out[3], out[100], out[4095]);
        """;

    /// <summary>
    /// Every operator, built-in, conversion and statement of the subset, on the four element types, with two sets of
    /// arguments. Integer division and remainder stay on non-negative operands, and float-to-integer conversions stay
    /// away from integers, so that the VM (64 bits) and the kernels (32-bit floats) agree exactly on them.
    /// </summary>
    internal const string Every = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun every(out: List<Float32>, ints: List<Int>, i32: List<Int32>, u32: List<UInt32>, f: Float32, n: Int, m: Int32, u: UInt32, flag: Bool) {
            var per = 32;
            var rows = i32.length;
            for (i in 0..rows) {
                if (i == 5) {
                    continue;
                }
                var x = Float(i) * 0.37 - 3.0;
                var a = i - 20;
                var b = i % 7 + 1;
                var o = i * per;
                out[o] = x + f;
                out[o + 1] = x - f;
                out[o + 2] = x * f;
                out[o + 3] = x / f;
                out[o + 4] = Float(abs(x)) % 1.5;
                out[o + 5] = -x;
                out[o + 6] = sqrt(Float(abs(x)));
                out[o + 7] = sin(x);
                out[o + 8] = cos(x);
                out[o + 9] = tan(x * 0.1);
                out[o + 10] = exp(x * 0.1);
                out[o + 11] = log(Float(abs(x)) + 1.0);
                out[o + 12] = pow(Float(abs(x)), 1.5);
                out[o + 13] = floor(x);
                out[o + 14] = ceil(x);
                out[o + 15] = Float(min(x, f));
                out[o + 16] = Float(max(x, f));
                out[o + 17] = Float(clamp(x, -1.0, 1.0));
                out[o + 18] = Float(abs(x));
                out[o + 19] = Float(a) / 3.0;
                out[o + 20] = Float(b) + floor(a) + ceil(b);
                Float32 c = Float(abs(x));
                c += 1.0;
                c -= 0.5;
                c *= 2.0;
                c /= 4.0;
                c %= 3.0;
                out[o + 21] = c;
                out[o + 22] = x * 0.0000000001 * 10000000000.0;
                out[o + 23] = Float(m) + Float(u) + Float(n);
                out[o + 24] = Float(i32[i]) + Float(u32[i]) * 0.5;
                out[o + 25] = +x;
                out[o + 26] = Float(rows + out.length);
                if (x > 0.0 && flag) {
                    out[o + 27] = 1.0;
                } else if (x < -1.0 || !flag) {
                    out[o + 27] = 2.0;
                } else {
                    out[o + 27] = 3.0;
                }
                var bits = 0;
                if (a == b) { bits += 1; }
                if (a != b) { bits += 2; }
                if (a < b) { bits += 4; }
                if (a <= b) { bits += 8; }
                if (a > b) { bits += 16; }
                if (a >= b) { bits += 32; }
                if (x == f) { bits += 64; }
                if (x != f) { bits += 128; }
                if (x < f) { bits += 256; }
                if (x <= f) { bits += 512; }
                if (x > f) { bits += 1024; }
                if (x >= f) { bits += 2048; }
                if ((a > 0) == flag) { bits += 4096; }
                if ((a > 0) != flag) { bits += 8192; }
                ints[o] = bits;
                ints[o + 1] = a + n;
                ints[o + 2] = a - n;
                ints[o + 3] = a * n;
                ints[o + 4] = (i + 7) / b;
                ints[o + 5] = (i + 7) % b;
                ints[o + 6] = -a;
                ints[o + 7] = Int(abs(a));
                ints[o + 8] = Int(min(a, n)) * 100 + Int(max(a, n));
                ints[o + 9] = Int(clamp(a, -5, 5));
                ints[o + 10] = Int(x);
                var e = Int(abs(a));
                e += 3;
                e -= 1;
                e *= 2;
                e /= b;
                e %= 5;
                ints[o + 11] = e;
                var w = 0;
                var s = 0;
                while (w < 20) {
                    w += 1;
                    if (w % 3 == 0) {
                        continue;
                    }
                    if (w > b + 10) {
                        break;
                    }
                    s += w;
                }
                ints[o + 12] = s;
                var t = 0;
                for (j in 0..b) {
                    t += j;
                }
                for (j in 10..0 step -3) {
                    t += j * 100;
                }
                for (j in 0..20 step 5) {
                    if (j == 15) {
                        continue;
                    }
                    t += j * 10000;
                }
                ints[o + 13] = t;
                {
                    var z = 3;
                    ints[o + 14] = z + a;
                }
                UInt32 ui = i;
                var q = u + ui;
                UInt32 r = b;
                UInt32 lim = 50;
                ints[o + 15] = q / r;
                ints[o + 16] = q % r;
                ints[o + 17] = q * r - q;
                ints[o + 18] = -q;
                ints[o + 19] = Int(abs(q));
                ints[o + 20] = Int(min(q, r)) + Int(max(q, r)) * 100 + Int(clamp(q, r, lim)) * 10000;
                Int32 ii = i;
                Int32 p = m + ii;
                Int32 d = b;
                Int32 ai = a;
                ints[o + 21] = p / d + p % d * 100 + (p * d - p) * 10000;
                ints[o + 22] = -p + Int(abs(ai));
                ints[o + 23] = Int(x * 10.0 + 0.25);
                UInt32 back = Int(Float(abs(x)) * 10.0 + 0.25);
                ints[o + 24] = back;
                var flagged = flag && a > 0;
                if (!flagged) {
                    ints[o + 25] = 1;
                }
                ints[o + 26] = rows;
                i32[i] = p * 2;
                u32[i] = q + r;
            }
        }

        var rows = 40;
        List<Float32> out = [];
        List<Int> ints = [];
        List<Int32> i32 = [];
        List<UInt32> u32 = [];
        for (k in 0..rows * 32) {
            out.add(0.0);
            ints.add(0);
        }
        for (k in 0..rows) {
            i32.add(k * 3);
            u32.add(k * 5);
        }
        fun dump(out: List<Float32>, ints: List<Int>, i32: List<Int32>, u32: List<UInt32>) {
            // One value per line: a whole list would pass the display limit of one printed value.
            for (k in 0..out.length) {
                print(out[k], ints[k]);
            }
            for (k in 0..i32.length) {
                print(i32[k], u32[k]);
            }
        }

        every(out, ints, i32, u32, 1.25, 9, 11, 7, true);
        dump(out, ints, i32, u32);
        every(out, ints, i32, u32, -0.75, -4, 3, 2, false);
        dump(out, ints, i32, u32);
        """;

    public static TheoryData<string, string> Programs => new()
    {
        { "saxpy", Saxpy },
        { "blur", Blur },
        { "integers", Integers },
        { "math", MathKernel },
        { "every", Every }
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void CpuMatchesVm(string name, string source)
    {
        GpuTestHost.RunResult vm = GpuTestHost.Run(source, GpuMode.Vm);
        Assert.True(vm.Error is null, $"{name} VM: {vm.Error}");
        Assert.Equal(GpuTier.Vm, vm.Tier);
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(cpu.Error is null, $"{name} CPU: {cpu.Error}");
        Assert.Equal(GpuTier.Cpu, cpu.Tier);
        log.WriteLine($"{name}: VM {vm.Output.Trim()} | CPU {cpu.Output.Trim()}");
        GpuTestHost.AssertClose(vm.Output, cpu.Output, 1e-3);
    }

    /// <summary>Without `every`: typed IL refuses `-q` on a UInt32 (FLETIL1310), which the kernel allows.</summary>
    public static TheoryData<string, string> IlPrograms => new()
    {
        { "saxpy", Saxpy },
        { "blur", Blur },
        { "integers", Integers },
        { "math", MathKernel }
    };

    [Theory]
    [MemberData(nameof(IlPrograms))]
    public void CpuMatchesVmOnTypedIl(string name, string source)
    {
        GpuTestHost.RunResult vm = GpuTestHost.Run(source, GpuMode.Vm, il: true);
        Assert.True(vm.Error is null, $"{name} IL/VM: {vm.Error}");
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu, il: true);
        Assert.True(cpu.Error is null, $"{name} IL/CPU: {cpu.Error}");
        GpuTestHost.AssertClose(vm.Output, cpu.Output, 1e-3);
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void GpuMatchesCpu(string name, string source)
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(cpu.Error is null, $"{name} CPU: {cpu.Error}");
        GpuTestHost.RunResult gpu = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(gpu.Error is null, $"{name} GPU: {gpu.Error}");
        if (gpu.Tier != GpuTier.Gpu)
        {
            Assert.False(GpuTestHost.RequireGpu, $"{name}: no GPU although FROG_GPU_REQUIRE=1");
            log.WriteLine($"{name}: no GPU on this machine, comparison skipped");
            return;
        }
        log.WriteLine($"{name}: CPU {cpu.Output.Trim()} | GPU {gpu.Output.Trim()}");
        GpuTestHost.AssertClose(cpu.Output, gpu.Output, 1e-4);
    }
}
