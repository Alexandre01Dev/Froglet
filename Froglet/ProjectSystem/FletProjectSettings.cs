using Froglet.Text;

namespace Froglet.ProjectSystem;

internal sealed class FletProjectSettings(
    bool enforceAutoIncludes,
    IReadOnlyList<FletAutoInclude> autoIncludes,
    IReadOnlyList<FletProjectFeatureAuthorization> authorizedFeatures,
    bool authorizeRegisteredFeatures)
{
    public bool EnforceAutoIncludes { get; } = enforceAutoIncludes;

    public IReadOnlyList<FletAutoInclude> AutoIncludes { get; } = autoIncludes;

    public IReadOnlyList<FletProjectFeatureAuthorization> AuthorizedFeatures { get; } = authorizedFeatures;

    public bool AuthorizeRegisteredFeatures { get; } = authorizeRegisteredFeatures;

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
        authorizeRegisteredFeatures: false);
}
