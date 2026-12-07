using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.CodeRun;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── examples ─────────────────────────────

    /// <summary>The report <c>frog examples check --json</c> writes; a CI reads it, a page never does.</summary>
    internal const string ExamplesReportFormat = "coderun-check/1";

    /// <summary>The outcome of one example on one tier.</summary>
    private sealed record ExampleOutcome(string Id, string Origin, string Tier, string Status, string? Detail, CodeRunResult? Result)
    {
        public bool Failed => Status is "failed" or "invalid";
    }

    /// <summary>
    /// <c>frog examples check [path…] [--tiers vm,il,native] [--json] [--output report.json]</c>: every runnable
    /// example under the paths (folders of main.flet + example.json + expected.txt, a coderun-examples/1 manifest,
    /// Markdown pages with <c>```froglet run</c> fences), run as a page runs it — the same CodeRunner, its budget, its
    /// virtual clock, no capability — and compared with what it must give. An example that declares a capability is
    /// compiled against frog's own host (net, process…) and not run. A failure exits 1.
    /// </summary>
    private int Examples()
    {
        string? verb = _args.Positionals.FirstOrDefault();
        if (verb != "check")
        {
            throw new CliUsageException(verb is null
                ? "frog examples needs a verb: frog examples check [path…]"
                : $"unknown verb '{verb}' for frog examples: frog examples check [path…]");
        }

        IReadOnlySet<string>? onlyTiers = ParseTiers(_args.Value("tiers"));
        List<string> paths = _args.Positionals.Count > 1 ? [.. _args.Positionals.Skip(1)] : [Environment.CurrentDirectory];
        Stopwatch clock = Stopwatch.StartNew();
        List<ExampleOutcome> outcomes = [];
        string scratch = Path.Combine(Path.GetTempPath(), "frog-examples-" + Guid.NewGuid().ToString("N"));
        Dictionary<string, CodeRunner> runners = new(StringComparer.Ordinal);
        try
        {
            foreach (string path in paths)
            {
                FrogProject? project = ProjectAround(path);
                foreach (CodeRunExampleRead read in CodeRunExampleReader.Discover(path))
                {
                    if (read.Example is not { } example)
                    {
                        outcomes.Add(new ExampleOutcome("", read.Origin, "", "invalid", read.Error, null));
                        continue;
                    }
                    CodeRunner runner;
                    try
                    {
                        runner = RunnerFor(example, project, scratch, runners);
                    }
                    catch (FrogPackageException exception)
                    {
                        outcomes.Add(new ExampleOutcome(example.Id, example.Origin, "", "invalid", exception.Message, null));
                        continue;
                    }
                    outcomes.AddRange(CheckExample(example, runner, onlyTiers, commandScratch: scratch));
                }
            }
        }
        finally
        {
            if (Directory.Exists(scratch))
                Directory.Delete(scratch, recursive: true);
        }

        if (_args.Flag("json") || _args.Value("output") is not null)
        {
            string report = ExamplesReport(outcomes);
            if (_args.Value("output") is { } output)
                File.WriteAllText(output, report + "\n");
            else
                Console.Out.Write(report + "\n");
        }
        if (!_args.Flag("json"))
            PrintOutcomes(outcomes);

        int failed = outcomes.Count(outcome => outcome.Failed);
        string elapsed = FrogFormat.Duration(clock.Elapsed);
        if (failed > 0)
        {
            Fail($"{FrogFormat.Count(failed, "example check", "example checks")} failed of {outcomes.Count}", null,
                "Fix the example, or what it must give (expected.txt, expectExit, expectCodes).");
            return FailureExitCode;
        }
        if (outcomes.Count == 0)
        {
            Warn("No example found under " + string.Join(", ", paths.Select(DisplayPath)) + ".");
            return 0;
        }
        if (!_args.Flag("json"))
            Succeed(FrogFormat.Count(outcomes.Count, "example check", "example checks") + " passed", [_out.Dim(elapsed)]);
        return 0;
    }

    /// <summary><c>--tiers vm,il</c>: which tiers are checked; null: each example's own.</summary>
    private static IReadOnlySet<string>? ParseTiers(string? value)
    {
        if (value is null)
            return null;
        HashSet<string> tiers = new(StringComparer.Ordinal);
        foreach (string tier in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!CodeRunTiers.IsKnown(tier))
                throw new CliUsageException($"--tiers takes vm, il and native; '{tier}' is not a tier.");
            tiers.Add(tier);
        }
        if (tiers.Count == 0)
            throw new CliUsageException("--tiers needs at least one tier: vm, il or native.");
        return tiers;
    }

    private FrogProject? ProjectAround(string path)
    {
        string full = Path.GetFullPath(path);
        string start = Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? full;
        return Directory.Exists(start) && FrogProject.FindRoot(start) is { } root ? LoadProjectExact(root) : null;
    }

    /// <summary>
    /// The runner of the example's packages: one workspace per set of packages, made once. The packages come from the
    /// lock of the project around the checked path and frog's cache, with the dependencies they need.
    /// </summary>
    private static CodeRunner RunnerFor(CodeRunExample example, FrogProject? project, string scratch, Dictionary<string, CodeRunner> runners)
    {
        List<FletLockedLibrary> closure = [];
        if (example.Packages.Count > 0)
        {
            IReadOnlyList<FletLockedLibrary> locked = project?.ReadLock()?.Packages ??
                throw new FrogPackageException($"{example.Id} needs {string.Join(", ", example.Packages)}, and no frog.lock is around it: " +
                                               "check examples from the project that installs their packages.");
            Dictionary<string, FletLockedLibrary> byName = locked.ToDictionary(library => library.Name, StringComparer.Ordinal);
            Stack<string> pending = new();
            foreach (string package in example.Packages)
            {
                int at = package.LastIndexOf('@');
                string name = package[..at];
                string version = package[(at + 1)..];
                if (!byName.TryGetValue(name, out FletLockedLibrary? library) || library.Version != version)
                {
                    throw new FrogPackageException($"{example.Id} needs {package}, which frog.lock does not pin" +
                                                   (library is null ? "." : $" (it pins {library.Version})."));
                }
                pending.Push(name);
            }
            HashSet<string> seen = new(StringComparer.Ordinal);
            while (pending.TryPop(out string? name))
            {
                if (!seen.Add(name))
                    continue;
                FletLockedLibrary library = byName.TryGetValue(name, out FletLockedLibrary? found)
                    ? found
                    : throw new FrogPackageException($"frog.lock does not pin {name}, which {example.Id}'s packages need.");
                closure.Add(library);
                foreach (string dependency in library.Dependencies.Keys)
                    pending.Push(dependency);
            }
            closure.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        }

        string key = string.Join(",", closure.Select(library => library.Name + "@" + library.Version + "#" + library.Integrity));
        if (runners.TryGetValue(key, out CodeRunner? existing))
            return existing;

        FrogCache cache = new(FrogPaths.Cache);
        List<FrogRunnablePackage> packages = [];
        foreach (FletLockedLibrary library in closure)
        {
            if (!cache.TryRead(library.Integrity, out byte[] archive))
            {
                throw new FrogPackageException($"{example.Id} needs {library.Name} {library.Version}, which is not in frog's cache: " +
                                               "run frog install in its project first.");
            }
            packages.Add(new FrogRunnablePackage(library.Name, library.Version, library.Integrity, archive));
        }
        CodeRunner runner = new(Path.Combine(scratch, runners.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), packages);
        runners[key] = runner;
        return runner;
    }

    /// <summary>
    /// One example's outcomes. A command example runs frog in a folder of <paramref name="commandScratch"/>; with none
    /// (frog publish, whose checks use the page's runner only) it is skipped.
    /// </summary>
    private IEnumerable<ExampleOutcome> CheckExample(CodeRunExample example, CodeRunner runner, IReadOnlySet<string>? onlyTiers,
        string? commandScratch = null)
    {
        if (example.IsCommand)
        {
            yield return !example.Run
                ? new ExampleOutcome(example.Id, example.Origin, CodeRunCommands.Tier, "skipped", example.Reason ?? "not run", null)
                : commandScratch is null
                    ? new ExampleOutcome(example.Id, example.Origin, CodeRunCommands.Tier, "skipped",
                        $"{example.CommandLine} is checked by frog examples check, not here", null)
                    : RunCommandExample(example, commandScratch);
            yield break;
        }
        if (!example.Runs)
        {
            yield return CompileOnly(example, runner);
            yield break;
        }
        foreach (string tier in example.Tiers.Where(tier => onlyTiers is null || onlyTiers.Contains(tier)))
        {
            if (tier == CodeRunTiers.Native)
            {
                yield return new ExampleOutcome(example.Id, example.Origin, tier, "skipped",
                    "the native tier is not checked by frog examples check yet (frog run --native runs it)", null);
                continue;
            }
            CodeRunResult result = tier == CodeRunTiers.Il
                ? runner.Run(example.ToRequest(), RunOnIlTier)
                : runner.Run(example.ToRequest());
            if (tier == CodeRunTiers.Il && result.Diagnostics.Any(diagnostic => diagnostic.Code == "FLETPG09"))
            {
                yield return new ExampleOutcome(example.Id, example.Origin, tier, "skipped",
                    result.Diagnostics.First(diagnostic => diagnostic.Code == "FLETPG09").Message, result);
                continue;
            }
            string? mismatch = example.Expect.Mismatch(result);
            yield return new ExampleOutcome(example.Id, example.Origin, tier, mismatch is null ? "passed" : "failed", mismatch, result);
        }
    }

    /// <summary>
    /// An example a page does not run (a declared capability, or <c>run: false</c>) still compiles: against frog's own
    /// host, which has the modules a capability reaches, plus the runner's <c>readLine()</c>. Expected codes are checked
    /// when the compilation fails; a run's output cannot be.
    /// </summary>
    private ExampleOutcome CompileOnly(CodeRunExample example, CodeRunner runner)
    {
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(TextWriter.Null, null, http, projectRoot: runner.Root,
            configure: builder => CodeRunner.ConfigureHost(builder, new StandardInputModule()));
        CodeRunResult result = runner.Compile(example.ToRequest(), host);
        string why = example.Reason ?? CodeRunCapabilities.WhyNotRunnable(example.Capabilities) ?? "not run";
        string? mismatch = null;
        if (result.Reason is not null || result.ExitCode == CodeRunExitCodes.HostFailure)
        {
            mismatch = result.Stderr.TrimEnd();
        }
        else if (result.ExitCode != CodeRunExitCodes.Success)
        {
            mismatch = example.Expect.CodeList.Count > 0
                ? example.Expect.Mismatch(result)
                : "it does not compile: " + result.Stderr.TrimEnd();
        }
        return new ExampleOutcome(example.Id, example.Origin, CodeRunTiers.Vm, mismatch is null ? "compiled" : "failed",
            mismatch ?? why, result);
    }

    /// <summary>
    /// A command example (Froglet.CodeRun.CodeRunCommands): its files written in a folder of their own, this frog started
    /// there with the command's words, colours off and its errors in its output, the example's input on its standard
    /// input, stopped past the time limit; its output, the folder's path read as <c>.</c>, compared with the expected one.
    /// </summary>
    private static ExampleOutcome RunCommandExample(CodeRunExample example, string scratch)
    {
        string folder = Path.Combine(scratch, "command-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            foreach (CodeRunFile file in example.Files)
            {
                string path = Path.Combine(folder, file.Name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, file.Text);
            }
            Directory.CreateDirectory(folder);
            (int exit, string output, bool timedOut, bool cut) = RunFrogItself(example.Command, folder, example.Stdin);
            string shown = CodeRunCommands.Masked(output, Path.GetFullPath(folder), durations: false);
            CodeRunResult result = new() { ExitCode = exit, Stdout = shown, StdoutTruncated = cut };
            string? mismatch = timedOut
                ? $"{example.CommandLine} ran past {FrogFormat.Duration(CodeRunCommands.TimeLimit)} and was stopped"
                : cut
                    ? $"{example.CommandLine} printed more than {CodeRunCommands.MaxOutputChars / 1024} K characters"
                    : example.Expect.CommandMismatch(exit, shown);
            return new ExampleOutcome(example.Id, example.Origin, CodeRunCommands.Tier, mismatch is null ? "passed" : "failed", mismatch, result);
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The scratch folder is removed as a whole at the end.
            }
        }
    }

    /// <summary>This frog run as a process in <paramref name="folder"/>: its exit code and output (stderr merged).</summary>
    private static (int Exit, string Output, bool TimedOut, bool Cut) RunFrogItself(IReadOnlyList<string> words, string folder, string? stdin)
    {
        ProcessStartInfo start;
        if (FrogLaunchers.FrogExecutable() is { } frog)
        {
            start = new ProcessStartInfo(frog);
        }
        else if (Environment.ProcessPath is { } self && typeof(Cli).Assembly.Location is { Length: > 0 } assembly)
        {
            // `dotnet frog.dll` with no apphost beside it.
            start = new ProcessStartInfo(self);
            start.ArgumentList.Add(assembly);
        }
        else
        {
            throw new FrogPackageException("frog cannot tell where it is, so it cannot run a command example.");
        }
        foreach (string word in words)
            start.ArgumentList.Add(word);
        start.WorkingDirectory = folder;
        start.UseShellExecute = false;
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        System.Text.UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
        start.StandardInputEncoding = start.StandardOutputEncoding = start.StandardErrorEncoding = utf8;
        start.Environment["NO_COLOR"] = "1";
        start.Environment[CodeRunCommands.MergeStreamsVariable] = "1";

        using Process process = Process.Start(start) ?? throw new FrogPackageException("frog could not start itself for a command example.");
        Task<(string Text, bool Cut)> output = ReadCapped(process.StandardOutput, CodeRunCommands.MaxOutputChars);
        // Empty unless frog fails before it merges its streams.
        Task<(string Text, bool Cut)> error = ReadCapped(process.StandardError, CodeRunCommands.MaxOutputChars);
        try
        {
            process.StandardInput.Write(stdin ?? "");
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It exited without reading its input.
        }
        if (!process.WaitForExit(CodeRunCommands.TimeLimit))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            return (CodeRunExitCodes.TimeLimit, output.Result.Text + error.Result.Text, true, false);
        }
        process.WaitForExit();
        return (process.ExitCode, output.Result.Text + error.Result.Text, false, output.Result.Cut || error.Result.Cut);
    }

    /// <summary>A stream read to its end, at most <paramref name="most"/> characters kept.</summary>
    private static async Task<(string Text, bool Cut)> ReadCapped(StreamReader reader, int most)
    {
        System.Text.StringBuilder kept = new();
        char[] buffer = new char[8192];
        bool cut = false;
        int read;
        while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            int room = most - kept.Length;
            if (read > room)
                cut = true;
            kept.Append(buffer, 0, Math.Max(0, Math.Min(read, room)));
        }
        return (kept.ToString(), cut);
    }

    /// <summary>The IL tier as frog run --il runs a program: its top-level code, under the example's budget.</summary>
    private static FletExecutionResult RunOnIlTier(BytecodeModule module, FletHost host, long instructionBudget, string entryPath)
    {
        FletIlModuleCompilationResult il = new FletIlCompiler(module, host, new FletIlCompilationOptions
            {
                // Exact: the VM's count, so an example that fits its budget on the VM fits it here.
                BudgetMode = FletIlBudgetMode.Exact,
                InstructionBudget = instructionBudget,
            })
            .CompileModule(entryFunction: null);
        if (!il.IsSuccess)
            throw new CodeRunTierRefusedException("The IL tier cannot compile this example: " + il.FailureReason);
        using FletIlCompiledModule compiled = il.Module!;
        try
        {
            compiled.Initialize();
            return FletExecutionResult.Success(FletValue.Null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return FletExecutionResult.Failure(compiled.DescribeFailure(exception, entryPath));
        }
    }

    private void PrintOutcomes(IReadOnlyList<ExampleOutcome> outcomes)
    {
        foreach (ExampleOutcome outcome in outcomes)
        {
            string name = outcome.Id.Length > 0 ? outcome.Id : DisplayPath(outcome.Origin);
            string tier = outcome.Tier.Length > 0 ? _out.Dim(" " + outcome.Tier) : "";
            string line = outcome.Status switch
            {
                "passed" => $"  {_out.Green("✓")} {name}{tier}",
                "compiled" => $"  {_out.Green("✓")} {name}{tier} {_out.Dim("compiled, not run: " + outcome.Detail)}",
                "skipped" => $"  {_out.Dim("-")} {name}{tier} {_out.Dim("skipped: " + outcome.Detail)}",
                _ => $"  {_out.Red("✗")} {name}{tier}: {outcome.Detail?.Replace("\n", "\n    ", StringComparison.Ordinal)}",
            };
            _out.Line(line);
            if (outcome.Failed && outcome.Id.Length > 0)
                _out.Line(_out.Dim("      " + DisplayPath(outcome.Origin)));
        }
    }

    /// <summary>The <c>coderun-check/1</c> report: each example on each tier, with its result as a page receives it.</summary>
    private static string ExamplesReport(IReadOnlyList<ExampleOutcome> outcomes) => CodeRunJson.Write(writer =>
    {
        writer.WriteString("format", ExamplesReportFormat);
        writer.WriteNumber("passed", outcomes.Count(outcome => outcome.Status is "passed" or "compiled"));
        writer.WriteNumber("failed", outcomes.Count(outcome => outcome.Failed));
        writer.WriteNumber("skipped", outcomes.Count(outcome => outcome.Status == "skipped"));
        writer.WriteStartArray("examples");
        foreach (ExampleOutcome outcome in outcomes)
        {
            writer.WriteStartObject();
            writer.WriteString("id", outcome.Id);
            writer.WriteString("origin", outcome.Origin);
            writer.WriteString("tier", outcome.Tier);
            writer.WriteString("status", outcome.Status);
            if (outcome.Detail is not null)
                writer.WriteString("detail", outcome.Detail);
            if (outcome.Result is { } result)
            {
                writer.WriteStartObject("result");
                CodeRunJson.WriteResultFields(writer, result);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });
}
