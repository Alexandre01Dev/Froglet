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

void Note(string reason, string where)
{
    if (!reasons.TryGetValue(reason, out var entry)) entry = (0, new List<string>());
    entry.Where.Add(Path.GetRelativePath(Environment.CurrentDirectory, where.Split(" :: ")[0]));
    reasons[reason] = (entry.Count + 1, entry.Where);
}
