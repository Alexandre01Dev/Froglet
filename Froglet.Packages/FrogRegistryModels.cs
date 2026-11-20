using System.Text.Json;
using System.Text.Json.Serialization;

namespace Froglet.Packages;

/// <summary>Everything a registry knows about one package: one entry per published version.</summary>
public sealed record FrogPackageIndex(string Name, IReadOnlyList<FrogPublishedVersion> Versions)
{
    /// <summary>The highest non-yanked release version, or the highest version at all.</summary>
    public FrogPublishedVersion? Latest =>
        Versions.Where(version => !version.Yanked && !version.Version.Contains('-'))
            .OrderByDescending(version => version.SemanticVersion).FirstOrDefault() ??
        Versions.OrderByDescending(version => version.SemanticVersion).FirstOrDefault();

    public FrogPublishedVersion? Find(string version) =>
        Versions.FirstOrDefault(candidate => string.Equals(candidate.Version, version, StringComparison.Ordinal));
}

/// <summary>
/// One published version as the registry index describes it. The index carries the dependency
/// ranges so resolution never downloads an archive; <see cref="Integrity"/> is the SHA-256 of the
/// exact archive bytes, checked again after every download.
/// </summary>
public sealed record FrogPublishedVersion(
    string Version,
    string Integrity,
    IReadOnlyDictionary<string, string> Dependencies,
    string? Froglet = null,
    string? Description = null,
    string? License = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<string>? NativePlatforms = null,
    long Size = 0,
    DateTimeOffset? PublishedAt = null,
    bool Yanked = false)
{
    [JsonIgnore]
    public Extensions.FletSemanticVersion SemanticVersion =>
        Extensions.FletSemanticVersion.TryParse(Version, out Extensions.FletSemanticVersion parsed)
            ? parsed
            : throw new FormatException($"Version invalide « {Version} ».");
}

/// <summary>One search result: a package and its latest version.</summary>
public sealed record FrogSearchHit(
    string Name,
    string Version,
    string? Description,
    IReadOnlyList<string>? Keywords,
    int VersionCount);

/// <summary>The registry wire format: the same JSON is served over HTTP and stored on disk.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FrogPackageIndex))]
[JsonSerializable(typeof(FrogSearchHit[]))]
[JsonSerializable(typeof(FrogPublishedVersion))]
[JsonSerializable(typeof(FrogRegistryError))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class FrogJsonContext : JsonSerializerContext;

/// <summary>An error body returned by the HTTP registry.</summary>
public sealed record FrogRegistryError(string Error);

internal static class FrogJson
{
    public static byte[] Serialize(FrogPackageIndex index) =>
        Normalize(JsonSerializer.SerializeToUtf8Bytes(index, FrogJsonContext.Default.FrogPackageIndex));

    public static byte[] Serialize(FrogSearchHit[] hits) =>
        Normalize(JsonSerializer.SerializeToUtf8Bytes(hits, FrogJsonContext.Default.FrogSearchHitArray));

    public static byte[] Serialize(FrogPublishedVersion version) =>
        Normalize(JsonSerializer.SerializeToUtf8Bytes(version, FrogJsonContext.Default.FrogPublishedVersion));

    public static byte[] Serialize(FrogRegistryError error) =>
        Normalize(JsonSerializer.SerializeToUtf8Bytes(error, FrogJsonContext.Default.FrogRegistryError));

    public static FrogPackageIndex ReadIndex(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogPackageIndex) ??
        throw new FrogPackageException("Index de paquet vide.");

    public static FrogSearchHit[] ReadHits(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogSearchHitArray) ?? [];

    public static FrogPublishedVersion ReadVersion(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogPublishedVersion) ??
        throw new FrogPackageException("Réponse de publication vide.");

    public static string? ReadError(ReadOnlySpan<byte> json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogRegistryError)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[] Normalize(byte[] bytes)
    {
        string text = System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
        return System.Text.Encoding.UTF8.GetBytes(text + "\n");
    }
}

/// <summary>A package operation failed for a reason worth showing to the user as is (in French).</summary>
public class FrogPackageException : Exception
{
    public FrogPackageException(string message, string? hint = null) : base(message) => Hint = hint;

    public FrogPackageException(string message, Exception inner, string? hint = null) : base(message, inner) => Hint = hint;

    /// <summary>A short suggestion of what to do next, if there is one.</summary>
    public string? Hint { get; }
}

/// <summary>Publishing a name and version the registry already holds: published versions are immutable.</summary>
public sealed class FrogPublishConflictException(string message, string? hint = null) : FrogPackageException(message, hint);
