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
}

public static class FrogRegistries
{
    /// <summary>Opens a registry from a URL (<c>http://</c>, <c>https://</c>) or a folder path.</summary>
    public static IFrogRegistry Open(string location, string? baseDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        if (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            location.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new FrogHttpRegistry(new Uri(location));
        string path = location.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? new Uri(location).LocalPath
            : location;
        if (path.StartsWith('~'))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.TrimStart('~', '/', '\\'));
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

    private string PackageFolder(string name) => Path.Combine(Root, "packages", name);

    private string IndexPath(string name) => Path.Combine(PackageFolder(name), "index.json");

    private string ArchivePath(string name, string version) => Path.Combine(PackageFolder(name), version + ".zip");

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
            throw new FrogPackageException($"L'index du paquet « {name} » est illisible dans {Root}.", exception);
        }
    }

    public Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            throw new FrogPackageException($"Paquet invalide « {name}@{version} ».");
        string path = ArchivePath(name, version);
        if (!File.Exists(path))
            throw new FrogPackageException($"L'archive de {name} {version} est introuvable dans {Root}.");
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
            catch (System.Text.Json.JsonException)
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
                    index.Versions.Count)));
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

    /// <summary>Case- and accent-insensitive folding, so « meteo » finds « Météo ».</summary>
    internal static string Fold(string text)
    {
        string decomposed = text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        System.Text.StringBuilder builder = new(decomposed.Length);
        foreach (char character in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) !=
                System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }
        return builder.ToString();
    }

    public async Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default)
    {
        FrogPublishedVersion published = Describe(archive, out string name);
        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FrogPackageIndex? index = await GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
            if (index?.Find(published.Version) is not null)
            {
                throw new FrogPublishConflictException(
                    $"{name} {published.Version} est déjà publié : une version publiée ne change plus.",
                    "Augmentez la version dans froglet.fletproj (ligne « version »), puis republiez.");
            }

            Directory.CreateDirectory(PackageFolder(name));
            WriteAtomically(ArchivePath(name, published.Version), archive);
            List<FrogPublishedVersion> versions = [.. index?.Versions ?? [], published];
            versions.Sort((left, right) => left.SemanticVersion.CompareTo(right.SemanticVersion));
            WriteAtomically(IndexPath(name), FrogJson.Serialize(new FrogPackageIndex(name, versions)));
            return published;
        }
        finally
        {
            WriteGate.Release();
        }
    }

    /// <summary>
    /// Reads and validates the manifest inside an archive and describes the version it publishes.
    /// Shared by every registry so a folder and a server accept exactly the same archives.
    /// </summary>
    public static FrogPublishedVersion Describe(byte[] archive, out string name)
    {
        string text = FrogArchive.ReadManifestText(archive);
        FrogArchive.ListEntries(archive);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        if (!result.IsSuccess)
        {
            throw new FrogPackageException("Le manifeste du paquet est invalide : " +
                string.Join(" ; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }

        FletPackageMetadata package = result.Manifest!.Package;
        if (package.Name is null || package.Version is null)
            throw new FrogPackageException("Un paquet publié doit déclarer « name » et « version » dans froglet.fletproj.");
        name = package.Name;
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
            DateTimeOffset.UtcNow);
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }
}
