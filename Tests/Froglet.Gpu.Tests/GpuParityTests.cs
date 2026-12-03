using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>
/// Le même programme sur trois paliers : la VM exécute le corps d'origine (la référence séquentielle), le repli CPU
/// en parallèle, le GPU (lavapipe sur la VM). Les sorties sont comparées nombre à nombre, avec une tolérance pour la
/// virgule flottante (le GPU et le CPU calculent sur 32 bits, la VM sur 64).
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

    public static TheoryData<string, string> Programs => new()
    {
        { "saxpy", Saxpy },
        { "blur", Blur },
        { "integers", Integers },
        { "math", MathKernel }
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void CpuMatchesVm(string name, string source)
    {
        GpuTestHost.RunResult vm = GpuTestHost.Run(source, GpuMode.Vm);
        Assert.True(vm.Error is null, $"{name} VM : {vm.Error}");
        Assert.Equal(GpuTier.Vm, vm.Tier);
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(cpu.Error is null, $"{name} CPU : {cpu.Error}");
        Assert.Equal(GpuTier.Cpu, cpu.Tier);
        log.WriteLine($"{name} : VM {vm.Output.Trim()} | CPU {cpu.Output.Trim()}");
        GpuTestHost.AssertClose(vm.Output, cpu.Output, 1e-3);
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void CpuMatchesVmOnTypedIl(string name, string source)
    {
        GpuTestHost.RunResult vm = GpuTestHost.Run(source, GpuMode.Vm, il: true);
        Assert.True(vm.Error is null, $"{name} IL/VM : {vm.Error}");
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu, il: true);
        Assert.True(cpu.Error is null, $"{name} IL/CPU : {cpu.Error}");
        GpuTestHost.AssertClose(vm.Output, cpu.Output, 1e-3);
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void GpuMatchesCpu(string name, string source)
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(cpu.Error is null, $"{name} CPU : {cpu.Error}");
        GpuTestHost.RunResult gpu = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(gpu.Error is null, $"{name} GPU : {gpu.Error}");
        if (gpu.Tier != GpuTier.Gpu)
        {
            Assert.False(GpuTestHost.RequireGpu, $"{name} : pas de GPU alors que FROG_GPU_REQUIRE=1");
            log.WriteLine($"{name} : pas de GPU sur cette machine, comparaison sautée");
            return;
        }
        log.WriteLine($"{name} : CPU {cpu.Output.Trim()} | GPU {gpu.Output.Trim()}");
        GpuTestHost.AssertClose(cpu.Output, gpu.Output, 1e-4);
    }
}
