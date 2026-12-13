using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.CMemoryTests;

namespace Froglet.Tests;

/// <summary>
/// The simulated machine of the native runtime, off by default (Docs/froglet/memory.md): a memory quota per world with
/// its pressure mark, injected allocation failures, fuel per tick with the IL tier's Safe semantics, and the device
/// profiles that set all three.
/// </summary>
public sealed class CMemorySimulationTests
{
    // ---- the quota -----------------------------------------------------------------------------------------------

    private const string GrowsUntilRefused = """
        fun kernel(iterations: Int): Int {
            List<String> kept = [];
            Int caught = 0;
            try {
                Int index = 0;
                while (index < iterations) {
                    kept.add("a string long enough to cost something: " + str(index));
                    index += 1;
                }
            } catch (error: Error) {
                if (error.code == "FLET9030") { caught = 1; }
            }
            Int length = kept.length;
            kept.clear();
            return caught * 1000000000 + length;
        }
        """;

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void PastItsQuotaAProgramGetsAnOutOfMemoryItCanCatch(Allocator allocator)
    {
        // A 1 MiB quota: the list of strings outgrows it, the allocation that would pass it fails with FLET9030, the
        // handler catches it (a world with a quota simulates a machine: running out is the thing tested), and the
        // program carries on, with the memory it had, and gives it all back.
        if (Build(GrowsUntilRefused, allocator, MainReporting, config: "config.quota_bytes = 1024u * 1024u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(1000000);
            Assert.StartsWith("ok 1", report.Answer);
            long kept = long.Parse(report.Answer[3..], System.Globalization.CultureInfo.InvariantCulture) - 1000000000;
            Assert.InRange(kept, 1000, 20000);
            Assert.True(report.Value("failed") >= 1, report.Output);
            Assert.InRange(report.Value("peak"), 512 * 1024, 1024 * 1024);
            Assert.Equal(1024 * 1024, report.Value("quota"));
            Assert.Equal(0, report.Leaked);
            Assert.Equal(0, report.Value("drained_bytes"));
        }
    }

    [Fact]
    public void RunningOutIsCaughtOnlyInASimulatedWorld()
    {
        // The virtual machine's rule stands where nothing is simulated: FLET9030 is a .NET OutOfMemoryException
        // there, which no handler sees, and natively a world with neither a quota nor injected failures does the
        // same. A quota, or injected failures, make it catchable; the budget's FLET5001 never is.
        const string source = "fun kernel(iterations: Int): Int { return iterations; }";
        if (Build(source, Allocator.SystemWithSanitizers, """
                FrogletStatus oom = { FROGLET_OUT_OF_MEMORY, "" };
                FrogletStatus fuel = { FROGLET_FUEL_EXHAUSTED, "" };
                FrogletStatus mine = { "FLET5003", "" };
                kernel(n, &status);
                printf("plain oom=%d fuel=%d other5=%d\n", froglet_catchable(&oom), froglet_catchable(&fuel), froglet_catchable(&mine));
                FrogletWorldConfig config;
                memset(&config, 0, sizeof config);
                config.size = sizeof config;
                config.quota_bytes = 1u << 30;
                froglet_world_configure(froglet_world_current(), &config);
                printf("quota oom=%d fuel=%d\n", froglet_catchable(&oom), froglet_catchable(&fuel));
                config.quota_bytes = UINT64_MAX;
                config.fail_at = 1000000u;
                froglet_world_configure(froglet_world_current(), &config);
                printf("faults oom=%d\n", froglet_catchable(&oom));
                """) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(1);
            Assert.Contains("plain oom=0 fuel=0 other5=1", report.Output);
            Assert.Contains("quota oom=1 fuel=0", report.Output);
            Assert.Contains("faults oom=1", report.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ThePressureEventComesOnceTheMarkIsPassed(Allocator allocator)
    {
        // A 4 MiB quota, a mark at 50 %: a list of 200 000 Ints grows to 2 MiB of storage (3 MiB for the moment its
        // storage moves) and crosses the mark once. The host's handler runs at
        // the next safe point (the entry point's return), and std.memory's underPressure() said so inside.
        const string source = """
            include std.memory as memory;
            fun kernel(iterations: Int): Int {
                List<Int> numbers = [];
                Int index = 0;
                Int noticed = 0;
                while (index < iterations) {
                    numbers.add(index);
                    if (index % 1000 == 0 && memory.underPressure()) { noticed += 1; }
                    index += 1;
                }
                return noticed * 10000000 + numbers.length;
            }
            """;
        if (Build(source, allocator, """
                froglet_world_set_pressure_handler(froglet_world_current(), on_pressure, NULL);
                """ + MainReporting, config: "config.quota_bytes = 4u * 1024u * 1024u; config.pressure_percent = 50u;",
                prologue: """
                static void on_pressure(void *context, uint64_t bytes, uint64_t quota) {
                    (void)context;
                    (void)bytes;
                    printf("handler quota=%llu\n", (unsigned long long)quota);
                }
                """) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(200000);
            Assert.Contains("ok 10200000", report.Output);
            Assert.Contains("handler quota=4194304", report.Output);
            Assert.Equal(1, report.Value("pressure"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void UnderPressureTheCyclesGoFirstAndTheHandlerRunsOncePerEvent(Allocator allocator)
    {
        // 30 000 rings (2.4 MB) that only an idle collection would free (gc_idle_only) pass the 50 % mark of a 4 MiB
        // quota: the next safe point collects them before it tells the host, and tells it once — the safe points
        // after it, with nothing new, do not call the handler again.
        if (Build(Rings, allocator, """
                froglet_world_set_pressure_handler(froglet_world_current(), on_pressure, NULL);
                int64_t answer = kernel(n, &status);
                if (status.code != NULL) printf("error %s %s\n", status.code, status.message);
                else printf("ok %lld\n", (long long)answer);
                froglet_world_safe_point();
                froglet_world_safe_point();
                FrogletMemoryStats stats = stats_now();
                printf("events=%llu handler_calls=%d collected=%d peak=%llu\n", (unsigned long long)stats.pressure_events,
                    handler_calls, stats.cycle_cells_freed > 0, (unsigned long long)stats.peak_bytes);
                """, config: IdleCollector + " config.quota_bytes = 4u * 1024u * 1024u; config.pressure_percent = 50u;",
                prologue: StatsNow + "\n" + """
                static int handler_calls = 0;
                static void on_pressure(void *context, uint64_t bytes, uint64_t quota) {
                    (void)context;
                    (void)bytes;
                    (void)quota;
                    handler_calls++;
                }
                """) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(30000);
            Assert.Equal("ok 30000", report.Answer);
            Assert.True(report.Value("events") >= 1, report.Output);
            Assert.Equal(report.Value("events"), report.Value("handler_calls"));
            Assert.Equal(1, report.Value("collected"));
        }
    }

    // ---- injected failures: no path crashes ----------------------------------------------------------------------

    public static TheoryData<string> Programs()
    {
        TheoryData<string> programs = [];
        string root = RepositoryRoot();
        foreach (string file in Directory.GetFiles(Path.Combine(root, "Examples", "Froglet"), "*.flet").Order())
            programs.Add(Path.GetRelativePath(root, file));
        foreach (string file in Directory.GetFiles(Path.Combine(root, "Tools", "FrogletBenchmarks", "Suite", "Kernels"), "*.flet").Order())
            programs.Add(Path.GetRelativePath(root, file));
        return programs;
    }

    [Theory]
    [MemberData(nameof(Programs))]
    public void NoPathCrashesWhenAnAllocationFails(string file)
    {
        // Each program is run once normally, to count its allocations, then with its first 64 allocations failing
        // one at a time, with a sample of the later ones failing, and with failures at random from five seeds. Every
        // run must end in an orderly way: its status is ok or a failure code, AddressSanitizer and UBSan see nothing
        // (no use after free, no double free, no NULL dereference), and once the globals are released and the cycles
        // collected, no cell is left alive.
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), file));
        if (file.Contains("Kernels", StringComparison.Ordinal))
            source = "Int iterationCount = 40;\n" + source;
        BytecodeModule module;
        try
        {
            module = Compile(source);
        }
        catch (Xunit.Sdk.XunitException)
        {
            return; // an example that needs a project or a package: not this test's subject
        }
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        if (!emitted.IsSuccess)
            return; // refused natively: nothing to inject into
        if (BuildEmitted(emitted, Allocator.SystemWithSanitizers, """
                kernel_entry(&status);
                printf("\nstatus=%s\n", status.code != NULL ? status.code : "ok");
                flet_program_release();
                froglet_collect_cycles();
                report_stats("");
                printf("live=%llu\n", (unsigned long long)froglet_live_cells);
                """) is not { } program)
            return;
        using (program)
        {
            Report clean = program.Run(0);
            long allocations = clean.Value("allocations");
            List<Dictionary<string, string>> runs = [];
            for (long at = 1; at <= Math.Min(allocations, 64); at++)
                runs.Add(new() { ["FROGLET_FAIL_ALLOC_AT"] = at.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            for (long at = 65; at <= allocations; at += Math.Max(1, allocations / 24))
                runs.Add(new() { ["FROGLET_FAIL_ALLOC_AT"] = at.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            for (int seed = 1; seed <= 5; seed++)
                runs.Add(new() { ["FROGLET_FAIL_ALLOC_ONE_IN"] = "25", ["FROGLET_FAIL_ALLOC_SEED"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            foreach (Dictionary<string, string> environment in runs)
            {
                string setting = string.Join(" ", environment.Select(pair => pair.Key + "=" + pair.Value));
                Report run = program.Run(0, environment);
                Assert.True(run.Output.Contains("status=", StringComparison.Ordinal), $"{file} with {setting}:\n{run.Output}");
                Assert.DoesNotContain("AddressSanitizer", run.Output);
                Assert.DoesNotContain("runtime error:", run.Output);
                Assert.True(run.Value("live") == 0, $"{file} with {setting} left cells alive:\n{run.Output}");
            }
        }
    }

    // ---- fuel: the IL tier's Safe budget, natively -----------------------------------------------------------------

    private const string VersionedFuelKernel = """
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
            Int round = 0;
            while (round < iterations) {
                Int index = 0;
                while (index < 16) { values[index] = values[index] * 3 % 1000; index += 1; }
                round += 1;
            }
            return values[0] + values[15];
        }
        """;

    public static TheoryData<string, long, long> FuelPrograms() => new()
    {
        // A loop: its back edge is charged the loop's length each time round.
        { """
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) { total += index * 2; index += 1; }
                return total;
            }
            """, 1000, 50000 },
        // Nested loops and calls: entries are charged 1.
        { """
            fun square(value: Int): Int { return value * value; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int outer = 0;
                while (outer < iterations) {
                    Int inner = 0;
                    while (inner < 10) { total += square(inner); inner += 1; }
                    outer += 1;
                }
                return total;
            }
            """, 300, 40000 },
        // Recursion: one charge per call.
        { """
            fun depth(value: Int): Int {
                if (value <= 0) { return 0; }
                return 1 + depth(value - 1);
            }
            fun kernel(iterations: Int): Int { return depth(iterations); }
            """, 500, 300 },
        // A counted loop over a list, which the C backend versions: with the fuel for all of it, the fast copy adds
        // its back edges up and settles once; without, the checked copy runs out where the IL tier does.
        { VersionedFuelKernel, 300, 400000 },
        { VersionedFuelKernel, 300, 30000 },
        // The same, left early by a break: the fast copy settles what it spent on that way out too.
        { """
            fun kernel(iterations: Int): Int {
                List<Int> values = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
                Int total = 0;
                Int round = 0;
                while (round < iterations) {
                    Int index = 0;
                    while (index < 16) {
                        if (values[index] > round % 16) { break; }
                        total += values[index + 0];
                        index += 1;
                    }
                    round += 1;
                }
                return total;
            }
            """, 1000, 200000 },
        // A loop that never ends: the budget is what ends it.
        { """
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (iterations > 0) { index += 1; }
                return index;
            }
            """, 1, 100000 },
    };

    [Theory]
    [MemberData(nameof(FuelPrograms))]
    public void NativeFuelRunsOutWhereTheIlTiersSafeBudgetDoes(string source, long argument, long budget)
    {
        // The same kernel, the same budget, on the IL tier with FletIlBudgetMode.Safe and natively with -DFROGLET_FUEL:
        // both finish with the same answer and the same count spent, or both stop with FLET5001 having spent the same.
        BytecodeModule module = Compile(source);
        FletIlCompilationResult il = new FletIlCompiler(module, options: new FletIlCompilationOptions
        {
            BudgetMode = FletIlBudgetMode.Safe,
            InstructionBudget = budget
        }).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.FailureReason);
        Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
        string expected;
        try
        {
            expected = $"ok {kernel(argument)} spent={il.Function.ExecutedInstructionCount}";
        }
        catch (FletIlInstructionBudgetExceededException exception)
        {
            expected = $"error FLET5001 spent={budget} executed={exception.ExecutedInstructions}";
        }

        if (Build(source, Allocator.SystemWithSanitizers, """
                int64_t answer = kernel(n, &status);
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                froglet_world_stats(froglet_world_current(), &stats);
                if (status.code != NULL) printf("error %s spent=%llu\n", status.code, (unsigned long long)stats.fuel_spent);
                else printf("ok %lld spent=%llu\n", (long long)answer, (unsigned long long)stats.fuel_spent);
                printf("message=%s\n", status.message != NULL ? status.message : "");
                """, extraFlags: ["-DFROGLET_FUEL"], config: $"config.fuel_per_tick = {budget}u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(argument);
            string actual = report.Answer;
            if (expected.StartsWith("error", StringComparison.Ordinal))
            {
                Assert.Equal($"error FLET5001 spent={budget}", actual);
                Assert.Contains($"Instruction budget of {budget} was exceeded.", report.Output);
            }
            else
            {
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void RunningOutOfFuelIsNotCaughtAndTheNextTickStartsFull()
    {
        // A handler around a loop that never ends does not see FLET5001, as on the IL tier; the world is ready for
        // the next tick, which has its whole budget again (the program's second call finishes).
        const string source = """
            fun kernel(iterations: Int): Int {
                Int caught = 0;
                try {
                    Int index = 0;
                    while (iterations > 1000) { index += 1; }
                } catch (error: Error) {
                    caught = 1;
                }
                return caught + iterations;
            }
            """;
        if (Build(source, Allocator.SystemWithSanitizers, """
                int64_t first = kernel(5000, &status);
                printf("first %s %lld\n", status.code != NULL ? status.code : "ok", (long long)first);
                status = FROGLET_OK;
                int64_t second = kernel(7, &status);
                printf("second %s %lld\n", status.code != NULL ? status.code : "ok", (long long)second);
                report_stats("");
                """, extraFlags: ["-DFROGLET_FUEL"], config: "config.fuel_per_tick = 100000u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Contains("first FLET5001", report.Output);
            Assert.Contains("second ok 7", report.Output);
            Assert.Equal(1, report.Value("exhausted"));
        }
    }

    [Fact]
    public void WithoutTheFuelFlagNoCheckIsCompiled()
    {
        // The cost is off entirely without -DFROGLET_FUEL: the emitted C names the charge, and the preprocessor turns
        // every one of them into a constant 0 that the compiler removes — the object has no reference to the slow path.
        const string source = """
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) { total += index; index += 1; }
                return total;
            }
            """;
        BytecodeModule module = Compile(source);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.Contains("FROGLET_FUEL_SPENT(1)", emitted.Source);
        Assert.Contains("FROGLET_FUEL_SPENT(", emitted.Source!.Replace("FROGLET_FUEL_SPENT(1)", "", StringComparison.Ordinal));
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        string work = Directory.CreateTempSubdirectory("froglet-fuel-off").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "unit.c"), emitted.Source);
            foreach (bool fuel in (bool[])[false, true])
            {
                string objectFile = Path.Combine(work, fuel ? "on.o" : "off.o");
                (int exitCode, _, string error) = BoundedProcess.Run(compiler,
                    ["-std=c11", "-O2", "-c", .. (fuel ? new[] { "-DFROGLET_FUEL" } : Array.Empty<string>()), "-I", work, Path.Combine(work, "unit.c"), "-o", objectFile], work);
                Assert.True(exitCode == 0, error);
                (_, string symbols, _) = BoundedProcess.Run("nm", [objectFile], work);
                Assert.Equal(fuel, symbols.Contains("froglet_fuel_out", StringComparison.Ordinal));
            }
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // ---- device profiles -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("phone-low", 16L * 1024 * 1024, 2000000L)]
    [InlineData("phone", 64L * 1024 * 1024, 10000000L)]
    [InlineData("desktop", 0L, 0L)]
    [InlineData("no-such-profile", 0L, 0L)]
    public void ADeviceProfileSetsTheQuotaAndTheFuel(string profile, long quota, long fuel)
    {
        const string source = "fun kernel(iterations: Int): Int { return iterations + 1; }";
        if (Build(source, Allocator.SystemWithSanitizers, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                froglet_world_stats(froglet_world_current(), &stats);
                printf("quota=%llu fuel=%llu\n", (unsigned long long)stats.quota_bytes, (unsigned long long)stats.fuel_per_tick);
                """, extraFlags: ["-DFROGLET_FUEL"]) is not { } program)
            return;
        using (program)
        {
            Report byProfile = program.Run(41, new() { ["FROGLET_DEVICE_PROFILE"] = profile });
            Assert.Equal("ok 42", byProfile.Answer);
            Assert.Equal(quota, byProfile.Value("quota"));
            Assert.Equal(fuel, byProfile.Value("fuel"));
            // The environment's own setting wins over the profile's; 0 is off.
            Report overridden = program.Run(41, new() { ["FROGLET_DEVICE_PROFILE"] = profile, ["FROGLET_MEMORY_QUOTA"] = "3M" });
            Assert.Equal(3 * 1024 * 1024, overridden.Value("quota"));
        }
    }

    [Fact]
    public void TheSlowdownMakesATickLastLonger()
    {
        // The same kernel with no slowdown and with 400 %: the second takes several times as long, by a busy wait
        // after each tick (a slower machine is busy too).
        const string source = """
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) { total += index % 7; index += 1; }
                return total;
            }
            """;
        if (Build(source, Allocator.SystemWithSanitizers, """
                int64_t answer = 0;
                for (int round = 0; round < 20; round++) answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                """, extraFlags: ["-DFROGLET_FUEL"]) is not { } program)
            return;
        using (program)
        {
            System.Diagnostics.Stopwatch normal = System.Diagnostics.Stopwatch.StartNew();
            program.Run(2000000);
            normal.Stop();
            System.Diagnostics.Stopwatch slow = System.Diagnostics.Stopwatch.StartNew();
            program.Run(2000000, new() { ["FROGLET_SLOWDOWN"] = "400" });
            slow.Stop();
            Assert.True(slow.Elapsed > normal.Elapsed * 2, $"{normal.Elapsed} without, {slow.Elapsed} with 400 %");
        }
    }

    // ---- std.memory on every backend -----------------------------------------------------------------------------

    [Fact]
    public void StdMemoryCollectFreesCyclesNativelyAndIsHarmlessOnTheVirtualMachine()
    {
        const string source = """
            include std.memory as memory;
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                Int freed = memory.collect();
                Int waiting = memory.collectFor(1000);
                Int answer = 0;
                if (freed > 0) { answer += 10; }
                if (waiting == 0) { answer += 1; }
                if (memory.bytes() != 0) { answer += 100; }
                return answer;
            }
            """;
        BytecodeModule module = Compile(source);
        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult setup = machine.Execute();
        Assert.True(setup.IsSuccess, setup.Error?.ToString());
        FletExecutionResult vm = machine.InvokeFunction("kernel", new[] { FletValue.FromInteger(100) });
        Assert.True(vm.IsSuccess, vm.Error?.ToString());
        Assert.Equal(101, vm.Value.AsInteger()); // nothing counted as freed, nothing waiting, managed bytes measured
        if (Build(source, Allocator.SystemWithSanitizers, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(100);
            Assert.Equal("ok 111", report.Answer);
            Assert.Equal(0, report.Leaked);
        }
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    internal static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root was not found.");
    }
}
