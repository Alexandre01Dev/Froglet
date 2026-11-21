using System.Reflection;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Regression tests for the gaps the core.ecs and native-collections work found in the native backend: each program
/// runs on the virtual machine, on typed IL and natively (ASan/UBSan, -Werror, every cell accounted for), and all
/// three must print the same lines and end the same way.
/// </summary>
public sealed partial class CBackendTests
{
    // ───────────── a discarded result, a local never read: -Werror must not reject correct Froglet ─────────────

    [Fact]
    public void ADiscardedBoolFromAMethodTableCallAndLocalsNeverReadBuildWithWerror() => AssertTiersAgree("""
        class Base {
            Int count;
            init() { this.count = 0; }
            fun grow(n: Int): Void { }
            fun attach(n: Int): Bool {
                if (n > 5) { return false; }
                this.count += n;
                this.grow(n);
                return n > 2;
            }
        }
        class Child extends Base {
            List<Int> items;
            init() { this.items = List<Int>(); }
            override fun grow(n: Int): Void { this.items.add(n); }
            // Every call below is a statement: the Bool each returns is dropped, through the method table.
            fun work(k: Int): Int {
                this.attach(3);
                this.attach(k);
                return this.count * 10 + this.items.length;
            }
        }
        fun unread(n: Int): Int {
            Int unused = n * 2;
            Int seen = 0;
            List<Int> values = [1, 2, 3];
            for (row in values) { seen += 1; }
            for (i in 0..n) { seen += 1; }
            values.removeAt(0);
            return seen;
        }
        var child = Child();
        print(child.work(4), unread(3));
        Base base = child;
        print(base.attach(1), child.count);
        """);

    // ───────────── a record holding a String: its Int, Bool and String fields keep their types ─────────────

    [Fact]
    public void FieldsOfARecordHeldUniformlyAreTypedByTheirContracts()
    {
        const string source = """
            record Road { to: String, minutes: Int, open: Bool }
            Map<String, List<Road>> roads = {
                home: [Road(to: "bakery", minutes: 4, open: true), Road(to: "park", minutes: 2, open: true)],
                park: [Road(to: "bakery", minutes: 1, open: false), Road(to: "school", minutes: 7, open: true)],
            };
            Map<String, Int> best = {home: 0};
            PriorityQueue<String> frontier = PriorityQueue<String>();
            Set<String> settled = Set<String>();
            frontier.push("home", 0);
            while (frontier.length > 0) {
                var place = frontier.pop();
                if (!settled.add(place) || !roads.containsKey(place)) { continue; }
                for (road in roads[place]) {
                    if (!road.open) { continue; }
                    var arrival = best[place] + road.minutes;
                    if (!best.containsKey(road.to) || arrival < best[road.to]) {
                        best[road.to] = arrival;
                        frontier.push(road.to, arrival);
                    }
                }
            }
            print(best);
            var slow = Road(to: "pond", minutes: 9, open: true) with { minutes: 11 };
            print(slow.minutes * 2, slow.to + "!", !slow.open);
            """;
        AssertTiersAgree(source);
        // The point of the fix: the store of an Int field read into a Map<String, Int> is emitted, not refused.
        Assert.True(new FletCCompiler(CompileProgram(source), Host).CompileProgram().IsSuccess);
    }

    // ───────────── T? ?? T is a T, on every tier ─────────────

    [Fact]
    public void ACoalescedOptionalIsItsValueTypeForTheTypeCheckerAndTheTypedTiers()
    {
        // The type checker: the result of `T? ?? T` is a T, assignable where a T is required.
        BytecodeModule module = CompileProgram("""
            fun pick(marks: SortedMap<Int, String>, at: Int): Int {
                var found = marks.floor(at) ?? -1;
                return found;
            }
            SortedMap<Int, String> marks = SortedMap<Int, String>();
            marks[10] = "ten";
            Int exact = pick(marks, 12);
            Float? ratio = null;
            Float widened = ratio ?? 2;
            String? name = null;
            String shown = name ?? "nobody";
            """);

        // The typed lowering, which IL and C share: the local holding the coalesced value is an Int, not an Int?.
        FletFunction pick = module.Functions.Single(function => function.Name == "pick");
        TypedBytecodeLowerer lowerer = new(FletLoweredModule.Create(module), Host, typedMaps: true);
        Assert.True(lowerer.TryLower(pick, out TypedFunction? typed, out FletIlFallbackReason? refused), refused?.ToString());
        IlValueType found = typed!.LocalTypes[2]!.Value;
        Assert.True(found.IsNumeric, $"`found` is {found.DisplayName}");

        // A fallback that may be null keeps the result optional, so `Int x = maybe ?? other` stays an error.
        FletCompilationResult nullable = FletCompilation.Create("""
            Int? a = null;
            Int? b = null;
            Int x = a ?? b;
            """, "program.flet").Compile(Host);
        Assert.Contains(nullable.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Fact]
    public void CoalescingGivesTheSameValuesOnEveryTier() => AssertTiersAgree("""
        SortedMap<Int, String> checkpoints = SortedMap<Int, String>();
        checkpoints[1200] = "bridge";
        checkpoints[0] = "start";
        var respawn = checkpoints.floor(1530) ?? 0;
        var ahead = checkpoints.ceiling(1530) ?? -1;
        print(respawn, checkpoints[respawn], ahead, respawn * 2);
        Int? maybe = null;
        Float? ratio = null;
        String? name = null;
        Any? dynamicFallback = null;
        print(maybe ?? 7, ratio ?? 3, (ratio ?? 2.5) / 2, name ?? "none");
        // A dynamic fallback may be null: the result stays optional, and null it is.
        var still = maybe ?? dynamicFallback;
        print(still == null);
        Map<Int, Int> counts = {};
        counts[checkpoints.floor(5) ?? 99] = 1;
        print(counts);
        """);

    // ───────────── compound assignment through an index: m[k] += v ─────────────

    [Fact]
    public void CompoundAssignmentIntoMapsListsAndFieldsGivesTheSameValuesOnEveryTier()
    {
        const string source = """
            Map<String, String> names = {a: "x", b: "y"};
            names["a"] += "!";
            names["b"] += names["a"];
            Map<Int, String> byId = {1: "one"};
            byId[1] += "?";
            Map gradual = {k: "v"};
            gradual["k"] += "!";
            SortedMap<Int, String> sorted = SortedMap<Int, String>();
            sorted[3] = "c";
            sorted[3] += "++";
            Map<String, Int> counts = {a: 1};
            counts["a"] += 5;
            counts["a"] *= 3;
            List<String> words = ["frog", "toad"];
            words[1] += "s";
            class Label {
                String text;
                init(text: String) { this.text = text; }
                fun shout(): Void { this.text += "!"; }
            }
            var label = Label("hi");
            label.shout();
            print(names, byId, gradual, sorted, counts, words, label.text);
            try { names["missing"] += "?"; } catch (e: Error) { print(e.code); }
            """;
        AssertTiersAgree(source);
        Assert.True(new FletCCompiler(CompileProgram(source), Host).CompileProgram().IsSuccess);
    }

    // ───────────── Float keys in sorted collections ─────────────

    [Fact]
    public void FloatKeysOrderAndRefuseNaNAsTheVirtualMachineDoes() => AssertTiersAgree("""
        SortedMap<Float, String> laps = SortedMap<Float, String>();
        SortedSet<Float> levels = SortedSet<Float>();
        Float big = 100000000000000000000.0;
        Float infinity = big * big * big * big * big * big * big * big * big * big * big * big * big * big * big * big;
        Float nan = infinity - infinity;
        laps[83.4] = "toad";
        laps[79.9] = "frog";
        laps[-0.0] = "minus zero";
        laps[0.0] = "zero replaces the value, not the key";
        laps[1] = "an Int key";
        laps[infinity] = "never";
        levels.add(3.25);
        levels.add(-1);
        levels.add(-infinity);
        try { laps[nan] = "x"; } catch (e: Error) { print(e.code, e.message); }
        try { laps.set(nan, "x"); } catch (e: Error) { print(e.code, e.message); }
        try { levels.add(nan); } catch (e: Error) { print(e.code, e.message); }
        try { print(laps.range(nan, 3.0)); } catch (e: Error) { print(e.code, e.message); }
        try { print(levels.range(0.0, nan)); } catch (e: Error) { print(e.code, e.message); }
        try { print(laps[nan]); } catch (e: Error) { print(e.code); }
        print(laps.get(nan) ?? "none", laps.containsKey(nan), laps.floor(nan) ?? 9.0, laps.ceiling(nan) ?? 9.0,
            laps.remove(nan), levels.contains(nan), levels.floor(nan) ?? 9.0, levels.ceiling(nan) ?? 9.0);
        print(laps, levels, laps.first, laps.last, levels.first, levels.last);
        print(laps.floor(80.0) ?? 0.0, laps.ceiling(0.5) ?? 0.0, laps.range(-1.0, 80.0), levels.range(-2.0, 4.0));
        Int rank = 1;
        for (time in laps) {
            // `time * 2`, not `time / 2`: the virtual machine keeps the Int key 1 an Int, where typed IL and C hold a
            // Float-typed value as a double (a known divergence of the VM's, not of this backend).
            print("#${rank}", laps[time], time, time * 2);
            rank += 1;
        }
        laps.remove(79.9);
        print(laps.get(79.9, "gone"), laps.length, levels.length);
        """);

    // ───────────── the data-structure examples, the acceptance programs ─────────────

    [Theory]
    [InlineData("01_list_undo_redo.flet")]
    [InlineData("02_deque_maze_bfs.flet")]
    [InlineData("03_map_set_words.flet")]
    [InlineData("04_priority_queue_routes.flet")]
    [InlineData("05_sorted_map_race.flet")]
    [InlineData("06_slot_map_entities.flet")]
    [InlineData("07_persistent_history.flet")]
    public void TheDataStructureExamplesRunNativelyAndMatchTheVirtualMachine(string file) =>
        AssertTiersAgree(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Examples", "Froglet", "data_structures",
            file)));

    // ───────────── the harness ─────────────

    private static BytecodeModule CompileProgram(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    /// <summary>
    /// Runs a whole program on the virtual machine, as typed IL when the IL tier compiles it, and natively, and
    /// asserts that each printed the same lines and ended the same way. Natively the globals are then released and
    /// the collector run, and no cell may be left. Every compiler and binary run is bounded in time.
    /// </summary>
    private static void AssertTiersAgree(string source)
    {
        string expected = RunWholeProgramOnVm(source, out BytecodeModule module);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder().AddModule(new StandardFletModule(ilOutput), exposeGlobally: true).Build();
        BytecodeModule ilModule = FletCompilation.Create(source, "program.flet").Compile(ilHost).Module!;
        FletIlModuleCompilationResult il = new FletIlCompiler(ilModule, ilHost).CompileModule();
        if (il.IsSuccess)
        {
            string ending = "status ok";
            try
            {
                using FletIlCompiledModule compiled = il.Module!;
                compiled.Initialize();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                while (exception is TargetInvocationException { InnerException: { } inner })
                    exception = inner;
                ending = $"status {IlDynamicOperations.GetExceptionValue(exception).AsError().Code}";
            }
            Assert.Equal(expected, ilOutput.ToString().ReplaceLineEndings("\n") + ending);
        }

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, $"{emitted.FailureReason} at {emitted.FailureReason?.Where}");
        if (FindCCompiler() is not { } compiler)
            return;
        Assert.Equal(expected, BuildAndRunWholeProgram(compiler, emitted));
    }

    private static string RunWholeProgramOnVm(string source, out BytecodeModule module)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        FletExecutionResult execution = machine.Execute(new FletExecutionOptions { InstructionBudget = 100_000_000 });
        return output.ToString().ReplaceLineEndings("\n") +
            (execution.IsSuccess ? "status ok" : $"status {execution.Error?.Code}");
    }

    private static string BuildAndRunWholeProgram(string compiler, FletCCompilationResult emitted)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-gaps").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    fflush(stdout);
                    flet_program_release();
                    froglet_collect_cycles();
                    if (status.code != NULL)
                        printf("status %s", status.code);
                    else
                        printf("status ok");
                    if (froglet_live_cells != 0)
                        printf(" leaked %llu", (unsigned long long)froglet_live_cells);
                    froglet_pool_drain();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = BoundedProcess.Run(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", "-fsanitize=address,undefined",
                    "-fno-sanitize-recover=undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                    "-o", binary, "-lm"], work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, [], work,
                TimeSpan.FromSeconds(60));
            Assert.True(run.exitCode == 0 && run.error.Length == 0,
                $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.ReplaceLineEndings("\n");
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }
}
