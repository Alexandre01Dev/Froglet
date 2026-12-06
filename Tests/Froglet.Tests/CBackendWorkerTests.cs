using Froglet.Bytecode;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.workers and the native runtime (FROGLET_SPEC.md §10.6): built with <c>FROGLET_RT_WORKERS</c>, the cell pool,
/// the cycle collector's buffers and the counters are per thread, so one emitted function runs on several threads at
/// once with no shared state — ThreadSanitizer finds no race, and each thread ends with no live cell. A program that
/// spawns a worker is refused natively, whole, with FLETC1530.
/// </summary>
public sealed class CBackendWorkerTests
{
    private const int Timeout = 240_000;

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
    public Task AProgramThatSpawnsAWorkerIsRefusedNativelyAsAWhole() => Task.Run(() =>
    {
        Froglet.Compilation.FletCompilationResult compilation = Froglet.Compilation.FletCompilation.Create("""
            fun square(n: Int): Int { return n * n; }
            var answer = Worker.spawn(square, 7).joinBlocking();
            """, "workers.flet").Compile(CBackendTests.Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletCCompilationResult program = new FletCCompiler(module, CBackendTests.Host).CompileProgram();
        Assert.False(program.IsSuccess);
        Assert.Equal("FLETC1530", program.FailureReason!.Code);
        Assert.Contains("Worker.spawn in the top-level code", program.FailureReason.Message, StringComparison.Ordinal);

        BytecodeModule channels = CBackendTests.Compile("""
            fun kernel(iterations: Int): Int {
                var channel = WorkerChannel<Int>(capacity: 2);
                channel.sendBlocking(iterations);
                return channel.receiveBlocking();
            }
            """);
        FletCCompilationResult function = new FletCCompiler(channels, CBackendTests.Host).CompileFunction("kernel");
        Assert.Equal("FLETC1530", function.FailureReason!.Code);
    });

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
                #include <pthread.h>
                #include <stdio.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                typedef struct { int64_t result; uint64_t live; int pooled; const char *error; } Report;
                static void *run(void *argument) {
                    Report *report = (Report *)argument;
                    FrogletStatus status = FROGLET_OK;
                    report->result = {{emitted.EntryPointName}}({{iterations}}, &status);
                    report->error = status.code;
                    report->live = froglet_live_cells;
                    report->pooled = 0;
                    for (int c = 0; c < FROGLET_POOL_CLASSES; c++)
                        report->pooled += froglet_pool_depth[c];
                    froglet_pool_drain();
                    return NULL;
                }
                int main(void) {
                    pthread_t ids[{{threads}}];
                    Report reports[{{threads}}];
                    for (int t = 0; t < {{threads}}; t++)
                        pthread_create(&ids[t], NULL, run, &reports[t]);
                    for (int t = 0; t < {{threads}}; t++)
                        pthread_join(ids[t], NULL);
                    for (int t = 0; t < {{threads}}; t++) {
                        if (reports[t].error != NULL) printf("error %s\n", reports[t].error);
                        else printf("%lld live=%llu pooled%s\n", (long long)reports[t].result,
                            (unsigned long long)reports[t].live, reports[t].pooled > 0 ? ">0" : "=0");
                    }
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = BoundedProcess.Run(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. sanitizer, "-pthread",
                    "-DFROGLET_RT_WORKERS", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                    "-o", binary, "-lm"], work);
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
