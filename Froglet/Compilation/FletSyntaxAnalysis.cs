using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Parsing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>The outcome of parsing one source file for tooling.</summary>
public sealed class FletParseResult
{
    internal FletParseResult(
        SyntaxTree syntaxTree,
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyList<Diagnostic> projectDiagnostics,
        FletActiveSyntaxSet activeSyntax,
        FletSyntaxSettings settings,
        FletModulePolicy modules,
        FletProjectManifest? manifest,
        IReadOnlyList<FletAppliedSuppression> appliedSuppressions)
    {
        SyntaxTree = syntaxTree;
        Diagnostics = diagnostics;
        ProjectDiagnostics = projectDiagnostics;
        ActiveSyntax = activeSyntax;
        Settings = settings;
        _modules = modules;
        Manifest = manifest;
        AppliedSuppressions = appliedSuppressions;
    }

    /// <summary>The tree, always present even when the source is riddled with errors.</summary>
    public SyntaxTree SyntaxTree { get; }

    /// <summary>Parse, project, allow-directive, and host-analyzer diagnostics.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// Diagnostics about the <i>project</i> rather than about this file's syntax.
    /// </summary>
    /// <remarks>
    /// Kept apart because they mean something different to a tool. A syntax error means the
    /// tree cannot be trusted; a project error means the file is fine and its surroundings are
    /// not. Conflating them makes a single bad manifest silence every other diagnostic in
    /// every file of the project.
    /// </remarks>
    public IReadOnlyList<Diagnostic> ProjectDiagnostics { get; }

    /// <summary>The syntax extensions that were active for this parse.</summary>
    public FletActiveSyntaxSet ActiveSyntax { get; }

    /// <summary>Project syntax choices and restrictions in this buffer's header.</summary>
    public FletSyntaxSettings Settings { get; }

    private readonly FletModulePolicy _modules;

    public IEnumerable<string> DisabledAt(int offset) =>
        Settings.Denied.Select(d => d.Name).Concat(_modules.DisabledAt(SyntaxTree.Text.FilePath, offset));

    /// <summary>The project manifest that governed the parse, when one was found.</summary>
    public FletProjectManifest? Manifest { get; }

    /// <summary>Valid allow directives that actually suppressed analyzer findings.</summary>
    public IReadOnlyList<FletAppliedSuppression> AppliedSuppressions { get; }
}

/// <summary>
/// Parsing for tools rather than for code generation.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FletCompilation"/> answers "does this program compile"; it stops at the first
/// failing phase and hands back a lowered tree. An editor needs the opposite: a tree for
/// source that does <b>not</b> compile, shaped the way the user actually wrote it.
/// </para>
/// <para>
/// Two differences from the compilation path matter, and both are deliberate:
/// </para>
/// <list type="bullet">
/// <item><b>No lowering.</b> Lowering rewrites extension syntax into core syntax. That is
/// right for producing bytecode and wrong for an editor, where hovering an extension
/// construct should describe what was written, not what it became.</item>
/// <item><b>Nothing is fatal.</b> A broken manifest or an unresolvable package yields
/// diagnostics and a parse with whatever syntax could be established, rather than no tree at
/// all.</item>
/// </list>
/// <para>
/// What it keeps is the part that must not be reimplemented: the project manifest is
/// discovered and the <see cref="FletActiveSyntaxSet"/> is built from the project's real
/// packages, so a file in a project that enables a syntax extension is parsed with that
/// extension.
/// </para>
/// </remarks>
public static class FletSyntaxAnalysis
{
    /// <summary>Parses a buffer the way an editor needs it parsed.</summary>
    /// <param name="text">The buffer contents — the editor's text, not the file's.</param>
    /// <param name="filePath">Where the buffer lives, used to find the project manifest.</param>
    /// <param name="host">The host whose packages are available, or <see langword="null"/>.</param>
    public static FletParseResult Parse(string text, string filePath, FletHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        SourceText source = SourceText.From(text, filePath);
        DiagnosticBag projectDiagnostics = new();

        FletProjectManifest? manifest = TryDiscoverManifest(filePath, projectDiagnostics, source, host);
        FletModulePolicy modules = new(manifest);
        SourceText prepared = modules.Prepare(source, projectDiagnostics, forEditor: true);
        FletActiveSyntaxSet activeSyntax = TryBuildActiveSyntax(prepared, manifest, modules.Settings(source), host, projectDiagnostics);

        SyntaxTree ParseBuffer() => modules.Maps.TryGetValue(filePath, out var map)
            ? Parser.ParseProjectBuffer(prepared, map, activeSyntax)
            : SyntaxTree.Parse(source, activeSyntax);
        SyntaxTree tree = ParseBuffer();
        FletAllowProcessingResult allows = FletAllowAnnotationProcessor.Collect(tree);
        FletAnalyzerRunResult analysis = FletAnalyzerRunner.Run(
            host?.Analyzers ?? Array.Empty<IFletAnalyzer>(),
            [tree],
            allows.Suppressions,
            _ => ParseBuffer(),
            isLinkedSyntax: false);

        Diagnostic[] project = projectDiagnostics.ToArray();
        List<Diagnostic> diagnostics =
            [.. tree.Diagnostics, .. project, .. allows.Diagnostics, .. analysis.Diagnostics];
        return new FletParseResult(
            tree, diagnostics, project, activeSyntax, modules.Settings(source), modules, manifest, analysis.AppliedSuppressions);
    }

    private static FletProjectManifest? TryDiscoverManifest(
        string filePath,
        DiagnosticBag diagnostics,
        SourceText source,
        FletHost? host)
    {
        try
        {
            string full = Path.GetFullPath(filePath);
            // An editor can open a new project file before its first save.
            if (!File.Exists(full) && (!Path.IsPathFullyQualified(filePath) || !Directory.Exists(Path.GetDirectoryName(full))))
                return null;

            FletProjectManifestResult result = FletProjectManifest.Discover(full, host?.ManifestDirectiveProviders);
            diagnostics.AddRange(result.Diagnostics);
            return result.Manifest;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            // An unreadable project is a reason to parse with default syntax, not a reason to
            // give the editor nothing.
            diagnostics.Report("FLET1901", $"Could not read the project: {exception.Message}",
                source, new TextSpan(0, 0));
            return null;
        }
    }

    private static FletActiveSyntaxSet TryBuildActiveSyntax(
        SourceText source,
        FletProjectManifest? manifest,
        FletSyntaxSettings syntax,
        FletHost? host,
        DiagnosticBag diagnostics)
    {
        if (manifest is null && host is null)
            return FletActiveSyntaxSet.Empty;

        try
        {
            FletProjectSettings settings = manifest is null
                ? FletProjectSettings.WithDefaultStandardLibrary(source)
                : FletProjectSettings.FromManifest(manifest);

            List<FletPackage> packages = host is null
                ? [.. ProjectSystem.Bundled.FletBundledCatalog.Shipped.LanguagePackages]
                : [.. host.Packages, .. host.BundledLanguagePackages];
            // The language packages of the project's dependencies (lily.app's `app`), as the compilation reads them.
            if (manifest is not null && FletInstalledPackageSet.Load(manifest, new DiagnosticBag()) is { } installed)
            {
                packages.AddRange(FletPackageResolver.LoadInstalledLanguagePackages(
                    installed, diagnostics, source, new TextSpan(0, 0)));
            }
            if (settings.PackageReferences.Count > 0 && settings.ProjectDirectory is not null)
            {
                packages.AddRange(FletPackageResolver.LoadProjectPackages(
                    settings.PackageReferences, settings.ProjectDirectory, diagnostics, source, new TextSpan(0, 0)));
            }

            FletPackageSet packageSet = FletPackageResolver.Resolve(
                packages, diagnostics, source, new TextSpan(0, 0));

            if (packageSet.Features.Count == 0)
                return FletActiveSyntaxSet.Empty;

            // The features this file has on, as the compilation pipeline decides it (FletSyntaxPolicy); a `use` is taken
            // at its word here, its authorization being the compilation's to check.
            FletSyntaxActivation activation = FletSyntaxPolicy.Decide(
                packageSet,
                syntax,
                FletUseScanner.ScanDirectives(source),
                _ => true,
                diagnostics,
                source);
            return FletActiveSyntaxSet.Create(
                activation.Active, packageSet, diagnostics, source, new TextSpan(0, 0), activation.Denied);
        }
        catch (Exception exception)
        {
            // Same principle: a bad extension set degrades to core syntax rather than to a
            // blank editor.
            diagnostics.Report("FLET1902", $"Could not establish the active syntax: {exception.Message}",
                source, new TextSpan(0, 0));
            return FletActiveSyntaxSet.Empty;
        }
    }
}
