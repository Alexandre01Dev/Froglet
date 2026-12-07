using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// Checks a Git source out. The package library starts no process, so a host that wants Git sources hands one of these
/// to the installer (<see cref="FrogInstallRequest.Git"/>); <c>frog</c> uses <c>Froglet.Packages.Native.FrogGitFetcher</c>.
/// </summary>
public interface IFrogGitFetcher
{
    /// <summary>
    /// The tree of <paramref name="source"/> at <paramref name="commit"/> (a full hash, when the lock pins one) or at its
    /// tag or commit otherwise, in a folder without <c>.git</c>, and the full commit hash it is. A ref that is not a tag
    /// or a commit of the repository is an error: a Git source never follows a branch.
    /// </summary>
    Task<FrogGitCheckout> CheckoutAsync(FletGitSource source, string? commit, CancellationToken cancellationToken);
}

/// <summary>A checked-out tree: its folder (owned by the fetcher) and its full commit hash.</summary>
public sealed record FrogGitCheckout(string Directory, string Commit);

/// <summary>A package read from a Git source: what the lock records and the archive packed from its tree.</summary>
public sealed record FrogGitPackage(
    string Name,
    FletGitSource Source,
    string Commit,
    byte[] Archive,
    FrogPublishedVersion Published)
{
    /// <summary>The package's manifest, read from its archive: where each of its dependencies comes from.</summary>
    public FletPackageMetadata Metadata { get; init; } = FletPackageMetadata.Empty;
}

/// <summary>
/// Froglet packages without a central registry ("Git-first"). Before resolution, every <c>dependency … git+…@tag</c>
/// of the project — and of the Git packages it brings, transitively — is checked out, packed exactly as
/// <c>frog publish</c> packs a folder (so the SHA-256 is a function of the tree, not of a host's zip), and offered
/// to the ordinary resolver as a one-version index under an exact range. Registry packages keep coming from the
/// registry. An install from an existing lock checks each Git package out at its locked commit and refuses an
/// archive whose hash differs from the lock's: a moved tag cannot change what a lock installs.
/// </summary>
public sealed class FrogGitSources : IFrogRegistry
{
    private readonly IFrogRegistry _inner;
    private readonly IFrogGitFetcher? _fetcher;
    private readonly FrogCache _cache;
    private readonly Dictionary<string, FrogGitPackage> _packages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FletLockedLibrary> _locked = new(StringComparer.Ordinal);

    private FrogGitSources(IFrogRegistry inner, IFrogGitFetcher? fetcher, FrogCache cache, FletDependencyLock? current)
    {
        _inner = inner;
        _fetcher = fetcher;
        _cache = cache;
        foreach (FletLockedLibrary package in current?.Packages ?? [])
        {
            if (package.Source is not null)
                _locked[package.Name] = package;
        }
    }

    /// <summary>The packages read from Git sources, by name.</summary>
    public IReadOnlyDictionary<string, FrogGitPackage> Packages => _packages;

    public string Location => _inner.Location;

    /// <summary>
    /// The registry an install uses: <paramref name="inner"/> itself when neither the manifest nor the lock names a Git
    /// source, else a wrapper that serves them.
    /// </summary>
    public static IFrogRegistry Wrap(IFrogRegistry inner, IFrogGitFetcher? fetcher, FrogCache cache,
        IReadOnlyList<FletProjectDependency> roots, FletDependencyLock? current) =>
        roots.Any(root => root.Git is not null) || current?.Packages.Any(package => package.Source is not null) == true
            ? new FrogGitSources(inner, fetcher, cache, current)
            : inner;

    /// <summary>The overlay itself, whatever the roots name (a folder package may bring Git sources of its own).</summary>
    public static FrogGitSources Create(IFrogRegistry inner, IFrogGitFetcher? fetcher, FrogCache cache, FletDependencyLock? current) =>
        new(inner, fetcher, cache, current);

    /// <summary>
    /// Reads every Git source of <paramref name="roots"/>, transitively, and returns the roots the resolver should use:
    /// each Git dependency pinned to the version its tag holds.
    /// </summary>
    public async Task<IReadOnlyList<FletProjectDependency>> PrepareAsync(IReadOnlyList<FletProjectDependency> roots,
        CancellationToken cancellationToken)
    {
        Queue<(string Name, FletGitSource Source, string RequiredBy)> pending = new();
        foreach (FletProjectDependency root in roots.Where(root => root.Git is not null))
            pending.Enqueue((root.Name, root.Git!, "your project"));
        while (pending.Count > 0)
        {
            (string name, FletGitSource source, string requiredBy) = pending.Dequeue();
            if (_packages.TryGetValue(name, out FrogGitPackage? known))
            {
                if (known.Source.Spec != source.Spec)
                {
                    throw new FrogResolutionException(
                        $"'{name}' is asked for from two Git sources: {known.Source.Spec} and {source.Spec} (by {requiredBy}).",
                        null, "Make every dependency line on it name the same repository and tag.");
                }
                continue;
            }
            FrogGitPackage package = await ReadAsync(name, source, requiredBy, cancellationToken).ConfigureAwait(false);
            _packages[name] = package;
            FletPackageMetadata metadata = Metadata(package.Archive, name);
            foreach (FletProjectDependency dependency in metadata.Dependencies.Where(dependency => dependency.Git is not null))
                pending.Enqueue((dependency.Name, dependency.Git!, $"{name} {package.Published.Version}"));
        }

        return roots.Select(root => root.Git is not null
                ? root with { Range = FletVersionRange.Parse("=" + _packages[root.Name].Published.Version) }
                : root)
            .ToArray();
    }

    /// <summary>The lock with each Git package's source and commit recorded.</summary>
    public FletDependencyLock Annotate(FletDependencyLock resolved) =>
        resolved.WithPackages(resolved.Packages.Select(package => _packages.TryGetValue(package.Name, out FrogGitPackage? git)
            ? package with { Source = git.Source.Spec, Commit = git.Commit }
            : package));

    /// <summary>Checks a source out (at the locked commit when the lock already pins this very source), packs it, reads it.</summary>
    private async Task<FrogGitPackage> ReadAsync(string name, FletGitSource source, string requiredBy,
        CancellationToken cancellationToken)
    {
        FletLockedLibrary? locked = _locked.GetValueOrDefault(name);
        string? commit = locked?.Source == source.Spec ? locked.Commit : null;
        if (locked is not null && commit is not null && _cache.TryRead(locked.Integrity, out byte[] cached))
            return Describe(name, source, commit, cached, requiredBy);

        FrogGitCheckout checkout = await Fetcher(name).CheckoutAsync(source, commit, cancellationToken).ConfigureAwait(false);
        if (!FletProjectManifest.ExistsIn(checkout.Directory))
        {
            throw new FrogPackageException(
                $"{source.Spec} (required by {requiredBy}) is not a Froglet package: it has no {FletProjectManifest.DefaultFileName} " +
                "at its root.");
        }
        byte[] archive = FrogArchive.Pack(checkout.Directory);
        _cache.Write(FrogArchive.Integrity(archive), archive);
        return Describe(name, source, checkout.Commit, archive, requiredBy);
    }

    private static FrogGitPackage Describe(string name, FletGitSource source, string commit, byte[] archive, string requiredBy)
    {
        FletPackageMetadata metadata = Metadata(archive, name);
        if (metadata.Name != name)
        {
            throw new FrogPackageException(
                $"{source.Spec} holds the package '{metadata.Name ?? "(no name)"}', but {requiredBy} asks for it as '{name}'.",
                $"Write the dependency as dependencies {{ {metadata.Name} = \"{source.Spec}\" }}.");
        }
        if (metadata.Version is null)
            throw new FrogPackageException($"{source.Spec} declares no 'version' in its {FletProjectManifest.DefaultFileName}.");
        if (metadata.Dependencies.FirstOrDefault(dependency => dependency.Path is not null) is { } folder)
        {
            throw new FrogPackageException(
                $"{source.Spec} depends on '{folder.Name}' from the folder {folder.Path}, which exists only on its author's machine.",
                "A Git package depends on registry packages and other Git sources only.");
        }
        SortedDictionary<string, string> registries = new(StringComparer.Ordinal);
        foreach (FletProjectDependency named in metadata.Dependencies.Where(dependency => dependency.Registry is not null))
        {
            if (!metadata.Registries.TryGetValue(named.Registry!, out string? address) ||
                FrogRegistryAddress.Normalize(address, out _) is not { } normal)
            {
                throw new FrogPackageException(
                    $"{source.Spec} takes '{named.Name}' from the registry '{named.Registry}', which is not an http(s) registry.");
            }
            registries[named.Name] = normal;
        }
        Dictionary<string, string> dependencies = new(StringComparer.Ordinal);
        foreach (FletProjectDependency dependency in metadata.Dependencies)
            dependencies[dependency.Name] = dependency.Git is null ? dependency.Range.Text : "*";
        FrogPublishedVersion published = new(
            metadata.Version.ToString(),
            FrogArchive.Integrity(archive),
            dependencies,
            metadata.FrogletVersion?.ToString(2),
            metadata.Description,
            metadata.License,
            metadata.Keywords.Count == 0 ? null : metadata.Keywords,
            Capabilities: metadata.Capabilities.Count == 0 ? null : metadata.Capabilities,
            Registries: registries.Count == 0 ? null : registries,
            OptionalCapabilities: metadata.OptionalCapabilities.Count == 0 ? null : metadata.OptionalCapabilities);
        return new FrogGitPackage(name, source, commit, archive, published) { Metadata = metadata };
    }

    private static FletPackageMetadata Metadata(byte[] archive, string name)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(FrogArchive.ReadManifestText(archive),
            $"{name}/{FletProjectManifest.DefaultFileName}");
        if (!result.IsSuccess)
        {
            throw new FrogPackageException($"The manifest of the Git package '{name}' is invalid: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        return result.Manifest!.Package;
    }

    private IFrogGitFetcher Fetcher(string name) => _fetcher ?? throw new FrogPackageException(
        $"'{name}' comes from a Git repository, and this program does not fetch Git sources: the package library " +
        "runs no git by itself.",
        "Install with the frog command, which does.");

    // ───────────────────────────── IFrogRegistry ─────────────────────────────

    public async Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
    {
        if (_packages.TryGetValue(name, out FrogGitPackage? git))
            return new FrogPackageIndex(name, [git.Published]);
        return await _inner.GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
    {
        if (_packages.TryGetValue(name, out FrogGitPackage? git) && git.Published.Version == version)
            return git.Archive;
        if (_locked.TryGetValue(name, out FletLockedLibrary? locked) && locked.Version == version &&
            FletGitSource.TryParse(locked.Source!, out FletGitSource? source, out _))
        {
            FrogGitCheckout checkout = await Fetcher(name).CheckoutAsync(source!, locked.Commit, cancellationToken)
                .ConfigureAwait(false);
            byte[] archive = FrogArchive.Pack(checkout.Directory);
            string integrity = FrogArchive.Integrity(archive);
            if (integrity != locked.Integrity)
            {
                throw new FrogPackageException(
                    $"{name} {version} checked out from {locked.Source} at commit {locked.Commit![..12]} packs to " +
                    $"{integrity[..19]}…, but {FletPackageLayout.LockFileName} pins {locked.Integrity[..19]}…. Nothing was installed.",
                    "The repository was rewritten, or frog packs differently. If you trust it, run: frog update " + name);
            }
            return archive;
        }
        return await _inner.DownloadAsync(name, version, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
        _inner.SearchAsync(query, cancellationToken);

    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default) =>
        _inner.PublishAsync(archive, token, cancellationToken);

    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature,
        CancellationToken cancellationToken = default) =>
        _inner.PublishAsync(archive, token, signature, cancellationToken);

    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature, FrogPublishedSource? source,
        CancellationToken cancellationToken = default) =>
        _inner.PublishAsync(archive, token, signature, source, cancellationToken);
}
