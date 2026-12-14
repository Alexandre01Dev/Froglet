using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests;

/// <summary>
/// std.workers natively (FROGLET_SPEC.md §10.6). Built with <c>FROGLET_RT_WORKERS</c>, the runtime's state is per
/// thread, so one emitted function runs on several threads at once with no shared state; and a whole program that
/// spawns workers runs each on a thread of its own, with the virtual machine's output and failure codes — spawn and
/// join, channels, move, a failure nothing joined (FLET2041), a deadlock (FLET2042), affinity.
/// </summary>
public sealed class CBackendWorkerTests(ITestOutputHelper log)
{
    private const int Timeout = 400_000;

    // Lists and records allocated, mutated and released on every call: what exercises the pool and the counters.
    private const string Kernel = """
        record Cell { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var total = 0;
            for (round in 0..iterations) {
                List<Int> values = [];
                for (i in 0..16) { values.add(i * round); }
                List<Cell> cells = [];
                for (v in values) { cells.add(Cell(x: v, y: v + 1)); }
                for (cell in cells) { total = total + cell.x + cell.y; }
            }
            return total;
        }
        """;

    [Fact(Timeout = Timeout)]
    public Task OneFunctionRunsOnFourThreadsAtOnceWithAPoolPerThreadAndNoRace() => Task.Run(() =>
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        BytecodeModule module = CBackendTests.Compile(Kernel);
        string expected = CBackendTests.RunOnVirtualMachine(module, 200)["ok ".Length..];
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        // Once under each sanitizer the compiler has; once with none where it has neither (MinGW's gcc), so the
        // results and the per-thread counts are still checked there.
        string[][] runs = [.. ((string[])["-fsanitize=thread", "-fsanitize=address,undefined"])
            .Where(sanitizer => CSanitizers.Available(compiler, sanitizer)).Select(sanitizer => (string[])[sanitizer])];
        foreach (string[] sanitizer in runs.Length > 0 ? runs : [[]])
        {
            string[] lines = BuildAndRunThreads(compiler, emitted, sanitizer, threads: 4, iterations: 200);
            Assert.Equal(4, lines.Length);
            foreach (string line in lines)
                Assert.Equal($"{expected} live=0 pooled>0", line);
        }
    });

    [Fact(Timeout = Timeout)]
    public Task AWorkerOutsideAWholeProgramIsRefusedWithFletc1530() => Task.Run(() =>
    {
        BytecodeModule channels = CBackendTests.Compile("""
            fun kernel(iterations: Int): Int {
                var channel = WorkerChannel<Int>(capacity: 2);
                channel.sendBlocking(iterations);
                return channel.receiveBlocking();
            }
            """);
        FletCCompilationResult function = new FletCCompiler(channels, CBackendTests.Host).CompileFunction("kernel");
        Assert.Equal("FLETC1530", function.FailureReason!.Code);

        BytecodeModule program = CompileProgram("""
            fun square(n: Int): Int { return n * n; }
            var answer = Worker.spawn(square, 7).joinBlocking();
            """);
        FletCCompilationResult whole = new FletCCompiler(program, CBackendTests.Host).CompileProgram();
        Assert.True(whole.IsSuccess, whole.FailureReason?.ToString());
        Assert.True(whole.UsesWorkers);
        Assert.Contains("-DFROGLET_RT_WORKERS", whole.ExtraCompilerArguments);
    });

    [Fact]
    public void AUserMapCannotSilentlyReceiveACopyOfAMutableList()
    {
        BytecodeModule program = CompileProgram("""
            fun map<T>(items: List<T>) { items.clear(); }
            fun run() {
                List<Int> inputs = [1, 2, 3];
                map(inputs);
                print(inputs.length);
            }
            run();
            """);
        FletCCompilationResult native = new FletCCompiler(program, CBackendTests.Host).CompileProgram();
        Assert.Equal("FLETC1510", native.FailureReason?.Code);
    }

    [Theory(Timeout = Timeout)]
    [InlineData("workers-channels")]
    [InlineData("example-workers-move")]
    public Task TheCorpusWorkerProgramsRunNativelyAsOnTheVirtualMachine(string id) => Task.Run(() =>
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        (string _, string path, string expected, string? errorCode) = CorpusTests.Programs().Single(program => program.Id == id);
        string result = BackendParityMatrixTests.RunC(path, expected + $"status {errorCode ?? "ok"}", compiler);
        Assert.True(result == "ok", result);
    });

    [Theory(Timeout = Timeout)]
    // Spawn with records and strings, async and blocking joins, a worker's own sub-worker, statics copied in.
    [InlineData("spawn", """
        record Point { x: Int, y: Int }
        const greeting = "hello";
        const scale = 10;
        fun describe(p: Point, label: String): String { return label + " " + str(p.x * scale + p.y) + " " + greeting; }
        fun nested(n: Int): Int { return Worker.spawn(fun(k: Int): Int { return k + 1; }, n).joinBlocking() * 2; }
        async fun twice(n: Int): Int { await sleep(0s); return n * 2; }
        async fun main(): Void {
            var a = Worker.spawn(describe, Point(x: 4, y: 2), "point");
            print(await a.join());
            print(Worker.spawn(nested, 20).joinBlocking());
            var b = Worker.spawn(twice, 21);
            print(await b.join(), b.isRunning());
            print(cpuCount() > 0);
            List<Int> data = [3, 1, 2];
            var sorter = Worker.spawn(fun(values: List<Int>): List<Int> { values.sort(); return values; }, move data);
            print(await sorter.join());
        }
        main().detach();
        """)]
    // Both the unread message and the worker's stored result retain the same channel.
    // Leak sanitizers check that releasing either owner also releases its parcel's handles.
    [InlineData("queued-handles", """
        fun echo(channel: WorkerChannel<Int>): WorkerChannel<Int> { return channel; }
        fun main() {
            var values = WorkerChannel<Int>();
            var inbox = WorkerChannel<Any>();
            inbox.sendBlocking(values);
            var worker = Worker.spawn(echo, values);
            var returned = worker.joinBlocking();
            returned.sendBlocking(13);
            print(values.receiveBlocking(), inbox.size());
        }
        main();
        """)]
    // Channels: unbounded and bounded, trySend, size, close, the ChannelClosed failures, receive and for await.
    [InlineData("channels", """
        fun pump(input: WorkerChannel<Int>, output: WorkerChannel<String>): Int {
            var count = 0;
            while (true) {
                try {
                    var n = input.receiveBlocking();
                    output.sendBlocking("item " + str(n));
                    count = count + 1;
                } catch (error) {
                    output.close();
                    return count;
                }
            }
            return count;
        }
        async fun main(): Void {
            var bounded = WorkerChannel<Int>(capacity: 2);
            print(bounded.trySend(1), bounded.trySend(2), bounded.trySend(3), bounded.size());
            print(await bounded.receive(), bounded.size(), bounded.isClosed());
            bounded.close();
            print(bounded.isClosed(), await bounded.receive());
            try { await bounded.receive(); } catch (error) { print("receive", error.code, error.message); }
            try { await bounded.send(5); } catch (error) { print("send", error.code, error.message); }
            var input = WorkerChannel<Int>();
            var output = WorkerChannel<String>();
            var worker = Worker.spawn(pump, input, output);
            for (i in 0..5) { await input.send(i); }
            input.close();
            List<String> seen = [];
            for await (line in output) { seen.add(line); }
            print(seen, await worker.join());
        }
        main().detach();
        """)]
    // A failure crosses back to whoever joins it, with its code and message.
    [InlineData("failure", """
        fun fail(n: Int): Int {
            if (n > 0) {
                throw Error("Broken", "worker " + str(n));
            }
            return n;
        }
        async fun main(): Void {
            try { await Worker.spawn(fail, 3).join(); } catch (error) { print(error.code, error.message); }
            try { Worker.spawn(fail, 4).joinBlocking(); } catch (error) { print(error.code, error.message); }
            print(await Worker.spawn(fail, 0).join());
        }
        main().detach();
        """)]
    // A failure nothing joined is never lost: the program ends with FLET2041.
    [InlineData("unjoined", """
        fun fail(n: Int): Int { throw Error("Broken", "nobody listens"); }
        Worker.spawn(fail, 1);
        print("spawned");
        """)]
    // Every runtime waits for a channel nobody sends on: FLET2042.
    [InlineData("deadlock", """
        async fun wait(channel: WorkerChannel<Int>): Int { return await channel.receive(); }
        async fun main(): Void {
            var never = WorkerChannel<Int>();
            var worker = Worker.spawn(wait, never);
            print("waiting");
            print(await worker.join());
        }
        main().detach();
        """)]
    // A mutable value crosses only by move: FLET2040 when one hides behind Any.
    [InlineData("share", """
        async fun main(): Void {
            var channel = WorkerChannel<Any>();
            List<Int> values = [1, 2];
            Any hidden = values;
            try { await channel.send(hidden); } catch (error) { print(error.code); }
            List<Int> fresh = [3, 4];
            var moved = WorkerChannel<List<Int>>();
            await moved.send(move fresh);
            print(await moved.receive());
            await channel.send(PersistentList<Int>([5, 6]));
            print(await channel.receive());
        }
        main().detach();
        """)]
    // Worker functions (a library's `worker fun` parameter) as an argument, an entry and a channel value, and a
    // closeWhenIdle channel whose worker ends with the program.
    [InlineData("workerfun", """
        fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
        fun onWorker(f: worker fun(Int): Int, x: Int): Int { return Worker.spawn(apply, f, x).joinBlocking(); }
        fun asEntry(f: worker fun(Int): Int, x: Int): Int { return Worker.spawn(f, x).joinBlocking(); }
        fun viaChannel(f: worker fun(Int): Int, x: Int): Int {
            WorkerChannel<Any> channel = WorkerChannel<Any>();
            channel.sendBlocking(f);
            return Worker.spawn(fun(c: WorkerChannel<Any>, v: Int): Int { Any g = c.receiveBlocking(); return g(v); },
                channel, x).joinBlocking();
        }
        fun double(n: Int): Int { return n * 2; }
        const offset = 10;
        const table = PersistentList<Int>([1, 2, 3]);
        async fun serve(inbox: WorkerChannel<Int>, outbox: WorkerChannel<Int>): Int {
            var served = 0;
            for await (n in inbox) {
                await outbox.send(n * n);
                served = served + 1;
            }
            return served;
        }
        fun main() {
            const local = 7;
            print(onWorker(double, 21));
            print(onWorker(fun(n: Int): Int { return n * local + table[1]; }, 3));
            print(asEntry(fun(n: Int): Int { return n + offset; }, 1));
            print(viaChannel(fun(n: Int): Int { return n - offset; }, 50));
            WorkerChannel<Int> inbox = WorkerChannel<Int>(closeWhenIdle: true);
            WorkerChannel<Int> outbox = WorkerChannel<Int>();
            var worker = Worker.spawn(serve, inbox, outbox);
            inbox.sendBlocking(3);
            print(outbox.receiveBlocking());
        }
        main();
        """)]
    // A worker function whose capture turns out mutable does not cross: FLET2046.
    [InlineData("mutablecapture", """
        fun apply(f: worker fun(Int): Int, x: Int): Int { return f(x); }
        fun onWorker(f: worker fun(Int): Int, x: Int): Int { return Worker.spawn(apply, f, x).joinBlocking(); }
        fun main() {
            const values: Any = [10, 20, 30];
            print(onWorker(fun(i: Int): Int { List<Int> list = values; return list[i]; }, 1));
        }
        main();
        """)]
    // Where a worker runs: a core, or a core that does not exist.
    [InlineData("affinity", """
        import std.workers.{ Affinity }
        fun id(n: Int): Int { return n; }
        async fun main(): Void {
            var pinned = Worker.spawn(id, 5, affinity: Affinity.Core(0));
            print(await pinned.join(), pinned.placement());
            var anywhere = Worker.spawn(id, 6, affinity: Affinity.Any);
            print(await anywhere.join(), anywhere.placement());
            try { Worker.spawn(id, 7, affinity: Affinity.Core(100000)); } catch (error) { print(error.code); }
        }
        main().detach();
        """)]
    public Task AWorkerProgramRunsNativelyAsOnTheVirtualMachine(string name, string source) => Task.Run(() =>
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        string folder = Directory.CreateTempSubdirectory("froglet-c-workers-program").FullName;
        try
        {
            string path = Path.Combine(folder, name + ".flet");
            File.WriteAllText(path, source);
            string expected = RunOnVirtualMachine(path);
            log.WriteLine(expected);
            string result = BackendParityMatrixTests.RunC(path, expected, compiler);
            // Both backends report the deadlock itself, never the FLET2032 of the join it failed.
            if (name == "deadlock")
                Assert.EndsWith("status FLET2042", expected, StringComparison.Ordinal);
            Assert.True(result == "ok", result);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    });

    /// <summary>
    /// std.parallel runs natively as on the virtual machine. Typed inputs and gathered results use
    /// distinct storage. A failed operation must still reach the caller as the original error.
    /// </summary>
    [Theory(Timeout = Timeout)]
    [InlineData("parallel-sum", """
        include std.parallel as parallel;
        fun square(n: Int): Int { return n * n; }
        fun main() {
            print(parallel.sumBlocking(1000, square, sequential: false));
            const pool = parallel.pool(2);
            print(parallel.sumBlocking(100, fun(i: Int): Int { return i * 3; }, on: pool, sequential: false));
            parallel.shutdown(pool);
        }
        main();
        """)]
    [InlineData("parallel-range-all", """
        include std.parallel as parallel;
        fun main() {
            print(parallel.rangeBlocking(8, fun(i: Int): Int { return i * 3; }, from: 4));
            print(parallel.allBlocking([fun(): Int { return 27; }, fun(): Int { return 97; }]));
            print(parallel.sumBlocking(10, fun(i: Int): Int { return i; }, sequential: true));
        }
        main();
        """)]
    [InlineData("parallel-map", """
        include std.parallel as parallel;
        fun square(n: Int): Int { return n * n; }
        async fun main() {
            print(await parallel.map([1, 2, 3, 4, 5], square, sequential: false, chunk: 1));
            print(await parallel.range(8, fun(i: Int): Int { return i * 10; }, from: 4, sequential: false));
        }
        main().detach();
        """)]
    [InlineData("parallel-typed-map", """
        include std.parallel as parallel;
        fun square(n: Int): Int { return n * n; }
        async fun main() {
            List<Int> numbers = [8, 3, 5, 2, 1];
            List<Int> results = await parallel.map(numbers, square, sequential: false, chunk: 2);
            print(results, results[1], numbers);
            Future<List<Int>> pending = parallel.map(numbers, square, sequential: false, chunk: 3);
            List<Int> first = await pending;
            first[1] = 77;
            List<Int> again = await pending;
            print(again[1], numbers[1]);
            List<Int> empty = [];
            List<Int> none = await parallel.map(empty, square, sequential: true);
            print(none.length);
            const token = parallel.cancelToken();
            parallel.cancel(token);
            try {
                List<Int> stopped = await parallel.map(numbers, square, cancel: token, sequential: false);
                print(stopped);
            } catch (e) { print(e.code); }
        }
        main().detach();
        """)]
    [InlineData("parallel-typed-blocking", """
        include std.parallel as parallel;
        fun half(n: Int): Float { return Float(n) * 0.5; }
        fun enabled(x: Float): Bool { return x >= 2.0; }
        fun flip(x: Bool): Bool { return !x; }
        fun main() {
            List<Int> numbers = [1, 4, 9];
            List<Float> halves = parallel.mapBlocking(numbers, half, sequential: false, chunk: 2);
            List<Bool> flags = parallel.mapBlocking(halves, enabled, sequential: false);
            List<Bool> reverse = parallel.mapBlocking(flags, flip, sequential: true);
            print(halves, flags, reverse, numbers[2]);
        }
        main();
        """)]
    [InlineData("parallel_map.flet", null)]
    [InlineData("parallel_options.flet", null)]
    [InlineData("pool_syntax.flet", null)]
    public Task AStdParallelProgramRunsNatively(string name, string? source) =>
        Task.Run(() =>
        {
            if (CBackendTests.FindCCompiler() is not { } compiler)
                return;
            string folder = Directory.CreateTempSubdirectory("froglet-c-parallel").FullName;
            try
            {
                string path = source is null ? ExamplePath(name) : Path.Combine(folder, name + ".flet");
                if (source is not null)
                    File.WriteAllText(path, source);
                string expected = RunOnVirtualMachine(path);
                log.WriteLine(expected);
                string result = BackendParityMatrixTests.RunC(path, expected, compiler);
                log.WriteLine(result);
                Assert.Equal("ok", result);
            }
            finally
            {
                try { Directory.Delete(folder, recursive: true); }
                catch (IOException) { }
            }
        });

    [Fact(Timeout = Timeout)]
    public Task TheScalingExampleSumsTheSameOnEveryWorkerCount() => Task.Run(() =>
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        string path = ExamplePath("scaling.flet");
        const string expected = "sum 1001576 in 4 bands\nsame as one thread true\nstatus ok";
        Assert.Equal(expected, RunOnVirtualMachine(path));
        string result = BackendParityMatrixTests.RunC(path, expected, compiler);
        Assert.True(result == "ok", result);
    });

    /// <summary>
    /// FROGLET_WORKERS_SCALING=1: the scaling example built natively at -O2 with a larger size, timed with 1, 2, 4, 8
    /// and 16 workers, best of three runs each. Prints a table; asserts only that every run sums the same.
    /// </summary>
    [Fact(Timeout = 900_000)]
    public Task TheScalingExampleIsTimedNatively() => Task.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("FROGLET_WORKERS_SCALING") != "1" ||
            CBackendTests.FindCCompiler() is not { } compiler)
            return;
        int size = int.TryParse(Environment.GetEnvironmentVariable("FROGLET_WORKERS_SCALING_SIZE"), out int wanted)
            ? wanted
            : 2_000_000;
        string template = File.ReadAllText(ExamplePath("scaling.flet"));
        string folder = Directory.CreateTempSubdirectory("froglet-c-workers-scaling").FullName;
        try
        {
            double? baseline = null;
            string? sum = null;
            log.WriteLine("| workers | wall ms (best of 3) | speedup |");
            log.WriteLine("|---:|---:|---:|");
            foreach (int parts in (int[])[1, 2, 4, 8, 16])
            {
                string path = Path.Combine(folder, $"scaling-{parts}.flet");
                // Timed without the example's check, which sums the whole range again on one thread.
                File.WriteAllText(path, template
                    .Replace("main(2000, 4)", $"main({size}, {parts})", StringComparison.Ordinal)
                    .Replace("print(\"same as one thread\", total == sumBand(0, size));", "", StringComparison.Ordinal));
                string binary = BuildRelease(compiler, path, folder, $"scaling-{parts}");
                double best = double.MaxValue;
                for (int round = 0; round < 3; round++)
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    (int exitCode, string output, string error) = BoundedProcess.Run(binary, [], folder, TimeSpan.FromMinutes(3));
                    clock.Stop();
                    Assert.True(exitCode == 0, error);
                    string first = output.ReplaceLineEndings("\n").Split('\n')[0];
                    sum ??= first.Split(' ')[1];
                    Assert.Equal(sum, first.Split(' ')[1]);
                    best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
                }
                baseline ??= best;
                log.WriteLine($"| {parts} | {best:F0} | {baseline.Value / best:F2} |");
            }
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    });

    /// <summary>
    /// FROGLET_PARALLEL_SCALING=1: parallel.sumBlocking of an expensive pure function over
    /// FROGLET_PARALLEL_SCALING_SIZE indexes (2,000,000 by default), chunked by the library, built natively at -O2 once and run with
    /// FROGLET_THREADS=1, 2, 4, 8 and 16, best of three runs each. Prints a table; asserts that every run sums the same.
    /// </summary>
    [Fact(Timeout = 900_000)]
    public Task TheParallelSumIsTimedNatively() => Task.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("FROGLET_PARALLEL_SCALING") != "1" ||
            CBackendTests.FindCCompiler() is not { } compiler)
            return;
        int size = int.TryParse(Environment.GetEnvironmentVariable("FROGLET_PARALLEL_SCALING_SIZE"), out int wanted)
            ? wanted
            : 2_000_000;
        string folder = Directory.CreateTempSubdirectory("froglet-c-parallel-scaling").FullName;
        try
        {
            string path = Path.Combine(folder, "parallel-scaling.flet");
            File.WriteAllText(path, $$"""
                include std.parallel as parallel;
                fun cost(n: Int): Int {
                    var x = n;
                    for (step in 0..300) {
                        x = (x * 1103515245 + 12345) % 2147483648;
                    }
                    return x % 1000;
                }
                fun main() {
                    print("sum", parallel.sumBlocking({{size}}, cost));
                }
                main();
                """);
            BytecodeModule module = CompileProgram(File.ReadAllText(path), path);
            FletCCompilationResult emitted = new FletCCompiler(module, ProgramHost(TextWriter.Null)).CompileProgram();
            if (!emitted.IsSuccess)
            {
                log.WriteLine($"refused {emitted.FailureReason} at {emitted.FailureReason?.Where}");
                return;
            }
            string binary = BuildRelease(compiler, path, folder, "parallel-scaling");
            double? baseline = null;
            string? sum = null;
            log.WriteLine("| FROGLET_THREADS | wall ms (best of 3) | speedup |");
            log.WriteLine("|---:|---:|---:|");
            foreach (int threads in (int[])[1, 2, 4, 8, 16])
            {
                double best = double.MaxValue;
                for (int round = 0; round < 3; round++)
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    (int exitCode, string output, string error) = BoundedProcess.Run(binary, [], folder,
                        TimeSpan.FromMinutes(3), new Dictionary<string, string> { ["FROGLET_THREADS"] = $"{threads}" });
                    clock.Stop();
                    Assert.True(exitCode == 0, error);
                    string first = output.ReplaceLineEndings("\n").Split('\n')[0];
                    sum ??= first;
                    Assert.Equal(sum, first);
                    best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
                }
                baseline ??= best;
                log.WriteLine($"| {threads} | {best:F0} | {baseline.Value / best:F2} |");
            }
            log.WriteLine(sum);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    });

    private static string BuildRelease(string compiler, string path, string folder, string stem)
    {
        BytecodeModule module = CompileProgram(File.ReadAllText(path), path);
        FletCCompilationResult emitted = new FletCCompiler(module, ProgramHost(TextWriter.Null)).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string work = Path.Combine(folder, stem);
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
        File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
        File.WriteAllText(Path.Combine(work, "main.c"), $$"""
            #include "froglet-rt.h"
            #include <stdio.h>
            void {{emitted.EntryPointName}}(FrogletStatus *);
            int main(void) {
                FrogletStatus status = FROGLET_OK;
                {{emitted.EntryPointName}}(&status);
                fflush(stdout);
                return status.code != NULL;
            }
            """);
        string binary = Path.Combine(work, OperatingSystem.IsWindows() ? "program.exe" : "program");
        (int exitCode, string _, string error) = BoundedProcess.Run(compiler,
            ["-std=c11", "-O2", .. emitted.ExtraCompilerArguments, "-I", work, Path.Combine(work, "program.c"),
                Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"), "-o", binary,
                .. OperatingSystem.IsWindows() ? (string[])[] : ["-lm"]], work);
        Assert.True(exitCode == 0, error);
        return binary;
    }

    private static string ExamplePath(string name)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "Examples", "Froglet", "workers", name);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException(name);
    }

    private static FletHost ProgramHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    private static BytecodeModule CompileProgram(string source, string path = "workers.flet")
    {
        FletCompilationResult compilation = FletCompilation.Create(source, path).Compile(ProgramHost(TextWriter.Null));
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    /// <summary>What the parity matrix expects of a program: its output, then "status" and its failure code or ok.</summary>
    private string RunOnVirtualMachine(string path)
    {
        StringWriter output = new();
        FletHost host = ProgramHost(output);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = 1_000_000_000 });
        if (execution.Error is { } error)
            log.WriteLine($"virtual machine: {error.Code}: {error.Message}");
        return output.ToString().ReplaceLineEndings("\n") + $"status {execution.Error?.Code ?? "ok"}";
    }

    // Each thread calls the kernel, then reports its result, its own live-cell count and whether its own pool holds
    // cells: with thread-local pools a thread's frees go back to its pool, and its count ends at zero on its own.
    private static string[] BuildAndRunThreads(string compiler, FletCCompilationResult emitted, string[] sanitizer,
        int threads, int iterations)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-workers").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #if defined(_WIN32)
                #include <windows.h>
                #else
                #include <pthread.h>
                #endif
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                typedef struct { int64_t result; uint64_t live; int pooled; const char *error; } Report;
                static void run(Report *report) {
                    FrogletStatus status = FROGLET_OK;
                    report->result = {{emitted.EntryPointName}}({{iterations}}, &status);
                    report->error = status.code;
                    report->live = froglet_live_cells;
                    report->pooled = 0;
                    for (int c = 0; c < FROGLET_POOL_CLASSES; c++)
                        report->pooled += froglet_pool_depth[c];
                    froglet_pool_drain();
                }
                #if defined(_WIN32)
                static DWORD WINAPI start(LPVOID argument) { run((Report *)argument); return 0; }
                #else
                static void *start(void *argument) { run((Report *)argument); return NULL; }
                #endif
                int main(void) {
                    Report reports[{{threads}}];
                #if defined(_WIN32)
                    HANDLE ids[{{threads}}];
                    for (int t = 0; t < {{threads}}; t++)
                        ids[t] = CreateThread(NULL, 0, start, &reports[t], 0, NULL);
                    WaitForMultipleObjects({{threads}}, ids, TRUE, INFINITE);
                    for (int t = 0; t < {{threads}}; t++)
                        CloseHandle(ids[t]);
                #else
                    pthread_t ids[{{threads}}];
                    for (int t = 0; t < {{threads}}; t++)
                        pthread_create(&ids[t], NULL, start, &reports[t]);
                    for (int t = 0; t < {{threads}}; t++)
                        pthread_join(ids[t], NULL);
                #endif
                    for (int t = 0; t < {{threads}}; t++) {
                        if (reports[t].error != NULL) printf("error %s\n", reports[t].error);
                        else printf("%lld live=%llu pooled%s\n", (long long)reports[t].result,
                            (unsigned long long)reports[t].live, reports[t].pooled > 0 ? ">0" : "=0");
                    }
                    return 0;
                }
                """);
            string binary = Path.Combine(work, OperatingSystem.IsWindows() ? "kernel.exe" : "kernel");
            (int exitCode, string output, string error) build = BoundedProcess.Run(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. sanitizer,
                    .. FletCCompilationResult.WorkerCompilerArguments, "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                    "-o", binary, .. OperatingSystem.IsWindows() ? (string[])[] : ["-lm"]], work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, [], work);
            Assert.True(run.exitCode == 0 && !run.error.Contains("ThreadSanitizer", StringComparison.Ordinal),
                $"The native binary failed or raced ({string.Join(' ', sanitizer)}):{Environment.NewLine}{run.error}");
            return run.output.Trim().Split('\n').Select(line => line.Trim()).ToArray();
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }
}
