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

    /// <summary>
    /// The one switch of the tools' policy on <c>process</c> (a decision of the person's, pending on 06/12): false,
    /// <c>process</c> is refused to every tool; true, it is allowed and shown « outside the sandbox » before the yes,
    /// like any capability. <c>ffi</c> goes through the native-tool consent either way.
    /// </summary>
    public static bool ToolsMayStartPrograms { get; } = false;

    /// <summary>Throws when a package of the tool's graph holds <c>process</c> and <see cref="ToolsMayStartPrograms"/> is off.</summary>
    public static void RefuseProcess(string tool, string version, FletDependencyLock lockFile)
    {
        ArgumentNullException.ThrowIfNull(lockFile);
        if (ToolsMayStartPrograms)
            return;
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

    /// <summary>
    /// The native libraries of an installed tool, as the consent shows them: path relative to the tool, size, SHA-256
    /// (hex). Those the install mapped for this platform (shipped in a package, downloaded or built), then any other
    /// file of <c>.frog/native</c> but its index.
    /// </summary>
    public static IReadOnlyList<(string Path, long Size, string Sha256)> NativeFiles(string toolFolder)
    {
        ArgumentNullException.ThrowIfNull(toolFolder);
        SortedSet<string> relatives = new(StringComparer.Ordinal);
        foreach (string relative in FrogNativeInstaller.IndexedFiles(toolFolder))
        {
            if (File.Exists(Path.Combine(toolFolder, relative)))
                relatives.Add(relative);
        }
        string native = Path.Combine(toolFolder, FletPackageLayout.StateDirectory, FrogNativeInstaller.NativeDirectoryName);
        string index = Path.Combine(native, FrogNativeInstaller.IndexFileName);
        if (Directory.Exists(native))
        {
            foreach (string path in Directory.EnumerateFiles(native, "*", SearchOption.AllDirectories))
            {
                if (!string.Equals(path, index, StringComparison.Ordinal))
                    relatives.Add(Relative(toolFolder, path));
            }
        }
        List<(string, long, string)> files = [];
        foreach (string relative in relatives)
        {
            using FileStream stream = File.OpenRead(Path.Combine(toolFolder, relative));
            files.Add((relative, stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream))));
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

/// <summary>What this frog installed for a project's tool: the lock it installed from and the fingerprint of the files.</summary>
/// <param name="Lock">The SHA-256 of the tool's lock (<see cref="FrogProjectTools.LockHash"/>).</param>
/// <param name="Fingerprint">What the installed folder can run (<see cref="FrogToolPolicy.Fingerprint"/>).</param>
/// <param name="Commands">The tool's command names, so that a shim can tell a declared tool it does not see in place.</param>
public sealed record FrogProjectToolRecord(string Lock, string Fingerprint, IReadOnlyList<string> Commands);

/// <summary>
/// <c>~/.frog/tools/projects.json</c>: the projects' tools this frog installed for the person, by project folder and
/// tool (Docs/PACKAGES.md, "Command-line tools"). A shim runs a project's tool only when the folder is the one recorded
/// here, from the lock recorded here: a <c>.frog/tools</c> copied or committed to a repository is not, and needs
/// <c>frog install</c>, which installs it again from the archives. Kept outside every project.
/// </summary>
public sealed class FrogProjectToolTrust
{
    public const string FileName = "projects.json";
    private const int FormatVersion = 1;
    private static readonly StringComparer FolderComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly SortedDictionary<string, SortedDictionary<string, FrogProjectToolRecord>> _projects = new(FolderComparer);

    /// <summary>Every project folder recorded, with its tools.</summary>
    public IReadOnlyDictionary<string, SortedDictionary<string, FrogProjectToolRecord>> Projects => _projects;

    /// <summary>The record of <paramref name="tool"/> in <paramref name="projectDirectory"/>, or null.</summary>
    public FrogProjectToolRecord? Find(string projectDirectory, string tool) =>
        _projects.TryGetValue(Key(projectDirectory), out SortedDictionary<string, FrogProjectToolRecord>? tools) &&
        tools.TryGetValue(tool, out FrogProjectToolRecord? record)
            ? record
            : null;

    /// <summary>Records what was just installed for <paramref name="tool"/> in <paramref name="projectDirectory"/>.</summary>
    public void Record(string projectDirectory, string tool, FrogProjectToolRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!FletPackageNaming.IsValid(tool))
            throw new ArgumentException($"'{tool}' is not a package name.", nameof(tool));
        if (!IsHash(record.Lock) || !IsHash(record.Fingerprint) || record.Commands.Any(command => !FletCommandNames.IsValid(command)))
            throw new ArgumentException("A record holds two SHA-256 and command names.", nameof(record));
        string key = Key(projectDirectory);
        if (!_projects.TryGetValue(key, out SortedDictionary<string, FrogProjectToolRecord>? tools))
            _projects[key] = tools = new SortedDictionary<string, FrogProjectToolRecord>(StringComparer.Ordinal);
        tools[tool] = record;
    }

    /// <summary>Forgets the tools of <paramref name="projectDirectory"/> not in <paramref name="declared"/>.</summary>
    public void Keep(string projectDirectory, IEnumerable<string> declared)
    {
        if (!_projects.TryGetValue(Key(projectDirectory), out SortedDictionary<string, FrogProjectToolRecord>? tools))
            return;
        HashSet<string> keep = new(declared, StringComparer.Ordinal);
        foreach (string tool in tools.Keys.Where(tool => !keep.Contains(tool)).ToArray())
            tools.Remove(tool);
        if (tools.Count == 0)
            _projects.Remove(Key(projectDirectory));
    }

    /// <summary>Whether a recorded project, still on disk, has a tool with the command <paramref name="name"/>.</summary>
    public bool AnyProjectAnswers(string name) =>
        _projects.Any(project => File.Exists(Path.Combine(project.Key, FletProjectManifest.DefaultFileName)) &&
                                 project.Value.Values.Any(record => record.Commands.Contains(name, StringComparer.Ordinal)));

    public static string PathIn(FrogToolPaths paths) => Path.Combine(paths.Tools, FileName);

    /// <summary>Reads the file; missing is empty, malformed is an error (a shim then runs nothing of any project).</summary>
    public static FrogProjectToolTrust Load(FrogToolPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        FrogProjectToolTrust trust = new();
        string path = PathIn(paths);
        if (!File.Exists(path))
            return trust;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formatVersion", out JsonElement format) ||
                format.ValueKind != JsonValueKind.Number || format.GetInt32() != FormatVersion ||
                !root.TryGetProperty("projects", out JsonElement projects) || projects.ValueKind != JsonValueKind.Object)
                throw new FormatException("expected {\"formatVersion\": 1, \"projects\": {…}}");
            foreach (JsonProperty project in projects.EnumerateObject())
            {
                if (!Path.IsPathFullyQualified(project.Name) || project.Value.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"'{project.Name}' is not a project folder with its tools");
                foreach (JsonProperty tool in project.Value.EnumerateObject())
                {
                    JsonElement entry = tool.Value;
                    if (entry.ValueKind != JsonValueKind.Object ||
                        !entry.TryGetProperty("lock", out JsonElement lockHash) || lockHash.ValueKind != JsonValueKind.String ||
                        !entry.TryGetProperty("fingerprint", out JsonElement fingerprint) || fingerprint.ValueKind != JsonValueKind.String ||
                        !entry.TryGetProperty("commands", out JsonElement commands) || commands.ValueKind != JsonValueKind.Array ||
                        commands.EnumerateArray().Any(command => command.ValueKind != JsonValueKind.String))
                        throw new FormatException($"the tool '{tool.Name}' of '{project.Name}' is malformed");
                    trust.Record(project.Name, tool.Name, new FrogProjectToolRecord(lockHash.GetString()!, fingerprint.GetString()!,
                        commands.EnumerateArray().Select(command => command.GetString()!).ToArray()));
                }
            }
            return trust;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            throw new FrogPackageException($"{path} is not readable ({exception.Message}).",
                "Delete it, then run frog install in each project whose tools you type by name.");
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
            writer.WriteStartObject("projects");
            foreach ((string project, SortedDictionary<string, FrogProjectToolRecord> tools) in _projects)
            {
                writer.WriteStartObject(project);
                foreach ((string tool, FrogProjectToolRecord record) in tools)
                {
                    writer.WriteStartObject(tool);
                    writer.WriteString("lock", record.Lock);
                    writer.WriteString("fingerprint", record.Fingerprint);
                    writer.WriteStartArray("commands");
                    foreach (string command in record.Commands)
                        writer.WriteStringValue(command);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        string path = PathIn(paths);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, stream.ToArray());
        File.Move(temporary, path, overwrite: true);
    }

    private static string Key(string projectDirectory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));

    private static bool IsHash(string? value) =>
        value is { Length: 71 } && value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value.AsSpan(7).IndexOfAnyExcept("0123456789abcdef") < 0;
}
