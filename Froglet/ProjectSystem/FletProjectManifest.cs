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
        IReadOnlyList<string>? packageReferences = null,
        FletEdition edition = FletEdition.Gradual,
        IReadOnlyDictionary<string, object?>? directives = null,
        FletPackageMetadata? package = null,
        FletProjectPlatforms? platforms = null)
    {
        FilePath = filePath;
        AutoIncludes = autoIncludes.Select(include => include.ModuleName).ToArray();
        Includes = autoIncludes;
        AuthorizedFeatures = authorizedFeatures;
        Startup = startup;
        PackageReferences = packageReferences ?? Array.Empty<string>();
        Edition = edition;
        Directives = directives ?? new Dictionary<string, object?>(StringComparer.Ordinal);
        Package = package ?? FletPackageMetadata.Empty;
        Platforms = platforms ?? FletProjectPlatforms.None(filePath);
    }

    /// <summary>
    /// What the manifest says of platforms (FROGLET_SPEC.md §15.4): the <c>platforms</c> line, the application's
    /// <c>capability</c> lines, its <c>app</c> lines and each platform's settings.
    /// </summary>
    public FletProjectPlatforms Platforms { get; }

    /// <summary>The library-package lines of the manifest: identity, metadata, dependencies and native libraries.</summary>
    public FletPackageMetadata Package { get; }

    /// <summary>
    /// The native libraries this project's <c>extern</c> declarations may load: every library a
    /// <c>native</c> line names, whether <c>native &lt;library&gt;</c> or the per-platform
    /// <c>native &lt;library&gt; &lt;platform&gt; &lt;path&gt;</c> form.
    /// </summary>
    public IReadOnlyList<string> NativeLibraries => Package.NativeLibraryNames;

    /// <summary>The library dependencies declared with <c>dependency &lt;name&gt; &lt;range&gt;</c>, in manifest order.</summary>
    public IReadOnlyList<FletProjectDependency> Dependencies => Package.Dependencies;

    /// <summary>The project edition from <c>edition gradual|strict</c>; <see cref="FletEdition.Gradual"/> by default.</summary>
    /// <remarks>Stored only: the strict edition has no semantics yet.</remarks>
    public FletEdition Edition { get; }

    /// <summary>
    /// The typed objects returned by the host's manifest directive providers, by claimed keyword. Every
    /// registered provider has an entry, also when the manifest has no line for it.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Directives { get; }

    /// <summary>Gets the typed object a manifest directive provider returned for <paramref name="keyword"/>.</summary>
    public bool TryGetDirective<T>(string keyword, out T? value) where T : class
    {
        ArgumentNullException.ThrowIfNull(keyword);
        if (Directives.TryGetValue(keyword, out object? found) && found is T typed)
        {
            value = typed;
            return true;
        }
        value = null;
        return false;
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

    /// <summary>Discovers the nearest manifest, parsing prefixed directives with the given providers.</summary>
    public static FletProjectManifestResult Discover(
        string sourceFilePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? directiveProviders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        return FletProjectManifestLoader.Discover(sourceFilePath, directiveProviders);
    }

    /// <summary>
    /// Parses the manifest of a library package as a consumer sees it: lines a host directive
    /// provider would claim in the package's own project are skipped rather than reported.
    /// </summary>
    public static FletProjectManifestResult ParsePackageManifest(string text, string filePath = DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FletProjectManifestLoader.ParseDependencyManifest(text, filePath);
    }

    public static FletProjectManifestResult Parse(string text, string filePath = DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FletProjectManifestLoader.Parse(text, filePath);
    }

    /// <summary>Parses a manifest, handing lines whose first word a provider claims to that provider.</summary>
    public static FletProjectManifestResult Parse(
        string text,
        string filePath,
        IReadOnlyList<IFletManifestDirectiveProvider>? directiveProviders)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return FletProjectManifestLoader.Parse(text, filePath, directiveProviders);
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
