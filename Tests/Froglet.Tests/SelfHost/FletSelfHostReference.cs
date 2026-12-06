using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Platforms;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The compilation the port reproduces, in C# (see <see cref="FletSelfHostBytecodeTests"/>). Apart from the tests, with
/// no test framework, so that Tools/FrogletBenchmarks can time the same work (its selfhost-phases command links this
/// file).
/// </summary>
internal static class FletSelfHostReference
{
    /// <summary>The module <paramref name="text"/> compiles to (null when it fails), and the diagnostics.</summary>
    public static (BytecodeModule? Module, IReadOnlyList<Diagnostic> Diagnostics) Compile(SourceText text, FletHost host)
    {
        string path = text.FilePath;
        SyntaxTree parsed = SyntaxTree.Parse(text);
        FletProjectSettings settings = FletProjectSettings.WithDefaultStandardLibrary(text);
        DiagnosticBag packageDiagnostics = new();
        FletPackageSet packageSet = FletPackageResolver.Resolve(
            [.. host.Packages], packageDiagnostics, text, new TextSpan(0, 0));
        if (packageDiagnostics.Count > 0)
            return (null, packageDiagnostics.ToArray());
        if (parsed.Diagnostics.Count > 0 && packageSet.Features.Count == 0)
            return (null, parsed.Diagnostics);

        FletPlatformSet targeted = FletProjectPlatforms.None(path).TargetedFor(host.Platform);
        FletPlatformSelection selection = new(targeted, host.Platform, explicitTargets: false);
        FletPlatformPassResults passes = new(targeted);
        selection.BeginPass(host.Platform);
        FletExtensionPipeline pipeline = new(packageSet, settings, host.LoweringHandlers);
        DiagnosticBag loweringDiagnostics = new();
        SourceText selectedEntry = selection.Select(text, pipeline.ParseWithSyntaxes);
        SyntaxTree entryTree = ReferenceEquals(selectedEntry, text)
            ? pipeline.ReparseAndLowerEntry(parsed, loweringDiagnostics)
            : pipeline.ParseAndLower(selectedEntry, loweringDiagnostics);
        if (entryTree.Diagnostics.Count > 0)
            return (null, entryTree.Diagnostics);
        if (loweringDiagnostics.Count > 0)
            return (null, loweringDiagnostics.ToArray());
        if (FletSourceSynthesis.Generate(entryTree, host.BuildTarget) is { } decoders)
        {
            entryTree = pipeline.ParseAndLower(entryTree.Text.Append("\n" + decoders), loweringDiagnostics);
            if (loweringDiagnostics.Count > 0)
                return (null, loweringDiagnostics.ToArray());
        }
        if (entryTree.Diagnostics.Count > 0)
            return (null, entryTree.Diagnostics);

        SourceModuleGraphResult graph = SourceModuleGraphBuilder.Build(entryTree, host, settings, pipeline, selection);
        if (!graph.IsSuccess)
            return (null, [.. graph.Diagnostics, .. pipeline.AllowDiagnostics]);
        BytecodeCompiler compiler = new(graph.Graph!, host, FletEdition.Gradual)
        {
            TypeProbes = passes.ArmProbes(selection),
            SelectedPlatform = selection.Platform
        };
        FletCompilationResult result = compiler.Compile();
        return (result.Module, [.. result.Diagnostics, .. pipeline.AllowDiagnostics]);
    }
}
