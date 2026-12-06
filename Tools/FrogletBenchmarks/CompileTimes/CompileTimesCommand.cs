using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Platforms;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Fory;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Froglet.Syntax;
using Froglet.Text;

namespace FrogletBenchmarks.CompileTimes;

/// <summary>
/// <c>compile-times --entry file.flet [--iterations N] [--c-out dir] [--prefix text]</c>: how long the Froglet
/// compiler takes on one program, in this process, phase by phase. Prints one JSON object per iteration.
/// </summary>
/// <remarks>
/// <para>
/// Iteration 0 runs in a fresh process, so it includes the JIT compiling the compiler itself ("cold in process");
/// the later iterations are what a long-lived compiler (the language server) pays ("warm"). Process start-up
/// (the .NET runtime, assembly loading) is not in these figures: CompileTimes/measure.py times whole processes.
/// </para>
/// <para>
/// Each iteration does, in this order: the compilation <c>frog check</c> and <c>frog run</c> do
/// (<see cref="FletCompilation.Compile"/>, which is the VM tier's whole compile), then the same pipeline again,
/// replicated here phase by phase for a project with no package and one platform (parse the entry, read and parse
/// the imported modules, type-check and emit bytecode, run the analyzers), then the IL tier from the module
/// (<see cref="FletIlCompiler.CompileModule(string?)"/>: typed lowering and IL emission; the .NET JIT compiles that
/// IL lazily at run time, which is not counted), then the C backend (<see cref="FletCCompiler.CompileProgram"/>:
/// typed lowering and C emission). The replica must produce the same number of instructions and functions as the
/// real compilation, or the command fails: the breakdown is only reported when it describes the same work.
/// </para>
/// </remarks>
internal static class CompileTimesCommand
{
    public static int Run(string[] args)
    {
        string? entry = null;
        int iterations = 10;
        string? cOut = null;
        string prefix = "";
        bool phasesFirst = false;
        for (int index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--entry": entry = args[++index]; break;
                case "--iterations": iterations = int.Parse(args[++index], CultureInfo.InvariantCulture); break;
                case "--c-out": cOut = args[++index]; break;
                // The suite's kernels read a global the suite prepends (`Int iterationCount = N;`).
                case "--prefix": prefix = args[++index].Replace("\\n", "\n", StringComparison.Ordinal); break;
                // Cold figures for the breakdown: the replica first, before the real compilation warms the JIT.
                case "--phases-first": phasesFirst = true; break;
                default: throw new ArgumentException($"compile-times: unknown option '{args[index]}'.");
            }
        }
        if (entry is null)
            throw new ArgumentException("compile-times: --entry file.flet is required.");
        entry = Path.GetFullPath(entry);
        string text = prefix + File.ReadAllText(entry, Encoding.UTF8);
        // What the process paid before Main: the .NET runtime's start-up (and, for a single-file app, its extraction).
        double startToMainMs = Math.Round((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds, 1);

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            Dictionary<string, object?> row = new() { ["iteration"] = iteration, ["entry"] = entry };
            if (iteration == 0)
                row["processStartToMainMs"] = startToMainMs;
            Probe iterationStart = Probe.Now();
            BytecodeModule? module;
            if (phasesFirst)
            {
                Phases(text, entry, row);
                module = Official(text, entry, row);
            }
            else
            {
                module = Official(text, entry, row);
                Phases(text, entry, row);
            }
            if (module is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(row));
                return 1;
            }
            if (row.TryGetValue("phaseInstructions", out object? instructions) && (int)instructions! != module.Instructions.Count)
                throw new InvalidOperationException("The phase replica compiled a different program; the breakdown is void.");

            Il(module, row);
            C(module, row, iteration == 0 ? cOut : null);
            Probe iterationEnd = Probe.Now();
            row["iterationJitMs"] = Math.Round((iterationEnd.Jit - iterationStart.Jit).TotalMilliseconds, 1);
            row["iterationJitMethods"] = iterationEnd.JitMethods - iterationStart.JitMethods;
            row["iterationAllocMB"] = Math.Round((iterationEnd.Allocated - iterationStart.Allocated) / 1048576.0, 1);
            row["iterationGcs"] = $"{iterationEnd.Gen0 - iterationStart.Gen0}/{iterationEnd.Gen1 - iterationStart.Gen1}/" +
                $"{iterationEnd.Gen2 - iterationStart.Gen2}";
            Console.WriteLine(JsonSerializer.Serialize(row));
        }
        return 0;
    }

    private static FletHost CreateHost()
    {
        // The host frog builds (Tools/FrogCli/Cli.cs CreateHost), without the LilyFrame capability names, which only
        // matter to programs that request them.
        HttpFletModule http = new(new FletEventLoop());
        return new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(http)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .AddForyModules()
            .Build();
    }

    private static BytecodeModule? Official(string text, string entry, Dictionary<string, object?> row)
    {
        Stopwatch clock = Stopwatch.StartNew();
        Begin();
        FletHost host = CreateHost();
        Mark(row, "host", clock);
        clock.Restart();
        Begin();
        FletCompilationResult result = FletCompilation.Create(text, entry).Compile(host);
        Mark(row, "vmCompile", clock);
        row["errors"] = result.Diagnostics.Count(d => d.Severity == FletDiagnosticSeverity.Error);
        if (!result.IsSuccess)
        {
            row["firstError"] = result.Diagnostics.FirstOrDefault(d => d.Severity == FletDiagnosticSeverity.Error)?.ToString();
            return null;
        }
        row["instructions"] = result.Module!.Instructions.Count;
        row["functions"] = result.Module.Functions.Count;
        return result.Module;
    }

    /// <summary>
    /// <see cref="FletCompilation"/>'s CompileCore and CompilePlatform, for the case they take with a manifest and no
    /// package, on the compilation platform only, with a stopwatch between the phases.
    /// </summary>
    private static void Phases(string text, string entry, Dictionary<string, object?> row)
    {
        FletHost host = CreateHost();
        Stopwatch clock = Stopwatch.StartNew();
        Begin();
        SyntaxTree tree = SyntaxTree.Parse(text, entry);
        Mark(row, "parseEntry", clock);

        clock.Restart();
        Begin();
        FletProjectManifestResult manifestResult = FletProjectManifest.Discover(entry, host.ManifestDirectiveProviders);
        FletProjectManifest? manifest = manifestResult.Manifest;
        FletInstalledPackageSet? installed = null;
        if (manifest is not null)
            installed = FletInstalledPackageSet.Load(manifest, new DiagnosticBag());
        FletProjectSettings settings = manifest is null
            ? FletProjectSettings.WithDefaultStandardLibrary(tree.Text)
            : FletProjectSettings.FromManifest(manifest, installed);
        if (settings.PackageReferences.Count > 0)
        {
            row["phasesSkipped"] = "the project has package references; the replica covers projects without";
            return;
        }
        DiagnosticBag packageDiagnostics = new();
        FletPackageSet packageSet = FletPackageResolver.Resolve([.. host.Packages], packageDiagnostics, tree.Text, new(0, 0));
        FletProjectPlatforms platforms = manifest?.Platforms ?? FletProjectPlatforms.None(entry);
        FletPlatformSet targeted = platforms.TargetedFor(host.Platform);
        if (targeted.Names.Count() > 1)
        {
            row["phasesSkipped"] = "the project targets several platforms; the replica compiles one";
            return;
        }
        FletPlatformSelection selection = new(targeted, host.Platform, explicitTargets: platforms.Targeted is not null);
        FletPlatformPassResults passes = new(targeted);
        selection.BeginPass(host.Platform);
        FletExtensionPipeline pipeline = new(packageSet, settings, host.LoweringHandlers);
        Mark(row, "setup", clock);

        clock.Restart();
        Begin();
        DiagnosticBag lowering = new();
        SourceText selected = selection.Select(tree.Text, pipeline.ParseWithSyntaxes);
        SyntaxTree entryTree = ReferenceEquals(selected, tree.Text)
            ? pipeline.ReparseAndLowerEntry(tree, lowering)
            : pipeline.ParseAndLower(selected, lowering);
        if (FletSourceSynthesis.Generate(entryTree, host.BuildTarget) is { } decoders)
            entryTree = pipeline.ParseAndLower(entryTree.Text.Append("\n" + decoders), lowering);
        Mark(row, "lowerEntry", clock);

        clock.Restart();
        Begin();
        SourceModuleGraphResult graph = SourceModuleGraphBuilder.Build(entryTree, host, settings, pipeline, selection);
        Mark(row, "moduleGraph", clock);
        if (!graph.IsSuccess)
        {
            row["phasesSkipped"] = "the module graph failed: " + graph.Diagnostics.FirstOrDefault();
            return;
        }
        row["modules"] = graph.Graph!.Modules.Count;
        row["sourceChars"] = graph.Graph.Modules.Sum(m => m.SyntaxTree.Text.Length);

        clock.Restart();
        Begin();
        passes.RecordUses(selection.Platform, graph.Graph!, host);
        BytecodeCompiler compiler = new(graph.Graph!, host, manifest?.Edition ?? FletEdition.Gradual)
        {
            TypeProbes = FletPlatformPassResults.ArmProbes(selection),
            SelectedPlatform = selection.Platform
        };
        FletCompilationResult compiled = compiler.Compile();
        Mark(row, "checkAndEmit", clock);

        clock.Restart();
        Begin();
        FletAnalyzerRunner.Run(
            host.Analyzers,
            graph.Graph!.Modules.Select(m => m.SyntaxTree).ToArray(),
            pipeline.Suppressions,
            t => pipeline.CreateAnalyzerSnapshot(t.Text),
            isLinkedSyntax: true);
        Mark(row, "analyzers", clock);
        if (compiled.Module is not null)
            row["phaseInstructions"] = compiled.Module.Instructions.Count;
    }

    private static void Il(BytecodeModule module, Dictionary<string, object?> row)
    {
        Stopwatch clock = Stopwatch.StartNew();
        Begin();
        FletIlModuleCompilationResult il = new FletIlCompiler(module, CreateHost()).CompileModule(EntryFunction(module));
        Mark(row, "il", clock);
        row["ilOk"] = il.IsSuccess;
        if (!il.IsSuccess)
            row["ilRefusal"] = il.FailureReason;
        il.Module?.Dispose();
    }

    private static void C(BytecodeModule module, Dictionary<string, object?> row, string? cOut)
    {
        Stopwatch clock = Stopwatch.StartNew();
        Begin();
        FletCCompilationResult emitted = new FletCCompiler(module, CreateHost()).CompileProgram(EntryFunction(module));
        Mark(row, "cEmit", clock);
        row["cOk"] = emitted.IsSuccess;
        if (!emitted.IsSuccess)
        {
            row["cRefusal"] = $"{emitted.FailureReason!.Code}: {emitted.FailureReason.Message}";
            return;
        }
        row["cBytes"] = emitted.Source!.Length;
        row["cLines"] = emitted.Source.Count(c => c == '\n');
        if (cOut is null)
            return;
        Directory.CreateDirectory(cOut);
        // frog run --native appends a main to the unit (Cli.Run.cs NativeMainSource). Without one, every function but
        // the module's initializer is static and unreachable, and gcc -O2 deletes them unseen: the figure would be
        // the parse alone. This main reaches the same code as frog's (it leaves out printing the result).
        string call = emitted.EntryFunctionName is { } entryFunction
            ? $"    if (status.code == NULL)\n        (void){entryFunction}(&status);\n"
            : "";
        string main = $"\n/* Added by FrogletBenchmarks compile-times: a main like frog run --native's. */\n" +
            $"int main(void) {{\n    FrogletStatus status = FROGLET_OK;\n    {emitted.EntryPointName}(&status);\n{call}" +
            "    flet_program_release();\n    return status.code == NULL ? 0 : 2;\n}\n";
        File.WriteAllText(Path.Combine(cOut, "program.c"), emitted.Source + main);
        File.WriteAllText(Path.Combine(cOut, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(cOut, "froglet-rt.c"), FletCCompiler.RuntimeSource);
    }

    /// <summary><c>main</c> when the entry file declares one without parameters, as frog run picks it.</summary>
    private static string? EntryFunction(BytecodeModule module) =>
        module.Functions.Any(f => f.Name == "main" && f.ParameterCount == 0) ? "main" : null;

    private static double Ms(Stopwatch clock) => Math.Round(clock.Elapsed.TotalMilliseconds, 3);

    /// <summary>
    /// The runtime's own counters at one instant: time the JIT spent compiling (all threads), methods it compiled,
    /// bytes allocated, collections per generation. No profiler is needed, so every machine can give them.
    /// </summary>
    private readonly record struct Probe(TimeSpan Jit, long JitMethods, long Allocated, int Gen0, int Gen1, int Gen2)
    {
        public static Probe Now() => new(
            System.Runtime.JitInfo.GetCompilationTime(currentThread: false),
            System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: false),
            GC.GetTotalAllocatedBytes(precise: false),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
    }

    [ThreadStatic] private static Probe _phaseStart;

    /// <summary>Starts a phase's counters; the phase's stopwatch starts beside it.</summary>
    private static void Begin() => _phaseStart = Probe.Now();

    /// <summary>
    /// Ends a phase: <c>{name}Ms</c> (wall), <c>{name}JitMs</c> (of which the JIT compiling the compiler, zero once
    /// warm), <c>{name}AllocMB</c> and <c>{name}Gcs</c> (gen0/gen1/gen2 collections during the phase).
    /// </summary>
    private static void Mark(Dictionary<string, object?> row, string name, Stopwatch clock)
    {
        row[name + "Ms"] = Ms(clock);
        Probe now = Probe.Now();
        row[name + "JitMs"] = Math.Round((now.Jit - _phaseStart.Jit).TotalMilliseconds, 1);
        row[name + "AllocMB"] = Math.Round((now.Allocated - _phaseStart.Allocated) / 1048576.0, 1);
        row[name + "Gcs"] = $"{now.Gen0 - _phaseStart.Gen0}/{now.Gen1 - _phaseStart.Gen1}/{now.Gen2 - _phaseStart.Gen2}";
        _phaseStart = now;
    }
}
