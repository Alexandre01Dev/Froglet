using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using FrogletBenchmarks.Suite;

namespace FrogletBenchmarks.Workers;

/// <summary>
/// <c>dotnet run -c Release --project Tools/FrogletBenchmarks -- native-threads [--kernel a,b] [--threads 1,4,8]
/// [--runs N] [--repeats N] [--scale X] [--allocators malloc,segment,mimalloc] [--cc PATH] [--report path]</c>: the
/// native runtime's allocators under threads. Each suite kernel is emitted as C once, built with
/// <c>FROGLET_RT_WORKERS</c> (a world per thread: its own pool, collector and, on mimalloc, heap) once per allocator —
/// the C library's <c>malloc</c>, on Windows the same in a Segment Heap process, and mimalloc — and run on 1, 4, 8 …
/// threads at once, each thread doing the same passes.
/// </summary>
/// <remarks>
/// <para>
/// Every run is a fresh process per build, and the builds' order rotates from run to run, so a machine that slows
/// down or speeds up during the measurement weighs on all of them alike. The
/// time is the process's wall time from the first thread's start to the last one's end, worlds opened and closed
/// included; the memory is the process's peak working set (VmHWM on Linux) and, on Windows, its peak private bytes.
/// </para>
/// <para>
/// This is what mimalloc's heaps per thread are for: on <c>malloc</c> every thread's cells come from the one process
/// heap, whose lock (or low-fragmentation buckets) they share.
/// </para>
/// </remarks>
internal static class NativeThreadsBenchmark
{
    private static readonly string[] DefaultKernels =
        ["strings", "string-build", "map-string", "record-list", "list", "persistent-map", "ecs", "closures"];

    public static int Run(string[] args)
    {
        string? compiler = NativeCRunner.FindCompiler(ReadOption(args, "--cc") ?? Environment.GetEnvironmentVariable("FROGLET_CC"));
        if (compiler is null)
        {
            Console.Error.WriteLine("No C compiler was found; use --cc PATH or FROGLET_CC.");
            return 2;
        }
        if (!FletCMimalloc.IsAvailable)
        {
            Console.Error.WriteLine("mimalloc's sources were not found (ThirdParty/mimalloc or FROGLET_MIMALLOC_DIR).");
            return 2;
        }

        string[] kernelNames = ReadOption(args, "--kernel") is { } kernelText
            ? kernelText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : DefaultKernels;
        int[] threadCounts = ReadOption(args, "--threads") is { } threadText
            ? threadText.Split(',').Select(text => int.Parse(text, CultureInfo.InvariantCulture)).ToArray()
            : DefaultThreadCounts();
        int runs = ReadOption(args, "--runs") is { } runText ? int.Parse(runText, CultureInfo.InvariantCulture) : 5;
        int repeats = ReadOption(args, "--repeats") is { } repeatText ? int.Parse(repeatText, CultureInfo.InvariantCulture) : 3;
        double scale = ReadOption(args, "--scale") is { } scaleText ? double.Parse(scaleText, CultureInfo.InvariantCulture) : 1.0;
        string? reportPath = ReadOption(args, "--report");

        NativeBinary.BenchAllocator[] allocators = ReadOption(args, "--allocators") is { } allocatorText
            ? allocatorText.Split(',').Select(NativeBinary.ParseAllocator).ToArray()
            : OperatingSystem.IsWindows()
                ? [NativeBinary.BenchAllocator.Malloc, NativeBinary.BenchAllocator.SegmentHeap, NativeBinary.BenchAllocator.Mimalloc]
                : [NativeBinary.BenchAllocator.Malloc, NativeBinary.BenchAllocator.Mimalloc];
        if (allocators[0] != NativeBinary.BenchAllocator.Malloc)
            throw new ArgumentException("--allocators starts with malloc: the ratios are against it.");

        string repository = Environment.CurrentDirectory;
        MachineInfo machine = MachineInfo.Collect(compiler, repository);
        StringBuilder report = new();
        report.AppendLine(CultureInfo.InvariantCulture, $"# Native threads: {string.Join(", ", allocators.Select(Name))} ({DateTime.Now:yyyy-MM-dd HH:mm})");
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"{machine.Processor}, {machine.LogicalCores} logical cores, {machine.Memory}, {machine.OperatingSystem}, " +
            $"{machine.CCompiler} (`-std=c11 -O2 -DFROGLET_RT_WORKERS`), commit {machine.Commit}.");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"{runs} runs, each a fresh process per build, the builds' order rotating from run to run; each thread runs the kernel {repeats} times " +
            $"at the suite's iteration count × {scale.ToString(CultureInfo.InvariantCulture)}.");
        report.AppendLine();
        report.AppendLine("Wall time: median of the runs (lowest–highest), ms. *x / malloc*: the median of the ratios of the two builds' times in each run (lowest–highest); below 1, x is faster. Peak: median of the runs, KiB, working set / private bytes (private: Windows only).");
        report.AppendLine();
        report.Append("| Kernel | Threads |");
        foreach (NativeBinary.BenchAllocator allocator in allocators)
            report.Append(CultureInfo.InvariantCulture, $" {Name(allocator)} (ms) |");
        foreach (NativeBinary.BenchAllocator allocator in allocators.Skip(1))
            report.Append(CultureInfo.InvariantCulture, $" {Name(allocator)} / malloc |");
        foreach (NativeBinary.BenchAllocator allocator in allocators)
            report.Append(CultureInfo.InvariantCulture, $" {Name(allocator)} peak |");
        report.AppendLine();
        report.AppendLine("|---|---:|" + string.Concat(Enumerable.Repeat("---:|", allocators.Length * 3 - 1)));

        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        Dictionary<NativeBinary.BenchAllocator, List<double>> allRatios = allocators.Skip(1).ToDictionary(a => a, _ => new List<double>());
        foreach (string name in kernelNames)
        {
            SuiteKernel kernel = KernelCatalog.Find(name)
                ?? throw new ArgumentException($"'{name}' is not a suite kernel.");
            int iterations = Math.Max(1, (int)Math.Round(kernel.SuiteIterations * scale));
            string source = $"Int iterationCount = {iterations};{Environment.NewLine}{kernel.FrogletSource}";
            FletCompilationResult compilation = FletCompilation.Create(source, $"{kernel.Name}.flet").Compile(host);
            if (!compilation.IsSuccess)
                throw new InvalidOperationException($"The kernel '{name}' does not compile.");
            BytecodeModule module = compilation.Module!;
            FletCCompilationResult emitted = NativeBinary.Emit(module, host);
            if (!emitted.IsSuccess)
            {
                Console.WriteLine($"{name}: refused natively ({emitted.FailureReason!.Code}), skipped.");
                continue;
            }

            string work = Directory.CreateTempSubdirectory("froglet-native-threads").FullName;
            try
            {
                string[] binaries = allocators.Select(a => Build(compiler, emitted, kernel.ResultKind, work, a)).ToArray();
                foreach (int threads in threadCounts)
                {
                    List<Sample>[] samples = allocators.Select(_ => new List<Sample>()).ToArray();
                    List<double>[] ratios = allocators.Select(_ => new List<double>()).ToArray();
                    for (int run = 0; run < runs; run++)
                    {
                        Sample[] round = new Sample[allocators.Length];
                        for (int step = 0; step < allocators.Length; step++)
                        {
                            int which = (run + step) % allocators.Length;
                            round[which] = RunOnce(binaries[which], iterations, threads, repeats, work);
                        }
                        for (int which = 0; which < allocators.Length; which++)
                        {
                            if (round[which].Checksum != round[0].Checksum)
                                throw new InvalidOperationException($"{name} on {threads} threads: the builds disagree.");
                            samples[which].Add(round[which]);
                            ratios[which].Add(round[which].Milliseconds / round[0].Milliseconds);
                        }
                    }
                    StringBuilder line = new($"| {name} | {threads} |");
                    for (int which = 0; which < allocators.Length; which++)
                        line.Append(CultureInfo.InvariantCulture, $" {Spread(samples[which].Select(s => s.Milliseconds))} |");
                    for (int which = 1; which < allocators.Length; which++)
                    {
                        line.Append(CultureInfo.InvariantCulture, $" {Spread(ratios[which], "0.000")} |");
                        allRatios[allocators[which]].Add(Median(ratios[which]));
                    }
                    for (int which = 0; which < allocators.Length; which++)
                        line.Append(CultureInfo.InvariantCulture, $" {Peak(samples[which])} |");
                    report.AppendLine(line.ToString());
                    Console.WriteLine(line.ToString());
                }
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (IOException) { }
            }
        }

        report.AppendLine();
        foreach ((NativeBinary.BenchAllocator allocator, List<double> values) in allRatios)
        {
            string summary = string.Create(CultureInfo.InvariantCulture,
                $"Geometric mean of the per-row medians of {Name(allocator)} / malloc: {GeometricMean(values):0.000} over {values.Count} rows.");
            report.AppendLine(summary);
            report.AppendLine();
            Console.WriteLine(summary);
        }
        if (reportPath is not null)
        {
            File.WriteAllText(reportPath, report.ToString());
            Console.WriteLine($"Report written to {reportPath}");
        }
        return 0;
    }

    private static string Name(NativeBinary.BenchAllocator allocator) => allocator switch
    {
        NativeBinary.BenchAllocator.Mimalloc => "mimalloc",
        NativeBinary.BenchAllocator.SegmentHeap => "segment heap",
        _ => "malloc"
    };

    private sealed record Sample(double Milliseconds, long Checksum, long PeakWorkingSetKib, long PeakPrivateKib);

    private static int[] DefaultThreadCounts()
    {
        List<int> counts = [1, 4, 8];
        if (!counts.Contains(Environment.ProcessorCount))
            counts.Add(Environment.ProcessorCount);
        counts.Sort();
        return [.. counts];
    }

    private static string Build(string compiler, FletCCompilationResult emitted, KernelResultKind resultKind, string work,
        NativeBinary.BenchAllocator allocator)
    {
        string directory = Path.Combine(work, allocator.ToString());
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(directory, "froglet-rt.c"), FletCCompiler.RuntimeSource);
        File.WriteAllText(Path.Combine(directory, "kernel.c"), emitted.Source!);
        File.WriteAllText(Path.Combine(directory, "main.c"), Harness(emitted.EntryPointName!, resultKind));
        string binary = Path.Combine(directory, "threads");
        (int exitCode, _, string error) = NativeCRunner.Execute(compiler,
        [
            "-std=c11", "-O2", "-DFROGLET_RT_WORKERS", "-I", directory,
            Path.Combine(directory, "kernel.c"), Path.Combine(directory, "froglet-rt.c"), Path.Combine(directory, "main.c"),
            .. NativeBinary.AllocatorArguments(compiler, allocator),
            "-o", binary, "-lm", "-pthread"
        ], directory);
        if (exitCode != 0)
            throw new InvalidOperationException($"The threads harness did not build ({Name(allocator)}):{Environment.NewLine}{error}");
        return OperatingSystem.IsWindows() ? binary + ".exe" : binary;
    }

    private static Sample RunOnce(string binary, int iterations, int threads, int repeats, string work)
    {
        (int exitCode, string output, string error) = NativeCRunner.Execute(binary,
            [iterations.ToString(CultureInfo.InvariantCulture), threads.ToString(CultureInfo.InvariantCulture),
                repeats.ToString(CultureInfo.InvariantCulture)], work);
        if (exitCode != 0)
            throw new InvalidOperationException($"{binary} failed with exit code {exitCode}: {error.Trim()} {output.Trim()}");
        double elapsed = 0;
        long checksum = 0, peak = 0, peakPrivate = 0;
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 2)
                continue;
            switch (parts[0])
            {
                case "elapsed": elapsed = double.Parse(parts[1], CultureInfo.InvariantCulture); break;
                case "checksum": checksum = long.Parse(parts[1], CultureInfo.InvariantCulture); break;
                case "peak_kb": peak = long.Parse(parts[1], CultureInfo.InvariantCulture); break;
                case "peak_private_kb": peakPrivate = long.Parse(parts[1], CultureInfo.InvariantCulture); break;
                case "mismatch": throw new InvalidOperationException($"{binary}: threads disagreed on the checksum.");
            }
        }
        return new Sample(elapsed, checksum, peak, peakPrivate);
    }

    private static string Harness(string entryPoint, KernelResultKind resultKind)
    {
        string returnType = resultKind == KernelResultKind.Float ? "double" : "int64_t";
        return $$"""
            #define _POSIX_C_SOURCE 200809L
            #include "froglet-rt.h"
            #include <pthread.h>
            #include <stdio.h>
            #include <stdlib.h>
            #include <string.h>
            #include <time.h>
            #if defined(_WIN32)
            #define WIN32_LEAN_AND_MEAN
            #include <windows.h>
            #include <psapi.h>
            #endif

            {{returnType}} {{entryPoint}}(int64_t, FrogletStatus *);

            typedef struct { long long iterations; int repeats; long long checksum; const char *error; } Job;

            static long long checksum_bits({{returnType}} value) {
                long long bits = 0;
                memcpy(&bits, &value, sizeof value < sizeof bits ? sizeof value : sizeof bits);
                return bits;
            }

            /* Each thread opens its own world on its first allocation (FROGLET_RT_WORKERS) and closes it when it
               ends: the cost of a worker's runtime is part of the time. */
            static void *run(void *argument) {
                Job *job = (Job *)argument;
                FrogletStatus status = FROGLET_OK;
                volatile {{returnType}} sink = 0;
                for (int repeat = 0; repeat < job->repeats; repeat++)
                    sink = {{entryPoint}}(job->iterations, &status);
                job->checksum = checksum_bits(sink);
                job->error = status.code;
                return NULL;
            }

            int main(int argc, char **argv) {
                if (argc < 4)
                    return 2;
                long long iterations = atoll(argv[1]);
                int threads = atoi(argv[2]);
                int repeats = atoi(argv[3]);
                pthread_t *ids = calloc((size_t)threads, sizeof *ids);
                Job *jobs = calloc((size_t)threads, sizeof *jobs);
                struct timespec before, after;
                clock_gettime(CLOCK_MONOTONIC, &before);
                for (int t = 0; t < threads; t++) {
                    jobs[t].iterations = iterations;
                    jobs[t].repeats = repeats;
                    pthread_create(&ids[t], NULL, run, &jobs[t]);
                }
                for (int t = 0; t < threads; t++)
                    pthread_join(ids[t], NULL);
                clock_gettime(CLOCK_MONOTONIC, &after);
                printf("elapsed %.6f\n",
                    (after.tv_sec - before.tv_sec) * 1000.0 + (after.tv_nsec - before.tv_nsec) / 1000000.0);
                for (int t = 0; t < threads; t++) {
                    if (jobs[t].error != NULL) {
                        fprintf(stderr, "thread %d: %s\n", t, jobs[t].error);
                        return 1;
                    }
                    if (jobs[t].checksum != jobs[0].checksum)
                        printf("mismatch 1\n");
                }
                printf("checksum %lld\n", jobs[0].checksum);
            #if defined(_WIN32)
                PROCESS_MEMORY_COUNTERS memory;
                memset(&memory, 0, sizeof memory);
                if (K32GetProcessMemoryInfo(GetCurrentProcess(), &memory, sizeof memory)) {
                    printf("peak_kb %ld\n", (long)(memory.PeakWorkingSetSize / 1024));
                    printf("peak_private_kb %ld\n", (long)(memory.PeakPagefileUsage / 1024));
                }
            #elif defined(__linux__)
                FILE *status_file = fopen("/proc/self/status", "r");
                char status_line[256];
                while (status_file != NULL && fgets(status_line, sizeof status_line, status_file) != NULL)
                    if (strncmp(status_line, "VmHWM:", 6) == 0)
                        printf("peak_kb %ld\n", atol(status_line + 6));
                if (status_file != NULL)
                    fclose(status_file);
            #endif
                free(ids);
                free(jobs);
                return 0;
            }
            """;
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static string Spread(IEnumerable<double> values, string format = "0.0")
    {
        double[] array = values.ToArray();
        return string.Format(CultureInfo.InvariantCulture, "{0} ({1}–{2})",
            Median(array).ToString(format, CultureInfo.InvariantCulture),
            array.Min().ToString(format, CultureInfo.InvariantCulture),
            array.Max().ToString(format, CultureInfo.InvariantCulture));
    }

    private static string Peak(List<Sample> samples)
    {
        string workingSet = Median(samples.Select(s => (double)s.PeakWorkingSetKib)).ToString("0", CultureInfo.InvariantCulture);
        return samples.All(s => s.PeakPrivateKib == 0)
            ? workingSet
            : $"{workingSet} / {Median(samples.Select(s => (double)s.PeakPrivateKib)).ToString("0", CultureInfo.InvariantCulture)}";
    }

    private static double GeometricMean(List<double> values) =>
        values.Count == 0 ? double.NaN : Math.Exp(values.Average(Math.Log));

    private static string? ReadOption(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
