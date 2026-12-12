using System.Globalization;
using System.Runtime.InteropServices;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Tiering;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// FletVm's native tier (<see cref="FletModuleTier"/>, Docs/froglet/tiered-loading.md, "FletVm's native tier"): which
/// functions of a module go into its one library, and that each entry of the built library gives the virtual machine's
/// result, or fails where the machine must run the call itself (a runtime error, a recursion deeper than the guard).
/// </summary>
/// <remarks>The build needs a C compiler; without one the build tests return, as the C backend's own tests do.</remarks>
public sealed class FletModuleTierTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    /// <summary>
    /// Functions that may leave (scalar ones, recursive ones, ones that build lists, maps and objects inside) and
    /// functions that may not (a global, print, a List argument).
    /// </summary>
    private const string ModSource = """
        Int ticks = 0;

        class Counter {
            var total: Int = 0;
            fun add(value: Int) {
                this.total += value;
            }
        }

        fun score(hits: Int, misses: Int): Int {
            return hits * 10 - misses * 3;
        }

        fun mix(x: Float, scale: Float): Float {
            Float acc = 0.5;
            for (i in 0..5) {
                acc = acc * 0.5 + x * scale;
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

        fun depth(n: Int): Int {
            if (n == 0) {
                return 0;
            }
            return depth(n - 1) + 1;
        }

        fun ratio(a: Int, b: Int): Int {
            return a / b;
        }

        fun squares(n: Int): Int {
            List<Int> values = [];
            for (i in 0..n) {
                values.add(i * i);
            }
            Int total = 0;
            for (value in values) {
                total += value;
            }
            return total;
        }

        fun histogram(n: Int): Int {
            Map<Int, Int> counts = {};
            for (i in 0..n) {
                Int key = i % 7;
                if (counts.containsKey(key)) {
                    counts[key] = counts[key] + 1;
                } else {
                    counts[key] = 1;
                }
            }
            return counts[3];
        }

        fun counted(n: Int): Int {
            Counter counter = Counter();
            for (i in 0..n) {
                counter.add(i);
            }
            return counter.total;
        }

        fun tick(n: Int): Int {
            ticks += n;
            return ticks;
        }

        fun shout(n: Int): Int {
            print(n);
            return n;
        }

        fun sum(values: List<Int>): Int {
            Int total = 0;
            for (value in values) {
                total += value;
            }
            return total;
        }
        """;

    /// <summary>The calls each entry is checked with, against the virtual machine.</summary>
    private static readonly (string Function, FletValue[] Arguments)[] Calls =
    [
        ("score", [FletValue.FromInteger(7), FletValue.FromInteger(2)]),
        ("mix", [FletValue.FromFloat(1.25), FletValue.FromFloat(-0.5)]),
        ("isEven", [FletValue.FromInteger(10)]),
        ("isEven", [FletValue.FromInteger(-3)]),
        ("fib", [FletValue.FromInteger(20)]),
        ("depth", [FletValue.FromInteger(100)]),
        ("ratio", [FletValue.FromInteger(17), FletValue.FromInteger(5)]),
        ("squares", [FletValue.FromInteger(1000)]),
        ("histogram", [FletValue.FromInteger(100)]),
        ("counted", [FletValue.FromInteger(50)])
    ];

    [Fact]
    public void Prepare_TakesSelfContainedScalarFunctions_AndRefusesSharedState()
    {
        FletModuleTier.Plan plan = FletModuleTier.Prepare(Compile(), Host);

        string[] native = plan.Entries.Select(entry => entry.Candidate.Name).Order().ToArray();
        Assert.Equal(["counted", "depth", "fib", "histogram", "isEven", "mix", "ratio", "score", "squares"], native);
        Assert.Contains(plan.Refused, refusal => refusal.Name == "tick" && refusal.Reason.Contains("LoadGlobal"));
        Assert.Contains(plan.Refused, refusal => refusal.Name == "shout" && refusal.Reason.Contains("print"));
        Assert.Contains(plan.Refused, refusal => refusal.Name == "sum" && refusal.Reason.Contains("Int, Float or Bool"));
        Assert.NotNull(plan.TranslationUnit);
        Assert.Contains("flet_tier_stack_floor", plan.TranslationUnit);
    }

    [Fact]
    public void Manifest_NamesEachEntryWithItsSignature()
    {
        FletModuleTier.Plan plan = FletModuleTier.Prepare(Compile(), Host);
        string manifest = FletModuleTier.RenderManifest(plan);

        Assert.StartsWith("fletvm-tier 2\n", manifest);
        Assert.Matches(@"\nentry \d+ \d+ II>I score\n", manifest);
        Assert.Matches(@"\nentry \d+ \d+ FF>F mix\n", manifest);
        Assert.Matches(@"\nentry \d+ \d+ I>B isEven\n", manifest);
        Assert.Contains("refused ", manifest);
    }

    [Fact]
    public void Prepare_AlsoWritesTheUnitForThePrebuiltRuntime()
    {
        FletModuleTier.Plan plan = FletModuleTier.Prepare(Compile(), Host);

        Assert.NotNull(plan.LinkedTranslationUnit);
        Assert.Contains("#define FROGLET_STANDALONE 1\n", plan.LinkedTranslationUnit.ReplaceLineEndings("\n"));
        Assert.Contains("#include \"froglet-rt.h\"", plan.LinkedTranslationUnit);
        Assert.DoesNotContain("FROGLET_RT_PRIVATE", plan.LinkedTranslationUnit);
        Assert.DoesNotContain("#include \"froglet-rt.c\"", plan.LinkedTranslationUnit);
        Assert.Contains("flet_tier_stack_floor", plan.LinkedTranslationUnit);
        Assert.Contains("FROGLET_RT_PRIVATE", plan.TranslationUnit);
        Assert.Contains("#include \"froglet-rt.c\"", plan.TranslationUnit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuiltLibrary_EveryEntry_GivesTheVirtualMachinesResult(bool prebuiltRuntime)
    {
        if (FletNativeTier.FindCompiler(null) is null)
            return;
        string directory = Directory.CreateTempSubdirectory("froglet-module-tier").FullName;
        string? runtimeCache = prebuiltRuntime ? Directory.CreateTempSubdirectory("froglet-tier-runtime").FullName : null;
        nint handle = 0;
        try
        {
            BytecodeModule module = Compile();
            FletModuleTier.Plan plan = FletModuleTier.Prepare(module, Host);
            Assert.True(FletModuleTier.TryBuild(plan, directory, null, runtimeCache, out string? failure), failure);
            Assert.True(File.Exists(Path.Combine(directory, FletModuleTier.ManifestFileName)));
            // The prebuilt runtime was used, not the whole unit after it failed.
            string note = Path.Combine(directory, FletModuleTier.PrebuiltFailureFileName);
            Assert.False(File.Exists(note), File.Exists(note) ? File.ReadAllText(note) : "");
            Assert.Equal(prebuiltRuntime, !File.ReadAllText(Path.Combine(directory, "tier.c")).Contains("FROGLET_RT_PRIVATE"));

            handle = NativeLibrary.Load(Path.Combine(directory, FletModuleTier.LibraryFileName));
            Assert.Equal(2, Export<IntResult>(handle, "flet_tier_abi")());
            Assert.Equal(plan.Entries.Count, Export<IntResult>(handle, "flet_tier_count")());
            nint table = Export<TableResult>(handle, "flet_tier_entries")();

            foreach ((string function, FletValue[] arguments) in Calls)
            {
                FletModuleTier.Entry entry = plan.Entries.Single(entry => entry.Candidate.Name == function);
                Assert.Equal(Reference(function, arguments), CallEntry(table, entry, arguments));
            }

            // What fails natively is run by the machine, which reports the error (or, past the stack guard, succeeds).
            FletModuleTier.Entry ratio = plan.Entries.Single(entry => entry.Candidate.Name == "ratio");
            Assert.Equal("failed", CallEntry(table, ratio, [FletValue.FromInteger(1), FletValue.FromInteger(0)]));
            FletModuleTier.Entry depth = plan.Entries.Single(entry => entry.Candidate.Name == "depth");
            Assert.Equal("failed", CallEntry(table, depth, [FletValue.FromInteger(1_000_000)]));
            // The guard leaves the stack as it was: the next call runs natively again.
            Assert.Equal(Reference("depth", [FletValue.FromInteger(500)]),
                CallEntry(table, depth, [FletValue.FromInteger(500)]));

            Export<Release>(handle, "flet_tier_release")();
        }
        finally
        {
            if (handle != 0)
                NativeLibrary.Free(handle);
            DeleteQuietly(directory);
            if (runtimeCache is not null)
                DeleteQuietly(runtimeCache);
        }
    }

    [Fact]
    public void PrebuiltRuntime_IsBuiltOnce_AndAPrecompiledHeaderTheCompilerRefusesIsMadeAgain()
    {
        string? compiler = FletNativeTier.FindCompiler(null, out string version);
        if (compiler is null)
            return;
        string runtimeCache = Directory.CreateTempSubdirectory("froglet-tier-runtime").FullName;
        List<string> directories = [];
        try
        {
            FletModuleTier.Plan plan = FletModuleTier.Prepare(Compile(), Host);
            string Build()
            {
                string directory = Directory.CreateTempSubdirectory("froglet-module-tier").FullName;
                directories.Add(directory);
                Assert.True(FletModuleTier.TryBuild(plan, directory, null, runtimeCache, out string? failure), failure);
                Assert.False(File.Exists(Path.Combine(directory, FletModuleTier.PrebuiltFailureFileName)));
                return directory;
            }

            Build();
            string folder = Assert.Single(Directory.GetDirectories(runtimeCache));
            string objectFile = Path.Combine(folder, "froglet-rt.o");
            string header = Path.Combine(folder, "froglet-rt.pch");
            Assert.True(File.Exists(objectFile));
            Assert.Equal(FletTierRuntime.IsClang(version), File.Exists(header));
            DateTime built = File.GetLastWriteTimeUtc(objectFile);

            Build();
            Assert.Equal(built, File.GetLastWriteTimeUtc(objectFile));
            Assert.Single(Directory.GetDirectories(runtimeCache));
            if (!File.Exists(header))
                return;

            // A header the compiler refuses: the unit builds without it, and the header goes, to be made again.
            File.WriteAllText(header, "not a precompiled header");
            Build();
            Assert.False(File.Exists(header));
            Build();
            Assert.True(File.Exists(header));
            Assert.NotEqual("not a precompiled header".Length, new FileInfo(header).Length);
        }
        finally
        {
            foreach (string directory in directories)
                DeleteQuietly(directory);
            DeleteQuietly(runtimeCache);
        }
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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntResult();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint TableResult();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Release();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EntryFunction(long[] ints, double[] floats, long[] intResult, double[] floatResult);

    private static T Export<T>(nint handle, string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));

    /// <summary>Calls one entry as FletVm's shim does; "failed" when the entry asks the machine to run the call.</summary>
    private static string CallEntry(nint table, FletModuleTier.Entry entry, FletValue[] arguments)
    {
        nint pointer = Marshal.ReadIntPtr(table, entry.Index * IntPtr.Size);
        EntryFunction call = Marshal.GetDelegateForFunctionPointer<EntryFunction>(pointer);
        long[] ints = new long[16];
        double[] floats = new double[16];
        for (int k = 0; k < arguments.Length; k++)
        {
            switch (entry.Candidate.Parameters[k])
            {
                case FletTierValueKind.Float:
                    floats[k] = arguments[k].AsFloat();
                    break;
                case FletTierValueKind.Bool:
                    ints[k] = arguments[k].AsBoolean() ? 1 : 0;
                    break;
                default:
                    ints[k] = arguments[k].AsInteger();
                    break;
            }
        }
        long[] intResult = new long[1];
        double[] floatResult = new double[1];
        if (call(ints, floats, intResult, floatResult) != 0)
            return "failed";
        return entry.Candidate.Return switch
        {
            FletTierValueKind.Float => "ok " + floatResult[0].ToString("R", CultureInfo.InvariantCulture),
            FletTierValueKind.Bool => "ok " + (intResult[0] != 0 ? "true" : "false"),
            FletTierValueKind.Void => "ok null",
            _ => "ok " + intResult[0].ToString(CultureInfo.InvariantCulture)
        };
    }

    /// <summary>The same call on a plain virtual machine.</summary>
    private static string Reference(string function, FletValue[] arguments)
    {
        using FletVirtualMachine machine = new(Compile(), Host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult result = machine.InvokeFunction(function, arguments);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return result.Value.Kind switch
        {
            FletValueKind.Float => "ok " + result.Value.AsFloat().ToString("R", CultureInfo.InvariantCulture),
            FletValueKind.Bool => "ok " + (result.Value.AsBoolean() ? "true" : "false"),
            FletValueKind.Null => "ok null",
            _ => "ok " + result.Value.AsInteger().ToString(CultureInfo.InvariantCulture)
        };
    }

    private static BytecodeModule Compile()
    {
        FletCompilationResult compilation = FletCompilation.Create(ModSource, "mod.flet").Compile(Host);
        Assert.True(compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        return compilation.Module!;
    }
}
