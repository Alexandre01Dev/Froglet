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

    public FletCompilationResult Compile(FletHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        FletProjectManifest? manifest = null;
        IReadOnlyList<FletProviderModuleInfo>? providerModules = null;
        FletCompilationResult result = CompileCore(host, ref manifest, ref providerModules);
        return result.WithProject(manifest, SyntaxTree.IsStrict, providerModules);
    }

    private FletCompilationResult CompileCore(
        FletHost host,
        ref FletProjectManifest? manifest,
        ref IReadOnlyList<FletProviderModuleInfo>? providerModules)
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

            projectSettings = manifestResult.Manifest is null
                ? FletProjectSettings.WithDefaultStandardLibrary(SyntaxTree.Text)
                : FletProjectSettings.FromManifest(manifestResult.Manifest);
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

        FletExtensionPipeline? pipeline = null;
        SyntaxTree entryTree = SyntaxTree;
        if (packageSet.Features.Count > 0)
        {
            pipeline = new FletExtensionPipeline(packageSet, projectSettings, host.LoweringHandlers);
            DiagnosticBag loweringDiagnostics = new();
            entryTree = pipeline.ReparseAndLowerEntry(SyntaxTree, loweringDiagnostics);
            if (entryTree.Diagnostics.Count > 0)
                return new FletCompilationResult(null, entryTree.Diagnostics);
            if (loweringDiagnostics.Count > 0)
                return new FletCompilationResult(null, loweringDiagnostics.ToArray());
        }
        else if (SyntaxTree.Diagnostics.Count > 0)
        {
            return new FletCompilationResult(null, SyntaxTree.Diagnostics);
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
            return new FletCompilationResult(
                null,
                graphResult.Diagnostics,
                graphResult.Graph?.Features,
                pipeline?.Metadata);
        }

        BytecodeCompiler compiler = new(graphResult.Graph!, host);
        FletCompilationResult result = compiler.Compile();
        return pipeline is null || pipeline.Metadata.Count == 0
            ? result
            : new FletCompilationResult(result.Module, result.Diagnostics, result.Features, pipeline.Metadata);
    }

    private static bool IsPhysicalSourceFile(string filePath)
    {
        if (filePath.Length >= 2 && filePath[0] == '<' && filePath[^1] == '>')
            return false;

        return File.Exists(Path.GetFullPath(filePath));
    }
}
