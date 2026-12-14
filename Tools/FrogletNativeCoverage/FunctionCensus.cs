using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;

/// <summary>
/// <c>--functions</c>: the refusals counted per function rather than per program. Each program is compiled whole with
/// <see cref="FletCCompiler.CensusProgram"/>, which sets a refused function aside and goes on, so every function the
/// program reaches is <i>native</i>, <i>refused</i> in itself, or <i>blocked</i> by a refused callee: a function is
/// emitted with its callees or not at all, so one refused helper takes every caller with it. Functions are counted
/// once across programs (by source file, name and offset), since one module imported by several programs is the
/// same code.
/// </summary>
/// <remarks>
/// "Hot" is static here: a function with a backward jump (a loop) or one blocked through such a function. The
/// census does not run the programs, so it cannot weigh a refusal by time spent; the benchmark suite does that for
/// the kernels.
/// </remarks>
internal static class FunctionCensus
{
    private sealed record FunctionFact(string Key, string Program, string Name, bool HasLoop)
    {
        public string State { get; set; } = "native";
        public string? Reason { get; set; }
        public string? BlockedBy { get; set; }
        public string? Detail { get; set; }
    }

    public static int Run(IReadOnlyList<string> roots, bool listAll, string? markdown)
    {
        Dictionary<string, FunctionFact> facts = new(StringComparer.Ordinal);
        List<(string Program, string State, string? Reason)> programs = [];
        foreach (string root in roots)
        foreach (string file in (File.Exists(root) ? (IEnumerable<string>)new[] { root } : Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories).Order()))
        {
            // Installed copies of packages (.frog/packages) are counted where they are published from.
            if (file.Replace('\\', '/').Contains("/.frog/", StringComparison.Ordinal))
                continue;
            string program = Path.GetRelativePath(Environment.CurrentDirectory, file);
            FletHost host = new FletHostBuilder()
                .AddStandardLoweringHandlers()
                .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
                .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
                .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
                .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
                .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
                .AddModule(new Froglet.StandardLibrary.Http.HttpFletModule(new FletEventLoop(), TextWriter.Null))
                // Extern declarations compile without their library: the C backend calls them directly.
                .AllowNativeLibraries()
                .Build();
            FletCompilationResult result;
            try
            {
                string full = Path.GetFullPath(file);
                string text = File.ReadAllText(full);
                // A benchmark kernel reads the global the suite prepends.
                if (text.Contains("iterationCount", StringComparison.Ordinal) && !Regex.IsMatch(text, @"^Int iterationCount =", RegexOptions.Multiline))
                    text = "Int iterationCount = 1;\n" + text;
                Task<FletCompilationResult> task = Task.Run(() => FletCompilation.Create(text, full).Compile(host));
                if (!task.Wait(TimeSpan.FromSeconds(File.Exists(root) ? 300 : 20))) { programs.Add((program, "skipped", "compiler hang")); continue; }
                result = task.Result;
            }
            catch (Exception exception) { programs.Add((program, "skipped", "compiler threw " + exception.GetType().Name)); continue; }
            if (!result.IsSuccess)
            {
                string first = result.Diagnostics.FirstOrDefault(d => d.Severity == Froglet.Diagnostics.FletDiagnosticSeverity.Error)?.ToString() ?? "?";
                programs.Add((program, "skipped", "does not compile for the VM: " + Regex.Replace(first, @"'[^']*'|\([^)]*\)|\d+", "…")));
                continue;
            }
            BytecodeModule module = result.Module!;
            FletCCompiler compiler = new(module, host);

            FletCCompilationResult whole;
            try { whole = compiler.CompileProgram(); }
            catch (Exception exception) { whole = new FletCCompilationResult(null, null, new FletCFallbackReason("THREW", exception.GetType().Name + ": " + exception.Message)); }
            programs.Add((program, whole.IsSuccess ? "native" : "refused", whole.IsSuccess ? null : Normalise(whole.FailureReason!)));

            IReadOnlyList<FletCCensusEntry> entries;
            try { entries = compiler.CensusProgram(); }
            catch (Exception exception)
            {
                entries = [new FletCCensusEntry(-1, null, new FletCFallbackReason("THREW", exception.GetType().Name + ": " + exception.Message), null)];
            }
            foreach (FletCCensusEntry entry in entries)
            {
                if (entry.FunctionId < 0)
                {
                    string key = program + "#<program>#" + entry.Refused!.Code;
                    facts.TryAdd(key, new FunctionFact(key, program, "<whole program>", false)
                        { State = "refused", Reason = Normalise(entry.Refused!), Detail = entry.Refused!.Message });
                    continue;
                }
                FletFunction function = module.Functions[entry.FunctionId];
                string functionKey = Key(module, function);
                if (facts.ContainsKey(functionKey))
                    continue;
                FunctionFact fact = new(functionKey, program, function.Name, HasLoop(module, function, entry.FunctionId));
                facts[functionKey] = fact;
                if (entry.Refused is { } reason)
                {
                    fact.State = "refused";
                    fact.Reason = Normalise(reason);
                    fact.Detail = reason.Message;
                }
                else if (entry.BlockedBy is int blocker)
                {
                    fact.State = "blocked";
                    fact.BlockedBy = Key(module, module.Functions[blocker]);
                }
            }
        }

        // Blocked functions are charged to the refusal at the root of their chain.
        Dictionary<string, (int Refused, int RefusedHot, int Blocked, int BlockedHot, List<string> Where)> table = new(StringComparer.Ordinal);
        foreach (FunctionFact fact in facts.Values.Where(fact => fact.State != "native"))
        {
            string reason = fact.Reason ?? "";
            if (fact.State == "blocked")
                reason = fact.BlockedBy is { } root && facts.TryGetValue(root, out FunctionFact? origin) && origin.Reason is { } own
                    ? own
                    : "(blocked by a callee counted in another program)";
            if (!table.TryGetValue(reason, out var row)) row = (0, 0, 0, 0, []);
            if (fact.State == "refused")
            {
                row.Refused++;
                if (fact.HasLoop) row.RefusedHot++;
                row.Where.Add($"{fact.Program}::{fact.Name}");
            }
            else
            {
                row.Blocked++;
                if (fact.HasLoop) row.BlockedHot++;
            }
            table[reason] = row;
        }

        int total = facts.Count, native = facts.Values.Count(f => f.State == "native"),
            refused = facts.Values.Count(f => f.State == "refused"), blocked = facts.Values.Count(f => f.State == "blocked");
        using StringWriter report = new();
        report.WriteLine($"Programs: {programs.Count}; compile for the VM {programs.Count(p => p.State != "skipped")}; " +
                         $"fully native {programs.Count(p => p.State == "native")}.");
        report.WriteLine($"Functions: {total}; native {native} ({100.0 * native / Math.Max(1, total):F1}%), " +
                         $"refused in themselves {refused}, blocked by a callee {blocked}.");
        report.WriteLine();
        report.WriteLine("| Reason | Refused | with a loop | Blocked callers | with a loop | Examples |");
        report.WriteLine("|---|---|---|---|---|---|");
        foreach (var (reason, row) in table.OrderByDescending(pair => pair.Value.Refused + pair.Value.Blocked))
        {
            string examples = string.Join("; ", listAll ? row.Where : row.Where.Take(3));
            report.WriteLine($"| {reason.Replace("|", "\\|")} | {row.Refused} | {row.RefusedHot} | {row.Blocked} | {row.BlockedHot} | {examples.Replace("|", "\\|")} |");
        }
        report.WriteLine();
        report.WriteLine("Programs refused whole, by first reason:");
        report.WriteLine();
        foreach (var group in programs.Where(p => p.State == "refused").GroupBy(p => p.Reason).OrderByDescending(g => g.Count()))
            report.WriteLine($"- {group.Count()} × {group.Key} — e.g. {string.Join(", ", group.Take(listAll ? int.MaxValue : 3).Select(p => p.Program))}");
        report.WriteLine();
        report.WriteLine("Skipped:");
        foreach (var group in programs.Where(p => p.State == "skipped").GroupBy(p => p.Reason))
            report.WriteLine($"- {group.Count()} × {group.Key}");
        if (listAll)
        {
            report.WriteLine();
            report.WriteLine("Refused functions, in detail:");
            foreach (FunctionFact fact in facts.Values.Where(f => f.State == "refused").OrderBy(f => f.Reason))
                report.WriteLine($"- {fact.Program}::{fact.Name}{(fact.HasLoop ? " (loop)" : "")}: {fact.Detail}");
        }
        Console.Write(report.ToString());
        if (markdown is not null)
            File.WriteAllText(markdown, report.ToString());
        return 0;
    }

    private static string Key(BytecodeModule module, FletFunction function)
    {
        Instruction first = module.Instructions[Math.Min(function.EntryPoint, module.Instructions.Count - 1)];
        string file = (uint)first.SourceIndex < (uint)module.Sources.Count ? module.Sources[first.SourceIndex].FilePath : "?";
        return $"{PackageKey(file)}#{function.Name}@{first.Span.Start}";
    }

    private static readonly Dictionary<string, string?> s_packageRoots = new(StringComparer.Ordinal);

    /// <summary>
    /// A file of a package is the same code wherever the package is installed or checked out: it is keyed by the
    /// package's name (its froglet.fletproj) and its path inside the package.
    /// </summary>
    private static string PackageKey(string file)
    {
        for (string? directory = Path.GetDirectoryName(file); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (!s_packageRoots.TryGetValue(directory, out string? name))
            {
                string manifest = Path.Combine(directory, "froglet.fletproj");
                name = File.Exists(manifest)
                    ? File.ReadLines(manifest).Select(line => Regex.Match(line, @"^name\s+(\S+)")).FirstOrDefault(match => match.Success)?.Groups[1].Value
                    : null;
                s_packageRoots[directory] = name;
            }
            if (name is not null)
                return $"package:{name}/{Path.GetRelativePath(directory, file).Replace('\\', '/')}";
        }
        return file;
    }

    private static bool HasLoop(BytecodeModule module, FletFunction function, int id)
    {
        int end = module.Instructions.Count;
        foreach (FletFunction other in module.Functions)
        {
            if (other.EntryPoint > function.EntryPoint && other.EntryPoint < end)
                end = other.EntryPoint;
        }
        for (int index = function.EntryPoint; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse && instruction.Operand <= index)
                return true;
        }
        return false;
    }

    private static string Normalise(FletCFallbackReason reason)
    {
        string text = reason.ToString();
        if (reason.Code == "FLETC1503")
        {
            // The IL tier's own code is the useful part; its message names the function, which would split rows.
            Match il = Regex.Match(text, @"\[(FLETIL\d+)\]\s*(.*)");
            if (il.Success)
                return $"[FLETC1503/{il.Groups[1].Value}] " + Regex.Replace(il.Groups[2].Value, "'[^']*'", "'…'");
        }
        if (reason.Code is not ("FLETC1501" or "FLETC1502"))
            text = Regex.Replace(text, "'[^']*'", "'…'");
        return Regex.Replace(text, @"\(return type\)|\(parameter \d+\)|\(stack slot \d+\)|\(local \d+\)", "(signature or slot)");
    }
}
