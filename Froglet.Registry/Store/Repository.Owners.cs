using System.Data.Common;

namespace Froglet.Registry.Store;

/// <summary>An organisation: an owner of packages that several accounts publish under.</summary>
public sealed record Organisation(long Id, string Name, string? DisplayName, long CreatedAt);

/// <summary>One account of an organisation. An <c>admin</c> manages the members; every member publishes.</summary>
public sealed record OrganisationMember(string User, string Role, long AddedAt);

/// <summary>
/// The domain an owner claims, and whether it is verified. The badge shows on the owner; the domain is never part of a
/// package name. <see cref="VerifiedBy"/> is <c>dns</c> when the registry read the TXT record itself, or
/// <c>admin:&lt;who&gt;</c> when an administrator recorded it (the registry on the local network makes no outgoing
/// request).
/// </summary>
public sealed record OwnerDomain(string Owner, string Domain, string Challenge, long RequestedAt, long? VerifiedAt, string? VerifiedBy)
{
    public bool IsVerified => VerifiedAt is not null;

    /// <summary>The DNS name the TXT record goes on.</summary>
    public string RecordName => "_frogpkg." + Domain;

    /// <summary>The TXT record's value: the owner and the challenge, so a record proves one owner only.</summary>
    public string RecordValue => $"frogpkg-owner={Owner} {Challenge}";
}

/// <summary>An old name that now stands for an <c>owner.name</c> package.</summary>
public sealed record PackageAlias(string Alias, string Target, long CreatedAt, string? CreatedBy);

public sealed partial class Repository
{
    public const string RoleAdmin = "admin";
    public const string RoleMember = "member";

    private static Organisation ReadOrganisation(DbDataReader r) => new(r.Long(0), r.GetString(1), r.TextOrNull(2), r.Long(3));

    // ───────────────────────────── organisations ─────────────────────────────

    public Task<Organisation?> OrganisationAsync(string name, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync("SELECT id, name, display_name, created_at FROM organisations WHERE name = @n",
            ReadOrganisation, "@n", name), c);

    /// <summary>
    /// Creates an organisation with <paramref name="firstAdminId"/> as its first admin, in one transaction. Accounts and
    /// organisations share one namespace: the name must be free in both (checked again here, inside the transaction).
    /// </summary>
    public Task<long?> CreateOrganisationAsync(string name, string? displayName, long firstAdminId, string actor, CancellationToken c = default) =>
        db.WriteAsync<long?>(async s =>
        {
            if (await s.ScalarAsync("SELECT 1 FROM users WHERE name = @n", "@n", name) is not null ||
                await s.ScalarAsync("SELECT 1 FROM organisations WHERE name = @n", "@n", name) is not null)
                return null;
            long now = RegistryDb.Now();
            long id = Convert.ToInt64(await s.ScalarAsync(
                "INSERT INTO organisations (name, display_name, created_at) VALUES (@n, @d, @t) RETURNING id",
                "@n", name, "@d", displayName, "@t", now));
            await s.ExecuteAsync("INSERT INTO organisation_members (organisation_id, user_id, role, added_at) VALUES (@o, @u, @r, @t)",
                "@o", id, "@u", firstAdminId, "@r", RoleAdmin, "@t", now);
            await AuditAsync(s, actor, "org-add", name, null, null, null);
            return id;
        }, c);

    public Task<List<OrganisationMember>> MembersAsync(long organisationId, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync(
            "SELECT u.name, m.role, m.added_at FROM organisation_members m JOIN users u ON u.id = m.user_id " +
            "WHERE m.organisation_id = @o ORDER BY u.name",
            r => new OrganisationMember(r.GetString(0), r.GetString(1), r.Long(2)), "@o", organisationId), c);

    /// <summary>The role of <paramref name="userId"/> in the organisation named <paramref name="organisation"/>, or null.</summary>
    public Task<string?> RoleAsync(string organisation, long userId, CancellationToken c = default) =>
        db.ReadAsync(async s => (string?)await s.ScalarAsync(
            "SELECT m.role FROM organisation_members m JOIN organisations o ON o.id = m.organisation_id " +
            "WHERE o.name = @n AND m.user_id = @u", "@n", organisation, "@u", userId), c);

    /// <summary>Adds a member, or changes the role of one; false when that would demote the last admin.</summary>
    public Task<bool> SetMemberAsync(long organisationId, long userId, string role, string actor, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            string? current = (string?)await s.ScalarAsync(
                "SELECT role FROM organisation_members WHERE organisation_id = @o AND user_id = @u", "@o", organisationId, "@u", userId);
            if (current == RoleAdmin && role != RoleAdmin && Convert.ToInt64(await s.ScalarAsync(
                    "SELECT COUNT(*) FROM organisation_members WHERE organisation_id = @o AND role = @r", "@o", organisationId, "@r", RoleAdmin)) <= 1)
                return false;
            await s.ExecuteAsync("DELETE FROM organisation_members WHERE organisation_id = @o AND user_id = @u",
                "@o", organisationId, "@u", userId);
            await s.ExecuteAsync("INSERT INTO organisation_members (organisation_id, user_id, role, added_at) VALUES (@o, @u, @r, @t)",
                "@o", organisationId, "@u", userId, "@r", role, "@t", RegistryDb.Now());
            await AuditAsync(s, actor, "org-member-set", organisationId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"{userId} {role}", null, null);
            return true;
        }, c);

    /// <summary>Removes a member, never the last admin (an organisation always has someone who can manage it).</summary>
    public Task<bool> RemoveMemberAsync(long organisationId, long userId, string actor, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            string? role = (string?)await s.ScalarAsync(
                "SELECT role FROM organisation_members WHERE organisation_id = @o AND user_id = @u", "@o", organisationId, "@u", userId);
            if (role is null)
                return false;
            if (role == RoleAdmin && Convert.ToInt64(await s.ScalarAsync(
                    "SELECT COUNT(*) FROM organisation_members WHERE organisation_id = @o AND role = @r", "@o", organisationId, "@r", RoleAdmin)) <= 1)
                return false;
            await s.ExecuteAsync("DELETE FROM organisation_members WHERE organisation_id = @o AND user_id = @u",
                "@o", organisationId, "@u", userId);
            await AuditAsync(s, actor, "org-member-remove", organisationId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                userId.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null);
            return true;
        }, c);

    /// <summary>The organisations <paramref name="userId"/> belongs to, by name.</summary>
    public Task<List<string>> OrganisationsOfAsync(long userId, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync(
            "SELECT o.name FROM organisations o JOIN organisation_members m ON m.organisation_id = o.id WHERE m.user_id = @u ORDER BY o.name",
            r => r.GetString(0), "@u", userId), c);

    /// <summary>Every owner name the registry knows, accounts and organisations: for the look-alike check.</summary>
    public Task<List<string>> OwnerNamesAsync(CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync("SELECT name FROM users UNION SELECT name FROM organisations ORDER BY 1", r => r.GetString(0)), c);

    /// <summary>The packages published under <paramref name="owner"/> (<c>owner.*</c>), by name.</summary>
    public Task<List<PackageSummary>> PackagesUnderAsync(string owner, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.QueryAsync(
            $"SELECT {PackageColumns} FROM packages WHERE name LIKE @p ESCAPE '!' ORDER BY name", ReadPackage,
            "@p", owner.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + ".%"), c);

    // ───────────────────────────── verified domains ─────────────────────────────

    public Task<OwnerDomain?> DomainAsync(string owner, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync(
            "SELECT owner, domain, challenge, requested_at, verified_at, verified_by FROM owner_domains WHERE owner = @o",
            r => new OwnerDomain(r.GetString(0), r.GetString(1), r.GetString(2), r.Long(3), r.LongOrNull(4), r.TextOrNull(5)),
            "@o", owner), c);

    /// <summary>Starts (or restarts) a claim: a new challenge, and the verification of any previous domain dropped.</summary>
    public Task SetDomainChallengeAsync(string owner, string domain, string challenge, string actor, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            await s.ExecuteAsync("DELETE FROM owner_domains WHERE owner = @o", "@o", owner);
            await s.ExecuteAsync(
                "INSERT INTO owner_domains (owner, domain, challenge, requested_at) VALUES (@o, @d, @c, @t)",
                "@o", owner, "@d", domain, "@c", challenge, "@t", RegistryDb.Now());
            await AuditAsync(s, actor, "domain-claim", owner, domain, null, null);
        }, c);

    /// <summary>Marks the claimed domain verified (<paramref name="by"/>: <c>dns</c> or <c>admin:&lt;who&gt;</c>), or clears it.</summary>
    public Task<bool> SetDomainVerifiedAsync(string owner, string? by, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            int changed = await s.ExecuteAsync("UPDATE owner_domains SET verified_at = @t, verified_by = @b WHERE owner = @o",
                "@t", by is null ? null : RegistryDb.Now(), "@b", by, "@o", owner);
            if (changed > 0)
                await AuditAsync(s, by ?? "admin", by is null ? "domain-unverify" : "domain-verify", owner, null, null, null);
            return changed > 0;
        }, c);

    // ───────────────────────────── aliases ─────────────────────────────

    public Task<PackageAlias?> AliasAsync(string alias, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.FirstAsync("SELECT alias, target, created_at, created_by FROM package_aliases WHERE alias = @a",
            r => new PackageAlias(r.GetString(0), r.GetString(1), r.Long(2), r.TextOrNull(3)), "@a", alias), c);

    /// <summary>The old names that stand for <paramref name="target"/>.</summary>
    public Task<List<string>> AliasesOfAsync(string target, CancellationToken c = default) =>
        db.ForReads.ReadAsync(s => s.QueryAsync("SELECT alias FROM package_aliases WHERE target = @t ORDER BY alias",
            r => r.GetString(0), "@t", target), c);

    /// <summary>Every alias: the look-alike and namespace checks of new owners read them.</summary>
    public Task<List<string>> AliasNamesAsync(CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync("SELECT alias FROM package_aliases ORDER BY alias", r => r.GetString(0)), c);

    public Task SetAliasAsync(string alias, string target, string actor, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            await s.ExecuteAsync("DELETE FROM package_aliases WHERE alias = @a", "@a", alias);
            await s.ExecuteAsync("INSERT INTO package_aliases (alias, target, created_at, created_by) VALUES (@a, @t, @n, @b)",
                "@a", alias, "@t", target, "@n", RegistryDb.Now(), "@b", actor);
            await AuditAsync(s, actor, "alias", alias, target, null, null);
            // The old name's static index changes (it now carries movedTo).
            await EnqueueAsync(s, "mirror", alias, RegistryDb.Now());
        }, c);
}
