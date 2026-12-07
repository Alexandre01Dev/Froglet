using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// The package archive: a zip of the package folder with <c>project.pad</c> at its root.
/// Packing is deterministic — entries sorted ordinally, fixed timestamps, no directory entries — so
/// the same tree always yields the same bytes and therefore the same integrity hash. Extraction
/// treats the archive as hostile: no absolute or escaping paths, no duplicates, bounded size.
/// </summary>
public static class FrogArchive
{
    public const long MaxArchiveBytes = 50L * 1024 * 1024;
    public const long MaxExtractedBytes = 200L * 1024 * 1024;
    public const int MaxEntries = 10_000;

    private static readonly DateTimeOffset FixedTimestamp = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Folders and files that never belong in a package.</summary>
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.Ordinal)
    {
        ".frog", ".git", ".hg", ".svn", ".idea", ".vs", ".vscode", "bin", "obj", "node_modules",
        FletPackageLayout.LockFileName, ".DS_Store", "Thumbs.db"
    };

    /// <summary>The files <see cref="Pack(string)"/> would include, as sorted '/'-separated relative paths.</summary>
    public static IReadOnlyList<string> ListFiles(string packageDirectory)
    {
        string root = Path.GetFullPath(packageDirectory);
        List<string> files = [];
        Walk(root, "");
        files.Sort(StringComparer.Ordinal);
        return files;

        void Walk(string directory, string prefix)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                string name = Path.GetFileName(entry);
                if (ExcludedNames.Contains(name) || (name.StartsWith('.') && name != ".frogignore"))
                    continue;
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                string relative = prefix.Length == 0 ? name : prefix + "/" + name;
                // cargo's build output next to a crate's Cargo.toml is never part of a package.
                if ((attributes & FileAttributes.Directory) != 0 && name == "target" &&
                    File.Exists(Path.Combine(directory, "Cargo.toml")))
                    continue;
                if ((attributes & FileAttributes.Directory) != 0)
                    Walk(entry, relative);
                else if (!relative.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    files.Add(relative);
            }
        }
    }

    /// <summary>Packs a package folder. The folder must contain its manifest (<c>project.pad</c>, or the legacy name).</summary>
    public static byte[] Pack(string packageDirectory) => Pack(packageDirectory, null);

    /// <summary>
    /// Packs a package folder with <paramref name="generated"/> files added (or replacing the folder's own at the same
    /// path): the documentation package <c>frog publish</c> builds (<see cref="FrogDocPackage.Build"/>). Still
    /// deterministic: every entry, generated or not, in ordinal order with the fixed timestamp.
    /// </summary>
    public static byte[] Pack(string packageDirectory, IReadOnlyDictionary<string, byte[]>? generated)
    {
        string root = Path.GetFullPath(packageDirectory);
        if (!FletProjectManifest.ExistsIn(root))
            throw new FrogPackageException($"No {FletProjectManifest.DefaultFileName} in '{root}'.");
        if (File.Exists(Path.Combine(root, FletProjectManifest.DefaultFileName)) &&
            File.Exists(Path.Combine(root, FletProjectManifest.LegacyFileName)))
        {
            throw new FrogPackageException(
                $"'{root}' holds both {FletProjectManifest.DefaultFileName} and {FletProjectManifest.LegacyFileName}.",
                $"Delete {FletProjectManifest.LegacyFileName}: {FletProjectManifest.DefaultFileName} is the one read.");
        }

        SortedSet<string> files = new(ListFiles(root), StringComparer.Ordinal);
        foreach (string path in generated?.Keys ?? [])
            files.Add(path);
        if (files.Count > MaxEntries)
            throw new FrogPackageException($"The package has too many files ({files.Count}, at most {MaxEntries}).");

        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string relative in files)
            {
                ZipArchiveEntry entry = zip.CreateEntry(relative, CompressionLevel.Optimal);
                entry.LastWriteTime = FixedTimestamp;
                using Stream output = entry.Open();
                if (generated is not null && generated.TryGetValue(relative, out byte[]? content))
                {
                    output.Write(content);
                    continue;
                }
                using FileStream input = File.OpenRead(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                input.CopyTo(output);
            }
        }

        if (stream.Length > MaxArchiveBytes)
            throw new FrogPackageException(
                $"The archive is {FrogFormat.Bytes(stream.Length)}, over the {FrogFormat.Bytes(MaxArchiveBytes)} limit.");
        return stream.ToArray();
    }

    /// <summary>The integrity string of archive bytes: <c>sha256:&lt;hex&gt;</c>.</summary>
    public static string Integrity(ReadOnlySpan<byte> archive) =>
        FletDependencyLock.FormatIntegrity(SHA256.HashData(archive));

    /// <summary>The largest manifest an archive may carry.</summary>
    public const int MaxManifestBytes = 1024 * 1024;

    /// <summary>
    /// The path of an archive's manifest among its entries: <see cref="FletProjectManifest.DefaultFileName"/> at the root,
    /// else <see cref="FletProjectManifest.LegacyFileName"/> (a package packed before the rename); an archive holding
    /// both, or neither, is refused.
    /// </summary>
    public static string ManifestEntryName(IEnumerable<string> entryNames)
    {
        bool current = false, legacy = false;
        foreach (string name in entryNames)
        {
            current |= string.Equals(name, FletProjectManifest.DefaultFileName, StringComparison.Ordinal);
            legacy |= string.Equals(name, FletProjectManifest.LegacyFileName, StringComparison.Ordinal);
        }
        if (current && legacy)
        {
            throw new FrogPackageException(
                $"The archive holds both {FletProjectManifest.DefaultFileName} and {FletProjectManifest.LegacyFileName}: a package has one manifest.");
        }
        if (!current && !legacy)
            throw new FrogPackageException($"The archive has no {FletProjectManifest.DefaultFileName} at its root.");
        return current ? FletProjectManifest.DefaultFileName : FletProjectManifest.LegacyFileName;
    }

    /// <summary>Reads the root manifest of an archive (<see cref="ManifestEntryName"/>).</summary>
    public static string ReadManifestText(byte[] archive)
    {
        using ZipArchive zip = Open(archive);
        ZipArchiveEntry entry = zip.GetEntry(ManifestEntryName(zip.Entries.Select(item => item.FullName)))!;
        if (entry.Length > MaxManifestBytes)
            throw new FrogPackageException("The archive's manifest is abnormally large.");
        return ReadText(entry, MaxManifestBytes);
    }

    /// <summary>Reads one text entry of an archive (a crate's <c>Cargo.lock</c>…), or null when there is none.</summary>
    public static string? TryReadEntryText(byte[] archive, string path, long limit = MaxManifestBytes)
    {
        using ZipArchive zip = Open(archive);
        ZipArchiveEntry? entry = zip.GetEntry(path);
        if (entry is null)
            return null;
        if (entry.Length > limit)
            throw new FrogPackageException($"The archive's '{path}' is abnormally large.");
        return ReadText(entry, limit);
    }

    /// <summary>
    /// Reads an entry as UTF-8 text, never more than it declares nor more than <paramref name="limit"/>: an entry
    /// whose compressed data expands beyond its declared size is refused instead of filling memory.
    /// </summary>
    internal static string ReadText(ZipArchiveEntry entry, long limit)
    {
        using MemoryStream buffer = new();
        try
        {
            using Stream input = entry.Open();
            CopyBounded(input, buffer, Math.Min(entry.Length, limit));
        }
        catch (InvalidDataException exception)
        {
            throw new FrogPackageException("The package archive is corrupt.", exception);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>
    /// Reads the text of every entry <paramref name="wanted"/> selects, in one pass over a validated archive: each
    /// entry at most <paramref name="perEntryLimit"/> bytes, all together at most <paramref name="totalLimit"/>.
    /// Past either bound the archive is refused, never read in part.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadTextEntries(
        byte[] archive, Func<string, bool> wanted, Func<string, long> perEntryLimit, long totalLimit)
    {
        using ZipArchive zip = Open(archive);
        Dictionary<string, string> texts = new(StringComparer.Ordinal);
        long total = 0;
        foreach (ZipArchiveEntry entry in Validate(zip))
        {
            if (!wanted(entry.FullName))
                continue;
            long limit = perEntryLimit(entry.FullName);
            total += entry.Length;
            if (entry.Length > limit || total > totalLimit)
                throw new FrogPackageException($"The archive's '{entry.FullName}' is too large to read.");
            texts[entry.FullName] = ReadText(entry, limit);
        }
        return texts;
    }

    /// <summary>As <see cref="ReadTextEntries"/>, for binary entries (images of a documentation package).</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadBinaryEntries(
        byte[] archive, Func<string, bool> wanted, long perEntryLimit, long totalLimit)
    {
        using ZipArchive zip = Open(archive);
        Dictionary<string, byte[]> entries = new(StringComparer.Ordinal);
        long total = 0;
        foreach (ZipArchiveEntry entry in Validate(zip))
        {
            if (!wanted(entry.FullName))
                continue;
            total += entry.Length;
            if (entry.Length > perEntryLimit || total > totalLimit)
                throw new FrogPackageException($"The archive's '{entry.FullName}' is too large to read.");
            using MemoryStream buffer = new();
            try
            {
                using Stream input = entry.Open();
                CopyBounded(input, buffer, entry.Length);
            }
            catch (InvalidDataException exception)
            {
                throw new FrogPackageException("The package archive is corrupt.", exception);
            }
            entries[entry.FullName] = buffer.ToArray();
        }
        return entries;
    }

    /// <summary>The entry names of an archive, validated.</summary>
    public static IReadOnlyList<string> ListEntries(byte[] archive)
    {
        using ZipArchive zip = Open(archive);
        return Validate(zip).Select(entry => entry.FullName).ToArray();
    }

    /// <summary>
    /// Extracts an archive into <paramref name="targetDirectory"/>, which is replaced as a whole:
    /// the content is written to a sibling temporary folder first and swapped in at the end.
    /// </summary>
    public static void ExtractTo(byte[] archive, string targetDirectory)
    {
        string target = Path.GetFullPath(targetDirectory);
        string parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (ZipArchive zip = Open(archive))
            {
                foreach (ZipArchiveEntry entry in Validate(zip))
                {
                    string path = Path.GetFullPath(Path.Combine(staging, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using FileStream output = File.Create(path);
                    try
                    {
                        using Stream input = entry.Open();
                        CopyBounded(input, output, entry.Length);
                    }
                    catch (InvalidDataException exception)
                    {
                        throw new FrogPackageException($"The package archive is corrupt at '{entry.FullName}'.", exception);
                    }
                }
            }

            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            MoveFolder(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// <c>Directory.Move</c>, tried again for a second or so on Windows: a virus scanner or the indexer may hold a file of
    /// a folder just written (a package with a few DLLs) and the move is then refused with "access denied" for a moment.
    /// </summary>
    internal static void MoveFolder(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception exception) when (OperatingSystem.IsWindows() && attempt < 10 && exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(150 * attempt);
            }
        }
    }

    private static ZipArchive Open(byte[] archive)
    {
        if (archive.LongLength > MaxArchiveBytes)
            throw new FrogPackageException($"The archive is over {FrogFormat.Bytes(MaxArchiveBytes)}.");
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
            // The central directory is read lazily, on the first look at the entries: read it here, inside this guard,
            // so a corrupt directory is a refusal with a message and never an InvalidDataException later (found by
            // FuzzTests, seed 20261202).
            _ = zip.Entries.Count;
            return zip;
        }
        catch (InvalidDataException exception)
        {
            zip?.Dispose();
            throw new FrogPackageException("The package archive is corrupt.", exception);
        }
    }

    private static List<ZipArchiveEntry> Validate(ZipArchive zip)
    {
        List<ZipArchiveEntry> files = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string name = entry.FullName;
            if (name.EndsWith('/'))
                continue;
            if (name.Length == 0 || name.Contains('\\') || name.Contains(':') || name.StartsWith('/') ||
                name.Split('/').Any(segment => segment is "" or "." or ".." || !IsPortableSegment(segment)))
                throw new FrogPackageException($"Unsafe path in the archive: '{Printable(name)}'.");
            if (!seen.Add(name))
                throw new FrogPackageException($"Duplicate file in the archive: '{name}'.");
            total += entry.Length;
            if (files.Count >= MaxEntries || total > MaxExtractedBytes)
                throw new FrogPackageException("The archive would be too large once unpacked.");
            files.Add(entry);
        }
        return files;
    }

    private static readonly HashSet<string> WindowsDevices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// Whether a path segment names the same plain file on every system: no control character (NUL among them, which
    /// .NET refuses with an exception of its own — found by FuzzTests, seed 20261202), none of <c>&lt;&gt;"|?*</c>,
    /// no trailing dot or space (Windows drops them, so two entries could land on one file), and not a Windows device
    /// name (<c>NUL</c>, <c>CON.flet</c>, <c>COM1</c>…), which Windows opens as a device instead of a file.
    /// </summary>
    internal static bool IsPortableSegment(string segment) =>
        segment.Length is > 0 and <= 255 &&
        !segment.Any(character => char.IsControl(character) || character is '<' or '>' or '"' or '|' or '?' or '*') &&
        !segment.EndsWith('.') && !segment.EndsWith(' ') &&
        !WindowsDevices.Contains(segment.Split('.')[0].TrimEnd(' '));

    private static string Printable(string name) =>
        new(name.Select(character => char.IsControl(character) ? '?' : character).Take(200).ToArray());

    private static void CopyBounded(Stream input, Stream output, long declared)
    {
        byte[] buffer = new byte[81920];
        long written = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            written += read;
            if (written > declared || written > MaxExtractedBytes)
                throw new FrogPackageException("An archive entry lies about its size.");
            output.Write(buffer, 0, read);
        }
    }
}

/// <summary>Size, duration and count formatting shared by the library and the CLI.</summary>
public static class FrogFormat
{
    // Culture-independent on purpose: the CLI runs with invariant globalization.
    private static string Decimal(double value, string format) =>
        value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>An exception's message, or what it is when the system gave none (an I/O error can come with an empty text).</summary>
    public static string Describe(Exception exception) =>
        string.IsNullOrWhiteSpace(exception.Message)
            ? $"{exception.GetType().Name} (0x{exception.HResult:X8})"
            : exception.Message.Trim();

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => Decimal(bytes / 1024.0, "0.#") + " KiB",
        _ => Decimal(bytes / (1024.0 * 1024.0), "0.#") + " MiB"
    };

    public static string Duration(TimeSpan duration) => duration.TotalSeconds < 1
        ? $"{Math.Max(1, (int)duration.TotalMilliseconds)} ms"
        : Decimal(duration.TotalSeconds, "0.0") + " s";

    public static string Count(int count, string one, string many) => count == 1 ? $"{count} {one}" : $"{count} {many}";

    /// <summary>A coarse, readable age: "40 seconds", "12 minutes", "3 hours", "2 days".</summary>
    public static string Age(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
            age = TimeSpan.Zero;
        return age.TotalMinutes < 1 ? Count((int)age.TotalSeconds, "second", "seconds")
            : age.TotalHours < 1 ? Count((int)age.TotalMinutes, "minute", "minutes")
            : age.TotalDays < 2 ? Count((int)age.TotalHours, "hour", "hours")
            : Count((int)age.TotalDays, "day", "days");
    }
}
