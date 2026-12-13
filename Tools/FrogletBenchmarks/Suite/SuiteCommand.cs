using System.Diagnostics;

namespace FrogletBenchmarks.Suite;

/// <summary>
/// <c>--kernel all</c> (or a list): runs the suite, prints a line per column as it goes, and writes the
/// Markdown report.
/// </summary>
internal static class SuiteCommand
{
    /// <summary>Exit code when a column failed or disagreed: the report is written, but it is not clean.</summary>
    public const int FailureExitCode = 4;

    public static int Run(BenchmarkOptions options, IReadOnlyList<string> kernelNames, string[] arguments)
    {
        // The report is a document to commit and compare, so its numbers do not follow the machine's locale.
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        SuiteSettings settings = new(
            options.Runs,
            options.WarmupCount,
            options.RepeatCount,
            options.Scale,
            options.IterationsSpecified ? options.Iterations : null,
            options.CCompiler,
            options.Rustc,
            options.CppCompiler,
            options.Columns);
        SuiteRunner runner = new(settings, Console.Out);
        string workingDirectory = Directory.GetCurrentDirectory();
        string? repositoryRoot = FindRepositoryRoot(workingDirectory);
        string reportPath = Path.GetFullPath(
            options.ReportPath ?? Path.Combine(workingDirectory, $"froglet-suite-{DateTime.Now:yyyy-MM-dd}.md"));

#if DEBUG
        Console.WriteLine("Warning: this is a Debug build, whose figures are not meaningful. Use -c Release.");
#endif
        Console.WriteLine($"Froglet benchmark suite: {kernelNames.Count} kernels, {settings.Runs} runs × " +
            $"({settings.Warmups} warm-ups + {settings.Repeats} samples), scale {settings.Scale}");
        Console.WriteLine(runner.Compiler is null
            ? "No C compiler was found: the C columns will be absent. Use --cc PATH or FROGLET_CC."
            : $"C compiler: {runner.Compiler}");
        Console.WriteLine();

        DateTimeOffset startedAt = DateTimeOffset.Now;
        long start = Stopwatch.GetTimestamp();
        List<KernelResult> results = [];
        foreach (string name in kernelNames)
        {
            SuiteKernel kernel = KernelCatalog.Find(name)!;
            results.Add(runner.Run(kernel));
        }

        TimeSpan duration = Stopwatch.GetElapsedTime(start);
        MachineInfo machine = MachineInfo.Collect(runner.Compiler, workingDirectory) with
        {
            RustCompiler = runner.Rust?.Describe(),
            CppCompiler = runner.Cpp?.Describe()
        };
        string commandLine = "dotnet run -c Release --project Tools/FrogletBenchmarks -- " + string.Join(' ', arguments);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        // Beside the report, the same figures as tab-separated values, for comparing two runs with a script.
        string tsvPath = Path.ChangeExtension(reportPath, ".tsv");
        File.WriteAllText(tsvPath, RenderTsv(results));
        Console.WriteLine();
        if (settings.Columns is null)
        {
            string markdown = new SuiteReport(
                    results, settings, machine, startedAt, duration, commandLine,
                    Path.GetDirectoryName(reportPath)!, repositoryRoot)
                .Render();
            File.WriteAllText(reportPath, markdown);
            Console.WriteLine($"Report written to {reportPath} ({duration.TotalMinutes:F1} min).");
        }
        else
        {
            // The report compares every column; with some of them left out only the figures are written.
            Console.WriteLine($"Figures written to {tsvPath} ({duration.TotalMinutes:F1} min).");
        }
        KernelResult[] failing = results.Where(result => result.HasFailure).ToArray();
        if (failing.Length == 0)
            return 0;

        Console.Error.WriteLine(
            $"{failing.Length} kernel(s) have a failed column: " +
            string.Join(", ", failing.Select(result => result.Kernel.Name)) + ". See the report's Failures section.");
        return FailureExitCode;
    }

    /// <summary>The checkout the kernels' source paths are relative to, found by walking up to it.</summary>
    private static string? FindRepositoryRoot(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet", "Froglet.csproj")) &&
                Directory.Exists(Path.Combine(directory.FullName, "Tools", "FrogletBenchmarks")))
            {
                return directory.FullName;
            }
        }

        return null;
    }

    private static string RenderTsv(IEnumerable<KernelResult> results)
    {
        System.Text.StringBuilder tsv = new("kernel\titerations\tcolumn\tstate\tcode\tmedian_ms\tlow_ms\thigh_ms\tbytes\tblocks\treused\tretains\treleases\tborn\n");
        foreach (KernelResult result in results)
        foreach (BackendMeasurement backend in result.Backends)
        {
            string F(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            tsv.Append(result.Kernel.Name).Append('\t').Append(result.Iterations).Append('\t').Append(backend.Runtime).Append('\t')
                .Append(backend.State).Append('\t').Append(backend.Code).Append('\t')
                .Append(backend.IsMeasured ? F(backend.Median) : "").Append('\t')
                .Append(backend.IsMeasured ? F(backend.LowestRunMedian) : "").Append('\t')
                .Append(backend.IsMeasured ? F(backend.HighestRunMedian) : "").Append('\t')
                .Append(backend.AllocatedBytes).Append('\t').Append(backend.Blocks).Append('\t').Append(backend.ReusedCells)
                .Append('\t').Append(backend.Retains).Append('\t').Append(backend.Releases).Append('\t').Append(backend.Born).Append('\n');
        }
        return tsv.ToString();
    }
}
