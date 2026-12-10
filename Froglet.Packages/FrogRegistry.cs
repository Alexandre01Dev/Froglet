using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>Where package indexes come from during resolution.</summary>
public interface IFrogIndexSource
{
    /// <summary>The package's index, or null when the registry does not know it.</summary>
    Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>
/// A package registry. Two implementations speak the same model: <see cref="FrogFolderRegistry"/>
/// (a plain folder, for offline work and tests) and <see cref="FrogHttpRegistry"/> (the HTTP
/// protocol served by <see cref="FrogRegistryServer"/>).
/// </summary>
public interface IFrogRegistry : IFrogIndexSource
{
    /// <summary>A human-readable location: a URL or a folder path.</summary>
    string Location { get; }

    Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default);

    /// <summary>Publishes an archive; the registry derives name, version and dependencies from its manifest.</summary>
    Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes an archive with the publisher's signature (<see cref="FrogSignatures"/>). A registry that keeps no
    /// signatures refuses rather than publishing unsigned what was meant to be signed.
    /// </summary>
    Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature,
        CancellationToken cancellationToken = default) =>
        signature is null
            ? PublishAsync(archive, token, cancellationToken)
            : throw new FrogPackageException($"The registry {Location} does not keep signatures.",
                "Publish without a signing key (--no-sign), or to a registry that keeps them.");

    /// <summary>
    /// Publishes with the commit and tag it was made from (<see cref="FrogSources"/>). A registry that keeps no source
    /// publishes without it: it is what the page shows, not part of what is installed.
    /// </summary>
    Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature, FrogPublishedSource? source,
        CancellationToken cancellationToken = default) =>
        PublishAsync(archive, token, signature, cancellationToken);
}

public static class FrogRegistries
{
    /// <summary>
    /// Opens a registry from a URL (<c>http://</c>, <c>https://</c>) or a folder path. An HTTP registry presents the token
    /// <paramref name="tokens"/> binds to its exact address, if any (<see cref="FrogTokenSource"/>); a URL with user
    /// information, a query or a fragment is refused, so no secret travels inside an address.
    /// </summary>
    public static IFrogRegistry Open(string location, string? baseDirectory = null, FrogTokenSource? tokens = null,
        Action<string>? warn = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        if (FrogRegistryAddress.IsHttp(location))
        {
            string address = FrogRegistryAddress.NormalizeOrThrow(location);
            return new FrogHttpRegistry(new Uri(address), token: tokens?.TokenFor(address), warn: warn);
        }
        string path = location.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? new Uri(location).LocalPath
            : location;
        if (path.StartsWith('~'))
            path = Path.Combine(FrogPaths.UserHome, path.TrimStart('~', '/', '\\'));
        return new FrogFolderRegistry(Path.GetFullPath(path, baseDirectory ?? Environment.CurrentDirectory));
    }
}

/// <summary>
/// A registry stored in a folder — also the storage of the HTTP server:
/// <c>packages/&lt;name&gt;/index.json</c> and <c>packages/&lt;name&gt;/&lt;version&gt;.zip</c>.
/// Published versions are immutable; every write goes through a temporary file and a rename.
/// </summary>
public sealed class FrogFolderRegistry : IFrogRegistry
{
    private static readonly SemaphoreSlim WriteGate = new(1, 1);

    public FrogFolderRegistry(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    public string Location => Root;

    /// <summary>The clock publish times are stamped with; tests set it to publish "in the past".</summary>
    public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;

    /// <summary>
    /// <c>packages/&lt;name&gt;</c>. Callers check the name first; this checks again, after <see cref="Path.GetFullPath(string)"/>,
    /// that the folder is a direct child of <c>packages/</c>, so no name ("..", "a/../b", a rooted path) can reach
    /// outside the registry.
    /// </summary>
    internal string PackageFolder(string name)
    {
        string packages = Path.Combine(Root, "packages");
        return Contained(Path.Combine(packages, name), packages, name);
    }

    private string IndexPath(string name) => Path.Combine(PackageFolder(name), "index.json");

    /// <summary><c>packages/&lt;name&gt;/&lt;version&gt;.zip</c>, checked as <see cref="PackageFolder"/> is.</summary>
    internal string ArchivePath(string name, string version)
    {
        string folder = PackageFolder(name);
        return Contained(Path.Combine(folder, version + ".zip"), folder, $"{name} {version}");
    }

    /// <summary><paramref name="path"/>, made absolute, when it is a plain entry right inside <paramref name="parent"/>.</summary>
    private static string Contained(string path, string parent, string what)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new FrogPackageException($"'{what}' does not name a path inside the registry.", exception);
        }
        string name = Path.GetFileName(full);
        if (name.Length == 0 || name.Any(char.IsControl) ||
            !string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(parent), StringComparison.Ordinal))
        {
            throw new FrogPackageException($"'{what}' does not name a path inside the registry.");
        }
        return full;
    }

    public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name))
            return Task.FromResult<FrogPackageIndex?>(null);
        string path = IndexPath(name);
        if (!File.Exists(path))
            return Task.FromResult<FrogPackageIndex?>(null);
        try
        {
            return Task.FromResult<FrogPackageIndex?>(FrogJson.ReadIndex(File.ReadAllBytes(path)));
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new FrogPackageException($"The index of package '{name}' is unreadable in {Root}.", exception);
        }
    }

    public Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            throw new FrogPackageException($"Invalid package '{name}@{version}'.");
        string path = ArchivePath(name, version);
        if (!File.Exists(path))
            throw new FrogPackageException($"The archive of {name} {version} is not in {Root}.");
        return Task.FromResult(File.ReadAllBytes(path));
    }

    public Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        string packages = Path.Combine(Root, "packages");
        if (!Directory.Exists(packages))
            return Task.FromResult<IReadOnlyList<FrogSearchHit>>([]);

        string needle = Fold(query.Trim());
        List<(int Score, FrogSearchHit Hit)> matches = [];
        foreach (string folder in Directory.EnumerateDirectories(packages))
        {
            string indexPath = Path.Combine(folder, "index.json");
            if (!File.Exists(indexPath))
                continue;
            FrogPackageIndex index;
            try
            {
                index = FrogJson.ReadIndex(File.ReadAllBytes(indexPath));
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FrogPackageException)
            {
                continue;
            }
            FrogPublishedVersion? latest = index.Latest;
            if (latest is null)
                continue;
            int score = Score(needle, index.Name, latest);
            if (score > 0)
            {
                matches.Add((score, new FrogSearchHit(index.Name, latest.Version, latest.Description, latest.Keywords,
                    index.Versions.Count, latest.RequiredCapabilities,
                    latest.Commands is { Count: > 0 } commands ? commands.Select(command => command.Name).ToArray() : null, latest.Kind)));
            }
        }

        IReadOnlyList<FrogSearchHit> hits = matches
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Hit.Name, StringComparer.Ordinal)
            .Select(match => match.Hit)
            .Take(50)
            .ToArray();
        return Task.FromResult(hits);
    }

    private static int Score(string needle, string name, FrogPublishedVersion latest)
    {
        if (needle.Length == 0)
            return 1;
        string folded = Fold(name);
        if (folded == needle) return 100;
        if (folded.StartsWith(needle, StringComparison.Ordinal)) return 80;
        if (folded.Contains(needle, StringComparison.Ordinal)) return 60;
        if (latest.Keywords?.Any(keyword => Fold(keyword) == needle) == true) return 50;
        if (latest.Keywords?.Any(keyword => Fold(keyword).Contains(needle, StringComparison.Ordinal)) == true) return 40;
        if (latest.Description is not null && Fold(latest.Description).Contains(needle, StringComparison.Ordinal)) return 20;
        return 0;
    }

    /// <summary>Case- and accent-insensitive folding, so "meteo" finds "Météo".</summary>
    internal static string Fold(string text) => FrogText.Fold(text);

    /// <summary>Publishes from this machine: a folder registry has no tokens, so the publisher is anonymous.</summary>
    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default) =>
        PublishAsAsync(archive, publisher: null, cancellationToken: cancellationToken);

    /// <summary>Publishes from this machine with a signature, which is checked before anything is written.</summary>
    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature,
        CancellationToken cancellationToken = default) =>
        PublishAsAsync(archive, publisher: null, signature, cancellationToken);

    /// <summary>Publishes from this machine with a signature and the source it was made from, kept in the index.</summary>
    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, FrogSignature? signature, FrogPublishedSource? source,
        CancellationToken cancellationToken = default) =>
        PublishAsAsync(archive, publisher: null, signature, cancellationToken, source);

    /// <summary>
    /// Publishes <paramref name="archive"/> on behalf of <paramref name="publisher"/> — the owner of the token the
    /// server checked, or null for an anonymous publish (a folder, or a server without tokens). A new name is
    /// owned by its first publisher; only owners publish later versions; and a new name confusable with someone
    /// else's package (<see cref="FrogNames.AreConfusable"/>) is refused. Anonymous publishers are all one
    /// owner: on an open registry anyone may publish any version anyway, so neither rule can mean more there.
    /// </summary>
    public async Task<FrogPublishedVersion> PublishAsAsync(byte[] archive, string? publisher,
        FrogSignature? signature = null, CancellationToken cancellationToken = default, FrogPublishedSource? source = null)
    {
        FrogPublishedVersion published = Describe(archive, out string name) with { Publisher = publisher, PublishedAt = Clock(), Source = source };
        if (published.IsPack)
            await FrogPackRules.CheckMembersAsync(name, published, this, cancellationToken).ConfigureAwait(false);
        if (signature is not null)
        {
            if (!FrogSignatures.Verify(signature, name, published.Version, published.Integrity, out string? reason))
                throw new FrogPublishForbiddenException($"The signature of {name} {published.Version} is invalid: {reason}.");
            published = published with { Signature = signature };
        }
        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FrogPackageIndex? index = await GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
            if (index?.Find(published.Version) is not null)
            {
                throw new FrogPublishConflictException(
                    $"{name} {published.Version} is already published: a published version never changes.",
                    $"Raise the version in {FletProjectManifest.DefaultFileName}, then publish again.");
            }

            if (index?.MovedTo is { } moved)
            {
                throw new FrogPublishForbiddenException($"'{name}' moved to '{moved}': publish its new versions there.",
                    $"Write 'name {moved}' in the manifest (frog migrate --owner does it).");
            }

            if (index is { Owners.Count: > 0 } && (publisher is null || !index.Owners.Contains(publisher, StringComparer.Ordinal)))
            {
                throw new FrogPublishForbiddenException(
                    $"'{name}' belongs to {string.Join(", ", index.Owners)}: only its owners publish new versions.",
                    "Publish under another name, or ask an owner of the package.");
            }

            // With tokens, an owner.name package is published by its owner only (a self-hosted registry has accounts,
            // not organisations): 'alice' publishes alice.*.
            if (publisher is not null && FletPackageNaming.OwnerOf(name) is { } owner && owner != publisher)
            {
                throw new FrogPublishForbiddenException(
                    $"'{name}' is published under '{owner}', and this token belongs to '{publisher}'.",
                    $"Name the package {publisher}.{FletPackageNaming.ShortName(name)}, or publish with a token of '{owner}'.");
            }

            if (index is null)
            {
                foreach (FrogPackageIndex other in AllIndexes())
                {
                    if (!FrogNames.AreConfusable(name, other.Name) || IsSameOwner(publisher, other))
                        continue;
                    throw new FrogPublishForbiddenException(
                        $"'{name}' is too close to the existing package '{other.Name}', which belongs to someone else: " +
                        "a reader could take one for the other.",
                        "Choose a name that differs by more than one letter.");
                }
            }

            Directory.CreateDirectory(PackageFolder(name));
            WriteAtomically(ArchivePath(name, published.Version), archive);
            List<FrogPublishedVersion> versions = [.. index?.Versions ?? [], published];
            versions.Sort((left, right) => left.SemanticVersion.CompareTo(right.SemanticVersion));
            IReadOnlyList<string>? owners = index?.Owners ?? (publisher is null ? null : [publisher]);
            WriteAtomically(IndexPath(name), FrogJson.Serialize(new FrogPackageIndex(name, versions, owners)));
            return published;
        }
        finally
        {
            WriteGate.Release();
        }
    }

    /// <summary>
    /// Makes <paramref name="name"/> an old name of <paramref name="target"/> (an existing <c>owner.name</c> package that
    /// has not moved itself): its index gains <see cref="FrogPackageIndex.MovedTo"/>, its versions stay for frogs from
    /// before owners, and nothing more is published under it.
    /// </summary>
    public async Task MoveAsync(string name, string target, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageNaming.IsQualified(target) || name == target)
            throw new FrogPackageException($"'{name}' can only move to a different owner.name package.");
        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FrogPackageIndex moved = await GetIndexAsync(target, cancellationToken).ConfigureAwait(false) ??
                throw new FrogPackageException($"'{target}' is not in {Root}: publish it before moving '{name}' to it.");
            if (moved.MovedTo is not null)
                throw new FrogPackageException($"'{target}' itself moved to '{moved.MovedTo}'.");
            FrogPackageIndex index = await GetIndexAsync(name, cancellationToken).ConfigureAwait(false) ?? new FrogPackageIndex(name, []);
            Directory.CreateDirectory(PackageFolder(name));
            WriteAtomically(IndexPath(name), FrogJson.Serialize(index with { MovedTo = target }));
        }
        finally
        {
            WriteGate.Release();
        }
    }

    private static bool IsSameOwner(string? publisher, FrogPackageIndex other) =>
        other.Owners is not { Count: > 0 } owners
            ? publisher is null
            : publisher is not null && owners.Contains(publisher, StringComparer.Ordinal);

    private IEnumerable<FrogPackageIndex> AllIndexes()
    {
        string packages = Path.Combine(Root, "packages");
        if (!Directory.Exists(packages))
            yield break;
        foreach (string folder in Directory.EnumerateDirectories(packages))
        {
            string indexPath = Path.Combine(folder, "index.json");
            if (!File.Exists(indexPath))
                continue;
            FrogPackageIndex? index;
            try
            {
                index = FrogJson.ReadIndex(File.ReadAllBytes(indexPath));
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FrogPackageException)
            {
                continue;
            }
            yield return index;
        }
    }

    /// <summary>
    /// Reads and validates the manifest inside an archive and describes the version it publishes.
    /// Shared by every registry so a folder and a server accept exactly the same archives. The AI skills are reviewed
    /// here too (<see cref="FrogAiSkills.Review"/>): a refused one refuses the archive, and the version lists each skill
    /// with its hash and how many findings were flagged. <paramref name="registryUrls"/> are hosts a skill may link to
    /// besides the package's own (the registry's public address).
    /// </summary>
    public static FrogPublishedVersion Describe(byte[] archive, out string name, IEnumerable<string?>? registryUrls = null)
    {
        string text = FrogArchive.ReadManifestText(archive);
        IReadOnlyList<string> entries = FrogArchive.ListEntries(archive);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        if (!result.IsSuccess)
        {
            throw new FrogPackageException("The package manifest is invalid: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }

        FletPackageMetadata package = result.Manifest!.Package;
        if (package.Name is null || package.Version is null)
            throw new FrogPackageException($"A published package must declare 'name' and 'version' in {FletProjectManifest.DefaultFileName}.");
        name = package.Name;
        FrogPublishRules.Validate(package, entries);
        FrogPublishRules.ValidateCommands(package, archive, FrogPackageSources.Prefix(result.Manifest));
        IReadOnlyList<FrogAiReviewedSkill> skills = FrogAiSkills.Review(archive, package, registryUrls);
        return new FrogPublishedVersion(
            package.Version.ToString(),
            FrogArchive.Integrity(archive),
            package.Dependencies.ToDictionary(dependency => dependency.Name, dependency => dependency.Range.Text,
                StringComparer.Ordinal),
            package.FrogletVersion?.ToString(2),
            package.Description,
            package.License,
            package.Keywords.Count == 0 ? null : package.Keywords,
            package.NativeLibraries.Count == 0
                ? null
                : package.NativeLibraries.Select(library => library.Platform).Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal).ToArray(),
            archive.LongLength,
            // Stamped here, never read from the archive: the cooldown trusts the registry's clock, not the publisher.
            DateTimeOffset.UtcNow,
            Capabilities: package.Capabilities.Count == 0 ? null : package.Capabilities,
            OptionalCapabilities: package.OptionalCapabilities.Count == 0 ? null : package.OptionalCapabilities,
            Upstream: package.Upstreams.Count == 0
                ? null
                : package.Upstreams.Select(upstream => new FrogUpstream(upstream.Url, upstream.Version)).ToArray(),
            Registries: FrogPublishRules.DependencyRegistries(package),
            Commands: package.Commands.Count == 0
                ? null
                : package.Commands.Select(command => new FrogPublishedCommand(command.Name, command.Description)).ToArray(),
            Sandbox: package.Sandbox.IsEmpty
                ? null
                : FletCommandSandbox.Keys.Where(key => package.Sandbox.Get(key).Count > 0)
                    .ToDictionary(key => key, key => package.Sandbox.Get(key), StringComparer.Ordinal),
            Kind: package.IsPack ? FrogPublishedVersion.PackKind : null)
        {
            Repository = package.Repository,
            Homepage = package.Homepage,
            Ai = skills.Count == 0
                ? null
                : skills.Select(skill => new FrogPublishedSkill(skill.Skill.Name, skill.Skill.Origin, skill.Skill.Sha256, skill.Review.FlaggedCount)).ToArray(),
        };
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }
}
