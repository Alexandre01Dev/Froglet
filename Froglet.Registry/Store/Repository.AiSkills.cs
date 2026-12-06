namespace Froglet.Registry.Store;

/// <summary>A published skill's review, stored as the rules made it at publication.</summary>
public sealed record SkillReviewRecord(string Package, string Version, string Skill, string Origin, string Sha256, string ReviewJson);

/// <summary>A reader's report about a skill. <see cref="ReporterCreatedAt"/> is the account's creation, kept with it.</summary>
public sealed record SkillReport(long Id, string Package, string Version, string Skill, long ReporterId, string Reporter,
    long ReporterCreatedAt, string? Ip, string Reason, long CreatedAt);

/// <summary>A skill held back: frog refuses to enable it while <see cref="ReleasedAt"/> is null.</summary>
public sealed record SkillQuarantine(string Package, string Version, string Skill, string Reason, long CreatedAt, string CreatedBy,
    long? ReleasedAt, string? ReleasedBy)
{
    public bool Active => ReleasedAt is null;
}

public sealed record Notification(long Id, long CreatedAt, string Kind, string Target, string Text, long? ReadAt);

/// <summary>The AI skills of published versions: reviews, reports, quarantine, and the notifications they cause.</summary>
public sealed partial class Repository
{
    private const string ReportColumns =
        "r.id, r.package, r.version, r.skill, r.reporter_id, u.name, r.reporter_created_at, r.ip, r.reason, r.created_at";

    private static SkillReport ReadReport(System.Data.Common.DbDataReader r) => new(r.Long(0), r.GetString(1), r.GetString(2),
        r.GetString(3), r.Long(4), r.GetString(5), r.Long(6), r.TextOrNull(7), r.GetString(8), r.Long(9));

    private const string QuarantineColumns = "package, version, skill, reason, created_at, created_by, released_at, released_by";

    private static SkillQuarantine ReadQuarantine(System.Data.Common.DbDataReader r) => new(r.GetString(0), r.GetString(1),
        r.GetString(2), r.GetString(3), r.Long(4), r.GetString(5), r.IsDBNull(6) ? null : r.Long(6), r.TextOrNull(7));

    /// <summary>Records each skill's review; called in the publish's transaction (<see cref="InsertVersionAsync"/>).</summary>
    private static async Task InsertSkillReviewsAsync(RegistryDb.Session s, string name, string version, IReadOnlyList<SkillReviewRecord> reviews)
    {
        foreach (SkillReviewRecord review in reviews)
        {
            await s.ExecuteAsync(
                "INSERT INTO skill_reviews (package, version, skill, origin, sha256, review_json) VALUES (@p, @v, @s, @o, @h, @j)",
                "@p", name, "@v", version, "@s", review.Skill, "@o", review.Origin, "@h", review.Sha256, "@j", review.ReviewJson);
        }
    }

    public Task<List<SkillReviewRecord>> SkillReviewsAsync(string name, string version, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync(
            "SELECT package, version, skill, origin, sha256, review_json FROM skill_reviews WHERE package = @p AND version = @v ORDER BY skill",
            r => new SkillReviewRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)),
            "@p", name, "@v", version), c);

    /// <summary>
    /// Records a report; false when this account already reported this skill of this version. The reporter's account
    /// creation is copied in, so the rule on account age reads the report alone.
    /// </summary>
    public Task<bool> AddSkillReportAsync(string name, string version, string skill, User reporter, string? ip, string reason,
        CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            if (await s.ScalarAsync("SELECT 1 FROM skill_reports WHERE package = @p AND version = @v AND skill = @s AND reporter_id = @u",
                    "@p", name, "@v", version, "@s", skill, "@u", reporter.Id) is not null)
                return false;
            await s.ExecuteAsync(
                "INSERT INTO skill_reports (package, version, skill, reporter_id, reporter_created_at, ip, reason, created_at) " +
                "VALUES (@p, @v, @s, @u, @a, @i, @r, @t)",
                "@p", name, "@v", version, "@s", skill, "@u", reporter.Id, "@a", reporter.CreatedAt, "@i", ip, "@r", reason,
                "@t", RegistryDb.Now());
            await AuditAsync(s, reporter.Name, "ai-report", $"{name}@{version}/{skill}", reason.Length > 200 ? reason[..200] : reason, ip, reporter.Id);
            return true;
        }, c);

    /// <summary>The reports of one skill, or of every skill of a package (<paramref name="skill"/> null), newest first.</summary>
    public Task<List<SkillReport>> SkillReportsAsync(string? name, string? version = null, string? skill = null, int limit = 200,
        CancellationToken c = default)
    {
        // Conditions are added for the arguments given, never "@x IS NULL OR …": Postgres cannot type a null parameter.
        List<string> conditions = [];
        List<object?> parameters = [];
        foreach ((string column, string parameter, string? value) in new[] { ("r.package", "@p", name), ("r.version", "@v", version), ("r.skill", "@s", skill) })
        {
            if (value is null)
                continue;
            conditions.Add($"{column} = {parameter}");
            parameters.Add(parameter);
            parameters.Add(value);
        }
        parameters.Add("@l");
        parameters.Add(limit);
        string where = conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions) + " ";
        return db.ReadAsync(s => s.QueryAsync(
            $"SELECT {ReportColumns} FROM skill_reports r JOIN users u ON u.id = r.reporter_id {where}ORDER BY r.id DESC LIMIT @l",
            ReadReport, [.. parameters]), c);
    }

    /// <summary>How many reports <paramref name="reporterId"/> sent since <paramref name="since"/> (the per-account limit).</summary>
    public Task<long> ReportsSinceAsync(long reporterId, long since, CancellationToken c = default) =>
        db.ReadAsync(async s => Convert.ToInt64(await s.ScalarAsync(
            "SELECT COUNT(*) FROM skill_reports WHERE reporter_id = @u AND created_at >= @t", "@u", reporterId, "@t", since)), c);

    public Task<SkillQuarantine?> QuarantineAsync(string name, string version, string skill, CancellationToken c = default) =>
        db.ReadAsync(s => s.FirstAsync($"SELECT {QuarantineColumns} FROM skill_quarantine WHERE package = @p AND version = @v AND skill = @s",
            ReadQuarantine, "@p", name, "@v", version, "@s", skill), c);

    /// <summary>Every quarantine of a package, held or released; null <paramref name="name"/> lists every held one.</summary>
    public Task<List<SkillQuarantine>> QuarantinesAsync(string? name, CancellationToken c = default) =>
        db.ReadAsync(s => name is null
            ? s.QueryAsync($"SELECT {QuarantineColumns} FROM skill_quarantine WHERE released_at IS NULL ORDER BY created_at DESC", ReadQuarantine)
            : s.QueryAsync($"SELECT {QuarantineColumns} FROM skill_quarantine WHERE package = @p ORDER BY version, skill", ReadQuarantine, "@p", name), c);

    /// <summary>
    /// Holds a skill back; false when it already is. A skill released earlier can be held again: the row is reused and
    /// its release cleared. The owners are notified in the same transaction.
    /// </summary>
    public Task<bool> SetQuarantineAsync(string name, string version, string skill, string reason, string by,
        IReadOnlyList<long> notify, string notice, CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            // null: never held; 0: held now; 1: held once, released.
            object? state = await s.ScalarAsync(
                "SELECT CASE WHEN released_at IS NULL THEN 0 ELSE 1 END FROM skill_quarantine WHERE package = @p AND version = @v AND skill = @s",
                "@p", name, "@v", version, "@s", skill);
            if (state is not null && Convert.ToInt64(state, System.Globalization.CultureInfo.InvariantCulture) == 0)
                return false;
            if (state is not null)
            {
                await s.ExecuteAsync("UPDATE skill_quarantine SET reason = @r, created_at = @t, created_by = @b, released_at = NULL, released_by = NULL " +
                    "WHERE package = @p AND version = @v AND skill = @s", "@r", reason, "@t", now, "@b", by, "@p", name, "@v", version, "@s", skill);
            }
            else
            {
                await s.ExecuteAsync($"INSERT INTO skill_quarantine ({QuarantineColumns}) VALUES (@p, @v, @s, @r, @t, @b, NULL, NULL)",
                    "@p", name, "@v", version, "@s", skill, "@r", reason, "@t", now, "@b", by);
            }
            await AuditAsync(s, by, "ai-quarantine", $"{name}@{version}/{skill}", reason, null, null);
            await NotifyAsync(s, notify, "ai-quarantine", $"{name}@{version}/{skill}", notice, now);
            return true;
        }, c);

    /// <summary>Releases a held skill; false when it was not held.</summary>
    public Task<bool> ReleaseQuarantineAsync(string name, string version, string skill, string by, IReadOnlyList<long> notify, string notice,
        CancellationToken c = default) =>
        db.WriteAsync(async s =>
        {
            long now = RegistryDb.Now();
            int changed = await s.ExecuteAsync("UPDATE skill_quarantine SET released_at = @t, released_by = @b " +
                "WHERE package = @p AND version = @v AND skill = @s AND released_at IS NULL", "@t", now, "@b", by, "@p", name, "@v", version, "@s", skill);
            if (changed == 0)
                return false;
            await AuditAsync(s, by, "ai-release", $"{name}@{version}/{skill}", null, null, null);
            await NotifyAsync(s, notify, "ai-release", $"{name}@{version}/{skill}", notice, now);
            return true;
        }, c);

    private static async Task NotifyAsync(RegistryDb.Session s, IReadOnlyList<long> users, string kind, string target, string text, long now)
    {
        foreach (long user in users.Distinct())
        {
            await s.ExecuteAsync("INSERT INTO notifications (user_id, created_at, kind, target, text) VALUES (@u, @t, @k, @g, @x)",
                "@u", user, "@t", now, "@k", kind, "@g", target, "@x", text);
        }
    }

    public Task<List<Notification>> NotificationsAsync(long userId, int limit = 50, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync(
            "SELECT id, created_at, kind, target, text, read_at FROM notifications WHERE user_id = @u ORDER BY id DESC LIMIT @l",
            r => new Notification(r.Long(0), r.Long(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.Long(5)),
            "@u", userId, "@l", limit), c);

    /// <summary>The audit entries of one action, newest first (the AI refusals an administrator reviews).</summary>
    public Task<List<AuditEntry>> AuditByActionAsync(string action, int limit, CancellationToken c = default) =>
        db.ReadAsync(s => s.QueryAsync("SELECT id, at, actor, action, target, detail FROM audit_log WHERE action = @a ORDER BY id DESC LIMIT @l",
            r => new AuditEntry(r.Long(0), r.Long(1), r.TextOrNull(2), r.GetString(3), r.TextOrNull(4), r.TextOrNull(5)), "@a", action, "@l", limit), c);
}
