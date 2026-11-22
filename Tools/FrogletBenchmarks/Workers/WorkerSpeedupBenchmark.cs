using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using FrogletBenchmarks.Suite;

namespace FrogletBenchmarks.Workers;

/// <summary>
/// <c>dotnet run -c Release --project Tools/FrogletBenchmarks -- workers [--size N] [--report path]</c>: the work-split
/// noise image of <c>Examples/Froglet/workers/noise.flet</c> rendered by 1, 2, 4, … workers, with the workers'
/// functions on the virtual machine and on typed IL, and the speedup over one worker of the same tier.
/// </summary>
/// <remarks>
/// <para>
/// The parent always runs on the virtual machine (it awaits its workers); what changes is where each worker's
/// <c>renderBand</c> runs. Each band's buffer is created by the parent and moved to its worker, and comes back through
/// <c>join</c> without a copy, so the figures include no copying of pixels — only the parent's buffer creation and the
/// workers' threads and runtimes.
/// </para>
/// <para>
/// Each configuration runs three times after a warm-up; the table shows the fastest run (the one least disturbed by
/// the rest of the machine) and checks that every run produced the same checksum: the result does not depend on how
/// the threads were scheduled.
/// </para>
/// </remarks>
internal static class WorkerSpeedupBenchmark
{
    private const int Runs = 3;

    public static int Run(string[] args)
    {
        int size = ReadOption(args, "--size") is { } sizeText ? int.Parse(sizeText, CultureInfo.InvariantCulture) : 256;
        string? reportPath = ReadOption(args, "--report");
        string repository = FindRepository();
        string source = File.ReadAllText(Path.Combine(repository, "Examples", "Froglet", "workers", "noise.flet"));
        // The example ends by calling main; the benchmark calls the functions itself.
        source = source[..source.LastIndexOf("main(", StringComparison.Ordinal)];

        List<int> counts = [1, 2, 4, 8];
        if (Environment.ProcessorCount is > 8 and var cores)
            counts.Add(cores);
        else if (!counts.Contains(Environment.ProcessorCount))
            counts.Add(Environment.ProcessorCount);
        counts.Sort();

        StringBuilder report = new();
        MachineInfo machine = MachineInfo.Collect(null, repository);
        report.AppendLine(CultureInfo.InvariantCulture, $"# Workers: the noise image split in bands ({DateTime.Now:yyyy-MM-dd HH:mm})");
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"{machine.Processor}, {machine.LogicalCores} logical cores, {machine.Memory}, {machine.OperatingSystem}, " +
            $"{machine.DotNet}, {machine.BuildConfiguration}, commit {machine.Commit}.");
        report.AppendLine(CultureInfo.InvariantCulture, $"Load average at the start: {LoadAverage()}.");
        report.AppendLine();
        int ilSize = size * 4;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"`Examples/Froglet/workers/noise.flet`, {size}×{size} pixels on the VM tier and {ilSize}×{ilSize} on typed IL, five octaves of value noise. Fastest of {Runs} runs after a warm-up; the speedup is over one worker of the same tier.");
        report.AppendLine();
        report.AppendLine("| Workers' functions on | Workers | Fastest (ms) | Speedup | Checksum |");
        report.AppendLine("|---|---:|---:|---:|---|");

        bool deterministic = true;
        foreach ((FletWorkerTier tier, string label, int tierSize) in
                 (ReadOnlySpan<(FletWorkerTier, string, int)>)[
                     (FletWorkerTier.VirtualMachine, "virtual machine", size),
                     (FletWorkerTier.TypedIl, "typed IL", size * 4)])
        {
            using Runner runner = new(source, tier);
            double? baseline = null;
            string? expected = null;
            runner.Render(tierSize, 1); // warm-up: the tier's first compilation, the thread pool, the JIT
            foreach (int count in counts)
            {
                double best = double.MaxValue;
                string? checksum = null;
                for (int run = 0; run < Runs; run++)
                {
                    (double milliseconds, string result) = runner.Render(tierSize, count);
                    best = Math.Min(best, milliseconds);
                    if (checksum is not null && checksum != result)
                        deterministic = false;
                    checksum = result;
                }
                expected ??= checksum;
                if (checksum != expected)
                    deterministic = false;
                baseline ??= best;
                string line = string.Create(CultureInfo.InvariantCulture,
                    $"| {label} ({tierSize}×{tierSize}) | {count} | {best:F1} | {baseline.Value / best:F2}x | {checksum} |");
                report.AppendLine(line);
                Console.WriteLine(line);
            }
        }

        report.AppendLine();
        report.AppendLine(deterministic
            ? "Every configuration gave one checksum per tier: the bands do not depend on scheduling."
            : "**A checksum differed between runs: the result depended on scheduling. This is a bug.**");
        if (reportPath is not null)
        {
            File.WriteAllText(reportPath, report.ToString());
            Console.WriteLine($"Report written to {reportPath}");
        }
        else
        {
            Console.WriteLine();
            Console.Write(report);
        }
        return deterministic ? 0 : 1;
    }

    /// <summary>One compiled program on one host, rendering on demand.</summary>
    private sealed class Runner : IDisposable
    {
        private readonly FletVirtualMachine _machine;

        public Runner(string source, FletWorkerTier tier)
        {
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
                .RunWorkersOn(tier)
                .Build();
            FletCompilationResult compilation = FletCompilation.Create(source, "noise.flet").Compile(host);
            if (!compilation.IsSuccess)
                throw new InvalidOperationException(string.Join(Environment.NewLine, compilation.Diagnostics));
            _machine = new FletVirtualMachine(compilation.Module!, host);
            FletExecutionResult initialized = _machine.Execute();
            if (!initialized.IsSuccess)
                throw new InvalidOperationException(initialized.Error?.ToString());
        }

        public (double Milliseconds, string Checksum) Render(int size, int workers)
        {
            FletExecutionOptions options = new() { InstructionBudget = long.MaxValue };
            Stopwatch clock = Stopwatch.StartNew();
            FletExecutionResult rendered = _machine.InvokeFunction("renderParallel",
                [FletValue.FromInteger(size), FletValue.FromInteger(size), FletValue.FromInteger(workers)], options);
            clock.Stop();
            if (!rendered.IsSuccess)
                throw new InvalidOperationException(rendered.Error?.ToString());
            if (!rendered.Value.AsFuture().TryGetResult(out FletValue completion))
                throw new InvalidOperationException("renderParallel did not complete.");
            FletValue image = completion.AsEnum().Payload[0];
            FletExecutionResult sum = _machine.InvokeFunction("checksum", [image], options);
            if (!sum.IsSuccess)
                throw new InvalidOperationException(sum.Error?.ToString());
            return (clock.Elapsed.TotalMilliseconds,
                sum.Value.AsFloat().ToString("R", CultureInfo.InvariantCulture));
        }

        public void Dispose() => _machine.Dispose();
    }

    private static string? ReadOption(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string FindRepository()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FROGLET_SPEC.md")))
                return directory.FullName;
        }
        throw new InvalidOperationException("Run the benchmark from inside the repository.");
    }

    private static string LoadAverage()
    {
        try
        {
            ProcessStartInfo info = new("/usr/sbin/sysctl", "-n vm.loadavg") { RedirectStandardOutput = true };
            using Process? process = Process.Start(info);
            string output = process?.StandardOutput.ReadToEnd().Trim() ?? "?";
            process?.WaitForExit();
            return output.Trim('{', '}', ' ');
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "unknown";
        }
    }
}
