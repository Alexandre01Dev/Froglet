using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Projects;

/// <summary>What the extension store records for an installed <c>.frogpkg</c> extension.</summary>
public sealed record FrogExtensionRecord(
    string Id,
    string Name,
    string Publisher,
    string Version,
    string Description,
    string Source,
    string? Registry,
    string Integrity,
    bool Enabled,
    bool Trusted,
    bool GeneratorTrusted,
    string InstalledAt,
    string? Homepage = null);

/// <summary>One installed extension as loaded at startup: its record, its validated manifest (null if broken), and any warnings.</summary>
public sealed record FrogExtensionEntry(
    FrogExtensionRecord Record,
    FrogExtensionManifest? Manifest,
    IReadOnlyList<string> Warnings)
{
    public bool Usable => Manifest is not null;
}

/// <summary>The inspection of a <c>.frogpkg</c> archive before installing it (for trust confirmation).</summary>
public sealed record FrogExtensionInspection(
    FrogExtensionManifest Manifest,
    string Source,
    string? Registry,
    string Integrity,
    byte[] ArchiveBytes,
    string StagingDirectory);

/// <summary>
/// The local extension store (<c>~/.frog/extensions</c>): installs <c>.frogpkg</c> archives (from a local file or a
/// frogpkg registry), loads enabled manifests at <c>frog</c> startup, feeds <see cref="FrogProjectSchema.Contributed"/>,
/// and tracks trust confirmation without ever touching project manifests on uninstall.
/// </summary>
public static class FrogExtensions
{
    public const string StateFileName = "extensions.json";
    public const string ArchiveExtension = ".frogpkg";

    /// <summary>Where installed extensions live: <see cref="FrogPaths.Extensions"/>.</summary>
    public static string StoreDirectory => FrogPaths.Extensions;

    /// <summary>Where one extension's unpacked files live: <c>~/.frog/extensions/&lt;id&gt;</c>.</summary>
    public static string ExtensionDirectory(string id)
    {
        if (!FrogExtensionManifest.IsId(id))
            throw new FrogPackageException($"'{id}' is not a valid extension id.");
        return Path.Combine(StoreDirectory, id);
    }

    private static string StatePath => Path.Combine(StoreDirectory, StateFileName);

    /// <summary>Loads all installed extensions; a broken extension yields a warning and a null manifest rather than throwing.</summary>
    public static IReadOnlyList<FrogExtensionEntry> LoadAll(out IReadOnlyList<string> storeWarnings)
    {
        List<string> warnings = [];
        List<FrogExtensionRecord> records = ReadRecords(warnings);
        List<FrogExtensionEntry> entries = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (FrogExtensionRecord record in records)
        {
            if (!FrogExtensionManifest.IsId(record.Id) || !seen.Add(record.Id))
            {
                warnings.Add($"extension entry '{record.Id}' was ignored (invalid or duplicate id).");
                continue;
            }
            entries.Add(LoadEntry(record));
        }

        // Also discover unpacked extension folders if dropped in ~/.frog/extensions/ directly.
        if (Directory.Exists(StoreDirectory))
        {
            foreach (string folder in Directory.EnumerateDirectories(StoreDirectory).Order(StringComparer.Ordinal))
            {
                string id = Path.GetFileName(folder)!;
                if (id.StartsWith('.') || seen.Contains(id) || !FrogExtensionManifest.IsId(id))
                    continue;
                string manifestPath = Path.Combine(folder, FrogExtensionManifest.FileName);
                if (!File.Exists(manifestPath))
                    continue;
                FrogExtensionRecord discovered = new(id, id, "", "0.0.0", "", folder, null, "", Enabled: true, Trusted: false, GeneratorTrusted: false, "");
                FrogExtensionEntry entry = LoadEntry(discovered);
                if (entry.Manifest is { } loaded)
                {
                    discovered = discovered with
                    {
                        Name = loaded.Name,
                        Publisher = loaded.Publisher,
                        Version = loaded.Version,
                        Description = loaded.Description,
                        Homepage = loaded.Homepage
                    };
                    entry = entry with { Record = discovered };
                }
                entries.Add(entry);
            }
        }

        storeWarnings = warnings;
        return entries;
    }

    /// <summary>Loads enabled manifests and updates <see cref="FrogProjectSchema.Contributed"/>.</summary>
    public static IReadOnlyList<string> RefreshSchema()
    {
        IReadOnlyList<FrogExtensionEntry> entries = LoadAll(out IReadOnlyList<string> storeWarnings);
        List<string> warnings = [.. storeWarnings];
        List<FrogProjectSetting> settings = [];
        foreach (FrogExtensionEntry entry in entries)
        {
            foreach (string warning in entry.Warnings)
                warnings.Add($"{entry.Record.Id}: {warning}");
            if (entry.Record.Enabled && entry.Manifest is { } manifest)
                settings.AddRange(manifest.Settings());
        }
        FrogProjectSchema.Contributed = settings;
        return warnings;
    }

    /// <summary>All enabled extension manifests that loaded cleanly.</summary>
    public static IReadOnlyList<FrogExtensionManifest> EnabledManifests() =>
        LoadAll(out _).Where(entry => entry.Record.Enabled && entry.Manifest is not null).Select(entry => entry.Manifest!).ToList();

    /// <summary>Finds an enabled extension by id, or null.</summary>
    public static FrogExtensionEntry? FindEnabled(string id) =>
        LoadAll(out _).FirstOrDefault(entry => entry.Record.Id == id && entry.Record.Enabled && entry.Manifest is not null);

    /// <summary>Finds an installed extension entry by id, or null.</summary>
    public static FrogExtensionEntry? FindInstalled(string id) =>
        LoadAll(out _).FirstOrDefault(entry => entry.Record.Id == id);

    /// <summary>Inspects a <c>.frogpkg</c> archive bytes in a staging folder; caller must dispose/clean <see cref="FrogExtensionInspection.StagingDirectory"/> if not committed.</summary>
    public static FrogExtensionInspection InspectArchive(byte[] archiveBytes, string source, string? registry = null, string? expectedIntegrity = null)
    {
        if (archiveBytes.Length > FrogArchive.MaxArchiveBytes)
            throw new FrogPackageException($"The extension archive is larger than {FrogFormat.Bytes(FrogArchive.MaxArchiveBytes)}.");
        if (expectedIntegrity is not null && !string.Equals(FrogArchive.Integrity(archiveBytes), expectedIntegrity, StringComparison.Ordinal))
        {
            throw new FrogPackageException(
                $"The extension '{source}' is not the one that was inspected: its integrity is {FrogArchive.Integrity(archiveBytes)}, expected {expectedIntegrity}.",
                "Nothing was installed. Inspect it again and confirm what it holds.");
        }

        Directory.CreateDirectory(StoreDirectory);
        string staging = Path.Combine(StoreDirectory, ".staging-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(staging);
        try
        {
            ExtractSafely(archiveBytes, staging);
            FrogExtensionManifest manifest = FrogExtensionManifest.Load(staging);
            string integrity = FrogArchive.Integrity(archiveBytes);
            return new FrogExtensionInspection(manifest, source, registry, integrity, archiveBytes, staging);
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    /// <summary>Inspects a local <c>.frogpkg</c> file or a package downloaded from <paramref name="registry"/>.</summary>
    public static async Task<FrogExtensionInspection> InspectSourceAsync(string source, IFrogRegistry? registry, CancellationToken cancellationToken = default,
        string? expectedIntegrity = null)
    {
        if (IsLocalArchive(source))
        {
            string full = Path.GetFullPath(source);
            if (!File.Exists(full))
                throw new FrogPackageException($"Extension archive '{source}' does not exist.");
            long length = new FileInfo(full).Length;
            if (length > FrogArchive.MaxArchiveBytes)
                throw new FrogPackageException($"The extension archive is larger than {FrogFormat.Bytes(FrogArchive.MaxArchiveBytes)}.");
            byte[] bytes = await File.ReadAllBytesAsync(full, cancellationToken);
            return InspectArchive(bytes, full, registry: null, expectedIntegrity);
        }
        if (registry is null)
            throw new FrogPackageException($"'{source}' is not a local .frogpkg file and no registry is configured.");

        (string packageName, string version, FrogPublishedVersion published) = await ResolveVersionAsync(registry, source, cancellationToken);
        byte[] downloaded = await registry.DownloadAsync(packageName, version, cancellationToken);
        // As a package's archive is checked before it is unpacked (FrogInstaller): what the index says, and the publisher's signature.
        string actual = FrogArchive.Integrity(downloaded);
        if (!string.Equals(actual, published.Integrity, StringComparison.Ordinal))
        {
            throw new FrogPackageException(
                $"The integrity of {packageName} {version} does not match: the registry served {actual}, its index says {published.Integrity}.",
                "The extension may have been tampered with. Nothing was installed.");
        }
        if (published.Signature is { } signature && !FrogSignatures.Verify(signature, packageName, version, actual, out string? reason))
        {
            throw new FrogPackageException($"The registry signature of {packageName} {version} is invalid: {reason}.",
                "Nothing was installed. The extension or the registry may have been tampered with.");
        }
        return InspectArchive(downloaded, $"{packageName}@{version}", registry.Location, expectedIntegrity);
    }

    /// <summary>Commits an inspected extension into <c>~/.frog/extensions/&lt;id&gt;</c> and enables it.</summary>
    public static FrogExtensionEntry CommitInstall(FrogExtensionInspection inspection, bool trustGenerator = false)
    {
        FrogExtensionManifest manifest = inspection.Manifest;
        string destination = ExtensionDirectory(manifest.Id);
        List<FrogExtensionRecord> records = ReadRecords([]);
        FrogExtensionRecord? existing = records.FirstOrDefault(record => record.Id == manifest.Id);

        if (Directory.Exists(destination))
            Directory.Delete(destination, recursive: true);
        MoveDirectory(inspection.StagingDirectory, destination);

        // Preserve generator trust across updates only if the extension already existed, its generator was trusted, and the generator file's hash is unchanged.
        bool keepGeneratorTrust = trustGenerator;
        if (!keepGeneratorTrust && existing is { GeneratorTrusted: true } && manifest.Generator is null)
            keepGeneratorTrust = true;

        FrogExtensionRecord record = new(
            manifest.Id,
            manifest.Name,
            manifest.Publisher,
            manifest.Version,
            manifest.Description,
            inspection.Source,
            inspection.Registry,
            inspection.Integrity,
            Enabled: existing?.Enabled ?? true,
            Trusted: true,
            GeneratorTrusted: keepGeneratorTrust,
            InstalledAt: DateTimeOffset.UtcNow.ToString("O"),
            Homepage: manifest.Homepage);

        records.RemoveAll(item => item.Id == manifest.Id);
        records.Add(record);
        records.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        WriteRecords(records);
        RefreshSchema();
        return LoadEntry(record);
    }

    /// <summary>
    /// Moves a folder. Windows refuses to rename a folder whose files were just written while a scanner or an indexer still
    /// holds one: it is tried again a few times, then copied and the old one removed.
    /// </summary>
    private static void MoveDirectory(string source, string destination)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                Thread.Sleep(80 * (attempt + 1));
            }
        }
        Copy(source, destination);
        TryDeleteDirectory(source);

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
            foreach (string folder in Directory.GetDirectories(from))
                Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    public static void CleanupInspection(FrogExtensionInspection inspection) =>
        TryDeleteDirectory(inspection.StagingDirectory);

    /// <summary>Enables or disables an installed extension and refreshes <see cref="FrogProjectSchema.Contributed"/>.</summary>
    public static FrogExtensionEntry SetEnabled(string id, bool enabled)
    {
        List<FrogExtensionRecord> records = EnsureRecordFor(id);
        int index = records.FindIndex(item => item.Id == id);
        if (index < 0)
            throw new FrogPackageException($"Extension '{id}' is not installed.", "List installed extensions with: frog extension list");
        records[index] = records[index] with { Enabled = enabled };
        WriteRecords(records);
        RefreshSchema();
        return LoadEntry(records[index]);
    }

    /// <summary>Records the user's trust confirmation before running an extension's generator for the first time.</summary>
    public static void MarkGeneratorTrusted(string id)
    {
        List<FrogExtensionRecord> records = EnsureRecordFor(id);
        int index = records.FindIndex(item => item.Id == id);
        if (index < 0)
            return;
        records[index] = records[index] with { GeneratorTrusted = true };
        WriteRecords(records);
    }

    /// <summary>Removes an installed extension. Project manifests' <c>ext.&lt;id&gt; { … }</c> blocks are never modified.</summary>
    public static FrogExtensionRecord Remove(string id)
    {
        List<FrogExtensionRecord> records = ReadRecords([]);
        FrogExtensionRecord? existing = records.FirstOrDefault(item => item.Id == id);
        string folder = ExtensionDirectory(id);
        if (existing is null && !Directory.Exists(folder))
            throw new FrogPackageException($"Extension '{id}' is not installed.", "List installed extensions with: frog extension list");

        records.RemoveAll(item => item.Id == id);
        WriteRecords(records);
        TryDeleteDirectory(folder);
        RefreshSchema();
        return existing ?? new FrogExtensionRecord(id, id, "", "0.0.0", "", folder, null, "", false, false, false, "");
    }

    /// <summary>
    /// Whether <paramref name="source"/> refers to a local archive file rather than a registry package name: by how it is
    /// written (a <c>.frogpkg</c> or <c>.zip</c>, or a path), never because a file of that name happens to exist here.
    /// </summary>
    public static bool IsLocalArchive(string source) =>
        source.EndsWith(ArchiveExtension, StringComparison.OrdinalIgnoreCase) ||
        source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
        source.Contains(Path.DirectorySeparatorChar) ||
        source.Contains('/') ||
        source.Contains('\\');

    /// <summary>A raster <c>data:image/png;base64,…</c> URI for an extension image if it is a PNG, else null.</summary>
    public static string? PngDataUri(FrogExtensionManifest manifest, string? relative)
    {
        if (relative is null || !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return null;
        string full = manifest.PathOf(relative);
        if (!File.Exists(full) || FrogExtensionImages.Refusal(full) is not null)
            return null;
        return "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(full));
    }

    private static async Task<(string Package, string Version, FrogPublishedVersion Published)> ResolveVersionAsync(IFrogRegistry registry, string spec, CancellationToken cancellationToken)
    {
        int at = spec.IndexOf('@');
        string name = at < 0 ? spec.Trim() : spec[..at].Trim();
        string? wantedRange = at < 0 ? null : spec[(at + 1)..].Trim();
        if (!FletPackageMetadata.IsValidName(name))
            throw new FrogPackageException($"'{spec}' is not a package name (owner.name) or a local .frogpkg file.");
        FrogPackageIndex index = await registry.GetIndexAsync(name, cancellationToken)
            ?? throw new FrogPackageException($"Extension package '{name}' was not found in {registry.Location}.");
        List<(FrogPublishedVersion Entry, FletSemanticVersion Semver)> available = [];
        foreach (FrogPublishedVersion entry in index.Versions.Where(version => !version.Yanked))
        {
            if (FletSemanticVersion.TryParse(entry.Version, out FletSemanticVersion? parsed) && parsed is not null)
                available.Add((entry, parsed));
        }
        if (available.Count == 0)
            throw new FrogPackageException($"No un-yanked version of '{name}' is published in {registry.Location}.");
        available.Sort((a, b) => b.Semver.CompareTo(a.Semver));
        if (string.IsNullOrEmpty(wantedRange))
            return (name, available[0].Entry.Version, available[0].Entry);
        if (!FletVersionRange.TryParse(wantedRange, out FletVersionRange? range) || range is null)
            throw new FrogPackageException($"'{wantedRange}' is not a valid version range.");
        foreach ((FrogPublishedVersion entry, FletSemanticVersion semver) in available)
        {
            if (range.IsSatisfiedBy(semver))
                return (name, entry.Version, entry);
        }
        throw new FrogPackageException($"No version of '{name}' satisfies '{wantedRange}'.");
    }

    private static FrogExtensionEntry LoadEntry(FrogExtensionRecord record)
    {
        string folder = ExtensionDirectory(record.Id);
        if (!Directory.Exists(folder))
            return new FrogExtensionEntry(record, null, [$"folder '{folder}' is missing."]);
        try
        {
            FrogExtensionManifest manifest = FrogExtensionManifest.Load(folder);
            if (manifest.Id != record.Id)
                return new FrogExtensionEntry(record, null, [$"manifest id '{manifest.Id}' does not match folder '{record.Id}'."]);
            return new FrogExtensionEntry(record, manifest, manifest.Warnings);
        }
        catch (FrogPackageException exception)
        {
            return new FrogExtensionEntry(record, null, [exception.Message]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new FrogExtensionEntry(record, null, [exception.Message]);
        }
    }

    private static void ExtractSafely(byte[] archiveBytes, string destination)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)) + Path.DirectorySeparatorChar;
        using MemoryStream stream = new(archiveBytes, writable: false);
        using ZipArchive zip = new(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > FrogArchive.MaxEntries)
            throw new FrogPackageException($"The extension archive has more than {FrogArchive.MaxEntries} entries.");

        long totalBytes = 0, actualBytes = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string normalized = entry.FullName.Replace('\\', '/');
            if (normalized.EndsWith('/'))
                continue;
            string[] segments = normalized.Split('/');
            if (Path.IsPathRooted(normalized) || segments.Any(segment => segment is "" or "." or ".." || !IsPlainName(segment)))
                throw new FrogPackageException($"The extension archive holds an unsafe path '{entry.FullName}'.");
            if (!seen.Add(normalized))
                throw new FrogPackageException($"The extension archive holds a duplicate entry '{entry.FullName}'.");

            totalBytes += entry.Length;
            if (totalBytes > FrogArchive.MaxExtractedBytes)
                throw new FrogPackageException($"The extension archive exceeds {FrogFormat.Bytes(FrogArchive.MaxExtractedBytes)} unpacked.");

            string target = Path.GetFullPath(Path.Combine(destination, normalized.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(fullRoot, StringComparison.Ordinal))
                throw new FrogPackageException($"The extension archive entry '{entry.FullName}' escapes the destination folder.");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream input = entry.Open();
            using FileStream output = File.Create(target);
            byte[] buffer = new byte[81920];
            // What is written is counted, over every entry: an entry's declared length is only what the archive says.
            long copied = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                copied += read;
                actualBytes += read;
                if (copied > entry.Length || actualBytes > FrogArchive.MaxExtractedBytes)
                    throw new FrogPackageException($"The extension archive exceeds {FrogFormat.Bytes(FrogArchive.MaxExtractedBytes)} unpacked" +
                        (copied > entry.Length ? $" ('{entry.FullName}' is larger than it says)." : "."));
                output.Write(buffer, 0, read);
            }
        }
    }

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    /// <summary>
    /// Whether one part of an archive path is a name every platform keeps as it is: not a Windows device name (<c>CON</c>,
    /// <c>NUL.txt</c>), no <c>:</c> (an alternate data stream, a drive), no character Windows refuses, no trailing dot or space.
    /// </summary>
    public static bool IsPlainName(string segment)
    {
        if (segment.Length == 0 || segment.Length > 255 || segment[^1] is '.' or ' ')
            return false;
        if (segment.Any(character => char.IsControl(character) || character is ':' or '<' or '>' or '"' or '|' or '?' or '*' or '\\'))
            return false;
        int dot = segment.IndexOf('.');
        return !ReservedNames.Contains(dot < 0 ? segment : segment[..dot].TrimEnd(' '));
    }

    private static List<FrogExtensionRecord> EnsureRecordFor(string id)
    {
        List<FrogExtensionRecord> records = ReadRecords([]);
        if (records.Any(item => item.Id == id))
            return records;
        if (LoadAll(out _).FirstOrDefault(entry => entry.Record.Id == id) is { } discovered)
        {
            records.Add(discovered.Record);
            records.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        }
        return records;
    }

    private static List<FrogExtensionRecord> ReadRecords(List<string> warnings)
    {
        List<FrogExtensionRecord> records = [];
        if (!File.Exists(StatePath))
            return records;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(StatePath, Encoding.UTF8));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("extensions", out JsonElement list) ||
                list.ValueKind != JsonValueKind.Array)
            {
                warnings.Add($"{StateFileName} has an unexpected shape and was ignored.");
                return records;
            }
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                string? id = Str(item, "id");
                if (string.IsNullOrEmpty(id))
                    continue;
                records.Add(new FrogExtensionRecord(
                    id,
                    Str(item, "name") ?? id,
                    Str(item, "publisher") ?? "",
                    Str(item, "version") ?? "0.0.0",
                    Str(item, "description") ?? "",
                    Str(item, "source") ?? "",
                    Str(item, "registry"),
                    Str(item, "integrity") ?? "",
                    Bool(item, "enabled", fallback: true),
                    Bool(item, "trusted", fallback: false),
                    Bool(item, "generatorTrusted", fallback: false),
                    Str(item, "installedAt") ?? "",
                    Str(item, "homepage")));
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"{StateFileName} could not be read: {exception.Message}");
        }
        return records;
    }

    private static void WriteRecords(IReadOnlyList<FrogExtensionRecord> records)
    {
        Directory.CreateDirectory(StoreDirectory);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteStartArray("extensions");
            foreach (FrogExtensionRecord record in records)
            {
                writer.WriteStartObject();
                writer.WriteString("id", record.Id);
                writer.WriteString("name", record.Name);
                writer.WriteString("publisher", record.Publisher);
                writer.WriteString("version", record.Version);
                writer.WriteString("description", record.Description);
                writer.WriteString("source", record.Source);
                if (record.Registry is { } registry)
                    writer.WriteString("registry", registry);
                writer.WriteString("integrity", record.Integrity);
                writer.WriteBoolean("enabled", record.Enabled);
                writer.WriteBoolean("trusted", record.Trusted);
                writer.WriteBoolean("generatorTrusted", record.GeneratorTrusted);
                writer.WriteString("installedAt", record.InstalledAt);
                if (record.Homepage is { } homepage)
                    writer.WriteString("homepage", homepage);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        string temp = StatePath + ".tmp";
        File.WriteAllText(temp, Encoding.UTF8.GetString(buffer.ToArray()), new UTF8Encoding(false));
        File.Move(temp, StatePath, overwrite: true);
    }

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Bool(JsonElement element, string name, bool fallback) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
