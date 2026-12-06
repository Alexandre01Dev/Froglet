using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Hosting;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Tests.SelfHost;
using Froglet.Text;

namespace FrogletBenchmarks.CompileTimes;

/// <summary>
/// <c>selfhost-phases --list files.txt --phase lex|parse|compile [--warmups 2] [--runs 5]</c>: the C# compiler's side of
/// the self-hosted compiler's timing (Tools/FletSelfHost/Bench.flet is the Froglet side, selfhost-times.sh runs both).
/// The inputs are read once; each round runs the phase over every input and prints one JSON line, the first
/// <c>--warmups</c> rounds marked as warm-up. <c>--write-surface out.txt</c> writes the host's native surface that the
/// port compiles against, and does nothing else.
/// </summary>
/// <remarks>
/// The phases are the work the parity tests compare: lex is <see cref="Lexer.LexAll"/>, parse is
/// <see cref="SyntaxTree.Parse(SourceText)"/>, compile is <see cref="FletSelfHostReference.Compile"/> (parse, the
/// module graph, the bytecode compiler, against the host of <c>frog run</c>). No dump is written on either side.
/// </remarks>
internal static class SelfHostPhasesCommand
{
    public static int Run(string[] args)
    {
        string? listPath = null;
        string phase = "lex";
        int warmups = 2;
        int runs = 5;
        string? surfaceOut = null;
        for (int index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--list": listPath = args[++index]; break;
                case "--phase": phase = args[++index]; break;
                case "--warmups": warmups = int.Parse(args[++index], CultureInfo.InvariantCulture); break;
                case "--runs": runs = int.Parse(args[++index], CultureInfo.InvariantCulture); break;
                case "--write-surface": surfaceOut = args[++index]; break;
                case "--write-literals": return WriteLiterals(args[++index]);
                case "--sample": return Sample(args[index + 1], args[index + 2],
                    int.Parse(args[index + 3], CultureInfo.InvariantCulture), int.Parse(args[index + 4], CultureInfo.InvariantCulture));
                case "--summarize": return Summarize(args[++index]);
                case "--describe": return Describe(args[(index + 1)..]);
                default: throw new ArgumentException($"selfhost-phases: unknown option '{args[index]}'.");
            }
        }

        FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
        if (surfaceOut is not null)
        {
            File.WriteAllText(surfaceOut, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));
            return 0;
        }
        if (listPath is null)
            throw new ArgumentException("selfhost-phases: --list files.txt is required.");
        if (phase is not ("lex" or "parse" or "compile"))
            throw new ArgumentException($"selfhost-phases: unknown phase '{phase}'.");

        // One path per line; what follows a tab is ignored (the parity harness's list files can be reused).
        List<SourceText> sources = [];
        foreach (string line in File.ReadAllLines(listPath))
        {
            string input = line.Split('\t')[0].Trim();
            if (input.Length > 0)
                sources.Add(SourceText.From(File.ReadAllText(input, Encoding.UTF8), input));
        }

        for (int round = 0; round < warmups + runs; round++)
        {
            long started = Stopwatch.GetTimestamp();
            // What each phase produced, summed and printed, so that nothing can skip the work.
            long work = 0;
            foreach (SourceText source in sources)
            {
                work += phase switch
                {
                    "lex" => new Lexer(source).LexAll().Count,
                    "parse" => SyntaxTree.Parse(source).Diagnostics.Count + 1,
                    _ => FletSelfHostReference.Compile(source, host).Diagnostics.Count + 1,
                };
            }
            double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
            Console.WriteLine(
                $"{{\"phase\":\"{phase}\",\"round\":{round},\"warmup\":{(round < warmups ? "true" : "false")}," +
                $"\"seconds\":{seconds.ToString("R", CultureInfo.InvariantCulture)},\"files\":{sources.Count},\"work\":{work}}}");
        }
        return 0;
    }

    /// <summary>
    /// The literal corpus of the parity tests (FletSelfHostTestLiterals, from the Tests/Froglet.Tests above this
    /// program's repository), one file per literal in <paramref name="directory"/>; prints their paths.
    /// </summary>
    private static int WriteLiterals(string directory)
    {
        string tests = Path.Combine(RepositoryRoot(), "Tests", "Froglet.Tests");
        Directory.CreateDirectory(directory);
        List<string> literals = FletSelfHostTestLiterals.Extract(tests);
        for (int index = 0; index < literals.Count; index++)
        {
            string path = Path.GetFullPath(Path.Combine(directory, $"{index:D5}.flet"));
            File.WriteAllText(path, literals[index], new UTF8Encoding(false));
            Console.WriteLine(path);
        }
        return 0;
    }

    /// <summary>
    /// <c>--sample in.txt out.txt count seed</c>: writes <paramref name="count"/> lines of <paramref name="input"/>, drawn
    /// with <see cref="Random"/> seeded by <paramref name="seed"/> (the same draw on every machine and .NET version), in
    /// their order in the input. Fewer lines than <paramref name="count"/> are all kept.
    /// </summary>
    private static int Sample(string input, string output, int count, int seed)
    {
        List<string> lines = File.ReadAllLines(input).Where(line => line.Trim().Length > 0).ToList();
        int[] order = Enumerable.Range(0, lines.Count).ToArray();
        Random random = new(seed);
        // A partial Fisher-Yates shuffle: the first `count` places of `order` are the draw.
        int taken = Math.Min(count, lines.Count);
        for (int index = 0; index < taken; index++)
        {
            int other = random.Next(index, order.Length);
            (order[index], order[other]) = (order[other], order[index]);
        }
        File.WriteAllLines(output, order.Take(taken).Order().Select(index => lines[index]), new UTF8Encoding(false));
        return 0;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new ArgumentException("selfhost-phases: run it from inside the repository (no Froglet.sln above).");
    }

    /// <summary>One JSON line naming the machine, and the commit and frog of the run (<c>--commit</c>, <c>--frog</c>).</summary>
    private static int Describe(string[] args)
    {
        Dictionary<string, object> row = new() { ["describe"] = true };
        for (int index = 0; index + 1 < args.Length; index += 2)
            row[args[index].TrimStart('-')] = args[index + 1];
        row["cpu"] = CpuName();
        row["cores"] = Environment.ProcessorCount;
        row["memoryGB"] = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e9, 1);
        row["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        row["dotnet"] = Environment.Version.ToString();
        row["date"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(row));
        return 0;
    }

    private static string CpuName()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown";
            }
            if (File.Exists("/proc/cpuinfo"))
            {
                string? line = File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal));
                if (line is not null)
                    return line[(line.IndexOf(':') + 1)..].Trim();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        return "unknown";
    }

    /// <summary>
    /// A Markdown table of the rows selfhost-times.sh gathered: per corpus and phase, the median of the timed rounds
    /// (warm-up left out) with their range, and how many times the C# compiler's median each is.
    /// </summary>
    private static int Summarize(string path)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        List<System.Text.Json.JsonElement> rows = [];
        foreach (string line in File.ReadLines(path))
        {
            if (line.TrimStart().StartsWith('{'))
                rows.Add(System.Text.Json.JsonDocument.Parse(line).RootElement.Clone());
        }
        StringBuilder output = new();
        foreach (System.Text.Json.JsonElement describe in rows.Where(row => row.TryGetProperty("describe", out _)))
        {
            output.AppendLine(string.Join(", ", describe.EnumerateObject()
                .Where(property => property.Name != "describe")
                .Select(property => $"{property.Name}: {property.Value}")));
            output.AppendLine();
        }

        foreach (System.Text.Json.JsonElement partial in rows.Where(row => row.TryGetProperty("partial", out _)))
            output.AppendLine($"**Partial:** {partial.GetProperty("partial").GetString()}").AppendLine();

        string[] columns = ["csharp/in-process", "froglet/vm", "froglet/il", "froglet/native"];
        Dictionary<string, string> refused = rows
            .Where(row => row.TryGetProperty("refused", out _))
            .ToDictionary(row => $"froglet/{row.GetProperty("tier").GetString()}", row => row.GetProperty("refused").GetString() ?? "");
        output.AppendLine("| Corpus | Phase | Files | C# in process | Froglet, VM | Froglet, IL | Froglet, native |");
        output.AppendLine("|---|---|---:|---:|---:|---:|---:|");
        IEnumerable<IGrouping<(string Corpus, string Phase), System.Text.Json.JsonElement>> groups = rows
            .Where(row => row.TryGetProperty("phase", out _))
            .GroupBy(row => (row.GetProperty("corpus").GetString()!, row.GetProperty("phase").GetString()!));
        foreach (IGrouping<(string Corpus, string Phase), System.Text.Json.JsonElement> group in groups)
        {
            string files = group.Where(row => row.TryGetProperty("files", out _))
                .Select(row => row.GetProperty("files").GetInt32().ToString("N0", CultureInfo.InvariantCulture))
                .FirstOrDefault() ?? "—";
            double? reference = null;
            List<string> cells = [];
            foreach (string column in columns)
            {
                List<System.Text.Json.JsonElement> cell = group
                    .Where(row => $"{row.GetProperty("compiler").GetString()}/{row.GetProperty("tier").GetString()}" == column)
                    .ToList();
                List<double> timed = cell
                    .Where(row => row.TryGetProperty("seconds", out _) && !row.GetProperty("warmup").GetBoolean())
                    .Select(row => row.GetProperty("seconds").GetDouble())
                    .Order()
                    .ToList();
                if (timed.Count == 0)
                {
                    cells.Add(refused.ContainsKey(column) ? "refused" : cell.Count > 0 ? "failed" : "—");
                    continue;
                }
                double median = timed.Count % 2 == 1 ? timed[timed.Count / 2] : (timed[timed.Count / 2 - 1] + timed[timed.Count / 2]) / 2;
                reference ??= column == columns[0] ? median : null;
                string ratio = reference is { } r && column != columns[0]
                    ? ", ×" + (median / r).ToString("0.#", CultureInfo.InvariantCulture)
                    : "";
                cells.Add($"{Seconds(median)} ({Seconds(timed[0])}–{Seconds(timed[^1])}{ratio})");
            }
            output.AppendLine($"| {group.Key.Corpus} | {group.Key.Phase} | {files} | {string.Join(" | ", cells)} |");
        }
        // What a process spent outside its timed rounds: for `frog run`, compiling the port itself, reading the inputs and
        // choosing the files of the compile phase. Each process's rows carry its number (`process`) and wall time.
        foreach (IGrouping<string, System.Text.Json.JsonElement> process in rows
                     .Where(row => row.TryGetProperty("processSeconds", out _) && row.TryGetProperty("seconds", out _))
                     .GroupBy(row => $"{row.GetProperty("compiler").GetString()}/{row.GetProperty("tier").GetString()}"))
        {
            List<double> outside = process
                .GroupBy(row => row.TryGetProperty("process", out System.Text.Json.JsonElement number)
                    ? number.GetInt32().ToString(CultureInfo.InvariantCulture)
                    : $"{row.GetProperty("corpus").GetString()}/{row.GetProperty("phase").GetString()}")
                .Select(run => run.First().GetProperty("processSeconds").GetDouble() - run.Sum(row => row.GetProperty("seconds").GetDouble()))
                .Order()
                .ToList();
            output.AppendLine().Append($"Outside the timed rounds, {process.Key}: {Seconds(outside[outside.Count / 2])} a process " +
                                       $"(median of {outside.Count}; start-up, compiling the program, reading the inputs, " +
                                       "choosing the compile phase's files).");
        }
        output.AppendLine();
        foreach ((string column, string reason) in refused)
            output.AppendLine().Append($"Refused: the {column["froglet/".Length..]} tier does not compile the port ({reason}).");
        if (refused.Count > 0)
            output.AppendLine();
        Console.Write(output.ToString());
        return 0;
    }

    private static string Seconds(double seconds) =>
        seconds < 1
            ? (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms"
            : seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";
}
