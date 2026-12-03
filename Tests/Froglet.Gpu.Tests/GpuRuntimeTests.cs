using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>Le choix du palier, le mode required, les erreurs des noyaux, GpuArray, la mémoire comptée.</summary>
[Collection("gpu")]
public sealed class GpuRuntimeTests(ITestOutputHelper log)
{
    private const string Oob = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun shift(xs: List<Float32>) {
            for (i in 0..xs.length) {
                xs[i + 1] = xs[i];
            }
        }

        List<Float32> xs = [];
        for (i in 0..300) {
            xs.add(1.0);
        }
        shift(xs);
        print("fin");
        """;

    private const string DivZero = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun div(xs: List<Int>, d: Int) {
            for (i in 0..xs.length) {
                xs[i] = xs[i] / d;
            }
        }

        List<Int> xs = [1, 2, 3, 4];
        div(xs, 0);
        print("fin");
        """;

    [Theory]
    [InlineData(GpuMode.Cpu)]
    [InlineData(GpuMode.Gpu)]
    public void IndexOutOfRangeFailsLikeTheVm(GpuMode mode)
    {
        GpuTestHost.RunResult vm = GpuTestHost.Run(Oob, GpuMode.Vm);
        Assert.NotNull(vm.Error);
        GpuTestHost.RunResult run = GpuTestHost.Run(Oob, mode);
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2031", run.Error);
        Assert.DoesNotContain("fin", run.Output);
    }

    [Theory]
    [InlineData(GpuMode.Cpu)]
    [InlineData(GpuMode.Gpu)]
    public void IntegerDivisionByZeroFails(GpuMode mode)
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(DivZero, mode);
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2002", run.Error);
    }

    [Fact]
    public void AutoKeepsSmallInputsOnTheCpu()
    {
        string source = GpuParityTests.Saxpy.Replace("@gpu(minItems: 0)", "@gpu", StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Auto);
        Assert.Null(run.Error);
        Assert.Equal(GpuTier.Cpu, run.Tier); // 5 000 éléments < 65 536
    }

    [Fact]
    public void RequiredFailsWithoutGpu()
    {
        // Aucun GPU accepté : le logiciel est refusé, et la VM de test n'a que lavapipe.
        FrogGpuOptions options = new() { AllowSoftwareGpu = false };
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Required, options: options);
        if (run.Tier == GpuTier.Gpu)
            return; // un vrai GPU est là (Windows, macOS) : rien à vérifier ici
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2030", run.Error);
        // En mode gpu (et non required), le même programme passe sur le CPU.
        GpuTestHost.RunResult fallback = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Gpu,
            options: new FrogGpuOptions { AllowSoftwareGpu = false });
        Assert.Null(fallback.Error);
        Assert.Equal(GpuTier.Cpu, fallback.Tier);
    }

    private const string Particles = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun step(pos: GpuArray, vel: GpuArray, dt: Float32) {
            for (i in 0..pos.length) {
                var v = vel[i] - 9.81 * dt;
                var p = pos[i] + v * dt;
                if (p < 0.0) {
                    p = -p;
                    v = -v * 0.9;
                }
                pos[i] = p;
                vel[i] = v;
            }
        }

        List<Float32> p0 = [];
        List<Float32> v0 = [];
        for (i in 0..2048) {
            p0.add(Float(i % 100) / 10.0);
            v0.add(0.0);
        }
        var pos = GpuArray(p0);
        var vel = GpuArray(v0);
        for (t in 0..50) {
            step(pos, vel, 0.01);
        }
        print(pos.get(0), pos.get(1), pos.get(57), vel.get(2047), pos.length);
        var back = pos.toList();
        print(back[57]);
        """;

    [Fact]
    public void GpuArrayStaysOnTheGpuAndMatchesTheCpu()
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(Particles, GpuMode.Cpu);
        Assert.True(cpu.Error is null, cpu.Error);
        long allocated = 0, released = 0;
        FrogGpuOptions options = new()
        {
            AllowSoftwareGpu = true,
            OnGpuMemory = delta =>
            {
                if (delta > 0) Interlocked.Add(ref allocated, delta);
                else Interlocked.Add(ref released, -delta);
            }
        };
        GpuTestHost.RunResult gpu = GpuTestHost.Run(Particles, GpuMode.Gpu, options: options);
        Assert.True(gpu.Error is null, gpu.Error);
        if (gpu.Tier != GpuTier.Gpu)
        {
            Assert.False(GpuTestHost.RequireGpu, "pas de GPU alors que FROG_GPU_REQUIRE=1");
            return;
        }
        log.WriteLine($"CPU {cpu.Output.Trim()} | GPU {gpu.Output.Trim()} | mémoire {allocated} / {released}");
        GpuTestHost.AssertClose(cpu.Output, gpu.Output, 1e-3);
        Assert.True(allocated >= 2 * 2048 * 4, "les deux GpuArray sont comptés"); // rappel on_memory de frog-gpu
        Assert.Equal(allocated, released); // tout est rendu à la fermeture du contexte
    }

    [Fact]
    public void VmModeRunsTheOriginalBody()
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Vm);
        Assert.Null(run.Error);
        Assert.Equal(GpuTier.Vm, run.Tier);
    }

    [Fact]
    public void LongRunsAreChunkedAndReported()
    {
        List<(string Name, GpuTier Tier, long Items)> runs = [];
        FrogGpuOptions options = new()
        {
            AllowSoftwareGpu = true,
            OnRun = (name, tier, items, _) => runs.Add((name, tier, items))
        };
        string source = GpuParityTests.Saxpy.Replace("0..5000", "0..300000", StringComparison.Ordinal)
            .Replace("ys[4999]", "ys[299999]", StringComparison.Ordinal);
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        GpuTestHost.RunResult gpu = GpuTestHost.Run(source, GpuMode.Gpu, options: options);
        Assert.True(gpu.Error is null, gpu.Error);
        GpuTestHost.AssertClose(cpu.Output, gpu.Output, 1e-4);
        Assert.Contains(runs, r => r is { Name: "saxpy", Items: 300000 });
    }
}
