using System.Diagnostics;
using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The example Examples/Froglet/gpu/blur.flet on every tier: same numbers, and the times (shown with
/// `dotnet test --logger "console;verbosity=detailed"`).
/// </summary>
[Collection("gpu")]
public sealed class GpuExampleTests(ITestOutputHelper log)
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", "blur.flet"));

    [Fact]
    public void BlurExampleAgreesOnEveryTierAndReportsTimes()
    {
        string source = Source;
        TimeSpan kernel = TimeSpan.Zero;
        (GpuTestHost.RunResult Result, TimeSpan Time) Timed(GpuMode mode, bool il)
        {
            kernel = TimeSpan.Zero;
            FrogGpuOptions options = new() { AllowSoftwareGpu = true, OnRun = (_, _, _, t) => kernel = t };
            Stopwatch watch = Stopwatch.StartNew();
            GpuTestHost.RunResult r = GpuTestHost.Run(source, mode, il, options);
            watch.Stop();
            Assert.True(r.Error is null, $"{mode}/{(il ? "IL" : "VM")}: {r.Error}");
            return (r, watch.Elapsed);
        }

        var vm = Timed(GpuMode.Vm, il: false);
        var ilSeq = Timed(GpuMode.Vm, il: true);
        var cpu = Timed(GpuMode.Cpu, il: true);
        TimeSpan cpuKernel = kernel;
        var cpu2 = Timed(GpuMode.Cpu, il: true); // second call: JIT and thread pool warm
        TimeSpan cpuKernel2 = kernel;
        var gpu = Timed(GpuMode.Gpu, il: true);
        TimeSpan gpuKernel = kernel;
        string Line(string name, (GpuTestHost.RunResult Result, TimeSpan Time) r, TimeSpan? k = null) =>
            $"{name,-28} {r.Time.TotalMilliseconds,9:F0} ms   tier {r.Result.Tier}" +
            (k is { } kk ? $"   (kernel only: {kk.TotalMilliseconds:F1} ms)" : "");
        log.WriteLine("blur.flet, 512 × 512, radius 2 (whole program, compilation included)");
        log.WriteLine(Line("VM, sequential body", vm));
        log.WriteLine(Line("typed IL, sequential body", ilSeq));
        log.WriteLine(Line("parallel CPU fallback", cpu, cpuKernel));
        log.WriteLine(Line("parallel CPU fallback, 2nd run", cpu2, cpuKernel2));
        log.WriteLine(Line("GPU (frog-gpu)", gpu, gpuKernel));
        log.WriteLine($"cores: {Environment.ProcessorCount}");
        GpuTestHost.AssertClose(vm.Result.Output, cpu.Result.Output, 1e-3);
        GpuTestHost.AssertClose(cpu.Result.Output, gpu.Result.Output, 1e-3);
        if (GpuTestHost.RequireGpu)
            Assert.Equal(GpuTier.Gpu, gpu.Result.Tier);
    }
}
