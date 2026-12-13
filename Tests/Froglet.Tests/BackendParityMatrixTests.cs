using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Tests.FletVm;
using Froglet.Tests.SelfHost;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests;

/// <summary>
/// The backend parity matrix: every program of the differential corpus (Tests/Froglet.Corpus) run on every backend
/// the language has, each compared with the virtual machine, which is the reference. The columns:
/// <list type="bullet">
/// <item><b>IL</b>: the typed IL tier, the whole module (<see cref="FletIlCompiler"/>).</item>
/// <item><b>C</b>: the native backend (<see cref="FletCCompiler"/>), built with clang at -O2 under ASan and UBSan, run,
/// and every cell accounted for after the globals are released.</item>
/// <item><b>Web</b>: the web build (<see cref="FletWebCompiler"/>), run by Node.</item>
/// <item><b>CCMEL</b>: the compiler written in Froglet (Tools/FletSelfHost, CCMEL's front end and bytecode compiler)
/// must produce the very module the C# compiler produces, diagnostics included.</item>
/// <item><b>FletVm</b>: the virtual machine written in Froglet, which runs CCMEL's output, runs the .fletbc file.</item>
/// </list>
/// Opt-in, because it builds a native binary per program: <c>FROGLET_PARITY_MATRIX=1</c> writes
/// Tests/Froglet.Corpus/parity.md and parity.json. <c>FROGLET_PARITY_ONLY=id,id</c> limits the programs and
/// <c>FROGLET_PARITY_BACKENDS=c,web</c> the columns (the files are then not written).
/// </summary>
public sealed class BackendParityMatrixTests(ITestOutputHelper log)
{
    private const string Ok = "ok";

    private static readonly string[] AllBackends = ["il", "c", "web", "ccmel", "fletvm"];

    [Fact]
    public void TheParityMatrixIsWrittenWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("FROGLET_PARITY_MATRIX") != "1")
            return;

        List<(string Id, string Path, string Expected, string? ErrorCode)> programs = [.. CorpusTests.Programs()];
        string? only = Environment.GetEnvironmentVariable("FROGLET_PARITY_ONLY");
        if (!string.IsNullOrEmpty(only))
        {
            HashSet<string> wanted = [.. only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            programs = [.. programs.Where(program => wanted.Contains(program.Id))];
        }
        string? backendList = Environment.GetEnvironmentVariable("FROGLET_PARITY_BACKENDS");
        string[] backends = string.IsNullOrEmpty(backendList)
            ? AllBackends
            : backendList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool complete = string.IsNullOrEmpty(only) && string.IsNullOrEmpty(backendList);

        ConcurrentDictionary<(string Id, string Backend), string> cells = new();
        Stopwatch clock = Stopwatch.StartNew();
        string? compiler = CBackendTests.FindCCompiler();

        if (backends.Contains("ccmel"))
        {
            foreach ((string id, string status) in RunCcmel(programs))
                cells[(id, "ccmel")] = status;
            log.WriteLine($"ccmel done at {clock.Elapsed}");
        }

        Parallel.ForEach(programs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) },
            program =>
            {
                string expected = program.Expected + (program.ErrorCode is null ? "status ok" : $"status {program.ErrorCode}");
                if (backends.Contains("il"))
                    cells[(program.Id, "il")] = Guard(() => RunIl(program.Path, expected));
                if (backends.Contains("c"))
                    cells[(program.Id, "c")] = Guard(() => RunC(program.Path, expected, compiler));
                if (backends.Contains("web"))
                    cells[(program.Id, "web")] = Guard(() => RunWeb(program.Path, expected));
            });
        log.WriteLine($"il, c, web done at {clock.Elapsed}");

        if (backends.Contains("fletvm"))
        {
            FletVmParityTests.PortOnIl port = new();
            foreach ((string id, string path, string _, string? _) in programs)
                cells[(id, "fletvm")] = Guard(() => RunFletVm(port, id, path));
            log.WriteLine($"fletvm done at {clock.Elapsed}");
        }

        string markdown = Markdown(programs.Select(program => program.Id).ToList(), backends, cells);
        log.WriteLine(markdown);
        if (complete)
        {
            string root = Path.Combine(FletSelfHostPaths.RepositoryRoot(), "Tests", "Froglet.Corpus");
            File.WriteAllText(Path.Combine(root, "parity.md"), markdown, new UTF8Encoding(false));
            Dictionary<string, Dictionary<string, string>> json = programs.ToDictionary(
                program => program.Id,
                program => backends.ToDictionary(backend => backend, backend => cells.GetValueOrDefault((program.Id, backend), "?")));
            File.WriteAllText(Path.Combine(root, "parity.json"),
                JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }) + "\n", new UTF8Encoding(false));
        }
    }

    private static string Guard(Func<string> run)
    {
        try
        {
            return run();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return "crash: " + OneLine(exception.GetType().Name + " " + exception.Message);
        }
    }

    private static string OneLine(string text)
    {
        string line = text.ReplaceLineEndings(" ").Replace('|', '/');
        return line.Length > 160 ? line[..160] + "…" : line;
    }

    private static string Compare(string expected, string actual)
    {
        if (expected == actual)
            return Ok;
        string[] wanted = expected.Split('\n');
        string[] got = actual.Split('\n');
        for (int line = 0; line < Math.Max(wanted.Length, got.Length); line++)
        {
            string left = line < wanted.Length ? wanted[line] : "<end>";
            string right = line < got.Length ? got[line] : "<end>";
            if (left != right)
                return OneLine($"differs at line {line + 1}: expected `{left}`, got `{right}`");
        }
        return "differs";
    }

    private static FletHost StandardHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    // ───────────── IL ─────────────

    internal static string RunIl(string path, string expected)
    {
        StringWriter output = new();
        FletHost host = StandardHost(output);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        if (!compilation.IsSuccess)
            return "compile error";
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        if (!il.IsSuccess)
            return $"refused {il.Reason!.Id}: " + OneLine(il.FailureReason ?? "");
        string ending = "status ok";
        Task run = Task.Run(() =>
        {
            try
            {
                using FletIlCompiledModule compiled = il.Module!;
                compiled.Initialize();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                while (exception is TargetInvocationException { InnerException: { } inner })
                    exception = inner;
                try
                {
                    ending = $"status {IlDynamicOperations.GetExceptionValue(exception).AsError().Code}";
                }
                catch (Exception)
                {
                    ending = $"status {exception.GetType().Name}";
                }
            }
        });
        if (!run.Wait(TimeSpan.FromSeconds(60)))
            return "timeout";
        return Compare(expected, output.ToString().ReplaceLineEndings("\n") + ending);
    }

    // ───────────── C ─────────────

    internal static string RunC(string path, string expected, string? compiler)
    {
        FletHost host = StandardHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        if (!compilation.IsSuccess)
            return "compile error";
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileProgram();
        if (!emitted.IsSuccess)
            return $"refused {emitted.FailureReason!.Code}: " + OneLine(emitted.FailureReason.Message +
                (emitted.FailureReason.Where is { } where ? " at " + where : ""));
        if (compiler is null)
            return "emitted (no C compiler)";

        string work = Directory.CreateTempSubdirectory("froglet-parity-c").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    fflush(stdout);
                    flet_program_release();
                    froglet_collect_cycles();
                    if (status.code != NULL)
                        printf("status %s", status.code);
                    else
                        printf("status ok");
                    if (froglet_live_cells != 0)
                        printf(" leaked %llu", (unsigned long long)froglet_live_cells);
                    froglet_pool_drain();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, OperatingSystem.IsWindows() ? "program.exe" : "program");
            List<string> arguments = ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O2", "-g",
                .. CSanitizers.For(compiler, "-fsanitize=address,undefined", "-fno-sanitize-recover=undefined"),
                "-DFROGLET_TRACK_ALLOCATIONS", .. emitted.ExtraCompilerArguments, "-I", work,
                Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                "-o", binary];
            arguments.Add("-lm");
            (int exitCode, string _, string error) build = BoundedProcess.Run(compiler, arguments, work);
            if (build.exitCode != 0)
            {
                // FROGLET_PARITY_DUMP=<folder>: the unit and the whole compiler output, for a failure the table cuts.
                if (Environment.GetEnvironmentVariable("FROGLET_PARITY_DUMP") is { Length: > 0 } dump)
                {
                    Directory.CreateDirectory(dump);
                    string stem = Path.Combine(dump, Path.GetFileName(work));
                    File.Copy(Path.Combine(work, "program.c"), stem + ".c", overwrite: true);
                    File.WriteAllText(stem + ".log", build.error);
                }
                return "C build failed: " + OneLine(FirstError(build.error));
            }
            // FROGLET_PARITY_DUMP=<folder>: the unit of a program built, to be run again by hand when it differs or hangs.
            if (Environment.GetEnvironmentVariable("FROGLET_PARITY_DUMP") is { Length: > 0 } built)
            {
                Directory.CreateDirectory(built);
                File.Copy(Path.Combine(work, "program.c"), Path.Combine(built, Path.GetFileNameWithoutExtension(path) + ".c"),
                    overwrite: true);
            }
            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, [], work, TimeSpan.FromSeconds(60));
            string compared = run.exitCode != 0 || run.error.Length != 0
                ? $"native run failed (exit {run.exitCode}): " + OneLine(FirstError(run.error))
                : Compare(expected, run.output.ReplaceLineEndings("\n"));
            return compared;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string FirstError(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            if (line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("ERROR", StringComparison.Ordinal))
                return line.Trim();
        }
        return text.Trim();
    }

    // ───────────── web ─────────────

    internal static string RunWeb(string path, string expected)
    {
        FletWebCompilationResult result = FletWebCompiler.CompileSource(File.ReadAllText(path), path);
        if (!result.IsSuccess)
        {
            var first = result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == Froglet.Diagnostics.FletDiagnosticSeverity.Error);
            return first is null ? "refused" : $"refused {first.Code}: " + OneLine(first.Message);
        }
        string folder = Directory.CreateTempSubdirectory("froglet-parity-web").FullName;
        try
        {
            string module = Path.Combine(folder, "module.mjs");
            File.WriteAllText(module, result.JavaScript!, new UTF8Encoding(false));
            string harness = $$"""
                let status = "status ok";
                try {
                    const m = await import({{JsonSerializer.Serialize(new Uri(module).AbsoluteUri)}});
                    if (typeof m.main === "function") await m.main();
                } catch (e) {
                    status = "status " + (typeof e?.code === "string" ? e.code : "uncoded " + String(e));
                }
                process.stdout.write(status);
                """;
            ProcessStartInfo start = new("node")
            {
                ArgumentList = { "--no-warnings", "--input-type=module", "-" },
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            start.Environment.Remove("NODE_OPTIONS");
            using Process process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(harness);
            process.StandardInput.Close();
            if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
            {
                process.Kill(entireProcessTree: true);
                return "timeout";
            }
            string error = stderr.Result;
            if (process.ExitCode != 0)
                return $"node failed (exit {process.ExitCode}): " + OneLine(FirstError(error));
            return Compare(expected, stdout.Result.ReplaceLineEndings("\n"));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
    }

    // ───────────── CCMEL ─────────────

    private static IEnumerable<(string Id, string Status)> RunCcmel(List<(string Id, string Path, string Expected, string? ErrorCode)> programs)
    {
        string directory = Directory.CreateTempSubdirectory("froglet-parity-ccmel").FullName;
        List<(string, string)> results = [];
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));
            StringBuilder list = new();
            for (int index = 0; index < programs.Count; index++)
                list.Append(programs[index].Path).Append('\t').Append(Path.Combine(directory, $"compile-{index}.txt")).Append('\n');
            string listPath = Path.Combine(directory, "compile-list.txt");
            File.WriteAllText(listPath, list.ToString());
            long exitCode = FletSelfHostPaths.RunDriver(
                "runCompileList", [FletValue.FromString(listPath), FletValue.FromString(surfacePath)], out string output, "CompileDriver");
            if (exitCode != 0)
                return programs.Select(program => (program.Id, "driver failed: " + OneLine(output)));
            for (int index = 0; index < programs.Count; index++)
            {
                string expected = FletSelfHostParityTests.ThroughUtf8(FletSelfHostBytecodeTests.Reference(programs[index].Path, host));
                string file = Path.Combine(directory, $"compile-{index}.txt");
                if (!File.Exists(file))
                {
                    results.Add((programs[index].Id, "no output"));
                    continue;
                }
                string actual = File.ReadAllText(file, Encoding.UTF8);
                string? skip = actual.Split('\n').FirstOrDefault(line => line.StartsWith("diag FLETSH", StringComparison.Ordinal));
                if (skip is not null)
                    results.Add((programs[index].Id, "refused " + OneLine(skip["diag ".Length..])));
                else if (expected != actual)
                    results.Add((programs[index].Id, "differs: " + OneLine(FletSelfHostParityTests.FirstDifference(programs[index].Id, expected, actual))));
                else
                    results.Add((programs[index].Id, Ok));
            }
            return results;
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    // ───────────── FletVm ─────────────

    internal static string RunFletVm(FletVmParityTests.PortOnIl port, string id, string path)
    {
        (string expected, string bytecodePath) = FletVmParityTests.PrepareSource(id, File.ReadAllText(path), path);
        try
        {
            string actual = port.Run(bytecodePath);
            int refusal = actual.IndexOf("#fletvm-error FLETVM", StringComparison.Ordinal);
            if (refusal >= 0)
                return "refused " + OneLine(actual[(refusal + "#fletvm-error ".Length)..]);
            return Compare(expected, actual);
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    // ───────────── the table ─────────────

    private static string Markdown(List<string> ids, string[] backends, ConcurrentDictionary<(string, string), string> cells)
    {
        StringBuilder text = new();
        text.Append("# Backend parity matrix\n\n");
        text.Append("Generated by `Tests/Froglet.Tests/BackendParityMatrixTests.cs` (`FROGLET_PARITY_MATRIX=1`). ");
        text.Append("Every program of the corpus, compared with the virtual machine's recorded output and ending. ");
        text.Append("Do not edit by hand.\n\n");
        text.Append("| Backend | ok | refused | wrong | total |\n|---|---|---|---|---|\n");
        foreach (string backend in backends)
        {
            int ok = ids.Count(id => cells.GetValueOrDefault((id, backend)) == Ok);
            int refused = ids.Count(id => cells.GetValueOrDefault((id, backend), "").StartsWith("refused", StringComparison.Ordinal));
            text.Append($"| {Title(backend)} | {ok} | {refused} | {ids.Count - ok - refused} | {ids.Count} |\n");
        }
        text.Append("\n| Program | ").Append(string.Join(" | ", backends.Select(Title))).Append(" |\n|---|");
        text.Append(string.Concat(backends.Select(_ => "---|"))).Append('\n');
        foreach (string id in ids)
        {
            text.Append("| ").Append(id);
            foreach (string backend in backends)
            {
                string cell = cells.GetValueOrDefault((id, backend), "?");
                text.Append(" | ").Append(cell == Ok ? "✓" : cell.StartsWith("refused", StringComparison.Ordinal) ? "✗ " + cell : "⚠ " + cell);
            }
            text.Append(" |\n");
        }
        return text.ToString();
    }

    private static string Title(string backend) => backend switch
    {
        "il" => "IL",
        "c" => "C",
        "web" => "Web",
        "ccmel" => "CCMEL",
        "fletvm" => "FletVm",
        _ => backend,
    };
}
