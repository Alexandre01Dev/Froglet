using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.ProjectSystem;

public sealed class FletProjectManifest
{
    public const string DefaultFileName = "froglet.fletproj";

    internal FletProjectManifest(
        string filePath,
        IReadOnlyList<FletAutoInclude> autoIncludes,
        IReadOnlyList<FletProjectFeatureAuthorization> authorizedFeatures,
        FletProjectStartup? startup,
        IReadOnlyList<string>? packageReferences = null)
    {
        FilePath = filePath;
        AutoIncludes = autoIncludes.Select(include => include.ModuleName).ToArray();
        Includes = autoIncludes;
        AuthorizedFeatures = authorizedFeatures;
        Startup = startup;
        PackageReferences = packageReferences ?? Array.Empty<string>();
    }

    /// <summary>Project-relative paths of installed JSON language-extension packages.</summary>
    public IReadOnlyList<string> PackageReferences { get; }

    public string FilePath { get; }

    public IReadOnlyList<string> AutoIncludes { get; }

    public IReadOnlyList<FletProjectFeatureAuthorization> AuthorizedFeatures { get; }

    public FletProjectStartup? Startup { get; }

    internal IReadOnlyList<FletAutoInclude> Includes { get; }

    public static FletProjectManifestResult Discover(string sourceFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        return FletProjectManifestLoader.Discover(sourceFilePath);
    }

    public static FletProjectManifestResult Parse(string text, string filePath = DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FletProjectManifestLoader.Parse(text, filePath);
    }
}

public enum FletProjectStartupKind
{
    Root,
    Function,
    Event
}

public sealed record FletProjectStartup(
    string FilePath,
    FletProjectStartupKind Kind,
    string? Target);

public sealed class FletProjectManifestResult
{
    internal FletProjectManifestResult(
        FletProjectManifest? manifest,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        Manifest = manifest;
        Diagnostics = diagnostics;
    }

    public FletProjectManifest? Manifest { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public bool IsSuccess => Diagnostics.Count == 0;
}

internal sealed record FletAutoInclude(
    string ModuleName,
    SourceText Source,
    TextSpan Span);

public sealed class FletProjectFeatureAuthorization
{
    internal FletProjectFeatureAuthorization(
        string name,
        FletFeaturePermission permissions,
        SourceText source,
        TextSpan span)
    {
        Name = name;
        Permissions = permissions;
        Source = source;
        Span = span;
    }

    public string Name { get; }

    public FletFeaturePermission Permissions { get; }

    internal SourceText Source { get; }

    internal TextSpan Span { get; }
}
