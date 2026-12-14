using Froglet.ProjectSystem;
using System.Diagnostics;
using System.Reflection;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// core.ecs, the entity-component-system written in Froglet (Examples/Froglet/ecs): its syntax lowered by the
/// core.ecs package, and its runtime run on the virtual machine, on typed IL and natively, each program's output
/// and result compared across the three and pinned. The rules for changes made while a query iterates are the
/// ones stated at the top of ecs.flet; each test names the one it checks.
/// </summary>
public sealed class EcsPackageTests
{
    // A world with two components, shared by the runtime programs below.
    private const string Prelude = """
        use core.ecs;
        import ecs.*;

        record Tag { value: Int }
        record Mass { kilograms: Int }

        class Bench extends World {
            component Tag tags;
            component Mass masses;
            Column tagged;
            Column weighed;

            init() {
                this.tagged = this.column("Tag");
                this.weighed = this.column("Mass");
            }

            override fun grow(capacity: Int): Void {
                while (this.tags.length < capacity) {
                    this.tags.add(Tag(value: 0));
                    this.masses.add(Mass(kilograms: 0));
                }
            }

            // An entity with a Tag, and a Mass too when kilograms > 0.
            fun make(value: Int, kilograms: Int): Entity {
                Entity entity = this.spawn();
                this.tags[entity.index] = Tag(value: value);
                this.attach(entity, this.tagged);
                if (kilograms > 0) {
                    this.masses[entity.index] = Mass(kilograms: kilograms);
                    this.attach(entity, this.weighed);
                }
                return entity;
            }
        }

        """;

    [Fact]
    public void InvalidSlotsDoNotAccessColumnOrWorldStorage()
    {
        string output = AssertAgrees(Prelude + """
            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                bench.make(10, 0);
                Query tags = bench.query([bench.tagged]);
                tags.begin();
                print(bench.tagged.insert(-1), bench.tagged.erase(-1), tags.matches(-1));
                print(tags.live(-1), tags.live(bench.capacity));
                bench.spawn();
                print(tags.live(-1), tags.live(bench.capacity));
                return bench.tagged.count();
            }
            """, 1);

        AssertPrinted("""
            false false false
            false false
            false false
            ok 1
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void PackedLabelsAndIndependentSnapshotsSurviveDespawnAndSlotReuse()
    {
        string demo = File.ReadAllText(Path.Combine(EcsDirectory, "sparse.flet"));
        string program = demo.Replace("print(kernel(80));", "", StringComparison.Ordinal);
        AssertPrinted("""
            packed 2 frog
            new 2 old 2
            original survivors 1
            ok 0
            """.ReplaceLineEndings("\n"), AssertAgrees(program, 80));
    }

    [Fact]
    public void AQueryWalksItsSmallestColumnAndVisitsExactlyTheEntitiesHoldingEveryComponent()
    {
        string output = AssertAgrees(Prelude + """
            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                Int index = 0;
                while (index < iterations) {
                    bench.make(index, if (index % 3 == 0) index * 10 else 0);
                    index += 1;
                }
                Entity massOnly = bench.spawn();
                bench.masses[massOnly.index] = Mass(kilograms: 7);
                bench.attach(massOnly, bench.weighed);
                Query both = bench.query([bench.tagged, bench.weighed]);
                Query tags = bench.query([bench.tagged]);
                Query masses = bench.query([bench.weighed, bench.tagged]);
                print("driver ${both.driver().name}, ${tags.driver().name}, ${masses.driver().name}");
                print("count ${both.count()} ${tags.count()} ${bench.query([bench.weighed]).count()}");
                Int total = 0;
                for (row in both.begin()) {
                    print("both ${bench.tags[row].value} ${bench.masses[row].kilograms}");
                    total += bench.masses[row].kilograms;
                }
                both.begin();
                Int visited = 0;
                while (both.next()) {
                    visited += 1;
                    total += both.entity().index;
                }
                print("next visited ${visited}, row after the end ${both.row}");
                bench.detach(bench.entityAt(3), bench.weighed);
                print("after detach ${both.count()} ${bench.has(bench.entityAt(3), bench.weighed)} ${bench.has(bench.entityAt(3), bench.tagged)}");
                List<Column> none = [];
                Query empty = bench.query(none);
                print("empty ${empty.begin().length} ${empty.count()} ${empty.next()}");
                return total;
            }
            """, 12);

        AssertPrinted("""
            driver Mass, Tag, Mass
            count 3 12 4
            both 3 30
            both 6 60
            both 9 90
            next visited 3, row after the end -1
            after detach 2 false true
            empty 0 0 false
            ok 198
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void AnEntitySpawnedOrGivenItsLastComponentDuringAnIterationIsNotVisitedByIt()
    {
        string output = AssertAgrees(Prelude + """
            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                Int index = 0;
                while (index < iterations) {
                    bench.make(index, 1);
                    index += 1;
                }
                Query both = bench.query([bench.tagged, bench.weighed]);
                Int visited = 0;
                for (row in both.begin()) {
                    visited += 1;
                    bench.make(100 + row, 1);
                }
                print("for visited ${visited} of ${bench.population}");
                visited = 0;
                both.begin();
                while (both.next()) {
                    visited += 1;
                    if (visited <= 2) {
                        bench.make(200 + visited, 1);
                    }
                }
                print("next visited ${visited} of ${bench.population}");
                Int seen = 0;
                for (row in both.begin()) {
                    seen += 1;
                }
                print("then ${seen}");
                Entity late = bench.make(300, 0);
                visited = 0;
                both.begin();
                while (both.next()) {
                    if (visited == 0) {
                        bench.masses[late.index] = Mass(kilograms: 5);
                        bench.attach(late, bench.weighed);
                    }
                    if (both.row == late.index) {
                        print("visited the late entity");
                    }
                    visited += 1;
                }
                print("late not visited: ${visited} visited, ${both.count()} match now");
                return bench.population;
            }
            """, 6);

        AssertPrinted("""
            for visited 6 of 12
            next visited 12 of 14
            then 14
            late not visited: 14 visited, 15 match now
            ok 15
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void AnEntityDespawnedOrDetachedDuringAnIterationIsNotVisitedAfterwards()
    {
        string output = AssertAgrees(Prelude + """
            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                Int index = 0;
                while (index < iterations) {
                    bench.make(index, 1);
                    index += 1;
                }
                Query both = bench.query([bench.tagged, bench.weighed]);
                // The entity the loop stands on, despawned in a for loop: no check needed.
                Int visited = 0;
                for (row in both.begin()) {
                    visited += 1;
                    if (bench.tags[row].value % 2 == 0) {
                        bench.despawn(bench.entityAt(row));
                    }
                }
                print("for: visited ${visited}, ${bench.population} left, ${both.count()} match");
                // Another entity, despawned ahead of the loop: live(row) skips it.
                List<Int> order = [];
                for (row in both.begin()) {
                    if (!both.live(row)) {
                        order.add(-1);
                        continue;
                    }
                    order.add(bench.tags[row].value);
                    if (bench.tags[row].value == 1) {
                        bench.despawn(bench.entityAt(both.rows[both.rows.length - 1]));
                    }
                }
                print("live: ${order}");
                // next() checks by itself: it skips an entity detached ahead of it, and a slot recycled by a
                // spawn during the iteration although the new occupant holds every component.
                order.clear();
                Int extra = 0;
                while (extra < 4) {
                    bench.make(10 + extra, 1);
                    extra += 1;
                }
                both.begin();
                Int last = both.rows[both.rows.length - 1];
                Int beforeLast = both.rows[both.rows.length - 2];
                while (both.next()) {
                    order.add(bench.tags[both.row].value);
                    if (order.length == 1) {
                        bench.despawn(bench.entityAt(last));
                        Entity reborn = bench.make(999, 1);
                        print("reborn in slot ${reborn.index} (was ${last}), generation ${reborn.generation}");
                        bench.detach(bench.entityAt(beforeLast), bench.weighed);
                    }
                }
                print("next: ${order}");
                return bench.population;
            }
            """, 6);

        AssertPrinted("""
            for: visited 6, 3 left, 3 match
            live: [5, 1, -1]
            reborn in slot 0 (was 0), generation 3
            next: [5, 1, 10, 11]
            ok 6
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void AStaleHandleIsDeadAndEveryOperationOnItIsRefused()
    {
        string output = AssertAgrees(Prelude + """
            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                Entity first = bench.make(1, 10);
                Entity second = bench.make(2, 20);
                print("alive ${bench.isAlive(first)} ${bench.isAlive(second)} population ${bench.population}");
                print("despawn ${bench.despawn(first)} again ${bench.despawn(first)} alive ${bench.isAlive(first)}");
                print("stale attach ${bench.attach(first, bench.tagged)} detach ${bench.detach(first, bench.weighed)} has ${bench.has(first, bench.tagged)}");
                Entity third = bench.make(3, 30);
                print("reused slot ${third.index == first.index} generation ${first.generation} -> ${third.generation}");
                print("old handle alive ${bench.isAlive(first)} new ${bench.isAlive(third)} same ${first == third}");
                print("current ${bench.entityAt(third.index) == third} capacity ${bench.capacity} population ${bench.population}");
                Entity forged = Entity(index: second.index, generation: second.generation + 1);
                Entity outside = Entity(index: 99, generation: 1);
                Entity negative = Entity(index: -1, generation: 1);
                print("forged ${bench.isAlive(forged)} outside ${bench.isAlive(outside)} negative ${bench.isAlive(negative)}");
                print("double attach ${bench.attach(third, bench.tagged)} detach twice ${bench.detach(third, bench.weighed)} ${bench.detach(third, bench.weighed)}");
                Int generations = 0;
                Int round = 0;
                while (round < iterations) {
                    Entity e = bench.spawn();
                    bench.despawn(e);
                    generations = e.generation;
                    round += 1;
                }
                print("after ${iterations} rounds the reused slot is at generation ${generations}");
                return bench.capacity * 100 + bench.population;
            }
            """, 6);

        AssertPrinted("""
            alive true true population 2
            despawn true again false alive false
            stale attach false detach false has false
            reused slot true generation 1 -> 2
            old handle alive false new true same false
            current true capacity 2 population 2
            forged false outside false negative false
            double attach false detach twice true false
            after 6 rounds the reused slot is at generation 6
            ok 302
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void AScheduleRunsItsSystemsInTheOrderTheyWereAdded()
    {
        string output = AssertAgrees(Prelude + """
            class Journal {
                List<String> lines = [];
            }

            system Recorder {
                Journal journal;
                String name = "";

                init(journal: Journal, name: String) {
                    this.journal = journal;
                    this.name = name;
                }

                fun run(): Void {
                    this.journal.lines.add(this.name);
                }
            }

            system Counter {
                Journal journal;
                query tagged;
                Bench bench;

                init(journal: Journal, bench: Bench) {
                    this.journal = journal;
                    this.bench = bench;
                    this.tagged = bench.query([bench.tagged]);
                }

                fun run(): Void {
                    this.journal.lines.add("count ${this.tagged.count()}");
                    this.bench.make(this.journal.lines.length, 0);
                }
            }

            fun kernel(iterations: Int): Int {
                Journal journal = Journal();
                Bench bench = Bench();
                Schedule schedule = Schedule();
                schedule.add(Recorder(journal, "input")).add(Counter(journal, bench)).add(Recorder(journal, "render"));
                Int frame = 0;
                while (frame < iterations) {
                    schedule.run();
                    frame += 1;
                }
                for (line in journal.lines) {
                    print(line);
                }
                System first = schedule.systems[0];
                print("frames ${schedule.frames}, ${schedule.systems.length} systems");
                return journal.lines.length;
            }
            """, 3);

        AssertPrinted("""
            input
            count 0
            render
            input
            count 1
            render
            input
            count 2
            render
            frames 3, 3 systems
            ok 9
            """.ReplaceLineEndings("\n"), output);
    }

    [Fact]
    public void TheDemoSwarmPrintsTheSameOnEveryTier()
    {
        string demo = File.ReadAllText(Path.Combine(EcsDirectory, "main.flet"));
        Assert.Contains("print(main());", demo, StringComparison.Ordinal);
        string program = demo.Replace("print(main());", string.Empty, StringComparison.Ordinal) +
            "\nfun kernel(iterations: Int): Int { return simulate(200, iterations, 10); }\n";

        string output = AssertAgrees(program, 40);

        Assert.Equal(5, output.Split('\n').Length);
        Assert.StartsWith("frame 10: ", output, StringComparison.Ordinal);
        Assert.Contains("\nframe 40: ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBenchmarkKernelCarriesTheLibraryVerbatim()
    {
        string library = File.ReadAllText(Path.Combine(EcsDirectory, "ecs.flet")).ReplaceLineEndings("\n");
        string kernel = File.ReadAllText(KernelPath("ecs.flet")).ReplaceLineEndings("\n");
        string withoutExports = string.Join('\n', library.Split('\n')
            .Select(line => line.StartsWith("export ", StringComparison.Ordinal) ? line["export ".Length..] : line));

        Assert.Contains(withoutExports, kernel, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBenchmarkKernelAgreesOnEveryTierAndWithItsHandWrittenC()
    {
        string kernel = File.ReadAllText(KernelPath("ecs.flet"));
        string program = kernel.Replace("Int checksum = kernel(iterationCount);", string.Empty, StringComparison.Ordinal);

        Assert.Equal("ok 282035053", AssertAgrees(program, 12));

        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        Assert.Equal("282035053 ok", BuildAndRunHandWritten(compiler, File.ReadAllText(KernelPath("ecs.c")), 12));
    }

    [Fact]
    public void TheSyntaxLowersToOrdinaryFrogletAndRecordsItsMetadata()
    {
        string entry = WriteProject(Prelude + """
            system Mover {
                Bench bench;
                query moving;

                init(bench: Bench) {
                    this.bench = bench;
                    this.moving = bench.query([bench.tagged, bench.weighed]);
                }

                fun run(): Void {
                }
            }

            fun kernel(iterations: Int): Int {
                Bench bench = Bench();
                System system = Mover(bench);
                List<Tag> column = bench.tags;
                return column.length;
            }
            """);
        try
        {
            FletCompilationResult result = Compile(entry, TextWriter.Null).Result;
            Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
            Assert.Equal(
                new[]
                {
                    ("core.ecs", "core.ecs.component", "tags"),
                    ("core.ecs", "core.ecs.component", "masses"),
                    ("core.ecs", "core.ecs.query", "moving"),
                    ("core.ecs", "core.ecs.system", "Mover")
                },
                result.ExtensionMetadata.Select(record => (record.FeatureName, record.Kind, record.TargetName)));
        }
        finally
        {
            DeleteProject(entry);
        }
    }

    [Theory]
    // Without `use core.ecs` the keywords are not Froglet.
    [InlineData("import ecs.*;\nsystem Idle {\n    fun run(): Void { }\n}\n", "FLET1709")]
    // `query` and `component` declare members: they are refused outside a class body.
    [InlineData("use core.ecs;\nimport ecs.*;\nquery loose;\n", "FLET1710")]
    [InlineData("use core.ecs;\nimport ecs.*;\nrecord Tag { value: Int }\ncomponent Tag tags;\n", "FLET1710")]
    // A query is an ordinary field: one that init() does not assign is the ordinary diagnostic.
    [InlineData("use core.ecs;\nimport ecs.*;\nsystem Idle {\n    query never;\n    fun run(): Void { }\n}\n", "FLET1433")]
    // A system is an ordinary class implementing System: one without run() does not implement it.
    [InlineData("use core.ecs;\nimport ecs.*;\nsystem Idle {\n    Int frames = 0;\n}\n", "FLET14")]
    public void TheSyntaxIsRefusedWhereItDoesNotBelong(string program, string code)
    {
        string entry = WriteProject(program);
        try
        {
            FletCompilationResult result = Compile(entry, TextWriter.Null).Result;
            Assert.False(result.IsSuccess);
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code.StartsWith(code, StringComparison.Ordinal));
        }
        finally
        {
            DeleteProject(entry);
        }
    }

    // ───────────────────────────── harness ─────────────────────────────

    /// <summary>
    /// Runs <c>kernel(argument)</c> on the virtual machine, on typed IL and natively (built with ASan and UBSan,
    /// leaks counted), and returns the shared answer: what it printed, then <c>ok result</c> or <c>error code</c>.
    /// </summary>
    private static string AssertAgrees(string program, long argument)
    {
        string entry = WriteProject(program);
        try
        {
            string vm = RunOnVirtualMachine(entry, argument);
            Assert.Equal(vm, RunOnIl(entry, argument));
            if (RunNatively(entry, argument) is { } native)
                Assert.Equal(vm, native);
            return vm;
        }
        finally
        {
            DeleteProject(entry);
        }
    }

    private static string RunOnVirtualMachine(string entry, long argument)
    {
        StringWriter output = new();
        (FletCompilationResult result, FletHost host) = Compile(entry, output);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        using FletVirtualMachine machine = new(result.Module!, host);
        FletExecutionOptions unbounded = new() { InstructionBudget = long.MaxValue };
        FletExecutionResult initialization = machine.Execute(unbounded);
        Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(argument)], unbounded);
        return Shape(output, call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}");
    }

    private static string RunOnIl(string entry, long argument)
    {
        StringWriter output = new();
        (FletCompilationResult result, FletHost host) = Compile(entry, output);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        FletIlCompilationResult compiled = new FletIlCompiler(result.Module!, host).CompileFunction("kernel");
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        try
        {
            return Shape(output, $"ok {compiled.Function!.Invoke(argument)}");
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return Shape(output, $"error {IlDynamicOperations.GetExceptionValue(exception.InnerException).AsError().Code}");
        }
    }

    private static string? RunNatively(string entry, long argument)
    {
        (FletCompilationResult result, FletHost host) = Compile(entry, TextWriter.Null);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(result.Module!, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return null;
        // The harness of CBackendTests.BuildAndRun (sanitizers, exact live-cell count), with one warning not
        // turned into an error: a method reached through the class's method table whose Bool result is
        // discarded (`this.attach(entity, column);` in a World subclass) leaves its result variable set and
        // never read. That is a defect of the C backend, reported with this package, not of the program.
        string main = $$"""
            #include "froglet-rt.h"
            #include <stdio.h>
            #include <stdlib.h>
            int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
            int main(int argc, char **argv) {
                (void)argc;
                FrogletStatus status = FROGLET_OK;
                int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                fflush(stdout);
                if (froglet_live_cells != 0) {
                    printf("leaked %llu", (unsigned long long)froglet_live_cells);
                    return 0;
                }
                froglet_pool_drain();
                if (status.code != NULL) {
                    printf("error %s", status.code);
                    return 0;
                }
                printf("ok %lld", (long long)result);
                return 0;
            }
            """;
        return BuildAndRunC(compiler, emitted.Source!, main, argument, ["-DFROGLET_TRACK_ALLOCATIONS"])
            .ReplaceLineEndings("\n");
    }

    private static string Shape(StringWriter output, string ending) =>
        (output.ToString().ReplaceLineEndings("\n") + ending).Trim();

    /// <summary>
    /// Compares with what <see cref="Shape"/> returned. The expected text is a raw string literal, which takes the
    /// line endings of the checkout (CRLF on Windows under <c>core.autocrlf</c>), so it is brought to LF as well.
    /// </summary>
    private static void AssertPrinted(string expected, string actual) =>
        Assert.Equal(expected.ReplaceLineEndings("\n"), actual);

    private static (FletCompilationResult Result, FletHost Host) Compile(string entry, TextWriter output)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        return (FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host), host);
    }

    /// <summary>A project holding the program, ecs.flet and the core.ecs package, as the demo is laid out.</summary>
    private static string WriteProject(string program)
    {
        string work = Directory.CreateTempSubdirectory("froglet-ecs").FullName;
        File.WriteAllText(Path.Combine(work, $"{FletProjectManifest.DefaultFileName}"), "include std\npackage core-ecs\nfeature core.ecs\n");
        File.Copy(Path.Combine(EcsDirectory, "ecs.flet"), Path.Combine(work, "ecs.flet"));
        Directory.CreateDirectory(Path.Combine(work, "core-ecs"));
        File.Copy(Path.Combine(EcsDirectory, "core-ecs", "froglet-package.json"),
            Path.Combine(work, "core-ecs", "froglet-package.json"));
        string entry = Path.Combine(work, "main.flet");
        File.WriteAllText(entry, program);
        return entry;
    }

    private static void DeleteProject(string entry)
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(entry)!, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory is not a test failure.
        }
    }

    /// <summary>Builds a suite kernel's hand-written C with the sanitizers and prints its answer for one argument.</summary>
    private static string BuildAndRunHandWritten(string compiler, string kernel, long argument) =>
        BuildAndRunC(compiler, kernel, """
            #include "froglet-rt.h"
            #include <stdio.h>
            #include <stdlib.h>
            int64_t hand_written_kernel(int64_t, FrogletStatus *);
            int main(int argc, char **argv) {
                (void)argc;
                FrogletStatus status = FROGLET_OK;
                int64_t result = hand_written_kernel(atoll(argv[1]), &status);
                printf("%lld %s", (long long)result, status.code != NULL ? status.code : "ok");
                return 0;
            }
            """, argument, []);

    /// <summary>Builds kernel.c and main.c against the native runtime with ASan and UBSan, runs it, returns stdout.</summary>
    private static string BuildAndRunC(string compiler, string kernel, string main, long argument, string[] defines)
    {
        string work = Directory.CreateTempSubdirectory("froglet-ecs-c").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), kernel);
            File.WriteAllText(Path.Combine(work, "main.c"), main);
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined), .. defines, "-I", work, Path.Combine(work, "kernel.c"),
                    Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    private static (int ExitCode, string Output, string Error) Execute(string file, string[] arguments, string directory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }

    private static string EcsDirectory => Path.Combine(RepositoryRoot(), "Examples", "Froglet", "ecs");

    private static string KernelPath(string file) =>
        Path.Combine(RepositoryRoot(), "Tools", "FrogletBenchmarks", "Suite", "Kernels", file);

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
