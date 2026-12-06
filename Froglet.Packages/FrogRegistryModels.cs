using System.Text.Json;
using System.Text.Json.Serialization;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>Everything a registry knows about one package: one entry per published version.</summary>
/// <param name="Name">The package name.</param>
/// <param name="Versions">Every published version, oldest first.</param>
/// <param name="Owners">
/// The publishers allowed to publish new versions, recorded by a registry with tokens when the name is first
/// published; null or empty on an open registry, where anyone may.
/// </param>
/// <param name="MovedTo">
/// For an old name, the <c>owner.name</c> package that replaces it (<c>paged_map</c> → <c>frogengine.paged_map</c>):
/// frog resolves and installs that package instead, says the old name is deprecated, and records the canonical name
/// in <c>frog.lock</c>. The old name's own versions stay listed, so a frog from before owners, which ignores this
/// field, keeps installing them. Null for a package that has not moved.
/// </param>
public sealed record FrogPackageIndex(
    string Name,
    IReadOnlyList<FrogPublishedVersion> Versions,
    IReadOnlyList<string>? Owners = null,
    string? MovedTo = null)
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
/// exact archive bytes, checked again after every download. Every field after <see cref="Yanked"/> was added
/// later and is optional, so older indexes still read: <see cref="Capabilities"/> and <see cref="Upstream"/> come
/// from the archive's manifest (and the installer checks them against it), <see cref="Publisher"/> and
/// <see cref="PublishedAt"/> are stamped by the registry, never taken from the archive. <see cref="Registries"/> names, for a
/// dependency that comes from another registry than the package's own, that registry's normalised URL; every other
/// dependency comes from the package's own registry.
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
    bool Yanked = false,
    IReadOnlyList<string>? Capabilities = null,
    string? Publisher = null,
    IReadOnlyList<FrogUpstream>? Upstream = null,
    FrogSignature? Signature = null,
    IReadOnlyDictionary<string, string>? Registries = null,
    IReadOnlyList<string>? OptionalCapabilities = null,
    IReadOnlyList<FrogPublishedCommand>? Commands = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Sandbox = null,
    IReadOnlyList<FrogPublishedSkill>? Ai = null,
    string? Kind = null)
{
    /// <summary>The <see cref="Kind"/> of a pack: a package with no code whose dependencies are its members.</summary>
    public const string PackKind = FletLockedLibrary.PackKind;

    /// <summary>Where the source lives (the manifest's <c>repository</c>), as the archive says; shown, never fetched.</summary>
    public string? Repository { get; init; }

    /// <summary>The package's web page (the manifest's <c>homepage</c>), as the archive says; shown, never fetched.</summary>
    public string? Homepage { get; init; }

    /// <summary>
    /// The commit and tag the version was published from, as the publisher's frog read them (<see cref="FrogSources"/>);
    /// null when it was not published from a clean Git work tree, or by a frog that predates it.
    /// </summary>
    public FrogPublishedSource? Source { get; init; }

    /// <summary>Whether this version is a pack's (Docs/DESIGN-PACKS.md).</summary>
    [JsonIgnore]
    public bool IsPack => Kind == PackKind;

    /// <summary>The declared capabilities, never null, in documented order.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> DeclaredCapabilities => FletCapabilities.Normalize(Capabilities);

    /// <summary>The declared capabilities written with a '?': the package works without them.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> DeclaredOptionalCapabilities =>
        FletCapabilities.Normalize(OptionalCapabilities).Where(DeclaredCapabilities.Contains).ToArray();

    /// <summary>What a project must allow to use this version at all: the declared capabilities less the optional ones.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> RequiredCapabilities =>
        DeclaredCapabilities.Except(DeclaredOptionalCapabilities, StringComparer.Ordinal).ToArray();

    [JsonIgnore]
    public Extensions.FletSemanticVersion SemanticVersion =>
        Extensions.FletSemanticVersion.TryParse(Version, out Extensions.FletSemanticVersion parsed)
            ? parsed
            : throw new FormatException($"Invalid version '{Version}'.");
}

/// <summary>
/// One AI skill of a published version, as the registry reviewed it (Docs/PACKAGES.md, AI skills): its name, whether it
/// was generated from the API docs or written by hand, the SHA-256 of its file in the archive, how many findings its
/// review flagged, and whether the registry holds it in quarantine. Absent from older indexes, which frog reads as
/// "nothing known": the skills are still checked from the archive itself.
/// </summary>
public sealed record FrogPublishedSkill(string Name, string Origin, string Sha256, int Findings = 0, bool Quarantined = false);

/// <summary>Where a repackaged package's code comes from: the upstream source and its version.</summary>
public sealed record FrogUpstream(string Url, string Version);

/// <summary>A command a version provides (<c>frog tool install</c>, <c>frog x</c>): its name and what it does.</summary>
public sealed record FrogPublishedCommand(string Name, string? Description = null);

/// <summary>One search result: a package and its latest version.</summary>
public sealed record FrogSearchHit(
    string Name,
    string Version,
    string? Description,
    IReadOnlyList<string>? Keywords,
    int VersionCount,
    IReadOnlyList<string>? Capabilities = null,
    IReadOnlyList<string>? Commands = null,
    string? Kind = null);

/// <summary>The registry wire format: the same JSON is served over HTTP and stored on disk.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FrogPackageIndex))]
[JsonSerializable(typeof(FrogSearchHit[]))]
[JsonSerializable(typeof(FrogPublishedVersion))]
[JsonSerializable(typeof(FrogRegistryError))]
[JsonSerializable(typeof(FrogSignature))]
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

    /// <summary>
    /// Reads an index from a registry, which frog does not trust to be well formed: anything the resolver and the
    /// lock would choke on — a missing list, a version that is not SemVer, an integrity that is not a SHA-256, an
    /// invalid dependency name, an unknown capability — is a <see cref="FrogPackageException"/>, never a crash.
    /// </summary>
    public static FrogPackageIndex ReadIndex(ReadOnlySpan<byte> json)
    {
        FrogPackageIndex index;
        try
        {
            index = JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogPackageIndex) ??
                throw new FrogPackageException("Empty package index.");
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new JsonException("The package index is malformed: " + exception.Message, exception);
        }
        Validate(index);
        return index;
    }

    private static void Validate(FrogPackageIndex index)
    {
        if (!FletPackageMetadata.IsValidName(index.Name) || index.Versions is null)
            throw new FrogPackageException("A package index from the registry is malformed: no valid name or version list.");
        if (index.MovedTo is not null && (!FletPackageNaming.IsQualified(index.MovedTo) || index.MovedTo == index.Name))
            throw new FrogPackageException($"The index of '{index.Name}' from the registry is malformed: it moves to an invalid name.");
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FrogPublishedVersion? version in index.Versions)
        {
            string what = $"The index of '{index.Name}' from the registry is malformed";
            if (version is null || !FletPackageMetadata.TryParseVersion(version.Version, out _) || !seen.Add(version.Version))
                throw new FrogPackageException($"{what}: a version is missing, repeated or not SemVer.");
            if (version.Integrity is null || !FletDependencyLock.IsIntegrity(version.Integrity))
                throw new FrogPackageException($"{what}: {version.Version} has no valid sha256 integrity.");
            if (version.Dependencies is null || version.Dependencies.Any(pair =>
                    !FletPackageMetadata.IsValidName(pair.Key) || pair.Value is null ||
                    !FletVersionRange.TryParse(pair.Value, out _)))
                throw new FrogPackageException($"{what}: {version.Version} has invalid dependencies.");
            // A path or Git dependency never reaches an index (publish refuses them); a hand-made archive that carries one is
            // refused here too, as is a registry address that is not a plain http(s) URL in its normal form.
            if (version.Registries?.Any(pair => version.Dependencies?.ContainsKey(pair.Key) != true || pair.Value is null ||
                    FrogRegistryAddress.Normalize(pair.Value, out _) != pair.Value) == true)
                throw new FrogPackageException($"{what}: {version.Version} names an invalid registry for a dependency.");
            if (version.Capabilities?.Any(capability => !FletCapabilities.IsKnown(capability)) == true)
                throw new FrogPackageException($"{what}: {version.Version} declares an unknown capability.");
            if (version.Signature is { } signature &&
                (signature.Algorithm is null || signature.KeyId is null || signature.PublicKey is null || signature.Value is null))
                throw new FrogPackageException($"{what}: {version.Version} has an incomplete signature.");
            if (version.Kind is not null && version.Kind != FrogPublishedVersion.PackKind)
                throw new FrogPackageException($"{what}: {version.Version} is of an unknown kind.");
        }
    }

    public static FrogSearchHit[] ReadHits(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogSearchHitArray) ?? [];

    public static FrogPublishedVersion ReadVersion(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, FrogJsonContext.Default.FrogPublishedVersion) ??
        throw new FrogPackageException("Empty publish response.");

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

/// <summary>A package operation failed for a reason worth showing to the user as is.</summary>
public class FrogPackageException : Exception
{
    public FrogPackageException(string message, string? hint = null) : base(message) => Hint = hint;

    public FrogPackageException(string message, Exception inner, string? hint = null) : base(message, inner) => Hint = hint;

    /// <summary>A short suggestion of what to do next, if there is one.</summary>
    public string? Hint { get; }
}

/// <summary>Publishing a name and version the registry already holds: published versions are immutable.</summary>
public sealed class FrogPublishConflictException(string message, string? hint = null) : FrogPackageException(message, hint);

/// <summary>
/// A publish the registry refuses on principle rather than for a malformed archive: the name belongs to another
/// owner, or it is one edit away from someone else's package (typosquatting). The HTTP status is 403.
/// </summary>
public sealed class FrogPublishForbiddenException(string message, string? hint = null) : FrogPackageException(message, hint);
