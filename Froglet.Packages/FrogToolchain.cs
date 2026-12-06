using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Extensions;

namespace Froglet.Packages;

/// <summary>
/// Where frog's own releases come from and how they are laid out: what the installers (installer/frog/install.ps1,
/// install.sh, the Windows setup, the Homebrew formula), <c>frog setup</c> and <c>frog update --self</c> share.
/// </summary>
/// <remarks>
/// A release is a folder (a local one, or a URL) holding <c>release.json</c> and the files it names:
/// <c>frog-&lt;rid&gt;</c>, <c>froglet-lsp-&lt;rid&gt;</c> and <c>froglight-&lt;rid&gt;</c> archives (.zip on Windows,
/// .tar.gz elsewhere), <c>froglet-language-&lt;version&gt;.vsix</c>, each with its SHA-256 in the manifest and in a
/// <c>.sha256</c> file beside it. installer/release/build-release.sh writes one; the Forgejo release
/// <c>frog-v&lt;version&gt;</c> of the froglet repository serves one; the Windows setup leaves the parts it carries in
/// <c>~/.frog/share</c>, which is one too.
/// </remarks>
public static class FrogToolchain
{
    /// <summary>The forge that publishes frog's releases (Forgejo).</summary>
    public const string ForgeUrl = "https://forge.home.taillet.net";

    /// <summary>The repository whose releases carry frog.</summary>
    public const string ForgeRepository = "alexandre/froglet";

    /// <summary>frog's releases are the tags <c>frog-v&lt;version&gt;</c>; the repository may hold other releases.</summary>
    public const string TagPrefix = "frog-v";

    /// <summary>
    /// The frogpkg registry the installers and <c>frog setup</c> configure (written to <c>~/.frog/config</c>), unless
    /// the user already chose one. Keep it equal to the constant of the same name in install.ps1, install.sh and
    /// installer/windows/frog.iss.
    /// </summary>
    public const string RegistryUrl = "http://192.168.0.81:8790";

    /// <summary>A release folder or URL to use instead of the forge's newest release.</summary>
    public const string DownloadBaseVariable = "FROG_DOWNLOAD_BASE";

    /// <summary>
    /// A Forgejo token sent with the forge's requests (<c>Authorization: token …</c>), for a private repository or a
    /// forge behind an authenticating proxy. Never sent anywhere else.
    /// </summary>
    public const string DownloadTokenVariable = "FROG_DOWNLOAD_TOKEN";

    /// <summary>The VS Code extension's identifier (<c>publisher.name</c> of Editors/VSCode/package.json).</summary>
    public const string ExtensionId = "frogengine.froglet-language";

    public const string ManifestName = "release.json";

    /// <summary>The runtime identifier of this machine, as the release names its archives.</summary>
    public static string RuntimeIdentifier
    {
        get
        {
            string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
            string arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X64 => "x64",
                Architecture other => other.ToString().ToLowerInvariant()
            };
            return os + "-" + arch;
        }
    }

    public static string ArchiveName(string component, string rid) =>
        component + "-" + rid + (rid.StartsWith("win-", StringComparison.Ordinal) ? ".zip" : ".tar.gz");

    public static string ExecutableName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>
    /// Whether a file of a program's archive is a library the program loads from beside itself (FrogLight's
    /// <c>Engine.dll</c> and <c>libwinpthread-1.dll</c>, <c>Engine.dylib</c>, <c>libEngine.so</c>), installed with it.
    /// Nothing else is: an archive cannot put another program, frog included, in <c>~/.frog/bin</c>.
    /// </summary>
    public static bool IsCompanionLibrary(string name) =>
        FrogRelease.IsPlainName(name) &&
        (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith(".dylib", StringComparison.Ordinal) ||
         name.EndsWith(".so", StringComparison.Ordinal) ||
         name.Contains(".so.", StringComparison.Ordinal));

    /// <summary>Where frog and the programs <c>frog setup</c> installs live: <c>~/.frog/bin</c>.</summary>
    public static string Bin => Path.Combine(FrogPaths.Home, "bin");

    /// <summary>What the Windows setup carries for <c>frog setup</c>: a release folder.</summary>
    public static string Share => Path.Combine(FrogPaths.Home, "share");

    /// <summary>The version a <c>frog-v…</c> tag names, or null for another tag.</summary>
    public static string? VersionOfTag(string tag) =>
        tag.StartsWith(TagPrefix, StringComparison.Ordinal) && FletSemanticVersion.TryParse(tag[TagPrefix.Length..], out _)
            ? tag[TagPrefix.Length..]
            : null;

    /// <summary>Whether <paramref name="candidate"/> is a newer version than <paramref name="current"/>.</summary>
    public static bool IsNewer(string candidate, string current) =>
        FletSemanticVersion.TryParse(candidate, out FletSemanticVersion next) &&
        (!FletSemanticVersion.TryParse(current, out FletSemanticVersion now) || next.CompareTo(now) > 0);

    /// <summary>
    /// The newest frog release in a Forgejo <c>GET /repos/{owner}/{repo}/releases</c> answer: the highest
    /// <c>frog-v…</c> tag that is neither a draft nor a prerelease. Null when there is none.
    /// </summary>
    public static string? LatestTag(string releasesJson)
    {
        using JsonDocument document = JsonDocument.Parse(releasesJson);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return null;
        string? best = null;
        FletSemanticVersion? bestVersion = null;
        foreach (JsonElement release in document.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object ||
                IsTrue(release, "draft") || IsTrue(release, "prerelease") ||
                !release.TryGetProperty("tag_name", out JsonElement tagElement) ||
                tagElement.ValueKind != JsonValueKind.String)
                continue;
            string tag = tagElement.GetString()!;
            if (VersionOfTag(tag) is not { } text || !FletSemanticVersion.TryParse(text, out FletSemanticVersion version))
                continue;
            if (bestVersion is null || version.CompareTo(bestVersion) > 0)
            {
                best = tag;
                bestVersion = version;
            }
        }
        return best;

        static bool IsTrue(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// Whether a host is on a local network, so out of reach from elsewhere: a private or link-local IPv4 address
    /// (10/8, 172.16/12, 192.168/16, 169.254/16), an IPv6 unique-local or link-local one, or a name without a dot or
    /// ending in .local, .lan, .home or .internal. Loopback is not: it is this machine.
    /// </summary>
    public static bool IsLocalNetworkHost(Uri uri)
    {
        string host = uri.IdnHost;
        if (System.Net.IPAddress.TryParse(host, out System.Net.IPAddress? address))
        {
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal;
            byte[] bytes = address.GetAddressBytes();
            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254);
        }
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        return !host.Contains('.') ||
               host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".home", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The SHA-256 of a file, lowercase hexadecimal, as the <c>.sha256</c> files hold it.</summary>
    public static string Sha256Of(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// Unpacks a release archive (.zip or .tar.gz) into a folder. Entries that would land outside it are refused,
    /// and the Unix modes of a tarball are kept, so an executable stays executable.
    /// </summary>
    public static void Extract(string archive, string destination)
    {
        Directory.CreateDirectory(destination);
        string root = Path.GetFullPath(destination);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using ZipArchive zip = ZipFile.OpenRead(archive);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string target = Contained(root, entry.FullName);
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
            return;
        }
        if (archive.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || archive.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            using FileStream file = File.OpenRead(archive);
            using GZipStream gzip = new(file, CompressionMode.Decompress);
            using TarReader reader = new(gzip);
            while (reader.GetNextEntry() is { } entry)
            {
                string target = Contained(root, entry.Name);
                if (entry.EntryType == TarEntryType.Directory)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    continue; // links and devices have no place in a release
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(target, entry.Mode | UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            return;
        }
        throw new FrogPackageException($"{Path.GetFileName(archive)} is neither a .zip nor a .tar.gz archive.");

        static string Contained(string root, string name)
        {
            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new FrogPackageException($"The archive holds a path outside its folder: {name}");
            return target;
        }
    }

    /// <summary>
    /// Puts <paramref name="source"/> at <paramref name="target"/>, even when the target is a running program: on
    /// Windows a running executable cannot be overwritten but can be renamed, so the old one moves aside to
    /// <c>&lt;name&gt;.old</c> (deleted by <see cref="CleanReplaced"/> on a later start).
    /// </summary>
    public static void Replace(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string staged = target + ".new";
        File.Copy(source, staged, overwrite: true);
        if (OperatingSystem.IsWindows() && File.Exists(target))
        {
            try
            {
                File.Move(staged, target, overwrite: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // In use: running (frog itself) or held open (a language server an editor started).
            }
            string aside = target + ".old";
            try { File.Delete(aside); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (File.Exists(aside))
                aside = target + "." + Guid.NewGuid().ToString("N")[..8] + ".old";
            File.Move(target, aside);
        }
        File.Move(staged, target, overwrite: true);
    }

    /// <summary>Deletes the <c>*.old</c> files <see cref="Replace"/> left in a folder; those still running stay.</summary>
    public static void CleanReplaced(string directory)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(directory))
            return;
        foreach (string file in Directory.EnumerateFiles(directory, "*.old"))
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

/// <summary>A release: its version and the SHA-256 of each of its files, from its <c>release.json</c>.</summary>
public sealed record FrogRelease(string Version, string Tag, IReadOnlyDictionary<string, string> Files, string Location)
{
    /// <summary>Reads a <c>release.json</c>: <c>{"version": "…", "tag": "…", "files": {"name": "sha256", …}}</c>.</summary>
    public static FrogRelease Parse(string json, string location)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out JsonElement versionElement) || versionElement.ValueKind != JsonValueKind.String ||
            !FletSemanticVersion.TryParse(versionElement.GetString(), out _))
            throw new FrogPackageException($"{location}: release.json names no version.");
        string version = versionElement.GetString()!;
        string tag = root.TryGetProperty("tag", out JsonElement tagElement) && tagElement.ValueKind == JsonValueKind.String
            ? tagElement.GetString()!
            : FrogToolchain.TagPrefix + version;
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        if (root.TryGetProperty("files", out JsonElement filesElement) && filesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty file in filesElement.EnumerateObject())
            {
                // A name is a plain file name and a hash is 64 hex digits: nothing else is fetched or trusted.
                if (file.Value.ValueKind != JsonValueKind.String || !IsPlainName(file.Name))
                    continue;
                string hash = file.Value.GetString()!.ToLowerInvariant();
                if (hash.Length == 64 && hash.All(Uri.IsHexDigit))
                    files[file.Name] = hash;
            }
        }
        return new FrogRelease(version, tag, files, location);
    }

    public static bool IsPlainName(string name) =>
        name.Length is > 0 and < 128 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') &&
        name[0] != '.';

    /// <summary>The VS Code extension in this release: <c>froglet-language-&lt;version&gt;.vsix</c>.</summary>
    public (string Name, string Version)? Extension
    {
        get
        {
            const string prefix = "froglet-language-";
            foreach (string name in Files.Keys.Order(StringComparer.Ordinal))
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".vsix", StringComparison.Ordinal))
                    return (name, name[prefix.Length..^".vsix".Length]);
            }
            return null;
        }
    }
}

/// <summary>
/// The user's settings for every project: <c>~/.frog/config</c>, lines of <c>key = value</c>, <c>#</c> comments.
/// Today it holds <c>registry</c>, the registry used when neither <c>--registry</c>, <c>FROG_REGISTRY</c> nor the
/// manifest names one. Edits keep the other lines as they are.
/// </summary>
public sealed class FrogUserConfig
{
    private readonly List<string> _lines;

    private FrogUserConfig(string path, List<string> lines)
    {
        Path = path;
        _lines = lines;
    }

    public string Path { get; }

    public static string DefaultPath => System.IO.Path.Combine(FrogPaths.Home, "config");

    public static FrogUserConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        List<string> lines = File.Exists(path) ? [.. File.ReadAllText(path).Replace("\r\n", "\n").Split('\n')] : [];
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return new FrogUserConfig(path, lines);
    }

    public string? Registry => Get("registry");

    public string? Get(string key)
    {
        foreach (string line in _lines)
        {
            if (Split(line) is ({ } name, { } value) && name == key)
                return value.Length == 0 ? null : value;
        }
        return null;
    }

    /// <summary>Sets a key (replacing its line, or appending one) and writes the file.</summary>
    public void Set(string key, string value)
    {
        if (value.Contains('\n') || value.Contains('\r'))
            throw new ArgumentException("A setting is one line.", nameof(value));
        string line = key + " = " + value;
        int index = _lines.FindIndex(existing => Split(existing).Key == key);
        if (index >= 0)
            _lines[index] = line;
        else
            _lines.Add(line);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string temporary = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, string.Join("\n", _lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, Path, overwrite: true);
    }

    private static (string? Key, string? Value) Split(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed[0] == '#')
            return (null, null);
        int equals = trimmed.IndexOf('=');
        return equals <= 0 ? (null, null) : (trimmed[..equals].Trim(), trimmed[(equals + 1)..].Trim());
    }
}
