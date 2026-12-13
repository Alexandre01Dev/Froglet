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
}
