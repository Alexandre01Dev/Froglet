using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Gpu.Kernel;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;
using Froglet.StandardLibrary;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The `gpu` module's contract as the compiler and the language tools see it (arity, real-time safety, allocation,
/// documentation), and the GpuArray copies kept in step across tiers.
/// </summary>
[Collection("gpu")]
public sealed class GpuContractTests
{
    private static FletHost Host()
    {
        FletHostBuilder builder = new FletHostBuilder().AddModule(new StandardFletModule(new StringWriter()), true);
        FrogGpu.Register(builder, new FrogGpuOptions()).Dispose();
        return builder.Build();
    }

    public static TheoryData<string, int, int, bool, bool, string> Functions => new()
    {
        { "frogGpuRun", 2, int.MaxValue, false, true,
            "Entry point of a rewritten @gpu function: runs the kernel on the GPU or the CPU cores. False: the VM runs " +
            "the original body (FROG_GPU_MODE=vm)." },
        { "sqrt", 1, 1, true, false, "sqrt(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "sin", 1, 1, true, false, "sin(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "cos", 1, 1, true, false, "cos(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "tan", 1, 1, true, false, "tan(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "exp", 1, 1, true, false, "exp(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "log", 1, 1, true, false, "log(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "floor", 1, 1, true, false, "floor(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "ceil", 1, 1, true, false, "ceil(x), as a Float; in a @gpu kernel, in 32 bits." },
        { "abs", 1, 1, true, false, "Absolute value." },
        { "pow", 2, 2, true, false, "x to the power of y, as a Float." },
        { "gpuAvailable", 0, 0, false, false, "True if a GPU is usable by @gpu." },
        { "gpuDevice", 0, 0, false, true, "The GPU used by @gpu, or why there is none." },
        { "gpuLastTier", 0, 0, false, true, "Where the last @gpu call ran: vm, cpu or gpu." },
    };

    [Theory]
    [MemberData(nameof(Functions))]
    public void FunctionContract(string name, int min, int max, bool realTimeSafe, bool mayAllocate, string summary)
    {
        NativeFunctionDescriptor f = Host().GetFunctionsForModule("gpu").Single(d => d.Name == name && !d.IsConstructor);
        Assert.Equal((min, max, realTimeSafe, mayAllocate, summary),
            (f.MinimumArguments, f.MaximumArguments, f.RealTimeSafe, f.MayAllocate, f.Summary));
    }

    [Fact]
    public void ModuleAndTypeContract()
    {
        FletHost host = Host();
        Assert.True(host.TryGetModuleInfo("gpu", out FletModuleInfo? info));
        Assert.Equal(new Version(0, 1), info!.Version);
        NativeTypeDescriptor type = host.GetTypesForModule("gpu").Single(t => t.Name == "GpuArray");
        Assert.Equal("Float32 values that stay in GPU memory from one @gpu call to the next.", type.Summary);
        Assert.Equal(14, host.GetFunctionsForModule("gpu").Count(d => !d.IsConstructor));
    }

    // ---- GpuArray copies across tiers ----------------------------------------------------------------------------------

    private const string Header = """
        use frog.gpu;

        @gpu(minItems: 0, mode: "gpu")
        fun twice(g: GpuArray) {
            for (i in 0..g.length) {
                g[i] = g[i] * 2.0;
            }
        }

        @gpu(minItems: 0, mode: "cpu")
        fun plusOneOnCpu(g: GpuArray) {
            for (i in 0..g.length) {
                g[i] = g[i] + 1.0;
            }
        }

        @gpu(minItems: 0, mode: "cpu")
        fun copyOnCpu(g: GpuArray, out: List<Float32>) {
            for (i in 0..g.length) {
                out[i] = g[i];
            }
        }

        @gpu(minItems: 0, mode: "gpu")
        fun copyOnGpu(g: GpuArray, out: List<Float32>) {
            for (i in 0..g.length) {
                out[i] = g[i];
            }
        }

        @gpu(minItems: 0, mode: "gpu")
        fun markFirst(g: GpuArray, out: List<Float32>) {
            for (i in 0..Int(g[0])) {
                out[i] = 1.0;
            }
        }

        List<Float32> three = [1.0, 2.0, 3.0];
        var g = GpuArray(three);
        List<Float32> out = [0.0, 0.0, 0.0, 0.0];

        """;

    [Theory]
    [InlineData("twice(g);\ncopyOnCpu(g, out);", "2 4 6 0")] // the CPU tier reads what the GPU wrote
    [InlineData("twice(g);\nplusOneOnCpu(g);\ncopyOnGpu(g, out);", "3 5 7 0")] // and the GPU what the CPU wrote
    [InlineData("twice(g);\nmarkFirst(g, out);", "1 1 0 0")] // a range read from the array: the GPU's value, 2
    public void CopiesFollowTheLastWriter(string calls, string expected)
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(Header + calls + "\nprint(out);\n", null);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal(GpuTestHost.Numbers(expected), GpuTestHost.Numbers(run.Output));
    }

    [Fact]
    public void AReleasedArrayIsNoLongerOnTheGpu()
    {
        using GpuRuntime runtime = new(new FrogGpuOptions { AllowSoftwareGpu = true });
        if (!runtime.GpuAvailable)
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
            return;
        }
        CompiledKernel kernel = runtime.Kernel(
            "fun k(g: GpuArray, xs: List<Float32>) { for (i in 0..xs.length) { xs[i] = g[i]; } }", 64);
        GpuArray array = new([1f, 2f]);
        KernelFrame frame = new(2);
        frame.Lists[0] = array.Cpu;
        frame.Lists[1] = new float[2];
        array.EnsureGpu(runtime);
        array.Release();
        array.Release(); // twice: nothing
        Assert.Equal(GpuTier.Cpu, runtime.Run(kernel, frame, [array, null], GpuMode.Auto, 1000));
        Assert.Equal([1f, 2f], (float[])frame.Lists[1]!);
    }

    // ---- Constructs the parser accepts but a kernel does not ------------------------------------------------------------

    public static TheoryData<string, string, string> Constructs => new()
    {
        { "var a = 1 ?? 2;", "FLET1930", "The operator '??' does not exist in a kernel." },
        { "var a = i is Int;", "FLET1930", "The construct 'IsExpression' does not exist in a GPU kernel." },
        { "var a = i as Float;", "FLET1930", "The construct 'CastExpression' does not exist in a GPU kernel." },
        { "var a = 32px;", "FLET1930", "The literal '32px' does not exist in a kernel." },
        { "var a = 1;\n        a ??= 2;", "FLET1930", "The assignment '??=' does not exist in a kernel." },
    };

    [Theory]
    [MemberData(nameof(Constructs))]
    public void ConstructIsRefused(string statement, string code, string message)
    {
        FletCompilationResult result = GpuTestHost.Compile(
            $"use frog.gpu;\n\n@gpu\nfun k(xs: List<Float32>) {{\n    for (i in 0..xs.length) {{\n        {statement}\n    }}\n}}\n",
            out GpuRuntime runtime);
        runtime.Dispose();
        List<Diagnostic> mine = result.Diagnostics.Where(d => d.Code.StartsWith("FLET19", StringComparison.Ordinal)).ToList();
        Assert.True(mine.Any(d => d.Code == code && d.Message == message),
            $"{statement}: expected {code} {message}\ngot:\n" + string.Join("\n", result.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
    }
}
