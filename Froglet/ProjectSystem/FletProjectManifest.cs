using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.ProjectSystem;

public sealed class FletProjectManifest
{
    /// <summary>
    /// The manifest's file name (Docs/MANIFEST.md §2). It is written here and nowhere else: readers, writers, messages
    /// and editors take it from this constant (the editors' registry from Editors/Languages/froglet-project).
    /// </summary>
    public const string DefaultFileName = "project.pad";

    /// <summary>
    /// The manifest's name before <see cref="DefaultFileName"/>: still found when a folder has no
    /// <see cref="DefaultFileName"/>, with warning FLET1523, until the line format's end of support.
    /// </summary>
    public const string LegacyFileName = "froglet.fletproj";

    /// <summary>The extension of <see cref="DefaultFileName"/>, never a module's (<c>.flet</c>).</summary>
    public static string FileExtension => Path.GetExtension(DefaultFileName);

    /// <summary>
    /// The manifest of <paramref name="directory"/>: <see cref="DefaultFileName"/> when it exists, else
    /// <see cref="LegacyFileName"/> when it exists, else null.
    /// </summary>
    public static string? FindIn(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        string current = Path.Combine(directory, DefaultFileName);
        if (File.Exists(current))
            return current;
        string legacy = Path.Combine(directory, LegacyFileName);
        return File.Exists(legacy) ? legacy : null;
    }

    /// <summary>The manifest <paramref name="directory"/> has, or where a new one goes (<see cref="DefaultFileName"/>).</summary>
    public static string PathIn(string directory) => FindIn(directory) ?? Path.Combine(directory, DefaultFileName);

    /// <summary>Whether <paramref name="directory"/> holds a manifest under either name.</summary>
    public static bool ExistsIn(string directory) => FindIn(directory) is not null;

    /// <summary>Whether <paramref name="path"/>'s file name is a manifest's, current or legacy.</summary>
    public static bool IsManifestFileName(string path) =>
        string.Equals(Path.GetFileName(path), DefaultFileName, StringComparison.OrdinalIgnoreCase) ||
        IsLegacyFileName(path);

    /// <summary>Whether <paramref name="path"/>'s file name is <see cref="LegacyFileName"/>.</summary>
    public static bool IsLegacyFileName(string path) =>
        string.Equals(Path.GetFileName(path), LegacyFileName, StringComparison.OrdinalIgnoreCase);

    internal FletProjectManifest(
        string filePath,
        IReadOnlyList<FletAutoInclude> autoIncludes,
        IReadOnlyList<FletProjectFeatureAuthorization> authorizedFeatures,
        FletProjectStartup? startup,
        IReadOnlyList<string>? packageReferences = null,
        FletEdition edition = FletEdition.Gradual,
        IReadOnlyDictionary<string, object?>? directives = null,
        FletPackageMetadata? package = null,
        FletBlackboxSetting? blackbox = null,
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
        Blackbox = blackbox ?? FletBlackboxSetting.Default;
        Platforms = platforms ?? FletProjectPlatforms.None(filePath);
    }

    /// <summary>
    /// The engine's black box from <c>blackbox on|off [hitch &lt;ms&gt;]</c>: on, at the engine's own slow-frame
    /// threshold, without a line. The last valid line counts; an invalid one changes nothing (warning FLET1521).
    /// </summary>
    public FletBlackboxSetting Blackbox { get; }

    /// <summary>
    /// The project's <c>forbid</c> lines: capabilities, host modules and packages that neither its code nor any
    /// dependency may use (see <see cref="FletProjectForbids"/>). <see cref="FletProjectForbids.None"/> without a line.
    /// </summary>
    public FletProjectForbids Forbids { get; internal init; } = FletProjectForbids.None;

    /// <summary>
    /// The project's <c>syntax = [...]</c> and <c>syntax.deny = [...]</c> lists (see <see cref="FletSyntaxSettings"/>);
    /// <see cref="FletSyntaxSettings.None"/> without them.
    /// </summary>
    public FletSyntaxSettings Syntax { get; internal init; } = FletSyntaxSettings.None;

    public FletModularity Modularity { get; internal init; } = new();

    /// <summary>Every target the <c>targets</c> setting allows: the VM, .NET IL, native code (C), the web (JavaScript).</summary>
    public static IReadOnlyList<string> AllTargets { get; } = ["vm", "il", "native", "web", "jvm"];

    /// <summary>
    /// Where the project is meant to run, from <c>targets vm, native</c>: what <c>frog new</c> and <c>frog config</c>
    /// chose, read by tools (a build still takes its target from the command line). <c>vm</c> without the setting.
    /// </summary>
    public IReadOnlyList<string> Targets { get; internal init; } = ["vm"];

    /// <summary>The languages whose runtime the program may embed, <c>interop python</c> (Docs/froglet/interop.md).</summary>
    public static IReadOnlyList<string> InteropLanguages { get; } = ["python", "java"];

    /// <summary>
    /// The languages the project turns on with <c>interop python</c>: only then may a file headed <c>interop python</c>
    /// import Python modules, and the program embeds that runtime. None without the setting.
    /// </summary>
    public IReadOnlyList<string> Interop { get; internal init; } = [];

    /// <summary>
    /// Whether this reader knows <paramref name="key"/> as a first word or top-level key of a manifest, so that a tool
    /// writing it (<c>frog config</c>) does not write a setting the compiler would refuse.
    /// </summary>
    public static bool IsKnownSetting(string key) => FletProjectManifestLoader.IsBuiltInKeyword(key);

    /// <summary>
    /// The allocator of the project's native builds from <c>allocator auto|malloc|mimalloc</c>;
    /// <see cref="FletNativeAllocator.Auto"/> without a line (Docs/froglet/memory.md). The command line's
    /// <c>--malloc</c> and <c>FROGLET_MIMALLOC</c> win over it (<see cref="Froglet.Compilation.C.FletCMimalloc.Choose"/>).
    /// </summary>
    public FletNativeAllocator Allocator { get; internal init; } = FletNativeAllocator.Auto;

    /// <summary>
    /// Hybrid mode of the project's native programs from <c>hybrid off|on|llvm</c>; <see cref="FletNativeHybrid.Off"/>
    /// without a line (Docs/froglet/hybrid.md). The command line's <c>--hybrid</c> and <c>--llvm-jit</c> win over it.
    /// </summary>
    public FletNativeHybrid Hybrid { get; internal init; } = FletNativeHybrid.Off;

    /// <summary>When false, std.cpuCount reports one and std.parallel uses its sequential path.</summary>
    public bool ParallelEnabled { get; internal init; } = true;

    /// <summary>
    /// What the manifest says of platforms (FROGLET_SPEC.md §15.4): the <c>platforms</c> line, the application's
    /// <c>capability</c> lines, its <c>app</c> lines and each platform's settings.
    /// </summary>
    public FletProjectPlatforms Platforms { get; }

    /// <summary>
    /// How the file is written: the project block, or the line format read until its end of support
    /// (Docs/MANIFEST.md §5). Tools warn about the line format with <see cref="FletManifestMigration.LegacyWarning"/>.
    /// </summary>
    public FletManifestFormat Format { get; init; } = FletManifestFormat.Lines;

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

    /// <summary>The folder dotted module paths resolve from (<c>sources</c>, FROGLET_SPEC.md §15.1.3), or null.</summary>
    public string? SourcesFolder { get; init; }

    /// <summary>The folder a build writes the runnable site into (<c>site</c>), or null.</summary>
    public string? SiteFolder { get; init; }

    /// <summary>The folder whose files are copied as they are into the site (<c>public</c>), or null.</summary>
    public string? PublicFolder { get; init; }

    /// <summary>
    /// The modules of this package that its dependents may import (<c>api { modules = ["weather", "weather.model"] }</c>),
    /// each relative to the package's name: <c>""</c> for the package's root module, <c>"model"</c> for
    /// <c>weather.model</c>. Empty without an <c>api</c> block: every module may be imported, as before.
    /// </summary>
    public IReadOnlyList<string> ApiModules { get; init; } = [];

    /// <summary>The project's folder: the one that holds this manifest.</summary>
    public string ProjectDirectory => Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? Directory.GetCurrentDirectory();

    /// <summary>The full path of <paramref name="folder"/> inside the project, or null when it is not set.</summary>
    public string? FullPathOf(string? folder) =>
        folder is null ? null : Path.GetFullPath(Path.Combine(ProjectDirectory, folder));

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
        IReadOnlyList<Diagnostic> diagnostics,
        FletManifestFormat format = FletManifestFormat.Lines)
    {
        Manifest = manifest;
        Diagnostics = diagnostics;
        Format = format;
    }

    public FletProjectManifest? Manifest { get; }

    /// <summary>How the file is written, also when it is invalid.</summary>
    public FletManifestFormat Format { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// True when no diagnostic is an error. Warnings (an ignored <c>blackbox</c> line) leave the manifest usable and
    /// are kept in <see cref="Diagnostics"/>.
    /// </summary>
    public bool IsSuccess => Diagnostics.All(diagnostic => diagnostic.Severity != FletDiagnosticSeverity.Error);
}

/// <summary>
/// The <c>blackbox on|off [hitch &lt;ms&gt;]</c> line of a project manifest: whether the engine keeps its black box (the
/// last 30 s of spans, markers, counters and logs, written as a report on a slow frame, a crash or on demand) and,
/// when given, the frame time in milliseconds past which a frame counts as slow. The host applies it, natively with
/// <c>frog_trace_configure(enabled, hitch_ms)</c>.
/// </summary>
/// <param name="Enabled">Whether the black box is on (the default).</param>
/// <param name="HitchMs">The slow-frame threshold, from 1 to 600000 ms, or null to keep the engine's own.</param>
public sealed record FletBlackboxSetting(bool Enabled, double? HitchMs)
{
    /// <summary>The setting without a <c>blackbox</c> line: on, with the engine's own threshold.</summary>
    public static FletBlackboxSetting Default { get; } = new(true, null);

    /// <summary>The smallest hitch threshold a line may give, in milliseconds.</summary>
    public const double MinimumHitchMs = 1;

    /// <summary>The largest hitch threshold a line may give, in milliseconds (ten minutes).</summary>
    public const double MaximumHitchMs = 600_000;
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
