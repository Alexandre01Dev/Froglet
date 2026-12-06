using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;

// Native coverage: compiles every Froglet program under the given folders as a whole program with the C
// backend (FletCCompiler.CompileProgram) and ranks the reasons it refuses by how many programs each one stops,
// so the gaps between the virtual machine and the native backend are worked in the order that matters.
//
//   dotnet run --project Tools/FrogletNativeCoverage -p:SkipNativeEngineBuild=true -- \
//       Tests/Froglet.Corpus/programs Examples/Froglet Tools/FrogletBenchmarks/Suite/Kernels
//
// Each program reports only its first refusal, so fixing one reason can uncover the next. `--all` lists every
// program under each reason instead of two examples.
bool listAll = args.Contains("--all");
args = args.Where(argument => argument != "--all").ToArray();
// --runtime dir: writes froglet-rt.h and froglet-rt.c, as a unit from --emit is built with.
if (args.Length >= 2 && args[0] == "--runtime")
{
    Directory.CreateDirectory(args[1]);
    File.WriteAllText(Path.Combine(args[1], "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
    File.WriteAllText(Path.Combine(args[1], "froglet-rt.c"), FletCCompiler.RuntimeSource);
    return 0;
}
// --emit file.flet [function]: the C the backend emits for one function (default `kernel`), with the benchmark
// suite's `Int iterationCount = 1;` prepended when the file reads it.
if (args.Length >= 2 && args[0] == "--emit")
{
    string source = File.ReadAllText(args[1]);
    if (source.Contains("iterationCount") && !System.Text.RegularExpressions.Regex.IsMatch(source, "^Int iterationCount =", System.Text.RegularExpressions.RegexOptions.Multiline))
        source = "Int iterationCount = 1;\n" + source;
    FletHost emitHost = new FletHostBuilder().AddStandardLoweringHandlers()
        .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
    FletCompilationResult compiledForEmit = FletCompilation.Create(source, Path.GetFullPath(args[1])).Compile(emitHost);
    if (!compiledForEmit.IsSuccess) { Console.Error.WriteLine(string.Join("\n", compiledForEmit.Diagnostics)); return 1; }
    FletCCompilationResult unit = new FletCCompiler(compiledForEmit.Module!, emitHost).CompileFunction(args.Length > 2 ? args[2] : "kernel");
    if (!unit.IsSuccess) { Console.Error.WriteLine(unit.FailureReason); return 1; }
    Console.Write(unit.Source);
    return 0;
}
// --functions [--md path]: per-function census (FunctionCensus.cs).
// --alloc root... [--tsv path]: what each program that compiles whole allocates natively (AllocationCensus).
if (args.Contains("--alloc"))
{
    int at = Array.IndexOf(args, "--tsv");
    string? tsv = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    return AllocationCensus.Run(args.Where((argument, index) => argument is not ("--alloc" or "--tsv") && (at < 0 || index != at + 1)).ToArray(), tsv);
}
if (args.Contains("--functions"))
{
    int md = Array.IndexOf(args, "--md");
    string? markdown = md >= 0 && md + 1 < args.Length ? args[md + 1] : null;
    string[] roots = args.Where((argument, index) => argument != "--functions" && argument != "--md" && (md < 0 || index != md + 1)).ToArray();
    return FunctionCensus.Run(roots, listAll, markdown);
}
Dictionary<string, (int Count, List<string> Where)> reasons = new();
int programs = 0, compiled = 0, functions = 0, native = 0, fullyNative = 0;
foreach (string root in args)
foreach (string file in Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories).Order())
{
    programs++;
    FletHost host = new FletHostBuilder().AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
    FletCompilationResult result;
    Task<FletCompilationResult> task = Task.Run(() => FletCompilation.Create(File.ReadAllText(file), Path.GetFileName(file)).Compile(host));
    try
    {
        result = await task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    catch (TimeoutException) when (!task.IsCompleted) { Note("COMPILER HANG", file); continue; }
    catch (Exception exception) { Note("COMPILER THREW " + exception.GetType().Name, file); continue; }
    if (!result.IsSuccess) { Note("does not compile for the VM either", file); continue; }
    compiled++;
    var module = result.Module!;
    FletCCompiler compiler = new(module, host);
    functions++;
    FletCCompilationResult emitted;
    try { emitted = compiler.CompileProgram(); }
    catch (Exception exception) { Note("EMITTER THREW " + exception.GetType().Name + ": " + exception.Message, file); continue; }
    if (emitted.IsSuccess) { native++; fullyNative++; continue; }
    string reason = emitted.FailureReason!.ToString();
    if (!reason.Contains("FLETC1501") && !reason.Contains("FLETC1502"))
        reason = Regex.Replace(reason, "'[^']*'", "'…'", RegexOptions.NonBacktracking);
    reason = Regex.Replace(reason, "\\(return type\\)|\\(parameter \\d+\\)|\\(stack slot \\d+\\)", "(signature or slot)", RegexOptions.NonBacktracking);
    Note(reason, file);
}
Console.WriteLine($"programs {programs}, compile for the VM {compiled}, fully native {fullyNative}");
Console.WriteLine($"native programs {native} of {compiled} ({100.0 * native / Math.Max(1, compiled):F1}%)");
Console.WriteLine();
foreach (var (reason, (count, where)) in reasons.OrderByDescending(pair => pair.Value.Count))
    Console.WriteLine($"{count,5}  {reason}\n         e.g. {string.Join("; ", listAll ? where : where.Take(2))}");
return 0;

void Note(string reason, string where)
{
    if (!reasons.TryGetValue(reason, out var entry)) entry = (0, new List<string>());
    entry.Where.Add(Path.GetRelativePath(Environment.CurrentDirectory, where.Split(" :: ")[0]));
    reasons[reason] = (entry.Count + 1, entry.Where);
}
