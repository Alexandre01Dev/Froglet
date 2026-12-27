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

/// <summary>An owner as readers see it: an account or an organisation, its members, its verified domain, its packages.</summary>
public sealed record OwnerInfo(string Name, string Kind, string? DisplayName, bool Verified, OwnerDomain? Domain,
    IReadOnlyList<OrganisationMember> Members, IReadOnlyList<PackageSummary> Packages);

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
public sealed partial class RegistryService(RegistryOptions options, Repository repository, IBlobStore blobs, TimeProvider? time = null)
{
    public const string FrogletLibrary = "froglet-library";

    /// <summary>A package with no code that brings others (Docs/DESIGN-PACKS.md).</summary>
    public const string FrogletPack = "froglet-pack";

    /// <summary>The kind a described version is published as.</summary>
    public static string KindOf(FrogPublishedVersion entry) => entry.IsPack ? FrogletPack : FrogletLibrary;

    /// <summary>The kinds the registry knows (F1); only Froglet libraries are accepted today.</summary>
    public static readonly IReadOnlyList<string> Kinds = [FrogletLibrary, FrogletPack, "lilyframe-plugin", "native-c", "native-rust", "native-csharp"];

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

    /// <summary>
    /// Why <paramref name="user"/> may not take the new name <paramref name="name"/>, or null. A new package is
    /// <c>owner.name</c>: the owner exists (an account or an organisation) and the user is it or one of its members.
    /// Look-alikes are refused when owners are created (<see cref="OwnerRefusalAsync"/>), so two owners never look
    /// alike and <c>alice.json</c> next to <c>bob.json</c> is no typosquatting. Legacy names (no owner) are refused
    /// unless <see cref="RegistryOptions.LegacyNames"/>; then the old rules apply (reservations, prefixes, look-alikes).
    /// </summary>
    public async Task<string?> NameRefusalAsync(string name, User user, CancellationToken cancellation = default)
    {
        if (FletPackageNaming.Refusal(name, requireOwner: !options.LegacyNames) is { } invalid)
            return invalid;
        if (FletPackageNaming.OwnerOf(name) is { } owner)
        {
            (string Name, string? Owner, string Reason)? exact = await repository.ReservationAsync(name, cancellation).ConfigureAwait(false);
            if (exact is { } kept && kept.Name == name && kept.Owner != user.Name)
                return $"'{name}' is reserved ({kept.Reason}).";
            if (await repository.UserAsync(owner, cancellation).ConfigureAwait(false) is null &&
                await repository.OrganisationAsync(owner, cancellation).ConfigureAwait(false) is null)
            {
                return $"No account or organisation is named '{owner}': a package is published under its owner's name " +
                       $"(yours is '{user.Name}.{FletPackageNaming.ShortName(name)}').";
            }
            if (!await MayPublishUnderAsync(user, owner, cancellation).ConfigureAwait(false))
                return $"'{name}' is published under '{owner}', and '{user.Name}' is neither '{owner}' nor a member of it.";
            return null;
        }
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

    // ───────────────────────────── owners ─────────────────────────────

    /// <summary>Whether <paramref name="user"/> may publish under <paramref name="owner"/>: it is them, or an organisation they belong to.</summary>
    public async Task<bool> MayPublishUnderAsync(User user, string owner, CancellationToken cancellation = default) =>
        string.Equals(user.Name, owner, StringComparison.Ordinal) ||
        await repository.RoleAsync(owner, user.Id, cancellation).ConfigureAwait(false) is not null;

    /// <summary>
    /// Why a new account or organisation may not be named <paramref name="name"/>, or null. Accounts and organisations
    /// share one namespace, since both own packages. Refused: the language's owners (to everyone), the registry's
    /// reserved owners (to all but administrators), a name taken, the name of a package from before owners or of an
    /// alias (<c>import paged_map.x</c> would then read two ways), and a look-alike (typo, <c>0</c>/<c>o</c>,
    /// <c>1</c>/<c>l</c>, a dropped <c>_</c>) of an existing or reserved owner.
    /// </summary>
    public async Task<string?> OwnerRefusalAsync(string name, bool byAdmin, CancellationToken cancellation = default)
    {
        if (FletPackageNaming.IsLanguageOwner(name))
            return $"'{name}' is reserved for the language itself.";
        if (options.ReservedOwners.Contains(name, StringComparer.Ordinal) && !byAdmin)
            return $"'{name}' is reserved for the project's own packages.";
        if (await repository.UserAsync(name, cancellation).ConfigureAwait(false) is not null ||
            await repository.OrganisationAsync(name, cancellation).ConfigureAwait(false) is not null)
            return $"The name '{name}' is taken.";
        if (await repository.PackageAsync(name, cancellation).ConfigureAwait(false) is not null ||
            await repository.AliasAsync(name, cancellation).ConfigureAwait(false) is not null)
            return $"'{name}' is the name of a package from before owners: as an owner it would make 'import {name}.…' read two ways.";
        IEnumerable<string> others = (await repository.OwnerNamesAsync(cancellation).ConfigureAwait(false))
            .Concat(FletPackageNaming.LanguageOwners)
            .Concat(byAdmin ? [] : options.ReservedOwners);
        foreach (string other in others)
        {
            if (FrogNames.AreConfusable(name, other))
                return $"'{name}' is too close to the owner '{other}': a reader could take a package of one for a package of the other.";
        }
        return null;
    }

    /// <summary>Creates an organisation with <paramref name="firstAdmin"/> as its first admin.</summary>
    public async Task<Organisation> CreateOrganisationAsync(string name, string? displayName, User firstAdmin, bool byAdmin, string actor,
        CancellationToken cancellation = default)
    {
        if (!FletPackageNaming.IsValidOwner(name))
            throw new RegistryException(400, FletPackageNaming.Refusal(name + ".x") ?? $"'{name}' cannot own packages.");
        if (await OwnerRefusalAsync(name, byAdmin, cancellation).ConfigureAwait(false) is { } refusal)
            throw new RegistryException(409, refusal);
        if (displayName is { Length: > 80 })
            throw new RegistryException(400, "A display name has at most 80 characters.");
        if (await repository.CreateOrganisationAsync(name, displayName, firstAdmin.Id, actor, cancellation).ConfigureAwait(false) is null)
            throw new RegistryException(409, $"The name '{name}' is taken.");
        return (await repository.OrganisationAsync(name, cancellation).ConfigureAwait(false))!;
    }

    /// <summary>What a reader sees of an owner: who it is, its members, its badge, its packages.</summary>
    public async Task<OwnerInfo?> OwnerAsync(string name, CancellationToken cancellation = default)
    {
        User? user = await repository.UserAsync(name, cancellation).ConfigureAwait(false);
        Organisation? organisation = user is null ? await repository.OrganisationAsync(name, cancellation).ConfigureAwait(false) : null;
        if (user is null && organisation is null)
            return null;
        IReadOnlyList<OrganisationMember> members = organisation is null
            ? []
            : await repository.MembersAsync(organisation.Id, cancellation).ConfigureAwait(false);
        OwnerDomain? domain = await repository.DomainAsync(name, cancellation).ConfigureAwait(false);
        List<PackageSummary> packages = await repository.PackagesUnderAsync(name, cancellation).ConfigureAwait(false);
        return new OwnerInfo(name, organisation is null ? "user" : "organisation", user is not null ? user.DisplayName : organisation!.DisplayName,
            user?.IsVerified ?? false, domain is { IsVerified: true } ? domain : null, members, packages);
    }

    // ───────────────────────────── verified domains ─────────────────────────────

    /// <summary>
    /// Starts a domain claim for <paramref name="owner"/>: a fresh challenge the owner publishes as a DNS TXT record
    /// (<see cref="OwnerDomain.RecordName"/>, <see cref="OwnerDomain.RecordValue"/>). The badge shows once the record is
    /// checked (<see cref="DomainRecordMatches"/>) or an administrator records it.
    /// </summary>
    public async Task<OwnerDomain> ClaimDomainAsync(string owner, string domain, string actor, CancellationToken cancellation = default)
    {
        domain = domain.Trim().TrimEnd('.').ToLowerInvariant();
        if (!IsDomainName(domain))
            throw new RegistryException(400, $"'{domain}' is not a domain name (for example example.com).");
        if (await repository.UserAsync(owner, cancellation).ConfigureAwait(false) is null &&
            await repository.OrganisationAsync(owner, cancellation).ConfigureAwait(false) is null)
            throw new RegistryException(404, $"No account or organisation is named '{owner}'.");
        await repository.SetDomainChallengeAsync(owner, domain, Secrets.NewRandom()[..32], actor, cancellation).ConfigureAwait(false);
        return (await repository.DomainAsync(owner, cancellation).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Whether the TXT values found at <see cref="OwnerDomain.RecordName"/> prove the claim: one of them is exactly
    /// <see cref="OwnerDomain.RecordValue"/> (owner and challenge, so a record made for one owner proves nothing for
    /// another). The registry on the local network makes no outgoing request: there an administrator reads the record and
    /// records the result (<c>frogpkg admin domain verified</c>).
    /// </summary>
    public static bool DomainRecordMatches(OwnerDomain claim, IEnumerable<string> txtValues) =>
        txtValues.Any(value => string.Equals(value.Trim().Trim('"'), claim.RecordValue, StringComparison.Ordinal));

    /// <summary>A lowercase DNS name of at least two labels: letters, digits and inner hyphens, 253 characters at most.</summary>
    public static bool IsDomainName(string domain) =>
        domain.Length is > 3 and <= 253 && domain.Contains('.') &&
        domain.Split('.').All(label => label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' &&
                                       label.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'));

    // ───────────────────────────── aliases ─────────────────────────────

    /// <summary>
    /// Makes <paramref name="alias"/> an old name of <paramref name="target"/> (the migration to owners:
    /// <c>paged_map</c> → <c>frogengine.paged_map</c>). frog resolves the target for it, says it is deprecated and locks
    /// the canonical name; the old name's own versions stay served for frogs from before owners; nobody publishes under
    /// it any more. One step only: the target is an existing <c>owner.name</c> package that has not moved itself.
    /// </summary>
    public async Task SetAliasAsync(string alias, string target, string actor, CancellationToken cancellation = default)
    {
        if (!FletPackageNaming.IsValid(alias) || !FletPackageNaming.IsQualified(target) || alias == target)
            throw new RegistryException(400, "An alias is an old name pointing at a different owner.name package.");
        if (await repository.PackageAsync(target, cancellation).ConfigureAwait(false) is null)
            throw new RegistryException(404, $"'{target}' does not exist: publish it before pointing '{alias}' at it.");
        if (await repository.AliasAsync(target, cancellation).ConfigureAwait(false) is { } moved)
            throw new RegistryException(409, $"'{target}' itself moved to '{moved.Target}': point '{alias}' there.");
        if ((await repository.AliasesOfAsync(alias, cancellation).ConfigureAwait(false)).Count > 0)
            throw new RegistryException(409, $"Other names point at '{alias}': an alias never points at an alias.");
        await repository.SetAliasAsync(alias, target, actor, cancellation).ConfigureAwait(false);
        _indexCache.TryRemove(alias, out _);
    }

    // ───────────────────────────── publish ─────────────────────────────

    // Validation runs before any blob or version is committed. A timeout is indeterminate,
    // never a reason to accept the package or to echo the validator's input.
    internal static T ValidateBeforeWrite<T>(Func<T> validate)
    {
        try
        {
            return validate();
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            throw new RegistryException(503,
                "Package validation timed out before storage. Check the version index and contact the operator before retrying.");
        }
    }

    /// <summary>
    /// Publishes an archive for <paramref name="caller"/>. Checks, in order: the token's scope, the archive and its
    /// manifest (the rules frog checks before sending), the name (reserved, owned, confusable), the signature (required
    /// once the publisher has a key, and made with one of their keys), then stores the archive under its SHA-256 and
    /// records the version in one transaction. A version published twice is a 409, whoever wins the race.
    /// </summary>
    public async Task<FrogPublishedVersion> PublishAsync(Caller caller, byte[] archive, string? signatureHeader, string? ip,
        CancellationToken cancellation = default, string? sourceHeader = null)
    {
        if (!caller.May(TokenScopes.Publish))
            throw new RegistryException(403, "This token may not publish (its scopes do not include 'publish').");
        FrogPublishedVersion entry;
        string name;
        try
        {
            (entry, name) = ValidateBeforeWrite(() =>
            {
                FrogPublishedVersion described = FrogFolderRegistry.Describe(archive, out string package, RegistryUrls);
                return (described, package);
            });
        }
        catch (FrogAiSkillException refusal)
        {
            // Kept for the administrators who review a refusal a publisher contests (frogpkg admin ai refusals).
            await repository.AuditAsync(caller.User.Name, "ai-refused", ArchiveTarget(archive),
                string.Join(" ", refusal.Refusals.Select(item => $"{item.Path}:{item.Finding.Code}@{item.Finding.Line}")), ip, cancellation).ConfigureAwait(false);
            throw new RegistryException(400, refusal.Message + " " + refusal.Hint);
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

        if (await repository.AliasAsync(name, cancellation).ConfigureAwait(false) is { } moved)
            throw new RegistryException(403, $"'{name}' moved to '{moved.Target}': publish its new versions there (name {moved.Target} in the manifest).");
        string? owner = FletPackageNaming.OwnerOf(name);
        PackageSummary? existing = await repository.PackageAsync(name, cancellation).ConfigureAwait(false);
        if (existing is null)
        {
            if (await NameRefusalAsync(name, caller.User, cancellation).ConfigureAwait(false) is { } refusal)
                throw new RegistryException(403, refusal);
        }
        else
        {
            if (owner is not null)
            {
                // An owner.name package belongs to its owner: the account itself, or every member of the organisation.
                if (!await MayPublishUnderAsync(caller.User, owner, cancellation).ConfigureAwait(false))
                    throw new RegistryException(403, $"'{name}' belongs to '{owner}': only '{owner}' and its members publish new versions.");
            }
            else
            {
                List<string> owners = await repository.OwnersAsync(name, primary: true, cancellation).ConfigureAwait(false);
                if (!owners.Contains(caller.User.Name, StringComparer.Ordinal))
                    throw new RegistryException(403, $"'{name}' belongs to {string.Join(", ", owners)}: only its owners publish new versions.");
            }
            // A name is a library or a pack for all its versions: the two are imported differently.
            if (existing.Kind != KindOf(entry))
                throw new RegistryException(400, $"'{name}' is a {existing.Kind}, and this version would make it a {KindOf(entry)}.");
        }
        // A new version names its dependencies by their current names: an old name that moved is refused here, with the
        // new one, so what is published from now on never needs an alias.
        foreach (string dependency in entry.Dependencies.Keys)
        {
            if (await repository.AliasAsync(dependency, cancellation).ConfigureAwait(false) is { } old)
                throw new RegistryException(400, $"'{name}' depends on '{dependency}', an old name of '{old.Target}': depend on '{old.Target}' (frog migrate rewrites it).");
        }

        if (entry.IsPack)
        {
            try
            {
                await FrogPackRules.CheckMembersAsync(name, entry, new IndexSource(this), cancellation).ConfigureAwait(false);
            }
            catch (FrogPackageException exception)
            {
                throw new RegistryException(400, exception.Hint is null ? exception.Message : exception.Message + " " + exception.Hint);
            }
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

        // The commit and tag it was published from (Frog-Source): the publisher's word, kept when well formed.
        FrogPublishedSource? source = sourceHeader is null ? null : FrogSources.FromHeader(sourceHeader) ??
            throw new RegistryException(400, $"The {FrogSources.Header} header is malformed.");

        DateTimeOffset now = _time.GetUtcNow();
        entry = entry with { Publisher = caller.User.Name, PublishedAt = now, Signature = signature, Source = source };
        // Content-addressed: two racing publishes of the same name and version never overwrite each other's bytes.
        await blobs.PutAsync(ArchiveKey(entry.Integrity), archive, "application/zip", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        string? readme = ReadReadme(archive);
        // An owner.name package's publishers are its owner's members, checked above; the per-package owner list only
        // governs legacy names.
        InsertResult result = await repository.InsertVersionAsync(name, KindOf(entry), entry, caller.User.Id, readme, ip, cancellation,
            checkOwners: owner is null, skillReviews: SkillReviewRecords(name, entry.Version, archive)).ConfigureAwait(false);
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
        if (FletPackageNaming.OwnerOf(name) is { } owner)
        {
            if (!await MayPublishUnderAsync(user, owner, cancellation).ConfigureAwait(false))
                throw new RegistryException(403, $"Only '{owner}' and its members may do this to '{name}'.");
            return;
        }
        List<string> owners = await repository.OwnersAsync(name, primary: true, cancellation).ConfigureAwait(false);
        if (!owners.Contains(user.Name, StringComparer.Ordinal))
            throw new RegistryException(403, $"Only the owners of '{name}' may do this.");
    }

    // ───────────────────────────── v1 index ─────────────────────────────

    /// <summary>
    /// The package index of protocol v1, as frog reads it, or null. Cached for a few seconds per node. An old name that
    /// moved carries <see cref="FrogPackageIndex.MovedTo"/> next to its own versions (still served to frogs from before
    /// owners); an <c>owner.name</c> package lists its owner as its owner.
    /// </summary>
    public async Task<FrogPackageIndex?> IndexAsync(string name, CancellationToken cancellation = default)
    {
        List<VersionRecord> versions = await repository.VersionsAsync(name, c: cancellation).ConfigureAwait(false);
        PackageAlias? alias = await repository.AliasAsync(name, cancellation).ConfigureAwait(false);
        if (versions.Count == 0 && alias is null)
            return null;
        List<string> owners = FletPackageNaming.OwnerOf(name) is { } owner
            ? [owner]
            : await repository.OwnersAsync(name, c: cancellation).ConfigureAwait(false);
        IReadOnlyList<FrogPublishedVersion> entries = await WithQuarantineAsync(name, versions.Select(version => version.Entry).ToArray(), cancellation)
            .ConfigureAwait(false);
        return new FrogPackageIndex(name, entries, owners.Count == 0 ? null : owners, alias?.Target);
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

    /// <summary>
    /// What the pack <paramref name="name"/> <paramref name="version"/> brings today (Docs/DESIGN-PACKS.md §5): each
    /// member with its range and the newest version that fits, its capabilities, its signer, its owner, whether it is
    /// yanked and whether it is <c>young</c> (published within the cooldown: <c>frog add</c> asks before taking it, or
    /// takes an older one); the packages the members bring in turn; and the pack's declared capabilities. When the
    /// members do not resolve together any more, <c>error</c> says why and nothing is resolved.
    /// </summary>
    public async Task<Dictionary<string, object?>?> PackContentsAsync(string name, string version, CancellationToken cancellation = default)
    {
        if (await PackOfAsync(name, version, cancellation).ConfigureAwait(false) is not { } pack)
            return null;
        Dictionary<string, object?> Describe(PackPackage package) => new()
        {
            ["young"] = package.Young,
            ["name"] = package.Name,
            ["version"] = package.Version,
            ["kind"] = package.Kind,
            ["capabilities"] = package.Capabilities,
            ["signer"] = package.Signer,
            ["owner"] = package.Owner,
            ["publisher"] = package.Publisher,
            ["yanked"] = package.Yanked,
        };
        return new Dictionary<string, object?>
        {
            ["version"] = pack.Version,
            ["capabilities"] = pack.Capabilities,
            ["members"] = pack.Members.Select(member => new Dictionary<string, object?>
            {
                ["name"] = member.Name,
                ["range"] = member.Range,
                ["resolved"] = member.Resolved is { } resolved ? Describe(resolved) : null,
            }).ToArray(),
            ["brings"] = pack.Brings?.Select(Describe).ToArray(),
            ["error"] = pack.Error,
        };
    }

    /// <summary>
    /// What the pack <paramref name="name"/> <paramref name="version"/> brings today, as <see cref="PackContentsAsync"/>
    /// says it (the API) and the package page shows it; null when that version is not a pack's.
    /// </summary>
    public async Task<PackContents?> PackOfAsync(string name, string version, CancellationToken cancellation = default)
    {
        FrogPackageIndex? index = await IndexAsync(name, cancellation).ConfigureAwait(false);
        if (index?.Find(version) is not { IsPack: true } pack)
            return null;
        List<FletProjectDependency> members = [];
        foreach ((string member, string range) in pack.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (FletVersionRange.TryParse(range, out FletVersionRange? parsed))
                members.Add(new FletProjectDependency(member, parsed!, 0));
        }
        FrogResolution? resolution = null;
        string? error = null;
        try
        {
            resolution = await FrogResolver.ResolveAsync(members, new IndexSource(this),
                new FrogResolveOptions { RootLabel = $"the pack {name}" }, cancellation).ConfigureAwait(false);
        }
        catch (FrogPackageException exception)
        {
            error = exception.Message;
        }

        DateTimeOffset now = _time.GetUtcNow();
        PackPackage Describe(FrogResolvedPackage package) => new(
            package.Name, package.Version, package.Published.Kind, package.Published.DeclaredCapabilities,
            package.Published.Signature?.KeyId, FletPackageNaming.OwnerOf(package.Name), package.Published.Publisher,
            package.Published.Yanked, FrogCooldown.IsTooNew(package.Published, FrogCooldown.Default, now));
        return new PackContents(
            version,
            pack.DeclaredCapabilities,
            members.Select(member => new PackMember(member.Name, member.Range.Text,
                resolution?.Packages.FirstOrDefault(package => package.Name == member.Name) is { } resolved ? Describe(resolved) : null)).ToArray(),
            // What the members depend on in turn: installed with them, imported only by them.
            resolution?.Packages.Where(package => members.All(member => member.Name != package.Name)).Select(Describe).ToArray(),
            error);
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

/// <summary>What a pack's version brings today (<see cref="RegistryService.PackOfAsync"/>).</summary>
/// <param name="Version">Published pack version.</param>
/// <param name="Capabilities">Capabilities declared by the pack.</param>
/// <param name="Members">Direct members of the pack.</param>
/// <param name="Brings">What the members depend on in turn; null when they do not resolve together.</param>
/// <param name="Error">Why the members do not resolve together any more, or null.</param>
public sealed record PackContents(string Version, IReadOnlyList<string> Capabilities, IReadOnlyList<PackMember> Members,
    IReadOnlyList<PackPackage>? Brings, string? Error);

/// <summary>A member of a pack: its range, and the newest version that fits (null when nothing resolves).</summary>
public sealed record PackMember(string Name, string Range, PackPackage? Resolved);

/// <summary>
/// A package a pack brings, at the version it takes today: <see cref="Young"/> when published within the cooldown
/// (<c>frog add</c> asks before taking it).
/// </summary>
public sealed record PackPackage(string Name, string Version, string? Kind, IReadOnlyList<string> Capabilities, string? Signer,
    string? Owner, string? Publisher, bool Yanked, bool Young);
