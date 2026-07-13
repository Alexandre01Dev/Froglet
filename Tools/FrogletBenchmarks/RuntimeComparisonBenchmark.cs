using System.Diagnostics;
using System.Globalization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;

namespace FrogletBenchmarks;

public sealed class RuntimeComparisonBenchmark(BenchmarkOptions options)
{
    private const string FrogletSource = """
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += (index % 97) * 3;
                index += 1;
            }
            return checksum;
        }

        Int checksum = kernel(iterationCount);
        """;

    private const string PythonSource = """
        import sys
        import time

        iterations = int(sys.argv[1])
        warmups = int(sys.argv[2])
        repeats = int(sys.argv[3])

        def kernel():
            checksum = 0
            index = 0
            while index < iterations:
                checksum += (index % 97) * 3
                index += 1
            return checksum

        for _ in range(warmups):
            kernel()

        elapsed = []
        checksum = 0
        for _ in range(repeats):
            start = time.perf_counter_ns()
            checksum = kernel()
            elapsed.append((time.perf_counter_ns() - start) / 1_000_000.0)

        print(checksum)
        print(",".join(format(value, ".9f") for value in elapsed))
        """;

    public async Task<int> RunAsync()
    {
        Console.WriteLine("Froglet runtime comparison");
        Console.WriteLine($"Iterations: {options.Iterations:N0}, warmups: {options.WarmupCount}, " +
            $"repeats: {options.RepeatCount}");
        Console.WriteLine("Build and run this project in Release mode for meaningful results.");
        Console.WriteLine();

        BenchmarkResult native = RunNative();
        BenchmarkResult froglet = RunFroglet();
        BenchmarkResult? python = await RunPythonAsync();
        ValidateChecksums(native, froglet, python);
        PrintResults(native, froglet, python);
        return python is null ? 3 : 0;
    }

    private BenchmarkResult RunNative()
    {
        for (int index = 0; index < options.WarmupCount; index++)
            NativeKernel(options.Iterations);

        List<double> elapsed = new(options.RepeatCount);
        long checksum = 0;
        for (int index = 0; index < options.RepeatCount; index++)
        {
            long start = Stopwatch.GetTimestamp();
            checksum = NativeKernel(options.Iterations);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return new BenchmarkResult("Native C#", checksum, elapsed);
    }

    private BenchmarkResult RunFroglet()
    {
        string source = $"Int iterationCount = {options.Iterations};{Environment.NewLine}{FrogletSource}";
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "benchmark.flet").Compile(host);
        if (!compilation.IsSuccess)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }

        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionOptions executionOptions = new()
        {
            InstructionBudget = Math.Max(1_000_000L, options.Iterations * 32L + 10_000L)
        };
        for (int index = 0; index < options.WarmupCount; index++)
            EnsureSuccess(vm.Execute(executionOptions));

        List<double> elapsed = new(options.RepeatCount);
        long checksum = 0;
        long executedInstructions = 0;
        for (int index = 0; index < options.RepeatCount; index++)
        {
            long start = Stopwatch.GetTimestamp();
            FletExecutionResult execution = vm.Execute(executionOptions);
            EnsureSuccess(execution);
            elapsed.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            executedInstructions = execution.ExecutedInstructionCount;
            if (!vm.TryGetGlobal("checksum", out FletValue value))
                throw new InvalidOperationException("Froglet benchmark did not expose its checksum global.");
            checksum = value.AsInteger();
        }
        return new BenchmarkResult("Froglet VM", checksum, elapsed, executedInstructions);
    }

    private async Task<BenchmarkResult?> RunPythonAsync()
    {
        string? executable = FindPythonExecutable();
        if (executable is null)
        {
            Console.Error.WriteLine("Python was not found. Use --python PATH or FROGLET_PYTHON to select it.");
            return null;
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(PythonSource);
        startInfo.ArgumentList.Add(options.Iterations.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(options.WarmupCount.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(options.RepeatCount.ToString(CultureInfo.InvariantCulture));

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException($"Could not start Python executable '{executable}'.");
        string output = await process.StandardOutput.ReadToEndAsync();
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Python benchmark failed:{Environment.NewLine}{error}");

        string[] lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != 2 || !long.TryParse(lines[0], CultureInfo.InvariantCulture, out long checksum))
            throw new InvalidOperationException($"Python returned an invalid benchmark result: '{output}'.");
        double[] elapsed = lines[1]
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => double.Parse(value, CultureInfo.InvariantCulture))
            .ToArray();
        if (elapsed.Length != options.RepeatCount)
            throw new InvalidOperationException("Python returned an unexpected number of measurements.");
        return new BenchmarkResult($"Python ({Path.GetFileName(executable)})", checksum, elapsed);
    }

    private string? FindPythonExecutable()
    {
        if (!string.IsNullOrWhiteSpace(options.PythonExecutable))
            return options.PythonExecutable;

        foreach (string candidate in new[] { "python3", "python" })
        {
            try
            {
                ProcessStartInfo startInfo = new(candidate, "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                using Process? process = Process.Start(startInfo);
                process?.WaitForExit(2_000);
                if (process?.ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
            {
                // Try the next conventional executable name.
            }
        }
        return null;
    }

    private static long NativeKernel(int iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
            checksum += index % 97 * 3;
        return checksum;
    }

    private static void EnsureSuccess(FletExecutionResult result)
    {
        if (!result.IsSuccess)
            throw new InvalidOperationException(result.Error!.ToString());
    }

    private static void ValidateChecksums(
        BenchmarkResult native,
        BenchmarkResult froglet,
        BenchmarkResult? python)
    {
        if (froglet.Checksum != native.Checksum || python is not null && python.Checksum != native.Checksum)
            throw new InvalidOperationException("The benchmark runtimes produced different checksums.");
    }

    private static void PrintResults(
        BenchmarkResult native,
        BenchmarkResult froglet,
        BenchmarkResult? python)
    {
        Console.WriteLine($"{"Runtime",-24} {"Median",12} {"Minimum",12} {"vs C#",10}");
        Console.WriteLine(new string('-', 62));
        foreach (BenchmarkResult result in new[] { native, froglet }.Concat(python is null ? [] : [python]))
        {
            double ratio = result.Median / native.Median;
            Console.WriteLine(
                $"{result.Runtime,-24} {result.Median,9:F3} ms {result.Minimum,9:F3} ms {ratio,9:F2}x");
        }
        Console.WriteLine();
        Console.WriteLine($"Checksum: {native.Checksum}");
        if (froglet.ExecutedInstructions is long instructions)
        {
            double nanosecondsPerInstruction = froglet.Median * 1_000_000.0 / instructions;
            Console.WriteLine(
                $"Froglet bytecode: {instructions:N0} instructions, " +
                $"{nanosecondsPerInstruction:F2} ns/instruction at median.");
        }
    }
}
