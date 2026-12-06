using System.Text;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

/// <summary>
/// <c>frog ai list | show | enable | disable | export</c>: the AI skills packages carry (Docs/PACKAGES.md, AI skills).
/// Every skill is off until the project reads it and accepts its exact bytes in frog.lock; only accepted skills are
/// exported to the agents, each package's under frog's guard.
/// </summary>
internal sealed partial class Cli
{
    /// <summary>Where frog keeps a copy of each accepted skill, so a later change can be shown as a difference.</summary>
    private const string AcceptedCopies = ".frog/ai-accepted";

    // A property, not a field: AiHelpRows in Cli.Ai.cs reads it from another file of this partial class, whose
    // static fields have no defined order of initialisation.
    private static (string Usage, string Text)[] AiSkillHelpRows =>
    [
        ("ai list", "the AI skills of the installed packages, and which are enabled"),
        ("ai show <package>[/<skill>]", "a skill's text, invisible characters shown, its review and provenance; tool:<name> for a project tool's"),
        ("ai enable <package>[/<skill>]", "accept a skill after reading it; frog.lock records its hash"),
        ("ai disable <package>[/<skill>]", "withdraw a skill; its exported files are removed"),
        ("ai export [--to formats] [--check]", "write the enabled skills for the agents (agents, claude, agents-md, cursor, copilot)"),
    ];

    private async Task<int> AiSkills(string action)
    {
        FrogProject project = LoadProject(Environment.CurrentDirectory);
        FletDependencyLock lockFile = project.ReadLock() ??
            throw new FrogPackageException($"There is no {FletPackageLayout.LockFileName} here.", "Run frog install first.");
        using RegistryScope scope = new(OpenRegistry(project));
        string?[] hosts = [scope.Registry.Location];
        switch (action)
        {
            case "list":
                return AiList(project, lockFile, hosts);
            case "show":
            {
                foreach (FrogAiSkillEntry entry in Select(project, lockFile, hosts, Target()))
                    await ShowSkill(project, scope.Registry, entry, verbose: true);
                return 0;
            }
            case "enable":
                return await AiEnable(project, lockFile, scope.Registry, hosts);
            case "disable":
                return AiDisable(project, lockFile, hosts);
            case "export":
                return AiExport(project, lockFile, hosts);
            default:
                throw new CliUsageException($"unknown action 'frog ai {action}': skills, list, show, enable, disable or export.");
        }
    }

    /// <summary>The target: <c>&lt;package&gt;[/&lt;skill&gt;]</c>, or <c>tool:&lt;name&gt;[/&lt;skill&gt;]</c> for a project tool.</summary>
    private (string Package, string? Skill, bool Tool) Target()
    {
        string? target = _args.Positionals.ElementAtOrDefault(1);
        if (target is null || _args.Positionals.Count > 2)
            throw new CliUsageException("name one package, or one skill as <package>/<skill> (tool:<name>/<skill> for a project tool): frog ai show alice.json/recipes");
        bool tool = target.StartsWith(ToolPrefix, StringComparison.Ordinal);
        if (tool)
            target = target[ToolPrefix.Length..];
        int slash = target.IndexOf('/');
        return slash < 0 ? (target, null, tool) : (target[..slash], target[(slash + 1)..], tool);
    }

    private const string ToolPrefix = "tool:";

    /// <summary>How a package's skills are named on the command line.</summary>
    private static string Named(string package, bool tool) => tool ? ToolPrefix + package : package;

    /// <summary>
    /// The listed package <paramref name="target"/> names: a dependency, or a project tool. A name both a dependency
    /// and a tool of the project must say <c>tool:</c> to mean the tool.
    /// </summary>
    private static FrogAiPackageSkills? Listed(IReadOnlyList<FrogAiPackageSkills> listed, FletDependencyLock lockFile,
        (string Package, string? Skill, bool Tool) target)
    {
        if (target.Tool)
            return listed.FirstOrDefault(entry => entry.Tool && entry.Package == target.Package);
        return listed.FirstOrDefault(entry => !entry.Tool && entry.Package == lockFile.Canonical(target.Package)) ??
               listed.FirstOrDefault(entry => entry.Tool && entry.Package == target.Package);
    }

    private static IReadOnlyList<FrogAiSkillEntry> Select(FrogProject project, FletDependencyLock lockFile, string?[] hosts,
        (string Package, string? Skill, bool Tool) target)
    {
        FrogAiPackageSkills? package = Listed(FrogAiProject.List(project, lockFile, hosts), lockFile, target);
        if (package is null)
            throw new FrogPackageException($"{Named(target.Package, target.Tool)} has no AI skills in this project.", "frog ai list shows the ones that do.");
        if (package.Problem is not null)
            throw new FrogPackageException($"The AI skills of {package.Package} {package.Version} cannot be used: {package.Problem}");
        IReadOnlyList<FrogAiSkillEntry> skills = target.Skill is null
            ? package.Skills
            : package.Skills.Where(skill => skill.Skill.Skill.Name == target.Skill).ToArray();
        if (skills.Count == 0)
            throw new FrogPackageException($"{package.Package} has no skill named '{target.Skill}'.",
                $"Its skills: {string.Join(", ", package.Skills.Select(skill => skill.Skill.Skill.Name))}.");
        return skills;
    }

    // ───────────────────────────── list ─────────────────────────────

    private int AiList(FrogProject project, FletDependencyLock lockFile, string?[] hosts)
    {
        IReadOnlyList<FrogAiPackageSkills> packages = FrogAiProject.List(project, lockFile, hosts);
        List<string> lines = [];
        foreach (FrogAiPackageSkills package in packages)
        {
            lines.Add(_out.Bold(package.Package) + " " + _out.Dim(package.Version) + (package.Tool ? " " + _out.Dim("(project tool: tool:" + package.Package + ")") : ""));
            if (package.Problem is not null)
                lines.Add("  " + _out.Red("refused: ") + package.Problem.Split('\n')[0]);
            foreach (FrogAiSkillEntry entry in package.Skills)
            {
                FrogAiReviewedSkill skill = entry.Skill;
                string state = entry.State switch
                {
                    FrogAiSkillState.Enabled => _out.Green("enabled"),
                    FrogAiSkillState.Changed => _out.Yellow("changed: needs review"),
                    _ => _out.Dim("off"),
                };
                string findings = skill.Review.FlaggedCount > 0 ? _out.Yellow($" · {skill.Review.FlaggedCount} flagged") : "";
                lines.Add($"  {skill.Skill.Name} {_out.Dim("(" + skill.Skill.Origin + ")")} {state}{findings}");
                lines.Add("    " + _out.Dim(skill.Skill.Description));
            }
        }
        if (packages.Count == 0)
            lines.Add(_out.Dim("No installed package has AI skills."));
        else
            lines.Add(_out.Dim("Read one with frog ai show <package>/<skill>; skills stay off until frog ai enable."));
        Succeed("AI skills", lines);
        return 0;
    }

    // ───────────────────────────── show ─────────────────────────────

    /// <summary>A skill's text with every character a reader could not see written out as ⟨U+XXXX⟩.</summary>
    internal static string Visible(string text)
    {
        StringBuilder builder = new();
        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            if (rune.Value == '\t')
                builder.Append("⟨TAB⟩");
            else if (rune.Value != '\n' && FrogAiSkills.ForbiddenReason(rune) is not null)
                builder.Append("⟨U+").Append(rune.Value.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append('⟩');
            else
                builder.Append(rune.ToString());
        }
        return builder.ToString();
    }

    private async Task<FrogPublishedVersion?> Published(IFrogRegistry registry, FrogAiSkillEntry entry)
    {
        if (_args.Flag("offline"))
            return null;
        try
        {
            return (await registry.GetIndexAsync(entry.Package))?.Find(entry.Version);
        }
        catch (Exception exception) when (exception is FrogPackageException or HttpRequestException or IOException or TaskCanceledException)
        {
            Warn($"The registry could not be read ({exception.Message.Split('\n')[0]}): quarantine, yank and its review are not checked.");
            return null;
        }
    }

    private async Task<FrogPublishedVersion?> ShowSkill(FrogProject project, IFrogRegistry registry, FrogAiSkillEntry entry, bool verbose)
    {
        FrogAiSkill skill = entry.Skill.Skill;
        FletLockedLibrary locked = FrogAiProject.Locked(project.ReadLock()!, entry.Package, entry.Tool)!;
        FrogPublishedVersion? published = await Published(registry, entry);
        FrogPublishedSkill? registered = published?.Ai?.FirstOrDefault(item => item.Name == skill.Name);

        _out.Line();
        _out.Line(_out.Bold($"{entry.Package} {entry.Version} · {skill.Name}") + " " + _out.Dim($"({skill.Origin})"));
        _out.Line("  " + _out.Dim("description: ") + skill.Description);
        if (skill.AppliesTo.Count > 0)
            _out.Line("  " + _out.Dim("applies to: ") + string.Join(", ", skill.AppliesTo));
        _out.Line("  " + _out.Dim("sha256: ") + skill.Sha256[7..]);
        _out.Line("  " + _out.Dim("state: ") + entry.State switch
        {
            FrogAiSkillState.Enabled => "enabled in frog.lock",
            FrogAiSkillState.Changed => "accepted once, but these bytes differ from the accepted ones: not exported",
            _ => "off (not exported)",
        });
        _out.Line("  " + _out.Dim("signed by: ") + (locked.Signer ?? "unsigned"));
        if (published is not null)
        {
            _out.Line("  " + _out.Dim("published: ") + (published.PublishedAt?.ToString("yyyy-MM-dd HH:mm 'UTC'") ?? "?") +
                      (published.Publisher is null ? "" : " by " + published.Publisher) + (published.Yanked ? _out.Red(" · yanked") : ""));
            if (registered is null)
                _out.Line("  " + _out.Yellow("the registry does not list this skill"));
            else if (registered.Sha256 != skill.Sha256)
                _out.Line("  " + _out.Red("the registry reviewed other bytes than the installed ones"));
            else if (registered.Quarantined)
                _out.Line("  " + _out.Red("in quarantine on the registry: reported, waiting for an administrator"));
        }
        _out.Line("  " + _out.Dim($"review ({entry.Skill.Review.Reviewer}/{entry.Skill.Review.Version}): ") +
                  (entry.Skill.Review.Findings.Count == 0 ? "nothing found" : $"{entry.Skill.Review.FlaggedCount} flagged"));
        foreach (FrogAiFinding finding in entry.Skill.Review.Findings)
            _out.Line("    " + _out.Yellow(finding.Code) + $" line {finding.Line}: {finding.Why}" + (finding.Excerpt.Length > 0 ? _out.Dim($" ({finding.Excerpt})") : ""));

        if (ReadAcceptedCopy(project, entry.Package, entry.Tool, skill.Name) is { } accepted && accepted != skill.Text)
        {
            _out.Line();
            _out.Line(_out.Bold("  What changed since you last accepted it:"));
            foreach (string line in FrogAiDiff.Format(accepted, skill.Text).TrimEnd('\n').Split('\n'))
                _out.Line("  " + (line.StartsWith("+ ", StringComparison.Ordinal) ? _out.Green(Visible(line))
                    : line.StartsWith("- ", StringComparison.Ordinal) ? _out.Red(Visible(line)) : _out.Dim(Visible(line))));
        }
        if (verbose || entry.State != FrogAiSkillState.Changed)
        {
            _out.Line();
            _out.Line(_out.Dim("  ┌── the text, exactly as the agent would read it"));
            foreach (string line in Visible(skill.Text).TrimEnd('\n').Split('\n'))
                _out.Line(_out.Dim("  │ ") + line);
            _out.Line(_out.Dim("  └──"));
        }
        return published;
    }

    /// <summary>The text of a skill as it was the last time this project accepted it, whatever the lock holds now: an
    /// update that changes a skill drops it from the lock, and this copy is what the next <c>show</c> compares with.</summary>
    private static string? ReadAcceptedCopy(FrogProject project, string package, bool tool, string skill)
    {
        string path = AcceptedCopyPath(project, package, tool, skill);
        if (!File.Exists(path) || new FileInfo(path).Length > FrogAiSkills.MaxSkillBytes)
            return null;
        return new System.Text.UTF8Encoding(false, false).GetString(File.ReadAllBytes(path));
    }

    private static void KeepAcceptedCopy(FrogProject project, string package, bool tool, FrogAiSkill skill)
    {
        string path = AcceptedCopyPath(project, package, tool, skill.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, skill.Bytes);
    }

    // Package and skill names are checked names (letters, digits, '.', '_', '-'), so they are safe path segments. A
    // tool's copies are apart: a package may be both a dependency and a tool, at two versions.
    private static string AcceptedCopyPath(FrogProject project, string package, bool tool, string skill) =>
        Path.Combine(project.Directory, tool ? AcceptedCopies + "-tools" : AcceptedCopies, package, skill + ".md");

    // ───────────────────────────── enable / disable ─────────────────────────────

    private async Task<int> AiEnable(FrogProject project, FletDependencyLock lockFile, IFrogRegistry registry, string?[] hosts)
    {
        (string Package, string? Skill, bool Tool) target = Target();
        IReadOnlyList<FrogAiSkillEntry> skills = Select(project, lockFile, hosts, target);
        List<string> accepts = _args.Repeated.Where(pair => pair.Item1 == "accept").Select(pair => pair.Item2.Trim()).ToList();
        foreach (string accept in accepts)
        {
            if (!accept.StartsWith("sha256:", StringComparison.Ordinal) || accept.Length < 7 + 12 ||
                !accept[7..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                throw new CliUsageException($"--accept takes the hash frog ai show prints, 'sha256:' and at least 12 hex digits; got '{accept}'.");
        }
        bool tool = skills[0].Tool;
        FletLockedLibrary locked = FrogAiProject.Locked(lockFile, skills[0].Package, tool)!;
        SortedDictionary<string, string> accepted = new(locked.AiSkills.ToDictionary(), StringComparer.Ordinal);
        List<string> enabled = [];
        foreach (FrogAiSkillEntry entry in skills)
        {
            FrogAiSkill skill = entry.Skill.Skill;
            if (entry.State == FrogAiSkillState.Enabled)
            {
                _out.Line(_out.Dim($"  {Named(entry.Package, tool)}/{skill.Name} is already enabled."));
                continue;
            }
            FrogPublishedVersion? published = await ShowSkill(project, registry, entry, verbose: false);
            FrogPublishedSkill? registered = published?.Ai?.FirstOrDefault(item => item.Name == skill.Name);
            if (published is { Yanked: true })
                throw new FrogPackageException($"{entry.Package} {entry.Version} is yanked: its skills cannot be enabled.", $"Update it: frog update {entry.Package}");
            if (registered is { Quarantined: true })
                throw new FrogPackageException($"{Named(entry.Package, tool)}/{skill.Name} is in quarantine on the registry: it cannot be enabled.",
                    "It was reported; an administrator reviews it. Look at the package's page on the registry.");
            if (published is not null && registered is not null && registered.Sha256 != skill.Sha256)
                throw new FrogPackageException($"The registry reviewed other bytes for {Named(entry.Package, tool)}/{skill.Name} than the installed ones.",
                    "Reinstall (frog install) and report it to the registry if it persists.");
            if (published?.PublishedAt is { } at && !_args.Flag("allow-new") &&
                DateTimeOffset.UtcNow - at < FrogCooldown.For(registry))
                throw new FrogPackageException($"{entry.Package} {entry.Version} was published {FrogFormat.Age(DateTimeOffset.UtcNow - at)} ago: " +
                    "its skills wait out the cooldown like a new version does.", "Wait, or pass --allow-new once you have read it.");

            bool flagged = entry.Skill.Review.FlaggedCount > 0;
            string? accept = accepts.FirstOrDefault(value => skill.Sha256.StartsWith(value, StringComparison.Ordinal));
            if (accept is not null)
            {
                if (flagged && !_args.Flag("accept-findings"))
                    throw new FrogPackageException($"{Named(entry.Package, tool)}/{skill.Name} has {entry.Skill.Review.FlaggedCount} flagged finding(s).",
                        "Read them above; to enable it anyway add --accept-findings.");
            }
            else if (CanAsk && accepts.Count == 0)
            {
                Console.Out.Flush();
                Console.Error.Write(flagged
                    ? $"\n  {_out.Yellow("⚠")} This skill has flagged findings. Type yes to enable it anyway: "
                    : $"\n  Enable {Named(entry.Package, tool)}/{skill.Name} for this project (it will be exported to your agents)? {_out.Dim("[y/N] ")}");
                string answer = Console.ReadLine()?.Trim() ?? "";
                bool yes = flagged ? answer == "yes" : answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
                if (!yes)
                {
                    _out.Error(_out.Dim("  ↳ not enabled"));
                    continue;
                }
            }
            else
            {
                throw new FrogPackageException($"{Named(entry.Package, tool)}/{skill.Name} is enabled only once you have read it.",
                    $"Read it with frog ai show {Named(entry.Package, tool)}/{skill.Name}, then pass --accept {skill.Sha256[..19]}" +
                    (flagged ? " --accept-findings" : "") + ".");
            }
            accepted[skill.Name] = skill.Sha256;
            KeepAcceptedCopy(project, entry.Package, tool, skill);
            enabled.Add($"{Named(entry.Package, tool)}/{skill.Name}");
        }
        if (enabled.Count == 0)
            return 0;
        FletDependencyLock updated = FrogAiProject.WithAccepted(lockFile, locked.Name, accepted, tool);
        FrogAiProject.WriteLock(project, updated);
        FrogAiExportReport report = FrogAiProject.Export(project, updated, null, check: false, hosts);
        Succeed(enabled.Count == 1 ? "Skill enabled" : "Skills enabled",
            [.. enabled.Select(name => _out.Green("+ ") + name), .. ExportLines(report)]);
        foreach (string warning in report.Warnings)
            Warn(warning);
        return 0;
    }

    private int AiDisable(FrogProject project, FletDependencyLock lockFile, string?[] hosts)
    {
        (string package, string? skill, bool asTool) = Target();
        // A dependency of that name first, then a project tool; tool: names the tool.
        bool tool = asTool || (lockFile.Find(package) is null && lockFile.Tools.ContainsKey(package));
        FletLockedLibrary locked = FrogAiProject.Locked(lockFile, tool ? package : lockFile.Canonical(package), tool) ??
            throw new FrogPackageException($"{Named(package, tool)} is not in {FletPackageLayout.LockFileName}.");
        SortedDictionary<string, string> accepted = new(locked.AiSkills.ToDictionary(), StringComparer.Ordinal);
        List<string> removed = skill is null ? [.. accepted.Keys] : accepted.ContainsKey(skill) ? [skill] : [];
        if (removed.Count == 0)
        {
            Succeed("Nothing to disable", [_out.Dim(skill is null ? $"{Named(package, tool)} has no enabled skill." : $"{Named(package, tool)}/{skill} is not enabled.")]);
            return 0;
        }
        foreach (string name in removed)
            accepted.Remove(name);
        FletDependencyLock updated = FrogAiProject.WithAccepted(lockFile, locked.Name, accepted, tool);
        FrogAiProject.WriteLock(project, updated);
        FrogAiExportReport report = FrogAiProject.Export(project, updated, null, check: false, hosts);
        Succeed(removed.Count == 1 ? "Skill disabled" : "Skills disabled",
            [.. removed.Select(name => _out.Red("- ") + $"{Named(locked.Name, tool)}/{name}"), .. ExportLines(report)]);
        foreach (string warning in report.Warnings)
            Warn(warning);
        return 0;
    }

    // ───────────────────────────── export ─────────────────────────────

    private int AiExport(FrogProject project, FletDependencyLock lockFile, string?[] hosts)
    {
        string? to = _args.Value("to");
        IReadOnlyCollection<string>? formats = to?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool check = _args.Flag("check");
        FrogAiExportReport report = FrogAiProject.Export(project, lockFile, formats, check, hosts);
        foreach (string warning in report.Warnings)
            Warn(warning);
        if (check)
        {
            if (!report.UpToDate)
            {
                Fail("The AI skill exports are out of date", string.Join("\n", ExportLines(report)), "Run frog ai export.");
                return 1;
            }
            Succeed("AI skill exports up to date", [_out.Dim("formats: " + string.Join(", ", report.Formats))]);
            return 0;
        }
        Succeed(report.UpToDate ? "AI skill exports already up to date" : "AI skills exported", ExportLines(report));
        return 0;
    }

    private List<string> ExportLines(FrogAiExportReport report)
    {
        List<string> lines = [];
        lines.AddRange(report.Written.Select(path => _out.Green("written ") + path));
        lines.AddRange(report.Removed.Select(path => _out.Red("removed ") + path));
        if (report.Unchanged.Count > 0)
            lines.Add(_out.Dim($"{report.Unchanged.Count} unchanged"));
        lines.Add(_out.Dim("formats: " + string.Join(", ", report.Formats)));
        return lines;
    }

    // ───────────────────────────── install ─────────────────────────────

    /// <summary>Asks, for each accepted skill a new version changes, whether to accept the new text.</summary>
    private IReadOnlySet<string> AskAiSkillChanges(IReadOnlyList<FrogAiSkillChange> changes)
    {
        HashSet<string> accepted = new(StringComparer.Ordinal);
        foreach (FrogAiSkillChange change in changes)
        {
            Console.Out.Flush();
            _out.Error();
            _out.Error("  " + _out.Yellow("⚠ ") + _out.Bold($"The AI skill {change.Key} changes in {change.ToVersion}"));
            foreach (FrogAiFinding finding in change.Skill.Review.Findings)
                _out.Error("    " + _out.Yellow(finding.Code) + $" line {finding.Line}: {finding.Why}");
            string diff = change.PreviousText is null ? Visible(change.Skill.Skill.Text) : FrogAiDiff.Format(change.PreviousText, change.Skill.Skill.Text);
            foreach (string line in Visible(diff).TrimEnd('\n').Split('\n'))
                _out.Error("    " + line);
            Console.Error.Write("  " + (change.Skill.Review.FlaggedCount > 0 ? "Type yes to keep it enabled: " : "Keep it enabled? " + _out.Dim("[y/N] ")));
            string answer = Console.ReadLine()?.Trim() ?? "";
            bool yes = change.Skill.Review.FlaggedCount > 0 ? answer == "yes" : answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
            _out.Error(_out.Dim(yes ? "  ↳ kept" : "  ↳ disabled"));
            if (yes)
                accepted.Add(change.Key);
        }
        return accepted;
    }
}
