using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Mods;

/// <summary>A mod refused, with its diagnostic code (FLET6021..FLET6027).</summary>
public sealed class FrogModException(string code, string message, string? hint = null)
    : FrogPackageException($"{code}: {message}", hint)
{
    public string Code { get; } = code;

    public string Reason { get; } = message;
}

/// <summary>One file of a mod, as its manifest lists it.</summary>
public sealed record FrogModFile(string Path, long Size, string Sha256);

/// <summary>
/// What a <c>.fletmod</c> says of itself (<c>manifest.json</c>). <see cref="Rights"/> lists the game API modules
/// its code calls: the game refuses a mod whose code calls more, or asks for a module the game does not allow.
/// </summary>
public sealed record FrogModManifest
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;

    public required string Name { get; init; }

    public required string Version { get; init; }

    public string Author { get; init; } = "";

    public string Description { get; init; } = "";

    /// <summary>The game this mod is for, or null for any game that accepts its API range.</summary>
    public string? Game { get; init; }

    /// <summary>The versions of the game's API the mod works with (<c>&gt;=1.4.0 &lt;2.0.0</c>, <c>^1.4</c>).</summary>
    public string GameApi { get; init; } = "*";

    /// <summary>The native modules other than 'std' the code calls, sorted.</summary>
    public IReadOnlyList<string> Rights { get; init; } = [];

    /// <summary>Whether the code was written without its sources and debug information.</summary>
    public bool Stripped { get; init; }

    public required FrogModFile Code { get; init; }

    public IReadOnlyList<FrogModFile> Assets { get; init; } = [];
}

/// <summary>
/// A <c>.fletmod</c>: a zip holding <c>manifest.json</c>, the verified bytecode <c>code.fletbc</c>, assets under
/// <c>assets/</c>, and optionally <c>signature.json</c>, the author's Ed25519 signature of the manifest, which lists
/// the size and SHA-256 of every other file (FROGLET_SPEC.md §15.9.2). Nothing else may be in it: no native binary,
/// no script, no path outside the archive.
/// </summary>
public sealed class FrogModArchive
{
    public const string Extension = ".fletmod";
    public const string ManifestEntry = "manifest.json";
    public const string CodeEntry = "code.fletbc";
    public const string SignatureEntry = "signature.json";
    public const string AssetsFolder = "assets/";

    public const string ArchiveCode = "FLET6021";
    public const string NativeCode = "FLET6022";
    public const string DigestCode = "FLET6023";
    public const string SignatureCode = "FLET6024";
    public const string ManifestCode = "FLET6025";

    private static readonly DateTimeOffset FixedTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Extensions an asset may never have: programs and libraries, whatever their contents.</summary>
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".so", ".dylib", ".exe", ".com", ".bat", ".cmd", ".ps1", ".sh", ".msi", ".scr", ".wasm", ".node",
        ".jar", ".class", ".a", ".lib", ".o", ".obj", ".bundle", ".app", ".py", ".js", ".vbs", ".fletbc"
    };

    private FrogModArchive(FrogModManifest manifest, byte[] manifestBytes, byte[] code,
        IReadOnlyDictionary<string, byte[]> assets, FrogSignature? signature)
    {
        Manifest = manifest;
        ManifestBytes = manifestBytes;
        Code = code;
        Assets = assets;
        Signature = signature;
        ManifestDigest = Digest(manifestBytes);
    }

    public FrogModManifest Manifest { get; }

    /// <summary>The manifest exactly as stored: what the signature covers.</summary>
    public byte[] ManifestBytes { get; }

    /// <summary><c>sha256-</c> and the base64 SHA-256 of the manifest: the mod's identity, the native cache's key.</summary>
    public string ManifestDigest { get; }

    public byte[] Code { get; }

    /// <summary>The assets by their path under <c>assets/</c>.</summary>
    public IReadOnlyDictionary<string, byte[]> Assets { get; }

    public FrogSignature? Signature { get; }

    public static string Digest(ReadOnlySpan<byte> bytes) => "sha256-" + Convert.ToBase64String(SHA256.HashData(bytes));

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>
    /// Builds an archive. The manifest's <see cref="FrogModManifest.Code"/> and <see cref="FrogModManifest.Assets"/>
    /// are filled from the files; with <paramref name="signingSeed"/> the manifest is signed. The same inputs give
    /// the same bytes.
    /// </summary>
    public static byte[] Create(
        FrogModManifest manifest, byte[] code, IReadOnlyDictionary<string, byte[]> assets, byte[]? signingSeed = null)
    {
        SortedDictionary<string, byte[]> sorted = new(StringComparer.Ordinal);
        foreach ((string path, byte[] content) in assets)
        {
            string entry = AssetsFolder + path.Replace('\\', '/');
            if (CheckPath(entry) is { } problem)
                throw new FrogModException(ArchiveCode, $"asset '{path}': {problem}");
            if (NativeRefusal(entry, content) is { } native)
                throw new FrogModException(NativeCode, native);
            sorted.Add(entry, content);
        }
        FrogModManifest complete = manifest with
        {
            Format = FrogModManifest.CurrentFormat,
            Code = new FrogModFile(CodeEntry, code.Length, Hex(code)),
            Assets = sorted.Select(pair => new FrogModFile(pair.Key, pair.Value.Length, Hex(pair.Value))).ToArray(),
            Rights = manifest.Rights.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
        };
        CheckManifest(complete);
        byte[] manifestBytes = WriteManifest(complete);

        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, ManifestEntry, manifestBytes);
            Add(zip, CodeEntry, code);
            foreach ((string entry, byte[] content) in sorted)
                Add(zip, entry, content);
            if (signingSeed is not null)
            {
                FrogSignature signature = FrogSignatures.SignMod(signingSeed, complete.Name, complete.Version, Digest(manifestBytes));
                Add(zip, SignatureEntry, JsonSerializer.SerializeToUtf8Bytes(signature, SignatureJson));
            }
        }
        return stream.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = FixedTime;
        using Stream output = entry.Open();
        output.Write(content);
    }

    private static readonly JsonSerializerOptions SignatureJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>
    /// Opens an archive nobody vouches for: every size bounded by <paramref name="policy"/> before it is read,
    /// every entry name checked, every file's size and SHA-256 compared with the manifest, nothing unlisted, no
    /// native binary. It checks no signature and no code: <see cref="FrogModLoader"/> does both.
    /// </summary>
    public static FrogModArchive Open(byte[] bytes, FrogModPolicy? policy = null)
    {
        policy ??= FrogModPolicy.Default;
        if (bytes.LongLength > policy.MaxArchiveBytes)
            throw new FrogModException(ArchiveCode, $"the archive is {bytes.LongLength} bytes, over this game's {policy.MaxArchiveBytes}.");
        Dictionary<string, byte[]> entries = new(StringComparer.Ordinal);
        HashSet<string> folded = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using ZipArchive zip = new(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > policy.MaxFiles + 2)
                throw new FrogModException(ArchiveCode, $"the archive holds {zip.Entries.Count} files, over this game's {policy.MaxFiles}.");
            long unpacked = 0;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (CheckPath(entry.FullName) is { } problem)
                    throw new FrogModException(ArchiveCode, $"'{entry.FullName}': {problem}");
                if (!folded.Add(entry.FullName))
                    throw new FrogModException(ArchiveCode, $"'{entry.FullName}' appears twice (letter case aside).");
                if (entry.FullName is not (ManifestEntry or CodeEntry or SignatureEntry) &&
                    !entry.FullName.StartsWith(AssetsFolder, StringComparison.Ordinal))
                {
                    throw new FrogModException(ArchiveCode,
                        $"'{entry.FullName}' is neither the manifest, the code, the signature nor an asset under '{AssetsFolder}'.");
                }
                long limit = Math.Min(policy.MaxUnpackedBytes - unpacked, entry.FullName == CodeEntry ? policy.MaxCodeBytes : long.MaxValue);
                byte[] content = ReadBounded(entry, limit);
                unpacked += content.LongLength;
                entries.Add(entry.FullName, content);
            }
        }
        catch (InvalidDataException exception)
        {
            throw new FrogModException(ArchiveCode, $"the archive is not a valid zip: {exception.Message}");
        }

        if (!entries.TryGetValue(ManifestEntry, out byte[]? manifestBytes))
            throw new FrogModException(ArchiveCode, $"the archive has no '{ManifestEntry}'.");
        FrogModManifest manifest = ReadManifest(manifestBytes);
        if (!entries.TryGetValue(CodeEntry, out byte[]? code))
            throw new FrogModException(ArchiveCode, $"the archive has no '{CodeEntry}'.");
        CheckFile(manifest.Code, code);

        Dictionary<string, byte[]> assets = new(StringComparer.Ordinal);
        foreach (FrogModFile asset in manifest.Assets)
        {
            if (!entries.TryGetValue(asset.Path, out byte[]? content))
                throw new FrogModException(DigestCode, $"the manifest lists '{asset.Path}', which the archive lacks.");
            CheckFile(asset, content);
            if (NativeRefusal(asset.Path, content) is { } native)
                throw new FrogModException(NativeCode, native);
            assets.Add(asset.Path[AssetsFolder.Length..], content);
        }
        foreach (string name in entries.Keys)
        {
            if (name.StartsWith(AssetsFolder, StringComparison.Ordinal) && !assets.ContainsKey(name[AssetsFolder.Length..]))
                throw new FrogModException(DigestCode, $"'{name}' is in the archive but not in its manifest.");
        }

        FrogSignature? signature = null;
        if (entries.TryGetValue(SignatureEntry, out byte[]? signatureBytes))
        {
            try
            {
                signature = JsonSerializer.Deserialize<FrogSignature>(signatureBytes, SignatureJson)
                            ?? throw new JsonException("null");
            }
            catch (JsonException)
            {
                throw new FrogModException(SignatureCode, $"'{SignatureEntry}' is not a signature.");
            }
        }
        return new FrogModArchive(manifest, manifestBytes, code, assets, signature);
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, long limit)
    {
        // The declared length can lie: the copy itself stops one byte past the limit.
        if (entry.Length > limit)
            throw new FrogModException(ArchiveCode, $"'{entry.FullName}' unpacks to {entry.Length} bytes, over what this game allows.");
        using Stream input = entry.Open();
        using MemoryStream output = new((int)Math.Min(entry.Length, 1 << 20));
        byte[] buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > limit)
                throw new FrogModException(ArchiveCode, $"'{entry.FullName}' unpacks past what this game allows.");
            output.Write(buffer, 0, read);
        }
        if (output.Length != entry.Length)
            throw new FrogModException(ArchiveCode, $"'{entry.FullName}' does not unpack to the size it declares.");
        return output.ToArray();
    }

    private static void CheckFile(FrogModFile file, byte[] content)
    {
        if (content.LongLength != file.Size || !string.Equals(Hex(content), file.Sha256, StringComparison.Ordinal))
            throw new FrogModException(DigestCode, $"'{file.Path}' is not the file the manifest describes (size or SHA-256 differ).");
    }

    /// <summary>Why an entry name is refused, or null: relative, '/'-separated, no '..', no drive, no control character.</summary>
    internal static string? CheckPath(string name)
    {
        if (name.Length is 0 or > 240)
            return "an empty or overlong path";
        if (name.Contains('\\') || name.Contains(':') || name.StartsWith('/') || name.EndsWith('/'))
            return "not a relative file path with '/' separators";
        foreach (string segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' '))
                return "an empty, '.' or '..' path segment";
            if (segment.Any(character => char.IsControl(character) || character is '<' or '>' or '"' or '|' or '?' or '*'))
                return "a character no file name may hold";
            string stem = segment.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]))
                return "a device name";
        }
        return null;
    }

    /// <summary>Why a file is refused as a program, by its extension or its first bytes, or null.</summary>
    internal static string? NativeRefusal(string path, ReadOnlySpan<byte> content)
    {
        string extension = Path.GetExtension(path);
        if (ExecutableExtensions.Contains(extension))
            return $"'{path}' is a program or a library ('{extension}'): a mod carries only verified bytecode and data.";
        string? kind =
            content.StartsWith("MZ"u8) ? "a Windows executable" :
            content.StartsWith("\u007FELF"u8) ? "an ELF executable" :
            content.StartsWith(new byte[] { 0xFE, 0xED, 0xFA, 0xCE }) || content.StartsWith(new byte[] { 0xFE, 0xED, 0xFA, 0xCF }) ||
            content.StartsWith(new byte[] { 0xCE, 0xFA, 0xED, 0xFE }) || content.StartsWith(new byte[] { 0xCF, 0xFA, 0xED, 0xFE }) ||
            content.StartsWith(new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }) ? "a Mach-O executable or Java class" :
            content.StartsWith("\0asm"u8) ? "a WebAssembly module" :
            content.StartsWith("#!"u8) ? "a script" :
            null;
        return kind is null ? null : $"'{path}' is {kind}: a mod carries only verified bytecode and data.";
    }

    private static void CheckManifest(FrogModManifest manifest)
    {
        if (manifest.Format != FrogModManifest.CurrentFormat)
            throw new FrogModException(ManifestCode, $"manifest format {manifest.Format}; this Froglet reads format {FrogModManifest.CurrentFormat}.");
        if (!FletPackageMetadata.IsValidName(manifest.Name))
            throw new FrogModException(ManifestCode, $"'{manifest.Name}' is not a mod name (lowercase letters, digits, '_').");
        if (!Froglet.Extensions.FletSemanticVersion.TryParse(manifest.Version, out _))
            throw new FrogModException(ManifestCode, $"'{manifest.Version}' is not a version (1.2.0).");
        if (manifest.Game is { } game && !FletPackageMetadata.IsValidName(game))
            throw new FrogModException(ManifestCode, $"'{game}' is not a game name.");
        if (!FletVersionRange.TryParse(manifest.GameApi, out _, out string? rangeError))
            throw new FrogModException(ManifestCode, $"'{manifest.GameApi}' is not a version range: {rangeError}");
        foreach (string right in manifest.Rights)
        {
            if (string.IsNullOrWhiteSpace(right) || right.Length > 128 || right.Any(char.IsWhiteSpace))
                throw new FrogModException(ManifestCode, $"'{right}' is not a module name.");
        }
        if (manifest.Code.Path != CodeEntry)
            throw new FrogModException(ManifestCode, $"the code is '{CodeEntry}', not '{manifest.Code.Path}'.");
        foreach (FrogModFile asset in manifest.Assets)
        {
            if (!asset.Path.StartsWith(AssetsFolder, StringComparison.Ordinal) || CheckPath(asset.Path) is not null)
                throw new FrogModException(ManifestCode, $"the asset '{asset.Path}' is not a path under '{AssetsFolder}'.");
        }
        if (manifest.Assets.Select(asset => asset.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Assets.Count)
            throw new FrogModException(ManifestCode, "the manifest lists an asset twice.");
    }

    /// <summary>The manifest in a fixed order and layout: the same manifest always gives the same bytes.</summary>
    internal static byte[] WriteManifest(FrogModManifest manifest)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("format", manifest.Format);
            json.WriteString("name", manifest.Name);
            json.WriteString("version", manifest.Version);
            json.WriteString("author", manifest.Author);
            json.WriteString("description", manifest.Description);
            if (manifest.Game is null)
                json.WriteNull("game");
            else
                json.WriteString("game", manifest.Game);
            json.WriteString("gameApi", manifest.GameApi);
            json.WriteStartArray("rights");
            foreach (string right in manifest.Rights)
                json.WriteStringValue(right);
            json.WriteEndArray();
            json.WriteBoolean("stripped", manifest.Stripped);
            json.WritePropertyName("code");
            WriteFile(json, manifest.Code);
            json.WriteStartArray("assets");
            foreach (FrogModFile asset in manifest.Assets)
                WriteFile(json, asset);
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static void WriteFile(Utf8JsonWriter json, FrogModFile file)
    {
        json.WriteStartObject();
        json.WriteString("path", file.Path);
        json.WriteNumber("size", file.Size);
        json.WriteString("sha256", file.Sha256);
        json.WriteEndObject();
    }

    internal static FrogModManifest ReadManifest(byte[] bytes)
    {
        FrogModManifest manifest;
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            JsonElement root = document.RootElement;
            HashSet<string> known = ["format", "name", "version", "author", "description", "game", "gameApi", "rights", "stripped", "code", "assets"];
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!known.Contains(property.Name))
                    throw new FrogModException(ManifestCode, $"the manifest has an unknown field '{property.Name}'.");
            }
            manifest = new FrogModManifest
            {
                Format = root.GetProperty("format").GetInt32(),
                Name = root.GetProperty("name").GetString()!,
                Version = root.GetProperty("version").GetString()!,
                Author = root.GetProperty("author").GetString() ?? "",
                Description = root.GetProperty("description").GetString() ?? "",
                Game = root.GetProperty("game").ValueKind == JsonValueKind.Null ? null : root.GetProperty("game").GetString(),
                GameApi = root.GetProperty("gameApi").GetString()!,
                Rights = root.GetProperty("rights").EnumerateArray().Select(item => item.GetString()!).ToArray(),
                Stripped = root.GetProperty("stripped").GetBoolean(),
                Code = ReadFile(root.GetProperty("code")),
                Assets = root.GetProperty("assets").EnumerateArray().Select(ReadFile).ToArray()
            };
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException
                                              or FormatException or NullReferenceException)
        {
            throw new FrogModException(ManifestCode, "the manifest is not a mod manifest: " + exception.Message);
        }
        CheckManifest(manifest);
        if (!WriteManifest(manifest).AsSpan().SequenceEqual(bytes))
        {
            // One layout only: a manifest that says the same thing in other bytes is not the one a signature covers.
            throw new FrogModException(ManifestCode, "the manifest is not in the layout frog writes.");
        }
        return manifest;
    }

    private static FrogModFile ReadFile(JsonElement element) => new(
        element.GetProperty("path").GetString()!,
        element.GetProperty("size").GetInt64(),
        element.GetProperty("sha256").GetString()!);
}
