using Froglet.Gpu.Kernel;
using Froglet.Gpu.Runtime;
using Xunit.Abstractions;

namespace Froglet.Gpu.Tests;

/// <summary>
/// How a call chooses its tier and says why; what keeps data off the GPU; errors raised by kernels, with their exact
/// messages; GpuArray moving between the tiers; the GLSL text.
/// </summary>
[Collection("gpu")]
public sealed class GpuTierTests(ITestOutputHelper log)
{
    private static bool NoGpu(GpuTestHost.RunResult run)
    {
        if (run.Tier == GpuTier.Gpu)
            return false;
        Assert.False(GpuTestHost.RequireGpu, $"no GPU although FROG_GPU_REQUIRE=1 ({run.Reason})");
        return true;
    }

    // ---- The choice of tier -----------------------------------------------------------------------------------------

    [Fact]
    public void CpuModeSaysSo()
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Cpu);
        Assert.Equal(GpuTier.Cpu, run.Tier);
        Assert.Equal("cpu mode", run.Reason);
    }

    [Fact]
    public void VmModeSaysSo()
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Vm);
        Assert.Equal(GpuTier.Vm, run.Tier);
        Assert.Equal("vm mode", run.Reason);
    }

    [Fact]
    public void AutoBelowMinItemsSaysWhy()
    {
        string source = GpuParityTests.Saxpy.Replace("@gpu(minItems: 0)", "@gpu(minItems: 5001)", StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Auto);
        Assert.Equal(GpuTier.Cpu, run.Tier);
        Assert.Equal("5000 elements < minItems (5001): copying to the GPU would cost more", run.Reason);
        // At exactly minItems, the GPU is tried.
        GpuTestHost.RunResult at = GpuTestHost.Run(
            GpuParityTests.Saxpy.Replace("@gpu(minItems: 0)", "@gpu(minItems: 5000)", StringComparison.Ordinal),
            GpuMode.Auto);
        if (!NoGpu(at))
            Assert.Null(at.Reason);
    }

    [Fact]
    public void AutoMeasuresBothTiersThenKeepsTheFaster()
    {
        List<GpuTier> tiers = [];
        FrogGpuOptions options = new() { AllowSoftwareGpu = true, OnRun = (_, tier, _, _) => tiers.Add(tier) };
        string source = GpuParityTests.Saxpy.Replace("saxpy(2.0, xs, ys);",
            "saxpy(2.0, xs, ys);\nsaxpy(2.0, xs, ys);\nsaxpy(2.0, xs, ys);\nsaxpy(2.0, xs, ys);", StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Auto, options: options);
        Assert.True(run.Error is null, run.Error);
        log.WriteLine(string.Join(", ", tiers));
        Assert.Equal(4, tiers.Count);
        if (tiers[0] != GpuTier.Gpu)
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
            return;
        }
        Assert.Equal(GpuTier.Cpu, tiers[1]); // measuring the CPU, for comparison
        Assert.True(run.Reason is null || run.Reason.StartsWith("the CPU was faster (", StringComparison.Ordinal),
            run.Reason);
    }

    [Fact]
    public void RunsAreReportedWithTheirSize()
    {
        List<(string Name, GpuTier Tier, long Items, TimeSpan Time)> runs = [];
        FrogGpuOptions options = new() { AllowSoftwareGpu = true, OnRun = (n, t, i, d) => runs.Add((n, t, i, d)) };
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun span(xs: List<Float32>, a: Int, b: Int) {
                for (i in a..b) {
                    xs[i] = 1.0;
                }
            }

            List<Float32> xs = [0.0, 0.0, 0.0, 0.0];
            span(xs, 1, 3);
            span(xs, 3, 1);
            print(xs);
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Cpu, options: options);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal([("span", GpuTier.Cpu, 2L), ("span", GpuTier.Cpu, 0L)], runs.Select(r => (r.Name, r.Tier, r.Items)));
        Assert.All(runs, r => Assert.True(r.Time >= TimeSpan.Zero));
        Assert.Equal([0.0, 1.0, 1.0, 0.0], GpuTestHost.Numbers(run.Output));
    }

    // ---- What keeps a call off the GPU ----------------------------------------------------------------------------------

    private const string Bump = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun bump(xs: List<Int>, n: Int, s: Int, e: Int) {
            for (i in s..e) {
                xs[i - s] = xs[i - s] + n;
            }
        }

        List<Int> xs = [1, 2, 3, 4];
        bump(xs, ARGS);
        print(xs);
        """;

    public static TheoryData<string, string, string> Blocked => new()
    {
        { "xs[0] = 3000000000; bump(xs, 1, 0, 4)", "the list 'xs' contains an Int beyond 32 bits",
            "3000000001 3 4 5" },
        { "xs[0] = -3000000000; bump(xs, 1, 0, 4)", "the list 'xs' contains an Int beyond 32 bits",
            "-2999999999 3 4 5" },
        { "bump(xs, 3000000000, 0, 4)", "the parameter 'n' exceeds 32 bits", "3000000001 3000000002 3000000003 3000000004" },
        { "bump(xs, -3000000000, 0, 4)", "the parameter 'n' exceeds 32 bits", "-2999999999 -2999999998 -2999999997 -2999999996" },
        { "bump(xs, 1, 3000000000, 3000000004)", "the range exceeds the GPU's 32-bit indices", "2 3 4 5" },
        { "bump(xs, 1, -3000000000, -2999999996)", "the range exceeds the GPU's 32-bit indices", "2 3 4 5" },
        { "bump(xs, 1, 2147483645, 2147483649)", "the range exceeds the GPU's 32-bit indices", "2 3 4 5" },
    };

    [Theory]
    [MemberData(nameof(Blocked))]
    public void DataBeyond32BitsRunsOnTheCpuAndSaysWhy(string call, string why, string expected)
    {
        string source = Bump.Replace("bump(xs, ARGS);", call.Replace("; ", ";\n", StringComparison.Ordinal) + ";",
            StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal(GpuTier.Cpu, run.Tier);
        Assert.Equal(why, run.Reason);
        Assert.Equal(GpuTestHost.Numbers(expected), GpuTestHost.Numbers(run.Output));

        GpuTestHost.RunResult required = GpuTestHost.Run(source, GpuMode.Required);
        Assert.NotNull(required.Error);
        Assert.Contains("FLET2030", required.Error);
        Assert.Contains($"@gpu(mode: \"required\"): {why}.", required.Error);
    }

    [Fact]
    public void RangeJustInside32BitsIsAccepted()
    {
        // The range ends at 2^31 (exclusive): the last index, 2^31 - 1, still fits.
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun bump(xs: List<Int>, n: Int, s: Int) {
                for (i in s..s + 4) {
                    xs[i - s] = xs[i - s] + n;
                }
            }

            List<Int> xs = [1, 2, 3, 4];
            bump(xs, 1, 2147483644);
            print(xs);
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(run.Error is null, run.Error);
        if (NoGpu(run))
            return;
        Assert.Null(run.Reason);
        Assert.Equal([2.0, 3.0, 4.0, 5.0], GpuTestHost.Numbers(run.Output));
    }

    [Fact]
    public void LargeConstantRunsOnTheCpuAndSaysWhy()
    {
        string source = Bump.Replace("xs[i - s] + n", "xs[i - s] + n + 2147483648 - 2147483648", StringComparison.Ordinal)
            .Replace("bump(xs, ARGS);", "bump(xs, 1, 0, 4);", StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal(GpuTier.Cpu, run.Tier);
        Assert.Equal("an integer constant exceeds 32 bits, or more than 15 lists", run.Reason);
        Assert.Equal([2.0, 3.0, 4.0, 5.0], GpuTestHost.Numbers(run.Output));
    }

    [Fact]
    public void RequiredWithoutGpuSaysWhy()
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Required,
            options: new FrogGpuOptions { AllowSoftwareGpu = false });
        if (run.Tier == GpuTier.Gpu)
            return; // a real GPU
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2030", run.Error);
        Assert.Contains("@gpu(mode: \"required\"): no GPU: ", run.Error);
        GpuTestHost.RunResult fallback = GpuTestHost.Run(GpuParityTests.Saxpy, GpuMode.Gpu,
            options: new FrogGpuOptions { AllowSoftwareGpu = false });
        Assert.StartsWith("no GPU: ", fallback.Reason);
    }

    // ---- Kernel errors, exact messages ----------------------------------------------------------------------------------

    private const string Overflow = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun square(xs: List<Int>) {
            for (i in 0..xs.length) {
                xs[i] = xs[i] * xs[i];
            }
        }

        List<Int> xs = [3, 4000000000, 5];
        square(xs);
        print(xs);
        """;

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void IntegerOverflowFailsOnTheCpu(int workers)
    {
        GpuTestHost.RunResult run = GpuTestHost.Run(Overflow, GpuMode.Cpu,
            options: new FrogGpuOptions { CpuWorkers = workers });
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2003", run.Error);
        Assert.Contains("Integer arithmetic overflow.", run.Error);
    }

    [Fact]
    public void NanToIntegerFailsOnTheCpu()
    {
        string source = """
            use frog.gpu;

            @gpu(minItems: 0)
            fun nan(xs: List<Float32>, ys: List<Int>) {
                for (i in 0..xs.length) {
                    ys[i] = Int(xs[i] / xs[i]);
                }
            }

            List<Float32> xs = [1.0, 0.0];
            List<Int> ys = [0, 0];
            nan(xs, ys);
            """;
        GpuTestHost.RunResult run = GpuTestHost.Run(source, GpuMode.Cpu);
        Assert.NotNull(run.Error);
        Assert.Contains("FLET2009", run.Error);
        Assert.Contains("Cannot convert NaN to Int.", run.Error);
    }

    [Fact]
    public void ErrorMessagesOnEachTier()
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(GpuRuntimeTests.Oob, GpuMode.Cpu);
        Assert.Contains("Index 300 is out of range for the list 'xs' of length 300 in a @gpu function.", cpu.Error);
        GpuTestHost.RunResult gpu = GpuTestHost.Run(GpuRuntimeTests.Oob, GpuMode.Gpu);
        if (GpuTestHost.RequireGpu) // the error interrupts the call: LastTier does not say where it ran
            Assert.Contains("An index is out of range for a list in the @gpu function 'shift'.", gpu.Error);
        foreach (GpuMode mode in new[] { GpuMode.Cpu, GpuMode.Gpu })
        {
            GpuTestHost.RunResult div = GpuTestHost.Run(GpuRuntimeTests.DivZero, mode);
            Assert.Contains("FLET2002", div.Error);
            Assert.Contains("Division by zero.", div.Error);
        }
    }

    public static TheoryData<string, string> DivisionsByZero => new()
    {
        { "Int", "xs[i] = xs[i] % d;" },
        { "Int32", "xs[i] = xs[i] / d;" },
        { "Int32", "xs[i] = xs[i] % d;" },
        { "UInt32", "xs[i] = xs[i] / d;" },
        { "UInt32", "xs[i] = xs[i] % d;" },
    };

    [Theory]
    [MemberData(nameof(DivisionsByZero))]
    public void IntegerDivisionsByZeroFailOnEachTier(string type, string statement)
    {
        string source = $$"""
            use frog.gpu;

            @gpu(minItems: 0)
            fun div(xs: List<{{type}}>, d: {{type}}) {
                for (i in 0..xs.length) {
                    {{statement}}
                }
            }

            List<{{type}}> xs = [7, 9];
            div(xs, 0);
            print("done");
            """;
        foreach (GpuMode mode in new[] { GpuMode.Cpu, GpuMode.Gpu })
        {
            GpuTestHost.RunResult run = GpuTestHost.Run(source, mode);
            Assert.True(run.Error is not null, $"{type} {statement} {mode}: no error ({run.Tier})");
            Assert.Contains("FLET2002", run.Error);
            Assert.DoesNotContain("done", run.Output);
        }
        source = source.Replace("div(xs, 0);", "div(xs, 4);", StringComparison.Ordinal)
            .Replace("print(\"done\");", "print(xs);", StringComparison.Ordinal);
        GpuTestHost.RunResult cpu = GpuTestHost.Run(source, GpuMode.Cpu);
        GpuTestHost.RunResult gpu = GpuTestHost.Run(source, GpuMode.Gpu);
        Assert.True(cpu.Error is null, cpu.Error);
        Assert.True(gpu.Error is null, gpu.Error);
        Assert.Equal(GpuTestHost.Numbers(cpu.Output), GpuTestHost.Numbers(gpu.Output));
    }

    // ---- GpuArray between the tiers -------------------------------------------------------------------------------------

    private const string Moving = """
        use frog.gpu;

        @gpu(minItems: 0)
        fun twice(g: GpuArray, k: Float32) {
            for (i in 0..g.length) {
                g[i] = g[i] * 2.0 + k;
            }
        }

        @gpu(minItems: 0)
        fun sum(g: GpuArray, out: List<Float32>) {
            var n = Int(g[0]);
            for (i in 0..1) {
                out[0] = Float(n) + g[1];
            }
        }

        List<Float32> first = [1.0, 2.0, 3.0];
        var g = GpuArray(first);
        twice(g, 0.5);
        print(g.get(0), g.get(1), g.get(2));
        g.set(1, 10.0);
        twice(g, 0.0);
        print(g.toList());
        g.release();
        print(g.get(2));
        twice(g, 1.0);
        g.release();
        g.release();
        print(g.get(0), g.length);
        List<Float32> out = [0.0];
        twice(g, 0.0);
        sum(g, out);
        print(out);
        """;

    [Fact]
    public void GpuArrayFollowsItsWriter()
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(Moving, GpuMode.Cpu);
        Assert.True(cpu.Error is null, cpu.Error);
        Assert.Equal([2.5, 4.5, 6.5, 5, 20, 13, 13, 11, 3, 104], GpuTestHost.Numbers(cpu.Output));
        long allocated = 0, released = 0;
        FrogGpuOptions options = new()
        {
            AllowSoftwareGpu = true,
            OnGpuMemory = d =>
            {
                if (d > 0) allocated += d;
                else released -= d;
            }
        };
        GpuTestHost.RunResult gpu = GpuTestHost.Run(Moving, GpuMode.Gpu, options: options);
        Assert.True(gpu.Error is null, gpu.Error);
        if (NoGpu(gpu))
            return;
        Assert.Equal(GpuTestHost.Numbers(cpu.Output), GpuTestHost.Numbers(gpu.Output));
        Assert.True(allocated > 0);
        Assert.Equal(allocated, released);
    }

    [Fact]
    public void GpuArrayWrittenOnTheGpuIsReadOnTheCpu()
    {
        // twice runs on the GPU, then the CPU tier (mode cpu, annotation) reads the array: it must download first.
        string source = Moving.Replace("fun sum(", "fun sumCpu(", StringComparison.Ordinal)
            .Replace("@gpu(minItems: 0)\nfun sumCpu", "@gpu(mode: \"cpu\")\nfun sumCpu", StringComparison.Ordinal)
            .Replace("sum(g, out);", "sumCpu(g, out);", StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, null);
        Assert.True(run.Error is null, run.Error);
        Assert.Equal(104, GpuTestHost.Numbers(run.Output)[^1]);
    }

    // ---- The GLSL text ----------------------------------------------------------------------------------------------------

    private static string Glsl(string function, int workgroup = 64) =>
        GlslEmitter.Emit(KernelTranslator.Parse(function), workgroup);

    [Fact]
    public void GlslDeclaresTheMetaBufferAndTheLists()
    {
        string glsl = Glsl("fun k(a: List<Float32>, n: Int, b: List<UInt32>, t: Bool, f: Float32, c: List<Int32>, u: UInt32) { for (i in 0..a.length) { } }", 128);
        Assert.StartsWith("#version 450\n// frog.gpu: kernel 'k' (generated, do not edit)\nlayout(local_size_x = 128) in;\n", glsl);
        Assert.Contains("layout(push_constant) uniform FgPush { uint base; uint count; } fg_p;\n", glsl);
        Assert.Contains("buffer FgMeta {\n  uint fg_err;\n  int fg_start;\n  uint fg_len0;\n  uint fg_len2;\n  uint fg_len5;\n" +
                        "  int fg_s1;\n  uint fg_s3;\n  float fg_s4;\n  uint fg_s6;\n};\n", glsl);
        Assert.Contains("layout(std430, set = 0, binding = 1) buffer FgL0 { float d[]; } fg_l0;\n", glsl);
        Assert.Contains("layout(std430, set = 0, binding = 2) buffer FgL2 { uint d[]; } fg_l2;\n", glsl);
        Assert.Contains("layout(std430, set = 0, binding = 3) buffer FgL5 { int d[]; } fg_l5;\n", glsl);
        Assert.Contains("uint fg_i0(int i) { if (uint(i) >= fg_len0) { atomicOr(fg_err, 1u); return 0u; } return uint(i); }\n", glsl);
        Assert.Contains("int fg_idiv(int a, int b) { if (b == 0) { atomicOr(fg_err, 2u); return 0; } return a / b; }\n", glsl);
        Assert.Contains("int fg_irem(int a, int b) { if (b == 0) { atomicOr(fg_err, 2u); return 0; } return a - (a / b) * b; }\n", glsl);
        Assert.Contains("uint fg_udiv(uint a, uint b) { if (b == 0u) { atomicOr(fg_err, 2u); return 0u; } return a / b; }\n", glsl);
        Assert.Contains("uint fg_urem(uint a, uint b) { if (b == 0u) { atomicOr(fg_err, 2u); return 0u; } return a % b; }\n", glsl);
        Assert.Contains("float fg_frem(float a, float b) { return a - b * trunc(a / b); }\n", glsl);
        Assert.Contains("void main() {\n  if (gl_GlobalInvocationID.x >= fg_p.count) return;\n", glsl);
        Assert.Contains("  int v0_i = fg_start + int(fg_p.base + gl_GlobalInvocationID.x);\n}\n", glsl);

        GlslEmitter.MetaLayout layout = GlslEmitter.Layout(KernelTranslator.Parse(
            "fun k(a: List<Float32>, n: Int, b: List<UInt32>, t: Bool) { for (i in 0..1) { } }"));
        Assert.Equal(6, layout.Words);
        Assert.Equal(2, layout.LengthWord[0]);
        Assert.Equal(3, layout.LengthWord[2]);
        Assert.Equal(4, layout.ScalarWord[1]);
        Assert.Equal(5, layout.ScalarWord[3]);
        Assert.Equal(0, GlslEmitter.MetaLayout.ErrorWord);
        Assert.Equal(1, GlslEmitter.MetaLayout.StartWord);
    }

    public static TheoryData<string, string> Expressions => new()
    {
        { "xs[i] = 0.5;", "float fg_v = 0.5;" },
        { "xs[i] = 3.0;", "float fg_v = 3.0;" },
        { "xs[i] = 10000000000.0;", "float fg_v = 1E+10;" },
        { "xs[i] = 0.0000000001;", "float fg_v = 1E-10;" },
        { "xs[i] = 1000000000000000000000000000000000000000.0;", "float fg_v = (1.0 / 0.0);" },
        { "xs[i] = -1000000000000000000000000000000000000000.0;", "float fg_v = (-1.0 / 0.0);" },
        { "xs[i] = Float(-2147483648);", "float(int(0x80000000))" },
        { "xs[i] = Float(2147483647);", "float(2147483647)" },
        { "xs[i] = Float(-7);", "float(-7)" },
        { "xs[i] = Float(5000000000);", "float(int(0x7FFFFFFF))" },
        { "xs[i] = Float(-5000000000);", "float(int(0x80000000))" },
        { "UInt32 u = 7;", "uint v1_u = 7u;" },
        { "var t = true;", "bool v1_t = true;" },
        { "var t = false;", "bool v1_t = false;" },
        { "var t = !(i > 0);", "bool v1_t = (!(v0_i > 0));" },
        { "var t = -i;", "int v1_t = (-v0_i);" },
        { "var t = i / 2;", "int v1_t = fg_idiv(v0_i, 2);" },
        { "var t = i % 2;", "int v1_t = fg_irem(v0_i, 2);" },
        { "var t = 1.5 % 2.0;", "float v1_t = fg_frem(1.5, 2.0);" },
        { "var t = 1.5 / 2.0;", "float v1_t = (1.5 / 2.0);" },
        { "UInt32 a = i; UInt32 b = 2; var t = a / b;", "uint v3_t = fg_udiv(v1_a, v2_b);" },
        { "UInt32 a = i; UInt32 b = 2; var t = a % b;", "uint v3_t = fg_urem(v1_a, v2_b);" },
        { "UInt32 a = i;", "uint v1_a = uint(v0_i);" },
        { "UInt32 a = i; var t = abs(a);", "uint v2_t = v1_a;" },
        { "UInt32 a = 2;", "uint v1_a = 2u;" },
        { "Int32 a = i; var t = a / a;", "int v2_t = fg_idiv(v1_a, v1_a);" },
        { "var t = Int(1.5);", "int v1_t = int(1.5);" },
        { "var t = Float(i);", "float v1_t = float(v0_i);" },
        { "var t = abs(i);", "int v1_t = abs(v0_i);" },
        { "var t = ceil(1.5);", "float v1_t = ceil(1.5);" },
        { "var t = floor(i);", "int v1_t = v0_i;" },
        { "var t = ceil(i);", "int v1_t = v0_i;" },
        { "var t = Int(i);", "int v1_t = v0_i;" },
        { "var t = i + xs.length;", "int v1_t = (v0_i + int(fg_len0));" },
        { "var t = n;", "int v1_t = fg_s1;" },
        { "var t = flag;", "bool v1_t = (fg_s2 != 0u);" },
        { "var t = xs[i];", "float v1_t = fg_l0.d[fg_i0(v0_i)];" },
        { "xs[i] = 1.0;", "{ int fg_t = v0_i; float fg_v = 1.0; if (uint(fg_t) < fg_len0) fg_l0.d[fg_t] = fg_v; else atomicOr(fg_err, 1u); }" },
        { "var t = 1 < 2 && 3 >= 4 || 5 != 6;", "bool v1_t = (((1 < 2) && (3 >= 4)) || (5 != 6));" },
        { "var t = 1 <= 2 == (3 > 4);", "bool v1_t = ((1 <= 2) == (3 > 4));" },
        { "var t = 1 - 2 * 3;", "int v1_t = (1 - (2 * 3));" },
        { "var t = i == 2;", "bool v1_t = (v0_i == 2);" },
    };

    [Theory]
    [MemberData(nameof(Expressions))]
    public void GlslExpressions(string statement, string expected)
    {
        string glsl = Glsl($"fun k(xs: List<Float32>, n: Int, flag: Bool) {{ for (i in 0..1) {{ {statement} }} }}");
        Assert.Contains(expected, glsl);
    }

    [Fact]
    public void GlslOfTheDocumentedSaxpy()
    {
        KernelIr ir = KernelTranslator.Parse(
            "fun saxpy(a: Float32, xs: List<Float32>, ys: List<Float32>) { for (i in 0..xs.length) { ys[i] = a * xs[i] + ys[i]; } }");
        string glsl = GlslEmitter.Emit(ir, 64);
        Assert.Contains("  int v0_i = fg_start + int(fg_p.base + gl_GlobalInvocationID.x);\n", glsl);
        Assert.Contains("  { int fg_t = v0_i; float fg_v = ((fg_s0 * fg_l1.d[fg_i1(v0_i)]) + fg_l2.d[fg_i2(v0_i)]); " +
                        "if (uint(fg_t) < fg_len2) fg_l2.d[fg_t] = fg_v; else atomicOr(fg_err, 1u); }\n", glsl);
        GlslEmitter.MetaLayout layout = GlslEmitter.Layout(ir);
        Assert.Equal(2, layout.LengthWord[1]);
        Assert.Equal(3, layout.LengthWord[2]);
        Assert.Equal(4, layout.ScalarWord[0]);
    }

    [Fact]
    public void FloatToIntAsDocumented()
    {
        Assert.Equal(2, CpuKernel.FloatToInt(2.7f));
        Assert.Equal(-2, CpuKernel.FloatToInt(-2.7f));
        Assert.Equal(0, CpuKernel.FloatToInt(-0.9f));
        Assert.Equal(-9223372036854775808, CpuKernel.FloatToInt(-9223372036854775808f));
        KernelRuntimeException nan = Assert.Throws<KernelRuntimeException>(() => CpuKernel.FloatToInt(float.NaN));
        Assert.Equal("FLET2009", nan.Code);
        Assert.Equal("Cannot convert NaN to Int.", nan.Message);
        Assert.Equal("Cannot convert Infinity to Int.",
            Assert.Throws<KernelRuntimeException>(() => CpuKernel.FloatToInt(float.PositiveInfinity)).Message);
        Assert.Equal("Cannot convert -Infinity to Int.",
            Assert.Throws<KernelRuntimeException>(() => CpuKernel.FloatToInt(float.NegativeInfinity)).Message);
        KernelRuntimeException big = Assert.Throws<KernelRuntimeException>(() => CpuKernel.FloatToInt(9.223372E+18f));
        Assert.Equal("FLET2009", big.Code);
        Assert.Equal("Cannot convert 9.223372E+18 to Int: it is outside the Int range " +
                     "-9223372036854775808..9223372036854775807.", big.Message);
    }

    [Fact]
    public void GlslStatements()
    {
        string glsl = Glsl("""
            fun k(xs: List<Float32>) {
                var n = 2;
                for (i in 0..n) {
                    if (i == 0) {
                        continue;
                    }
                    while (i > 5) {
                        continue;
                    }
                    for (j in 10..0 step -2) {
                        break;
                    }
                    for (j in 0..4) {
                    }
                    if (i > 1) {
                    } else {
                        xs[i] = 1.0;
                    }
                }
            }
            """);
        Assert.Contains("  int v0_n = 2;\n", glsl);
        Assert.Contains("  if ((v1_i == 0)) {\n    return;\n  }\n", glsl);
        Assert.Contains("  while ((v1_i > 5)) {\n    continue;\n  }\n", glsl);
        Assert.Contains("  { int fg_end2 = 0;\n  for (int v2_j = 10; v2_j > fg_end2; v2_j += -2) {\n    break;\n  } }\n", glsl);
        Assert.Contains("  { int fg_end3 = 4;\n  for (int v3_j = 0; v3_j < fg_end3; v3_j += 1) {\n  } }\n", glsl);
        Assert.Contains("  if ((v1_i > 1)) {\n  } else {\n    { int fg_t = v1_i;", glsl);
    }
}
