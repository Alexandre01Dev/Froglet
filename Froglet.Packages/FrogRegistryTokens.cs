using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Froglet.Packages;

/// <summary>
/// The publish tokens of a self-hosted registry, in <c>&lt;root&gt;/tokens.json</c>. Only the SHA-256 of each token
/// is stored, next to the owner it publishes as: a copy of the file, or of a backup, publishes nothing. A token is
/// shown once, when <c>frog registry token add</c> creates it. Checking a presented token hashes it and compares
/// the digest with every stored one in constant time, so neither the answer's timing nor its length says how
/// close a guess was.
/// </summary>
public sealed class FrogRegistryTokens
{
    public const string FileName = "tokens.json";
    private const string TokenPrefix = "frog_";

    private readonly List<Entry> _entries;

    private FrogRegistryTokens(string? path, List<Entry> entries)
    {
        FilePath = path;
        _entries = entries;
    }

    /// <summary>The file the tokens come from, or null for tokens held only in memory.</summary>
    public string? FilePath { get; }

    /// <summary>The owners that have a token, sorted.</summary>
    public IReadOnlyList<string> Owners => _entries.Select(entry => entry.Owner).Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal).ToArray();

    public int Count => _entries.Count;

    /// <summary>The tokens of the registry stored in <paramref name="root"/>; none when the file does not exist.</summary>
    public static FrogRegistryTokens Load(string root)
    {
        string path = Path.Combine(Path.GetFullPath(root), FileName);
        if (!File.Exists(path))
            return new FrogRegistryTokens(path, []);
        return new FrogRegistryTokens(path, Parse(File.ReadAllBytes(path), path));
    }

    /// <summary>Reads untrusted token-file bytes; a malformed file is an error, never an open registry.</summary>
    public static List<Entry> Parse(byte[] bytes, string path = FileName)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("tokens", out JsonElement tokens) ||
                tokens.ValueKind != JsonValueKind.Array)
                throw new FormatException("expected { \"tokens\": [ … ] }");
            List<Entry> entries = [];
            foreach (JsonElement token in tokens.EnumerateArray())
            {
                if (token.ValueKind != JsonValueKind.Object ||
                    !token.TryGetProperty("owner", out JsonElement owner) || owner.ValueKind != JsonValueKind.String ||
                    !token.TryGetProperty("sha256", out JsonElement hash) || hash.ValueKind != JsonValueKind.String)
                    throw new FormatException("each token needs an 'owner' and a 'sha256'");
                string ownerName = owner.GetString()!;
                string hex = hash.GetString()!;
                if (!IsValidOwner(ownerName))
                    throw new FormatException($"invalid owner '{ownerName}'");
                if (hex.Length != 64 || hex.AsSpan().ContainsAnyExcept(LowerHexDigits))
                    throw new FormatException($"the sha256 of '{ownerName}' is not 64 lowercase hex digits");
                entries.Add(new Entry(ownerName, Convert.FromHexString(hex),
                    token.TryGetProperty("created", out JsonElement created) && created.ValueKind == JsonValueKind.String
                        ? created.GetString()
                        : null));
            }
            return entries;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            throw new FrogPackageException($"The registry token file {path} is invalid: {exception.Message}.",
                "Fix or delete it; 'frog registry token add <owner>' writes a valid one.");
        }
    }

    /// <summary>Tokens held only in memory, such as the one <c>--token</c> gives; each publishes as <paramref name="owner"/>.</summary>
    public static FrogRegistryTokens InMemory(string token, string? owner) =>
        new(null, [new Entry(owner ?? "", Hash(token), null)]);

    private static readonly SearchValues<char> LowerHexDigits = SearchValues.Create("0123456789abcdef");

    /// <summary>Whether <paramref name="name"/> can own packages: what a package name allows, plus '-' and '.'.</summary>
    public static bool IsValidOwner(string? name) =>
        name is { Length: > 0 and <= 64 } && char.IsAsciiLetterLower(name[0]) &&
        name.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '_' or '-' or '.');

    /// <summary>
    /// The owner <paramref name="presented"/> publishes as, or null when it matches no token. An in-memory token
    /// without owner yields "" (authenticated, anonymous).
    /// </summary>
    public string? Authenticate(string presented)
    {
        byte[] digest = Hash(presented);
        string? owner = null;
        // Every entry is compared, whatever matched before, so the time taken does not depend on which one matches.
        foreach (Entry entry in _entries)
        {
            if (CryptographicOperations.FixedTimeEquals(digest, entry.Sha256))
                owner ??= entry.Owner;
        }
        return owner;
    }

    /// <summary>Creates a token for <paramref name="owner"/>, stores its hash, and returns the token — the only time it exists in clear.</summary>
    public string Add(string owner)
    {
        if (!IsValidOwner(owner))
        {
            throw new FrogPackageException($"'{owner}' cannot own packages.",
                "Use lowercase letters, digits, '_', '-' and '.', starting with a letter.");
        }
        string token = TokenPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        _entries.Add(new Entry(owner, Hash(token), DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        Save();
        return token;
    }

    /// <summary>Removes every token of <paramref name="owner"/>; returns how many.</summary>
    public int Remove(string owner)
    {
        int removed = _entries.RemoveAll(entry => entry.Owner == owner);
        if (removed > 0)
            Save();
        return removed;
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private void Save()
    {
        if (FilePath is null)
            throw new InvalidOperationException("In-memory tokens are not saved.");
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", 1);
            writer.WriteStartArray("tokens");
            foreach (Entry entry in _entries)
            {
                writer.WriteStartObject();
                writer.WriteString("owner", entry.Owner);
                writer.WriteString("sha256", Convert.ToHexString(entry.Sha256).ToLowerInvariant());
                if (entry.Created is not null)
                    writer.WriteString("created", entry.Created);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, [.. stream.ToArray(), (byte)'\n']);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, FilePath, overwrite: true);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>One stored token: its owner and the SHA-256 of the token.</summary>
    public sealed record Entry(string Owner, byte[] Sha256, string? Created);
}

/// <summary>
/// Counts publish attempts per client address over a sliding window, so a client cannot hammer the registry or
/// guess tokens: past <see cref="Limit"/> attempts in <see cref="Window"/>, it is told to wait (HTTP 429). Behind a
/// reverse proxy every client has the proxy's address; limit there as well.
/// </summary>
public sealed class FrogRateLimiter(int limit, TimeSpan window, Func<DateTimeOffset>? clock = null)
{
    private const int MaxClients = 10_000;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public int Limit { get; } = limit;

    public TimeSpan Window { get; } = window;

    /// <summary>Records an attempt by <paramref name="client"/>; false, with how long to wait, when over the limit.</summary>
    public bool TryAcquire(string client, out TimeSpan retryAfter)
    {
        DateTimeOffset now = _clock();
        lock (_attempts)
        {
            if (_attempts.Count >= MaxClients)
                Prune(now);
            if (!_attempts.TryGetValue(client, out Queue<DateTimeOffset>? times))
                _attempts[client] = times = new Queue<DateTimeOffset>();
            while (times.Count > 0 && now - times.Peek() >= Window)
                times.Dequeue();
            if (times.Count >= Limit)
            {
                retryAfter = Window - (now - times.Peek());
                return false;
            }
            times.Enqueue(now);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (string client in _attempts.Where(pair => pair.Value.Count == 0 || now - pair.Value.Last() >= Window)
                     .Select(pair => pair.Key).ToArray())
            _attempts.Remove(client);
        if (_attempts.Count >= MaxClients)
            _attempts.Clear();
    }
}
