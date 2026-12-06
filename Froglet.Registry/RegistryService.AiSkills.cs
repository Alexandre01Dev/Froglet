using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Registry.Store;

namespace Froglet.Registry;

/// <summary>One skill of a version as the API shows it: what it is, what the rules found, whether it is held back.</summary>
public sealed record AiSkillView(
    string Name,
    string Origin,
    string Sha256,
    string Description,
    IReadOnlyList<string> AppliesTo,
    string? Generator,
    JsonElement Review,
    bool Quarantined,
    string? QuarantineReason,
    int Reports,
    string? PreviousVersion,
    IReadOnlyList<AiDiffLine>? Diff);

/// <summary>One line of a skill's difference with the previous version: <c>added</c>, <c>removed</c> or <c>context</c>.</summary>
public sealed record AiDiffLine(string Kind, string Text)
{
    /// <summary>The typed lines of a difference; texts too large to compare are shown whole, removed then added.</summary>
    public static IReadOnlyList<AiDiffLine> Of(string before, string after) =>
        FrogAiDiff.Lines(before, after) is { } lines
            ? lines.Select(line => new AiDiffLine(line.Kind switch
            {
                FrogAiDiff.Kind.Added => "added",
                FrogAiDiff.Kind.Removed => "removed",
                _ => "context",
            }, line.Line)).ToArray()
            : [.. before.Split('\n').Select(line => new AiDiffLine("removed", line)), .. after.Split('\n').Select(line => new AiDiffLine("added", line))];
}

/// <summary>
/// The AI skills of published versions (Docs/FROGPKG.md, "AI skills"): their reviews kept at publication, the index's
/// quarantine flag, readers' reports and the automatic quarantine they can cause, an administrator's quarantine and
/// release, and the notices sent to the package's owners.
/// </summary>
public sealed partial class RegistryService
{
    /// <summary>Reports from this many distinct qualifying accounts, from as many addresses, hold a skill back.</summary>
    public const int AutoQuarantineReports = 3;

    /// <summary>An account counts towards the automatic quarantine once it is this old when it reports.</summary>
    public static readonly TimeSpan ReporterMinimumAge = TimeSpan.FromDays(7);

    /// <summary>Reports one account may send in a day.</summary>
    public const int ReportsPerDay = 10;

    public const int MaxReportReason = 500;

    private static readonly JsonSerializerOptions ReviewJson = new(JsonSerializerDefaults.Web);

    /// <summary>The reviews of an archive's skills as the store keeps them (the archive has passed Describe).</summary>
    private IReadOnlyList<SkillReviewRecord> SkillReviewRecords(string name, string version, byte[] archive)
    {
        FletPackageMetadata package = FletProjectManifest.ParsePackageManifest(FrogArchive.ReadManifestText(archive)).Manifest!.Package;
        IReadOnlyList<FrogAiReviewedSkill> skills = FrogAiSkills.Review(archive, package, RegistryUrls);
        return skills.Select(skill => new SkillReviewRecord(name, version, skill.Skill.Name, skill.Skill.Origin, skill.Skill.Sha256,
            JsonSerializer.Serialize(new
            {
                reviewer = skill.Review.Reviewer,
                version = skill.Review.Version,
                description = skill.Skill.Description,
                appliesTo = skill.Skill.AppliesTo,
                generator = skill.Skill.Generator,
                findings = skill.Review.Findings.Select(finding => new
                {
                    code = finding.Code,
                    severity = finding.Severity == FrogAiSeverity.Refused ? "refused" : "flagged",
                    line = finding.Line,
                    column = finding.Column,
                    excerpt = finding.Excerpt,
                    why = finding.Why,
                }),
            }, ReviewJson))).ToArray();
    }

    /// <summary><c>name@version</c> of an archive whose skills were refused, for the audit log; "?" when unreadable.</summary>
    private static string ArchiveTarget(byte[] archive)
    {
        try
        {
            FletPackageMetadata? package = FletProjectManifest.ParsePackageManifest(FrogArchive.ReadManifestText(archive)).Manifest?.Package;
            return package is { Name: { } name, Version: { } version } ? $"{name}@{version}" : "?";
        }
        catch (FrogPackageException)
        {
            return "?";
        }
    }

    /// <summary>The registry's own address, a host skills may link to.</summary>
    private IEnumerable<string?> RegistryUrls => [options.PublicUrl?.AbsoluteUri];

    /// <summary>The index's entries with each skill's quarantine as it stands now.</summary>
    private async Task<IReadOnlyList<FrogPublishedVersion>> WithQuarantineAsync(string name, IReadOnlyList<FrogPublishedVersion> versions,
        CancellationToken cancellation)
    {
        if (!versions.Any(version => version.Ai is { Count: > 0 }))
            return versions;
        HashSet<(string, string)> held = (await repository.QuarantinesAsync(name, cancellation).ConfigureAwait(false))
            .Where(quarantine => quarantine.Active).Select(quarantine => (quarantine.Version, quarantine.Skill)).ToHashSet();
        if (held.Count == 0)
            return versions;
        return versions.Select(version => version.Ai is not { Count: > 0 } skills
            ? version
            : version with { Ai = skills.Select(skill => skill with { Quarantined = held.Contains((version.Version, skill.Name)) }).ToArray() }).ToArray();
    }

    /// <summary>The accounts told about a package's skills: its owner account, its organisation's members, or its owners.</summary>
    public async Task<IReadOnlyList<long>> OwnerAccountsAsync(string name, CancellationToken cancellation = default)
    {
        List<long> ids = [];
        if (FletPackageNaming.OwnerOf(name) is { } owner)
        {
            if (await repository.UserAsync(owner, cancellation).ConfigureAwait(false) is { } account)
                ids.Add(account.Id);
            else if (await repository.OrganisationAsync(owner, cancellation).ConfigureAwait(false) is { } organisation)
            {
                foreach (OrganisationMember member in await repository.MembersAsync(organisation.Id, cancellation).ConfigureAwait(false))
                {
                    if (await repository.UserAsync(member.User, cancellation).ConfigureAwait(false) is { } memberAccount)
                        ids.Add(memberAccount.Id);
                }
            }
        }
        foreach (string legacy in await repository.OwnersAsync(name, c: cancellation).ConfigureAwait(false))
        {
            if (await repository.UserAsync(legacy, cancellation).ConfigureAwait(false) is { } account)
                ids.Add(account.Id);
        }
        return ids.Distinct().ToArray();
    }

    private async Task<FrogPublishedSkill> PublishedSkillAsync(string name, string version, string skill, CancellationToken cancellation)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _) || !FrogAiSkills.NamePattern().IsMatch(skill))
            throw new RegistryException(400, "Invalid name, version or skill.");
        VersionRecord record = await repository.VersionAsync(name, version, cancellation).ConfigureAwait(false) ??
            throw new RegistryException(404, $"{name} {version} does not exist in this registry.");
        return record.Entry.Ai?.FirstOrDefault(item => item.Name == skill) ??
            throw new RegistryException(404, $"{name} {version} has no AI skill '{skill}'.");
    }

    // ───────────────────────────── reports ─────────────────────────────

    /// <summary>
    /// A reader reports a skill. Refused: an owner of the package (they yank it or ask an administrator), more than
    /// <see cref="ReportsPerDay"/> reports a day from one account, the same account twice. Each report is recorded;
    /// enough of them hold the skill back (<see cref="QuarantineIfReportedAsync"/>). Returns whether it is now held.
    /// </summary>
    public async Task<bool> ReportSkillAsync(Caller caller, string name, string version, string skill, string? reason, string? ip,
        CancellationToken cancellation = default)
    {
        await PublishedSkillAsync(name, version, skill, cancellation).ConfigureAwait(false);
        string text = new string((reason ?? "").Where(c => !char.IsControl(c) || c == '\n').ToArray()).Trim();
        if (text.Length == 0 || text.Length > MaxReportReason)
            throw new RegistryException(400, $"Say what is wrong with the skill, in 1 to {MaxReportReason} characters.");
        if ((await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false)).Contains(caller.User.Id))
            throw new RegistryException(403, $"You own '{name}': yank the version, publish a fixed one, or ask the registry's administrators.");
        long since = _time.GetUtcNow().ToUnixTimeMilliseconds() - (long)TimeSpan.FromDays(1).TotalMilliseconds;
        if (await repository.ReportsSinceAsync(caller.User.Id, since, cancellation).ConfigureAwait(false) >= ReportsPerDay)
            throw new RegistryException(429, $"An account sends at most {ReportsPerDay} reports a day.");
        if (!await repository.AddSkillReportAsync(name, version, skill, caller.User, ip, text, cancellation).ConfigureAwait(false))
            throw new RegistryException(409, $"You already reported {name} {version} '{skill}'.");
        return await QuarantineIfReportedAsync(name, version, skill, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Holds a skill back when <see cref="AutoQuarantineReports"/> reports count since its last release: from distinct
    /// accounts at least <see cref="ReporterMinimumAge"/> old when they reported, none an owner of the package, sent
    /// from as many distinct addresses. An administrator then reviews it. Returns whether the skill is held.
    /// </summary>
    public async Task<bool> QuarantineIfReportedAsync(string name, string version, string skill, CancellationToken cancellation = default)
    {
        SkillQuarantine? quarantine = await repository.QuarantineAsync(name, version, skill, cancellation).ConfigureAwait(false);
        if (quarantine is { Active: true })
            return true;
        long since = quarantine?.ReleasedAt ?? 0;
        IReadOnlyList<long> owners = await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false);
        long minimumAge = (long)ReporterMinimumAge.TotalMilliseconds;
        List<SkillReport> counted = (await repository.SkillReportsAsync(name, version, skill, c: cancellation).ConfigureAwait(false))
            .Where(report => report.CreatedAt > since && report.CreatedAt - report.ReporterCreatedAt >= minimumAge && !owners.Contains(report.ReporterId))
            .ToList();
        int accounts = counted.Select(report => report.ReporterId).Distinct().Count();
        int addresses = counted.Where(report => report.Ip is not null).Select(report => report.Ip).Distinct(StringComparer.Ordinal).Count();
        if (Math.Min(accounts, addresses) < AutoQuarantineReports)
            return false;
        string reason = $"reported by {accounts} accounts; held until an administrator reviews it";
        await repository.SetQuarantineAsync(name, version, skill, reason, "auto", owners,
            $"The AI skill '{skill}' of {name} {version} was reported by {accounts} accounts and is held back: frog will not enable it " +
            "until the registry's administrators have reviewed it.", cancellation).ConfigureAwait(false);
        _indexCache.TryRemove(name, out _);
        return true;
    }

    // ───────────────────────────── administrators ─────────────────────────────

    /// <summary>An administrator holds a skill back; false when it already is.</summary>
    public async Task<bool> QuarantineSkillAsync(string name, string version, string skill, string reason, string by,
        CancellationToken cancellation = default)
    {
        await PublishedSkillAsync(name, version, skill, cancellation).ConfigureAwait(false);
        bool held = await repository.SetQuarantineAsync(name, version, skill, reason, by, await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false),
            $"The registry's administrators hold back the AI skill '{skill}' of {name} {version}: {reason}", cancellation).ConfigureAwait(false);
        _indexCache.TryRemove(name, out _);
        return held;
    }

    /// <summary>An administrator releases a held skill; false when it was not held.</summary>
    public async Task<bool> ReleaseSkillAsync(string name, string version, string skill, string by, CancellationToken cancellation = default)
    {
        await PublishedSkillAsync(name, version, skill, cancellation).ConfigureAwait(false);
        bool released = await repository.ReleaseQuarantineAsync(name, version, skill, by, await OwnerAccountsAsync(name, cancellation).ConfigureAwait(false),
            $"The AI skill '{skill}' of {name} {version} was reviewed and released: projects can enable it again.", cancellation).ConfigureAwait(false);
        _indexCache.TryRemove(name, out _);
        return released;
    }

    // ───────────────────────────── what the API shows ─────────────────────────────

    /// <summary>The text of one skill, read from the stored archive.</summary>
    public async Task<string> SkillTextAsync(string name, string version, string skill, CancellationToken cancellation = default)
    {
        FrogPublishedSkill published = await PublishedSkillAsync(name, version, skill, cancellation).ConfigureAwait(false);
        VersionRecord record = (await repository.VersionAsync(name, version, cancellation).ConfigureAwait(false))!;
        return await ReadSkillAsync(record, published, cancellation).ConfigureAwait(false) ??
            throw new RegistryException(503, "The archive is temporarily unavailable.");
    }

    private async Task<string?> ReadSkillAsync(VersionRecord record, FrogPublishedSkill skill, CancellationToken cancellation)
    {
        byte[]? archive = await blobs.GetAsync(ArchiveKey(record.Entry.Integrity), cancellation).ConfigureAwait(false);
        if (archive is null)
            return null;
        string path = skill.Origin == "generated" ? FrogAiSkills.GeneratedPath : FrogAiSkills.Folder + skill.Name + ".md";
        IReadOnlyDictionary<string, byte[]> files = FrogArchive.ReadBinaryEntries(archive, entry => entry == path,
            FrogAiSkills.MaxSkillBytes + 1, FrogAiSkills.MaxSkillBytes + 1);
        return files.TryGetValue(path, out byte[]? bytes) ? System.Text.Encoding.UTF8.GetString(bytes) : null;
    }

    /// <summary>
    /// Every skill of a version: its review, its quarantine, how many reports it has, and what changed since the
    /// previous version that had a skill of that name (a line diff), so a reader sees a change before enabling it.
    /// </summary>
    public async Task<IReadOnlyList<AiSkillView>> AiSkillsAsync(string name, string version, CancellationToken cancellation = default)
    {
        if (!FletPackageMetadata.IsValidName(name) || !FletPackageMetadata.TryParseVersion(version, out _))
            throw new RegistryException(400, "Invalid name or version.");
        List<VersionRecord> versions = await repository.VersionsAsync(name, c: cancellation).ConfigureAwait(false);
        VersionRecord record = versions.FirstOrDefault(item => item.Version == version) ??
            throw new RegistryException(404, $"{name} {version} does not exist in this registry.");
        if (record.Entry.Ai is not { Count: > 0 } skills)
            return [];
        Dictionary<string, SkillReviewRecord> reviews = (await repository.SkillReviewsAsync(name, version, cancellation).ConfigureAwait(false))
            .ToDictionary(review => review.Skill, StringComparer.Ordinal);
        List<SkillQuarantine> quarantines = await repository.QuarantinesAsync(name, cancellation).ConfigureAwait(false);
        List<SkillReport> reports = await repository.SkillReportsAsync(name, version, c: cancellation).ConfigureAwait(false);
        List<VersionRecord> earlier = versions.Where(item => SemVerComparer.Instance.Compare(item.Version, version) < 0)
            .OrderByDescending(item => item.Version, SemVerComparer.Instance).ToList();

        List<AiSkillView> views = [];
        foreach (FrogPublishedSkill skill in skills)
        {
            using JsonDocument review = JsonDocument.Parse(reviews.TryGetValue(skill.Name, out SkillReviewRecord? stored) ? stored.ReviewJson : "{}");
            JsonElement root = review.RootElement.Clone();
            SkillQuarantine? held = quarantines.FirstOrDefault(item => item.Active && item.Version == version && item.Skill == skill.Name);
            string? previousVersion = null;
            IReadOnlyList<AiDiffLine>? diff = null;
            if (earlier.FirstOrDefault(item => item.Entry.Ai?.Any(other => other.Name == skill.Name) == true) is { } previous)
            {
                previousVersion = previous.Version;
                FrogPublishedSkill before = previous.Entry.Ai!.First(other => other.Name == skill.Name);
                if (before.Sha256 != skill.Sha256 &&
                    await ReadSkillAsync(previous, before, cancellation).ConfigureAwait(false) is { } oldText &&
                    await ReadSkillAsync(record, skill, cancellation).ConfigureAwait(false) is { } newText)
                    diff = AiDiffLine.Of(oldText, newText);
            }
            views.Add(new AiSkillView(skill.Name, skill.Origin, skill.Sha256,
                root.TryGetProperty("description", out JsonElement description) ? description.GetString() ?? "" : "",
                root.TryGetProperty("appliesTo", out JsonElement applies) && applies.ValueKind == JsonValueKind.Array
                    ? applies.EnumerateArray().Select(item => item.GetString() ?? "").ToArray()
                    : [],
                root.TryGetProperty("generator", out JsonElement generator) ? generator.GetString() : null,
                root, held is not null, held?.Reason, reports.Count(report => report.Skill == skill.Name), previousVersion, diff));
        }
        return views;
    }
}
