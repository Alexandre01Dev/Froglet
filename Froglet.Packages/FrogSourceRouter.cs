using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A package read in place from a folder (<c>mylib { path = "../mylib" }</c>).</summary>
/// <param name="Name">The package name, which the folder's own manifest declares.</param>
/// <param name="Relative">The folder relative to the project, '/' separators: what the lock records.</param>
/// <param name="Directory">The absolute folder.</param>
/// <param name="Metadata">The folder's manifest.</param>
/// <param name="Published">The one version it offers the resolver: the version its manifest declares, no hash.</param>
public sealed record FrogPathPackage(
    string Name,
    string Relative,
    string Directory,
    FletPackageMetadata Metadata,
    FrogPublishedVersion Published);

/// <summary>
/// Serves the resolver and the installer every origin a project's graph uses, each package from its own origin only:
/// the project's registry, the registries <c>registries { }</c> names, Git sources (through <see cref="FrogGitSources"/>)
/// and folders. Where a dependency comes from is decided by whoever names it:
/// <list type="bullet">
/// <item>a project dependency: its <c>registry</c>, <c>path</c> or Git source, else the project's registry;</item>
/// <item>a registry package's dependency: the registry its index names for it (<see cref="FrogPublishedVersion.Registries"/>),
/// which the project must also name — by its address, never by a name the package chose — else the package's own registry;</item>
/// <item>a Git or folder package's dependency: as its own manifest says, registry names mapped by address the same way.</item>
/// </list>
/// A name is never looked for anywhere else (<see cref="FrogPackageOrigin"/>).
/// </summary>
public sealed class FrogSourceRouter : IFrogRoutedIndexSource
{
    private readonly IFrogRegistry _default;
    private readonly string _projectDirectory;
    private readonly Func<string, IFrogRegistry> _open;
    private readonly Dictionary<string, (string Written, string Address)> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IFrogRegistry> _opened = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrogPathPackage> _paths = new(StringComparer.Ordinal);
    private readonly List<FletProjectDependency> _pathGitDependencies = [];

    /// <param name="defaultRegistry">The project's registry, without the Git overlay.</param>
    /// <param name="projectDirectory">The folder of the project's manifest.</param>
    /// <param name="registries">The project's <c>registries { }</c>: name → address as written.</param>
    /// <param name="open">Opens a named registry from its address as written (relative to the project for a folder).</param>
    public FrogSourceRouter(IFrogRegistry defaultRegistry, string projectDirectory, IReadOnlyDictionary<string, string> registries,
        Func<string, IFrogRegistry>? open = null)
    {
        ArgumentNullException.ThrowIfNull(defaultRegistry);
        ArgumentNullException.ThrowIfNull(registries);
        _default = defaultRegistry;
        _projectDirectory = Path.GetFullPath(projectDirectory);
        _open = open ?? (address => FrogRegistries.Open(address, _projectDirectory));
        foreach ((string name, string written) in registries)
            _named[name] = (written, FletDependencyLock.RegistryAddress(written));
    }

    /// <summary>The Git overlay, when the graph has Git packages.</summary>
    public FrogGitSources? Git { get; set; }

    /// <summary>The folder packages read so far, by folder relative to the project.</summary>
    public IReadOnlyDictionary<string, FrogPathPackage> Paths => _paths;

    /// <summary>The Git dependencies the folder packages declare, to be read with the project's own.</summary>
    public IReadOnlyList<FletProjectDependency> PathGitDependencies => _pathGitDependencies;

    /// <summary>
    /// Reads every folder package of <paramref name="roots"/>, transitively. Each folder must hold a manifest whose
    /// package name is the dependency's name: a folder is never taken for another package.
    /// </summary>
    public void PreparePaths(IReadOnlyList<FletProjectDependency> roots)
    {
        Queue<(string Name, string Relative, string RequiredBy)> pending = new();
        foreach (FletProjectDependency root in roots.Where(root => root.Path is not null))
            pending.Enqueue((root.Name, Relative(_projectDirectory, root.Path!), "your project"));
        while (pending.Count > 0)
        {
            (string name, string relative, string requiredBy) = pending.Dequeue();
            if (_paths.TryGetValue(relative, out FrogPathPackage? known))
            {
                if (known.Name != name)
                    throw NotThatPackage(name, relative, known.Metadata.Name, requiredBy);
                continue;
            }
            FrogPathPackage package = Read(name, relative, requiredBy);
            _paths[relative] = package;
            foreach (FletProjectDependency dependency in package.Metadata.Dependencies)
            {
                if (dependency.Path is not null)
                    pending.Enqueue((dependency.Name, Relative(package.Directory, dependency.Path), $"{name} ({relative})"));
                else if (dependency.Git is not null)
                    _pathGitDependencies.Add(dependency);
            }
        }
    }

    private FrogPathPackage Read(string name, string relative, string requiredBy)
    {
        string directory = Path.GetFullPath(Path.Combine(_projectDirectory, relative));
        if (string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar), _projectDirectory.TrimEnd(Path.DirectorySeparatorChar),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new FrogPackageException($"'{name}' (required by {requiredBy}) is the folder {relative}, which is the project itself.");
        if (!System.IO.Directory.Exists(directory) || !FletProjectManifest.ExistsIn(directory))
        {
            throw new FrogPackageException(
                $"'{name}' (required by {requiredBy}) is read from the folder {relative}, which has no {FletProjectManifest.DefaultFileName}.",
                "Check the path: it is relative to the manifest that names it.");
        }
        string manifestPath = FletProjectManifest.PathIn(directory);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath);
        if (!result.IsSuccess)
        {
            throw new FrogPackageException($"The manifest of '{name}' in {relative} is invalid: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        FletPackageMetadata metadata = result.Manifest!.Package;
        if (metadata.Name != name)
            throw NotThatPackage(name, relative, metadata.Name, requiredBy);
        // A folder package need not be versioned: it is read as it stands, so it takes ImplicitPathVersion
        // (publishing is where a missing version matters, and FrogPublishRules says so there).
        FletSemanticVersion version = metadata.Version ?? ImplicitPathVersion;
        Dictionary<string, string> dependencies = new(StringComparer.Ordinal);
        foreach (FletProjectDependency dependency in metadata.Dependencies)
            dependencies[dependency.Name] = dependency.Git is null && dependency.Path is null ? dependency.Range.Text : "*";
        FrogPublishedVersion published = new(
            version.ToString(),
            "",
            dependencies,
            metadata.FrogletVersion?.ToString(2),
            metadata.Description,
            metadata.License,
            metadata.Keywords.Count == 0 ? null : metadata.Keywords,
            Capabilities: metadata.Capabilities.Count == 0 ? null : metadata.Capabilities);
        return new FrogPathPackage(name, relative, directory, metadata, published);
    }

    /// <summary>The version of a folder dependency whose manifest declares none: <c>0.0.0-path</c>.</summary>
    public static readonly FletSemanticVersion ImplicitPathVersion = ParseImplicitPathVersion();

    private static FletSemanticVersion ParseImplicitPathVersion()
    {
        if (!FletSemanticVersion.TryParse(FletPathDependencies.ImplicitVersion, out FletSemanticVersion version))
            throw new InvalidOperationException("0.0.0-path is not a semantic version.");
        return version;
    }

    private static FrogPackageException NotThatPackage(string name, string relative, string? found, string requiredBy) => new(
        $"{requiredBy} asks for '{name}' from the folder {relative}, which holds the package '{found ?? "(no name)"}'.",
        $"Point '{name}' at the folder of the package named '{name}'.");

    /// <summary>A folder relative to the project, '/' separators, from a path written relative to <paramref name="baseDirectory"/>.</summary>
    private string Relative(string baseDirectory, string written) =>
        FletPathDependencies.Relative(_projectDirectory, baseDirectory, written);

    /// <summary>
    /// Whether the folder entries of <paramref name="packageLock"/> are exactly the folders <see cref="PreparePaths"/>
    /// read, each under its name: a lock edited to take a package from another folder is out of date.
    /// </summary>
    public bool LockFoldersMatch(FletDependencyLock packageLock)
    {
        ArgumentNullException.ThrowIfNull(packageLock);
        List<FletLockedLibrary> folders = [.. packageLock.Packages.Where(package => package.Path is not null)];
        return folders.Count == _paths.Count &&
               folders.All(package => _paths.TryGetValue(package.Path!, out FrogPathPackage? read) && read.Name == package.Name);
    }

    // ───────────────────────────── IFrogRoutedIndexSource ─────────────────────────────

    public FrogPackageOrigin OriginOf(FletProjectDependency root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.Git is not null)
            return FrogPackageOrigin.Git(root.Git);
        if (root.Path is not null)
            return FrogPackageOrigin.Folder(Relative(_projectDirectory, root.Path));
        if (root.Registry is not null)
            return Named(root.Registry, root.Name);
        return FrogPackageOrigin.Default;
    }

    public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
        _default.GetIndexAsync(name, cancellationToken);

    public async Task<FrogPackageIndex?> GetIndexAsync(string name, FrogPackageOrigin origin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(origin);
        switch (origin.Kind)
        {
            case FrogOriginKind.Path:
                return _paths.TryGetValue(origin.Location!, out FrogPathPackage? folder) && folder.Name == name
                    ? new FrogPackageIndex(name, [folder.Published])
                    : null;
            case FrogOriginKind.Git:
                return Git?.Packages.TryGetValue(name, out FrogGitPackage? git) == true && git!.Source.Spec == origin.Location
                    ? new FrogPackageIndex(name, [git.Published])
                    : null;
            case FrogOriginKind.Registry:
                return await Registry(origin.Name!).GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
            default:
                return await _default.GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
        }
    }

    public FrogPackageOrigin DependencyOrigin(string package, FrogPackageOrigin from, FrogPublishedVersion version, string dependency)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(version);
        switch (from.Kind)
        {
            case FrogOriginKind.Path:
            {
                FrogPathPackage folder = _paths[from.Location!];
                return FromManifest(package, version, folder.Metadata, dependency, folder.Directory);
            }
            case FrogOriginKind.Git:
            {
                FrogGitPackage git = Git!.Packages[package];
                return FromManifest(package, version, git.Metadata, dependency, null);
            }
            default:
                // A registry package's dependency comes from its own registry, unless its index names another.
                return version.Registries?.TryGetValue(dependency, out string? address) == true
                    ? ForAddress(package, version, dependency, address!, null)
                    : from;
        }
    }

    private FrogPackageOrigin FromManifest(string package, FrogPublishedVersion version, FletPackageMetadata metadata,
        string dependency, string? directory)
    {
        FletProjectDependency declared = metadata.Dependencies.First(entry => entry.Name == dependency);
        if (declared.Git is not null)
            return FrogPackageOrigin.Git(declared.Git);
        if (declared.Path is not null)
        {
            if (directory is null)
            {
                throw new FrogPackageException(
                    $"{package} {version.Version} depends on '{dependency}' from the folder {declared.Path}, which exists only on its " +
                    "author's machine.");
            }
            return FrogPackageOrigin.Folder(Relative(directory, declared.Path));
        }
        if (declared.Registry is not null)
        {
            if (!metadata.Registries.TryGetValue(declared.Registry, out string? address))
                throw new FrogPackageException($"{package} {version.Version} names the registry '{declared.Registry}' without declaring it.");
            return ForAddress(package, version, dependency, address, directory);
        }
        return FrogPackageOrigin.Default;
    }

    /// <summary>
    /// The project's own origin for a registry another package names by address: the project names it too, or it is
    /// the project's registry. A registry the project does not name is refused, never searched.
    /// </summary>
    private FrogPackageOrigin ForAddress(string package, FrogPublishedVersion version, string dependency, string address, string? directory)
    {
        string wanted = FrogRegistryAddress.IsHttp(address)
            ? FrogRegistryAddress.Normalize(address, out _) ?? address
            : FullFolder(directory ?? _projectDirectory, address);
        foreach ((string name, (string written, string normal)) in _named.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string candidate = FrogRegistryAddress.IsHttp(written) ? normal : FullFolder(_projectDirectory, written);
            if (SameAddress(candidate, wanted))
                return FrogPackageOrigin.Registry(name, normal);
        }
        string own = FrogRegistryAddress.IsHttp(_default.Location)
            ? FrogRegistryAddress.Normalize(_default.Location, out _) ?? _default.Location
            : FullFolder(_projectDirectory, _default.Location);
        if (SameAddress(own, wanted))
            return FrogPackageOrigin.Default;
        throw new FrogPackageException(
            $"{package} {version.Version} takes '{dependency}' from the registry {FrogRegistryAddress.Redact(address)}, which " +
            $"{FletProjectManifest.DefaultFileName} does not name. frog looks for a package only where the project says.",
            $"If you trust that registry, name it in {FletProjectManifest.DefaultFileName}: registries {{ <name> = \"{FrogRegistryAddress.Redact(address)}\" }}");
    }

    private static string FullFolder(string baseDirectory, string address)
    {
        string path = address.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ? new Uri(address).LocalPath : address;
        return Path.GetFullPath(path, baseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool SameAddress(string left, string right) =>
        string.Equals(left, right,
            !FrogRegistryAddress.IsHttp(left) && OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private FrogPackageOrigin Named(string registry, string package)
    {
        if (!_named.TryGetValue(registry, out (string Written, string Address) entry))
        {
            throw new FrogPackageException(
                $"'{package}' comes from the registry '{registry}', which {FletProjectManifest.DefaultFileName} does not declare.",
                $"Declare it: registries {{ {registry} = \"https://…\" }}");
        }
        return FrogPackageOrigin.Registry(registry, entry.Address);
    }

    private IFrogRegistry Registry(string name)
    {
        if (!_opened.TryGetValue(name, out IFrogRegistry? registry))
        {
            if (!_named.TryGetValue(name, out (string Written, string Address) entry))
                throw new FrogPackageException($"The registry '{name}' is not declared in {FletProjectManifest.DefaultFileName}.");
            _opened[name] = registry = _open(entry.Written);
        }
        return registry;
    }

    // ───────────────────────────── installing from a lock ─────────────────────────────

    /// <summary>The index of a locked package, at its origin.</summary>
    public Task<FrogPackageIndex?> GetIndexAsync(FletLockedLibrary package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Path is not null || package.Source is not null)
            return Task.FromResult<FrogPackageIndex?>(null);
        return package.Registry is not null
            ? Registry(package.Registry).GetIndexAsync(package.Name, cancellationToken)
            : _default.GetIndexAsync(package.Name, cancellationToken);
    }

    /// <summary>The archive of a locked package, from its origin only. A folder package has none.</summary>
    public Task<byte[]> DownloadAsync(FletLockedLibrary package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.Path is not null)
            throw new FrogPackageException($"'{package.Name}' is read from the folder {package.Path}: there is nothing to download.");
        if (package.Source is not null)
        {
            return (Git ?? throw new FrogPackageException($"'{package.Name}' comes from Git, and no Git source is open."))
                .DownloadAsync(package.Name, package.Version, cancellationToken);
        }
        return package.Registry is not null
            ? Registry(package.Registry).DownloadAsync(package.Name, package.Version, cancellationToken)
            : _default.DownloadAsync(package.Name, package.Version, cancellationToken);
    }
}
