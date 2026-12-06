using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// Where installed tools live under <c>FROG_HOME</c> (Docs/PACKAGES.md, "Command-line tools"):
/// <code>
/// ~/.frog/bin/&lt;command&gt;          the launchers
/// ~/.frog/tools/commands.json      which tool each launcher runs
/// ~/.frog/tools/&lt;owner.name&gt;/     a project of its own: project.pad, frog.lock, .frog/packages, tool.json
/// </code>
/// </summary>
public sealed class FrogToolPaths(string home)
{
    /// <summary>The frog home these paths are under (<c>~/.frog</c>).</summary>
    public string Home { get; } = Path.GetFullPath(home);

    /// <summary>Where launchers go: the folder <c>frog</c> itself is installed in.</summary>
    public string Bin => Path.Combine(Home, "bin");

    /// <summary>The installed tools, one folder each.</summary>
    public string Tools => Path.Combine(Home, "tools");

    /// <summary>The index of launchers.</summary>
    public string CommandsIndex => Path.Combine(Tools, "commands.json");

    /// <summary>The folder of one tool; <paramref name="package"/> is checked to be a package name first.</summary>
    public string Tool(string package)
    {
        if (!FletPackageNaming.IsValid(package))
            throw new FrogPackageException($"'{package}' is not a package name: {FletPackageNaming.Refusal(package)}");
        return Path.Combine(Tools, package);
    }

    /// <summary>The receipt of one tool.</summary>
    public string Receipt(string package) => Path.Combine(Tool(package), FrogToolReceipt.FileName);

    /// <summary>The tool's own folder for <c>sandbox { fs = [data] }</c>, kept across updates.</summary>
    public string Data(string package) => Path.Combine(Tool(package), "data");

    /// <summary>
    /// Takes the tools' lock for the time of one install, update or uninstall: two of them at once would each rewrite
    /// <c>commands.json</c> and the launchers. Waits up to <paramref name="timeout"/>, then fails with a message.
    /// </summary>
    public IDisposable Lock(TimeSpan? timeout = null)
    {
        Directory.CreateDirectory(Tools);
        string path = Path.Combine(Tools, ".lock");
        DateTime deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                    FileOptions.DeleteOnClose);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
            catch (IOException exception)
            {
                throw new FrogPackageException("Another frog is installing or removing a tool.",
                    exception, "Wait for it to finish, then run the command again.");
            }
        }
    }
}

/// <summary>One command of an installed tool, under the name its launcher has.</summary>
/// <param name="Name">The launcher's name: the package's command name, or the one <c>--as</c> gave it.</param>
/// <param name="Command">The package's own name for the command.</param>
/// <param name="Function">Its entry function.</param>
/// <param name="Description">Its description, or null.</param>
public sealed record FrogToolCommand(string Name, string Command, string Function, string? Description);

/// <summary>
/// <c>tool.json</c>: what the user accepted when the tool was installed or last updated — its commands, the
/// capabilities its packages hold and what its commands receive when they run. A launcher runs a command with
/// this, never with what the package's manifest says now: a sandbox nobody was shown grants nothing. It holds no
/// secret: the registry is stored without user name, password or query.
/// </summary>
public sealed record FrogToolReceipt(
    string Package,
    string Range,
    string Version,
    string? Registry,
    IReadOnlyList<FrogToolCommand> Commands,
    IReadOnlyList<string> Capabilities,
    FletCommandSandbox Sandbox,
    DateTimeOffset InstalledAt)
{
    /// <summary>The receipt's file name in the tool's folder.</summary>
    public const string FileName = "tool.json";

    /// <summary>The format this build writes and reads.</summary>
    public const int FormatVersion = 1;

    /// <summary>The receipt as written: keys in a fixed order, LF, final newline.</summary>
    public byte[] ToBytes()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions
               {
                   Indented = true,
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
               }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", FormatVersion);
            writer.WriteString("package", Package);
            writer.WriteString("range", Range);
            writer.WriteString("version", Version);
            if (Registry is not null)
                writer.WriteString("registry", Registry);
            writer.WriteStartArray("commands");
            foreach (FrogToolCommand command in Commands.OrderBy(command => command.Name, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("name", command.Name);
                writer.WriteString("command", command.Command);
                writer.WriteString("function", command.Function);
                if (command.Description is not null)
                    writer.WriteString("description", command.Description);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("capabilities");
            foreach (string capability in FletCapabilities.Normalize(Capabilities))
                writer.WriteStringValue(capability);
            writer.WriteEndArray();
            writer.WriteStartObject("sandbox");
            foreach (string key in FletCommandSandbox.Keys)
            {
                if (Sandbox.Get(key).Count == 0)
                    continue;
                writer.WriteStartArray(key);
                foreach (string value in Sandbox.Get(key))
                    writer.WriteStringValue(value);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            writer.WriteString("installedAt", InstalledAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ",
                System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }
        string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(text + "\n");
    }

    /// <summary>Reads a receipt; anything malformed is refused with a reason, never half read.</summary>
    public static FrogToolReceipt? Read(byte[] bytes, out string? error)
    {
        error = null;
        try
        {
            if (bytes.Length > 1 << 20)
                throw new FormatException("the receipt is larger than 1 MiB");
            using JsonDocument document = JsonDocument.Parse(bytes);
            JsonElement root = document.RootElement;
            Expect(root.ValueKind == JsonValueKind.Object, "the receipt must be a JSON object");
            Expect(root.TryGetProperty("formatVersion", out JsonElement format) && format.ValueKind == JsonValueKind.Number &&
                   format.GetInt32() == FormatVersion, "unsupported or missing formatVersion");
            string package = String(root, "package");
            Expect(FletPackageNaming.IsValid(package), $"invalid package '{package}'");
            string range = String(root, "range");
            Expect(FletVersionRange.TryParse(range, out _), $"invalid range '{range}'");
            string version = String(root, "version");
            Expect(FletPackageMetadata.TryParseVersion(version, out _), $"invalid version '{version}'");
            string? registry = root.TryGetProperty("registry", out JsonElement registryElement) ? registryElement.GetString() : null;
            Expect(registry is null || FrogToolRegistry.IsStorable(registry), "invalid registry");

            List<FrogToolCommand> commands = [];
            Expect(root.TryGetProperty("commands", out JsonElement commandsElement) &&
                   commandsElement.ValueKind == JsonValueKind.Array, "'commands' must be an array");
            foreach (JsonElement element in commandsElement.EnumerateArray())
            {
                Expect(element.ValueKind == JsonValueKind.Object, "a command must be an object");
                string name = String(element, "name");
                string command = String(element, "command");
                string function = String(element, "function");
                string? description = element.TryGetProperty("description", out JsonElement text) ? text.GetString() : null;
                Expect(FletCommandNames.IsValid(name) && FletCommandNames.IsValid(command), $"invalid command '{name}'");
                Expect(FletCommandNames.IsFunctionReference(function), $"invalid function '{function}'");
                Expect(commands.All(existing => existing.Name != name && existing.Command != command), $"'{name}' is listed twice");
                commands.Add(new FrogToolCommand(name, command, function, description));
            }
            Expect(commands.Count > 0, "a tool has at least one command");

            List<string> capabilities = [];
            if (root.TryGetProperty("capabilities", out JsonElement capabilitiesElement))
            {
                Expect(capabilitiesElement.ValueKind == JsonValueKind.Array, "'capabilities' must be an array");
                foreach (JsonElement capability in capabilitiesElement.EnumerateArray())
                {
                    string? name = capability.ValueKind == JsonValueKind.String ? capability.GetString() : null;
                    Expect(FletCapabilities.IsKnown(name), $"unknown capability '{name}'");
                    capabilities.Add(name!);
                }
            }

            Dictionary<string, List<string>> sandbox = new(StringComparer.Ordinal);
            if (root.TryGetProperty("sandbox", out JsonElement sandboxElement))
            {
                Expect(sandboxElement.ValueKind == JsonValueKind.Object, "'sandbox' must be an object");
                foreach (JsonProperty property in sandboxElement.EnumerateObject())
                {
                    Expect(FletCommandSandbox.Keys.Contains(property.Name, StringComparer.Ordinal) && !sandbox.ContainsKey(property.Name),
                        $"invalid sandbox key '{property.Name}'");
                    Expect(property.Value.ValueKind == JsonValueKind.Array, $"sandbox '{property.Name}' must be an array");
                    List<string> values = [];
                    foreach (JsonElement value in property.Value.EnumerateArray())
                    {
                        string? text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                        Expect(text is not null && FletCommandSandbox.Refusal(property.Name, text) is null,
                            $"invalid sandbox value for '{property.Name}'");
                        values.Add(text!);
                    }
                    sandbox[property.Name] = values;
                }
            }
            FletCommandSandbox granted = new(
                sandbox.GetValueOrDefault("net") ?? [], sandbox.GetValueOrDefault("fs") ?? [],
                sandbox.GetValueOrDefault("fs-read") ?? [], sandbox.GetValueOrDefault("env") ?? []);
            DateTimeOffset installedAt = DateTimeOffset.TryParse(String(root, "installedAt"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsed) ? parsed : throw new FormatException("invalid installedAt");
            return new FrogToolReceipt(package, range, version, registry, commands,
                FletCapabilities.Normalize(capabilities), granted, installedAt);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            error = exception.Message;
            return null;
        }
    }

    private static string String(JsonElement element, string name)
    {
        Expect(element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String,
            $"'{name}' must be a string");
        return value.GetString()!;
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new FormatException(message);
    }
}

/// <summary>
/// <c>~/.frog/tools/commands.json</c>: which tool and command each launcher of <c>~/.frog/bin</c> runs. frog writes
/// and removes only the launchers this index names, so a program someone else put in <c>bin</c> is never touched.
/// </summary>
public sealed class FrogToolIndex
{
    private readonly SortedDictionary<string, (string Tool, string Command)> _entries = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _shims = new(StringComparer.Ordinal);

    /// <summary>Every launcher of an installed tool: its name, the tool it belongs to and the package's command it runs.</summary>
    public IReadOnlyDictionary<string, (string Tool, string Command)> Entries => _entries;

    /// <summary>
    /// The names <c>frog install</c> put in the shell for projects' tools (Docs/PACKAGES.md, "Command-line tools"):
    /// typed inside a project that declares the tool, they run the project's version; elsewhere the installed tool
    /// of that name, if any. A name may be both.
    /// </summary>
    public IReadOnlySet<string> Shims => _shims;

    /// <summary>Whether a launcher of <c>bin</c> is frog's under <paramref name="name"/>: an installed tool's, or a project shim.</summary>
    public bool Has(string name) => _entries.ContainsKey(name) || _shims.Contains(name);

    /// <summary>Records a project shim.</summary>
    public void AddShim(string name)
    {
        if (!FletCommandNames.IsValid(name))
            throw new ArgumentException($"'{name}' is not a command name.", nameof(name));
        _shims.Add(name);
    }

    /// <summary>Forgets a project shim; true when there was one.</summary>
    public bool RemoveShim(string name) => _shims.Remove(name);

    /// <summary>The launchers of <paramref name="tool"/>.</summary>
    public IEnumerable<string> NamesOf(string tool) =>
        _entries.Where(pair => pair.Value.Tool == tool).Select(pair => pair.Key);

    /// <summary>Records a launcher.</summary>
    public void Set(string name, string tool, string command) => _entries[name] = (tool, command);

    /// <summary>Forgets every launcher of <paramref name="tool"/>.</summary>
    public void RemoveTool(string tool)
    {
        foreach (string name in NamesOf(tool).ToArray())
            _entries.Remove(name);
    }

    /// <summary>Reads the index, or an empty one when there is none; a malformed index is refused.</summary>
    public static FrogToolIndex Load(FrogToolPaths paths)
    {
        FrogToolIndex index = new();
        if (!File.Exists(paths.CommandsIndex))
            return index;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(paths.CommandsIndex));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("commands", out JsonElement commands) ||
                commands.ValueKind != JsonValueKind.Object)
                throw new FormatException("expected { \"commands\": { … } }");
            foreach (JsonProperty property in commands.EnumerateObject())
            {
                JsonElement entry = property.Value;
                string? tool = entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("tool", out JsonElement t) ? t.GetString() : null;
                string? command = entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("command", out JsonElement c) ? c.GetString() : null;
                if (!FletCommandNames.IsValid(property.Name) || !FletPackageNaming.IsValid(tool) || !FletCommandNames.IsValid(command))
                    throw new FormatException($"invalid entry '{property.Name}'");
                index._entries[property.Name] = (tool!, command!);
            }
            if (root.TryGetProperty("shims", out JsonElement shims))
            {
                if (shims.ValueKind != JsonValueKind.Array)
                    throw new FormatException("'shims' must be a list of command names");
                foreach (JsonElement shim in shims.EnumerateArray())
                {
                    string? name = shim.ValueKind == JsonValueKind.String ? shim.GetString() : null;
                    if (!FletCommandNames.IsValid(name))
                        throw new FormatException($"invalid shim '{name}'");
                    index._shims.Add(name!);
                }
            }
            return index;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            throw new FrogPackageException($"{FrogPaths.Display(paths.CommandsIndex)} is malformed: {exception.Message}",
                "Run 'frog tool relink', which writes it again from the installed tools.");
        }
    }

    /// <summary>Writes the index (through a temporary file, so a reader never sees half of it).</summary>
    public void Save(FrogToolPaths paths)
    {
        Directory.CreateDirectory(paths.Tools);
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", 1);
            writer.WriteStartObject("commands");
            foreach ((string name, (string tool, string command)) in _entries)
            {
                writer.WriteStartObject(name);
                writer.WriteString("tool", tool);
                writer.WriteString("command", command);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            // Written only when there are some, so an index without them keeps its bytes.
            if (_shims.Count > 0)
            {
                writer.WriteStartArray("shims");
                foreach (string shim in _shims)
                    writer.WriteStringValue(shim);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        string temporary = paths.CommandsIndex + ".tmp";
        File.WriteAllText(temporary, text, new UTF8Encoding(false));
        File.Move(temporary, paths.CommandsIndex, overwrite: true);
    }
}

/// <summary>The registry a tool was installed from, as it may be stored: never with credentials.</summary>
public static class FrogToolRegistry
{
    /// <summary>
    /// Whether <paramref name="registry"/> may be written in a receipt: a folder, or an http(s) URL without user
    /// name, password, query or fragment (a token in the URL would end up in a file anyone may read).
    /// </summary>
    public static bool IsStorable(string registry)
    {
        if (registry.Length is 0 or > 2048 || registry.Any(char.IsControl))
            return false;
        if (!registry.Contains("://", StringComparison.Ordinal))
            return Path.IsPathFullyQualified(registry);
        return Uri.TryCreate(registry, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" &&
               uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;
    }
}
