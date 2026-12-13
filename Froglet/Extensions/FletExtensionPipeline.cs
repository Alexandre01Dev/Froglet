using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>
/// Per-compilation context shared by the entry file and every imported module: the resolved
/// package set, the project authorization, and the registered lowering handlers. It computes the
/// per-module activation (from that module's own `use` directives), builds the module's active
/// syntax registry, re-parses with extension hooks when needed, and runs the lowering pass.
/// Activation here mirrors the ordinary feature-resolution rules; the authoritative FLET16xx
/// diagnostics still come from the standard module-graph validation.
/// </summary>
internal sealed class FletExtensionPipeline(
    FletPackageSet packages,
    FletProjectSettings projectSettings,
    IReadOnlyDictionary<string, IFletLoweringHandler> handlers)
{
    private readonly List<FletExtensionMetadataRecord> _metadata = [];
    private readonly List<FletAppliedSuppression> _suppressions = [];
    private readonly List<Diagnostic> _allowDiagnostics = [];
    private FletFrogletLowering? _froglet;

    /// <summary>The <c>froglet</c> lowering of these packages, made when a construct first needs it.</summary>
    private FletFrogletLowering Froglet => _froglet ??= FletFrogletLowering.For(Packages);

    public FletModulePolicy Modules { get; } = new(projectSettings.Manifest);

    public FletPackageSet Packages { get; } = packages;

    public IReadOnlyList<FletExtensionMetadataRecord> Metadata => _metadata;

    public IReadOnlyList<FletAppliedSuppression> Suppressions => _suppressions;

    public IReadOnlyList<Diagnostic> AllowDiagnostics => _allowDiagnostics;

    public bool HasInstalledExtensions => Packages.Features.Count > 0;

    /// <summary>
    /// Parses one module with its activated extension syntaxes and lowers every extension node.
    /// Returns the lowered tree; parse and lowering diagnostics flow into the returned tree and
    /// the supplied bag respectively.
    /// </summary>
    public SyntaxTree ParseAndLower(SourceText source, DiagnosticBag loweringDiagnostics)
    {
        FletActiveSyntaxSet activeSet = CreateModuleSyntaxSet(source, loweringDiagnostics);
        SyntaxTree tree = SyntaxTree.Parse(source, activeSet);
        Modules.CheckBlocks(tree, loweringDiagnostics);
        if (!HasInstalledExtensions)
            ReportStraySyntaxImports(tree, loweringDiagnostics);
        FletAllowProcessingResult allows = FletAllowAnnotationProcessor.Collect(tree);
        _suppressions.AddRange(allows.Suppressions);
        _allowDiagnostics.AddRange(allows.Diagnostics);
        return !HasInstalledExtensions && !FletExtensionLowerer.ContainsExtensionNodes(tree)
            ? tree
            : LowerTree(tree, activeSet, loweringDiagnostics);
    }

    /// <summary>
    /// Re-parses and lowers an already parsed entry tree when installed extensions exist.
    /// Without installed extensions the original tree is returned unchanged.
    /// </summary>
    public SyntaxTree ReparseAndLowerEntry(SyntaxTree entryTree, DiagnosticBag loweringDiagnostics)
    {
        if (!HasInstalledExtensions && !FletExtensionLowerer.ContainsExtensionNodes(entryTree))
        {
            ReportStraySyntaxImports(entryTree, loweringDiagnostics);
            return entryTree;
        }
        return ParseAndLower(entryTree.Text, loweringDiagnostics);
    }

    /// <summary>
    /// Without any installed syntax the directives are never scanned, so a <c>with syntax</c> is checked on the parsed
    /// tree: it has nothing to turn on (FLET1761).
    /// </summary>
    private static void ReportStraySyntaxImports(SyntaxTree tree, DiagnosticBag diagnostics)
    {
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            (string? name, TextSpan span) = statement switch
            {
                ImportDeclarationSyntax { SyntaxKeyword: not null } import => (import.QualifiedName, import.Span),
                IncludeDeclarationSyntax { SyntaxKeyword: not null } include => (include.ModuleQualifiedName, include.Span),
                _ => ((string?)null, default(TextSpan))
            };
            if (name is null)
                continue;
            diagnostics.Report(
                FletSyntaxPolicy.NoSyntaxLibraryCode,
                $"'{name}' belongs to no installed library that brings syntax, so 'with syntax' has nothing to turn on. " +
                "Remove it, or install the library whose syntax you want.",
                tree.Text,
                span);
        }
    }

    /// <summary>
    /// Parses one module with its activated extension syntaxes, without lowering: what platform selection reads to find
    /// a file's <c>@platform</c> declarations and <c>when platform</c> constructs (FROGLET_SPEC.md §15.4.3).
    /// </summary>
    internal SyntaxTree ParseWithSyntaxes(SourceText source) =>
        SyntaxTree.Parse(source, CreateModuleSyntaxSet(source, new DiagnosticBag()));

    /// <summary>Builds a detached extension-lowered syntax snapshot for one analyzer callback.</summary>
    public SyntaxTree CreateAnalyzerSnapshot(SourceText source)
    {
        DiagnosticBag diagnostics = new();
        FletActiveSyntaxSet activeSet = CreateModuleSyntaxSet(source, diagnostics);
        SyntaxTree tree = SyntaxTree.Parse(source, activeSet);
        if (!HasInstalledExtensions && !FletExtensionLowerer.ContainsExtensionNodes(tree))
            return tree;

        Dictionary<string, FletFeaturePermission> granted = BuildGrantedPermissions(activeSet);
        return FletExtensionLowerer.Lower(tree, activeSet, granted, handlers, diagnostics, out _, Froglet);
    }

    private FletActiveSyntaxSet CreateModuleSyntaxSet(SourceText source, DiagnosticBag diagnostics)
    {
        if (!HasInstalledExtensions)
            return FletActiveSyntaxSet.Empty;

        FletSyntaxActivation activation = FletSyntaxPolicy.Decide(
            Packages,
            Modules.Settings(source),
            FletUseScanner.ScanDirectives(source),
            feature => TryGetGrantedPermissions(feature.Feature.Name, feature.Manifest, out _),
            diagnostics,
            source);
        return FletActiveSyntaxSet.Create(
            activation.Active, Packages, diagnostics, source, new TextSpan(0, 0), activation.Denied);
    }

    private SyntaxTree LowerTree(
        SyntaxTree tree,
        FletActiveSyntaxSet activeSet,
        DiagnosticBag loweringDiagnostics)
    {
        Dictionary<string, FletFeaturePermission> granted = BuildGrantedPermissions(activeSet);
        SyntaxTree lowered = FletExtensionLowerer.Lower(
            tree,
            activeSet,
            granted,
            handlers,
            loweringDiagnostics,
            out IReadOnlyList<FletExtensionMetadataRecord> metadata,
            Froglet);
        _metadata.AddRange(metadata);
        return lowered;
    }

    private Dictionary<string, FletFeaturePermission> BuildGrantedPermissions(FletActiveSyntaxSet activeSet)
    {
        Dictionary<string, FletFeaturePermission> granted = new(StringComparer.Ordinal);
        foreach (FletActiveSyntax syntax in activeSet.Syntaxes)
            AddGrantedPermissions(granted, syntax.FeatureName);
        foreach (FletActiveAnnotation annotation in activeSet.Annotations)
            AddGrantedPermissions(granted, annotation.FeatureName);
        return granted;
    }

    private void AddGrantedPermissions(Dictionary<string, FletFeaturePermission> granted, string featureName)
    {
        if (granted.ContainsKey(featureName))
            return;
        if (!Packages.TryGetFeature(featureName, out FletResolvedFeature? feature))
            return;
        // An active feature came through `use` (held to the project's grant) or through the syntax policy, which adds
        // `declarative`, or everything a bundled package declares (FletSyntaxPolicy.Grant).
        FletFeaturePermission authorized = TryGetGrantedPermissions(featureName, feature!.Manifest, out FletFeaturePermission permissions)
            ? permissions
            : FletFeaturePermission.None;
        granted[featureName] = FletPackage.BringsSyntax(feature.Feature)
            ? FletSyntaxPolicy.Grant(feature, authorized)
            : authorized;
    }

    private bool TryGetGrantedPermissions(
        string featureName,
        FletFeatureManifest manifest,
        out FletFeaturePermission granted)
    {
        if (projectSettings.AuthorizeRegisteredFeatures)
        {
            // Running a package's code while compiling is never granted wholesale: only a project's own line does.
            granted = manifest.Permissions & ~FletFeaturePermission.LoweringCode;
            return true;
        }

        FletProjectFeatureAuthorization? authorization = projectSettings.AuthorizedFeatures
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Name, featureName, StringComparison.Ordinal));
        if (authorization is null)
        {
            granted = FletFeaturePermission.None;
            return false;
        }
        // Activation only requires an authorization entry; missing permission flags surface as
        // FLET1603 from feature resolution and FLET1715 when a handler needs them.
        granted = authorization.Permissions;
        return true;
    }
}
