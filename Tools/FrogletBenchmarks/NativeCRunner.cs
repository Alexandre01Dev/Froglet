using System.Diagnostics;
using System.Globalization;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;

namespace FrogletBenchmarks;

/// <summary>What a kernel returns, which decides the C type of its entry point and how its checksum is read.</summary>
internal enum KernelResultKind
{
    /// <summary>An <c>Int</c>: the checksum is the value itself.</summary>
    Int,

    /// <summary>
    /// A <c>Float</c>: the checksum is the IEEE bit pattern of the value, so two runtimes agree only when they
    /// rounded every operation the same way — the strictest same-program test a float kernel can have.
    /// </summary>
    Float
}

/// <summary>
/// Runs a kernel through the native C backend: emits C, builds it with the host's C compiler, runs the
/// binary and brings its timings back.
/// </summary>
/// <remarks>
/// <para>
/// The binary times itself rather than being timed from here, because the interesting number is the kernel
/// and not the process: starting a process costs more than the whole measurement.
/// </para>
/// <para>
/// Two builds are made on purpose. One carries the allocation counters, which is where the byte figure
/// comes from, and one does not, which is where the time figure comes from. The counters are two increments
/// in the allocation path — cheap, but not free, and a figure taken with them on would partly be a figure of
/// the instrument.
/// </para>
/// </remarks>
internal sealed class NativeCRunner(BenchmarkOptions options)
{
    /// <summary>What the native binary reported, or <see langword="null"/> when it could not be built.</summary>
    internal sealed record Outcome(
        long Checksum, IReadOnlyList<double> Elapsed, long AllocatedBytes, long LiveCells, long ReusedCells);

    /// <summary>The C compiler to use, or null when the machine has none.</summary>
    internal static string? FindCompiler(string? preferred)
    {
        foreach (string candidate in preferred is null ? ["clang", "gcc", "cc"] : (string[])[preferred])
        {
            try
            {
                if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (
                exception is System.ComponentModel.Win32Exception or InvalidOperationException
                    or FileNotFoundException)
            {
                // Not installed here; try the next one.
            }
        }

        return null;
    }

    internal Outcome? TryRun(BytecodeModule module, string compiler, out string? failure)
    {
        failure = null;
        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        if (!emitted.IsSuccess)
        {
            failure = $"the C backend declined this kernel: {emitted.FailureReason}";
            return null;
        }

        return Build(compiler, emitted.Source!, emitted.EntryPointName!, out failure);
    }

    /// <summary>Builds and runs one hand-written C counterpart, as a reference for the other columns.</summary>
    internal Outcome? TryRunHandWritten(string compiler, string source, out string? failure) =>
        Build(compiler, source, NativeBinary.HandWrittenEntryPoint, out failure);

    private Outcome? Build(string compiler, string kernelSource, string entryPoint, out string? failure)
    {
        using NativeBinary? binary = NativeBinary.TryBuild(
            compiler, kernelSource, entryPoint, KernelResultKind.Int, out failure);
        if (binary is null)
            return null;

        NativeBinary.Counters counters = binary.RunCounted(options.Iterations, options.WarmupCount);
        NativeBinary.Timings timings = binary.RunTimed(options.Iterations, options.WarmupCount, options.RepeatCount);
        return new Outcome(
            timings.Checksum, timings.Elapsed, counters.AllocatedBytes, counters.LiveCells, counters.ReusedCells);
    }

    internal static (int ExitCode, string Output, string Error) Execute(
        string file, string[] arguments, string workingDirectory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        // Both streams are drained concurrently: a child that fills one while this side waits on the other
        // would otherwise deadlock.
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error.GetAwaiter().GetResult());
    }
}

/// <summary>
/// One kernel built twice — a timed binary and a counted one — kept on disk so it can be run as many times
/// as the measurement needs without paying the C compiler again.
/// </summary>
internal sealed class NativeBinary : IDisposable
{
    /// <summary>The name every hand-written C counterpart gives its kernel.</summary>
    internal const string HandWrittenEntryPoint = "hand_written_kernel";

    /// <summary>The allocation counters of one counted run.</summary>
    internal sealed record Counters(long AllocatedBytes, long LiveCells, long ReusedCells, long Blocks = 0,
        long Retains = 0, long Releases = 0, long Born = 0);

    /// <summary>The samples of one timed run, and the checksum it ended with.</summary>
    internal sealed record Timings(IReadOnlyList<double> Elapsed, long Checksum);

    private readonly string _work;
    private readonly string _timed;

    /// <summary>
    /// What the peak-memory log calls this binary (kernel and column); set by the suite. When FROGLET_BENCH_RSS_LOG
    /// names a file, each timed run appends its label and the process's peak resident set, in KiB, to it: the
    /// suite's report counts bytes allocated, which says nothing about what the allocator keeps from the system.
    /// </summary>
    internal string Label { get; set; } = "";
    private readonly string _counted;

    private NativeBinary(string work, string timed, string counted)
    {
        _work = work;
        _timed = timed;
        _counted = counted;
    }

    /// <summary>What a native binary's runtime allocates with.</summary>
    internal enum BenchAllocator
    {
        /// <summary>The C library's malloc, the default.</summary>
        Malloc,

        /// <summary>mimalloc, a heap per world (ThirdParty/mimalloc).</summary>
        Mimalloc,

        /// <summary>The C library's malloc in a process whose manifest asks for Windows' Segment Heap.</summary>
        SegmentHeap
    }

    /// <summary>
    /// A binary built elsewhere — a Rust or C++ counterpart — that speaks the same protocol but has no counted
    /// build: its allocation is not measured.
    /// </summary>
    internal static NativeBinary TimedOnly(string work, string timed) => new(work, timed, timed);

    /// <summary>The C the backend emits for a module's <c>kernel</c>, or why it refused.</summary>
    internal static FletCCompilationResult Emit(BytecodeModule module, FletHost host) =>
        // The host goes in because the typed lowering resolves native members through it: without one, a
        // kernel that calls `str` or reads `.length` is refused for want of a host rather than for what the
        // backend actually cannot represent, which is the refusal worth reporting.
        new FletCCompiler(module, host).CompileFunction("kernel");

    /// <summary>Builds both binaries, or says why the C did not compile.</summary>
    /// <param name="extraArguments">More compiler arguments, sources included: the hybrid column's runtime and JIT.</param>
    internal static NativeBinary? TryBuild(
        string compiler, string kernelSource, string entryPoint, KernelResultKind resultKind, out string? failure,
        IReadOnlyList<string>? extraArguments = null)
    {
        failure = null;
        string work = Directory.CreateTempSubdirectory("froglet-native-benchmark").FullName;
        File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
        File.WriteAllText(Path.Combine(work, "kernel.c"), kernelSource);
        File.WriteAllText(Path.Combine(work, "main.c"), BuildHarness(entryPoint, resultKind));

        string[] shared =
        [
            "-std=c11", "-O2", "-I", work,
            Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
            Path.Combine(work, "main.c"), .. AllocatorArguments(compiler), .. extraArguments ?? [],
            // FROGLET_BENCH_FUEL=1 builds with the fuel checks on (Docs/froglet/memory.md), with no budget: what they
            // cost when compiled in, the figure the memory work reports.
            .. Environment.GetEnvironmentVariable("FROGLET_BENCH_FUEL") == "1" ? ["-DFROGLET_FUEL"] : Array.Empty<string>(),
            // libm is part of the C library under MSVC, where clang's linker refuses -lm (no m.lib).
            .. OperatingSystem.IsWindows() ? Array.Empty<string>() : ["-lm"]
        ];

        string timed = Path.Combine(work, "timed");
        string counted = Path.Combine(work, "counted");
        failure = Compile(compiler, [.. shared, "-o", timed], work)
            ?? Compile(compiler, [.. shared, "-DFROGLET_TRACK_ALLOCATIONS", "-o", counted], work);
        if (failure is null)
            return new NativeBinary(work, timed, counted);

        DeleteQuietly(work);
        return null;
    }

    private static readonly Dictionary<string, string?> s_mimallocObjects = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> s_segmentHeapObjects = new(StringComparer.Ordinal);

    /// <summary>
    /// The runtime's allocator for a native column, from FROGLET_BENCH_MALLOC: the C library's malloc (unset,
    /// <c>malloc</c> or <c>system</c>: the default, as frog build --lib's), <c>mimalloc</c>, or on Windows
    /// <c>segment</c> — malloc in an executable whose manifest asks for the Segment Heap. mimalloc is compiled once
    /// per compiler and linked as an object, so the suite does not pay its 3.5 s per kernel. Hand-written C is given
    /// the same arguments: mimalloc changes nothing for it (it does not call the runtime's allocator), the Segment
    /// Heap does (it is the process's heap, its malloc's included).
    /// </summary>
    private static string[] AllocatorArguments(string compiler) =>
        AllocatorArguments(compiler, ParseAllocator(Environment.GetEnvironmentVariable("FROGLET_BENCH_MALLOC")));

    /// <summary>FROGLET_BENCH_MALLOC's value as an allocator; anything else stops the benchmark.</summary>
    internal static BenchAllocator ParseAllocator(string? value) => value switch
    {
        null or "" or "malloc" or "system" => BenchAllocator.Malloc,
        "mimalloc" => BenchAllocator.Mimalloc,
        "segment" when OperatingSystem.IsWindows() => BenchAllocator.SegmentHeap,
        "segment" => throw new InvalidOperationException("FROGLET_BENCH_MALLOC=segment: the Segment Heap is Windows'."),
        _ => throw new InvalidOperationException($"FROGLET_BENCH_MALLOC='{value}': malloc, mimalloc or segment.")
    };

    /// <summary>The arguments that build a native binary on the given allocator.</summary>
    internal static string[] AllocatorArguments(string compiler, BenchAllocator allocator)
    {
        if (allocator == BenchAllocator.SegmentHeap)
            return [SegmentHeapObject(compiler)];
        if (allocator == BenchAllocator.Malloc)
            return [];
        if (FletCMimalloc.SourceDirectory is not { } directory)
            throw new InvalidOperationException("FROGLET_BENCH_MALLOC=mimalloc: mimalloc's sources were not found.");
        string? objectFile;
        lock (s_mimallocObjects)
        {
            if (!s_mimallocObjects.TryGetValue(compiler, out objectFile))
            {
                string work = Directory.CreateTempSubdirectory("froglet-mimalloc").FullName;
                objectFile = Path.Combine(work, "mimalloc.o");
                (int exitCode, _, _) = NativeCRunner.Execute(compiler,
                    ["-std=c11", "-O2", "-DMI_BUILD_RELEASE", "-Dmi_decl_export=", "-I", Path.Combine(directory, "include"),
                        "-c", Path.Combine(directory, "src", "static.c"), "-o", objectFile], work);
                // Asked for and not built: a malloc figure under mimalloc's name would be worse than stopping.
                if (exitCode != 0)
                    throw new InvalidOperationException($"FROGLET_BENCH_MALLOC=mimalloc: mimalloc did not build with {compiler}.");
                s_mimallocObjects[compiler] = objectFile;
            }
        }
        return objectFile is null ? [] : ["-DFROGLET_MIMALLOC", "-I", Path.Combine(directory, "include"), objectFile];
    }

    /// <summary>
    /// A resource object holding the manifest that asks Windows for the Segment Heap (heapType, Windows 10 2004 and
    /// later): the process heap and every heap the process creates, the C library's included, become segment heaps.
    /// Built once per compiler with the windres beside it (MinGW).
    /// </summary>
    private static string SegmentHeapObject(string compiler)
    {
        lock (s_segmentHeapObjects)
        {
            if (s_segmentHeapObjects.TryGetValue(compiler, out string? cached))
                return cached;
            string work = Directory.CreateTempSubdirectory("froglet-segment-heap").FullName;
            File.WriteAllText(Path.Combine(work, "segment-heap.manifest"), """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
                  <application xmlns="urn:schemas-microsoft-com:asm.v3">
                    <windowsSettings>
                      <heapType xmlns="http://schemas.microsoft.com/SMI/2020/WindowsSettings">SegmentHeap</heapType>
                    </windowsSettings>
                  </application>
                </assembly>
                """);
            File.WriteAllText(Path.Combine(work, "segment-heap.rc"), "1 24 \"segment-heap.manifest\"\n");
            string windres = Path.GetDirectoryName(compiler) is { Length: > 0 } toolDirectory
                ? Path.Combine(toolDirectory, "windres")
                : "windres";
            string objectFile = Path.Combine(work, "segment-heap.o");
            (int exitCode, _, string error) = NativeCRunner.Execute(windres,
                ["segment-heap.rc", "-O", "coff", "-o", objectFile], work);
            if (exitCode != 0)
                throw new InvalidOperationException($"FROGLET_BENCH_MALLOC=segment: windres failed: {error.Trim()}");
            s_segmentHeapObjects[compiler] = objectFile;
            return objectFile;
        }
    }

    /// <summary>Runs the counted build once, after its warm-up, and reads the allocation counters.</summary>
    internal Counters RunCounted(long iterations, int warmups)
    {
        Dictionary<string, long> counters = new(StringComparer.Ordinal);
        foreach (string line in RunBinary(_counted, iterations, warmups, repeats: 0))
        {
            string[] parts = line.Split(' ');
            if (parts.Length == 2 && parts[0] is "bytes" or "live" or "reused" or "blocks" or "retains" or "releases" or "born" &&
                long.TryParse(parts[1], CultureInfo.InvariantCulture, out long value))
            {
                counters[parts[0]] = value;
            }
        }

        return new Counters(
            counters.GetValueOrDefault("bytes"),
            counters.GetValueOrDefault("live"),
            counters.GetValueOrDefault("reused"),
            counters.GetValueOrDefault("blocks"),
            counters.GetValueOrDefault("retains"),
            counters.GetValueOrDefault("releases"),
            counters.GetValueOrDefault("born"));
    }

    /// <summary>Runs the timed build once: its own warm-ups, then one sample per repeat.</summary>
    internal Timings RunTimed(long iterations, int warmups, int repeats)
    {
        List<double> elapsed = [];
        long checksum = 0;
        foreach (string line in RunBinary(_timed, iterations, warmups, repeats))
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 2)
                continue;
            if (parts[0] == "elapsed" &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out double milliseconds))
            {
                elapsed.Add(milliseconds);
            }
            else if (parts[0] == "maxrss_kb" && Environment.GetEnvironmentVariable("FROGLET_BENCH_RSS_LOG") is { Length: > 0 } log)
            {
                File.AppendAllText(log, $"{Label}\t{parts[1].Trim()}{Environment.NewLine}");
            }
            else if (parts[0] == "checksum" &&
                long.TryParse(parts[1], CultureInfo.InvariantCulture, out long value))
            {
                checksum = value;
            }
        }

        return new Timings(elapsed, checksum);
    }

    public void Dispose() => DeleteQuietly(_work);

    private static string BuildHarness(string entryPoint, KernelResultKind resultKind)
    {
        string returnType = resultKind == KernelResultKind.Float ? "double" : "int64_t";
        // clock_gettime and CLOCK_MONOTONIC are POSIX, not ISO C: glibc hides them under -std=c11 unless asked
        // (macOS shows them anyway, which is why the harness built there and not on Linux).
        return $$"""
            #define _POSIX_C_SOURCE 200809L
            #include "froglet-rt.h"
            #include <stdio.h>
            #include <stdlib.h>
            #include <string.h>
            #include <time.h>
            #if defined(_WIN32)
            #define WIN32_LEAN_AND_MEAN
            #include <windows.h>
            #include <psapi.h>
            #elif !defined(__linux__)
            #include <sys/resource.h>
            #endif

            {{returnType}} {{entryPoint}}(int64_t, FrogletStatus *);

            /* The checksum is printed as a 64-bit integer whatever the kernel returns: a Float kernel's value
               is compared by its bit pattern, so agreement means every operation rounded the same way. */
            static long long checksum_bits({{returnType}} value) {
                long long bits = 0;
                memcpy(&bits, &value, sizeof value < sizeof bits ? sizeof value : sizeof bits);
                return bits;
            }

            int main(int argc, char **argv) {
                (void)argc;
                long long iterations = atoll(argv[1]);
                int warmups = atoi(argv[2]);
                int repeats = atoi(argv[3]);
                FrogletStatus status = FROGLET_OK;
                volatile {{returnType}} sink = 0;

                for (int warm = 0; warm <= warmups; warm++)
                    sink = {{entryPoint}}(iterations, &status);

            #ifdef FROGLET_TRACK_ALLOCATIONS
                /* Counted after the warm-up, so the figure is what a steady iteration costs rather than what
                   filling the cell pool cost once. */
                froglet_allocated_bytes = 0;
                froglet_reused_cells = 0;
                froglet_profile_retains = 0;
                froglet_profile_releases = 0;
                froglet_profile_born = 0;
                /* Blocks: what the pass took from the allocator (the world's count), pool reuse apart. */
                FrogletMemoryStats before_stats, after_stats;
                before_stats.size = sizeof before_stats;
                after_stats.size = sizeof after_stats;
                froglet_world_stats(froglet_world_current(), &before_stats);
                sink = {{entryPoint}}(iterations, &status);
                froglet_world_stats(froglet_world_current(), &after_stats);
                printf("bytes %llu\n", (unsigned long long)froglet_allocated_bytes);
                printf("blocks %llu\n", (unsigned long long)(after_stats.allocations - before_stats.allocations));
                printf("live %llu\n", (unsigned long long)froglet_live_cells);
                printf("reused %llu\n", (unsigned long long)froglet_reused_cells);
                printf("retains %llu\n", (unsigned long long)froglet_profile_retains);
                printf("releases %llu\n", (unsigned long long)froglet_profile_releases);
                printf("born %llu\n", (unsigned long long)froglet_profile_born);
            #endif

                for (int repeat = 0; repeat < repeats; repeat++) {
            #if defined(_WIN32)
                    /* The UCRT has no clock_gettime: the performance counter is Windows' monotonic clock. */
                    LARGE_INTEGER frequency, before, after;
                    QueryPerformanceFrequency(&frequency);
                    QueryPerformanceCounter(&before);
                    sink = {{entryPoint}}(iterations, &status);
                    QueryPerformanceCounter(&after);
                    printf("elapsed %.6f\n", (double)(after.QuadPart - before.QuadPart) * 1000.0 / (double)frequency.QuadPart);
            #else
                    struct timespec before, after;
                    clock_gettime(CLOCK_MONOTONIC, &before);
                    sink = {{entryPoint}}(iterations, &status);
                    clock_gettime(CLOCK_MONOTONIC, &after);
                    printf("elapsed %.6f\n",
                        (after.tv_sec - before.tv_sec) * 1000.0 +
                        (after.tv_nsec - before.tv_nsec) / 1000000.0);
            #endif
                }

                printf("checksum %lld\n", checksum_bits(sink));
            #if defined(__linux__)
                /* VmHWM, not getrusage: Linux keeps ru_maxrss across exec, so a child of the .NET process would
                   report the parent's peak. VmHWM starts again at exec. */
                FILE *status_file = fopen("/proc/self/status", "r");
                char status_line[256];
                while (status_file != NULL && fgets(status_line, sizeof status_line, status_file) != NULL)
                    if (strncmp(status_line, "VmHWM:", 6) == 0)
                        printf("maxrss_kb %ld\n", atol(status_line + 6));
                if (status_file != NULL)
                    fclose(status_file);
            #elif defined(_WIN32)
                /* The peak working set, Windows' VmHWM. K32GetProcessMemoryInfo is in kernel32: no -lpsapi. */
                PROCESS_MEMORY_COUNTERS memory_counters;
                memset(&memory_counters, 0, sizeof memory_counters);
                if (K32GetProcessMemoryInfo(GetCurrentProcess(), &memory_counters, sizeof memory_counters))
                    printf("maxrss_kb %ld\n", (long)(memory_counters.PeakWorkingSetSize / 1024));
            #else
                struct rusage usage;
                if (getrusage(RUSAGE_SELF, &usage) == 0)
            #if defined(__APPLE__)
                    printf("maxrss_kb %ld\n", (long)(usage.ru_maxrss / 1024));
            #else
                    printf("maxrss_kb %ld\n", (long)usage.ru_maxrss);
            #endif
            #endif
                froglet_pool_drain();
                if (status.code != NULL)
                    fprintf(stderr, "%s: %s\n", status.code, status.message);
                return status.code != NULL;
            }
            """;
    }

    private static string? Compile(string compiler, string[] arguments, string work)
    {
        (int exitCode, string output, string error) = NativeCRunner.Execute(compiler, arguments, work);
        // clang-cl style linkers write their errors to stdout: both streams, and the exit code, say why.
        return exitCode == 0 ? null
            : $"the C did not build (exit {exitCode}):{Environment.NewLine}{error.Trim()}{Environment.NewLine}{output.Trim()}".TrimEnd();
    }

    private string[] RunBinary(string binary, long iterations, int warmups, int repeats)
    {
        (int exitCode, string output, string error) = NativeCRunner.Execute(
            binary,
            [
                iterations.ToString(CultureInfo.InvariantCulture),
                warmups.ToString(CultureInfo.InvariantCulture),
                repeats.ToString(CultureInfo.InvariantCulture)
            ],
            _work);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"The native kernel failed with exit code {exitCode}: {error.Trim()}");
        }

        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary directory is not a benchmark failure: on Windows a binary that just exited can
            // stay locked for a moment while it is scanned.
        }
    }
}
