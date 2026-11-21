using Froglet.Text;

namespace Froglet.ProjectSystem;

internal sealed class FletProjectSettings(
    bool enforceAutoIncludes,
    IReadOnlyList<FletAutoInclude> autoIncludes,
    IReadOnlyList<FletProjectFeatureAuthorization> authorizedFeatures,
    bool authorizeRegisteredFeatures,
    IReadOnlyList<string>? packageReferences = null,
    string? projectDirectory = null,
    FletProjectManifest? manifest = null,
    FletInstalledPackageSet? installedPackages = null,
    bool holdProjectToCapabilities = false)
{
    /// <summary>
    /// Whether the project's own code is held to the capabilities its manifest declares (none without a
    /// <c>capabilities</c> line), the way it will be once installed as a package: <c>frog publish</c> checks this.
    /// A project whose manifest has a <c>capabilities</c> line is always held to it.
    /// </summary>
    public bool HoldProjectToCapabilities { get; } = holdProjectToCapabilities;

    /// <summary>The library packages installed for this project (<c>frog.lock</c> + <c>.frog/packages</c>).</summary>
    public FletInstalledPackageSet InstalledPackages { get; } = installedPackages ?? FletInstalledPackageSet.Empty;

    /// <summary>The manifest these settings come from, when one was found.</summary>
    public FletProjectManifest? Manifest { get; } = manifest;

    public bool EnforceAutoIncludes { get; } = enforceAutoIncludes;

    public IReadOnlyList<FletAutoInclude> AutoIncludes { get; } = autoIncludes;

    public IReadOnlyList<FletProjectFeatureAuthorization> AuthorizedFeatures { get; } = authorizedFeatures;

    public bool AuthorizeRegisteredFeatures { get; } = authorizeRegisteredFeatures;

    /// <summary>Project-relative JSON package paths installed by the project manifest.</summary>
    public IReadOnlyList<string> PackageReferences { get; } = packageReferences ?? Array.Empty<string>();

    /// <summary>The manifest directory used to resolve package references safely.</summary>
    public string? ProjectDirectory { get; } = projectDirectory;

    public static FletProjectSettings ForEmbeddedSource() => new(
        enforceAutoIncludes: false,
        Array.Empty<FletAutoInclude>(),
        Array.Empty<FletProjectFeatureAuthorization>(),
        authorizeRegisteredFeatures: true);

    public static FletProjectSettings WithDefaultStandardLibrary(SourceText entrySource) => new(
        enforceAutoIncludes: true,
        [new FletAutoInclude("std", entrySource, new TextSpan(0, 0))],
        Array.Empty<FletProjectFeatureAuthorization>(),
        authorizeRegisteredFeatures: false);

    public static FletProjectSettings FromManifest(
        FletProjectManifest manifest,
        FletInstalledPackageSet? installedPackages = null,
        bool holdProjectToCapabilities = false) => new(
        enforceAutoIncludes: true,
        manifest.Includes,
        manifest.AuthorizedFeatures,
        authorizeRegisteredFeatures: false,
        manifest.PackageReferences,
        Path.GetDirectoryName(Path.GetFullPath(manifest.FilePath)),
        manifest,
        installedPackages,
        holdProjectToCapabilities);
}
