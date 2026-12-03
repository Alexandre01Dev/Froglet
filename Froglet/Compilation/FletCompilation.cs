using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

public sealed class FletCompilation
{
    private FletCompilation(SyntaxTree syntaxTree)
    {
        SyntaxTree = syntaxTree;
    }

    public SyntaxTree SyntaxTree { get; }

    public static FletCompilation Create(string text, string filePath = "<memory>") =>
        new(SyntaxTree.Parse(text, filePath));

    public static FletCompilation Create(SourceText text) =>
        new(SyntaxTree.Parse(text));

    public FletCompilationResult Compile(FletHost host) => Compile(host, asPackage: false);

    /// <summary>
    /// Compiles a library project the way the projects that install it will: its own code held to the
    /// capabilities its manifest declares — none without a <c>capabilities</c> line (FLET1736). <c>frog publish</c>
    /// runs this, so a package that reaches more than it declares is never published.
    /// </summary>
    public FletCompilationResult CompileAsPackage(FletHost host) => Compile(host, asPackage: true);

    private FletCompilationResult Compile(FletHost host, bool asPackage)
    {
        ArgumentNullException.ThrowIfNull(host);

        FletProjectManifest? manifest = null;
        IReadOnlyList<FletProviderModuleInfo>? providerModules = null;
        IReadOnlyList<Diagnostic> manifestWarnings = Array.Empty<Diagnostic>();
        FletCompilationResult result = CompileCore(host, asPackage, ref manifest, ref providerModules, ref manifestWarnings);
        if (manifestWarnings.Count > 0)
            result = result.WithLeadingDiagnostics(manifestWarnings);
        return result.WithProject(manifest, SyntaxTree.IsStrict, providerModules);
    }

    private FletCompilationResult CompileCore(
        FletHost host,
        bool asPackage,
        ref FletProjectManifest? manifest,
        ref IReadOnlyList<FletProviderModuleInfo>? providerModules,
        ref IReadOnlyList<Diagnostic> manifestWarnings)
    {
        FletProjectSettings projectSettings;
        string entryPath = SyntaxTree.Text.FilePath;
        if (IsPhysicalSourceFile(entryPath))
        {
            FletProjectManifestResult manifestResult = FletProjectManifest.Discover(
                entryPath,
                host.ManifestDirectiveProviders);
            if (!manifestResult.IsSuccess)
                return new FletCompilationResult(null, manifestResult.Diagnostics);
            manifest = manifestResult.Manifest;
            // Warnings (an ignored blackbox line) do not stop the build; they come first in its diagnostics.
            manifestWarnings = manifestResult.Diagnostics;

            FletInstalledPackageSet? installed = null;
            if (manifest is not null)
            {
                // Library packages come from frog.lock and .frog/packages; a missing or stale
                // install is reported here, before any module is read.
                DiagnosticBag installDiagnostics = new();
                installed = FletInstalledPackageSet.Load(manifest, installDiagnostics);
                if (installed is null)
                    return new FletCompilationResult(null, installDiagnostics.ToArray());
            }

            projectSettings = manifest is null
                ? FletProjectSettings.WithDefaultStandardLibrary(SyntaxTree.Text)
                : FletProjectSettings.FromManifest(manifest, installed, holdProjectToCapabilities: asPackage);
        }
        else
        {
            projectSettings = FletProjectSettings.ForEmbeddedSource();
        }

        // Resolve installed JSON language-extension packages before any parsing decision: the
        // entry's `use` directives select which installed syntaxes are active while parsing.
        DiagnosticBag packageDiagnostics = new();
        TextSpan packageSpan = new(0, 0);
        List<FletPackage> installedPackages = [.. host.Packages];
        if (projectSettings.PackageReferences.Count > 0 && projectSettings.ProjectDirectory is not null)
        {
            installedPackages.AddRange(FletPackageResolver.LoadProjectPackages(
                projectSettings.PackageReferences,
                projectSettings.ProjectDirectory,
                packageDiagnostics,
                SyntaxTree.Text,
                packageSpan));
        }
        FletPackageSet packageSet = FletPackageResolver.Resolve(
            installedPackages,
            packageDiagnostics,
            SyntaxTree.Text,
            packageSpan);
        if (packageDiagnostics.Count > 0)
            return new FletCompilationResult(null, packageDiagnostics.ToArray());

        if (SyntaxTree.Diagnostics.Count > 0 && packageSet.Features.Count == 0)
            return new FletCompilationResult(null, SyntaxTree.Diagnostics);

        FletExtensionPipeline pipeline = new(packageSet, projectSettings, host.LoweringHandlers);
        DiagnosticBag loweringDiagnostics = new();
        SyntaxTree entryTree = pipeline.ReparseAndLowerEntry(SyntaxTree, loweringDiagnostics);
        if (entryTree.Diagnostics.Count > 0)
            return new FletCompilationResult(null, entryTree.Diagnostics);
        if (loweringDiagnostics.Count > 0)
            return new FletCompilationResult(null, loweringDiagnostics.ToArray());

        // json.decode<T>: the entry again, with the decoders it asks for appended (FletJsonDecodeSynthesis).
        if (FletSourceSynthesis.Generate(entryTree, host.BuildTarget) is { } decoders)
        {
            entryTree = pipeline.ParseAndLower(
                SourceText.From(entryTree.Text + "\n" + decoders, entryTree.Text.FilePath), loweringDiagnostics);
            if (loweringDiagnostics.Count > 0)
                return new FletCompilationResult(null, loweringDiagnostics.ToArray());
        }

        if (entryTree.Diagnostics.Count > 0)
            return new FletCompilationResult(null, entryTree.Diagnostics);

        SourceModuleGraphResult graphResult = SourceModuleGraphBuilder.Build(
            entryTree,
            host,
            projectSettings,
            pipeline);
        providerModules = graphResult.Graph?.ProviderModules ?? graphResult.ProviderModules;
        if (!graphResult.IsSuccess)
        {
            FletCompilationResult failed = new(
                null,
                [.. graphResult.Diagnostics, .. pipeline.AllowDiagnostics],
                graphResult.Graph?.Features,
                pipeline.Metadata);
            FletAnalyzerRunResult availableAnalysis = FletAnalyzerRunner.Run(
                host.Analyzers,
                [entryTree],
                pipeline.Suppressions
                    .Where(suppression => string.Equals(
                        suppression.FilePath, entryTree.Text.FilePath, StringComparison.Ordinal))
                    .ToArray(),
                tree => pipeline.CreateAnalyzerSnapshot(tree.Text),
                isLinkedSyntax: false);
            return failed.WithAnalyzerDiagnostics(availableAnalysis);
        }

        BytecodeCompiler compiler = new(graphResult.Graph!, host, manifest?.Edition ?? FletEdition.Gradual);
        FletCompilationResult compiled = compiler.Compile();
        FletCompilationResult result = new(
            compiled.Module,
            [.. compiled.Diagnostics, .. pipeline.AllowDiagnostics],
            compiled.Features,
            pipeline.Metadata);
        FletAnalyzerRunResult analysis = FletAnalyzerRunner.Run(
            host.Analyzers,
            graphResult.Graph!.Modules.Select(module => module.SyntaxTree).ToArray(),
            pipeline.Suppressions,
            tree => pipeline.CreateAnalyzerSnapshot(tree.Text),
            isLinkedSyntax: true);
        return result.WithAnalyzerDiagnostics(analysis);
    }

    private static bool IsPhysicalSourceFile(string filePath)
    {
        if (filePath.Length >= 2 && filePath[0] == '<' && filePath[^1] == '>')
            return false;

        return File.Exists(Path.GetFullPath(filePath));
    }
}
