using System.Diagnostics;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>The stages of an install, in order; the CLI weighs them into one progress bar.</summary>
public enum FrogPhase
{
    Resolve,
    Download,
    Install
}

/// <summary>Receives progress from long operations. Implementations must be thread-safe.</summary>
public interface IFrogProgress
{
    /// <param name="phase">The current stage.</param>
    /// <param name="fraction">Progress inside the stage, from 0 to 1.</param>
    /// <param name="detail">What is happening right now, in French (a package name, a size…).</param>
    void Report(FrogPhase phase, double fraction, string detail);
}

/// <summary>What one install should do.</summary>
public sealed class FrogInstallRequest
{
    public required FrogProject Project { get; init; }

    public required IFrogRegistry Registry { get; init; }

    public required FrogCache Cache { get; init; }

    /// <summary>Refuse to change <c>frog.lock</c> (for CI): an outdated lock is an error.</summary>
    public bool Frozen { get; init; }

    /// <summary>
    /// Packages to re-resolve to their newest allowed version: null keeps every locked version that
    /// still fits, an empty set updates everything, otherwise only the named packages move.
    /// </summary>
    public IReadOnlyCollection<string>? Update { get; init; }

    public IFrogProgress? Progress { get; init; }
}

/// <summary>A package whose installed version changed: <see cref="From"/> is null when added, <see cref="To"/> when removed.</summary>
public sealed record FrogInstallChange(string Name, string? From, string? To);

public sealed record FrogInstallReport(
    FletDependencyLock Lock,
    IReadOnlyList<FrogInstallChange> Changes,
    int Unchanged,
    int Downloaded,
    long DownloadedBytes,
    bool Resolved,
    bool LockWritten,
    IReadOnlyList<string> Warnings,
    TimeSpan Elapsed);

/// <summary>
/// Brings <c>frog.lock</c> and <c>.frog/packages</c> in line with the manifest: resolve when the lock
/// no longer fits (preferring locked versions), fetch each archive through the content-addressed
/// cache, verify its SHA-256 against the lock, unpack it, remove what is no longer needed, and write
/// the lock last — so an interrupted install never leaves a lock describing packages that are not there.
/// </summary>
public static class FrogInstaller
{
    private const string StateFileName = "state.json";

    public static async Task<FrogInstallReport> InstallAsync(FrogInstallRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Stopwatch clock = Stopwatch.StartNew();
        FrogProject project = request.Project;
        IReadOnlyList<FletProjectDependency> roots = project.Manifest.Dependencies;
        FletDependencyLock? current = project.ReadLock();
        List<string> warnings = [];

        bool mustResolve = current is null || !current.MatchesManifest(roots) || request.Update is not null;
        FletDependencyLock target;
        if (mustResolve)
        {
            Dictionary<string, string> preferred = new(StringComparer.Ordinal);
            if (current is not null && request.Update is not { Count: 0 })
            {
                foreach (FletLockedLibrary locked in current.Packages)
                {
                    if (request.Update?.Contains(locked.Name) != true)
                        preferred[locked.Name] = locked.Version;
                }
            }

            request.Progress?.Report(FrogPhase.Resolve, 0, "lecture du registre");
            FrogResolution resolution = await FrogResolver.ResolveAsync(roots, request.Registry, new FrogResolveOptions
            {
                Preferred = preferred,
                IndexRead = (read, known, name) =>
                    request.Progress?.Report(FrogPhase.Resolve, Math.Min(0.95, read / (double)Math.Max(known + 1, 2)), name)
            }, cancellationToken).ConfigureAwait(false);
            target = resolution.ToLock();
            request.Progress?.Report(FrogPhase.Resolve, 1, FrogFormat.Count(target.Packages.Count, "paquet", "paquets"));
        }
        else
        {
            target = current!;
            request.Progress?.Report(FrogPhase.Resolve, 1, "verrou à jour");
        }

        byte[] targetBytes = target.ToBytes();
        bool lockChanges = current is null || !targetBytes.AsSpan().SequenceEqual(current.ToBytes());
        if (request.Frozen && lockChanges)
        {
            throw new FrogPackageException(
                current is null
                    ? $"Aucun {FletPackageLayout.LockFileName} alors que --frozen l'exige."
                    : $"{FletPackageLayout.LockFileName} n'est plus à jour avec froglet.fletproj, et --frozen interdit de le modifier.",
                "Lancez « frog install » sans --frozen, puis versionnez le nouveau verrou.");
        }

        Dictionary<string, string> state = ReadState(project);
        List<FletLockedLibrary> toInstall = target.Packages
            .Where(package => !state.TryGetValue(package.Name, out string? integrity) || integrity != package.Integrity ||
                              !File.Exists(Path.Combine(FletPackageLayout.PackageDirectory(project.Directory, package.Name),
                                  FletProjectManifest.DefaultFileName)))
            .ToList();

        // Download (or take from the cache) everything first: nothing is unpacked until every
        // archive is present and verified.
        Dictionary<string, byte[]> archives = new(StringComparer.Ordinal);
        int downloaded = 0;
        long downloadedBytes = 0;
        for (int index = 0; index < toInstall.Count; index++)
        {
            FletLockedLibrary package = toInstall[index];
            request.Progress?.Report(FrogPhase.Download, index / (double)toInstall.Count, $"{package.Name} {package.Version}");
            if (!request.Cache.TryRead(package.Integrity, out byte[] archive))
            {
                archive = await request.Registry.DownloadAsync(package.Name, package.Version, cancellationToken).ConfigureAwait(false);
                string actual = FrogArchive.Integrity(archive);
                if (actual != package.Integrity)
                {
                    throw new FrogPackageException(
                        $"L'empreinte de {package.Name} {package.Version} ne correspond pas : le registre a servi " +
                        $"{actual[..19]}…, le verrou attend {package.Integrity[..19]}….",
                        "Le paquet a peut-être été altéré. Si vous faites confiance au registre, lancez : frog update " + package.Name);
                }
                request.Cache.Write(package.Integrity, archive);
                downloaded++;
                downloadedBytes += archive.LongLength;
            }
            archives[package.Name] = archive;
        }
        request.Progress?.Report(FrogPhase.Download, 1, FrogFormat.Bytes(downloadedBytes));

        Directory.CreateDirectory(project.PackagesDirectory);
        for (int index = 0; index < toInstall.Count; index++)
        {
            FletLockedLibrary package = toInstall[index];
            request.Progress?.Report(FrogPhase.Install, index / (double)Math.Max(1, toInstall.Count), package.Name);
            string folder = FletPackageLayout.PackageDirectory(project.Directory, package.Name);
            FrogArchive.ExtractTo(archives[package.Name], folder);
            VerifyExtracted(folder, package);
            state[package.Name] = package.Integrity;
        }

        // Remove packages the new graph no longer contains.
        HashSet<string> wanted = target.Packages.Select(package => package.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string folder in Directory.EnumerateDirectories(project.PackagesDirectory))
        {
            string name = Path.GetFileName(folder);
            if (wanted.Contains(name) || name.StartsWith('.'))
                continue;
            Directory.Delete(folder, recursive: true);
            state.Remove(name);
        }
        foreach (string stale in state.Keys.Where(name => !wanted.Contains(name)).ToArray())
            state.Remove(stale);

        WriteState(project, state);
        if (lockChanges)
            WriteAtomically(project.LockPath, targetBytes);
        request.Progress?.Report(FrogPhase.Install, 1, "terminé");

        foreach (FletLockedLibrary package in target.Packages)
            warnings.AddRange(NativeWarnings(project, package));

        List<FrogInstallChange> changes = Diff(current, target);
        return new FrogInstallReport(
            target,
            changes,
            target.Packages.Count - changes.Count(change => change.To is not null),
            downloaded,
            downloadedBytes,
            mustResolve,
            lockChanges,
            warnings,
            clock.Elapsed);
    }

    private static void VerifyExtracted(string folder, FletLockedLibrary package)
    {
        string manifestPath = Path.Combine(folder, FletProjectManifest.DefaultFileName);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(
            File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : "", manifestPath);
        FletPackageMetadata? metadata = result.Manifest?.Package;
        if (metadata?.Name != package.Name || metadata.Version?.ToString() != package.Version)
        {
            Directory.Delete(folder, recursive: true);
            throw new FrogPackageException(
                $"L'archive de {package.Name} {package.Version} déclare {metadata?.Name ?? "?"} {metadata?.Version?.ToString() ?? "?"}.");
        }
    }

    private static IEnumerable<string> NativeWarnings(FrogProject project, FletLockedLibrary package)
    {
        string folder = FletPackageLayout.PackageDirectory(project.Directory, package.Name);
        string manifestPath = Path.Combine(folder, FletProjectManifest.DefaultFileName);
        if (!File.Exists(manifestPath))
            yield break;
        FletPackageMetadata? metadata = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath)
            .Manifest?.Package;
        if (metadata is null || metadata.NativeLibraries.Count == 0)
            yield break;
        string platform = FletNativeLibrary.CurrentPlatform;
        foreach (IGrouping<string, FletNativeLibrary> library in metadata.NativeLibraries.GroupBy(library => library.Name))
        {
            FletNativeLibrary? here = library.FirstOrDefault(entry => entry.Platform == platform);
            if (here is null)
            {
                yield return $"{package.Name} ne fournit pas la bibliothèque native « {library.Key} » pour {platform} " +
                    $"(seulement {string.Join(", ", library.Select(entry => entry.Platform))}).";
            }
            else if (!File.Exists(Path.Combine(folder, here.Path)))
            {
                yield return $"{package.Name} déclare « {here.Path} » pour {platform}, mais le fichier est absent du paquet.";
            }
        }
    }

    private static List<FrogInstallChange> Diff(FletDependencyLock? before, FletDependencyLock after)
    {
        Dictionary<string, string> old = before?.Packages.ToDictionary(p => p.Name, p => p.Version, StringComparer.Ordinal) ??
            new Dictionary<string, string>(StringComparer.Ordinal);
        List<FrogInstallChange> changes = [];
        foreach (FletLockedLibrary package in after.Packages)
        {
            if (!old.TryGetValue(package.Name, out string? version))
                changes.Add(new FrogInstallChange(package.Name, null, package.Version));
            else if (version != package.Version)
                changes.Add(new FrogInstallChange(package.Name, version, package.Version));
            old.Remove(package.Name);
        }
        foreach ((string name, string version) in old.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            changes.Add(new FrogInstallChange(name, version, null));
        return changes.OrderBy(change => change.Name, StringComparer.Ordinal).ToList();
    }

    private static string StatePath(FrogProject project) =>
        Path.Combine(project.Directory, FletPackageLayout.StateDirectory, StateFileName);

    private static Dictionary<string, string> ReadState(FrogProject project)
    {
        string path = StatePath(project);
        if (!File.Exists(path))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            Dictionary<string, string>? state = JsonSerializer.Deserialize(File.ReadAllBytes(path),
                FrogJsonContext.Default.DictionaryStringString);
            return state is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(state, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // A damaged state only costs a re-extraction.
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static void WriteState(FrogProject project, Dictionary<string, string> state)
    {
        string path = StatePath(project);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SortedDictionary<string, string> sorted = new(state, StringComparer.Ordinal);
        WriteAtomically(path, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>(sorted),
            FrogJsonContext.Default.DictionaryStringString));
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>Packs and publishes the project as a library package.</summary>
public static class FrogPublisher
{
    /// <summary>The archive a publish would send, and what is in it.</summary>
    public sealed record FrogPackPreview(
        string Name,
        string Version,
        byte[] Archive,
        string Integrity,
        IReadOnlyList<string> Files,
        IReadOnlyList<string> Warnings);

    /// <summary>Validates the project as a library and packs it, without publishing.</summary>
    public static FrogPackPreview Pack(FrogProject project)
    {
        FletPackageMetadata package = project.Package;
        if (package.Name is null || package.Version is null)
        {
            throw new FrogPackageException(
                "Ce projet n'est pas encore une bibliothèque : il lui faut « name » et « version » dans froglet.fletproj.",
                "Ajoutez par exemple les lignes « name mon_paquet » et « version 0.1.0 ».");
        }

        bool rootModule = File.Exists(Path.Combine(project.Directory, package.Name + ".flet"));
        bool rootFolder = Directory.Exists(Path.Combine(project.Directory, package.Name));
        if (!rootModule && !rootFolder)
        {
            throw new FrogPackageException(
                $"Un paquet « {package.Name} » expose ses modules sous son nom : il faut {package.Name}.flet " +
                $"ou un dossier {package.Name}/ à la racine du projet.",
                $"Les utilisateurs écriront « import {package.Name}.{{…}} » : créez {package.Name}.flet avec vos exports.");
        }

        List<string> warnings = [];
        if (package.FrogletVersion is null)
            warnings.Add("Aucune ligne « froglet » : ajoutez par exemple « froglet 0.1 » pour annoncer la version du langage visée.");
        if (package.Description is null)
            warnings.Add("Aucune « description » : elle s'affiche dans frog search.");
        if (package.License is null)
            warnings.Add("Aucune « license » : précisez-la pour que d'autres puissent réutiliser le paquet.");
        foreach (FletNativeLibrary native in package.NativeLibraries)
        {
            if (!File.Exists(Path.Combine(project.Directory, native.Path)))
                warnings.Add($"La bibliothèque native « {native.Path} » ({native.Platform}) est déclarée mais absente.");
        }

        byte[] archive = FrogArchive.Pack(project.Directory);
        return new FrogPackPreview(package.Name, package.Version.ToString(), archive, FrogArchive.Integrity(archive),
            FrogArchive.ListEntries(archive), warnings);
    }

    public static Task<FrogPublishedVersion> PublishAsync(
        FrogPackPreview preview, IFrogRegistry registry, string? token, CancellationToken cancellationToken = default) =>
        registry.PublishAsync(preview.Archive, token, cancellationToken);
}
