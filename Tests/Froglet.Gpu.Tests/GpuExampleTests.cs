using System.Diagnostics;
using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The examples of Examples/Froglet/gpu on every tier. blur.flet: the same numbers, and the times (shown with
/// `dotnet test --logger "console;verbosity=detailed"`); the others: their exact transcript.
/// </summary>
[Collection("gpu")]
public sealed class GpuExampleTests(ITestOutputHelper log)
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", "blur.flet"));

    private static string Example(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", file));

    /// <summary>The other examples print exact values (binary fractions, integers): the same text on every tier.</summary>
    public static TheoryData<string, string> Transcripts => new()
    {
        { "saxpy.flet", """
            [2, 3, 4, 5, 7, 8, 9, 10]
            [5, 10, 2.5]
            [2, 1, -1]

            """ },
        { "integers.flet", """
            [0, 8, 16, 111, 118]
            [360]
            [5, -3, 1073741823] [5, 3, 1073741823]

            """ },
        { "gpu_array.flet", """
            4 5 -6
            [5, 8, 1, -6] [1, -2, -3, -4]
            10
            7 2

            """ },
    };

    [Theory]
    [MemberData(nameof(Transcripts))]
    public void ExamplePrintsItsTranscriptOnEveryTier(string file, string transcript)
    {
        string source = Example(file);
        foreach ((GpuMode mode, bool il) in new[] { (GpuMode.Vm, false), (GpuMode.Vm, true), (GpuMode.Cpu, false),
                     (GpuMode.Gpu, false) })
        {
            GpuTestHost.RunResult run = GpuTestHost.Run(source, mode, il);
            if (il && run.Error is { } e && e.Contains("GpuArray.toList", StringComparison.Ordinal))
            {
                // Typed IL calls a native method without the object runtime (IlDynamicOperations.InvokeNative), so a
                // method cannot return a new list there yet. Until Froglet passes it, the message says so exactly.
                Assert.Contains("FLET2001: GpuArray.toList: this backend does not expose its runtime.", e);
                continue;
            }
            Assert.True(run.Error is null, $"{file} {mode}{(il ? " IL" : "")}: {run.Error}");
            Assert.Equal(transcript.ReplaceLineEndings("\n"), run.Output.ReplaceLineEndings("\n"));
            if (mode == GpuMode.Gpu && GpuTestHost.RequireGpu && file != "integers.flet")
                Assert.Equal(GpuTier.Gpu, run.Tier);
        }
    }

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
