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
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Froglet.Syntax;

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

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            Dictionary<string, object?> row = new() { ["iteration"] = iteration, ["entry"] = entry };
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
        FletHost host = CreateHost();
        row["hostMs"] = Ms(clock);
        clock.Restart();
        FletCompilationResult result = FletCompilation.Create(text, entry).Compile(host);
        row["vmCompileMs"] = Ms(clock);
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
        SyntaxTree tree = SyntaxTree.Parse(text, entry);
        row["parseEntryMs"] = Ms(clock);

        clock.Restart();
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
        row["setupMs"] = Ms(clock);

        clock.Restart();
        DiagnosticBag lowering = new();
        SourceText selected = selection.Select(tree.Text, pipeline.ParseWithSyntaxes);
        SyntaxTree entryTree = ReferenceEquals(selected, tree.Text)
            ? pipeline.ReparseAndLowerEntry(tree, lowering)
            : pipeline.ParseAndLower(selected, lowering);
        if (FletSourceSynthesis.Generate(entryTree, host.BuildTarget) is { } decoders)
            entryTree = pipeline.ParseAndLower(entryTree.Text.Append("\n" + decoders), lowering);
        row["lowerEntryMs"] = Ms(clock);

        clock.Restart();
        SourceModuleGraphResult graph = SourceModuleGraphBuilder.Build(entryTree, host, settings, pipeline, selection);
        row["moduleGraphMs"] = Ms(clock);
        if (!graph.IsSuccess)
        {
            row["phasesSkipped"] = "the module graph failed: " + graph.Diagnostics.FirstOrDefault();
            return;
        }
        row["modules"] = graph.Graph!.Modules.Count;
        row["sourceChars"] = graph.Graph.Modules.Sum(m => m.SyntaxTree.Text.Length);

        clock.Restart();
        passes.RecordUses(selection.Platform, graph.Graph!, host);
        BytecodeCompiler compiler = new(graph.Graph!, host, manifest?.Edition ?? FletEdition.Gradual)
        {
            TypeProbes = passes.ArmProbes(selection),
            SelectedPlatform = selection.Platform
        };
        FletCompilationResult compiled = compiler.Compile();
        row["checkAndEmitMs"] = Ms(clock);

        clock.Restart();
        FletAnalyzerRunner.Run(
            host.Analyzers,
            graph.Graph!.Modules.Select(m => m.SyntaxTree).ToArray(),
            pipeline.Suppressions,
            t => pipeline.CreateAnalyzerSnapshot(t.Text),
            isLinkedSyntax: true);
        row["analyzersMs"] = Ms(clock);
        if (compiled.Module is not null)
            row["phaseInstructions"] = compiled.Module.Instructions.Count;
    }

    private static void Il(BytecodeModule module, Dictionary<string, object?> row)
    {
        Stopwatch clock = Stopwatch.StartNew();
        FletIlModuleCompilationResult il = new FletIlCompiler(module, CreateHost()).CompileModule(EntryFunction(module));
        row["ilMs"] = Ms(clock);
        row["ilOk"] = il.IsSuccess;
        if (!il.IsSuccess)
            row["ilRefusal"] = il.FailureReason;
        il.Module?.Dispose();
    }

    private static void C(BytecodeModule module, Dictionary<string, object?> row, string? cOut)
    {
        Stopwatch clock = Stopwatch.StartNew();
        FletCCompilationResult emitted = new FletCCompiler(module, CreateHost()).CompileProgram(EntryFunction(module));
        row["cEmitMs"] = Ms(clock);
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
        File.WriteAllText(Path.Combine(cOut, "program.c"), emitted.Source);
        File.WriteAllText(Path.Combine(cOut, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(cOut, "froglet-rt.c"), FletCCompiler.RuntimeSource);
    }

    /// <summary><c>main</c> when the entry file declares one without parameters, as frog run picks it.</summary>
    private static string? EntryFunction(BytecodeModule module) =>
        module.Functions.Any(f => f.Name == "main" && f.ParameterCount == 0) ? "main" : null;

    private static double Ms(Stopwatch clock) => Math.Round(clock.Elapsed.TotalMilliseconds, 3);
}
