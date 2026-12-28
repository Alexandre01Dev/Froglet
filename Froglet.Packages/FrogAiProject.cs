using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>Where a skill of an installed package stands for this project.</summary>
public enum FrogAiSkillState
{
    /// <summary>Not accepted: the default for every skill.</summary>
    Off,

    /// <summary>Accepted in frog.lock with exactly these bytes: exported.</summary>
    Enabled,

    /// <summary>Accepted once, but the installed bytes differ from the accepted hash: asked again, not exported.</summary>
    Changed,
}

/// <summary>One skill of an installed package, with its state for this project.</summary>
/// <param name="Package">Installed package name.</param>
/// <param name="Version">Installed version.</param>
/// <param name="Integrity">Package integrity value from the lock file.</param>
/// <param name="Skill">Reviewed skill metadata.</param>
/// <param name="State">Current review status.</param>
/// <param name="AcceptedSha">Last accepted digest, if any.</param>
/// <param name="Tool">Whether the package is one of the project's tools (<c>tools { … }</c>), not a dependency.</param>
public sealed record FrogAiSkillEntry(
    string Package,
    string Version,
    string Integrity,
    FrogAiReviewedSkill Skill,
    FrogAiSkillState State,
    string? AcceptedSha,
    bool Tool = false);

/// <summary>The AI section of one installed package: its skills, or why they could not be read.</summary>
/// <param name="Package">Installed package name.</param>
/// <param name="Version">Installed version.</param>
/// <param name="Integrity">Package integrity value from the lock file.</param>
/// <param name="Skills">Skills in the package.</param>
/// <param name="Problem">Reason the skills could not be read, if any.</param>
/// <param name="Tool">
/// Whether the package is one of the project's tools: its skills are read from <c>.frog/tools/&lt;name&gt;</c> and
/// accepted in its entry under <c>"tools"</c> in frog.lock. A tool installed only for the user (<c>frog tool
/// install</c>) is in no project's lock, so its skills are never listed nor exported.
/// </param>
public sealed record FrogAiPackageSkills(string Package, string Version, string Integrity, IReadOnlyList<FrogAiSkillEntry> Skills, string? Problem,
    bool Tool = false);

/// <summary>An accepted skill whose bytes change with a new version: shown and asked about again.</summary>
public sealed record FrogAiSkillChange(string Package, string FromVersion, string ToVersion, FrogAiReviewedSkill Skill, string? PreviousText)
{
    public string Key => Package + "/" + Skill.Skill.Name;
}

/// <summary>What an export wrote or would write.</summary>
public sealed record FrogAiExportReport(
    IReadOnlyList<string> Written,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Unchanged,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Formats)
{
    public bool UpToDate => Written.Count == 0 && Removed.Count == 0;
}

/// <summary>
/// The AI skills of a project's installed packages (Docs/PACKAGES.md, AI skills): what <c>frog ai list</c>, <c>show</c>,
/// <c>enable</c>, <c>disable</c> and <c>export</c> read and write. Every skill is off until the project accepts its
/// exact bytes in frog.lock; only accepted skills are exported, each package's under frog's guard
/// (<see cref="FrogAiSkillGuard"/>), and frog only ever removes files it wrote itself.
/// </summary>
public static class FrogAiProject
{
    /// <summary>Where frog records the files it exported: in the project's state folder, never committed.</summary>
    public const string ExportManifestPath = ".frog/ai-export.json";

    /// <summary>The export formats, by the name <c>--to</c> takes.</summary>
    public static readonly IReadOnlyList<string> Formats = ["agents", "claude", "agents-md", "cursor", "copilot"];

    public const string AgentsMdBegin = "<!-- frog ai export: begin (written by frog ai export; edit outside these lines) -->";
    public const string AgentsMdEnd = "<!-- frog ai export: end -->";

    // ───────────────────────────── reading ─────────────────────────────

    /// <summary>The check context of a package from its manifest text: its upstream and repository hosts, and extras.</summary>
    public static FrogAiContext Context(string name, string version, string manifestText, string manifestPath, IEnumerable<string?> extraUrls)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(manifestText, manifestPath);
        FletPackageMetadata? package = result.IsSuccess ? result.Manifest!.Package : null;
        IEnumerable<string?> urls = (package?.Upstreams.Select(upstream => (string?)upstream.Url) ?? [])
            .Append(package?.Repository).Concat(extraUrls);
        return FrogAiContext.For(name, version, urls);
    }

    /// <summary>The reviewed skills of an archive; throws <see cref="FrogAiSkillException"/> when they are refused.</summary>
    public static IReadOnlyList<FrogAiReviewedSkill> FromArchive(string name, string version, byte[] archive, IEnumerable<string?> extraUrls) =>
        FrogAiSkills.FromArchive(archive, Context(name, version, FrogArchive.ReadManifestText(archive),
            $"{name}/{FletProjectManifest.DefaultFileName}", extraUrls));

    /// <summary>The files of an installed package's AI section, keyed by their archive path (<c>ai-skills/…</c>).</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadInstalled(string packageFolder)
    {
        SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal);
        string root = Path.Combine(packageFolder, "ai-skills");
        if (!Directory.Exists(root))
            return files;
        long total = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new FrogPackageException($"'{file}' is a link: an installed package holds plain files only.");
            long length = new FileInfo(file).Length;
            total += length;
            if (files.Count >= FrogAiSkills.MaxSkills + 1 || length > FrogAiSkills.MaxSkillBytes + 1 || total > FrogAiSkills.MaxTotalBytes + 1)
            {
                files["ai-skills/(too many or too large)"] = [];
                break;
            }
            string relative = Path.GetRelativePath(packageFolder, file).Replace(Path.DirectorySeparatorChar, '/');
            files[relative] = File.ReadAllBytes(file);
        }
        return files;
    }

    /// <summary>
    /// Every installed package's skills, with their state against the lock: the dependencies', then the project tools'
    /// (each tool's own package only, not the libraries it uses).
    /// </summary>
    public static IReadOnlyList<FrogAiPackageSkills> List(FrogProject project, FletDependencyLock lockFile, IEnumerable<string?> extraUrls)
    {
        List<FrogAiPackageSkills> packages = [];
        string?[] extras = extraUrls.ToArray();
        foreach (FletLockedLibrary locked in lockFile.Packages)
        {
            if (ListOne(locked, FletPackageLayout.PackageDirectory(project.Directory, locked.Name), extras, tool: false) is { } package)
                packages.Add(package);
        }
        foreach ((string name, FletDependencyLock toolLock) in lockFile.Tools.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (toolLock.Find(name) is not { } locked)
                continue;
            // Only a folder that holds what frog.lock says: a tool folder copied in or changed by hand is not read.
            string toolFolder = FrogProjectTools.Folder(project.Directory, name);
            if (!FrogProjectTools.IsReady(project.Directory, name, toolLock))
            {
                if (Directory.Exists(toolFolder) || locked.AiSkills.Count > 0)
                    packages.Add(new FrogAiPackageSkills(name, locked.Version, locked.Integrity, [],
                        "the tool is not installed as frog.lock says: run frog install", Tool: true));
                continue;
            }
            if (ListOne(locked, FletPackageLayout.PackageDirectory(toolFolder, name), extras, tool: true) is { } package)
                packages.Add(package);
        }
        return packages;
    }

    private static FrogAiPackageSkills? ListOne(FletLockedLibrary locked, string folder, string?[] extras, bool tool)
    {
        if (!Directory.Exists(folder))
        {
            return locked.AiSkills.Count > 0
                ? new FrogAiPackageSkills(locked.Name, locked.Version, locked.Integrity, [], "not installed: run frog install", tool)
                : null;
        }
        IReadOnlyDictionary<string, byte[]> files = ReadInstalled(folder);
        if (files.Count == 0)
        {
            return locked.AiSkills.Count > 0
                ? new FrogAiPackageSkills(locked.Name, locked.Version, locked.Integrity, [], "this version has no AI skills any more", tool)
                : null;
        }
        try
        {
            string manifestPath = FletProjectManifest.PathIn(folder);
            FrogAiContext context = Context(locked.Name, locked.Version, File.ReadAllText(manifestPath), manifestPath, extras);
            IReadOnlyList<FrogAiReviewedSkill> skills = FrogAiSkills.Check(files, context);
            return new FrogAiPackageSkills(locked.Name, locked.Version, locked.Integrity, skills.Select(skill =>
            {
                string? accepted = locked.AiSkills.GetValueOrDefault(skill.Skill.Name);
                FrogAiSkillState state = accepted is null ? FrogAiSkillState.Off
                    : accepted == skill.Skill.Sha256 ? FrogAiSkillState.Enabled : FrogAiSkillState.Changed;
                return new FrogAiSkillEntry(locked.Name, locked.Version, locked.Integrity, skill, state, accepted, tool);
            }).ToArray(), null, tool);
        }
        catch (FrogPackageException exception)
        {
            return new FrogAiPackageSkills(locked.Name, locked.Version, locked.Integrity, [], exception.Message, tool);
        }
    }

    /// <summary>
    /// The lock entry a package's skills are accepted in: the dependency's, or with <paramref name="tool"/> the tool's
    /// own entry in its lock under <c>"tools"</c>. Null when the lock does not hold it.
    /// </summary>
    public static FletLockedLibrary? Locked(FletDependencyLock lockFile, string package, bool tool) =>
        tool
            ? lockFile.Tools.TryGetValue(package, out FletDependencyLock? toolLock) ? toolLock.Find(package) : null
            : lockFile.Find(package);

    // ───────────────────────────── the lock ─────────────────────────────

    /// <summary>
    /// The lock with <paramref name="package"/>'s accepted skills replaced; with <paramref name="tool"/>, those of the
    /// project tool of that name, in its own entry under <c>"tools"</c>.
    /// </summary>
    public static FletDependencyLock WithAccepted(FletDependencyLock lockFile, string package, IReadOnlyDictionary<string, string> accepted,
        bool tool = false)
    {
        SortedDictionary<string, string> sorted = new(accepted.ToDictionary(), StringComparer.Ordinal);
        if (tool)
        {
            if (!lockFile.Tools.TryGetValue(package, out FletDependencyLock? toolLock) || toolLock.Find(package) is null)
                throw new FrogPackageException($"The tool {package} is not in {FletPackageLayout.LockFileName}.", "Declare it under tools, then run: frog install");
            Dictionary<string, FletDependencyLock> tools = new(lockFile.Tools, StringComparer.Ordinal)
            {
                [package] = toolLock.WithPackages(toolLock.Packages.Select(locked => locked.Name == package ? locked with { AiSkills = sorted } : locked))
            };
            return lockFile.WithTools(tools);
        }
        if (lockFile.Find(package) is null)
            throw new FrogPackageException($"{package} is not in {FletPackageLayout.LockFileName}.", "Add it first: frog add " + package);
        return lockFile.WithPackages(
            lockFile.Packages.Select(locked => locked.Name == lockFile.Canonical(package) ? locked with { AiSkills = sorted } : locked));
    }

    public static void WriteLock(FrogProject project, FletDependencyLock lockFile) =>
        FrogInstaller.WriteAtomically(project.LockPath, lockFile.ToBytes());

    /// <summary>
    /// The accepted skills of the previous lock carried to the new one (frog install and update): kept when the
    /// package's archive is the same, or when the new version's skill has the same bytes; dropped when the skill is
    /// gone, refused by the checks, or held in quarantine; asked about again when its bytes changed — refused with
    /// <c>--frozen</c>, dropped (with a warning) when nobody can answer.
    /// </summary>
    internal static FletDependencyLock Carry(FrogInstallRequest request, FletDependencyLock? current, FletDependencyLock target,
        FrogResolution? resolution, IReadOnlyDictionary<string, byte[]> archives, List<string> warnings)
    {
        if (current is null || current.Packages.All(package => package.AiSkills.Count == 0))
            return target;
        List<FletLockedLibrary> packages = [];
        List<FrogAiSkillChange> changes = [];
        Dictionary<string, SortedDictionary<string, string>> kept = new(StringComparer.Ordinal);
        foreach (FletLockedLibrary package in target.Packages)
        {
            FletLockedLibrary? before = current.Find(package.Name);
            if (before is null || before.AiSkills.Count == 0)
            {
                packages.Add(package);
                continue;
            }
            IReadOnlyList<FrogPublishedSkill> published = resolution?.Index(package.Name)?.Find(package.Version)?.Ai ?? [];
            SortedDictionary<string, string> accepted = new(StringComparer.Ordinal);
            if (before.Integrity == package.Integrity)
            {
                foreach ((string skill, string sha) in before.AiSkills)
                {
                    if (published.Any(entry => entry.Name == skill && entry.Quarantined))
                        warnings.Add($"The AI skill '{skill}' of {package.Name} {package.Version} is in quarantine on the registry: disabled.");
                    else
                        accepted[skill] = sha;
                }
                kept[package.Name] = accepted;
                packages.Add(package with { AiSkills = accepted });
                continue;
            }

            IReadOnlyList<FrogAiReviewedSkill> skills;
            try
            {
                byte[]? archive = archives.GetValueOrDefault(package.Name);
                if (archive is null && request.Cache.TryRead(package.Integrity, out byte[] cached))
                    archive = cached;
                skills = archive is null ? [] : FromArchive(package.Name, package.Version, archive, [request.Registry.Location]);
            }
            catch (FrogPackageException exception)
            {
                warnings.Add($"The AI skills of {package.Name} {package.Version} are refused by the checks, so the ones accepted " +
                             $"for {before.Version} are disabled: {exception.Message.Split('\n')[0]}");
                packages.Add(package);
                continue;
            }
            byte[]? oldArchive = request.Cache.TryRead(before.Integrity, out byte[] old) ? old : null;
            foreach ((string name, string sha) in before.AiSkills)
            {
                FrogAiReviewedSkill? now = skills.FirstOrDefault(skill => skill.Skill.Name == name);
                if (now is null)
                    continue; // the new version no longer has it: nothing to accept
                if (published.Any(entry => entry.Name == name && entry.Quarantined))
                {
                    warnings.Add($"The AI skill '{name}' of {package.Name} {package.Version} is in quarantine on the registry: disabled.");
                    continue;
                }
                if (now.Skill.Sha256 == sha)
                {
                    accepted[name] = sha;
                    continue;
                }
                string? previous = null;
                if (oldArchive is not null)
                {
                    string path = name == FrogAiSkills.GeneratedName ? FrogAiSkills.GeneratedPath : $"{FrogAiSkills.Folder}{name}.md";
                    IReadOnlyDictionary<string, string> texts = FrogArchive.ReadTextEntries(oldArchive, entry => entry == path,
                        _ => FrogAiSkills.MaxSkillBytes + 1, FrogAiSkills.MaxSkillBytes + 1);
                    previous = texts.GetValueOrDefault(path);
                }
                changes.Add(new FrogAiSkillChange(package.Name, before.Version, package.Version, now, previous));
            }
            kept[package.Name] = accepted;
            packages.Add(package with { AiSkills = accepted });
        }

        if (changes.Count > 0)
        {
            if (request.Frozen)
            {
                throw new FrogPackageException(
                    "An AI skill the project accepted changes with the new version, and --frozen forbids accepting it:\n" +
                    string.Join("\n", changes.Select(change => $"  • {change.Package} {change.FromVersion} → {change.ToVersion}: {change.Skill.Skill.Name}")),
                    "Run 'frog install' without --frozen to read the change and accept it again (or 'frog ai disable').");
            }
            IReadOnlySet<string> confirmed = request.ConfirmAiSkills?.Invoke(changes) ?? new HashSet<string>();
            foreach (FrogAiSkillChange change in changes)
            {
                if (confirmed.Contains(change.Key))
                    kept[change.Package][change.Skill.Skill.Name] = change.Skill.Skill.Sha256;
                else
                    warnings.Add($"The AI skill '{change.Skill.Skill.Name}' of {change.Package} changed in {change.ToVersion}: it is disabled " +
                                 $"until you read it again (frog ai show {change.Package}/{change.Skill.Skill.Name}, then frog ai enable).");
            }
            packages = packages.Select(package => kept.TryGetValue(package.Name, out var accepted)
                ? package with { AiSkills = new SortedDictionary<string, string>(accepted, StringComparer.Ordinal) }
                : package).ToList();
        }
        return target.WithPackages(packages);
    }

    /// <summary>
    /// After a project tool was put in place anew (another version, or its folder installed again): the skills the
    /// project accepted for it in <paramref name="before"/> carried to <paramref name="after"/> when the installed bytes
    /// are the ones accepted; a changed skill is dropped until the user reads it again, a held one (quarantine on the
    /// registry, <paramref name="published"/>) is dropped. Never asks: <c>frog ai enable</c> is where a skill is read.
    /// </summary>
    public static FletDependencyLock CarryToolSkills(FletDependencyLock? before, FletDependencyLock after, string tool, string projectDirectory,
        IReadOnlyList<FrogPublishedSkill>? published, IEnumerable<string?> extraUrls, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(warnings);
        if (before?.Find(tool) is not { AiSkills.Count: > 0 } was || after.Find(tool) is not { } now)
            return after;
        string folder = FletPackageLayout.PackageDirectory(FrogProjectTools.Folder(projectDirectory, tool), tool);
        FrogAiPackageSkills? installed = ListOne(now, folder, extraUrls.ToArray(), tool: true);
        SortedDictionary<string, string> accepted = new(StringComparer.Ordinal);
        foreach ((string name, string sha) in was.AiSkills)
        {
            FrogAiSkillEntry? entry = installed?.Skills.FirstOrDefault(skill => skill.Skill.Skill.Name == name);
            if (entry is null)
            {
                if (installed?.Problem is { } problem)
                    warnings.Add($"The AI skill '{name}' of the tool {tool} {now.Version} cannot be read, so it is disabled: {problem.Split('\n')[0]}");
                continue; // gone from this version: nothing to accept
            }
            if (published?.Any(skill => skill.Name == name && skill.Quarantined) == true)
                warnings.Add($"The AI skill '{name}' of the tool {tool} {now.Version} is in quarantine on the registry: disabled.");
            else if (entry.Skill.Skill.Sha256 == sha)
                accepted[name] = sha;
            else
                warnings.Add($"The AI skill '{name}' of the tool {tool} changed in {now.Version}: it is disabled until you read it again " +
                             $"(frog ai show tool:{tool}/{name}, then frog ai enable).");
        }
        return accepted.Count == 0
            ? after
            : after.WithPackages(after.Packages.Select(package => package.Name == tool ? package with { AiSkills = accepted } : package));
    }

    // ───────────────────────────── export ─────────────────────────────

    /// <summary>
    /// The folder or file stem of a package's export: <c>frogpkg-owner-name</c>, or <c>frogpkg-tool-owner-name</c> for a
    /// project tool (a package may be both a dependency and a tool).
    /// </summary>
    public static string ExportId(string package, bool tool = false)
    {
        string id = (tool ? "frogpkg-tool-" : "frogpkg-") + package.Replace('.', '-').Replace('_', '-');
        return id.Length > 64 ? id[..64].TrimEnd('-') : id;
    }

    private sealed record ExportedFile(string Package, IReadOnlyDictionary<string, string> Skills, string? Nonce, string Sha256);

    private sealed record ExportManifest(IReadOnlyList<string> Formats, Dictionary<string, ExportedFile> Files);

    /// <summary>
    /// Writes the exports of every accepted skill (or, with <paramref name="check"/>, only says whether they are up to
    /// date), and removes the exports frog wrote earlier that are no longer accepted. <paramref name="formats"/> null
    /// keeps the formats of the last export, or picks <c>agents</c> and every format whose folder the project has.
    /// </summary>
    public static FrogAiExportReport Export(FrogProject project, FletDependencyLock lockFile, IReadOnlyCollection<string>? formats,
        bool check, IEnumerable<string?> extraUrls)
    {
        string root = project.Directory;
        ExportManifest previous = ReadManifest(root);
        List<string> chosen = (formats ?? (previous.Formats.Count > 0 ? previous.Formats : DetectFormats(root))).Distinct().ToList();
        foreach (string format in chosen)
        {
            if (!Formats.Contains(format))
                throw new FrogPackageException($"Unknown export format '{format}'.", $"Use one or more of: {string.Join(", ", Formats)}.");
        }
        if (chosen.Contains("agents-md") && !chosen.Contains("agents"))
            chosen.Insert(0, "agents"); // AGENTS.md only points at the skill files
        chosen = Formats.Where(chosen.Contains).ToList();

        List<string> warnings = [];
        Dictionary<string, (string Content, ExportedFile Record)> wanted = new(StringComparer.Ordinal);
        List<(string Package, string Path)> pointers = [];
        IReadOnlyList<FrogAiPackageSkills> listed = List(project, lockFile, extraUrls);
        foreach (FrogAiPackageSkills package in listed)
        {
            FletLockedLibrary? locked = Locked(lockFile, package.Package, package.Tool);
            if (locked is null || locked.AiSkills.Count == 0)
                continue;
            if (package.Problem is not null)
            {
                warnings.Add($"{package.Package}: its accepted skills are not exported: {package.Problem.Split('\n')[0]}");
                continue;
            }
            List<FrogAiSkill> skills = [];
            foreach ((string name, string sha) in locked.AiSkills)
            {
                FrogAiSkillEntry? entry = package.Skills.FirstOrDefault(skill => skill.Skill.Skill.Name == name);
                if (entry is null)
                    warnings.Add($"{package.Package}: the accepted skill '{name}' is not installed: not exported.");
                else if (entry.State != FrogAiSkillState.Enabled)
                    warnings.Add($"{package.Package}: the installed '{name}' differs from the bytes frog.lock accepted: not exported (frog ai show {package.Package}/{name}).");
                else
                    skills.Add(entry.Skill.Skill);
            }
            if (skills.Count == 0)
                continue;
            Dictionary<string, string> hashes = skills.ToDictionary(skill => skill.Name, skill => skill.Sha256, StringComparer.Ordinal);
            string id = ExportId(package.Package, package.Tool);
            foreach (string format in chosen)
            {
                string? path = format switch
                {
                    "agents" => $".agents/skills/{id}/SKILL.md",
                    "claude" => $".claude/skills/{id}/SKILL.md",
                    "cursor" => $".cursor/rules/{id}.mdc",
                    "copilot" => $".github/instructions/{id}.instructions.md",
                    _ => null,
                };
                if (path is null)
                    continue;
                // The nonce is kept while the skills are the same bytes, so an export run twice writes nothing; any
                // change of a skill draws a new one, which a new version of the package cannot have seen.
                string nonce = previous.Files.TryGetValue(path, out ExportedFile? before) && before.Nonce is not null &&
                               SameSkills(before.Skills, hashes) ? before.Nonce : FrogAiSkillGuard.NewNonce();
                string content = Render(format, id, package, skills, nonce);
                wanted[path] = (content, new ExportedFile(package.Package, hashes, nonce, Sha(content)));
            }
            if (chosen.Contains("agents"))
                pointers.Add((package.Package, $".agents/skills/{id}/SKILL.md"));
        }

        List<string> written = [], removed = [], unchanged = [];
        Dictionary<string, ExportedFile> records = new(StringComparer.Ordinal);
        foreach ((string path, (string content, ExportedFile record)) in wanted.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            bool exists = File.Exists(full);
            if (exists && File.ReadAllBytes(full).AsSpan().SequenceEqual(bytes))
            {
                unchanged.Add(path);
                records[path] = record;
                continue;
            }
            if (exists && !previous.Files.ContainsKey(path))
            {
                warnings.Add($"{path} exists and frog did not write it: left as it is, not exported there.");
                continue;
            }
            if (exists && previous.Files.TryGetValue(path, out ExportedFile? before) && Sha(File.ReadAllText(full)) != before.Sha256)
                warnings.Add($"{path} was edited by hand: replaced by the accepted text (only the text frog.lock accepted is exported).");
            written.Add(path);
            records[path] = record;
            if (!check)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                FrogInstaller.WriteAtomically(full, bytes);
            }
        }
        foreach ((string path, ExportedFile record) in previous.Files)
        {
            if (wanted.ContainsKey(path) || path == "AGENTS.md")
                continue;
            string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
                continue;
            if (Sha(File.ReadAllText(full)) != record.Sha256)
            {
                warnings.Add($"{path} is no longer exported but was edited by hand: left in place; delete it yourself.");
                continue;
            }
            removed.Add(path);
            if (!check)
            {
                File.Delete(full);
                string? folder = Path.GetDirectoryName(full);
                if (folder is not null && Path.GetFileName(folder).StartsWith("frogpkg-", StringComparison.Ordinal) &&
                    Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
        }

        bool agentsMdBefore = previous.Files.ContainsKey("AGENTS.md");
        if (chosen.Contains("agents-md") || agentsMdBefore)
        {
            string? section = chosen.Contains("agents-md") && pointers.Count > 0 ? AgentsSection(pointers) : null;
            (bool changed, string? warning) = UpdateAgentsMd(root, section, check);
            if (warning is not null)
                warnings.Add(warning);
            if (changed)
                (section is null ? removed : written).Add("AGENTS.md");
            else if (section is not null)
                unchanged.Add("AGENTS.md");
            if (section is not null)
                records["AGENTS.md"] = new ExportedFile("", new Dictionary<string, string>(), null, Sha(section));
        }

        if (!check)
            WriteManifest(root, new ExportManifest(chosen, records));
        return new FrogAiExportReport(written, removed, unchanged, warnings, chosen);
    }

    /// <summary>Refreshes the exports after an install changed the lock, when the project exported before.</summary>
    public static void RefreshAfterInstall(FrogProject project, FletDependencyLock lockFile, string registryLocation, List<string> warnings)
    {
        if (!File.Exists(Path.Combine(project.Directory, ExportManifestPath.Replace('/', Path.DirectorySeparatorChar))))
            return;
        try
        {
            FrogAiExportReport report = Export(project, lockFile, null, check: false, [registryLocation]);
            warnings.AddRange(report.Warnings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FrogPackageException)
        {
            warnings.Add($"The AI skill exports could not be refreshed: {exception.Message} (run frog ai export).");
        }
    }

    private static bool SameSkills(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out string? sha) && sha == pair.Value);

    private static List<string> DetectFormats(string root)
    {
        List<string> formats = ["agents"];
        if (Directory.Exists(Path.Combine(root, ".claude")))
            formats.Add("claude");
        if (File.Exists(Path.Combine(root, "AGENTS.md")))
            formats.Add("agents-md");
        if (Directory.Exists(Path.Combine(root, ".cursor")))
            formats.Add("cursor");
        if (Directory.Exists(Path.Combine(root, ".github", "instructions")) || File.Exists(Path.Combine(root, ".github", "copilot-instructions.md")))
            formats.Add("copilot");
        return formats;
    }

    /// <summary>The always-loaded description: a short provenance prefix and the skills' own descriptions, nothing else.</summary>
    internal static string Description(string package, IReadOnlyList<FrogAiSkill> skills)
    {
        string text = $"[frogpkg {package}] " + string.Join("; ", skills.Select(skill => skill.Description.Trim()));
        return text.Length > 300 ? text[..299] + "…" : text;
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string Render(string format, string id, FrogAiPackageSkills package, IReadOnlyList<FrogAiSkill> skills, string nonce)
    {
        string description = Quote(Description(package.Package, skills));
        string globs = string.Join(",", skills.SelectMany(skill => skill.AppliesTo).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        StringBuilder text = new("---\n");
        switch (format)
        {
            case "agents" or "claude":
                text.Append("name: ").Append(id).Append('\n').Append("description: ").Append(description).Append('\n');
                break;
            case "cursor":
                text.Append("description: ").Append(description).Append('\n');
                if (globs.Length > 0)
                    text.Append("globs: ").Append(globs).Append('\n');
                text.Append("alwaysApply: false\n");
                break;
            case "copilot":
                if (globs.Length > 0)
                    text.Append("applyTo: ").Append(Quote(globs)).Append('\n');
                text.Append("description: ").Append(description).Append('\n');
                break;
        }
        text.Append("---\n");
        text.Append(FrogAiSkillGuard.Wrap(nonce, package.Package, package.Version, package.Integrity, skills));
        return text.ToString();
    }

    private static string AgentsSection(IEnumerable<(string Package, string Path)> pointers)
    {
        StringBuilder text = new();
        text.Append(AgentsMdBegin).Append('\n');
        text.Append("## Third-party package skills\n\n");
        text.Append("Enabled in frog.lock, written by each package's publisher. Read one only when working with its package.\n\n");
        foreach ((string package, string path) in pointers.OrderBy(pointer => pointer.Package, StringComparer.Ordinal))
            text.Append("- ").Append(package).Append(": ").Append(path).Append('\n');
        text.Append(AgentsMdEnd).Append('\n');
        return text.ToString();
    }

    private static (bool Changed, string? Warning) UpdateAgentsMd(string root, string? section, bool check)
    {
        string path = Path.Combine(root, "AGENTS.md");
        string existing = File.Exists(path) ? File.ReadAllText(path) : "";
        int begin = existing.IndexOf(AgentsMdBegin, StringComparison.Ordinal);
        int end = existing.IndexOf(AgentsMdEnd, StringComparison.Ordinal);
        if ((begin < 0) != (end < 0) || begin > end)
            return (false, "AGENTS.md has only one of frog's markers: left as it is; restore or remove them.");
        string updated;
        if (begin >= 0)
        {
            int stop = end + AgentsMdEnd.Length;
            if (stop < existing.Length && existing[stop] == '\n')
                stop++;
            updated = existing[..begin] + (section ?? "") + existing[stop..];
        }
        else if (section is null)
            return (false, null);
        else
            updated = existing.Length == 0 ? section : existing.TrimEnd('\n') + "\n\n" + section;
        if (updated == existing)
            return (false, null);
        if (!check)
        {
            if (updated.Trim().Length == 0)
                File.Delete(path); // the file held nothing but frog's section

            else
                FrogInstaller.WriteAtomically(path, Encoding.UTF8.GetBytes(updated));
        }
        return (true, null);
    }

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static ExportManifest ReadManifest(string root)
    {
        string path = Path.Combine(root, ExportManifestPath.Replace('/', Path.DirectorySeparatorChar));
        Dictionary<string, ExportedFile> files = new(StringComparer.Ordinal);
        List<string> formats = [];
        if (!File.Exists(path))
            return new ExportManifest(formats, files);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 8 });
            JsonElement rootElement = document.RootElement;
            if (rootElement.TryGetProperty("formats", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                formats.AddRange(list.EnumerateArray().Select(item => item.GetString()).OfType<string>().Where(Formats.Contains));
            if (rootElement.TryGetProperty("files", out JsonElement entries) && entries.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty entry in entries.EnumerateObject())
                {
                    if (!IsExportPath(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                        continue; // a hand-edited record can never make frog delete a file of its choice
                    Dictionary<string, string> skills = new(StringComparer.Ordinal);
                    if (entry.Value.TryGetProperty("skills", out JsonElement skillList) && skillList.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty skill in skillList.EnumerateObject())
                            skills[skill.Name] = skill.Value.GetString() ?? "";
                    }
                    files[entry.Name] = new ExportedFile(
                        entry.Value.TryGetProperty("package", out JsonElement package) ? package.GetString() ?? "" : "",
                        skills,
                        entry.Value.TryGetProperty("nonce", out JsonElement nonce) ? nonce.GetString() : null,
                        entry.Value.TryGetProperty("sha256", out JsonElement sha) ? sha.GetString() ?? "" : "");
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable record is treated as no record: frog then removes nothing and overwrites nothing it did not write.
        }
        return new ExportManifest(formats, files);
    }

    /// <summary>Only paths frog itself writes may be recorded, so the record never names another file.</summary>
    internal static bool IsExportPath(string path)
    {
        if (path == "AGENTS.md")
            return true;
        string[] prefixes = [".agents/skills/frogpkg-", ".claude/skills/frogpkg-", ".cursor/rules/frogpkg-", ".github/instructions/frogpkg-"];
        if (!prefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)) || path.Contains("..", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Contains(':'))
            return false;
        return path.EndsWith("/SKILL.md", StringComparison.Ordinal) && path.Count(c => c == '/') == 3 ||
               path.EndsWith(".mdc", StringComparison.Ordinal) && path.Count(c => c == '/') == 2 ||
               path.EndsWith(".instructions.md", StringComparison.Ordinal) && path.Count(c => c == '/') == 2;
    }

    private static void WriteManifest(string root, ExportManifest manifest)
    {
        string path = Path.Combine(root, ExportManifestPath.Replace('/', Path.DirectorySeparatorChar));
        if (manifest.Files.Count == 0 && !File.Exists(path))
            return;
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", 1);
            writer.WriteStartArray("formats");
            foreach (string format in manifest.Formats)
                writer.WriteStringValue(format);
            writer.WriteEndArray();
            writer.WriteStartObject("files");
            foreach ((string file, ExportedFile record) in manifest.Files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject(file);
                writer.WriteString("package", record.Package);
                writer.WriteStartObject("skills");
                foreach ((string skill, string sha) in record.Skills.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    writer.WriteString(skill, sha);
                writer.WriteEndObject();
                if (record.Nonce is not null)
                    writer.WriteString("nonce", record.Nonce);
                writer.WriteString("sha256", record.Sha256);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        FrogInstaller.WriteAtomically(path, stream.ToArray());
    }
}
