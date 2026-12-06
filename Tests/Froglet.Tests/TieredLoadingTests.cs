using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Tiering;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Tiered loading (Docs/froglet/tiered-loading.md): a module starts on the virtual machine and its hot pure functions
/// move to IL or native code at a call boundary. Each tier is checked for the three things the design promises: the
/// swap happens, the results are the virtual machine's before and after it, and unloading leaves nothing loaded.
/// </summary>
/// <remarks>
/// The native tests need a C compiler and are skipped (they return) without one, as the C backend's own tests are:
/// the PC that develops Froglet has none, the agents VM does.
/// </remarks>
public sealed class TieredLoadingTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    /// <summary>A mod: pure scalar functions (Int, Float, Bool, recursion, failures) and one that is not pure.</summary>
    private const string ModSource = """
        Int ticks = 0;

        fun score(hits: Int, misses: Int): Int {
            return hits * 10 - misses * 3;
        }

        fun mix(x: Float, scale: Float): Float {
            Float acc = 0.5;
            Int i = 0;
            while (i < 5) {
                acc = acc * 0.5 + x * scale;
                i += 1;
            }
            return acc;
        }

        fun isEven(n: Int): Bool {
            return n % 2 == 0;
        }

        fun fib(n: Int): Int {
            if (n < 2) {
                return n;
            }
            return fib(n - 1) + fib(n - 2);
        }

        fun ratio(a: Int, b: Int): Int {
            return a / b;
        }

        fun spin(start: Int): Int {
            Int i = start;
            while (i >= 0) {
                i += 1;
            }
            return i;
        }

        fun tick(n: Int): Int {
            Int total = 0;
            Int i = 0;
            while (i < n) {
                total += score(i, 3);
                if (isEven(i)) {
                    total += 1;
                }
                i += 1;
            }
            return total;
        }

        fun counted(n: Int): Int {
            ticks += 1;
            return n + ticks;
        }
        """;

    /// <summary>The calls every result test makes, in order: successes, a division by zero, an overflow.</summary>
    private static readonly (string Function, FletValue[] Arguments)[] Calls =
    [
        ("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)]),
        ("score", [FletValue.FromInteger(-40), FletValue.FromInteger(11)]),
        ("mix", [FletValue.FromFloat(1.5), FletValue.FromFloat(2.0)]),
        ("mix", [FletValue.FromFloat(-0.1), FletValue.FromFloat(3.25)]),
        ("isEven", [FletValue.FromInteger(10)]),
        ("isEven", [FletValue.FromInteger(-7)]),
        ("fib", [FletValue.FromInteger(15)]),
        ("ratio", [FletValue.FromInteger(7), FletValue.FromInteger(2)]),
        ("ratio", [FletValue.FromInteger(1), FletValue.FromInteger(0)]),
        ("score", [FletValue.FromInteger(long.MaxValue), FletValue.FromInteger(0)]),
        ("tick", [FletValue.FromInteger(200)]),
        ("counted", [FletValue.FromInteger(5)])
    ];

    // ───── The IL tier ─────

    [Fact]
    public void Il_HotFunctionCalledFromBytecode_IsSwappedAtTheNextCall()
    {
        using FletTieredModule module = Load(new FletTieringOptions
        {
            Target = FletTierTarget.Il, CallThreshold = 10, CompileInBackground = false
        });

        // tick calls score 50 times: the 10th call compiles it, the 11th and later run the IL.
        FletExecutionResult result = module.InvokeFunction("tick", [FletValue.FromInteger(50)]);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(ReferenceResult("tick", FletValue.FromInteger(50)), Render(result));
        FletTierState score = module.Describe("score")!;
        Assert.Equal(FletTier.Il, score.Tier);
        Assert.Equal(10, score.CallCount); // counting stops once the compiled code takes the calls
        Assert.NotNull(FletIlTier.EntryOf(module.GetCode("score")));
    }

    [Fact]
    public void Il_HotFunctionCalledByTheHost_IsSwappedAtTheNextCall()
    {
        using FletTieredModule module = Load(new FletTieringOptions
        {
            Target = FletTierTarget.Il, CallThreshold = 3, CompileInBackground = false
        });

        for (int call = 0; call < 3; call++)
        {
            Assert.Equal(FletTier.VirtualMachine, module.Describe("score")!.Tier);
            Assert.Equal("ok 64", Render(module.InvokeFunction("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)])));
        }

        Assert.Equal(FletTier.Il, module.Describe("score")!.Tier);
        Assert.Equal("ok 64", Render(module.InvokeFunction("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)])));
        Assert.Equal(3, module.Describe("score")!.CallCount);
    }

    [Fact]
    public void Il_CompilesInTheBackground_WhileTheVirtualMachineKeepsRunning()
    {
        using FletTieredModule module = Load(new FletTieringOptions { Target = FletTierTarget.Il, CallThreshold = 5 });

        for (int call = 0; call < 5; call++)
            Assert.Equal("ok 64", Render(module.InvokeFunction("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)])));
        module.WaitForCompilations(TimeSpan.FromSeconds(30));

        Assert.Equal(FletTier.Il, module.Describe("score")!.Tier);
        Assert.Equal("ok 64", Render(module.InvokeFunction("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)])));
    }

    [Fact]
    public void Il_ResultsAndErrors_AreTheVirtualMachines_BeforeAndAfterTheSwap()
    {
        using FletTieredModule module = Load(new FletTieringOptions
        {
            Target = FletTierTarget.Il, CallThreshold = 1, CompileInBackground = false
        });

        // Each round runs every call: the first round on the VM (each call makes its function hot), the others on IL.
        AssertSameAsVirtualMachine(module, rounds: 3);

        foreach (string function in (string[])["score", "mix", "isEven", "fib", "ratio", "tick"])
            Assert.Equal(FletTier.Il, module.Describe(function)!.Tier);
        FletTierState counted = module.Describe("counted")!;
        Assert.Equal(FletTier.VirtualMachine, counted.Tier);
        Assert.False(counted.IsCandidate);
        Assert.Contains("Global", counted.Reason);
    }

    [Fact]
    public void Il_CodeThatRunsOutOfBudget_FailsAsTheVirtualMachineDoes()
    {
        using FletTieredModule module = Load(new FletTieringOptions
        {
            Target = FletTierTarget.Il, CallThreshold = 1, CompileInBackground = false
        });
        FletExecutionOptions budget = new() { InstructionBudget = 20_000 };

        string expected = ReferenceResult("spin", [FletValue.FromInteger(0)], budget);
        Assert.StartsWith("error ", expected);
        Assert.Contains("FLET5001", expected);
        for (int call = 0; call < 3; call++)
            Assert.Equal(expected, Render(module.InvokeFunction("spin", [FletValue.FromInteger(0)], budget)));
        Assert.Equal(FletTier.Il, module.Describe("spin")!.Tier);
    }

    [Fact]
    public void Il_UnloadingTheModule_LetsTheCollectibleAssemblyGo()
    {
        WeakReference generatedType = LoadSwapAndUnload();

        for (int attempt = 0; attempt < 20 && generatedType.IsAlive; attempt++)
            CollectFully();

        Assert.False(generatedType.IsAlive, "The IL tier's assembly outlived the module that loaded it.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadSwapAndUnload()
    {
        FletTieredModule module = Load(new FletTieringOptions
        {
            Target = FletTierTarget.Il, CallThreshold = 1, CompileInBackground = false
        });
        module.InvokeFunction("tick", [FletValue.FromInteger(20)]);
        MethodInfo method = FletIlTier.EntryOf(module.GetCode("score"))!;
        Assert.True(method.DeclaringType!.Assembly.IsCollectible);
        WeakReference generatedType = new(method.DeclaringType);
        module.Dispose();
        Assert.Null(module.GetCode("score"));
        return generatedType;
    }

    /// <summary>
    /// Tiered loading does not depend on the C# compiler: a tier compiler of another kind — here one that writes the IL
    /// of <c>score</c> itself with an ILGenerator, as a small loader behind the self-hosted compiler would — is
    /// counted, swapped in and unloaded the same way.
    /// </summary>
    [Fact]
    public void Il_ACompilerOtherThanTheCSharpOne_IsSwappedAndUnloadedTheSameWay()
    {
        WeakReference generatedType = LoadWithHandWrittenCompilerThenUnload();

        for (int attempt = 0; attempt < 20 && generatedType.IsAlive; attempt++)
            CollectFully();

        Assert.False(generatedType.IsAlive, "The hand-written compiler's assembly outlived the module.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadWithHandWrittenCompilerThenUnload()
    {
        HandWrittenScoreCompiler compiler = new();
        FletTieredModule module = Load(new FletTieringOptions
        {
            Compiler = compiler, CallThreshold = 2, CompileInBackground = false
        });

        string expected = ReferenceResult("tick", FletValue.FromInteger(30));
        Assert.Equal(expected, Render(module.InvokeFunction("tick", [FletValue.FromInteger(30)])));
        Assert.Equal(FletTier.Il, module.Describe("score")!.Tier);
        Assert.Equal(2, module.Describe("score")!.CallCount);
        Assert.Contains("hand-written", module.Describe("isEven")!.Reason);
        Assert.True(compiler.Calls >= 1);

        MethodInfo method = FletIlTier.EntryOf(module.GetCode("score"))!;
        WeakReference generatedType = new(method.DeclaringType);
        module.Dispose();
        return generatedType;
    }

    /// <summary>A tier compiler that knows one function, <c>score</c>, and writes its IL by hand.</summary>
    private sealed class HandWrittenScoreCompiler : IFletTierCompiler
    {
        public int Calls;

        public FletTier Tier => FletTier.Il;

        public FletTierArtifact? TryCompile(FletTierRequest request, out string? failure)
        {
            Interlocked.Increment(ref Calls);
            failure = null;
            if (request.Candidate.Name != "score")
            {
                failure = "The hand-written compiler only knows score.";
                return null;
            }
            System.Reflection.Emit.AssemblyBuilder assembly = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("TieredLoadingTests.HandWritten"), System.Reflection.Emit.AssemblyBuilderAccess.RunAndCollect);
            System.Reflection.Emit.TypeBuilder type = assembly.DefineDynamicModule("HandWritten")
                .DefineType("Score", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            System.Reflection.Emit.MethodBuilder method = type.DefineMethod("score",
                MethodAttributes.Public | MethodAttributes.Static, typeof(long), [typeof(long), typeof(long)]);
            System.Reflection.Emit.ILGenerator il = method.GetILGenerator();
            // hits * 10 - misses * 3, with Froglet's overflow checks.
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
            il.Emit(System.Reflection.Emit.OpCodes.Ldc_I8, 10L);
            il.Emit(System.Reflection.Emit.OpCodes.Mul_Ovf);
            il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
            il.Emit(System.Reflection.Emit.OpCodes.Ldc_I8, 3L);
            il.Emit(System.Reflection.Emit.OpCodes.Mul_Ovf);
            il.Emit(System.Reflection.Emit.OpCodes.Sub_Ovf);
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            return new FletIlTierArtifact(type.CreateType()!.GetMethod("score")!);
        }
    }

    // ───── The native tier ─────

    [Fact]
    public void Native_HotFunction_IsSwappedAtTheNextCall_WithTheVirtualMachinesResults()
    {
        if (FletNativeTier.FindCompiler(null) is null)
            return;
        string cache = Directory.CreateTempSubdirectory("froglet-native-tier").FullName;
        try
        {
            using FletTieredModule module = Load(new FletTieringOptions
            {
                Target = FletTierTarget.Native, CallThreshold = 1, CompileInBackground = false,
                NativeCacheDirectory = cache
            });

            AssertSameAsVirtualMachine(module, rounds: 3);

            foreach (string function in (string[])["score", "mix", "isEven", "ratio", "tick"])
                Assert.True(FletTier.Native == module.Describe(function)!.Tier, module.Describe(function)!.ToString());
            // Recursion stays on the VM natively: native frames live on the C stack.
            FletTierState fib = module.Describe("fib")!;
            Assert.Equal(FletTier.VirtualMachine, fib.Tier);
            Assert.Contains("recursive", fib.Reason);
        }
        finally
        {
            DeleteQuietly(cache);
        }
    }

    [Fact]
    public void Native_CodeThatRunsOutOfFuel_FailsAsTheVirtualMachineDoes()
    {
        if (FletNativeTier.FindCompiler(null) is null)
            return;
        string cache = Directory.CreateTempSubdirectory("froglet-native-tier").FullName;
        try
        {
            using FletTieredModule module = Load(new FletTieringOptions
            {
                Target = FletTierTarget.Native, CallThreshold = 1, CompileInBackground = false,
                NativeCacheDirectory = cache
            });
            FletExecutionOptions budget = new() { InstructionBudget = 20_000 };

            string expected = ReferenceResult("spin", [FletValue.FromInteger(0)], budget);
            for (int call = 0; call < 3; call++)
                Assert.Equal(expected, Render(module.InvokeFunction("spin", [FletValue.FromInteger(0)], budget)));
            Assert.True(FletTier.Native == module.Describe("spin")!.Tier, module.Describe("spin")!.ToString());
        }
        finally
        {
            DeleteQuietly(cache);
        }
    }

    [Fact]
    public void Native_UnloadingTheModule_UnloadsItsLibraries()
    {
        if (FletNativeTier.FindCompiler(null) is null || !(OperatingSystem.IsLinux() || OperatingSystem.IsWindows()))
            return;
        string cache = Directory.CreateTempSubdirectory("froglet-native-tier").FullName;
        try
        {
            FletTieredModule module = Load(new FletTieringOptions
            {
                Target = FletTierTarget.Native, CallThreshold = 1, CompileInBackground = false,
                NativeCacheDirectory = cache
            });
            module.InvokeFunction("tick", [FletValue.FromInteger(20)]);
            module.InvokeFunction("tick", [FletValue.FromInteger(20)]);
            string[] libraries = [.. ((string[])["tick", "score", "isEven"])
                .Select(function => FletNativeTier.LibraryPathOf(module.GetCode(function)))
                .OfType<string>()];
            Assert.True(libraries.Length == 3, string.Join(Environment.NewLine, module.Functions));
            Assert.All(libraries, library => Assert.True(IsLoaded(library), $"{library} is not loaded"));

            module.Dispose();

            Assert.All(libraries, library => Assert.False(IsLoaded(library), $"{library} is still loaded"));
        }
        finally
        {
            DeleteQuietly(cache);
        }
    }

    // ───── Helpers ─────

    private static FletTieredModule Load(FletTieringOptions options)
    {
        FletTieredModule module = new(Compile(), Host, options);
        FletExecutionResult initialized = module.Initialize();
        Assert.True(initialized.IsSuccess, initialized.Error?.ToString());
        return module;
    }

    private static BytecodeModule Compile()
    {
        FletCompilationResult compilation = FletCompilation.Create(ModSource, "mod.flet").Compile(Host);
        Assert.True(compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        return compilation.Module!;
    }

    /// <summary>
    /// Runs <see cref="Calls"/> <paramref name="rounds"/> times on the tiered module and on a plain virtual machine side by
    /// side, so state a call leaves (the impure <c>counted</c>) is the same on both, and compares every result.
    /// </summary>
    private static void AssertSameAsVirtualMachine(FletTieredModule module, int rounds)
    {
        using FletVirtualMachine reference = new(Compile(), Host);
        Assert.True(reference.Execute().IsSuccess);
        for (int round = 0; round < rounds; round++)
        {
            foreach ((string function, FletValue[] arguments) in Calls)
            {
                Assert.Equal(Render(reference.InvokeFunction(function, arguments)),
                    Render(module.InvokeFunction(function, arguments)));
            }
        }
    }

    /// <summary>The same call on a plain virtual machine that never moves anything, over the same calls before it.</summary>
    private static string ReferenceResult(string function, FletValue[] arguments, FletExecutionOptions? options = null)
    {
        using FletVirtualMachine machine = new(Compile(), Host);
        Assert.True(machine.Execute().IsSuccess);
        return Render(machine.InvokeFunction(function, arguments, options));
    }

    private static string ReferenceResult(string function, FletValue argument) => ReferenceResult(function, [argument]);

    /// <summary>A result as a string: the value with its kind, or the whole error, its code, message and span.</summary>
    private static string Render(FletExecutionResult result) => result.IsSuccess
        ? $"ok {(result.Value.Kind == FletValueKind.Float ? result.Value.AsFloat().ToString("R", System.Globalization.CultureInfo.InvariantCulture) : result.Value.ToString())}"
        : $"error {result.Error}";

    private static bool IsLoaded(string library)
    {
        if (OperatingSystem.IsLinux())
            return File.ReadAllText("/proc/self/maps").Contains(Path.GetFullPath(library), StringComparison.Ordinal);
        return GetModuleHandleW(Path.GetFullPath(library)) != 0;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string moduleName);

    private static void CollectFully()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary folder is not a test failure.
        }
    }
}
