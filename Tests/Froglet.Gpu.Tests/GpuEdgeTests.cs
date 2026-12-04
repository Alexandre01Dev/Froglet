using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Gpu.Kernel;
using Froglet.Gpu.Runtime;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The edges the other tests leave open: exact boundaries, scopes that must close, the tier chosen from measured
/// times, buffers that must be freed after each call, integer overflow on the CPU tier, GLSL names.
/// </summary>
[Collection("gpu")]
public sealed class GpuEdgeTests
{
    private static bool NoGpu(GpuTestHost.RunResult run)
    {
        if (run.Tier == GpuTier.Gpu)
            return false;
        Assert.False(GpuTestHost.RequireGpu, $"no GPU although FROG_GPU_REQUIRE=1 ({run.Reason})");
        return true;
    }

    private static IReadOnlyList<Diagnostic> Diagnostics(string function, out bool success)
    {
        FletCompilationResult result = GpuTestHost.Compile("use frog.gpu;\n\n" + function, out GpuRuntime runtime);
        runtime.Dispose();
        success = result.IsSuccess;
        return result.Diagnostics;
    }

    private static string InLoop(string statements, string parameters = "xs: List<Float32>") =>
        $"@gpu\nfun k({parameters}) {{\n    for (i in 0..xs.length) {{\n        {statements}\n    }}\n}}\n";

    // ---- The translator: scopes, loop depth, exact diagnostics --------------------------------------------------------

    public static TheoryData<string, string> Accepted => new()
    {
        { "the loop index can be written", InLoop("i = i + 1;") },
        { "a block closes its scope", InLoop("{ var t = 1; }\n        var t = 2;") },
        { "an if closes its scope", InLoop("if (true) { var t = 1; }\n        var t = 2;") },
        { "a for closes its scope", InLoop("for (j in 0..2) { var t = j; }\n        var j = 5;\n        var t = 1;") },
        { "a while closes its scope", InLoop("while (false) { var t = 1; }\n        var t = 2;") },
        { "break in nested loops", InLoop("while (true) {\n            for (j in 0..2) {\n                break;\n            }\n            break;\n        }") },
        { "workgroup 1", "@gpu(workgroup: 1)\nfun k(xs: List<Float32>) {\n    for (i in 0..1) { }\n}\n" },
        { "workgroup 1024", "@gpu(workgroup: 1024)\nfun k(xs: List<Float32>) {\n    for (i in 0..1) { }\n}\n" },
        { "two prologue locals", "@gpu\nfun k(xs: List<Float32>) {\n    var a = 1;\n    var b = a + 1;\n    for (i in a..b) { }\n}\n" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void IsAccepted(string name, string function)
    {
        IReadOnlyList<Diagnostic> diagnostics = Diagnostics(function, out bool success);
        Assert.True(success, name + ":\n" + string.Join("\n", diagnostics.Select(d => $"{d.Code} {d.Position.Line}: {d.Message}")));
    }

    /// <summary>The whole list of diagnostics: nothing more than the one expected.</summary>
    public static TheoryData<string, string, string, int, string> Exactly => new()
    {
        { "a local of a closed block is gone", InLoop("{ var t = 1; }\n        xs[i] = t;"), "FLET1930", 7,
            "'t' is neither a parameter nor a local of the function: a kernel does not read globals." },
        { "break after a while", InLoop("while (false) { }\n        break;"), "FLET1920", 7,
            "`break` cannot stop the parallel loop: its iterations run at the same time." },
        { "break after a for", InLoop("for (j in 0..1) { }\n        break;"), "FLET1920", 7,
            "`break` cannot stop the parallel loop: its iterations run at the same time." },
        { "a statement after the loop, once", "@gpu\nfun k(xs: List<Float32>) {\n    for (i in 0..1) { }\n    xs[0] = 1.0;\n}\n",
            "FLET1920", 6, "Nothing follows the parallel loop of a @gpu function: every iteration is independent, and " +
            "the end of the computation is not ordered." },
        { "length of a number", InLoop("var a = n.length;", "xs: List<Float32>, n: Int"), "FLET1930", 6,
            "In a kernel, only a list received as a parameter can be indexed, directly." },
        { "count of a number", InLoop("var a = n.count;", "xs: List<Float32>, n: Int"), "FLET1930", 6,
            "In a kernel, only a list received as a parameter can be indexed, directly." },
        { "a scalar type with arguments", InLoop("Int<Float> a = 1;"), "FLET1924", 6,
            "A local of type 'Int<Float>' does not exist in a kernel: only numbers and Bool." },
        { "named argument after a positional one", InLoop("var a = pow(2.0, y: 3.0);"), "FLET1930", 6,
            "The built-in functions of a kernel take positional arguments." },
        { "a Bool second argument", InLoop("var a = pow(2.0, true);"), "FLET1930", 6, "`pow` takes numbers." },
        { "a call through an index", InLoop("var a = xs[0](1);"), "FLET1925", 6,
            "A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, abs, floor, ceil, " +
            "min, max, clamp) and the conversions; `this call` is neither." },
        { "gpu-qualified call", InLoop("var a = gpu.sqrt(1.0);"), "FLET1925", 6,
            "A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, abs, floor, ceil, " +
            "min, max, clamp) and the conversions; `sqrt` is neither." },
        { "await, an expression statement", InLoop("await(1);"), "FLET1927", 6,
            "The statement 'Expression' does not exist in a GPU kernel." },
        { "defer", InLoop("defer helper();"), "FLET1927", 6, "The statement 'defer' does not exist in a GPU kernel." },
        { "emit", InLoop("emit happened(1);"), "FLET1927", 6, "The statement 'emit' does not exist in a GPU kernel." },
        { "ref local", InLoop("ref var a = xs[0];"), "FLET1927", 6,
            "A `ref` or `static` declaration does not exist in a kernel." },
        { "async", "@gpu\nasync fun k(xs: List<Float32>) {\n    for (i in 0..1) { }\n}\n", "FLET1927", 4,
            "A @gpu function cannot be async." },
    };

    [Theory]
    [MemberData(nameof(Exactly))]
    public void IsRefusedWithThisDiagnosticOnly(string name, string function, string code, int line, string message)
    {
        List<Diagnostic> mine = Diagnostics(function, out bool success)
            .Where(d => d.Code.StartsWith("FLET19", StringComparison.Ordinal)).ToList();
        Assert.False(success, name);
        string all = string.Join("\n", mine.Select(d => $"{d.Code} {d.Position.Line}: {d.Message}"));
        Assert.True(mine.Count == 1, $"{name}: one @gpu diagnostic expected:\n{all}");
        Assert.Equal((code, line, message), (mine[0].Code, mine[0].Position.Line, mine[0].Message));
    }

    [Theory]
    [InlineData("fun k(xs: List<Float32>) { for (i in 0..1) { } } )")]
    [InlineData("var x = 1;")]
    [InlineData("")]
    public void ReparsingABadSourceFails(string source) =>
        Assert.Equal("frog.gpu: the kernel source cannot be re-parsed.",
            Assert.Throws<InvalidOperationException>(() => KernelTranslator.Parse(source)).Message);

    [Fact]
    public void ReparsingARefusedKernelSaysWhy() =>
        Assert.Equal("frog.gpu: FLET1923 A string does not exist on the GPU.",
            Assert.Throws<InvalidOperationException>(() =>
                KernelTranslator.Parse("fun k(xs: List<Float32>) { for (i in 0..1) { var s = \"a\"; } }")).Message);

    // ---- GLSL: names and the remaining expressions ------------------------------------------------------------------

    public static TheoryData<string, string> Glsl => new()
    {
        { "var déjà = 1;", "int v1_dj = 1;" },
        { "var a__b = 1;", "int v1_ab = 1;" },
        { "var t = xs.count;", "int v1_t = int(fg_len0);" },
        { "var t = min(i, 2);", "int v1_t = min(v0_i, 2);" },
        { "var t = max(i, 2);", "int v1_t = max(v0_i, 2);" },
        { "var t = clamp(i, 0, 2);", "int v1_t = clamp(v0_i, 0, 2);" },
        { "var t = min(1.5, i);", "float v1_t = min(1.5, float(v0_i));" },
        { "UInt32 a = 2; var t = -a;", "int v2_t = (-int(v1_a));" },
        { "var t = floor(1.5);", "float v1_t = floor(1.5);" },
        { "var t = sqrt(i);", "float v1_t = sqrt(float(v0_i));" },
    };

    [Theory]
    [MemberData(nameof(Glsl))]
    public void GlslText(string statement, string expected) =>
        Assert.Contains("\n  " + expected, GlslEmitter.Emit(KernelTranslator.Parse(
            $"fun k(xs: List<Float32>) {{ for (i in 0..1) {{ {statement} }} }}"), 64));

    [Fact]
    public void NonAsciiLocalsRunOnTheGpu()
    {
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun scale(xs: List<Float32>) {
                for (i in 0..xs.length) {
                    var facteur_déjà = 2.0;
                    xs[i] = xs[i] * facteur_déjà;
                }
            }

            List<Float32> xs = [1.0, 2.0];
            scale(xs);
            print(xs);
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Required);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal([2.0, 4.0], GpuTestHost.Numbers(run.Output));
    }

    // ---- Integer overflow and narrowing on the CPU tier ----------------------------------------------------------------

    [Theory]
    [InlineData("[-9223372036854775807 - 1]", "xs[i] = -xs[i];")]
    [InlineData("[9223372036854775807]", "xs[i] = xs[i] + 1;")]
    [InlineData("[-9223372036854775807 - 1]", "xs[i] = xs[i] - 1;")]
    [InlineData("[3000000000]", "Int32 h = xs[i];\n        xs[i] = h;")]
    [InlineData("[-1]", "UInt32 h = xs[i];\n        xs[i] = h;")]
    public void OverflowFailsOnTheCpu(string values, string body)
    {
        string source = $$"""
            use frog.gpu;

            @gpu(minItems: 0)
            fun k(xs: List<Int>) {
                for (i in 0..xs.length) {
                    {{body}}
                }
            }

            List<Int> xs = {{values}};
            k(xs);
            print("done");
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(run.Error is not null, $"{body}: no error");
        Assert.Contains("FLET2003", run.Error);
        Assert.DoesNotContain("done", run.Output);
    }

    [Fact]
    public void ContinueAfterAnInnerLoopFinishesTheIteration()
    {
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun k(xs: List<Int>) {
                for (i in 0..xs.length) {
                    var s = 0;
                    for (j in 0..3) {
                        s += j;
                    }
                    while (s > 100) {
                        s -= 1;
                    }
                    if (i % 2 == 0) {
                        continue;
                    }
                    xs[i] = s;
                }
            }

            List<Int> xs = [9, 9, 9, 9];
            k(xs);
            print(xs);
            """;
        foreach (GpuMode mode in new[] { GpuMode.Cpu, GpuMode.Gpu })
        {
            GpuTestHost.RunResult run = GpuTestHost.Run(source, mode);
            Assert.True(run.Error is null, run.Error);
            Assert.Equal([9.0, 3.0, 9.0, 3.0], GpuTestHost.Numbers(run.Output));
        }
    }

    // ---- What a kernel reads before its loop; 32-bit constants ---------------------------------------------------------

    [Fact]
    public void RangeStartReadingAnElementIsSeen()
    {
        using GpuRuntime runtime = new();
        Assert.True(runtime.Kernel("fun k(xs: List<Float32>) { for (i in Int(xs[0])..xs.length) { } }", 64)
            .PrologueReadsElements);
        Assert.True(runtime.Kernel("fun k(xs: List<Float32>) { for (i in 0..xs.length) { var t = !(i == 5000000000); } }", 64)
            .GpuCompatible == false);
        Assert.True(runtime.Kernel("fun k(xs: List<Int>) { for (i in 0..xs.length) { UInt32 a = 0; } }", 64).GpuCompatible);
    }

    // ---- Exact 32-bit boundaries are accepted on the GPU -----------------------------------------------------------------

    /// <summary>Starts, parameters and results exactly at the 32-bit limits: the GPU takes them.</summary>
    public static TheoryData<string, string, string, string, string> Inside => new()
    {
        { "[1, 2, 3, 4]", "-2147483648", "4", "1", "2 3 4 5" },
        { "[1, 2, 3, 4]", "2147483647", "1", "1", "2 2 3 4" },
        { "[0, -1, -2, -3]", "0", "4", "2147483647", "2147483647 2147483646 2147483645 2147483644" },
        { "[0, 1, 2, 3]", "0", "4", "-2147483648", "-2147483648 -2147483647 -2147483646 -2147483645" },
    };

    [Theory]
    [MemberData(nameof(Inside))]
    public void BoundariesStayOnTheGpu(string values, string start, string count, string n, string expected)
    {
        string source = $$"""
            use frog.gpu;

            @gpu(minItems: 0)
            fun bump(xs: List<Int>, n: Int, s: Int, c: Int) {
                for (i in s..s + c) {
                    xs[i - s] = xs[i - s] + n;
                }
            }

            List<Int> xs = {{values}};
            bump(xs, {{n}}, {{start}}, {{count}});
            print(xs);
            """;
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.True(cpu.Error is null, cpu.Error);
        Assert.Equal(GpuTestHost.Numbers(expected), GpuTestHost.Numbers(cpu.Output));
        GpuTestHost.RunResult gpu = GpuTestHost.Run(source, GpuMode.Required);
        Assert.True(gpu.Error is null, gpu.Error);
        Assert.Null(gpu.Reason);
        Assert.Equal(GpuTestHost.Numbers(expected), GpuTestHost.Numbers(gpu.Output));
    }

    [Fact]
    public void ListValuesAtTheEdgesOf32BitsStayOnTheGpu()
    {
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun copy(xs: List<Int>, ys: List<Int>) {
                for (i in 0..xs.length) {
                    ys[i] = xs[i];
                }
            }

            List<Int> xs = [-2147483648, 2147483647];
            List<Int> ys = [0, 0];
            copy(xs, ys);
            print(ys);
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Required);
        Assert.True(run.Error is null, run.Error);
        Assert.Null(run.Reason);
        Assert.Equal([-2147483648.0, 2147483647.0], GpuTestHost.Numbers(run.Output));
    }

    // ---- The tier chosen from measured times -------------------------------------------------------------------------------

    private const string AddOne = "fun k(xs: List<Float32>) { for (i in 0..xs.length) { xs[i] = xs[i] + 1.0; } }";

    private static (GpuRuntime Runtime, CompiledKernel Kernel, KernelFrame Frame) Setup(int length = 100,
        List<TimeSpan>? times = null)
    {
        GpuRuntime runtime = new(new FrogGpuOptions
        {
            AllowSoftwareGpu = true,
            OnRun = (_, _, _, t) => times?.Add(t)
        });
        CompiledKernel kernel = runtime.Kernel(AddOne, 64);
        KernelFrame frame = new(1);
        frame.Lists[0] = new float[length];
        return (runtime, kernel, frame);
    }

    [Theory]
    [InlineData(1.0, 100.0, GpuMode.Auto, GpuTier.Cpu, "the CPU was faster (1.0 ns versus 100.0 ns per element)")]
    [InlineData(100.0, 1.0, GpuMode.Auto, GpuTier.Gpu, null)]
    [InlineData(50.0, 50.0, GpuMode.Auto, GpuTier.Gpu, null)]
    [InlineData(1.0, 100.0, GpuMode.Gpu, GpuTier.Gpu, null)]
    [InlineData(double.NaN, 100.0, GpuMode.Auto, GpuTier.Cpu, "measuring the CPU, for comparison")]
    [InlineData(1.0, double.NaN, GpuMode.Auto, GpuTier.Gpu, null)]
    [InlineData(double.NaN, double.NaN, GpuMode.Auto, GpuTier.Gpu, null)]
    public void TierFollowsTheMeasures(double cpu, double gpu, GpuMode mode, GpuTier expected, string? reason)
    {
        (GpuRuntime runtime, CompiledKernel kernel, KernelFrame frame) = Setup();
        using (runtime)
        {
            if (!runtime.GpuAvailable)
            {
                Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
                return;
            }
            kernel.CpuNsPerItem = cpu;
            kernel.GpuNsPerItem = gpu;
            Assert.Equal(expected, runtime.Run(kernel, frame, [null], mode, 0));
            Assert.Equal(reason, runtime.LastCpuReason);
            Assert.Equal(1f, ((float[])frame.Lists[0]!)[99]);
        }
    }

    [Theory]
    [InlineData(GpuTier.Cpu)]
    [InlineData(GpuTier.Gpu)]
    public void MeasuresAreAveraged(GpuTier tier)
    {
        List<TimeSpan> times = [];
        (GpuRuntime runtime, CompiledKernel kernel, KernelFrame frame) = Setup(100, times);
        using (runtime)
        {
            if (tier == GpuTier.Gpu && !runtime.GpuAvailable)
            {
                Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
                return;
            }
            GpuMode mode = tier == GpuTier.Gpu ? GpuMode.Gpu : GpuMode.Cpu;
            Assert.Equal(tier, runtime.Run(kernel, frame, [null], mode, 0));
            double first = times[0].TotalNanoseconds / 100;
            Assert.Equal(first, tier == GpuTier.Gpu ? kernel.GpuNsPerItem : kernel.CpuNsPerItem);
            runtime.Run(kernel, frame, [null], mode, 0);
            double second = times[1].TotalNanoseconds / 100;
            Assert.Equal((first + second) / 2, tier == GpuTier.Gpu ? kernel.GpuNsPerItem : kernel.CpuNsPerItem);
            Assert.True(double.IsNaN(tier == GpuTier.Gpu ? kernel.CpuNsPerItem : kernel.GpuNsPerItem));
        }
    }

    [Fact]
    public void AnEmptyRangeMeasuresNothing()
    {
        (GpuRuntime runtime, CompiledKernel kernel, KernelFrame frame) = Setup(0);
        using (runtime)
        {
            runtime.Run(kernel, frame, [null], GpuMode.Cpu, 0);
            Assert.True(double.IsNaN(kernel.CpuNsPerItem));
            Assert.True(double.IsNaN(kernel.GpuNsPerItem));
        }
    }

    [Fact]
    public void AGpuArrayAlreadyOnTheGpuKeepsSmallCallsThere()
    {
        using GpuRuntime runtime = new(new FrogGpuOptions { AllowSoftwareGpu = true });
        if (!runtime.GpuAvailable)
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
            return;
        }
        CompiledKernel kernel = runtime.Kernel(
            "fun k(g: GpuArray, xs: List<Float32>) { for (i in 0..xs.length) { xs[i] = g[i] + 1.0; } }", 64);
        GpuArray array = new([1f, 2f]);
        KernelFrame frame = new(2);
        frame.Lists[0] = array.Cpu;
        frame.Lists[1] = new float[2];
        // Not on the GPU yet: 2 elements < minItems, the CPU.
        Assert.Equal(GpuTier.Cpu, runtime.Run(kernel, frame, [array, null], GpuMode.Auto, 1000));
        array.EnsureGpu(runtime);
        Assert.Equal(GpuTier.Gpu, runtime.Run(kernel, frame, [array, null], GpuMode.Auto, 1000));
        kernel.CpuNsPerItem = 1;
        kernel.GpuNsPerItem = 1000; // the CPU is faster, but the data is on the GPU
        Assert.Equal(GpuTier.Gpu, runtime.Run(kernel, frame, [array, null], GpuMode.Auto, 0));
        Assert.Equal([2f, 3f], (float[])frame.Lists[1]!);
    }

    // ---- GPU memory: what a call allocates is freed when it returns ----------------------------------------------------------

    [Fact]
    public void TemporaryBuffersAreFreedAfterEachCall()
    {
        long net = 0;
        List<long> atEachRun = [];
        FrogGpuOptions options = new()
        {
            AllowSoftwareGpu = true,
            OnGpuMemory = d => net += d,
            OnRun = (_, tier, _, _) =>
            {
                if (tier == GpuTier.Gpu)
                    atEachRun.Add(net);
            }
        };
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy.Replace("saxpy(2.0, xs, ys);",
            "saxpy(2.0, xs, ys);\nsaxpy(2.0, xs, ys);", StringComparison.Ordinal), GpuMode.Gpu, options: options);
        Assert.True(run.Error is null, run.Error);
        if (NoGpu(run))
            return;
        // The staging memory of the context stays; what one call allocated is gone before the next.
        Assert.Equal(2, atEachRun.Count);
        Assert.Equal(atEachRun[0], atEachRun[1]);
    }

    [Fact]
    public void ReleaseFreesTheArrayAndTheNextCallUploadsItAgain()
    {
        List<string> events = [];
        FrogGpuOptions options = new()
        {
            AllowSoftwareGpu = true,
            OnGpuMemory = d => events.Add(d < 0 ? "-" : "+"),
            OnRun = (_, tier, _, _) => events.Add(tier == GpuTier.Gpu ? "run" : "cpu")
        };
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun bump(g: GpuArray) {
                for (i in 0..g.length) {
                    g[i] = g[i] + 1.0;
                }
            }

            List<Float32> seven = [0.0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0];
            var g = GpuArray(seven);
            bump(g);
            g.release();
            bump(g);
            print(g.toList());
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Gpu, options: options);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal([2.0, 3.0, 4.0, 5.0, 6.0, 7.0, 8.0], GpuTestHost.Numbers(run.Output));
        if (NoGpu(run))
            return;
        // Between the two calls, `release` frees the array: the first memory event after the first call is a release.
        int first = events.IndexOf("run");
        Assert.True(first >= 0 && first + 1 < events.Count, string.Join(" ", events));
        Assert.Equal("-", events[first + 1]);
    }

    [Fact]
    public void SetRightAfterAGpuWriteKeepsTheOtherValues()
    {
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun bump(g: GpuArray) {
                for (i in 0..g.length) {
                    g[i] = g[i] + 1.0;
                }
            }

            List<Float32> three = [1.0, 2.0, 3.0];
            var g = GpuArray(three);
            bump(g);
            g.set(0, 10.0);
            bump(g);
            print(g.toList());
            """;
        foreach (GpuMode mode in new[] { GpuMode.Cpu, GpuMode.Gpu })
        {
            GpuTestHost.RunResult run = GpuTestHost.Run(source, mode);
            Assert.True(run.Error is null, run.Error);
            Assert.Equal([11.0, 4.0, 5.0], GpuTestHost.Numbers(run.Output));
        }
    }

    // ---- Native library and module ----------------------------------------------------------------------------------------

    [Fact]
    public void LastErrorIsTheWholeMessageAndNothingMore()
    {
        Assert.True(FgpuNative.IsLoaded);
        unsafe
        {
            ulong buffer = 0;
            Assert.Equal(FgpuNative.EHandle, FgpuNative.fgpu_buffer_create(0, 4, &buffer));
        }
        Assert.Equal("invalid context handle", FgpuNative.LastError());
    }

    [Fact]
    public void SoftwareIsRefusedUnlessAllowed()
    {
        using GpuRuntime runtime = new(new FrogGpuOptions { AllowSoftwareGpu = false });
        if (runtime.GpuAvailable)
            Assert.DoesNotContain("(software)", runtime.Describe());
    }

    [Fact]
    public void TheModuleIsNamedGpu()
    {
        using GpuRuntime runtime = new();
        Assert.Equal("gpu", new GpuFletModule(runtime, new FrogGpuOptions()).Info.Name);
    }
}
