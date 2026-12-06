using System.Data.Common;
using Froglet.Packages;
using Froglet.Registry.Security;

namespace Froglet.Registry.Store;

public sealed record User(long Id, string Name, string? DisplayName, string? PasswordHash, bool IsAdmin, long? VerifiedAt,
    string? VerifiedBy, bool Disabled, long CreatedAt)
{
    public bool IsVerified => VerifiedAt is not null;
}

public sealed record ApiToken(long Id, long UserId, string Label, TokenScopes Scopes, IReadOnlyList<string>? Packages,
    long CreatedAt, long? ExpiresAt, long? LastUsedAt, long? RevokedAt)
{
    public bool IsActive(long now) => RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);

    /// <summary>
    /// Whether the token may act on <paramref name="package"/>: no list means every package of its owner; a list holds
    /// names and <c>owner.*</c> patterns (<see cref="Froglet.Packages.FrogRegistryTokens.Covers"/>).
    /// </summary>
    public bool Covers(string package) => Froglet.Packages.FrogRegistryTokens.Covers(Packages, package);

    /// <summary>Whether the token may read <paramref name="package"/> on a private registry: read or publish, and covered.</summary>
    public bool MayRead(string package) => (Scopes & (TokenScopes.Read | TokenScopes.Publish)) != 0 && Covers(package);
}

public sealed record SigningKey(long Id, long UserId, string KeyId, string PublicKey, string? Label, long CreatedAt, long? RevokedAt);

public sealed record PackageSummary(string Name, string Kind, string? Latest, string? Description, string? Keywords,
    long Downloads, long CreatedAt, long UpdatedAt, string? Commands = null);

public sealed record VersionRecord(string Package, string Version, FrogPublishedVersion Entry, long PublishedAt,
    string? Publisher, bool Yanked, long? YankedAt, string? Readme, string DocStatus, long Downloads);

public sealed record AuditEntry(long Id, long At, string? Actor, string Action, string? Target, string? Detail);

public sealed record Job(long Id, string Kind, string Payload, int Attempts);

public sealed record Dependent(string Package, string Version, string Range, string Kind = RegistryService.FrogletLibrary);

/// <summary>What recording a published version did.</summary>
public enum InsertResult
{
    Inserted,
    /// <summary>The version exists already: versions are immutable.</summary>
    VersionExists,
    /// <summary>The package exists (another publish created it meanwhile) and the publisher does not own it.</summary>
    NotOwner
}

/// <summary>Every query of the registry, over <see cref="RegistryDb"/>: the only place SQL is written.</summary>
public sealed partial class Repository(RegistryDb db)
{
    public RegistryDb Db => db;

    private const string UserColumns = "id, name, display_name, password_hash, is_admin, verified_at, verified_by, disabled, created_at";

    private static User ReadUser(DbDataReader r) => new(r.Long(0), r.GetString(1), r.TextOrNull(2), r.TextOrNull(3), r.Flag(4),
        r.LongOrNull(5), r.TextOrNull(6), r.Flag(7), r.Long(8));

    // ───────────────────────────── users ─────────────────────────────

    public Task<User?> UserAsync(string name, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync($"SELECT {UserColumns} FROM users WHERE name = @n", ReadUser, "@n", name), c);

    public Task<User?> UserByIdAsync(long id, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync($"SELECT {UserColumns} FROM users WHERE id = @id", ReadUser, "@id", id), c);

    public Task<long> CreateUserAsync(string name, string? passwordHash, bool isAdmin, CancellationToken c = default) =>
        db.WriteAsync(async s => Convert.ToInt64(await s.ScalarAsync(
            "INSERT INTO users (name, password_hash, is_admin, created_at) VALUES (@n, @p, @a, @t) RETURNING id",
            "@n", name, "@p", passwordHash, "@a", isAdmin ? 1 : 0, "@t", RegistryDb.Now())), c);

    public Task SetPasswordAsync(long userId, string hash, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            await s.ExecuteAsync("UPDATE users SET password_hash = @p WHERE id = @id", "@p", hash, "@id", userId);
            // A new password ends every other session.
            await s.ExecuteAsync("DELETE FROM sessions WHERE user_id = @id", "@id", userId);
        }, c);

    public Task SetVerifiedAsync(string name, string? by, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE users SET verified_at = @t, verified_by = @b WHERE name = @n",
            "@t", by is null ? null : RegistryDb.Now(), "@b", by, "@n", name), c);

    public Task<long> UserCountAsync(CancellationToken c = default) =>
        db.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync("SELECT COUNT(*) FROM users")), c);

    // ───────────────────────────── sessions ─────────────────────────────

    public Task CreateSessionAsync(string idHash, long userId, string csrf, long expiresAt, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync(
            "INSERT INTO sessions (id_hash, user_id, csrf, created_at, expires_at) VALUES (@h, @u, @c, @t, @e)",
            "@h", idHash, "@u", userId, "@c", csrf, "@t", RegistryDb.Now(), "@e", expiresAt), c);

    public Task<(User User, string Csrf, long ExpiresAt)?> SessionAsync(string idHash, CancellationToken c = default) =>
        db.ReadAsync(async s =>
        {
            List<(User, string, long)> rows = await s.QueryAsync(
                $"SELECT u.id, u.name, u.display_name, u.password_hash, u.is_admin, u.verified_at, u.verified_by, u.disabled, u.created_at, " +
                "x.csrf, x.expires_at FROM sessions x JOIN users u ON u.id = x.user_id WHERE x.id_hash = @h",
                r => (ReadUser(r), r.GetString(9), r.Long(10)), "@h", idHash);
            return rows.Count == 0 ? ((User, string, long)?)null : rows[0];
        }, c);

    public Task DeleteSessionAsync(string idHash, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("DELETE FROM sessions WHERE id_hash = @h", "@h", idHash), c);

    public Task<int> PurgeExpiredAsync(CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            int sessions = await s.ExecuteAsync("DELETE FROM sessions WHERE expires_at <= @t", "@t", now);
            int counters = await s.ExecuteAsync("DELETE FROM rate_counters WHERE window_start < @t", "@t", now - 86_400_000);
            return sessions + counters;
        }, c);

    // ───────────────────────────── API tokens ─────────────────────────────

    private const string TokenColumns = "id, user_id, label, scopes, packages, created_at, expires_at, last_used_at, revoked_at";

    private static ApiToken ReadToken(DbDataReader r) => new(r.Long(0), r.Long(1), r.GetString(2), (TokenScopes)r.Long(3),
        r.TextOrNull(4)?.Split(',', StringSplitOptions.RemoveEmptyEntries), r.Long(5), r.LongOrNull(6), r.LongOrNull(7), r.LongOrNull(8));

    public Task<long> CreateTokenAsync(long userId, string hash, string label, TokenScopes scopes, IReadOnlyList<string>? packages,
        long? expiresAt, CancellationToken c = default) =>
        db.WriteAsync(async s => Convert.ToInt64(await s.ScalarAsync(
            "INSERT INTO api_tokens (user_id, hash, label, scopes, packages, created_at, expires_at) " +
            "VALUES (@u, @h, @l, @s, @p, @t, @e) RETURNING id",
            "@u", userId, "@h", hash, "@l", label, "@s", (long)scopes,
            "@p", packages is { Count: > 0 } ? string.Join(',', packages) : null, "@t", RegistryDb.Now(), "@e", expiresAt)), c);

    /// <summary>The token with this hash and its owner, if any (active or not: the caller decides).</summary>
    public Task<(ApiToken Token, User User)?> TokenAsync(string hash, CancellationToken c = default) =>
        db.ReadAsync(async s =>
        {
            List<(ApiToken, User)> rows = await s.QueryAsync(
                "SELECT t.id, t.user_id, t.label, t.scopes, t.packages, t.created_at, t.expires_at, t.last_used_at, t.revoked_at, " +
                "u.id, u.name, u.display_name, u.password_hash, u.is_admin, u.verified_at, u.verified_by, u.disabled, u.created_at " +
                "FROM api_tokens t JOIN users u ON u.id = t.user_id WHERE t.hash = @h",
                r => (ReadToken(r), new User(r.Long(9), r.GetString(10), r.TextOrNull(11), r.TextOrNull(12), r.Flag(13),
                    r.LongOrNull(14), r.TextOrNull(15), r.Flag(16), r.Long(17))), "@h", hash);
            return rows.Count == 0 ? ((ApiToken, User)?)null : rows[0];
        }, c);

    public Task TouchTokenAsync(long id, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE api_tokens SET last_used_at = @t WHERE id = @id", "@t", RegistryDb.Now(), "@id", id), c);

    public Task<List<ApiToken>> TokensAsync(long userId, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync($"SELECT {TokenColumns} FROM api_tokens WHERE user_id = @u ORDER BY id DESC", ReadToken, "@u", userId), c);

    public Task<int> RevokeTokenAsync(long userId, long tokenId, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE api_tokens SET revoked_at = @t WHERE id = @id AND user_id = @u AND revoked_at IS NULL",
            "@t", RegistryDb.Now(), "@id", tokenId, "@u", userId), c);

    // ───────────────────────────── signing keys ─────────────────────────────

    private const string KeyColumns = "id, user_id, key_id, public_key, label, created_at, revoked_at";

    private static SigningKey ReadKey(DbDataReader r) => new(r.Long(0), r.Long(1), r.GetString(2), r.GetString(3), r.TextOrNull(4),
        r.Long(5), r.LongOrNull(6));

    public Task AddKeyAsync(long userId, string keyId, string publicKey, string? label, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync(
            "INSERT INTO signing_keys (user_id, key_id, public_key, label, created_at) VALUES (@u, @k, @p, @l, @t)",
            "@u", userId, "@k", keyId, "@p", publicKey, "@l", label, "@t", RegistryDb.Now()), c);

    public Task<List<SigningKey>> KeysAsync(long userId, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync($"SELECT {KeyColumns} FROM signing_keys WHERE user_id = @u ORDER BY id", ReadKey, "@u", userId), c);

    public Task<SigningKey?> KeyAsync(string keyId, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync($"SELECT {KeyColumns} FROM signing_keys WHERE key_id = @k", ReadKey, "@k", keyId), c);

    public Task<int> RevokeKeyAsync(long userId, string keyId, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE signing_keys SET revoked_at = @t WHERE key_id = @k AND user_id = @u AND revoked_at IS NULL",
            "@t", RegistryDb.Now(), "@k", keyId, "@u", userId), c);

    // ───────────────────────────── packages and versions ─────────────────────────────

    private const string PackageColumns = "name, kind, latest, description, keywords, downloads, created_at, updated_at, commands";

    private static PackageSummary ReadPackage(DbDataReader r) => new(r.GetString(0), r.GetString(1), r.TextOrNull(2), r.TextOrNull(3),
        r.TextOrNull(4), r.Long(5), r.Long(6), r.Long(7), r.TextOrNull(8));

    private const string VersionColumns =
        "v.package, v.version, v.entry_json, v.published_at, u.name, v.yanked, v.yanked_at, v.readme, v.doc_status, v.downloads";

    private static VersionRecord ReadVersion(DbDataReader r)
    {
        FrogPublishedVersion entry = FrogJsonAccess.ReadVersion(r.GetString(2));
        bool yanked = r.Flag(5);
        return new VersionRecord(r.GetString(0), r.GetString(1), entry with { Yanked = yanked }, r.Long(3), r.TextOrNull(4), yanked,
            r.LongOrNull(6), r.TextOrNull(7), r.GetString(8), r.Long(9));
    }

    public Task<PackageSummary?> PackageAsync(string name, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.FirstAsync($"SELECT {PackageColumns} FROM packages WHERE name = @n", ReadPackage, "@n", name), c);

    /// <summary>Every version of a package, oldest first by SemVer (sorted here: SQL cannot order SemVer).</summary>
    public async Task<List<VersionRecord>> VersionsAsync(string name, bool primary = false, CancellationToken c = default)
    {
        List<VersionRecord> versions = await (primary ? db : db.ForReads).ReadAsync(s => s.QueryAsync(
            $"SELECT {VersionColumns} FROM versions v LEFT JOIN users u ON u.id = v.publisher_id WHERE v.package = @n",
            ReadVersion, "@n", name), c).ConfigureAwait(false);
        versions.Sort((left, right) => left.Entry.SemanticVersion.CompareTo(right.Entry.SemanticVersion));
        return versions;
    }

    public Task<VersionRecord?> VersionAsync(string name, string version, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.FirstAsync(
            $"SELECT {VersionColumns} FROM versions v LEFT JOIN users u ON u.id = v.publisher_id WHERE v.package = @n AND v.version = @v",
            ReadVersion, "@n", name, "@v", version), c);

    public Task<List<string>> OwnersAsync(string name, bool primary = false, CancellationToken c = default) =>
        (primary ? db : db.ForReads).ReadAsync(s => s.QueryAsync(
            "SELECT u.name FROM package_owners o JOIN users u ON u.id = o.user_id WHERE o.package = @n ORDER BY u.name",
            r => r.GetString(0), "@n", name), c);

    /// <summary>
    /// The first owner account (by name) of each of <paramref name="names"/> that has one: whose avatar a card shows
    /// for a package without an owner in its name. One query for a list of cards (at most 100 names).
    /// </summary>
    public Task<Dictionary<string, string>> FirstOwnersAsync(IReadOnlyList<string> names, CancellationToken c = default)
    {
        if (names.Count == 0)
            return Task.FromResult(new Dictionary<string, string>(StringComparer.Ordinal));
        if (names.Count > 100)
            throw new ArgumentOutOfRangeException(nameof(names), "at most 100 packages at once");
        object?[] parameters = new object?[names.Count * 2];
        for (int i = 0; i < names.Count; i++)
        {
            parameters[2 * i] = "@p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            parameters[2 * i + 1] = names[i];
        }
        string list = string.Join(", ", Enumerable.Range(0, names.Count).Select(i => (string)parameters[2 * i]!));
        string sql = "SELECT o.package, MIN(u.name) FROM package_owners o JOIN users u ON u.id = o.user_id " +
                     $"WHERE o.package IN ({list}) GROUP BY o.package";
        return db.ForReads.ReadAsync(async s =>
            (await s.QueryAsync(sql, r => (Package: r.GetString(0), Owner: r.GetString(1)), parameters))
                .ToDictionary(row => row.Package, row => row.Owner, StringComparer.Ordinal), c);
    }

    public Task<List<PackageSummary>> PackagesOfAsync(long userId, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.QueryAsync(
            $"SELECT p.name, p.kind, p.latest, p.description, p.keywords, p.downloads, p.created_at, p.updated_at, p.commands " +
            "FROM packages p JOIN package_owners o ON o.package = p.name WHERE o.user_id = @u ORDER BY p.name", ReadPackage, "@u", userId), c);

    public Task<List<PackageSummary>> RecentAsync(int limit, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.QueryAsync($"SELECT {PackageColumns} FROM packages ORDER BY updated_at DESC LIMIT @l",
            ReadPackage, "@l", limit), c);

    public Task<List<PackageSummary>> PopularAsync(int limit, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.QueryAsync($"SELECT {PackageColumns} FROM packages ORDER BY downloads DESC, name LIMIT @l",
            ReadPackage, "@l", limit), c);

    public Task<long> PackageCountAsync(CancellationToken c = default) =>
        db.ForReads.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync("SELECT COUNT(*) FROM packages")), c);

    public Task<long> VersionCountAsync(CancellationToken c = default) =>
        db.ForReads.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync("SELECT COUNT(*) FROM versions")), c);

    /// <summary>Downloads of every package: the sum of the packages' counts, the same numbers the cards show.</summary>
    public Task<long> DownloadTotalAsync(CancellationToken c = default) =>
        db.ForReads.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync("SELECT COALESCE(SUM(downloads), 0) FROM packages") ?? 0L), c);

    /// <summary>Every package name: for the typosquatting check and the registry's <c>llms.txt</c>.</summary>
    public Task<List<string>> PackageNamesAsync(CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync("SELECT name FROM packages ORDER BY name", r => r.GetString(0)), c);

    /// <summary>
    /// Search by name, keywords and description, ranked as the folder registry ranks (exact, prefix, substring,
    /// keyword, description), then by downloads. The text is matched literally: <c>%</c> and <c>_</c> are escaped.
    /// </summary>
    public Task<List<PackageSummary>> SearchAsync(string query, int limit, CancellationToken c = default)
    {
        string needle = FrogText.Fold(query.Trim());
        if (needle.Length == 0)
            return RecentAsync(limit, c);
        string like = needle.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        const string Escape = " ESCAPE '\\'";
        string sql =
            $"SELECT {PackageColumns}, CASE " +
            "WHEN name = @exact THEN 100 " +
            $"WHEN name LIKE @prefix{Escape} THEN 80 " +
            $"WHEN name LIKE @any{Escape} THEN 60 " +
            $"WHEN LOWER(COALESCE(commands, '')) LIKE @any{Escape} THEN 50 " +
            $"WHEN LOWER(COALESCE(keywords, '')) LIKE @any{Escape} THEN 40 " +
            "ELSE 20 END AS score FROM packages WHERE " +
            $"name LIKE @any{Escape} OR LOWER(COALESCE(commands, '')) LIKE @any{Escape} OR LOWER(COALESCE(keywords, '')) LIKE @any{Escape} OR LOWER(COALESCE(description, '')) LIKE @any{Escape} " +
            "ORDER BY score DESC, downloads DESC, name LIMIT @l";
        return db.ForReads.ReadAsync(s => s.QueryAsync(sql, ReadPackage, "@exact", needle, "@prefix", like + "%", "@any", "%" + like + "%",
            "@l", limit), c);
    }

    /// <summary>Packages whose some version depends on <paramref name="name"/>, with the newest such version and its range.</summary>
    public async Task<List<Dependent>> DependentsAsync(string name, int limit, CancellationToken c = default)
    {
        List<Dependent> rows = await db.ForReads.ReadAsync(s => s.QueryAsync(
            "SELECT d.package, d.version, d.version_range, p.kind FROM dependencies d JOIN packages p ON p.name = d.package " +
            "WHERE d.dependency = @n ORDER BY d.package LIMIT @l",
            r => new Dependent(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)), "@n", name, "@l", limit * 20), c).ConfigureAwait(false);
        return rows.GroupBy(row => row.Package, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(row => row.Version, SemVerComparer.Instance).First())
            .Take(limit).ToList();
    }

    /// <summary>
    /// Records a published version in one transaction: the package row (created if new, with its owner), the
    /// version, its dependencies, the audit line, and the docs job. Returns false when the version already exists
    /// (another node published it first: versions are immutable).
    /// </summary>
    public Task<InsertResult> InsertVersionAsync(string name, string kind, FrogPublishedVersion entry, long publisherId,
        string? readme, string? ip, CancellationToken c = default, bool checkOwners = true, IReadOnlyList<SkillReviewRecord>? skillReviews = null) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            object? exists = await s.ScalarAsync("SELECT 1 FROM versions WHERE package = @n AND version = @v", "@n", name, "@v", entry.Version);
            if (exists is not null)
                return InsertResult.VersionExists;
            // Ownership is decided again inside the transaction: two first publishes of one new name may race, and the
            // loser must not slip a version into the winner's package (nor fail on the unique name).
            if (await s.ScalarAsync("SELECT 1 FROM packages WHERE name = @n", "@n", name) is null)
            {
                await s.ExecuteAsync("INSERT INTO packages (name, kind, created_at, updated_at) VALUES (@n, @k, @t, @t)",
                    "@n", name, "@k", kind, "@t", now);
                await s.ExecuteAsync("INSERT INTO package_owners (package, user_id, added_at) VALUES (@n, @u, @t)",
                    "@n", name, "@u", publisherId, "@t", now);
            }
            else if (checkOwners && await s.ScalarAsync("SELECT 1 FROM package_owners WHERE package = @n AND user_id = @u", "@n", name, "@u", publisherId) is null)
            {
                return InsertResult.NotOwner;
            }
            await s.ExecuteAsync(
                "INSERT INTO versions (package, version, integrity, size, entry_json, published_at, publisher_id, readme) " +
                "VALUES (@n, @v, @i, @s, @j, @t, @u, @r)",
                "@n", name, "@v", entry.Version, "@i", entry.Integrity, "@s", entry.Size, "@j", FrogJsonAccess.Write(entry),
                "@t", now, "@u", publisherId, "@r", readme);
            foreach ((string dependency, string range) in entry.Dependencies)
            {
                await s.ExecuteAsync("INSERT INTO dependencies (package, version, dependency, version_range) VALUES (@n, @v, @d, @r)",
                    "@n", name, "@v", entry.Version, "@d", dependency, "@r", range);
            }
            await InsertSkillReviewsAsync(s, name, entry.Version, skillReviews ?? []);
            await RefreshLatestAsync(s, name, now);
            await AuditAsync(s, null, "publish", $"{name}@{entry.Version}", entry.Integrity, ip, publisherId);
            await EnqueueAsync(s, "docs", $"{name}@{entry.Version}", now);
            await EnqueueAsync(s, "mirror", name, now);
            return InsertResult.Inserted;
        }, c);

    /// <summary>Recomputes a package's latest release, description and keywords after a publish or a yank.</summary>
    private static async Task RefreshLatestAsync(RegistryDb.Session s, string name, long now)
    {
        List<(string Version, string Json, bool Yanked)> versions = await s.QueryAsync(
            "SELECT version, entry_json, yanked FROM versions WHERE package = @n", r => (r.GetString(0), r.GetString(1), r.Flag(2)), "@n", name);
        FrogPackageIndex index = new(name, versions.Select(v => FrogJsonAccess.ReadVersion(v.Json) with { Yanked = v.Yanked }).ToArray());
        FrogPublishedVersion? latest = index.Latest;
        await s.ExecuteAsync("UPDATE packages SET latest = @l, description = @d, keywords = @k, commands = @c, updated_at = @t WHERE name = @n",
            "@l", latest?.Version, "@d", latest?.Description, "@k", latest?.Keywords is { Count: > 0 } k ? string.Join(' ', k) : null,
            "@c", latest?.Commands is { Count: > 0 } commands ? string.Join(' ', commands.Select(command => command.Name)) : null,
            "@t", now, "@n", name);
    }

    public Task<bool> SetYankedAsync(string name, string version, bool yanked, long actorId, string? ip, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            int changed = await s.ExecuteAsync(
                "UPDATE versions SET yanked = @y, yanked_at = @t, yanked_by = @u WHERE package = @n AND version = @v AND yanked <> @y",
                "@y", yanked ? 1 : 0, "@t", yanked ? now : null, "@u", yanked ? actorId : null, "@n", name, "@v", version);
            if (changed == 0)
                return false;
            await RefreshLatestAsync(s, name, now);
            await AuditAsync(s, null, yanked ? "yank" : "unyank", $"{name}@{version}", null, ip, actorId);
            await EnqueueAsync(s, "mirror", name, now);
            return true;
        }, c);

    public Task<bool> AddOwnerAsync(string name, long userId, long actorId, string? ip, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            if (await s.ScalarAsync("SELECT 1 FROM package_owners WHERE package = @n AND user_id = @u", "@n", name, "@u", userId) is not null)
                return false;
            await s.ExecuteAsync("INSERT INTO package_owners (package, user_id, added_at) VALUES (@n, @u, @t)",
                "@n", name, "@u", userId, "@t", RegistryDb.Now());
            await AuditAsync(s, null, "owner-add", name, userId.ToString(System.Globalization.CultureInfo.InvariantCulture), ip, actorId);
            return true;
        }, c);

    /// <summary>Removes an owner, never the last one (a package always has someone who can yank it).</summary>
    public Task<bool> RemoveOwnerAsync(string name, long userId, long actorId, string? ip, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long count = Convert.ToInt64(await s.ScalarAsync("SELECT COUNT(*) FROM package_owners WHERE package = @n", "@n", name));
            if (count <= 1)
                return false;
            int removed = await s.ExecuteAsync("DELETE FROM package_owners WHERE package = @n AND user_id = @u", "@n", name, "@u", userId);
            if (removed > 0)
                await AuditAsync(s, null, "owner-remove", name, userId.ToString(System.Globalization.CultureInfo.InvariantCulture), ip, actorId);
            return removed > 0;
        }, c);

    public Task SetDocStatusAsync(string name, string version, string status, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE versions SET doc_status = @s WHERE package = @n AND version = @v",
            "@s", status, "@n", name, "@v", version), c);

    /// <summary>Adds counted downloads (a node's batch) to the versions, the packages and the daily table.</summary>
    public Task AddDownloadsAsync(IReadOnlyDictionary<(string Package, string Version), long> counts, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            int day = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 86_400);
            foreach (((string package, string version), long count) in counts)
            {
                await s.ExecuteAsync("UPDATE versions SET downloads = downloads + @c WHERE package = @n AND version = @v",
                    "@c", count, "@n", package, "@v", version);
                await s.ExecuteAsync("UPDATE packages SET downloads = downloads + @c WHERE name = @n", "@c", count, "@n", package);
                await s.ExecuteAsync(
                    "INSERT INTO downloads_daily (package, version, day, count) VALUES (@n, @v, @d, @c) " +
                    "ON CONFLICT (package, version, day) DO UPDATE SET count = downloads_daily.count + @c",
                    "@n", package, "@v", version, "@d", day, "@c", count);
            }
        }, c);

    /// <summary>
    /// A package's downloads in each of the last <paramref name="weeks"/> weeks of seven days, the oldest first; the
    /// last one ends with <paramref name="today"/> (a day number: Unix seconds / 86,400, as the daily table counts).
    /// </summary>
    public Task<long[]> WeeklyDownloadsAsync(string package, int weeks, int today, CancellationToken c = default) =>
        db.ForReads.ReadAsync(async s =>
        {
            long[] totals = new long[weeks];
            int first = today - weeks * 7 + 1;
            List<(long Day, long Count)> rows = await s.QueryAsync(
                "SELECT day, SUM(count) FROM downloads_daily WHERE package = @n AND day >= @f AND day <= @t GROUP BY day",
                r => (Convert.ToInt64(r.GetValue(0)), Convert.ToInt64(r.GetValue(1))), "@n", package, "@f", first, "@t", today);
            foreach ((long day, long count) in rows)
                totals[(day - first) / 7] += count;
            return totals;
        }, c);

    // ───────────────────────────── reserved names ─────────────────────────────

    /// <summary>
    /// The reservation that holds <paramref name="name"/>: its own, else the longest prefix reservation it starts with
    /// (a reserved name ending in <c>*</c>: <c>frog_*</c> holds <c>frog_gpu</c>), else null.
    /// </summary>
    public Task<(string Name, string? Owner, string Reason)?> ReservationAsync(string name, CancellationToken c = default) =>
        db.ReadAsync(async s =>
        {
            List<(string Name, string? Owner, string Reason)> rows = await s.QueryAsync(
                "SELECT r.name, u.name, r.reason FROM reserved_names r LEFT JOIN users u ON u.id = r.owner_id " +
                "WHERE r.name = @n OR r.name LIKE '%*'",
                r => (r.GetString(0), r.TextOrNull(1), r.GetString(2)), "@n", name);
            (string Name, string? Owner, string Reason)? held = null;
            foreach ((string Name, string? Owner, string Reason) row in rows)
            {
                if (row.Name == name)
                    return row;
                // Every other row ends in '*' (the query's LIKE).
                if (name.StartsWith(row.Name[..^1], StringComparison.Ordinal) &&
                    (held is null || row.Name.Length > held.Value.Name.Length))
                    held = row;
            }
            return held;
        }, c);

    public Task ReserveAsync(string name, long? ownerId, string reason, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            await s.ExecuteAsync("DELETE FROM reserved_names WHERE name = @n", "@n", name);
            await s.ExecuteAsync("INSERT INTO reserved_names (name, owner_id, reason, created_at) VALUES (@n, @o, @r, @t)",
                "@n", name, "@o", ownerId, "@r", reason, "@t", RegistryDb.Now());
            await AuditAsync(s, "admin", "reserve", name, reason, null, ownerId);
        }, c);

    // ───────────────────────────── audit ─────────────────────────────

    private static Task AuditAsync(RegistryDb.Session s, string? actorName, string action, string? target, string? detail, string? ip,
        long? actorId) =>
        s.ExecuteAsync("INSERT INTO audit_log (at, actor, action, target, detail, ip) VALUES (@t, @a, @x, @g, @d, @i)",
            "@t", RegistryDb.Now(), "@a", actorName ?? actorId?.ToString(System.Globalization.CultureInfo.InvariantCulture), "@x", action,
            "@g", target, "@d", detail, "@i", ip);

    public Task AuditAsync(string? actor, string action, string? target, string? detail, string? ip, CancellationToken c = default) =>
        db.WriteAsync(s => AuditAsync(s, actor, action, target, detail, ip, null), c);

    public Task<List<AuditEntry>> AuditLogAsync(string? target, int limit, CancellationToken c = default) =>
        db.ReadAsync(s => target is null
            ? s.QueryAsync("SELECT id, at, actor, action, target, detail FROM audit_log ORDER BY id DESC LIMIT @l",
                r => new AuditEntry(r.Long(0), r.Long(1), r.TextOrNull(2), r.GetString(3), r.TextOrNull(4), r.TextOrNull(5)), "@l", limit)
            : s.QueryAsync("SELECT id, at, actor, action, target, detail FROM audit_log WHERE target = @g ORDER BY id DESC LIMIT @l",
                r => new AuditEntry(r.Long(0), r.Long(1), r.TextOrNull(2), r.GetString(3), r.TextOrNull(4), r.TextOrNull(5)),
                "@g", target, "@l", limit), c);

    // ───────────────────────────── jobs ─────────────────────────────

    private static Task EnqueueAsync(RegistryDb.Session s, string kind, string payload, long now) =>
        s.ExecuteAsync("INSERT INTO jobs (kind, payload, status, run_after, created_at) VALUES (@k, @p, 'pending', @t, @t)",
            "@k", kind, "@p", payload, "@t", now);

    public Task EnqueueAsync(string kind, string payload, CancellationToken c = default) =>
        db.WriteAsync(s => EnqueueAsync(s, kind, payload, RegistryDb.Now()), c);

    /// <summary>
    /// Claims the next job that is due, for <paramref name="worker"/>: pending, or running but abandoned for more
    /// than <paramref name="lease"/> (its node died). On Postgres, rows other nodes are claiming are skipped.
    /// </summary>
    public Task<Job?> ClaimJobAsync(string worker, TimeSpan lease, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            List<Job> jobs = await s.QueryAsync(
                "SELECT id, kind, payload, attempts FROM jobs WHERE (status = 'pending' AND run_after <= @t) " +
                "OR (status = 'running' AND locked_at < @stale) ORDER BY id LIMIT 1" + s.Dialect.SkipLocked,
                r => new Job(r.Long(0), r.GetString(1), r.GetString(2), (int)r.Long(3)), "@t", now, "@stale", now - (long)lease.TotalMilliseconds);
            if (jobs.Count == 0)
                return null;
            Job job = jobs[0];
            await s.ExecuteAsync("UPDATE jobs SET status = 'running', locked_by = @w, locked_at = @t, attempts = attempts + 1 WHERE id = @id",
                "@w", worker, "@t", now, "@id", job.Id);
            return job with { Attempts = job.Attempts + 1 };
        }, c);

    public Task FinishJobAsync(long id, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("DELETE FROM jobs WHERE id = @id", "@id", id), c);

    /// <summary>A failed job is retried with a growing wait, then left as failed for an administrator.</summary>
    public Task FailJobAsync(long id, int attempts, string error, CancellationToken c = default) =>
        db.WriteAsync(s => s.ExecuteAsync("UPDATE jobs SET status = @s, run_after = @r, error = @e, locked_by = NULL WHERE id = @id",
            "@s", attempts >= 5 ? "failed" : "pending", "@r", RegistryDb.Now() + 1000L * (1L << Math.Min(attempts, 10)) * 30,
            "@e", error.Length > 2000 ? error[..2000] : error, "@id", id), c);

    public Task<long> PendingJobsAsync(CancellationToken c = default) =>
        db.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync("SELECT COUNT(*) FROM jobs WHERE status <> 'failed'")), c);

    // ───────────────────────────── shared rate counters ─────────────────────────────

    /// <summary>
    /// Counts one attempt in <paramref name="bucket"/> for the current fixed window, shared by every node; true when
    /// the count is within <paramref name="limit"/>. Used where an attacker would spread attempts over nodes:
    /// logins and publishes.
    /// </summary>
    public Task<bool> CountAttemptAsync(string bucket, int limit, TimeSpan window, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long length = (long)window.TotalMilliseconds;
            long start = RegistryDb.Now() / length * length;
            long count = Convert.ToInt64(await s.ScalarAsync(
                "INSERT INTO rate_counters (bucket, window_start, count) VALUES (@b, @w, 1) " +
                "ON CONFLICT (bucket, window_start) DO UPDATE SET count = rate_counters.count + 1 RETURNING count",
                "@b", bucket.Length > 200 ? bucket[..200] : bucket, "@w", start));
            return count <= limit;
        }, c);
}

/// <summary>Orders version strings by SemVer precedence; an unparsable one sorts first.</summary>
internal sealed class SemVerComparer : IComparer<string>
{
    public static readonly SemVerComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        bool left = Froglet.Extensions.FletSemanticVersion.TryParse(x ?? "", out Froglet.Extensions.FletSemanticVersion a);
        bool right = Froglet.Extensions.FletSemanticVersion.TryParse(y ?? "", out Froglet.Extensions.FletSemanticVersion b);
        return left && right ? a.CompareTo(b) : left.CompareTo(right);
    }
}

/// <summary>The registry JSON of one version, through the same writer and reader frog uses.</summary>
internal static class FrogJsonAccess
{
    public static string Write(FrogPublishedVersion version) => System.Text.Encoding.UTF8.GetString(FrogJson.Serialize(version));

    public static FrogPublishedVersion ReadVersion(string json) => FrogJson.ReadVersion(System.Text.Encoding.UTF8.GetBytes(json));
}
