using System.Text;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>One project tool to put in place: <c>tools { alice.fmt = "^1.4" }</c>.</summary>
public sealed class FrogProjectToolRequest
{
    /// <summary>The project folder.</summary>
    public required string ProjectDirectory { get; init; }

    /// <summary>The tool, as the manifest declares it.</summary>
    public required FletProjectDependency Tool { get; init; }

    /// <summary>The tool's lock from <c>frog.lock</c>, or null to resolve it.</summary>
    public FletDependencyLock? Locked { get; init; }

    /// <summary>The registry the archives come from.</summary>
    public required IFrogRegistry Registry { get; init; }

    /// <summary>The shared archive cache.</summary>
    public required FrogCache Cache { get; init; }

    /// <summary>The cooldown, as for libraries.</summary>
    public TimeSpan Cooldown { get; init; }

    /// <summary>Capabilities granted without asking (<c>--allow-capability</c>).</summary>
    public IReadOnlyCollection<string> AllowedCapabilities { get; init; } = [];

    /// <summary>Asks about capabilities, as for libraries.</summary>
    public Func<IReadOnlyList<FrogCapabilityRequest>, bool>? ConfirmCapabilities { get; init; }

    /// <summary>Whether a new signing key is accepted.</summary>
    public bool AllowSignerChange { get; init; }

    /// <summary>The native-library options.</summary>
    public FrogNativeOptions Native { get; init; } = new();

    /// <summary>Progress.</summary>
    public IFrogProgress? Progress { get; init; }

    /// <summary>The clock (tests).</summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>
    /// Installs again from the lock even when the folder looks in place: a folder this frog did not install (copied,
    /// committed to the repository) or whose files changed is never trusted, only replaced.
    /// </summary>
    public bool Reinstall { get; init; }
}

/// <summary>A project tool in place.</summary>
/// <param name="Folder">Its folder, <c>.frog/tools/&lt;owner.name&gt;</c>.</param>
/// <param name="Lock">Its lock, to record under <c>"tools"</c> in the project's <c>frog.lock</c>.</param>
/// <param name="Receipt">Its commands, capabilities and sandbox.</param>
/// <param name="Report">The install, or null when the folder was already what the lock says.</param>
public sealed record FrogProjectTool(string Folder, FletDependencyLock Lock, FrogToolReceipt Receipt, FrogInstallReport? Report);

/// <summary>
/// The tools a project declares (<c>tools { … }</c>) and runs with <c>frog x</c>: each an environment of its own in
/// <c>.frog/tools/&lt;owner.name&gt;</c>, so that its dependencies never mix with the project's, locked in the project's
/// <c>frog.lock</c> under <c>"tools"</c>. A tool not in the lock is resolved only by <c>frog install</c>, never by
/// <c>frog x</c>; one in the lock is put in place from the lock, the same versions and checksums.
/// </summary>
public static class FrogProjectTools
{
    /// <summary>The folder of <paramref name="tool"/> in the project.</summary>
    public static string Folder(string projectDirectory, string tool)
    {
        if (!FletPackageNaming.IsValid(tool))
            throw new FrogPackageException($"'{tool}' is not a package name.");
        return Path.Combine(projectDirectory, FletPackageLayout.StateDirectory, "tools", tool);
    }

    /// <summary>
    /// Whether the tool's folder holds exactly what <paramref name="locked"/> says, and its commands are written. The
    /// AI skills the project accepted (<c>frog ai enable</c>) are its choice, not part of the install: the folder's
    /// lock never holds them, and they are left out of the comparison.
    /// </summary>
    public static bool IsReady(string projectDirectory, string tool, FletDependencyLock locked)
    {
        string folder = Folder(projectDirectory, tool);
        string lockPath = Path.Combine(folder, FletPackageLayout.LockFileName);
        if (!File.Exists(lockPath) || !File.Exists(Path.Combine(folder, FrogToolReceipt.FileName)))
            return false;
        return File.ReadAllBytes(lockPath).AsSpan().SequenceEqual(locked.WithoutAiSkills().ToBytes());
    }

    /// <summary>
    /// The SHA-256 of a tool's lock as <c>frog.lock</c> holds it, its accepted AI skills left out (<c>sha256:</c> + 64
    /// hex digits): enabling or disabling one of its skills does not make the tool a stranger.
    /// </summary>
    public static string LockHash(FletDependencyLock locked)
    {
        ArgumentNullException.ThrowIfNull(locked);
        return "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(locked.WithoutAiSkills().ToBytes()));
    }

    /// <summary>
    /// Whether this frog installed the tool's folder for this project, from this lock, and its files are still those
    /// it installed (<see cref="FrogProjectToolTrust"/>): only then does a shim run it.
    /// </summary>
    public static bool IsTrusted(FrogProjectToolTrust trust, string projectDirectory, string tool, FletDependencyLock locked)
    {
        ArgumentNullException.ThrowIfNull(trust);
        string folder = Folder(projectDirectory, tool);
        return IsReady(projectDirectory, tool, locked) &&
               trust.Find(projectDirectory, tool) is { } record &&
               record.Lock == LockHash(locked) &&
               record.Fingerprint == FrogToolPolicy.Fingerprint(folder);
    }

    /// <summary>The receipt of a project tool in place, or null.</summary>
    public static FrogToolReceipt? ReadReceipt(string projectDirectory, string tool)
    {
        string path = Path.Combine(Folder(projectDirectory, tool), FrogToolReceipt.FileName);
        return File.Exists(path) ? FrogToolReceipt.Read(File.ReadAllBytes(path), out _) : null;
    }

    /// <summary>
    /// Puts the tool in place: from its lock when there is one (frozen: nothing is resolved again), else resolved as a
    /// dependency would be, capabilities asked about the same way. No package code runs.
    /// </summary>
    public static async Task<FrogProjectTool> InstallAsync(FrogProjectToolRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string name = request.Tool.Name;
        if (request.Tool.Git is not null)
            throw new FrogPackageException($"The tool {name} comes from Git; tools come from a registry.");
        string folder = Folder(request.ProjectDirectory, name);
        if (!request.Reinstall && request.Locked is { } locked && IsReady(request.ProjectDirectory, name, locked) &&
            ReadReceipt(request.ProjectDirectory, name) is { } ready)
            return new FrogProjectTool(folder, locked, ready, null);

        string parent = Path.GetDirectoryName(folder)!;
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, ".staging-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllText(Path.Combine(staging, FletProjectManifest.DefaultFileName),
                FrogToolInstaller.ManifestText(name, request.Tool.Requirement), new UTF8Encoding(false));
            // The accepted AI skills stay in the project's frog.lock (FrogAiProject.CarryToolSkills puts them back).
            if (request.Locked is not null)
                File.WriteAllBytes(Path.Combine(staging, FletPackageLayout.LockFileName), request.Locked.WithoutAiSkills().ToBytes());
            FrogProject project = FrogProject.LoadExact(staging);
            FrogInstallReport report = await FrogInstaller.InstallAsync(new FrogInstallRequest
            {
                Project = project,
                Registry = request.Registry,
                Cache = request.Cache,
                Progress = request.Progress,
                // From the lock: exactly its versions; a lock that no longer fits is an error, not a new resolution.
                Frozen = request.Locked is not null,
                AllowedCapabilities = request.AllowedCapabilities,
                ConfirmCapabilities = request.ConfirmCapabilities,
                Cooldown = request.Cooldown,
                Now = request.Now,
                Native = request.Native,
                AllowSignerChange = request.AllowSignerChange
            }, cancellationToken).ConfigureAwait(false);

            FletLockedLibrary tool = report.Lock.Find(name) ?? throw new FrogPackageException($"The install of {name} does not hold {name}.");
            FrogToolPolicy.RefuseProcess(name, tool.Version, report.Lock);
            string packageFolder = FletPackageLayout.PackageDirectory(staging, tool.Name);
            FletPackageMetadata metadata = FrogToolInstaller.ReadPackage(packageFolder);
            if (metadata.Commands.Count == 0)
            {
                throw new FrogPackageException($"{name} {tool.Version} declares no commands: it is a library.",
                    $"Move it from 'tools' to 'dependencies' in {FletProjectManifest.DefaultFileName}.");
            }
            FrogToolEntry.WriteEntries(staging, packageFolder, tool.Name, metadata.Commands);
            FrogToolReceipt receipt = new(name, request.Tool.Requirement, tool.Version, null,
                metadata.Commands.Select(command => new FrogToolCommand(command.Name, command.Name, command.Function, command.Description)).ToArray(),
                FletCapabilities.Normalize(report.Lock.Packages.SelectMany(locked => locked.GrantedCapabilities)),
                metadata.Sandbox, request.Now ?? DateTimeOffset.UtcNow);
            File.WriteAllBytes(Path.Combine(staging, FrogToolReceipt.FileName), receipt.ToBytes());

            // In place: the old folder (its data kept) goes, the staging folder takes its name.
            string? old = null;
            if (Directory.Exists(folder))
            {
                old = Path.Combine(parent, ".old-" + Guid.NewGuid().ToString("N")[..12]);
                Directory.Move(folder, old);
                if (Directory.Exists(Path.Combine(old, "data")))
                    Directory.Move(Path.Combine(old, "data"), Path.Combine(staging, "data"));
            }
            Directory.Move(staging, folder);
            if (old is not null)
                TryDelete(old);
            return new FrogProjectTool(folder, report.Lock, receipt, report);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    /// <summary>Removes the folders of tools the manifest no longer declares.</summary>
    public static void RemoveUndeclared(string projectDirectory, IEnumerable<string> declared)
    {
        string tools = Path.Combine(projectDirectory, FletPackageLayout.StateDirectory, "tools");
        if (!Directory.Exists(tools))
            return;
        HashSet<string> keep = new(declared, StringComparer.Ordinal);
        foreach (string folder in Directory.EnumerateDirectories(tools))
        {
            string name = Path.GetFileName(folder);
            if (!keep.Contains(name))
                TryDelete(folder);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left for the next install.
        }
    }
}
