using System.Text;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// One library package installed in <c>.frog/packages/&lt;name&gt;/</c>. Its folder is a source root
/// that owns the <see cref="Name"/> namespace: <c>import json.{parse}</c> reads <c>json.flet</c> and
/// <c>import json.lexer.{scan}</c> reads <c>json/lexer.flet</c>.
/// </summary>
public sealed class FletInstalledPackage
{
    internal FletInstalledPackage(
        string name,
        string version,
        string rootDirectory,
        IReadOnlyList<string> dependencies,
        FletProjectManifest manifest,
        IReadOnlyList<string>? grantedCapabilities = null)
    {
        Name = name;
        Version = version;
        RootDirectory = rootDirectory;
        Dependencies = dependencies;
        Manifest = manifest;
        GrantedCapabilities = FletCapabilities.Normalize(grantedCapabilities);
    }

    public string Name { get; }

    public string Version { get; }

    /// <summary>The absolute package folder.</summary>
    public string RootDirectory { get; }

    /// <summary>
    /// The folder its modules resolve from: the manifest's <c>sources</c> folder when it names one (as for the
    /// project itself, FROGLET_SPEC.md §15.1.3), else <see cref="RootDirectory"/>.
    /// </summary>
    public string SourceDirectory =>
        Manifest.SourcesFolder is { } sources ? Path.GetFullPath(Path.Combine(RootDirectory, sources)) : RootDirectory;

    /// <summary>The packages this one may import: exactly the ones its manifest declares.</summary>
    public IReadOnlyList<string> Dependencies { get; }

    /// <summary>The package's own manifest; its <c>include</c> lines are the auto-includes of its modules.</summary>
    public FletProjectManifest Manifest { get; }

    /// <summary>
    /// What the package's code may reach: the capabilities <c>frog.lock</c> grants it, which the loader has
    /// already checked cover everything its manifest declares (FLET1737 otherwise).
    /// </summary>
    public IReadOnlyList<string> GrantedCapabilities { get; }

    /// <summary>
    /// Whether the package is a pack: it has no code, and whoever may import it may import its <see cref="Dependencies"/>
    /// instead (Docs/DESIGN-PACKS.md §2).
    /// </summary>
    public bool IsPack => Manifest.Package.IsPack;

    /// <summary>The package's native library declarations, with paths made absolute.</summary>
    public IReadOnlyList<FletNativeLibrary> NativeLibraries =>
        Manifest.Package.NativeLibraries
            .Select(library => library with { Path = Path.GetFullPath(Path.Combine(RootDirectory, library.Path)) })
            .ToArray();
}

/// <summary>
/// The library packages one project compiles against, read from <c>frog.lock</c> and checked against
/// what is actually unpacked in <c>.frog/packages</c>. Nothing here downloads or writes: an absent,
/// stale or incomplete install is a diagnostic telling the user to run <c>frog install</c>.
/// Diagnostics: FLET1730 missing lock, FLET1731 unreadable lock, FLET1732 lock out of date with the
/// manifest, FLET1733 package missing or different from the lock, FLET1737 a package declares a capability
/// the lock does not grant.
/// </summary>
public sealed class FletInstalledPackageSet
{
    private readonly Dictionary<string, FletInstalledPackage> _byName;

    private FletInstalledPackageSet(
        IReadOnlyList<FletInstalledPackage> packages,
        IReadOnlyList<string> directDependencies,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        Packages = packages;
        DirectDependencies = directDependencies;
        _byName = packages.ToDictionary(package => package.Name, StringComparer.Ordinal);
        // An old name finds the package it moved to, for imports written before 'frog migrate'.
        foreach ((string alias, string target) in aliases ?? new Dictionary<string, string>())
        {
            if (_byName.TryGetValue(target, out FletInstalledPackage? package))
                _byName.TryAdd(alias, package);
        }
    }

    public static FletInstalledPackageSet Empty { get; } = new([], []);

    /// <summary>Every installed package of the graph, ordered by name.</summary>
    public IReadOnlyList<FletInstalledPackage> Packages { get; }

    /// <summary>The packages the project itself may import: its manifest's dependencies, by their canonical names.</summary>
    public IReadOnlyList<string> DirectDependencies { get; }

    /// <summary>The package installed under <paramref name="name"/>, or under the package an old name moved to.</summary>
    public bool TryGet(string name, out FletInstalledPackage? package) => _byName.TryGetValue(name, out package);

    /// <summary>
    /// The installed package an import path starts with, and how many of its segments name it: two for
    /// <c>owner.name</c> (<c>import frogengine.paged_map.codecs.{…}</c>), one for a legacy name or an old name that
    /// moved (<c>import paged_map.codecs.{…}</c>). The two-segment reading is tried first.
    /// </summary>
    public bool TryResolveImport(IReadOnlyList<string> segments, out FletInstalledPackage? package, out int consumed)
    {
        if (segments.Count >= 2 && _byName.TryGetValue(segments[0] + "." + segments[1], out package))
        {
            consumed = 2;
            return true;
        }
        if (segments.Count >= 1 && _byName.TryGetValue(segments[0], out package))
        {
            consumed = 1;
            return true;
        }
        package = null;
        consumed = 0;
        return false;
    }

    /// <summary>
    /// Whether code that declares <paramref name="declared"/> may import <paramref name="name"/>: a package it declares,
    /// or a package one of the packs it declares brings, through packs that bring packs (at most
    /// <see cref="FletPackManifest.MaxNesting"/> deep). A package a member itself depends on stays out of reach.
    /// </summary>
    public bool Sees(IReadOnlyList<string> declared, string name)
    {
        ArgumentNullException.ThrowIfNull(declared);
        if (declared.Contains(name, StringComparer.Ordinal))
            return true;
        HashSet<string> visited = new(StringComparer.Ordinal);
        IEnumerable<string> level = declared;
        for (int depth = 0; depth < FletPackManifest.MaxNesting; depth++)
        {
            List<string> next = [];
            foreach (string dependency in level)
            {
                if (!visited.Add(dependency) || !TryGet(dependency, out FletInstalledPackage? package) || package is not { IsPack: true })
                    continue;
                if (package.Dependencies.Contains(name, StringComparer.Ordinal))
                    return true;
                next.AddRange(package.Dependencies);
            }
            if (next.Count == 0)
                return false;
            level = next;
        }
        return false;
    }

    /// <summary>
    /// The path of a module of <paramref name="packageName"/> without its <c>.flet</c> extension: the package's files sit
    /// under its short name, whatever its owner (<c>frogengine.paged_map.codecs</c> → <c>&lt;root&gt;/paged_map/codecs</c>).
    /// </summary>
    public static string ModuleBasePath(string rootDirectory, string packageName, IEnumerable<string> rest) =>
        Path.GetFullPath(Path.Combine(rootDirectory, Path.Combine([FletPackageNaming.ShortName(packageName), .. rest])));

    /// <summary>
    /// Loads the installed packages of the project whose manifest is <paramref name="manifest"/>.
    /// Returns <see cref="Empty"/> when the project neither declares dependencies nor has a lock.
    /// </summary>
    public static FletInstalledPackageSet? Load(FletProjectManifest manifest, DiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(diagnostics);
        string projectDirectory = Path.GetDirectoryName(Path.GetFullPath(manifest.FilePath))!;
        string lockPath = FletPackageLayout.LockPath(projectDirectory);
        SourceText manifestSource = SourceText.From(SafeRead(manifest.FilePath), manifest.FilePath);
        TextSpan anchor = new(0, 0);
        IReadOnlyList<FletProjectDependency> declared = manifest.Dependencies;

        if (!File.Exists(lockPath))
        {
            if (declared.Count == 0)
                return Empty;
            diagnostics.Report("FLET1730",
                $"The project declares {Plural(declared.Count, "dependency", "dependencies")} but has no " +
                $"{FletPackageLayout.LockFileName}; run 'frog install'.",
                manifestSource, SpanOfLine(manifestSource, declared[0].Line));
            return null;
        }

        SourceText lockSource = SourceText.From(SafeRead(lockPath), lockPath);
        FletDependencyLock? packageLock;
        try
        {
            packageLock = FletDependencyLock.Read(File.ReadAllBytes(lockPath), out string? error);
            if (packageLock is null)
            {
                diagnostics.Report("FLET1731", $"{FletPackageLayout.LockFileName} is invalid: {error}.", lockSource, anchor);
                return null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            diagnostics.Report("FLET1731", $"Unable to read {FletPackageLayout.LockFileName}: {exception.Message}",
                lockSource, anchor);
            return null;
        }

        if (!packageLock.MatchesManifest(manifest.Package))
        {
            diagnostics.Report("FLET1732",
                $"{FletPackageLayout.LockFileName} does not match the dependencies of {FletProjectManifest.DefaultFileName}; run 'frog install'.",
                manifestSource, declared.Count > 0 ? SpanOfLine(manifestSource, declared[0].Line) : anchor);
            return null;
        }

        // A folder entry has no integrity: the lock may name only the folders the manifests lead to, each under its name.
        if (packageLock.Packages.Any(package => package.Path is not null) &&
            FletPathDependencies.Unreached(packageLock, FletPathDependencies.Reachable(projectDirectory, manifest.Package.Dependencies))
                is { } stray)
        {
            diagnostics.Report("FLET1732",
                $"{FletPackageLayout.LockFileName} takes '{stray.Name}' from the folder {stray.Path}, which no folder dependency " +
                $"of {FletProjectManifest.DefaultFileName} leads to; run 'frog install'.",
                lockSource, anchor);
            return null;
        }

        int errors = diagnostics.Count;
        List<FletInstalledPackage> packages = [];
        foreach (FletLockedLibrary locked in packageLock.Packages)
        {
            string root = FletPackageLayout.PackageRoot(projectDirectory, locked);
            string packageManifestPath = FletProjectManifest.PathIn(root);
            if (!File.Exists(packageManifestPath))
            {
                diagnostics.Report("FLET1733",
                    $"Package '{locked.Name}' {locked.Version} is not installed; run 'frog install'.", lockSource, anchor);
                continue;
            }

            FletProjectManifestResult result = FletProjectManifestLoader.ParseDependencyManifest(
                SafeRead(packageManifestPath), packageManifestPath);
            if (!result.IsSuccess)
            {
                diagnostics.AddRange(result.Diagnostics);
                continue;
            }

            FletPackageMetadata metadata = result.Manifest!.Package;
            // A folder package that declares no version is locked as FletPathDependencies.ImplicitVersion.
            string? installedVersion = metadata.Version?.ToString() ??
                (locked.Path is not null ? FletPathDependencies.ImplicitVersion : null);
            if (!string.Equals(metadata.Name, locked.Name, StringComparison.Ordinal) ||
                installedVersion != locked.Version)
            {
                diagnostics.Report("FLET1733",
                    $"The installed '{locked.Name}' is {metadata.Name ?? "?"} {metadata.Version?.ToString() ?? "?"}, " +
                    $"but {FletPackageLayout.LockFileName} pins {locked.Version}; run 'frog install'.", lockSource, anchor);
                continue;
            }

            if (manifest.Forbids.Refuses(locked.Name, [.. metadata.RequiredCapabilities, .. locked.GrantedCapabilities]) is { } forbid)
            {
                string why = forbid.Kind == FletForbidKind.Package
                    ? $"the project forbids package '{locked.Name}'"
                    : $"it {(metadata.RequiredCapabilities.Contains(forbid.Name, StringComparer.Ordinal) ? "declares" : "is granted")} " +
                      $"the '{forbid.Name}' capability ({FletCapabilities.Describe(forbid.Name)}), which the project forbids";
                diagnostics.Report("FLET1747",
                    $"Package '{locked.Name}' {locked.Version} is installed, but {why} ({forbid.Origin}). Remove the " +
                    $"dependency that brings it in ('frog list' shows the chain) and run 'frog install', or edit that line.",
                    manifestSource, FletProjectForbidsReader.SpanOfLine(manifestSource, forbid.Line));
                continue;
            }

            // A pack has no code, so it is granted nothing: its capabilities line only bounds its members (Docs/DESIGN-PACKS.md §4).
            IReadOnlyList<string> ungranted = metadata.IsPack ? [] : FletCapabilities.Missing(metadata.RequiredCapabilities, locked.GrantedCapabilities);
            if (ungranted.Count > 0)
            {
                string list = string.Join(", ", ungranted.Select(capability => $"'{capability}'"));
                diagnostics.Report("FLET1737",
                    $"Package '{locked.Name}' {locked.Version} declares the capabilit{(ungranted.Count == 1 ? "y" : "ies")} " +
                    $"{list}, which {FletPackageLayout.LockFileName} does not grant it; run 'frog install' to review and " +
                    $"grant {(ungranted.Count == 1 ? "it" : "them")} (or 'frog install --allow-capability {ungranted[0]}').",
                    lockSource, anchor);
                continue;
            }

            packages.Add(new FletInstalledPackage(
                locked.Name,
                locked.Version,
                Path.GetFullPath(root),
                // A package published before owners declares its dependencies by their old names.
                metadata.Dependencies.Select(dependency => packageLock.Canonical(dependency.Name)).ToArray(),
                result.Manifest,
                locked.GrantedCapabilities));
        }

        if (diagnostics.Count != errors)
            return null;
        return new FletInstalledPackageSet(packages,
            declared.Select(dependency => packageLock.Canonical(dependency.Name)).ToArray(), packageLock.Aliases);
    }

    private static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    private static string SafeRead(string path)
    {
        try
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static TextSpan SpanOfLine(SourceText source, int line)
    {
        if (line < 1 || line > source.LineCount)
            return new TextSpan(0, 0);
        return TextSpan.FromBounds(source.GetLineStart(line - 1), source.GetLineEnd(line - 1));
    }
}
