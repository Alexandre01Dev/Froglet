using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// What a tool may hold (Docs/PACKAGES.md, "Command-line tools"). <c>process</c> is refused to every tool in this
/// version: a tool that starts programs can do whatever the person can, and its sandbox would promise nothing.
/// <c>ffi</c> makes a <em>native tool</em>, run only once the person has accepted exactly the files installed (their
/// fingerprint), per tool, in <c>~/.frog/tools/native-consent.json</c>: never in the project, so a cloned repository
/// brings no consent with it.
/// </summary>
public static class FrogToolPolicy
{
    /// <summary>The folders and files of an installed tool its fingerprint covers: everything that can run.</summary>
    private static readonly string[] Covered =
        [FletProjectManifest.DefaultFileName, FletPackageLayout.LockFileName, "commands", FletPackageLayout.PackagesDirectory,
         FletPackageLayout.StateDirectory + "/" + FrogNativeInstaller.NativeDirectoryName];

    /// <summary>Throws when a package of the tool's graph holds <c>process</c>.</summary>
    public static void RefuseProcess(string tool, string version, FletDependencyLock lockFile)
    {
        ArgumentNullException.ThrowIfNull(lockFile);
        string[] holders = lockFile.Packages
            .Where(package => package.GrantedCapabilities.Contains(FletCapabilities.Process, StringComparer.Ordinal))
            .Select(package => $"{package.Name} {package.Version}").ToArray();
        if (holders.Length == 0)
            return;
        throw new FrogPackageException(
            $"{tool} {version} asks for 'process' (starting programs), which no tool may have in this version of frog: " +
            $"held by {string.Join(", ", holders)}. A tool that starts programs could do anything you can, and its sandbox would promise nothing.",
            "This is a deliberate limit. Use the package as a library in a project (frog add), where the project grants it.");
    }

    /// <summary>Whether the tool runs native code: a package of its graph holds <c>ffi</c>.</summary>
    public static bool IsNative(IEnumerable<string> capabilities) =>
        capabilities.Contains(FletCapabilities.Ffi, StringComparer.Ordinal);

    /// <summary>
    /// The SHA-256 of what an installed tool can run: its manifest, lock, entry modules, packages and native files,
    /// each by its path relative to <paramref name="toolFolder"/> and its contents (<c>sha256:</c> + 64 hex digits).
    /// Its data folder and receipt are left out.
    /// </summary>
    public static string Fingerprint(string toolFolder)
    {
        ArgumentNullException.ThrowIfNull(toolFolder);
        using IncrementalHash total = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach ((string relative, string path) in CoveredFiles(toolFolder))
        {
            total.AppendData(Encoding.UTF8.GetBytes(relative));
            total.AppendData([0]);
            using FileStream stream = File.OpenRead(path);
            total.AppendData(SHA256.HashData(stream));
        }
        return "sha256:" + Convert.ToHexStringLower(total.GetHashAndReset());
    }

    /// <summary>The native files of an installed tool: path relative to the tool, size, SHA-256 (hex).</summary>
    public static IReadOnlyList<(string Path, long Size, string Sha256)> NativeFiles(string toolFolder)
    {
        string native = Path.Combine(toolFolder, FletPackageLayout.StateDirectory, FrogNativeInstaller.NativeDirectoryName);
        if (!Directory.Exists(native))
            return [];
        List<(string, long, string)> files = [];
        foreach (string path in Directory.EnumerateFiles(native, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using FileStream stream = File.OpenRead(path);
            files.Add((Relative(toolFolder, path), stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream))));
        }
        return files;
    }

    private static IEnumerable<(string Relative, string Path)> CoveredFiles(string toolFolder)
    {
        List<(string, string)> files = [];
        foreach (string entry in Covered)
        {
            string path = Path.Combine(toolFolder, entry);
            if (File.Exists(path))
                files.Add((entry, path));
            else if (Directory.Exists(path))
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Select(file => (Relative(toolFolder, file), file)));
        }
        return files.OrderBy(file => file.Item1, StringComparer.Ordinal);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}

/// <summary>
/// The native tools the person accepted, each with the fingerprints of the installs they accepted
/// (<c>~/.frog/tools/native-consent.json</c>). Another tool, or other files, is asked about again.
/// </summary>
public sealed class FrogNativeConsent
{
    public const string FileName = "native-consent.json";
    private const int FormatVersion = 1;
    private readonly SortedDictionary<string, SortedSet<string>> _accepted = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="tool"/> was accepted with exactly <paramref name="fingerprint"/>.</summary>
    public bool Holds(string tool, string fingerprint) =>
        _accepted.TryGetValue(tool, out SortedSet<string>? fingerprints) && fingerprints.Contains(fingerprint);

    /// <summary>Records that the person accepted <paramref name="tool"/> as installed with <paramref name="fingerprint"/>.</summary>
    public void Add(string tool, string fingerprint)
    {
        if (!FletPackageNaming.IsValid(tool))
            throw new ArgumentException($"'{tool}' is not a package name.", nameof(tool));
        if (!IsFingerprint(fingerprint))
            throw new ArgumentException($"'{fingerprint}' is not a fingerprint.", nameof(fingerprint));
        if (!_accepted.TryGetValue(tool, out SortedSet<string>? fingerprints))
            _accepted[tool] = fingerprints = new SortedSet<string>(StringComparer.Ordinal);
        fingerprints.Add(fingerprint);
    }

    /// <summary>Forgets every fingerprint of <paramref name="tool"/> (its uninstall).</summary>
    public void Remove(string tool) => _accepted.Remove(tool);

    public static string PathIn(FrogToolPaths paths) => Path.Combine(paths.Tools, FileName);

    /// <summary>Reads the file; a missing file is an empty consent, a malformed one is an error (never "accepted").</summary>
    public static FrogNativeConsent Load(FrogToolPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        FrogNativeConsent consent = new();
        string path = PathIn(paths);
        if (!File.Exists(path))
            return consent;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formatVersion", out JsonElement format) ||
                format.ValueKind != JsonValueKind.Number || format.GetInt32() != FormatVersion ||
                !root.TryGetProperty("tools", out JsonElement tools) || tools.ValueKind != JsonValueKind.Object)
                throw new FormatException("expected {\"formatVersion\": 1, \"tools\": {…}}");
            foreach (JsonProperty tool in tools.EnumerateObject())
            {
                if (tool.Value.ValueKind != JsonValueKind.Array)
                    throw new FormatException($"'{tool.Name}' must list fingerprints");
                foreach (JsonElement fingerprint in tool.Value.EnumerateArray())
                {
                    if (fingerprint.ValueKind != JsonValueKind.String)
                        throw new FormatException($"'{tool.Name}' must list fingerprints");
                    consent.Add(tool.Name, fingerprint.GetString()!);
                }
            }
            return consent;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            throw new FrogPackageException($"{path} is not readable ({exception.Message}).",
                "Delete it: every native tool will ask again before it runs.");
        }
    }

    public void Save(FrogToolPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Directory.CreateDirectory(paths.Tools);
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", FormatVersion);
            writer.WriteStartObject("tools");
            foreach ((string tool, SortedSet<string> fingerprints) in _accepted)
            {
                writer.WriteStartArray(tool);
                foreach (string fingerprint in fingerprints)
                    writer.WriteStringValue(fingerprint);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        string path = PathIn(paths);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, stream.ToArray());
        File.Move(temporary, path, overwrite: true);
    }

    private static bool IsFingerprint(string? value) =>
        value is { Length: 71 } && value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value.AsSpan(7).IndexOfAnyExcept("0123456789abcdef") < 0;
}
