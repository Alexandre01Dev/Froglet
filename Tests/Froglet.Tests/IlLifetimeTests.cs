using System.Runtime.CompilerServices;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// How long the code the IL tier generates lives: exactly as long as something can still call it.
/// </summary>
/// <remarks>
/// The generated assembly is collectible, and the registry that the generated code calls back into is a static,
/// so the two failure modes are opposite: a registry that holds the generated methods strongly keeps every
/// compiled module alive forever, and one that holds them weakly with nothing else holding them loses them at
/// the first collection while a delegate can still call the code. Each test forces collections between the
/// step that compiles and the step that observes.
/// </remarks>
public sealed class IlLifetimeTests
{
    private const string ClassMethodSource = """
        class Counter {
            var value: Int = 0;

            fun add(amount: Int): Int {
                this.value = this.value + amount;
                return this.value;
            }
        }

        fun kernel(iterations: Int): Int {
            Counter counter = Counter();
            Int index = 0;
            while (index < iterations) {
                counter.add(index);
                index += 1;
            }
            return counter.value;
        }
        """;

    private const string FunctionValueSource = """
        fun apply(f: fun(Int): Int, value: Int): Int {
            return f(value);
        }

        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Int bias = index % 5;
                total += apply(fun(x: Int): Int => x + bias, index);
                index += 1;
            }
            return total;
        }
        """;

    /// <summary>
    /// A host that keeps only the delegate — the usual way to call a compiled kernel — must still reach the
    /// methods generated for a class. They used to be held only weakly, so this failed with FLET2404.
    /// </summary>
    [Fact]
    public void Delegate_KeepsGeneratedClassMethodsAliveAcrossCollections()
    {
        Func<long, long> kernel = CompileDelegateOnly(ClassMethodSource);

        CollectFully();

        Assert.Equal(45, kernel(10));
    }

    /// <summary>The same for a function value, which used to fail with FLET2028.</summary>
    [Fact]
    public void Delegate_KeepsGeneratedFunctionValuesAliveAcrossCollections()
    {
        Func<long, long> kernel = CompileDelegateOnly(FunctionValueSource);

        CollectFully();

        Assert.Equal(65, kernel(10));
    }

    /// <summary>
    /// The other half of the contract: once nothing can call the code, the collectible assembly is collected.
    /// Holding the method table strongly from the static registry would keep it forever.
    /// </summary>
    [Fact]
    public void GeneratedCode_IsCollectedOnceNothingCanCallIt()
    {
        WeakReference generatedType = CompileAndRunThenForget(ClassMethodSource);

        for (int attempt = 0; attempt < 20 && generatedType.IsAlive; attempt++)
            CollectFully();

        Assert.False(generatedType.IsAlive, "The generated assembly outlived every reference to its code.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<long, long> CompileDelegateOnly(string source) =>
        // Only the delegate leaves this frame: the compiled function and the compilation results do not.
        CompileKernel(source).CreateDelegate<Func<long, long>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CompileAndRunThenForget(string source)
    {
        Func<long, long> kernel = CompileKernel(source).CreateDelegate<Func<long, long>>();
        Assert.Equal(45, kernel(10));
        return new WeakReference(kernel.Method.DeclaringType);
    }

    private static FletIlCompiledFunction CompileKernel(string source)
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "il-lifetime.flet").Compile(host);
        Assert.True(
            compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.FailureReason);
        return il.Function!;
    }

    private static void CollectFully()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
