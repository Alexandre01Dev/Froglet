using System.Text;
using System.Text.Json;

namespace Froglet.Packages;

/// <summary>
/// The registry tokens of one user, in <c>$FROG_HOME/credentials.json</c> (<c>~/.frog/credentials.json</c>): one token
/// per registry, keyed by its normalised address (<see cref="FrogRegistryAddress"/>), written by <c>frog login</c> and
/// removed by <c>frog logout</c>. A token is only ever looked up by the exact address of the registry a request goes to,
/// so a project that names another address (a cloned, untrusted <c>project.pad</c>) gets nothing. The file is created
/// readable by its owner only; on Unix, frog refuses to read one that others may read, as ssh does with a key. Nothing
/// here prints a token: messages name the registry, never the secret.
/// </summary>
public sealed class FrogCredentials
{
    public const string FileName = "credentials.json";
    public const int MaxTokenLength = 4096;
    private const int MaxFileBytes = 1 << 20;
    private const int MaxEntries = 1000;

    private readonly SortedDictionary<string, string> _tokens;

    private FrogCredentials(string path, SortedDictionary<string, string> tokens)
    {
        FilePath = path;
        _tokens = tokens;
    }

    public string FilePath { get; }

    /// <summary>The registries a token is stored for, sorted.</summary>
    public IReadOnlyList<string> Registries => [.. _tokens.Keys];

    public static string DefaultPath => Path.Combine(FrogPaths.Home, FileName);

    /// <summary>The credentials of <paramref name="path"/> (default: the user's); none when the file does not exist.</summary>
    public static FrogCredentials Load(string? path = null)
    {
        path = Path.GetFullPath(path ?? DefaultPath);
        if (!File.Exists(path))
            return new FrogCredentials(path, new SortedDictionary<string, string>(StringComparer.Ordinal));
        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(path);
            const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                                        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if ((mode & others) != 0)
            {
                throw new FrogPackageException(
                    $"{FrogPaths.Display(path)} may be read by other users of this machine: frog does not use its tokens.",
                    $"Make it private (chmod 600 {path}), then revoke and replace any token you think was read.");
            }
        }
        long length = new FileInfo(path).Length;
        if (length > MaxFileBytes)
            throw new FrogPackageException($"{FrogPaths.Display(path)} is too large to be a credentials file.");
        return new FrogCredentials(path, Parse(File.ReadAllBytes(path), path));
    }

    /// <summary>Reads untrusted credentials-file bytes; a malformed file is an error, never a silent empty set.</summary>
    public static SortedDictionary<string, string> Parse(byte[] bytes, string path = FileName)
    {
        SortedDictionary<string, string> tokens = new(StringComparer.Ordinal);
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("registries", out JsonElement registries) ||
                registries.ValueKind != JsonValueKind.Object)
                throw new FormatException("expected { \"registries\": { \"<address>\": { \"token\": \"…\" } } }");
            int entry = 0;
            foreach (JsonProperty registry in registries.EnumerateObject())
            {
                entry++;
                if (tokens.Count >= MaxEntries)
                    throw new FormatException("too many registries");
                // Not quoted: a damaged file may hold a token where an address should be.
                string? address = FrogRegistryAddress.Normalize(registry.Name, out _);
                if (address is null || address != registry.Name)
                    throw new FormatException($"registry number {entry} is not a normalised registry address (write it as frog login does)");
                if (registry.Value.ValueKind != JsonValueKind.Object ||
                    !registry.Value.TryGetProperty("token", out JsonElement token) || token.ValueKind != JsonValueKind.String)
                    throw new FormatException($"the entry of {address} needs a \"token\" string");
                string value = token.GetString()!;
                if (!IsValidToken(value))
                    throw new FormatException($"the token of {address} is empty, too long or has spaces or control characters");
                if (!tokens.TryAdd(address, value))
                    throw new FormatException($"{address} is listed twice");
            }
            return tokens;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            // The message never quotes the file's content: it may hold tokens. System.Text.Json's own messages do quote
            // what they read (an unquoted token is "an invalid JSON literal"), so only its position is kept.
            string reason = exception switch
            {
                JsonException json => $"it is not valid JSON (line {json.LineNumber + 1}, byte {json.BytePositionInLine + 1})",
                FormatException format => format.Message,
                _ => "it is not the shape frog writes"
            };
            throw new FrogPackageException($"The credentials file {FrogPaths.Display(path)} is invalid: {reason}.",
                "Fix it, or delete it and run frog login again.");
        }
    }

    /// <summary>What a token may look like: printable ASCII without spaces, at most <see cref="MaxTokenLength"/> characters.</summary>
    public static bool IsValidToken(string? token) =>
        token is { Length: > 0 and <= MaxTokenLength } && token.All(character => character is > ' ' and < (char)127);

    /// <summary>
    /// The normal address <c>frog login</c> / <c>frog logout</c> act on, from the argument given. Anything that is not
    /// an HTTP address is refused without being echoed unless it is plainly a folder: it may be a token typed in the
    /// wrong place, which must not reach the terminal's scrollback or a CI log a second time.
    /// </summary>
    /// <param name="location">Registry address or directory supplied by the caller.</param>
    /// <param name="display">How a folder is shown in a message.</param>
    public static string LoginAddress(string location, Func<string, string>? display = null)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (FrogRegistryAddress.IsHttp(location))
            return FrogRegistryAddress.NormalizeOrThrow(location);
        const string Hint = "Name an HTTP registry: frog login https://registry.example";
        if (LooksLikeToken(location))
        {
            throw new FrogPackageException("That argument looks like a token, not a registry address (it is not shown).",
                "frog login reads the token from standard input: run frog login https://registry.example, then paste it. " +
                "Your shell history may have kept this one: revoke it on the registry.");
        }
        if (location.IndexOfAny(['/', '\\']) >= 0 || Directory.Exists(location))
        {
            throw new FrogPackageException($"{(display ?? FrogPaths.Display)(location)} is a folder registry: it takes no " +
                "token, its folder's permissions are its access control.", Hint);
        }
        throw new FrogPackageException("That argument is not an HTTP registry address (it is not shown, in case it is a token).", Hint);
    }

    /// <summary>A frog token (<c>frog_…</c>), or a long word with no path or address character, as most tokens are.</summary>
    public static bool LooksLikeToken(string text) =>
        text.StartsWith("frog_", StringComparison.OrdinalIgnoreCase) ||
        (text.Length >= 24 && text.IndexOfAny(['/', '\\', '.', ':', ' ']) < 0 && !Directory.Exists(text));

    /// <summary>The token stored for exactly this registry address, or null.</summary>
    public string? TokenFor(string address) =>
        FrogRegistryAddress.Normalize(address, out _) is { } normal ? _tokens.GetValueOrDefault(normal) : null;

    /// <summary>Stores <paramref name="token"/> for <paramref name="address"/> and writes the file, owner-only.</summary>
    public void Set(string address, string token)
    {
        string normal = FrogRegistryAddress.NormalizeOrThrow(address);
        if (!IsValidToken(token))
            throw new FrogPackageException("That is not a token: it is empty, too long, or has spaces or control characters.");
        _tokens[normal] = token;
        Save();
    }

    /// <summary>Forgets the token of <paramref name="address"/>; false when there was none.</summary>
    public bool Remove(string address)
    {
        string normal = FrogRegistryAddress.NormalizeOrThrow(address);
        if (!_tokens.Remove(normal))
            return false;
        Save();
        return true;
    }

    private void Save()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", 1);
            writer.WriteStartObject("registries");
            foreach ((string address, string token) in _tokens)
            {
                writer.WriteStartObject(address);
                writer.WriteString("token", token);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        FrogPrivateFile.WriteAtomically(FilePath, [.. stream.ToArray(), (byte)'\n']);
    }
}

/// <summary>
/// Which token goes to which registry. The rule that keeps a project from harvesting tokens: a token is bound to an
/// address the <b>user</b> chose, never to one a <c>project.pad</c> chose.
/// <list type="bullet">
/// <item><c>--token</c> goes to the registry the command targets, and only when the user named it (<c>--registry</c>
/// or <c>FROG_REGISTRY</c>).</item>
/// <item><c>FROG_TOKEN</c> goes only to the registry of <c>--registry</c> or <c>FROG_REGISTRY</c>.</item>
/// <item>Any other registry — a manifest's <c>registry</c> or <c>registries</c>, the user config's — gets the token
/// <c>credentials.json</c> stores for its exact address, written there by <c>frog login</c>.</item>
/// </list>
/// </summary>
public sealed class FrogTokenSource
{
    private readonly string? _userAddress;
    private readonly string? _explicitToken;
    private readonly string? _environmentToken;
    private readonly Func<FrogCredentials>? _credentials;
    private FrogCredentials? _loaded;

    /// <param name="userAddress">The registry the user named for this run (<c>--registry</c>, else <c>FROG_REGISTRY</c>).</param>
    /// <param name="explicitToken"><c>--token</c>.</param>
    /// <param name="environmentToken"><c>FROG_TOKEN</c>.</param>
    /// <param name="credentials">Loads the credentials file, when it is first needed.</param>
    public FrogTokenSource(string? userAddress, string? explicitToken, string? environmentToken, Func<FrogCredentials>? credentials)
    {
        _userAddress = FrogRegistryAddress.IsHttp(userAddress) ? FrogRegistryAddress.Normalize(userAddress, out _) : null;
        _explicitToken = string.IsNullOrEmpty(explicitToken) ? null : explicitToken;
        _environmentToken = string.IsNullOrEmpty(environmentToken) ? null : environmentToken;
        _credentials = credentials;
    }

    /// <summary>No token for anyone (a library host, a test).</summary>
    public static FrogTokenSource None { get; } = new(null, null, null, null);

    /// <summary>The token to present to the registry at <paramref name="address"/>, or null.</summary>
    public string? TokenFor(string address)
    {
        string? normal = FrogRegistryAddress.Normalize(address, out _);
        if (normal is null)
            return null;
        if (_userAddress is not null && normal == _userAddress)
        {
            if (_explicitToken is not null)
                return _explicitToken;
            if (_environmentToken is not null)
                return _environmentToken;
        }
        if (_credentials is null)
            return null;
        _loaded ??= _credentials();
        return _loaded.TokenFor(normal);
    }

    /// <summary>
    /// Refuses a <c>--token</c> that would go to a registry the user did not name: the target came from the project.
    /// </summary>
    public void CheckExplicitTarget(string targetLocation)
    {
        // A folder registry is never sent a token: nothing to check.
        if (_explicitToken is null || !FrogRegistryAddress.IsHttp(targetLocation))
            return;
        string? normal = FrogRegistryAddress.Normalize(targetLocation, out _);
        if (normal is null || normal != _userAddress)
        {
            throw new FrogPackageException(
                $"--token goes only to a registry you name, and this command's registry ({FrogRegistryAddress.Redact(targetLocation)}) " +
                "comes from the project or the configuration.",
                "Name it: --registry <url> (or FROG_REGISTRY), or store its token once with frog login <url>.");
        }
    }
}
