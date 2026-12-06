using Froglet.Gpu.Kernel;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The `gpu` module seen from Froglet: the math functions on the VM, the device functions, GpuArray, and a direct
/// call to `frogGpuRun` with bad arguments; then the options, `FROG_GPU_MODE` and the runtime on its own.
/// </summary>
[Collection("gpu")]
public sealed class GpuModuleTests
{
    private static GpuTestHost.RunResult Vm(string program, FrogGpuOptions? options = null) =>
        GpuTestHost.Run("use frog.gpu;\n\n" + program, GpuMode.Vm, options: options);

    private static void AssertNumbers(string output, params double[] expected)
    {
        List<double> actual = GpuTestHost.Numbers(output);
        Assert.True(expected.Length == actual.Count, $"{expected.Length} numbers expected, {actual.Count} in\n{output}");
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Math.Abs(expected[i] - actual[i]) <= 1e-6 * Math.Max(1, Math.Abs(expected[i])),
                $"number {i}: {expected[i]} expected, {actual[i]} found in\n{output}");
    }

    private static void AssertFails(GpuTestHost.RunResult run, string code, string message)
    {
        Assert.NotNull(run.Error);
        Assert.Contains(code, run.Error);
        Assert.Contains(message, run.Error);
    }

    // ---- Math functions on the VM -----------------------------------------------------------------------------------

    [Fact]
    public void MathFunctionsOnTheVm()
    {
        GpuTestHost.RunResult run = Vm(
            "print(sqrt(16.0), sin(0.5), cos(0.5), tan(0.5), exp(0.5), log(0.5), floor(2.5), ceil(2.5), " +
            "floor(-2.5), ceil(-2.5), abs(-3), abs(-2.5), abs(4), pow(2.0, 10.0), sqrt(9));");
        Assert.Null(run.Error);
        AssertNumbers(run.Output, 4, Math.Sin(0.5), Math.Cos(0.5), Math.Tan(0.5), Math.Exp(0.5), Math.Log(0.5), 2, 3,
            -3, -2, 3, 2.5, 4, 1024, 3);
    }

    [Theory]
    [InlineData("Any v = \"a\";\nprint(sqrt(v));", "FLET2001", "A number is expected.")]
    [InlineData("Any v = \"a\";\nprint(abs(v));", "FLET2001", "abs expects a number.")]
    [InlineData("Any v = \"a\";\nprint(pow(v, 2.0));", "FLET2001", "pow expects two numbers.")]
    [InlineData("Any v = \"a\";\nprint(pow(2.0, v));", "FLET2001", "pow expects two numbers.")]
    [InlineData("var v = -9223372036854775807 - 1;\nprint(abs(v));", "FLET2003", "Integer arithmetic overflow.")]
    public void MathFunctionErrors(string program, string code, string message) =>
        AssertFails(Vm(program), code, message);

    // ---- Device functions -------------------------------------------------------------------------------------------

    [Fact]
    public void DeviceFunctionsWithTheSoftwareGpu()
    {
        GpuTestHost.RunResult run = Vm("print(gpuAvailable());\nprint(gpuDevice());\nprint(gpuLastTier());");
        Assert.Null(run.Error);
        string[] lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("vm", lines[2].Trim());
        if (lines[0].Trim() == "true")
        {
            Assert.DoesNotContain("no GPU", lines[1]);
            Assert.True(lines[1].Trim().Length > 0);
        }
        else
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
            Assert.StartsWith("no GPU: ", lines[1].Trim());
        }
    }

    [Fact]
    public void DeviceFunctionsWithoutSoftwareGpu()
    {
        GpuTestHost.RunResult run = Vm("print(gpuAvailable());\nprint(gpuDevice());",
            new FrogGpuOptions { AllowSoftwareGpu = false });
        Assert.Null(run.Error);
        string[] lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines[0].Trim() == "true")
            return; // a real GPU (Windows, macOS)
        Assert.StartsWith("no GPU: ", lines[1].Trim());
        Assert.True(lines[1].Trim().Length > "no GPU: ".Length, "the reason is given");
    }

    [Fact]
    public void LastTierNamesTheTier()
    {
        string program = GpuParityTests.Saxpy + "\nprint(gpuLastTier());\n";
        GpuTestHost.RunResult cpu = GpuTestHost.Run(program, GpuMode.Cpu);
        Assert.Null(cpu.Error);
        Assert.EndsWith("cpu", cpu.Output.Trim());
        GpuTestHost.RunResult gpu = GpuTestHost.Run(program, GpuMode.Gpu);
        Assert.Null(gpu.Error);
        Assert.EndsWith(gpu.Tier == GpuTier.Gpu ? "gpu" : "cpu", gpu.Output.Trim());
    }

    // ---- GpuArray on the VM -------------------------------------------------------------------------------------------

    [Fact]
    public void GpuArrayMembers()
    {
        GpuTestHost.RunResult run = Vm("""
            List<Float32> v = [1.0, 2.0, 3.0];
            var g = GpuArray(v);
            print(g.length, g.get(1));
            g.set(1, 5.5);
            print(g.get(1));
            var l = g.toList();
            print(l[1], l.length);
            g.release();
            print(g.get(2));
            List<Float32> w = [4.0, 5.0];
            var h = GpuArray(w);
            print(h.get(0) + h.get(1));
            """);
        Assert.True(run.Error is null, run.Error);
        AssertNumbers(run.Output, 3, 2, 5.5, 5.5, 3, 3, 9);
    }

    [Theory]
    [InlineData("List<Float32> v = [1.0, 2.0, 3.0];\nvar g = GpuArray(v);\nprint(g.get(3));", "FLET2031",
        "Index 3 is out of range for a GpuArray of length 3.")]
    [InlineData("List<Float32> v = [1.0, 2.0, 3.0];\nvar g = GpuArray(v);\nprint(g.get(-1));", "FLET2031",
        "Index -1 is out of range for a GpuArray of length 3.")]
    [InlineData("List<Float32> v = [1.0, 2.0, 3.0];\nvar g = GpuArray(v);\ng.set(3, 1.0);", "FLET2031",
        "Index 3 is out of range for a GpuArray of length 3.")]
    [InlineData("List<Float32> v = [1.0, 2.0, 3.0];\nvar g = GpuArray(v);\ng.set(-1, 1.0);", "FLET2031",
        "Index -1 is out of range for a GpuArray of length 3.")]
    [InlineData("List<Float32> v = [1.0];\nvar g = GpuArray(v);\nAny x = \"x\";\ng.set(0, x);", "FLET2001", "GpuArray.set expects a number.")]
    [InlineData("Any v = \"x\";\nvar g = GpuArray(v);", "FLET2001", "GpuArray(list) expects a list of numbers.")]
    [InlineData("Any v = [1.0, \"x\"];\nvar g = GpuArray(v);", "FLET2001", "GpuArray: element 1 is not a number.")]
    public void GpuArrayErrors(string program, string code, string message) => AssertFails(Vm(program), code, message);

    // ---- frogGpuRun called directly -----------------------------------------------------------------------------------

    private const string Fill = "fun k(xs: List<Float32>) { for (i in 0..xs.length) { xs[i] = 1.0; } }";

    [Theory]
    [InlineData("frogGpuRun(\"mode=cpu\", \"not a function\");", "FLET1950",
        "frog.gpu: the kernel source cannot be re-parsed.")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(s: String) { for (i in 0..1) { } }\");", "FLET1950",
        "frog.gpu: FLET1943 Parameter 's' is a string")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"" + Fill + "\");", "FLET2001", "@gpu 'k': 1 arguments expected.")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"" + Fill + "\", 3);", "FLET2001", "'xs' expects a list.")]
    [InlineData("List<Any> l = [1.0, \"a\"];\nfrogGpuRun(\"mode=cpu\", \"" + Fill + "\", l);", "FLET2001",
        "'xs': an element is not a Float32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<Int>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, 2.5]);",
        "FLET2001", "'xs': an element is not a Int (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<Int32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, 3000000000]);",
        "FLET2001", "'xs': an element is not a Int32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<Int32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, -3000000000]);",
        "FLET2001", "'xs': an element is not a Int32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<Int32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, 2.5]);",
        "FLET2001", "'xs': an element is not a Int32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<UInt32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, -1]);",
        "FLET2001", "'xs': an element is not a UInt32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<UInt32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, 5000000000]);",
        "FLET2001", "'xs': an element is not a UInt32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(xs: List<UInt32>) { for (i in 0..xs.length) { xs[i] = 1; } }\", [1, 2.5]);",
        "FLET2001", "'xs': an element is not a UInt32 (@gpu 'k').")]
    [InlineData("frogGpuRun(\"mode=cpu\", \"fun k(g: GpuArray) { for (i in 0..g.length) { g[i] = 1.0; } }\", [1.0]);",
        "FLET2001", "'g' expects a GpuArray.")]
    public void DirectCallErrors(string program, string code, string message) =>
        AssertFails(GpuTestHost.Run("use frog.gpu;\n\n" + program, GpuMode.Cpu), code, message);

    [Fact]
    public void DirectCallConvertsEveryKind()
    {
        // Integer lists at the edges of their types, and the three scalar kinds; the kernel writes every list.
        GpuTestHost.RunResult run = GpuTestHost.Run("""
            use frog.gpu;

            List<Int> a = [-3000000000, 5];
            List<Int32> b = [-2147483648, 2147483647];
            List<UInt32> c = [0, 4294967295];
            List<Float32> d = [1, 2.5];
            var ran = frogGpuRun("mode=cpu",
                "fun k(a: List<Int>, b: List<Int32>, c: List<UInt32>, d: List<Float32>, f: Float32, n: Int, t: Bool) { for (i in 0..1) { a[1] = a[0] + n; b[0] = b[0] + 1; c[1] = c[1] - 1; if (t) { d[0] = d[1] * f; } } }",
                a, b, c, d, 2.0, 7, true);
            print(ran, a, b, c, d);
            """, null);
        Assert.True(run.Error is null, run.Error);
        Assert.Contains("true", run.Output);
        AssertNumbers(run.Output, -3000000000, -2999999993, -2147483647, 2147483647, 0, 4294967294, 5, 2.5);
    }

    // ---- Modes: FROG_GPU_MODE, the annotation, VM mode with a GpuArray ----------------------------------------------------

    /// <summary>Each row's annotation differs from what FROG_GPU_MODE asks for, so only the variable explains the tier.</summary>
    [Theory]
    [InlineData("cpu", "gpu", GpuTier.Cpu)]
    [InlineData(" CPU ", "gpu", GpuTier.Cpu)]
    [InlineData("vm", "gpu", GpuTier.Vm)]
    [InlineData("gpu", "cpu", GpuTier.Gpu)]
    [InlineData("required", "cpu", GpuTier.Gpu)]
    [InlineData("auto", "cpu", GpuTier.Gpu)]
    [InlineData("nonsense", "gpu", GpuTier.Gpu)] // ignored: the annotation decides
    [InlineData("nonsense", "cpu", GpuTier.Cpu)]
    public void EnvironmentModeOverridesTheAnnotation(string value, string annotation, GpuTier expected)
    {
        string source = GpuParityTests.Saxpy.Replace("@gpu(minItems: 0)", $"@gpu(minItems: 0, mode: \"{annotation}\")",
            StringComparison.Ordinal);
        string? before = Environment.GetEnvironmentVariable("FROG_GPU_MODE");
        try
        {
            Environment.SetEnvironmentVariable("FROG_GPU_MODE", value);
            GpuTestHost.RunResult run = GpuTestHost.Run(source, null);
            Assert.True(run.Error is null, run.Error);
            if (expected == GpuTier.Gpu && run.Tier != GpuTier.Gpu)
            {
                Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
                return;
            }
            Assert.Equal(expected, run.Tier);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FROG_GPU_MODE", before);
        }
    }

    [Theory]
    [InlineData("gpu", GpuTier.Gpu)]
    [InlineData("required", GpuTier.Gpu)]
    [InlineData("cpu", GpuTier.Cpu)]
    public void AnnotationModeIsUsed(string mode, GpuTier expected)
    {
        string source = GpuParityTests.Saxpy.Replace("@gpu(minItems: 0)", $"@gpu(mode: \"{mode}\")",
            StringComparison.Ordinal);
        GpuTestHost.RunResult run = GpuTestHost.Run(source, null);
        Assert.True(run.Error is null, run.Error);
        if (expected == GpuTier.Gpu && run.Tier != GpuTier.Gpu)
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
            return;
        }
        Assert.Equal(expected, run.Tier);
    }

    [Fact]
    public void VmModeRunsAGpuArrayKernelOnTheCpu()
    {
        GpuTestHost.RunResult cpu = GpuTestHost.Run(GpuRuntimeTests.Particles, GpuMode.Cpu);
        GpuTestHost.RunResult vm = GpuTestHost.Run(GpuRuntimeTests.Particles, GpuMode.Vm);
        Assert.True(vm.Error is null, vm.Error);
        Assert.Equal(GpuTier.Cpu, vm.Tier);
        GpuTestHost.AssertClose(cpu.Output, vm.Output, 1e-6);
    }

    // ---- KernelOptions ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", GpuMode.Auto, 65536, 64)]
    [InlineData("mode=gpu;minItems=10;workgroup=128", GpuMode.Gpu, 10, 128)]
    [InlineData("mode=cpu", GpuMode.Cpu, 65536, 64)]
    [InlineData("mode=required", GpuMode.Required, 65536, 64)]
    [InlineData("mode=auto", GpuMode.Auto, 65536, 64)]
    [InlineData("mode=vm", GpuMode.Auto, 65536, 64)]
    [InlineData("mode=gpu=x", GpuMode.Auto, 65536, 64)]
    [InlineData("minItems=-5", GpuMode.Auto, 0, 64)]
    [InlineData("minItems=0", GpuMode.Auto, 0, 64)]
    [InlineData("minItems=x", GpuMode.Auto, 65536, 64)]
    [InlineData("workgroup=0", GpuMode.Auto, 65536, 1)]
    [InlineData("workgroup=1", GpuMode.Auto, 65536, 1)]
    [InlineData("workgroup=1024", GpuMode.Auto, 65536, 1024)]
    [InlineData("workgroup=5000", GpuMode.Auto, 65536, 1024)]
    [InlineData("workgroup=abc", GpuMode.Auto, 65536, 64)]
    [InlineData("garbage;;unknown=1;mode", GpuMode.Auto, 65536, 64)]
    [InlineData("workgroup=32;mode=cpu;minItems=7", GpuMode.Cpu, 7, 32)]
    [InlineData("mode=gpu;minItems=0", GpuMode.Gpu, 0, 64)] // the examples of KernelOptions' documentation
    [InlineData("minItems=-5;workgroup=0", GpuMode.Auto, 0, 1)]
    public void OptionsAreParsed(string text, GpuMode mode, long minItems, int workgroup) =>
        Assert.Equal(new KernelOptions(mode, minItems, workgroup), KernelOptions.Parse(text));

    [Fact]
    public void OptionsAreFormatted()
    {
        Assert.Equal("mode=cpu;minItems=5;workgroup=32", KernelOptions.Format("cpu", 5, 32));
        Assert.Equal("mode=gpu;minItems=0;workgroup=64", KernelOptions.Format("gpu", 0, 64));
        Assert.Equal(new KernelOptions(GpuMode.Cpu, 5, 32), KernelOptions.Parse(KernelOptions.Format("cpu", 5, 32)));
    }

    // ---- The package and the runtime on their own -------------------------------------------------------------------------

    [Fact]
    public void PackageAndRegistration()
    {
        Assert.Contains("frog.gpu", FrogGpu.PackageJson);
        Assert.Throws<ArgumentNullException>(() => FrogGpu.Register(null!));
        GpuRuntime runtime = FrogGpu.Register(new FletHostBuilder());
        runtime.Dispose();
    }

    [Fact]
    public void RuntimeDescribesItsDeviceThenItsDisposal()
    {
        GpuRuntime runtime = new(new FrogGpuOptions { AllowSoftwareGpu = true });
        string description = runtime.Describe();
        if (runtime.GpuAvailable)
        {
            Assert.DoesNotContain("no GPU", description);
            Assert.EndsWith(" (software)", description); // the VM has lavapipe only
        }
        else
        {
            Assert.False(GpuTestHost.RequireGpu, "no GPU although FROG_GPU_REQUIRE=1");
        }
        runtime.Dispose();
        Assert.False(runtime.GpuAvailable);
        Assert.Equal("no GPU: runtime disposed", runtime.Describe());
        runtime.Dispose(); // twice: nothing
        Assert.Equal(GpuTier.Vm, new GpuRuntime().LastTier);
    }

    [Fact]
    public void RuntimeWithoutSoftwareGpuSaysWhy()
    {
        using GpuRuntime runtime = new(new FrogGpuOptions { AllowSoftwareGpu = false });
        if (runtime.GpuAvailable)
            return; // a real GPU
        string description = runtime.Describe();
        Assert.StartsWith("no GPU: ", description);
        Assert.True(description.Length > "no GPU: ".Length);
    }

    [Fact]
    public void KernelsAreCachedBySourceAndWorkgroup()
    {
        using GpuRuntime runtime = new();
        CompiledKernel a = runtime.Kernel(Fill, 64);
        Assert.Same(a, runtime.Kernel(Fill, 64));
        CompiledKernel b = runtime.Kernel(Fill, 32);
        Assert.NotSame(a, b);
        Assert.Contains("local_size_x = 32", b.Glsl);
        Assert.True(a.GpuCompatible);
        Assert.False(a.PrologueReadsElements);
        Assert.True(runtime.Kernel("fun k(xs: List<Float32>) { var n = Int(xs[0]); for (i in 0..n) { xs[i] = 1.0; } }",
            64).PrologueReadsElements);
        Assert.True(runtime.Kernel("fun k(xs: List<Float32>) { var n = -Int(sqrt(xs[0] + 1.0)); for (i in 0..1) { } }",
            64).PrologueReadsElements);
        Assert.True(runtime.Kernel("fun k(xs: List<Float32>) { for (i in 0..xs.length - Int(xs[0])) { } }",
            64).PrologueReadsElements);
        Assert.False(runtime.Kernel("fun k(xs: List<Float32>) { var n = xs.length * 2; for (i in 0..n) { } }",
            64).PrologueReadsElements);
    }

    public static TheoryData<string, bool> Constants => new()
    {
        { "xs[i] = 2147483647;", true },
        { "xs[i] = 2147483648;", false },
        { "xs[i] = 4294967295;", false },
        { "UInt32 a = 4294967295;", true },
        { "UInt32 a = 4294967296;", false },
        { "xs[i] = -2147483648;", true },
        { "xs[i] = 4294967296;", false },
        { "xs[i] = -2147483649;", false },
        { "var a = 0;\n a = 5000000000;", false },
        { "var a = 5000000000;", false },
        { "xs[5000000000] = 1;", false },
        { "xs[i] = xs[5000000000];", false },
        { "if (i == 5000000000) { }", false },
        { "while (i == 5000000000) { }", false },
        { "if (true) { } else { xs[i] = 5000000000; }", false },
        { "if (true) { xs[i] = 5000000000; }", false },
        { "while (false) { xs[i] = 5000000000; }", false },
        { "for (j in 5000000000..0) { }", false },
        { "for (j in 0..5000000000) { }", false },
        { "for (j in 0..10 step 5000000000) { }", false },
        { "for (j in 0..1) { xs[i] = 5000000000; }", false },
        { "xs[i] = -(5000000000);", false },
        { "xs[i] = Int(Float(5000000000));", false },
        { "xs[i] = 1 + 5000000000;", false },
        { "xs[i] = 5000000000 + 1;", false },
        { "xs[i] = min(1, 5000000000);", false },
    };

    [Theory]
    [MemberData(nameof(Constants))]
    public void IntegerConstantsBeyond32BitsKeepAKernelOffTheGpu(string statement, bool compatible)
    {
        using GpuRuntime runtime = new();
        CompiledKernel kernel = runtime.Kernel(
            $"fun k(xs: List<Int>) {{ for (i in 0..xs.length) {{ {statement} }} }}", 64);
        Assert.Equal(compatible, kernel.GpuCompatible);
        CompiledKernel prologue = runtime.Kernel(
            "fun k(xs: List<Int>) { var big = 5000000000; for (i in 0..xs.length) { } }", 64);
        Assert.False(prologue.GpuCompatible);
    }

    [Fact]
    public void SixteenListsKeepAKernelOffTheGpu()
    {
        using GpuRuntime runtime = new();
        string Lists(int n) => string.Join(", ", Enumerable.Range(0, n).Select(i => $"l{i}: List<Float32>"));
        Assert.True(runtime.Kernel($"fun k({Lists(15)}) {{ for (i in 0..1) {{ }} }}", 64).GpuCompatible);
        Assert.False(runtime.Kernel($"fun k({Lists(16)}) {{ for (i in 0..1) {{ }} }}", 64).GpuCompatible);
    }
}
