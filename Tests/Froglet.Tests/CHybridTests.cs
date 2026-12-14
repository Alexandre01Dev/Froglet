using Froglet.Bytecode;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Hybrid mode's side of the C backend (FletCHybrid.cs, Docs/froglet/hybrid.md): the JIT program FletVm writes is read
/// back, and the functions it names that are scalar and have a loop get a wrapper in front of their unchanged body.
/// The runtime itself is exercised by <c>frog run --native --hybrid</c> and the suite's hybrid column.
/// </summary>
public sealed class CHybridTests
{
    private const string Source = """
        fun step(x: Int): Int {
            return x * 3 + 1;
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += step(index) % 7;
                index += 1;
            }
            return checksum;
        }
        """;

    private static int IdOf(BytecodeModule module, string name) =>
        module.Functions.Select((function, id) => (function, id)).Single(pair => pair.function.Name == name).id;

    private static FletCHybridPlan Plan(BytecodeModule module) => new(
        [1, 0, module.Functions.Count], [0.5], 11,
        [new FletCHybridFunction(IdOf(module, "step"), "step", Scalar: true, Loop: false),
            new FletCHybridFunction(IdOf(module, "kernel"), "kernel", Scalar: true, Loop: true)]);

    [Fact]
    public void ReadsTheProgramFletVmWrites()
    {
        FletCHybridPlan plan = FletCHybridPlan.Parse("""
            fletjit 1
            record 11
            fn 0 fib 1 0
            fn 1 kernel 1 1
            program 5
            1 2 2
            0 0
            floats 2
            0.5
            -1E+300
            """);
        Assert.Equal(11, plan.RecordWidth);
        Assert.Equal([1L, 2, 2, 0, 0], plan.Program);
        Assert.Equal([0.5, -1e300], plan.Floats);
        Assert.Equal(new FletCHybridFunction(1, "kernel", true, true), plan.Functions[1]);
        Assert.Throws<FormatException>(() => FletCHybridPlan.Parse("fletjit 2\n"));
    }

    [Fact]
    public void HooksOnlyTheScalarFunctionsWithALoop()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        string plain = new FletCCompiler(module).CompileFunction("kernel").Source!;
        FletCCompilationResult hybrid = new FletCCompiler(module) { Hybrid = Plan(module) }.CompileFunction("kernel");
        Assert.True(hybrid.IsSuccess);
        string source = hybrid.Source!;
        string kernel = CTypeNames.FunctionName("kernel", IdOf(module, "kernel"));
        string step = CTypeNames.FunctionName("step", IdOf(module, "step"));

        Assert.DoesNotContain("hybrid", plain, StringComparison.Ordinal);
        Assert.Contains("#include \"froglet-hybrid.h\"", source, StringComparison.Ordinal);
        Assert.Contains("static int32_t froglet_hybrid_state[1];", source, StringComparison.Ordinal);
        Assert.Contains($" {kernel}__native(int64_t v0, FrogletStatus *status)", source, StringComparison.Ordinal);
        Assert.Contains($"{kernel}__hythunk", source, StringComparison.Ordinal);
        Assert.Contains("froglet_hybrid_call(&froglet_hybrid_module, 0,", source, StringComparison.Ordinal);
        // The entry keeps its name: the wrapper is what callers and the harness call.
        Assert.Equal(kernel, hybrid.EntryPointName);
        // No loop, no hook: its calls stay plain C calls, inlined as before.
        Assert.DoesNotContain($"{step}__native", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AProfileKeepsAFunctionThatStayedNativeUnhooked()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        FletCHybridPlan plan = Plan(module) with
        {
            StayNative = FletCHybridPlan.NativeInProfile("# froglet hybrid profile 1\nfn kernel flet_kernel__native native calls=9\n")
        };
        string source = new FletCCompiler(module) { Hybrid = plan }.CompileFunction("kernel").Source!;
        Assert.DoesNotContain("froglet-hybrid.h", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReuseMatchesTheMeasuredFunctionId()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        FletCHybridPlan plan = Plan(module) with { StayNativeIds = new HashSet<int> { IdOf(module, "step") } };
        string source = new FletCCompiler(module) { Hybrid = plan }.CompileFunction("kernel").Source!;
        Assert.Contains("froglet-hybrid.h", source, StringComparison.Ordinal);
        plan = plan with { StayNativeIds = new HashSet<int> { IdOf(module, "kernel") } };
        source = new FletCCompiler(module) { Hybrid = plan }.CompileFunction("kernel").Source!;
        Assert.DoesNotContain("froglet-hybrid.h", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsTheSectionsOfFletLlvmsFunctionMode()
    {
        IReadOnlyDictionary<int, string> sections = FletCHybridPlan.ParseLlvmFunctions(
            "; fletllvm-refused id=0 main: it prints.\r\n" +
            "; fletllvm-function id=2 root=@\"fl.2.kernel\"\r\n" +
            "define i64 @\"fl.2.kernel\"(i64 %a) {\r\n  ret i64 %a\r\n}\r\n" +
            "; fletllvm-end\r\n" +
            "; fletllvm-function id=3 root=@\"fl.3.cut\"\n" +
            "define i64 @\"fl.3.cut\"() {\n");
        // Function 0 was refused, function 3 has no end: only function 2 has a module, its header line included.
        Assert.Equal([2], sections.Keys);
        Assert.StartsWith("; fletllvm-function id=2 root=@\"fl.2.kernel\"\n", sections[2], StringComparison.Ordinal);
        Assert.EndsWith("}\n", sections[2], StringComparison.Ordinal);
    }

    [Fact]
    public void TheLlvmTierCarriesTheIrOfEachHookedFunction()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        FletCHybridPlan plan = Plan(module) with
        {
            LlvmIr = new Dictionary<int, string> { [IdOf(module, "kernel")] = "; fletllvm-function id=1 root=@\"k\"\n" }
        };
        string source = new FletCCompiler(module) { Hybrid = plan }.CompileFunction("kernel").Source!;
        Assert.Contains("froglet_hybrid_llvm[1] = {", source, StringComparison.Ordinal);
        Assert.Contains("fletllvm-function id=1", source, StringComparison.Ordinal);
        Assert.Contains("froglet_hybrid_llvm};", source, StringComparison.Ordinal);

        string without = new FletCCompiler(module) { Hybrid = Plan(module) }.CompileFunction("kernel").Source!;
        Assert.DoesNotContain("froglet_hybrid_llvm", without, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyAFunctionWithALoopIsWorthForwarding()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        Assert.True(FletCHybridPlan.HasLoop(module, IdOf(module, "kernel")));
        Assert.False(FletCHybridPlan.HasLoop(module, IdOf(module, "step")));
        Assert.False(FletCHybridPlan.HasLoop(module, module.Functions.Count));
    }

    [Fact]
    public void AnLlvmBuildForwardsTheFunctionsFletLlvmCompiled()
    {
        BytecodeModule module = CBackendTests.Compile(Source);
        int kernel = IdOf(module, "kernel");
        FletCHybridPlan plan = FletCHybridPlan.Empty with
        {
            LlvmAot = new Dictionary<int, string> { [kernel] = $"fletllvm_aot_{kernel}" }
        };
        FletCCompilationResult result = new FletCCompiler(module) { Hybrid = plan }.CompileFunction("kernel");
        Assert.True(result.IsSuccess);
        string source = result.Source!;
        string name = CTypeNames.FunctionName("kernel", kernel);
        Assert.Contains($"extern int64_t fletllvm_aot_{kernel}(int64_t ", source, StringComparison.Ordinal);
        Assert.Contains($"return fletllvm_aot_{kernel}(", source, StringComparison.Ordinal);
        Assert.Contains($" {name}(int64_t ", source, StringComparison.Ordinal);
        // Nothing hooked: no runtime, no state.
        Assert.DoesNotContain("froglet_hybrid_state", source, StringComparison.Ordinal);
    }
}
