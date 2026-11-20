using System.Diagnostics;
using System.Globalization;
using Froglet.Bytecode;
using Froglet.Compilation.C;

namespace FrogletBenchmarks;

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

    /// <summary>Builds and runs the hand-written C counterpart, as a floor for the other columns.</summary>
    internal Outcome? TryRunHandWritten(string compiler, out string? failure)
    {
        failure = null;
        if (HandWrittenCKernels.TryGetSource(options.Kernel) is not { } source)
        {
            failure = "no hand-written C counterpart exists for this kernel";
            return null;
        }

        return Build(compiler, source, "hand_written_kernel", out failure);
    }

    private Outcome? Build(string compiler, string kernelSource, string entryPoint, out string? failure)
    {
        failure = null;
        string work = Directory.CreateTempSubdirectory("froglet-native-benchmark").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), kernelSource);
            File.WriteAllText(Path.Combine(work, "main.c"), BuildHarness(entryPoint));

            string[] shared =
            [
                "-std=c11", "-O2", "-I", work,
                Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                Path.Combine(work, "main.c"), "-lm"
            ];

            string timed = Path.Combine(work, "timed");
            string counted = Path.Combine(work, "counted");
            if (Compile(compiler, [.. shared, "-o", timed], work) is { } timedFailure)
            {
                failure = timedFailure;
                return null;
            }
            if (Compile(compiler, [.. shared, "-DFROGLET_TRACK_ALLOCATIONS", "-o", counted], work)
                is { } countedFailure)
            {
                failure = countedFailure;
                return null;
            }

            Dictionary<string, long> counters = ReadCounters(counted, work);
            (IReadOnlyList<double> elapsed, long checksum) = ReadTimings(timed, work);
            return new Outcome(
                checksum, elapsed,
                counters.GetValueOrDefault("bytes"),
                counters.GetValueOrDefault("live"),
                counters.GetValueOrDefault("reused"));
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a benchmark failure.
            }
        }
    }

    private string BuildHarness(string entryPoint) => $$"""
        #include "froglet-rt.h"
        #include <stdio.h>
        #include <stdlib.h>
        #include <time.h>

        int64_t {{entryPoint}}(int64_t, FrogletStatus *);

        int main(int argc, char **argv) {
            (void)argc;
            long long iterations = atoll(argv[1]);
            int warmups = atoi(argv[2]);
            int repeats = atoi(argv[3]);
            FrogletStatus status = FROGLET_OK;
            volatile int64_t sink = 0;

            for (int warm = 0; warm <= warmups; warm++)
                sink = {{entryPoint}}(iterations, &status);

        #ifdef FROGLET_TRACK_ALLOCATIONS
            /* Counted after the warm-up, so the figure is what a steady iteration costs rather than what
               filling the cell pool cost once. */
            froglet_allocated_bytes = 0;
            froglet_reused_cells = 0;
            sink = {{entryPoint}}(iterations, &status);
            printf("bytes %llu\n", (unsigned long long)froglet_allocated_bytes);
            printf("live %llu\n", (unsigned long long)froglet_live_cells);
            printf("reused %llu\n", (unsigned long long)froglet_reused_cells);
        #endif

            for (int repeat = 0; repeat < repeats; repeat++) {
                struct timespec before, after;
                clock_gettime(CLOCK_MONOTONIC, &before);
                sink = {{entryPoint}}(iterations, &status);
                clock_gettime(CLOCK_MONOTONIC, &after);
                printf("elapsed %.6f\n",
                    (after.tv_sec - before.tv_sec) * 1000.0 +
                    (after.tv_nsec - before.tv_nsec) / 1000000.0);
            }

            printf("checksum %lld\n", (long long)sink);
            froglet_pool_drain();
            return status.code != NULL;
        }
        """;

    private string? Compile(string compiler, string[] arguments, string work)
    {
        (int exitCode, _, string error) = Execute(compiler, arguments, work);
        return exitCode == 0 ? null : $"the emitted C did not build:{Environment.NewLine}{error.Trim()}";
    }

    private Dictionary<string, long> ReadCounters(string binary, string work)
    {
        Dictionary<string, long> counters = new(StringComparer.Ordinal);
        foreach (string line in RunBinary(binary, work))
        {
            string[] parts = line.Split(' ');
            if (parts.Length == 2 && parts[0] is "bytes" or "live" or "reused" &&
                long.TryParse(parts[1], CultureInfo.InvariantCulture, out long value))
            {
                counters[parts[0]] = value;
            }
        }

        return counters;
    }

    private (IReadOnlyList<double> Elapsed, long Checksum) ReadTimings(string binary, string work)
    {
        List<double> elapsed = [];
        long checksum = 0;
        foreach (string line in RunBinary(binary, work))
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 2)
                continue;
            if (parts[0] == "elapsed" &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out double milliseconds))
            {
                elapsed.Add(milliseconds);
            }
            else if (parts[0] == "checksum" &&
                long.TryParse(parts[1], CultureInfo.InvariantCulture, out long value))
            {
                checksum = value;
            }
        }

        return (elapsed, checksum);
    }

    private string[] RunBinary(string binary, string work)
    {
        (int exitCode, string output, string error) = Execute(
            binary,
            [
                options.Iterations.ToString(CultureInfo.InvariantCulture),
                options.WarmupCount.ToString(CultureInfo.InvariantCulture),
                options.RepeatCount.ToString(CultureInfo.InvariantCulture)
            ],
            work);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"The native kernel failed with exit code {exitCode}: {error.Trim()}");
        }

        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static (int ExitCode, string Output, string Error) Execute(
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
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }
}
