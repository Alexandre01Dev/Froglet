using Froglet.ProjectSystem;
using System.Collections.Concurrent;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;

namespace Froglet.Registry;

/// <summary>A refusal with its HTTP status and a message meant for the person, as frog shows it.</summary>
public sealed class RegistryException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>One package a runnable example loads: its exact version, published integrity, and archive path.</summary>
public sealed record RunnablePackage(string Name, string Version, string Integrity, string Url);

/// <summary>Whether a version's examples can run in the browser, why not, and the packages they load.</summary>
public sealed record RunnableClosure(bool Runnable, string? Reason, IReadOnlyList<RunnablePackage> Packages);

/// <summary>Who a request acts as: an account, and the API token it presented (null for a browser session).</summary>
public sealed record Caller(User User, ApiToken? Token)
{
    public bool May(TokenScopes scope) => Token is null || Token.Scopes.HasFlag(scope);

    public bool MayTouch(string package) => Token is null || Token.Covers(package);

    /// <summary>
    /// Whether the caller may read <paramref name="package"/> on a private registry: a signed-in account reads every
    /// package, a token those it covers with the read or publish scope.
    /// </summary>
    public bool MayRead(string package) => Token is null || Token.MayRead(package);

    /// <summary>Whether the caller may read at all on a private registry (a token with the read or publish scope).</summary>
    public bool MayReadAny => Token is null || (Token.Scopes & (TokenScopes.Read | TokenScopes.Publish)) != 0;
}

/// <summary>
/// What the registry does, independent of HTTP: publish, yank, authenticate tokens, build the v1 index. Stateless
/// between calls except caches that only ever hold what the store says (and expire), so any number of nodes run it.
/// </summary>
public sealed class RegistryService(RegistryOptions options, Repository repository, IBlobStore blobs, TimeProvider? time = null)
{
    public const string FrogletLibrary = "froglet-library";

    /// <summary>The kinds the registry knows (F1); only Froglet libraries are accepted today.</summary>
    public static readonly IReadOnlyList<string> Kinds = [FrogletLibrary, "lilyframe-plugin", "native-c", "native-rust", "native-csharp"];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(string, string), long> _downloads = new();
    private readonly ConcurrentDictionary<string, (byte[] Json, string ETag, long Expires)> _indexCache = new(StringComparer.Ordinal);

    public RegistryOptions Options => options;

    private Web.RunHost? _run;
    private bool _runComputed;

    /// <summary>The playground pages load runnable examples from, or null when none is served (--playground).</summary>
    public Web.RunHost? Run
    {
        get
        {
            if (!_runComputed)
            {
                _run = Web.RunHost.Of(options.PlaygroundDirectory);
                _runComputed = true;
            }
            return _run;
        }
    }
    public Repository Repository => repository;
    public IBlobStore Blobs => blobs;

    public static string ArchiveKey(string integrity) => $"archives/sha256/{integrity[7..9]}/{integrity[7..]}.zip";

    // ───────────────────────────── tokens ─────────────────────────────

    /// <summary>
    /// The caller an <c>Authorization: Bearer</c> header names, or null. Expired, revoked and disabled tokens are
    /// refused the same way as unknown ones, after the same work, so the answer says nothing about which.
    /// </summary>
    public async Task<Caller?> AuthenticateAsync(string? header, CancellationToken cancellation = default)
    {
        const string Prefix = "Bearer ";
        if (header is null || !header.StartsWith(Prefix, StringComparison.Ordinal) || header.Length > 512)
            return null;
        string presented = header[Prefix.Length..].Trim();
        if (!presented.StartsWith(Secrets.TokenPrefix, StringComparison.Ordinal))
            return null;
        (ApiToken Token, User User)? found = await repository.TokenAsync(Secrets.HashHex(presented), cancellation).ConfigureAwait(false);
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        if (found is not { } pair || !pair.Token.IsActive(now) || pair.User.Disabled)
            return null;
        // Last use is a hint for the account page; a node that cannot write it still serves the request.
        _ = repository.TouchTokenAsync(pair.Token.Id, CancellationToken.None);
        return new Caller(pair.User, pair.Token);
    }

    public async Task<(string Token, long Id)> CreateTokenAsync(User user, string label, TokenScopes scopes, IReadOnlyList<string>? packages,
        TimeSpan? lifetime, string? ip, CancellationToken cancellation = default)
    {
        label = label.Trim();
        if (label.Length is 0 or > 80)
            throw new RegistryException(400, "A token needs a name of 1 to 80 characters.");
        if (scopes == TokenScopes.None)
            throw new RegistryException(400, "A token needs at least one scope: publish, yank, keys or read.");
        if (packages?.Any(name => !FrogRegistryTokens.IsPackagePattern(name)) == true || packages?.Count > 50)
            throw new RegistryException(400, "The package list holds an invalid name (a name, or owner.*), or more than 50.");
        TimeSpan life = lifetime ?? options.DefaultTokenLifetime;
        if (life <= TimeSpan.Zero || life > TimeSpan.FromDays(366))
            throw new RegistryException(400, "A token lives between one day and one year.");
        string token = Secrets.NewToken();
        long id = await repository.CreateTokenAsync(user.Id, Secrets.HashHex(token), label, scopes, packages,
            _time.GetUtcNow().Add(life).ToUnixTimeMilliseconds(), cancellation).ConfigureAwait(false);
        await repository.AuditAsync(user.Name, "token-create", user.Name, $"{label} [{Secrets.FormatScopes(scopes)}]", ip, cancellation)
            .ConfigureAwait(false);
        return (token, id);
    }

    // ───────────────────────────── signing keys ─────────────────────────────

    public async Task<string> AddKeyAsync(User user, string publicKeyText, string? label, string? ip, CancellationToken cancellation = default)
    {
        if (!FrogSignatures.TryParsePublicKey(publicKeyText, out byte[] publicKey))
            throw new RegistryException(400, "That is not an Ed25519 public key (32 bytes of base64; `frog key show` prints it).");
        string keyId = FrogSignatures.Fingerprint(publicKey);
        if (await repository.KeyAsync(keyId, cancellation).ConfigureAwait(false) is not null)
            throw new RegistryException(409, "This key is already registered.");
        if (label is { Length: > 80 })
            throw new RegistryException(400, "A key label has at most 80 characters.");
        await repository.AddKeyAsync(user.Id, keyId, Convert.ToBase64String(publicKey), label, cancellation).ConfigureAwait(false);
        await repository.AuditAsync(user.Name, "key-add", user.Name, keyId, ip, cancellation).ConfigureAwait(false);
        return keyId;
    }

    // ───────────────────────────── names ─────────────────────────────

    /// <summary>Why <paramref name="user"/> may not take the new name <paramref name="name"/>, or null.</summary>
    public async Task<string?> NameRefusalAsync(string name, User user, CancellationToken cancellation = default)
    {
        (string Name, string? Owner, string Reason)? reservation = await repository.ReservationAsync(name, cancellation).ConfigureAwait(false);
        if (reservation is { } held)
            return held.Owner == user.Name ? null : $"'{name}' is reserved ({held.Reason}).";
        bool builtIn = options.ReservedNames.Contains(name, StringComparer.Ordinal) ||
                       options.ReservedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
        if (builtIn && !user.IsAdmin)
            return $"'{name}' is reserved for the project's own packages.";
        foreach (string other in await repository.PackageNamesAsync(cancellation).ConfigureAwait(false))
        {
            if (!FrogNames.AreConfusable(name, other))
                continue;
            List<string> owners = await repository.OwnersAsync(other, primary: true, cancellation).ConfigureAwait(false);
            if (!owners.Contains(user.Name, StringComparer.Ordinal))
                return $"'{name}' is too close to the existing package '{other}', which belongs to someone else: a reader could take one for the other.";
        }
        return null;
    }

    // ───────────────────────────── publish ─────────────────────────────

    /// <summary>
    /// Publishes an archive for <paramref name="caller"/>. Checks, in order: the token's scope, the archive and its
    /// manifest (the rules frog checks before sending), the name (reserved, owned, confusable), the signature (required
    /// once the publisher has a key, and made with one of their keys), then stores the archive under its SHA-256 and
    /// records the version in one transaction. A version published twice is a 409, whoever wins the race.
    /// </summary>
    public async Task<FrogPublishedVersion> PublishAsync(Caller caller, byte[] archive, string? signatureHeader, string? ip,
        CancellationToken cancellation = default)
    {
        if (!caller.May(TokenScopes.Publish))
            throw new RegistryException(403, "This token may not publish (its scopes do not include 'publish').");
        FrogPublishedVersion entry;
        string name;
        try
        {
            entry = FrogFolderRegistry.Describe(archive, out name);
        }
        catch (FrogPackageException exception)
        {
            throw new RegistryException(400, exception.Hint is null ? exception.Message : exception.Message + " " + exception.Hint);
        }
        if (!caller.MayTouch(name))
            throw new RegistryException(403, $"This token may not publish '{name}'.");
        // The documentation package is checked now, with its own message: an invalid one is refused, never half shown.
        try
        {
            if (FrogDocPackage.FromArchive(archive) is { } docs && (docs.Name != name || docs.Version != entry.Version))
                throw new FrogDocPackageException("FD009", $"docs/frogdoc.json describes {docs.Name} {docs.Version}, not {name} {entry.Version}.");
        }
        catch (FrogPackageException exception)
        {
            throw new RegistryException(400, exception.Message);
        }

        PackageSummary? existing = await repository.PackageAsync(name, cancellation).ConfigureAwait(false);
        if (existing is null)
        {
            if (await NameRefusalAsync(name, caller.User, cancellation).ConfigureAwait(false) is { } refusal)
                throw new RegistryException(403, refusal);
        }
        else
        {
            List<string> owners = await repository.OwnersAsync(name, primary: true, cancellation).ConfigureAwait(false);
            if (!owners.Contains(caller.User.Name, StringComparer.Ordinal))
                throw new RegistryException(403, $"'{name}' belongs to {string.Join(", ", owners)}: only its owners publish new versions.");
            if (existing.Kind != FrogletLibrary)
                throw new RegistryException(400, $"'{name}' is a {existing.Kind}, not a Froglet library.");
        }

        List<SigningKey> keys = (await repository.KeysAsync(caller.User.Id, cancellation).ConfigureAwait(false))
            .Where(key => key.RevokedAt is null).ToList();
        FrogSignature? signature = null;
        if (signatureHeader is not null)
        {
            signature = FrogSignatures.FromHeader(signatureHeader) ??
                throw new RegistryException(400, $"The {FrogSignatures.Header} header is malformed.");
            SigningKey? key = keys.FirstOrDefault(candidate => candidate.KeyId == signature.KeyId);
            if (key is null || key.PublicKey != signature.PublicKey)
                throw new RegistryException(403, $"{signature.KeyId} is not a signing key of '{caller.User.Name}': register it first (frog key register).");
            if (!FrogSignatures.Verify(signature, name, entry.Version, entry.Integrity, out string? reason))
                throw new RegistryException(403, $"The signature of {name} {entry.Version} is invalid: {reason}.");
        }
        else if (keys.Count > 0)
        {
            // Once a publisher has a key, a stolen token alone publishes nothing (F6).
            throw new RegistryException(403,
                $"'{caller.User.Name}' signs their packages: this publish carries no signature. Publish with frog and your signing key.");
        }

        DateTimeOffset now = _time.GetUtcNow();
        entry = entry with { Publisher = caller.User.Name, PublishedAt = now, Signature = signature };
        // Content-addressed: two racing publishes of the same name and version never overwrite each other's bytes.
        await blobs.PutAsync(ArchiveKey(entry.Integrity), archive, "application/zip", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        string? readme = ReadReadme(archive);
        InsertResult result = await repository.InsertVersionAsync(name, FrogletLibrary, entry, caller.User.Id, readme, ip, cancellation)
            .ConfigureAwait(false);
        if (result == InsertResult.VersionExists)
            throw new RegistryException(409, $"{name} {entry.Version} is already published: a published version never changes. " +
                $"Raise the version in {FletProjectManifest.DefaultFileName}, then publish again.");
        if (result == InsertResult.NotOwner)
            throw new RegistryException(403, $"'{name}' was just created by someone else: only its owners publish new versions.");
        _indexCache.TryRemove(name, out _);
        return entry;
    }

    private static string? ReadReadme(byte[] archive)
    {
        try
        {
            IReadOnlyDictionary<string, string> files = FrogArchive.ReadTextEntries(archive,
                path => !path.Contains('/') && path.StartsWith("README", StringComparison.OrdinalIgnoreCase),
                _ => FrogDocModel.MaxReadmeBytes, FrogDocModel.MaxReadmeBytes);
            return files.OrderBy(pair => pair.Key.Length).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value).FirstOrDefault();
        }
        catch (FrogPackageException)
        {
            return null; // a README too large is not shown; the package is still valid
        }
    }

    // ───────────────────────────── yank, owners ─────────────────────────────

    public async Task YankAsync(Caller caller, string name, string version, bool yanked, string? ip, CancellationToken cancellation = default)
    {
        if (!caller.May(TokenScopes.Yank))
            throw new RegistryException(403, "This token may not yank (its scopes do not include 'yank').");
        if (!caller.MayTouch(name))
            throw new RegistryException(403, $"This token may not act on '{name}'.");
        await RequireOwnerAsync(caller.User, name, cancellation).ConfigureAwait(false);
        if (await repository.VersionAsync(name, version, cancellation).ConfigureAwait(false) is null)
            throw new RegistryException(404, $"{name} {version} does not exist in this registry.");
        await repository.SetYankedAsync(name, version, yanked, caller.User.Id, ip, cancellation).ConfigureAwait(false);
        _indexCache.TryRemove(name, out _);
    }

    public async Task RequireOwnerAsync(User user, string name, CancellationToken cancellation = default)
    {
        if (await repository.PackageAsync(name, cancellation).ConfigureAwait(false) is null)
            throw new RegistryException(404, $"Package '{name}' does not exist in this registry.");
        List<string> owners = await repository.OwnersAsync(name, primary: true, cancellation).ConfigureAwait(false);
        if (!owners.Contains(user.Name, StringComparer.Ordinal))
            throw new RegistryException(403, $"Only the owners of '{name}' may do this.");
    }

    // ───────────────────────────── v1 index ─────────────────────────────

    /// <summary>The package index of protocol v1, as frog reads it, or null. Cached for a few seconds per node.</summary>
    public async Task<FrogPackageIndex?> IndexAsync(string name, CancellationToken cancellation = default)
    {
        List<VersionRecord> versions = await repository.VersionsAsync(name, c: cancellation).ConfigureAwait(false);
        if (versions.Count == 0)
            return null;
        List<string> owners = await repository.OwnersAsync(name, c: cancellation).ConfigureAwait(false);
        return new FrogPackageIndex(name, versions.Select(version => version.Entry).ToArray(), owners.Count == 0 ? null : owners);
    }

    /// <summary>The index JSON and its ETag; a node keeps it five seconds, so a yank reaches every node within that.</summary>
    public async Task<(byte[] Json, string ETag)?> IndexJsonAsync(string name, CancellationToken cancellation = default)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        if (_indexCache.TryGetValue(name, out var cached) && cached.Expires > now)
            return (cached.Json, cached.ETag);
        FrogPackageIndex? index = await IndexAsync(name, cancellation).ConfigureAwait(false);
        if (index is null)
            return null;
        byte[] json = FrogJson.Serialize(index);
        string etag = "\"" + Secrets.HashHex(Convert.ToBase64String(json))[..32] + "\"";
        if (_indexCache.Count > 10_000)
            _indexCache.Clear();
        _indexCache[name] = (json, etag, now + 5_000);
        return (json, etag);
    }

    // ───────────────────────────── runnable examples ─────────────────────────────

    private readonly ConcurrentDictionary<(string, string), (RunnableClosure Closure, long Expires)> _runnable = new();

    /// <summary>
    /// Whether examples of <paramref name="name"/> <paramref name="version"/> can run in a reader's browser, and with
    /// which packages: the version's closure resolved as frog resolves it (exact root, newest versions its ranges
    /// allow, no cooldown), each package with the integrity its index publishes. Only pure Froglet packages run
    /// (<see cref="FrogRunnableWorkspace.WhyNotRunnable"/>). Kept a minute per node. The registry runs nothing: the
    /// packages are checked and executed in the reader's browser, in an isolated frame.
    /// </summary>
    public async Task<RunnableClosure> RunnableAsync(string name, string version, CancellationToken cancellation = default)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        if (_runnable.TryGetValue((name, version), out var cached) && cached.Expires > now)
            return cached.Closure;
        RunnableClosure closure;
        try
        {
            FrogResolution resolution = await FrogResolver.ResolveAsync(
                [new Froglet.ProjectSystem.FletProjectDependency(name, Froglet.ProjectSystem.FletVersionRange.Parse(version), 0)],
                new IndexSource(this), new FrogResolveOptions { Cooldown = TimeSpan.Zero, Now = _time.GetUtcNow() }, cancellation)
                .ConfigureAwait(false);
            string? reason = resolution.Packages.Select(package => FrogRunnableWorkspace.WhyNotRunnable(package.Name, package.Published))
                .FirstOrDefault(why => why is not null);
            closure = reason is not null
                ? new RunnableClosure(false, reason, [])
                : resolution.Packages.Count > FrogRunnableWorkspace.MaxPackages
                    ? new RunnableClosure(false, $"{name} {version} needs more than {FrogRunnableWorkspace.MaxPackages} packages.", [])
                    : new RunnableClosure(true, null, resolution.Packages.Select(package => new RunnablePackage(
                        package.Name, package.Version, package.Published.Integrity, $"/v1/packages/{package.Name}/{package.Version}.zip")).ToArray());
        }
        catch (FrogPackageException exception)
        {
            closure = new RunnableClosure(false, exception.Message, []);
        }
        if (_runnable.Count > 10_000)
            _runnable.Clear();
        _runnable[(name, version)] = (closure, now + 60_000);
        return closure;
    }

    /// <summary>The registry's indexes as the resolver reads them.</summary>
    private sealed class IndexSource(RegistryService registry) : IFrogIndexSource
    {
        public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
            registry.IndexAsync(name, cancellationToken);
    }

    // ───────────────────────────── downloads ─────────────────────────────

    /// <summary>Counts a download in memory; <see cref="FlushDownloadsAsync"/> writes the counts in a batch.</summary>
    public void CountDownload(string name, string version) => _downloads.AddOrUpdate((name, version), 1, (_, count) => count + 1);

    public async Task FlushDownloadsAsync(CancellationToken cancellation = default)
    {
        Dictionary<(string, string), long> batch = new();
        foreach ((string, string) key in _downloads.Keys.ToArray())
        {
            if (_downloads.TryRemove(key, out long count))
                batch[key] = count;
        }
        if (batch.Count == 0)
            return;
        try
        {
            await repository.AddDownloadsAsync(batch, cancellation).ConfigureAwait(false);
        }
        catch
        {
            // Put them back for the next flush rather than lose them.
            foreach (((string, string) key, long count) in batch)
                _downloads.AddOrUpdate(key, count, (_, existing) => existing + count);
            throw;
        }
    }
}
