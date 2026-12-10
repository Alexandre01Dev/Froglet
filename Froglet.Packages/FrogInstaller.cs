using System.Diagnostics;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>The stages of an install, in order; the CLI weighs them into one progress bar.</summary>
public enum FrogPhase
{
    Resolve,
    Download,
    Install
}

/// <summary>Receives progress from long operations. Implementations must be thread-safe.</summary>
public interface IFrogProgress
{
    /// <param name="phase">The current stage.</param>
    /// <param name="fraction">Progress inside the stage, from 0 to 1.</param>
    /// <param name="detail">What is happening right now (a package name, a size…).</param>
    void Report(FrogPhase phase, double fraction, string detail);
}

/// <summary>What one install should do.</summary>
public sealed class FrogInstallRequest
{
    public required FrogProject Project { get; init; }

    public required IFrogRegistry Registry { get; init; }

    public required FrogCache Cache { get; init; }

    /// <summary>Refuse to change <c>frog.lock</c> (for CI): an outdated lock is an error.</summary>
    public bool Frozen { get; init; }

    /// <summary>
    /// Packages to re-resolve to their newest allowed version: null keeps every locked version that
    /// still fits, an empty set updates everything, otherwise only the named packages move.
    /// </summary>
    public IReadOnlyCollection<string>? Update { get; init; }

    public IFrogProgress? Progress { get; init; }

    /// <summary>
    /// The dependencies being added (<c>frog add json</c>): the packages they bring into the lock are granted what
    /// they declare without asking, because the user just named them and the grant is printed. Everything else that
    /// would gain a capability not granted before needs <see cref="AllowedCapabilities"/> or <see cref="ConfirmCapabilities"/>.
    /// </summary>
    public IReadOnlyCollection<string> Adding { get; init; } = [];

    /// <summary>Capabilities the user allowed for this run (<c>--allow-capability</c>), for any package.</summary>
    public IReadOnlyCollection<string> AllowedCapabilities { get; init; } = [];

    /// <summary>
    /// Asked, before anything is unpacked, about packages that would gain capabilities neither granted before nor
    /// allowed; true grants them. Null — no terminal to ask on — refuses them.
    /// </summary>
    public Func<IReadOnlyList<FrogCapabilityRequest>, bool>? ConfirmCapabilities { get; init; }

    /// <summary>The new-version cooldown for resolution (<see cref="FrogCooldown"/>); zero turns it off.</summary>
    public TimeSpan Cooldown { get; init; }

    /// <summary>The clock the cooldown is measured against; now when null.</summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>Exact versions named for this run (<c>frog update json@1.4.0</c>), see <see cref="FrogResolveOptions.Exact"/>.</summary>
    public IReadOnlyDictionary<string, string>? Exact { get; init; }

    /// <summary>How native libraries are downloaded and built (<see cref="FrogNativeInstaller"/>).</summary>
    public FrogNativeOptions Native { get; init; } = new();

    /// <summary>Checks Git sources out (<c>dependency x git+…@v1.2.0</c>); null refuses them (<see cref="FrogGitSources"/>).</summary>
    public IFrogGitFetcher? Git { get; init; }

    /// <summary>
    /// Opens a registry <c>registries { }</c> names, from its address as written (a folder is relative to the project). Null
    /// opens it without a token; <c>frog</c> passes one that adds the token <c>frog login</c> stored for that address.
    /// </summary>
    public Func<string, IFrogRegistry>? OpenRegistry { get; init; }

    /// <summary>
    /// Accept a package whose signing key differs from the one <c>frog.lock</c> pinned, or that is no longer signed
    /// (<c>--allow-signer-change</c>). Without it such a package is refused: that is how a taken-over registry or
    /// account shows. An invalid signature is refused whatever this says.
    /// </summary>
    public bool AllowSignerChange { get; init; }

    /// <summary>
    /// Asked when an AI skill the project accepted changes with a new version (Docs/PACKAGES.md, AI skills): returns
    /// the keys (<see cref="FrogAiSkillChange.Key"/>) accepted again. Null, or a key left out, disables the skill with a
    /// warning; with <see cref="Frozen"/> the install fails instead.
    /// </summary>
    public Func<IReadOnlyList<FrogAiSkillChange>, IReadOnlySet<string>>? ConfirmAiSkills { get; init; }
}

/// <summary>A package whose installed version changed: <see cref="From"/> is null when added, <see cref="To"/> when removed.</summary>
public sealed record FrogInstallChange(string Name, string? From, string? To);

/// <summary>A package that would gain capabilities it was not granted before.</summary>
/// <param name="Name">The package.</param>
/// <param name="Version">The version being installed.</param>
/// <param name="PreviousVersion">The version the lock had, or null for a package new to the lock.</param>
/// <param name="Capabilities">The capabilities it would gain.</param>
public sealed record FrogCapabilityRequest(string Name, string Version, string? PreviousVersion, IReadOnlyList<string> Capabilities)
{
    /// <summary>One line for a terminal: <c>weather 1.2.0 → 1.3.0 now wants net (network access…)</c>.</summary>
    public string Describe() =>
        (PreviousVersion is null
            ? $"{Name} {Version} (not granted anything in frog.lock yet) wants "
            : PreviousVersion == Version
                ? $"{Name} {Version} wants "
                : $"{Name} {PreviousVersion} → {Version} now wants ") +
        string.Join(", ", Capabilities.Select(capability => $"{capability} ({FletCapabilities.Describe(capability)})"));
}

/// <summary>Capabilities written to the lock for a package by this install.</summary>
/// <param name="Name">The package.</param>
/// <param name="Version">Its version.</param>
/// <param name="Capabilities">Every capability it now holds.</param>
/// <param name="Added">Those it did not hold before (all of them for a package new to the lock).</param>
public sealed record FrogCapabilityGrant(string Name, string Version, IReadOnlyList<string> Capabilities, IReadOnlyList<string> Added);

/// <summary>
/// An install refused because packages would gain capabilities nobody allowed. Nothing was unpacked and the lock
/// is unchanged.
/// </summary>
public sealed class FrogCapabilityException : FrogPackageException
{
    public FrogCapabilityException(IReadOnlyList<FrogCapabilityRequest> requests) : base(
        (requests.Count == 1
            ? "A package would reach more than frog.lock grants it:\n"
            : "Packages would reach more than frog.lock grants them:\n") +
        string.Join("\n", requests.Select(request => "  • " + request.Describe())) + "\n" +
        "frog never grants a capability silently: a version that suddenly wants more is how a taken-over package\n" +
        "starts. Only 'frog add' grants without asking, and it prints what it grants.",
        "If you trust " + (requests.Count == 1 ? "it" : "them") + ", run the same command again with " +
        string.Join(" ", FletCapabilities.Normalize(requests.SelectMany(request => request.Capabilities))
            .Select(capability => "--allow-capability " + capability)) + ".")
    {
        Requests = requests;
    }

    public IReadOnlyList<FrogCapabilityRequest> Requests { get; }
}

public sealed record FrogInstallReport(
    FletDependencyLock Lock,
    IReadOnlyList<FrogInstallChange> Changes,
    int Unchanged,
    int Downloaded,
    long DownloadedBytes,
    bool Resolved,
    bool LockWritten,
    IReadOnlyList<string> Warnings,
    TimeSpan Elapsed)
{
    /// <summary>Packages that hold capabilities they did not hold before this install.</summary>
    public IReadOnlyList<FrogCapabilityGrant> Granted { get; init; } = [];

    /// <summary>
    /// What a person should look at even when everything succeeded: a package now published by someone else, a
    /// version that adds <c>extern</c> functions.
    /// </summary>
    public IReadOnlyList<string> Notices { get; init; } = [];

    /// <summary>Newer versions the cooldown held back.</summary>
    public IReadOnlyList<FrogHeldBackVersion> HeldBack { get; init; } = [];

    /// <summary>Packages kept at an older version because the newest that fits declares a capability the project forbids.</summary>
    public IReadOnlyList<FrogForbiddenVersion> KeptBack { get; init; } = [];

    /// <summary>Every native library the install made loadable on this platform, and how.</summary>
    public IReadOnlyList<FrogNativeOutcome> Natives { get; init; } = [];

    /// <summary>Packages this install allowed to build a Rust crate with cargo (which runs its <c>build.rs</c>).</summary>
    public IReadOnlyList<string> CargoGranted { get; init; } = [];
}

/// <summary>
/// Brings <c>frog.lock</c> and <c>.frog/packages</c> in line with the manifest: resolve when the lock
/// no longer fits (preferring locked versions), fetch each archive through the content-addressed
/// cache, verify its SHA-256 against the lock, decide the capabilities each package holds, unpack it,
/// remove what is no longer needed, and write the lock last — so an interrupted install never leaves a lock
/// describing packages that are not there. Installing runs no package code: no install script, ever. This
/// assembly starts no process at all; native builds and Git checkouts happen only through the builder and fetcher a
/// host hands in (<see cref="FrogNativeOptions.Builder"/>, <see cref="FrogInstallRequest.Git"/>).
/// </summary>
public static class FrogInstaller
{
    private const string StateFileName = "state.json";

    public static async Task<FrogInstallReport> InstallAsync(FrogInstallRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Stopwatch clock = Stopwatch.StartNew();
        FrogProject project = request.Project;
        IReadOnlyList<FletProjectDependency> roots = project.Manifest.Dependencies;
        FletDependencyLock? current = project.ReadLock();
        List<string> warnings = [];
        // A lock that holds a package the manifest now forbids is resolved again (below): an older version may be allowed.
        FletProjectForbids forbids = project.Manifest.Forbids;
        // Each package comes from its own origin: the project's registry, a named one, Git or a folder.
        FrogSourceRouter router = new(request.Registry, project.Directory, project.Package.Registries,
            request.OpenRegistry ?? (address => FrogRegistries.Open(address, project.Directory)));
        // The folders are read at every install, not only when resolving: each must hold the package it is named for,
        // and the lock may take from a folder only what the manifests lead to (an edited lock is otherwise trusted by
        // --frozen, and a folder entry has no integrity to catch it).
        router.PreparePaths(roots);
        bool mustResolve = current is null || !current.MatchesManifest(project.Package) || !router.LockFoldersMatch(current) ||
                           request.Update is not null || request.Exact is { Count: > 0 } ||
                           current.Packages.Any(locked => forbids.Refuses(locked.Name, locked.GrantedCapabilities) is not null);
        FletDependencyLock resolved;
        FrogResolution? resolution = null;
        // Git-first packages are served next to the registry's, from their repositories; a folder package may name some too.
        IReadOnlyList<FletProjectDependency> gitRoots = [.. roots, .. router.PathGitDependencies];
        FrogGitSources? git = FrogGitSources.Wrap(request.Registry, request.Git, request.Cache, gitRoots, current) as FrogGitSources;
        router.Git = git;
        if (mustResolve)
        {
            Dictionary<string, string> preferred = new(StringComparer.Ordinal);
            if (current is not null && request.Update is not { Count: 0 })
            {
                // 'frog update paged_map' updates what the lock pins for that old name.
                HashSet<string> updating = (request.Update ?? []).Select(current.Canonical).ToHashSet(StringComparer.Ordinal);
                HashSet<string> named = (request.Exact?.Keys ?? []).Select(current.Canonical).ToHashSet(StringComparer.Ordinal);
                foreach (FletLockedLibrary locked in current.Packages)
                {
                    if (!updating.Contains(locked.Name) && !named.Contains(locked.Name))
                        preferred[locked.Name] = locked.Version;
                }
            }

            request.Progress?.Report(FrogPhase.Resolve, 0, "reading the registry");
            IReadOnlyList<FletProjectDependency> resolverRoots =
                git is null ? roots : (await git.PrepareAsync(gitRoots, cancellationToken).ConfigureAwait(false)).Take(roots.Count).ToArray();
            resolution = await FrogResolver.ResolveAsync(resolverRoots, router, new FrogResolveOptions
            {
                Preferred = preferred,
                Locked = current?.Packages.ToDictionary(package => package.Name, package => package.Version, StringComparer.Ordinal) ??
                         new Dictionary<string, string>(),
                Cooldown = request.Cooldown,
                Now = request.Now ?? DateTimeOffset.UtcNow,
                Exact = request.Exact ?? new Dictionary<string, string>(),
                Forbids = forbids,
                IndexRead = (read, known, name) =>
                    request.Progress?.Report(FrogPhase.Resolve, Math.Min(0.95, read / (double)Math.Max(known + 1, 2)), name)
            }, cancellationToken).ConfigureAwait(false);
            resolved = git is null ? resolution.ToLock() : git.Annotate(resolution.ToLock());
            request.Progress?.Report(FrogPhase.Resolve, 1, FrogFormat.Count(resolved.Packages.Count, "package", "packages"));
        }
        else
        {
            resolved = current!;
            request.Progress?.Report(FrogPhase.Resolve, 1, "lock up to date");
        }

        if (request.Frozen && (current is null || !SameVersions(resolved, current)))
        {
            throw new FrogPackageException(
                current is null
                    ? $"There is no {FletPackageLayout.LockFileName}, and --frozen requires one."
                    : $"{FletPackageLayout.LockFileName} is out of date with {FletProjectManifest.DefaultFileName}, and --frozen forbids changing it.",
                "Run 'frog install' without --frozen, then commit the new lock.");
        }

        Dictionary<string, string> state = ReadState(project);
        List<FletLockedLibrary> toInstall = resolved.Packages
            .Where(package => package.Path is null)
            .Where(package => !state.TryGetValue(package.Name, out string? integrity) || integrity != package.Integrity ||
                              !FletProjectManifest.ExistsIn(FletPackageLayout.PackageDirectory(project.Directory, package.Name)))
            .ToList();

        // Download (or take from the cache) everything first: nothing is unpacked until every
        // archive is present, verified, and every capability it brings is granted.
        Dictionary<string, byte[]> archives = new(StringComparer.Ordinal);
        int downloaded = 0;
        long downloadedBytes = 0;
        for (int index = 0; index < toInstall.Count; index++)
        {
            FletLockedLibrary package = toInstall[index];
            request.Progress?.Report(FrogPhase.Download, index / (double)toInstall.Count, $"{package.Name} {package.Version}");
            if (!request.Cache.TryRead(package.Integrity, out byte[] archive))
            {
                archive = await router.DownloadAsync(package, cancellationToken).ConfigureAwait(false);
                string actual = FrogArchive.Integrity(archive);
                if (actual != package.Integrity)
                {
                    throw new FrogPackageException(
                        $"The integrity of {package.Name} {package.Version} does not match: the registry served " +
                        $"{actual[..19]}…, the lock expects {package.Integrity[..19]}….",
                        "The package may have been tampered with. If you trust the registry, run: frog update " + package.Name);
                }
                request.Cache.Write(package.Integrity, archive);
                downloaded++;
                downloadedBytes += archive.LongLength;
            }
            archives[package.Name] = archive;
        }
        request.Progress?.Report(FrogPhase.Download, 1, FrogFormat.Bytes(downloadedBytes));

        List<string> grantNotices = [];
        (FletDependencyLock target, List<FrogCapabilityGrant> granted) =
            GrantCapabilities(request, project, current, resolved, resolution, archives, grantNotices);
        // Native libraries: recorded in the lock, refused or allowed, and this platform's files downloaded and
        // verified — all before anything is unpacked.
        FrogNativeInstaller natives = FrogNativeInstaller.Plan(request, current, target, archives);
        target = await CheckSignaturesAsync(request, router, current, natives.Lock, resolution, cancellationToken).ConfigureAwait(false);
        // The project's tools are locked apart (FrogProjectTools): kept as they are for the tools the manifest still
        // declares at the same range.
        if (current is { Tools.Count: > 0 })
        {
            target = target.WithTools(current.Tools
                .Where(pair => project.Package.Tools.Any(tool => tool.Name == pair.Key &&
                    pair.Value.Requires.TryGetValue(tool.Name, out string? range) && range == tool.Requirement))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        }
        // Accepted AI skills follow the bytes, not the package: a changed skill is asked about again.
        target = FrogAiProject.Carry(request, current, target, resolution, archives, warnings);
        byte[] targetBytes = target.ToBytes();
        bool lockChanges = current is null || !targetBytes.AsSpan().SequenceEqual(current.ToBytes());
        if (request.Frozen && lockChanges)
        {
            throw new FrogPackageException(
                $"The capabilities {FletPackageLayout.LockFileName} grants do not match what the packages declare, and " +
                "--frozen forbids changing it.",
                "Run 'frog install' without --frozen to review the grant, then commit the new lock.");
        }
        await natives.FetchAsync(cancellationToken).ConfigureAwait(false);

        // What a person should see before trusting the new versions: computed while the old ones are still unpacked.
        List<string> notices = [.. grantNotices, .. MaintainerChanges(current, target, resolution), .. NewExterns(request, project, current, toInstall, archives)];

        Directory.CreateDirectory(project.PackagesDirectory);
        // Forgotten before unpacking, so an install that fails from here on (a native build, a full disk) is
        // re-extracted next time instead of being taken for the version the state last recorded.
        if (toInstall.Count > 0)
        {
            foreach (FletLockedLibrary package in toInstall)
                state.Remove(package.Name);
            WriteState(project, state);
        }
        for (int index = 0; index < toInstall.Count; index++)
        {
            FletLockedLibrary package = toInstall[index];
            request.Progress?.Report(FrogPhase.Install, index / (double)Math.Max(1, toInstall.Count), package.Name);
            string folder = FletPackageLayout.PackageDirectory(project.Directory, package.Name);
            FrogArchive.ExtractTo(archives[package.Name], folder);
            VerifyExtracted(folder, package);
            state[package.Name] = package.Integrity;
        }

        await natives.MaterializeAsync(cancellationToken).ConfigureAwait(false);

        // Remove packages the new graph no longer contains.
        HashSet<string> wanted = target.Packages.Where(package => package.Path is null).Select(package => package.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string folder in Directory.EnumerateDirectories(project.PackagesDirectory))
        {
            string name = Path.GetFileName(folder);
            if (wanted.Contains(name) || name.StartsWith('.'))
                continue;
            Directory.Delete(folder, recursive: true);
            state.Remove(name);
        }
        foreach (string stale in state.Keys.Where(name => !wanted.Contains(name)).ToArray())
            state.Remove(stale);

        WriteState(project, state);
        if (lockChanges)
        {
            WriteAtomically(project.LockPath, targetBytes);
            FrogAiProject.RefreshAfterInstall(project, target, request.Registry.Location, warnings);
        }
        request.Progress?.Report(FrogPhase.Install, 1, "done");

        warnings.AddRange(natives.Warnings);
        notices.AddRange(natives.Notices);
        notices.AddRange(OldNames(target));

        List<FrogInstallChange> changes = Diff(current, target);
        return new FrogInstallReport(
            target,
            changes,
            target.Packages.Count - changes.Count(change => change.To is not null),
            downloaded,
            downloadedBytes,
            mustResolve,
            lockChanges,
            warnings,
            clock.Elapsed)
        {
            Granted = granted,
            Notices = notices,
            HeldBack = resolution?.HeldBack ?? [],
            KeptBack = resolution?.Forbidden ?? [],
            Natives = natives.Outcomes,
            CargoGranted = natives.CargoGranted
        };
    }

    /// <summary>
    /// Checks the registry signature of every package that is new or changed against the lock, and pins its signer in
    /// the lock (DESIGN-FROGPKG.md F6). An invalid signature is always refused. A signer that differs from the pinned
    /// one — another key, or no signature after a signed version — is refused unless
    /// <see cref="FrogInstallRequest.AllowSignerChange"/>. Packages the lock already holds at the same version and
    /// integrity keep their pinned signer without asking the registry again.
    /// </summary>
    private static async Task<FletDependencyLock> CheckSignaturesAsync(FrogInstallRequest request, FrogSourceRouter router,
        FletDependencyLock? current, FletDependencyLock target, FrogResolution? resolution, CancellationToken cancellationToken)
    {
        List<FletLockedLibrary> packages = [];
        List<string> changed = [];
        foreach (FletLockedLibrary package in target.Packages)
        {
            FletLockedLibrary? before = current?.Find(package.Name);
            if (package.Source is not null || package.Path is not null)
            {
                packages.Add(package);
                continue;
            }
            if (before is not null && before.Version == package.Version && before.Integrity == package.Integrity)
            {
                packages.Add(package with { Signer = before.Signer });
                continue;
            }
            FrogPackageIndex? index = resolution?.Index(package.Name) ??
                await router.GetIndexAsync(package, cancellationToken).ConfigureAwait(false);
            FrogSignature? signature = index?.Find(package.Version)?.Signature;
            if (signature is not null &&
                !FrogSignatures.Verify(signature, package.Name, package.Version, package.Integrity, out string? reason))
            {
                throw new FrogPackageException(
                    $"The registry signature of {package.Name} {package.Version} is invalid: {reason}.",
                    "Nothing was installed. The package or the registry may have been tampered with: report it to the registry.");
            }
            string? signer = signature?.KeyId;
            string? pinned = before?.Signer;
            if (pinned is not null && !string.Equals(signer, pinned, StringComparison.Ordinal))
            {
                changed.Add(signer is null
                    ? $"{package.Name} {before!.Version} → {package.Version} is no longer signed (the lock pins {pinned})"
                    : $"{package.Name} {before!.Version} → {package.Version} is signed by {signer}, the lock pins {pinned}");
            }
            packages.Add(package with { Signer = signer });
        }
        if (changed.Count > 0 && !request.AllowSignerChange)
        {
            throw new FrogPackageException(
                "A package's signing key changed:\n" + string.Join("\n", changed.Select(line => "  • " + line)) +
                "\n  A new key, or a signature that disappears, is how a taken-over account or registry shows.",
                "Check with the publisher (their page on the registry lists their keys), then run the same command again " +
                "with --allow-signer-change.");
        }
        return target.WithPackages(packages);
    }

    private static bool SameVersions(FletDependencyLock left, FletDependencyLock right) =>
        left.Requires.Count == right.Requires.Count &&
        left.Requires.All(pair => right.Requires.TryGetValue(pair.Key, out string? range) && range == pair.Value) &&
        left.Packages.Count == right.Packages.Count &&
        left.Packages.All(package => right.Find(package.Name) is { } other &&
                                     other.Version == package.Version && other.Integrity == package.Integrity &&
                                     other.Registry == package.Registry && other.Path == package.Path && other.Source == package.Source) &&
        left.Registries.Count == right.Registries.Count &&
        left.Registries.All(pair => right.Registries.TryGetValue(pair.Key, out string? address) && address == pair.Value);

    /// <summary>
    /// The lock with each package granted exactly what its archive's manifest declares — after checking that
    /// whatever was not granted before is allowed: the packages <see cref="FrogInstallRequest.Adding"/> brings in,
    /// <see cref="FrogInstallRequest.AllowedCapabilities"/>, or a yes from <see cref="FrogInstallRequest.ConfirmCapabilities"/>.
    /// A grant shrinks with a version that declares less, so a capability dropped and asked for again is asked about.
    /// </summary>
    private static (FletDependencyLock Lock, List<FrogCapabilityGrant> Granted) GrantCapabilities(
        FrogInstallRequest request,
        FrogProject project,
        FletDependencyLock? current,
        FletDependencyLock resolved,
        FrogResolution? resolution,
        Dictionary<string, byte[]> archives,
        List<string> notices)
    {
        List<FletLockedLibrary> packages = [];
        List<FrogCapabilityGrant> granted = [];
        List<FrogCapabilityRequest> asks = [];
        HashSet<string> broughtByAdd = Reachable(resolved, request.Adding);
        FletProjectForbids forbids = project.Manifest.Forbids;
        Dictionary<string, IReadOnlyList<string>> declaredBy = new(StringComparer.Ordinal);
        foreach (FletLockedLibrary resolvedPackage in resolved.Packages)
        {
            FletPackageMetadata metadata = DeclaredMetadata(project, resolvedPackage, archives);
            IReadOnlyList<string> optional = metadata.OptionalCapabilities;
            declaredBy[resolvedPackage.Name] = metadata.Capabilities;
            // A forbidden optional capability is left out of the grant; a forbidden required one refuses the package.
            CheckForbids(forbids, resolved, resolvedPackage, metadata.RequiredCapabilities, archives);
            FrogPublishedVersion? published = resolution?.Packages.FirstOrDefault(entry => entry.Name == resolvedPackage.Name)?.Published;
            if (published is not null && (!published.DeclaredCapabilities.SequenceEqual(metadata.Capabilities) ||
                                          !published.DeclaredOptionalCapabilities.SequenceEqual(optional)))
            {
                throw new FrogPackageException(
                    $"The registry index says {resolvedPackage.Name} {resolvedPackage.Version} declares " +
                    $"{Describe(published.DeclaredCapabilities, published.DeclaredOptionalCapabilities)}, but its archive " +
                    $"declares {Describe(metadata.Capabilities, optional)}.",
                    "The registry is inconsistent or has been tampered with; nothing was installed.");
            }
            if (published is not null && published.IsPack != metadata.IsPack)
            {
                throw new FrogPackageException(
                    $"The registry index says {resolvedPackage.Name} {resolvedPackage.Version} is a " +
                    $"{(published.IsPack ? "pack" : "library")}, but its archive is a {(metadata.IsPack ? "pack" : "library")}.",
                    "The registry is inconsistent or has been tampered with; nothing was installed.");
            }
            // The archive says what the package is: a pack brings its members and holds no grant, having no code.
            FletLockedLibrary package = resolvedPackage with { Kind = metadata.IsPack ? FletLockedLibrary.PackKind : null };
            if (metadata.IsPack)
            {
                packages.Add(package with { Capabilities = null });
                continue;
            }
            IReadOnlyList<string> leftOut = optional.Where(capability => forbids.Capability(capability) is not null).ToArray();
            foreach (string capability in leftOut)
            {
                notices.Add($"{package.Name} {package.Version} works without its optional '{capability}', which this project " +
                    $"forbids ({forbids.Capability(capability)!.Origin}): the code of it that needs '{capability}' will not compile.");
            }
            IReadOnlyList<string> declared = metadata.Capabilities.Except(leftOut, StringComparer.Ordinal).ToArray();

            FletLockedLibrary? before = current?.Find(package.Name);
            IReadOnlyList<string> added = FletCapabilities.Missing(declared, before?.GrantedCapabilities ?? []);
            packages.Add(package with { Capabilities = declared.Count == 0 ? null : declared });
            if (added.Count == 0)
                continue;
            granted.Add(new FrogCapabilityGrant(package.Name, package.Version, declared, added));
            bool preapproved = (before is null && broughtByAdd.Contains(package.Name)) ||
                               added.All(capability => request.AllowedCapabilities.Contains(capability));
            if (!preapproved)
                asks.Add(new FrogCapabilityRequest(package.Name, package.Version, before?.Version, added));
        }

        FletDependencyLock granting = resolved.WithPackages(packages);
        // Before anyone is asked anything: a pack whose member reaches more than the pack declares is refused outright.
        CheckPacks(granting, declaredBy);
        if (asks.Count > 0 && request.ConfirmCapabilities?.Invoke(asks) != true)
            throw new FrogCapabilityException(asks);
        return (granting, granted);
    }

    /// <summary>
    /// Refuses, before anything is unpacked, a package the project's <c>forbid</c> lines exclude: by name, by a capability
    /// its archive's manifest declares (the index may have said nothing, or lied), or by a forbidden module its sources
    /// name. No flag and no prompt gets past it; only the manifest does.
    /// </summary>
    private static void CheckForbids(FletProjectForbids forbids, FletDependencyLock graph, FletLockedLibrary package,
        IReadOnlyList<string> declared, Dictionary<string, byte[]> archives)
    {
        if (forbids.IsEmpty)
            return;
        FletForbid? forbid = forbids.Refuses(package.Name, declared);
        if (forbid is null && archives.TryGetValue(package.Name, out byte[]? archive) &&
            forbids.Entries.Any(entry => entry.Kind == FletForbidKind.Module))
        {
            forbid = FrogSourceScan.ModulesInArchive(archive).Select(forbids.Module).FirstOrDefault(found => found is not null);
        }
        if (forbid is not null)
            throw new FrogForbiddenException(package.Name, forbid, ChainTo(graph, package.Name));
    }

    /// <summary>How <paramref name="name"/> comes into <paramref name="graph"/>: "your project", "a 1.0.0", …, the package.</summary>
    internal static IReadOnlyList<string> ChainTo(FletDependencyLock graph, string name)
    {
        Dictionary<string, string?> parent = new(StringComparer.Ordinal);
        Queue<string> pending = new();
        foreach (string root in graph.Requires.Keys.Select(graph.Canonical).Order(StringComparer.Ordinal))
        {
            if (parent.TryAdd(root, null))
                pending.Enqueue(root);
        }
        while (pending.Count > 0)
        {
            string current = pending.Dequeue();
            if (current == name)
                break;
            foreach (string dependency in (graph.Find(current)?.Dependencies.Keys ?? []).Order(StringComparer.Ordinal))
            {
                if (parent.TryAdd(dependency, current))
                    pending.Enqueue(dependency);
            }
        }
        List<string> chain = [];
        for (string? step = parent.ContainsKey(name) ? name : null; step is not null; step = parent[step])
            chain.Add(graph.Find(step) is { } locked ? $"{step} {locked.Version}" : step);
        chain.Add("your project");
        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// One deprecation note per old name the lock still resolves through an alias: the package moved to an owner, the
    /// old name keeps working for now, and <c>frog migrate</c> rewrites the manifest and the imports.
    /// </summary>
    internal static IEnumerable<string> OldNames(FletDependencyLock target) =>
        target.Aliases.Select(pair =>
            $"'{pair.Key}' is an old name of '{pair.Value}' and is deprecated: it still installs, but run 'frog migrate' " +
            $"to write '{pair.Value}' in the manifest and the imports.");

    /// <summary>The packages of <paramref name="graph"/> reachable from <paramref name="roots"/>, roots included.</summary>
    private static HashSet<string> Reachable(FletDependencyLock graph, IReadOnlyCollection<string> roots)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new(roots);
        while (pending.Count > 0)
        {
            string name = pending.Pop();
            if (graph.Find(name) is not { } package || !seen.Add(package.Name))
                continue;
            foreach (string dependency in package.Dependencies.Keys)
                pending.Push(dependency);
        }
        return seen;
    }

    private static string Describe(IReadOnlyList<string> capabilities, IReadOnlyList<string>? optional = null) =>
        capabilities.Count == 0
            ? "no capability"
            : "'capabilities " + string.Join(" ", capabilities.Select(capability =>
                optional?.Contains(capability, StringComparer.Ordinal) == true ? capability + "?" : capability)) + "'";

    /// <summary>
    /// The packs of <paramref name="graph"/> against what they bring (Docs/DESIGN-PACKS.md §4): a pack's capabilities
    /// line bounds its members, so a member that declares more — a new version that wants more, or a pack that lied —
    /// is refused with the chain that brings it, until the pack publishes a version that declares it. Packs nest
    /// <see cref="FletPackManifest.MaxNesting"/> deep at most.
    /// </summary>
    internal static void CheckPacks(FletDependencyLock graph, IReadOnlyDictionary<string, IReadOnlyList<string>> declaredBy)
    {
        foreach (FletLockedLibrary pack in graph.Packages.Where(package => package.IsPack))
        {
            IReadOnlyList<string> bound = declaredBy.GetValueOrDefault(pack.Name) ?? [];
            // The bound covers everything the pack brings, its members' own dependencies included.
            foreach ((FletLockedLibrary brought, IReadOnlyList<FletLockedLibrary> path) in FrogPackRules.Closure(graph, pack))
            {
                IReadOnlyList<string> beyond = FletCapabilities.Missing(declaredBy.GetValueOrDefault(brought.Name) ?? [], bound);
                if (beyond.Count == 0)
                    continue;
                string chain = string.Join(" → ", [.. ChainTo(graph, pack.Name), .. path.Select(step => $"{step.Name} {step.Version}")]);
                throw new FrogPackageException(
                    $"{brought.Name} {brought.Version} wants {string.Join(", ", beyond.Select(capability => $"'{capability}' ({FletCapabilities.Describe(capability)})"))}, " +
                    $"which the pack {pack.Name} {pack.Version} that brings it does not declare: {chain}.",
                    $"A pack's capabilities line bounds what its packages may reach. Stay on the versions you have " +
                    $"('frog update' with nothing named keeps them where it can), or wait for a version of {pack.Name} that declares it.");
            }
            if (PackDepth(graph, pack.Name, 0) > FletPackManifest.MaxNesting)
            {
                throw new FrogPackageException(
                    $"{pack.Name} {pack.Version} brings packs more than {FletPackManifest.MaxNesting} deep.",
                    "A chain of packs that bring packs stops at four.");
            }
        }
    }

    /// <summary>How many packs deep the chain of packs that starts at <paramref name="name"/> goes (1 for a pack of libraries).</summary>
    private static int PackDepth(FletDependencyLock graph, string name, int depth)
    {
        if (graph.Find(name) is not { IsPack: true } pack || depth > FletPackManifest.MaxNesting)
            return 0;
        return 1 + pack.Dependencies.Keys.Select(member => PackDepth(graph, member, depth + 1)).DefaultIfEmpty(0).Max();
    }

    /// <summary>What a package's manifest declares: from its verified archive, or from its unpacked folder when it is not being replaced.</summary>
    private static FletPackageMetadata DeclaredMetadata(FrogProject project, FletLockedLibrary package,
        Dictionary<string, byte[]> archives)
    {
        string text;
        string path;
        if (archives.TryGetValue(package.Name, out byte[]? archive))
        {
            text = FrogArchive.ReadManifestText(archive);
            path = $"{package.Name}/{FletProjectManifest.DefaultFileName}";
        }
        else
        {
            path = FletProjectManifest.PathIn(FletPackageLayout.PackageRoot(project.Directory, package));
            text = File.ReadAllText(path);
        }
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text, path);
        if (!result.IsSuccess)
        {
            throw new FrogPackageException($"The manifest of {package.Name} {package.Version} is invalid: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        return result.Manifest!.Package;
    }

    /// <summary>Packages whose new version was published by someone other than the one who published the old.</summary>
    private static IEnumerable<string> MaintainerChanges(FletDependencyLock? current, FletDependencyLock target, FrogResolution? resolution)
    {
        if (current is null || resolution is null)
            yield break;
        foreach (FletLockedLibrary package in target.Packages)
        {
            FletLockedLibrary? before = current.Find(package.Name);
            if (before is null || before.Version == package.Version || resolution.Index(package.Name) is not { } index)
                continue;
            string? oldPublisher = index.Find(before.Version)?.Publisher;
            string? newPublisher = index.Find(package.Version)?.Publisher;
            if (newPublisher is not null && oldPublisher is not null && !string.Equals(oldPublisher, newPublisher, StringComparison.Ordinal))
            {
                yield return $"{package.Name} {package.Version} was published by '{newPublisher}', but {before.Version} by " +
                    $"'{oldPublisher}': the package changed hands. Check that this is expected.";
            }
        }
    }

    /// <summary>New <c>extern</c> functions a changed package binds, compared with the version it replaces.</summary>
    private static IEnumerable<string> NewExterns(FrogInstallRequest request, FrogProject project, FletDependencyLock? current,
        List<FletLockedLibrary> toInstall, Dictionary<string, byte[]> archives)
    {
        foreach (FletLockedLibrary package in toInstall)
        {
            FletLockedLibrary? before = current?.Find(package.Name);
            if (before is null || before.Integrity == package.Integrity)
                continue;
            IReadOnlyList<string>? old = null;
            string folder = FletPackageLayout.PackageDirectory(project.Directory, package.Name);
            if (InstalledVersion(folder) == before.Version)
                old = FrogSourceScan.ExternsInFolder(folder);
            else if (request.Cache.TryRead(before.Integrity, out byte[] oldArchive))
                old = FrogSourceScan.ExternsInArchive(oldArchive);
            // Without the old version at hand there is nothing to compare with; the ffi grant still guards.
            if (old is null)
                continue;
            string[] added = FrogSourceScan.ExternsInArchive(archives[package.Name]).Except(old, StringComparer.Ordinal).ToArray();
            if (added.Length > 0)
            {
                yield return $"{package.Name} {package.Version} adds native code that {before.Version} did not call: " +
                    $"extern {string.Join(", ", added)}. Native code can do anything your program can.";
            }
        }
    }

    private static string? InstalledVersion(string folder)
    {
        string manifest = FletProjectManifest.PathIn(folder);
        return File.Exists(manifest)
            ? FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifest), manifest).Manifest?.Package.Version?.ToString()
            : null;
    }

    private static void VerifyExtracted(string folder, FletLockedLibrary package)
    {
        string manifestPath = FletProjectManifest.PathIn(folder);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(
            File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : "", manifestPath);
        FletPackageMetadata? metadata = result.Manifest?.Package;
        if (metadata?.Name != package.Name || metadata.Version?.ToString() != package.Version)
        {
            Directory.Delete(folder, recursive: true);
            throw new FrogPackageException(
                $"The archive of {package.Name} {package.Version} declares {metadata?.Name ?? "?"} {metadata?.Version?.ToString() ?? "?"}.");
        }
    }

    private static List<FrogInstallChange> Diff(FletDependencyLock? before, FletDependencyLock after)
    {
        Dictionary<string, string> old = before?.Packages.ToDictionary(p => p.Name, p => p.Version, StringComparer.Ordinal) ??
            new Dictionary<string, string>(StringComparer.Ordinal);
        List<FrogInstallChange> changes = [];
        foreach (FletLockedLibrary package in after.Packages)
        {
            if (!old.TryGetValue(package.Name, out string? version))
                changes.Add(new FrogInstallChange(package.Name, null, package.Version));
            else if (version != package.Version)
                changes.Add(new FrogInstallChange(package.Name, version, package.Version));
            old.Remove(package.Name);
        }
        foreach ((string name, string version) in old.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            changes.Add(new FrogInstallChange(name, version, null));
        return changes.OrderBy(change => change.Name, StringComparer.Ordinal).ToList();
    }

    private static string StatePath(FrogProject project) =>
        Path.Combine(project.Directory, FletPackageLayout.StateDirectory, StateFileName);

    private static Dictionary<string, string> ReadState(FrogProject project)
    {
        string path = StatePath(project);
        if (!File.Exists(path))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            Dictionary<string, string>? state = JsonSerializer.Deserialize(File.ReadAllBytes(path),
                FrogJsonContext.Default.DictionaryStringString);
            return state is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(state, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // A damaged state only costs a re-extraction.
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static void WriteState(FrogProject project, Dictionary<string, string> state)
    {
        string path = StatePath(project);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SortedDictionary<string, string> sorted = new(state, StringComparer.Ordinal);
        WriteAtomically(path, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>(sorted),
            FrogJsonContext.Default.DictionaryStringString));
    }

    internal static void WriteAtomically(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>Packs and publishes the project as a library package.</summary>
public static class FrogPublisher
{
    /// <summary>The archive a publish would send, and what is in it.</summary>
    public sealed record FrogPackPreview(
        string Name,
        string Version,
        byte[] Archive,
        string Integrity,
        IReadOnlyList<string> Files,
        IReadOnlyList<string> Warnings)
    {
        /// <summary>The AI skills the archive carries, each with the review the registry will compute too.</summary>
        public IReadOnlyList<FrogAiReviewedSkill> AiSkills { get; init; } = [];
    }

    /// <summary>The folder dependencies of <paramref name="package"/> whose own manifest declares no version.</summary>
    private static IReadOnlySet<string> VersionlessFolders(FrogProject project, FletPackageMetadata package)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (FletProjectDependency dependency in package.Dependencies.Where(dependency => dependency.Path is not null))
        {
            string folder = Path.GetFullPath(Path.Combine(project.Directory, dependency.Path!));
            if (!FletProjectManifest.ExistsIn(folder))
                continue;
            string manifestPath = FletProjectManifest.PathIn(folder);
            FletProjectManifestResult read = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath);
            if (read.IsSuccess && read.Manifest!.Package.Version is null)
                names.Add(dependency.Name);
        }
        return names;
    }

    /// <summary>Validates the project as a library and packs it, without publishing.</summary>
    public static FrogPackPreview Pack(FrogProject project)
    {
        FletPackageMetadata package = project.Package;
        if (package.Name is null || package.Version is null)
        {
            throw new FrogPackageException(
                $"This project is not a library yet: its {FletProjectManifest.DefaultFileName} needs a name and a version.",
                "Write for example: project my_package { version = \"0.1.0\" }");
        }

        // A package's files sit under its short name, whatever its owner: frogengine.paged_map has paged_map.flet.
        string shortName = FletPackageNaming.ShortName(package.Name);
        // Under the sources folder when the manifest names one (sources = "src"): the archive keeps it, and the
        // compiler reads an installed package from there (FrogPackageSources).
        string sourcesPrefix = FrogPackageSources.Prefix(project.Manifest);
        string modulesFolder = Path.Combine(project.Directory, sourcesPrefix);
        bool rootModule = File.Exists(Path.Combine(modulesFolder, shortName + ".flet"));
        bool rootFolder = Directory.Exists(Path.Combine(modulesFolder, shortName));
        // A pack has no code, so no namespace of its own (Docs/DESIGN-PACKS.md §1).
        if (!package.IsPack && !rootModule && !rootFolder)
        {
            throw new FrogPackageException(
                $"A package named '{package.Name}' exposes its modules under its name: it needs {shortName}.flet " +
                (sourcesPrefix.Length == 0 ? $"or a {shortName}/ folder at the project root." : $"or a {shortName}/ folder in {sourcesPrefix}."),
                $"Users will write 'import {package.Name}.{{…}}': create {shortName}.flet with your exports.");
        }

        List<string> warnings = [];
        if (FletPackageNaming.IsLegacy(package.Name))
            warnings.Add($"'{package.Name}' has no owner: frogpkg only takes new packages named owner.name " +
                $"(for example 'yourname.{package.Name}'); a folder registry or 'frog registry serve' still takes it.");
        if (package.FrogletVersion is null)
            warnings.Add("No 'froglet' entry: add for example froglet = \"0.1\" to state the language version the package targets.");
        if (package.Description is null)
            warnings.Add("No 'description': it is what frog search shows.");
        foreach (FletNativeLibrary native in package.NativeLibraries)
        {
            if (!File.Exists(Path.Combine(project.Directory, native.Path)))
                warnings.Add($"The native library '{native.Path}' ({native.Platform}) is declared but missing.");
        }

        // The documentation package travels in the archive under docs/ (FrogDocPackage): api.json from the sources,
        // the pages from docs/*.md and the README. It is checked here exactly as the registry will check it.
        byte[] archive = FrogArchive.Pack(project.Directory, FrogDocPackage.Build(project.Directory));
        FrogDocPackage? docs = FrogDocPackage.FromArchive(archive);
        if (docs is not null && (docs.Name != package.Name || docs.Version != package.Version.ToString()))
            throw new FrogDocPackageException("FD009", $"docs/frogdoc.json describes {docs.Name} {docs.Version}, not {package.Name} {package.Version}.");

        // The AI section (Docs/PACKAGES.md, AI skills): the skill generated from the API docs, then every skill checked
        // as the registry will check it — a refused one stops the publish here, before anything is sent.
        if (FrogArchive.ListFiles(project.Directory).Any(file => file.StartsWith(FrogAiSkills.Folder + "generated/", StringComparison.Ordinal)))
        {
            throw new FrogPackageException($"{FrogAiSkills.Folder}generated/ is written by frog publish from the API docs, not by hand.",
                $"Move your skill to {FrogAiSkills.Folder}<name>.md.");
        }
        if (docs is not null && FrogAiSkillGenerator.Generate(package, docs) is { } generatedSkill)
        {
            Dictionary<string, byte[]> withSkill = new(FrogDocPackage.Build(project.Directory), StringComparer.Ordinal)
            {
                [FrogAiSkills.GeneratedPath] = generatedSkill,
            };
            archive = FrogArchive.Pack(project.Directory, withSkill);
        }
        IReadOnlyList<FrogAiReviewedSkill> aiSkills = FrogAiSkills.Review(archive, package);
        if (docs is { Pages.Count: 0 })
            warnings.Add("No documentation page: add a README.md or docs/*.md; the registry shows the API reference alone.");
        IReadOnlyList<string> files = FrogArchive.ListEntries(archive);
        // The registry applies the same rules to what it receives; checking here first means nothing is sent. A folder
        // dependency is refused there; one that declares no version (read as 0.0.0-path) is only named here, where the
        // package leaves its folder: resolution never complains about it.
        FrogPublishRules.Validate(package, files, VersionlessFolders(project, package));
        FrogPublishRules.ValidateCommands(package, archive, sourcesPrefix);
        if (!FrogPublishRules.HasLicenseFile(files))
            warnings.Add($"No LICENSE file: license = \"{package.License}\" is required, the full text is recommended.");
        return new FrogPackPreview(package.Name, package.Version.ToString(), archive, FrogArchive.Integrity(archive),
            files, warnings) { AiSkills = aiSkills };
    }

    public static Task<FrogPublishedVersion> PublishAsync(
        FrogPackPreview preview, IFrogRegistry registry, string? token, CancellationToken cancellationToken = default) =>
        registry.PublishAsync(preview.Archive, token, cancellationToken);

    /// <summary>Publishes a packed package signed with <paramref name="privateSeed"/> (an Ed25519 key of <c>frog key</c>).</summary>
    public static Task<FrogPublishedVersion> PublishSignedAsync(FrogPackPreview preview, IFrogRegistry registry, string? token,
        byte[] privateSeed, CancellationToken cancellationToken = default) =>
        registry.PublishAsync(preview.Archive, token,
            FrogSignatures.Sign(privateSeed, preview.Name, preview.Version, preview.Integrity), cancellationToken);

    /// <summary>
    /// Publishes a packed package, signed when <paramref name="privateSeed"/> is given, with the commit and tag it was
    /// made from when <paramref name="source"/> is (<see cref="FrogSources"/>).
    /// </summary>
    public static Task<FrogPublishedVersion> PublishAsync(FrogPackPreview preview, IFrogRegistry registry, string? token,
        byte[]? privateSeed, FrogPublishedSource? source, CancellationToken cancellationToken = default) =>
        registry.PublishAsync(preview.Archive, token,
            privateSeed is null ? null : FrogSignatures.Sign(privateSeed, preview.Name, preview.Version, preview.Integrity),
            source, cancellationToken);
}
