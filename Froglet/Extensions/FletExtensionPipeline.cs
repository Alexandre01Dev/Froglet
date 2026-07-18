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

    public FletPackageSet Packages { get; } = packages;

    public IReadOnlyList<FletExtensionMetadataRecord> Metadata => _metadata;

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
        return LowerTree(tree, activeSet, loweringDiagnostics);
    }

    /// <summary>
    /// Re-parses and lowers an already parsed entry tree when installed extensions exist.
    /// Without installed extensions the original tree is returned unchanged.
    /// </summary>
    public SyntaxTree ReparseAndLowerEntry(SyntaxTree entryTree, DiagnosticBag loweringDiagnostics)
    {
        if (!HasInstalledExtensions)
            return entryTree;
        return ParseAndLower(entryTree.Text, loweringDiagnostics);
    }

    private FletActiveSyntaxSet CreateModuleSyntaxSet(SourceText source, DiagnosticBag diagnostics)
    {
        if (!HasInstalledExtensions)
            return FletActiveSyntaxSet.Empty;

        IReadOnlyList<string> useNames = FletUseScanner.ScanUseDirectives(source);
        List<FletResolvedFeature> active = [];
        foreach (string useName in useNames.Distinct(StringComparer.Ordinal))
        {
            if (!Packages.TryGetFeature(useName, out FletResolvedFeature? feature))
                continue;
            if (!TryGetGrantedPermissions(useName, feature!.Manifest, out _))
                continue;
            active.Add(feature);
        }

        return FletActiveSyntaxSet.Create(active, Packages, diagnostics, source, new TextSpan(0, 0));
    }

    private SyntaxTree LowerTree(
        SyntaxTree tree,
        FletActiveSyntaxSet activeSet,
        DiagnosticBag loweringDiagnostics)
    {
        Dictionary<string, FletFeaturePermission> granted = new(StringComparer.Ordinal);
        foreach (FletActiveSyntax syntax in activeSet.Syntaxes)
            AddGrantedPermissions(granted, syntax.FeatureName);
        foreach (FletActiveAnnotation annotation in activeSet.Annotations)
            AddGrantedPermissions(granted, annotation.FeatureName);

        SyntaxTree lowered = FletExtensionLowerer.Lower(
            tree,
            activeSet,
            granted,
            handlers,
            loweringDiagnostics,
            out IReadOnlyList<FletExtensionMetadataRecord> metadata);
        _metadata.AddRange(metadata);
        return lowered;
    }

    private void AddGrantedPermissions(Dictionary<string, FletFeaturePermission> granted, string featureName)
    {
        if (granted.ContainsKey(featureName))
            return;
        if (Packages.TryGetFeature(featureName, out FletResolvedFeature? feature) &&
            TryGetGrantedPermissions(featureName, feature!.Manifest, out FletFeaturePermission permissions))
        {
            granted[featureName] = permissions;
        }
    }

    private bool TryGetGrantedPermissions(
        string featureName,
        FletFeatureManifest manifest,
        out FletFeaturePermission granted)
    {
        if (projectSettings.AuthorizeRegisteredFeatures)
        {
            granted = manifest.Permissions;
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
