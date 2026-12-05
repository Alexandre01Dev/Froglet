using System.Diagnostics;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;

/// <summary>
/// <c>--alloc</c>: what real programs allocate natively. Every program that compiles whole is built with clang -O2 and
/// FROGLET_TRACK_ALLOCATIONS, run (stdout discarded, 20 s at most), and reports, after its top level: the blocks taken
/// from the allocator, the cells the pool handed back, the bytes taken in all, the peak held, and the cycle
/// collector's runs and frees. Programs that read stdin or the network wait on nothing here: they are cut off by the
/// timeout and reported as such.
/// </summary>
internal static class AllocationCensus
{
    public static int Run(IReadOnlyList<string> roots, string? tsv)
    {
        string work = Directory.CreateTempSubdirectory("froglet-alloc-census").FullName;
        File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
        string compiler = Environment.GetEnvironmentVariable("FROGLET_CC") ?? "clang";
        List<string> rows = ["program\tstate\tblocks\treused\tbytes\tpeak\tcollections\tcycle_freed\tms"];
        foreach (string root in roots)
        foreach (string file in Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories).Order())
        {
            if (file.Replace('\\', '/').Contains("/.frog/", StringComparison.Ordinal))
                continue;
            string program = Path.GetRelativePath(Environment.CurrentDirectory, file);
            string text = File.ReadAllText(file);
            if (text.Contains("iterationCount", StringComparison.Ordinal) && !Regex.IsMatch(text, "^Int iterationCount =", RegexOptions.Multiline))
                text = "Int iterationCount = 1000;\n" + text;
            FletHost host = new FletHostBuilder().AddStandardLoweringHandlers()
                .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
            FletCompilationResult compiled;
            try { compiled = FletCompilation.Create(text, Path.GetFullPath(file)).Compile(host); }
            catch { continue; }
            if (!compiled.IsSuccess)
                continue;
            FletCCompilationResult unit;
            try { unit = new FletCCompiler(compiled.Module!, host).CompileProgram(); }
            catch { continue; }
            if (!unit.IsSuccess || unit.EntryFunctionName is not null || unit.NativeLibraries.Count > 0)
                continue;
            string name = Regex.Replace(program, "[^A-Za-z0-9]+", "_");
            string c = Path.Combine(work, name + ".c"), binary = Path.Combine(work, name);
            File.WriteAllText(c, unit.Source + Main(unit.EntryPointName!));
            (int built, _, string error) = Execute(compiler, ["-std=c11", "-O2", "-w", "-DFROGLET_TRACK_ALLOCATIONS=1", "-I", work, c, Path.Combine(work, "froglet-rt.c"), "-lm", "-lpthread", "-o", binary], 120);
            if (built != 0) { rows.Add($"{program}\tcc failed: {error.Split('\n').FirstOrDefault(l => l.Contains("error", StringComparison.Ordinal) || l.Contains("undefined", StringComparison.Ordinal)) ?? error.Split('\n')[0]}\t\t\t\t\t\t\t"); continue; }
            Stopwatch clock = Stopwatch.StartNew();
            (int exit, string output, _) = Execute(binary, [], 20);
            string line = output.Split('\n').LastOrDefault(l => l.StartsWith("FROGLET-ALLOC ", StringComparison.Ordinal)) ?? "";
            string state = exit == -1 ? "timeout" : line.Length == 0 ? $"exit {exit}" : exit == 0 ? "ok" : $"failed {exit}";
            string[] parts = line.Length > 0 ? line["FROGLET-ALLOC ".Length..].Split(' ') : new string[6];
            rows.Add($"{program}\t{state}\t{string.Join('\t', parts)}\t{clock.ElapsedMilliseconds}");
            Console.WriteLine(rows[^1]);
        }
        if (tsv is not null)
            File.WriteAllLines(tsv, rows);
        return 0;
    }

    private static string Main(string program) => $$"""

        #include <stdio.h>
        int main(void) {
            FrogletStatus status = FROGLET_OK;
            {{program}}(&status);
            FrogletMemoryStats stats = { .size = sizeof stats };
            froglet_world_stats(froglet_world_current(), &stats);
            fflush(stdout);
            printf("\nFROGLET-ALLOC %llu %llu %llu %llu %llu %llu\n", (unsigned long long)stats.allocations,
                (unsigned long long)froglet_reused_cells, (unsigned long long)froglet_allocated_bytes,
                (unsigned long long)stats.peak_bytes, (unsigned long long)stats.collections,
                (unsigned long long)stats.cycle_cells_freed);
            flet_program_release();
            return status.code != NULL ? 2 : 0;
        }

        """;

    private static (int Exit, string Output, string Error) Execute(string file, string[] arguments, int seconds)
    {
        ProcessStartInfo start = new(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(seconds * 1000)) { try { process.Kill(true); } catch { } return (-1, "", ""); }
        return (process.ExitCode, output.Result, error.Result);
    }
}
