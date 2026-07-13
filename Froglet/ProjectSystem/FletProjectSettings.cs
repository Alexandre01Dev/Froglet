using Froglet.Text;

namespace Froglet.ProjectSystem;

internal sealed class FletProjectSettings(
    bool enforceAutoIncludes,
    IReadOnlyList<FletAutoInclude> autoIncludes)
{
    public bool EnforceAutoIncludes { get; } = enforceAutoIncludes;

    public IReadOnlyList<FletAutoInclude> AutoIncludes { get; } = autoIncludes;

    public static FletProjectSettings ForEmbeddedSource() => new(
        enforceAutoIncludes: false,
        Array.Empty<FletAutoInclude>());

    public static FletProjectSettings WithDefaultStandardLibrary(SourceText entrySource) => new(
        enforceAutoIncludes: true,
        [new FletAutoInclude("std", entrySource, new TextSpan(0, 0))]);

    public static FletProjectSettings FromManifest(FletProjectManifest manifest) => new(
        enforceAutoIncludes: true,
        manifest.Includes);
}
