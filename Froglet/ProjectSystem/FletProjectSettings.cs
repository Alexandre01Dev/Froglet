using Froglet.Text;

namespace Froglet.ProjectSystem;

internal sealed class FletProjectSettings(
    bool enforceAutoIncludes,
    IReadOnlyList<FletAutoInclude> autoIncludes,
    IReadOnlyList<FletProjectFeatureAuthorization> authorizedFeatures,
    bool authorizeRegisteredFeatures,
    IReadOnlyList<string>? packageReferences = null,
    string? projectDirectory = null,
    FletProjectManifest? manifest = null)
{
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

    public static FletProjectSettings FromManifest(FletProjectManifest manifest) => new(
        enforceAutoIncludes: true,
        manifest.Includes,
        manifest.AuthorizedFeatures,
        authorizeRegisteredFeatures: false,
        manifest.PackageReferences,
        Path.GetDirectoryName(Path.GetFullPath(manifest.FilePath)),
        manifest);
}
