using System.Runtime.InteropServices;
using Froglet.Extensions;

namespace Froglet.ProjectSystem;

/// <summary>
/// The library-package part of a <c>project.pad</c> manifest. A project becomes a publishable
/// library once it declares a <see cref="Name"/> and a <see cref="Version"/>; any project, library or
/// application, may declare dependencies. Every value is validated by the manifest loader.
/// </summary>
public sealed class FletPackageMetadata
{
    public static FletPackageMetadata Empty { get; } = new(
        null, null, null, null, null, [], null, [], [], [], null, [], [], []);

    internal FletPackageMetadata(
        string? name,
        FletSemanticVersion? version,
        Version? frogletVersion,
        string? description,
        string? license,
        IReadOnlyList<string> authors,
        string? repository,
        IReadOnlyList<string> keywords,
        IReadOnlyList<FletProjectDependency> dependencies,
        IReadOnlyList<FletNativeLibrary> nativeLibraries,
        string? registry,
        IReadOnlyList<string> nativeLibraryNames,
        IReadOnlyList<string> capabilities,
        IReadOnlyList<FletPackageUpstream> upstreams)
    {
        NativeLibraryNames = nativeLibraryNames;
        Capabilities = capabilities;
        Upstreams = upstreams;
        Name = name;
        Version = version;
        FrogletVersion = frogletVersion;
        Description = description;
        License = license;
        Authors = authors;
        Repository = repository;
        Keywords = keywords;
        Dependencies = dependencies;
        NativeLibraries = nativeLibraries;
        Registry = registry;
    }

    /// <summary>The package name (<c>name json</c>); also the root of every module path the package exposes.</summary>
    public string? Name { get; }

    /// <summary>The full SemVer version (<c>version 1.2.0</c>).</summary>
    public FletSemanticVersion? Version { get; }

    /// <summary>The minimum Froglet language version the package needs (<c>froglet 0.1</c>).</summary>
    public Version? FrogletVersion { get; }

    public string? Description { get; }

    public string? License { get; }

    public IReadOnlyList<string> Authors { get; }

    public string? Repository { get; }

    /// <summary>The package's web page, when it has one besides its repository (shown by the registry).</summary>
    public string? Homepage { get; init; }

    public IReadOnlyList<string> Keywords { get; }

    public IReadOnlyList<FletProjectDependency> Dependencies { get; }

    /// <summary>
    /// Native libraries the package ships, one entry per (name, platform). Declared only: loading
    /// belongs to the C FFI, which looks up <see cref="NativeLibrariesFor"/> the running platform.
    /// </summary>
    public IReadOnlyList<FletNativeLibrary> NativeLibraries { get; }

    /// <summary>
    /// Every library a <c>native</c> line names, in first-mention order: the libraries this project's
    /// <c>extern</c> declarations may load (both the <c>native &lt;library&gt;</c> authorization form and the
    /// per-platform form authorize).
    /// </summary>
    public IReadOnlyList<string> NativeLibraryNames { get; }

    /// <summary>The registry the project installs from (<c>registry &lt;url-or-folder&gt;</c>), when pinned.</summary>
    public string? Registry { get; }

    /// <summary>
    /// The registries the manifest names (<c>registries { work = "https://…" }</c>), by name: the address as written (an
    /// HTTP URL, or a folder relative to the manifest). A dependency with <c>registry = work</c> comes from there only.
    /// </summary>
    public IReadOnlyDictionary<string, string> Registries { get; internal init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// What this package's own code may reach (<c>capabilities net fs</c>), as <see cref="FletCapabilities"/>
    /// names in documented order. Empty: pure code. A dependency's code is held to it by the compiler, and a
    /// project that declares the line holds its own code to it too.
    /// </summary>
    public IReadOnlyList<string> Capabilities { get; }

    /// <summary>
    /// Where repackaged code comes from (<c>upstream &lt;source-url&gt; &lt;version&gt;</c>, repeatable): a package
    /// that ships native binaries or C sources carries someone else's code, and registries require it to say whose.
    /// </summary>
    public IReadOnlyList<FletPackageUpstream> Upstreams { get; }

    /// <summary>Whether the manifest has a <c>capabilities</c> line, even an empty-looking one.</summary>
    public bool DeclaresCapabilities { get; internal init; }

    /// <summary>
    /// The capabilities of <see cref="Capabilities"/> written with a <c>?</c> (<c>capabilities fs net?</c>): the
    /// package works without them, in the modules that do not reach them. A project that forbids one, or does not
    /// grant it, still installs the package; the compiler refuses only the code that reaches it.
    /// </summary>
    public IReadOnlyList<string> OptionalCapabilities { get; internal init; } = [];

    /// <summary>The capabilities the package cannot work without: <see cref="Capabilities"/> less the optional ones.</summary>
    public IReadOnlyList<string> RequiredCapabilities =>
        Capabilities.Where(capability => !OptionalCapabilities.Contains(capability, StringComparer.Ordinal)).ToArray();

    /// <summary>
    /// Whether the package is a pack: no code of its own, and its <see cref="Dependencies"/> are the packages it
    /// brings, which whoever depends on it may import by their own names (Docs/DESIGN-PACKS.md).
    /// </summary>
    public bool IsPack { get; internal init; }

    /// <summary>
    /// Prebuilt native files <c>frog install</c> downloads, one per (library, platform), each pinned by its SHA-256
    /// (<c>native fnv osx-arm64 https://… sha256:…</c>). Only the installing platform's file is ever fetched.
    /// </summary>
    public IReadOnlyList<FletNativeDownload> NativeDownloads { get; internal init; } = [];

    /// <summary>
    /// Native libraries built from sources the package carries (<c>native fnv source csrc …</c>, <c>native rfnv cargo
    /// crate</c>), for whatever platform installs the package; at most one per library.
    /// </summary>
    public IReadOnlyList<FletNativeSource> NativeSources { get; internal init; } = [];

    /// <summary>
    /// The commands the package offers to the terminal (<c>commands { fmt = main }</c>): <c>frog tool install</c>
    /// puts a launcher for each in <c>~/.frog/bin</c>, <c>frog x</c> runs them in a project.
    /// </summary>
    public IReadOnlyList<FletPackageCommand> Commands { get; internal init; } = [];

    /// <summary>What the commands receive when they run (<c>sandbox { fs = [cwd] }</c>), and nothing else.</summary>
    public FletCommandSandbox Sandbox { get; internal init; } = FletCommandSandbox.Empty;

    /// <summary>The envelope of frog's own refusals as JSON (<c>json-errors { pond = 1 }</c>), empty when not declared.</summary>
    public IReadOnlyList<FletJsonErrorField> JsonErrors { get; internal init; } = [];

    /// <summary>
    /// The tools of the project (<c>tools { alice.fmt = "^1.4" }</c>): packages whose commands <c>frog x</c> runs, each
    /// resolved in its own graph and locked in <c>frog.lock</c>; ignored when the package is someone's dependency.
    /// </summary>
    public IReadOnlyList<FletProjectDependency> Tools { get; internal init; } = [];

    /// <summary>Whether the package brings native code: a shipped file, a downloaded file or sources to build.</summary>
    public bool HasNativeCode => NativeLibraries.Count > 0 || NativeDownloads.Count > 0 || NativeSources.Count > 0;

    /// <summary>Whether <paramref name="name"/> can name a package: a lowercase Froglet identifier, not a keyword.</summary>
    public static bool IsValidName(string? name) => FletPackageMetadataBuilder.IsValidPackageName(name);

    /// <summary>Parses a complete <c>major.minor.patch[-prerelease][+build]</c> package version.</summary>
    public static bool TryParseVersion(string? text, out FletSemanticVersion version)
    {
        version = null!;
        return text is not null && FletPackageMetadataBuilder.IsFullSemanticVersion(text, out version);
    }

    /// <summary>Parses a <c>froglet</c> line value (<c>major.minor</c>).</summary>
    public static bool TryParseLanguageVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        return text is not null && FletPackageMetadataBuilder.TryParseLanguageVersion(text, out version);
    }

    /// <summary>Whether this compiler implements at least the Froglet language version <paramref name="required"/>.</summary>
    public static bool IsLanguageVersionSupported(Version required) => FletLanguageVersion.Supports(required);

    /// <summary>Whether the manifest declares enough to be published.</summary>
    public bool IsPublishable => Name is not null && Version is not null;

    /// <summary>The native libraries declared for <paramref name="platform"/> (a .NET runtime identifier).</summary>
    public IReadOnlyList<FletNativeLibrary> NativeLibrariesFor(string platform) =>
        NativeLibraries.Where(library => string.Equals(library.Platform, platform, StringComparison.Ordinal)).ToArray();
}

/// <summary>One <c>upstream &lt;source-url&gt; &lt;version&gt;</c> line: the origin of code a package repackages.</summary>
public sealed record FletPackageUpstream(string Url, string Version, int Line);

/// <summary>One <c>dependency &lt;name&gt; &lt;range&gt;</c> line, or <c>dependency &lt;name&gt; git+&lt;url&gt;@&lt;tag&gt;</c>.</summary>
public sealed record FletProjectDependency(string Name, FletVersionRange Range, int Line)
{
    /// <summary>
    /// The Git repository the package comes from instead of a registry, when the line names one; its
    /// <see cref="Range"/> is then <c>*</c> until <c>frog</c> has read the version the tag holds.
    /// </summary>
    public FletGitSource? Git { get; init; }

    /// <summary>
    /// The registry the dependency comes from, by the name <c>registries { }</c> gives it (<c>registry = work</c>), or null
    /// for the default registry. A named dependency is looked for there only, never elsewhere.
    /// </summary>
    public string? Registry { get; init; }

    /// <summary>
    /// The folder the package is read from, as written (<c>path = "../mylib"</c>, relative to the manifest, '/'
    /// separators), for local development; its <see cref="Range"/> is then <c>*</c>. Never in a published package.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// What the line asks for, as <c>frog.lock</c> records it: the Git source's spelling, <c>path:&lt;folder&gt;</c>,
    /// <c>&lt;registry&gt;:&lt;range&gt;</c> for a named registry, else the range.
    /// </summary>
    public string Requirement =>
        Git?.Spec ?? (Path is not null ? "path:" + Path : Registry is not null ? Registry + ":" + Range.Text : Range.Text);
}

/// <summary>
/// One <c>native &lt;name&gt; &lt;platform&gt; &lt;path&gt;</c> line: the file a package ships for a native
/// library on one platform. <see cref="Path"/> is relative to the package root, uses '/', and never
/// leaves the package.
/// </summary>
public sealed record FletNativeLibrary(string Name, string Platform, string Path, int Line)
{
    /// <summary>The platforms the manifest recognises, as .NET runtime identifiers.</summary>
    public static IReadOnlyList<string> KnownPlatforms { get; } =
    [
        "osx-arm64", "osx-x64", "linux-x64", "linux-arm64", "win-x64", "win-arm64", "browser-wasm"
    ];

    /// <summary>The runtime identifier of the running process, in the vocabulary of <see cref="KnownPlatforms"/>.</summary>
    public static string CurrentPlatform
    {
        get
        {
            string os = OperatingSystem.IsMacOS() ? "osx" :
                OperatingSystem.IsWindows() ? "win" :
                OperatingSystem.IsBrowser() ? "browser" : "linux";
            if (os == "browser")
                return "browser-wasm";
            string architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X64 => "x64",
                Architecture.X86 => "x86",
                Architecture.Arm => "arm",
                _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
            };
            return $"{os}-{architecture}";
        }
    }
}
