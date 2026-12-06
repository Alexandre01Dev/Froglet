using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>One requirement on a package and who made it.</summary>
/// <param name="Range">The version range, as written.</param>
/// <param name="RequiredBy">"your project", or the requiring package as <c>name version</c>.</param>
/// <param name="From">Where the requirement wants the package from, for a conflict between sources.</param>
public sealed record FrogRequirement(string Range, string RequiredBy, string? From = null);

/// <summary>Why resolution failed for one package.</summary>
public enum FrogConflictKind
{
    /// <summary>The registry does not know the package.</summary>
    NotFound,

    /// <summary>No published version satisfies every requirement at once.</summary>
    NoMatchingVersion,

    /// <summary>Matching versions exist, but each needs a newer Froglet.</summary>
    LanguageTooOld,

    /// <summary>Matching versions exist, but each was published inside the cooldown.</summary>
    TooNew,

    /// <summary>The package, or every version that fits, is forbidden by a <c>forbid</c> line of the project.</summary>
    Forbidden,

    /// <summary>The package is asked for from two sources (registries, folders, repositories): frog takes a name from one only.</summary>
    SourceConflict
}

/// <summary>The most informative dead end the search met: a package and the requirements that clash.</summary>
public sealed record FrogConflict(
    FrogConflictKind Kind,
    string Package,
    IReadOnlyList<FrogRequirement> Requirements,
    IReadOnlyList<string> Available,
    string? RequiredFroglet = null,
    IReadOnlyList<FrogHeldBackVersion>? TooNew = null,
    IReadOnlyList<string>? Yanked = null,
    string? From = null)
{
    /// <summary>For <see cref="FrogConflictKind.Forbidden"/>: the manifest line that forbids it.</summary>
    public FletForbid? Forbid { get; init; }

    /// <summary>For <see cref="FrogConflictKind.Forbidden"/>: how the package comes in, from the project down.</summary>
    public IReadOnlyList<string> Chain { get; init; } = [];

    /// <summary>An explanation over several lines, ready to print.</summary>
    public string Explain()
    {
        string requirements = string.Join("\n", Requirements.Select(requirement =>
            $"  • {Package} {requirement.Range}   ← required by {requirement.RequiredBy}"));
        return Kind switch
        {
            FrogConflictKind.Forbidden => FrogForbidMessages.Refusal(Package, Forbid!, Chain),
            FrogConflictKind.NotFound =>
                $"Package '{Package}' does not exist in {From ?? "the registry"}.\n{requirements}",
            FrogConflictKind.SourceConflict =>
                $"'{Package}' is asked for from more than one source, and frog takes a name from one source only, so that " +
                "a package elsewhere with the same name never stands in for it:\n" +
                string.Join("\n", Requirements.Select(requirement =>
                    $"  • {Package} {requirement.Range} from {requirement.From ?? "the default registry"}   ← required by {requirement.RequiredBy}")),
            FrogConflictKind.LanguageTooOld =>
                $"The versions of '{Package}' that fit require Froglet {RequiredFroglet}, " +
                $"but this compiler implements Froglet {FletLanguageVersion.Current.ToString(2)}.\n{requirements}",
            FrogConflictKind.TooNew =>
                $"Every version of '{Package}' that fits was published less than {FrogFormat.Age(FrogCooldown.Default)} ago: " +
                string.Join(", ", (TooNew ?? []).Select(held => $"{held.Version} ({FrogFormat.Age(held.Age)} ago)")) + ".\n" +
                "frog waits before using a new version, so that one published from a hijacked account can be caught and " +
                $"yanked first.\n{requirements}",
            _ => (Requirements.Count > 1
                    ? $"No version of '{Package}' satisfies all of these at once:\n"
                    : $"No version of '{Package}' satisfies this requirement:\n") +
                requirements + "\n" +
                (Available.Count > 0
                    ? $"  Published versions: {List(Available)}"
                    : Yanked is { Count: > 0 }
                        ? "  Every published version is yanked."
                        : "  No version is published.") +
                (Yanked is { Count: > 0 }
                    ? $"\n  Yanked (a range never picks them; a frog.lock that holds one still installs it): {List(Yanked)}"
                    : "")
        };
    }

    private static string List(IReadOnlyList<string> versions) =>
        string.Join(", ", versions.Count > 12 ? versions.TakeLast(12).Prepend("…") : versions);
}

/// <summary>Resolution failed; <see cref="Conflict"/> says where and why.</summary>
public sealed class FrogResolutionException(string message, FrogConflict? conflict, string? hint = null)
    : FrogPackageException(message, hint)
{
    public FrogConflict? Conflict { get; } = conflict;
}

/// <summary>A version resolution did not take because it is younger than the cooldown.</summary>
/// <param name="Name">The package.</param>
/// <param name="Version">The young version.</param>
/// <param name="Age">How long ago it was published.</param>
/// <param name="Remaining">How long until the cooldown lets it through.</param>
public sealed record FrogHeldBackVersion(string Name, string Version, TimeSpan Age, TimeSpan Remaining);

/// <summary>
/// The new-version cooldown: a version younger than <see cref="Default"/> is not picked by a range, so that a
/// version published from a taken-over maintainer account has a day to be noticed and yanked before projects
/// pick it up. Naming the exact version, a version already locked, and <c>--allow-new</c> are exempt. It applies to
/// registries reached over HTTP; a folder registry holds files someone with access to this disk put there — on the
/// default one, your own <c>frog publish</c> — so it is not held back.
/// </summary>
public static class FrogCooldown
{
    public static TimeSpan Default { get; } = TimeSpan.FromHours(24);

    /// <summary>The cooldown for versions coming from <paramref name="registry"/>.</summary>
    public static TimeSpan For(IFrogRegistry registry) =>
        registry is FrogFolderRegistry ? TimeSpan.Zero : Default;

    /// <summary>Whether <paramref name="version"/> is still inside <paramref name="cooldown"/> at <paramref name="now"/>.</summary>
    public static bool IsTooNew(FrogPublishedVersion version, TimeSpan cooldown, DateTimeOffset now) =>
        cooldown > TimeSpan.Zero && version.PublishedAt is { } published && now - published < cooldown;

    /// <summary>
    /// The newest release a new dependency should start from (<c>frog add json</c>): the newest non-yanked release
    /// outside the cooldown, and the newer ones it holds back.
    /// </summary>
    public static (FrogPublishedVersion? Usable, IReadOnlyList<FrogHeldBackVersion> HeldBack) Latest(
        FrogPackageIndex index, TimeSpan cooldown, DateTimeOffset now)
    {
        List<FrogHeldBackVersion> held = [];
        foreach (FrogPublishedVersion version in index.Versions
                     .Where(version => !version.Yanked && !version.Version.Contains('-'))
                     .OrderByDescending(version => version.SemanticVersion))
        {
            if (!IsTooNew(version, cooldown, now))
                return (version, held);
            held.Add(Hold(index.Name, version, cooldown, now));
        }
        return (null, held);
    }

    internal static FrogHeldBackVersion Hold(string name, FrogPublishedVersion version, TimeSpan cooldown, DateTimeOffset now)
    {
        TimeSpan age = now - version.PublishedAt!.Value;
        return new FrogHeldBackVersion(name, version.Version, age, cooldown - age);
    }
}

/// <summary>One package chosen by resolution.</summary>
public sealed record FrogResolvedPackage(
    string Name,
    FrogPublishedVersion Published,
    IReadOnlyDictionary<string, string> Dependencies)
{
    public string Version => Published.Version;

    /// <summary>Where the package was read from.</summary>
    public FrogPackageOrigin Origin { get; init; } = FrogPackageOrigin.Default;
}

/// <summary>The outcome of a successful resolution: one version per package, ordered by name.</summary>
public sealed class FrogResolution
{
    private readonly IReadOnlyDictionary<string, FrogPackageIndex?> _indexes;

    internal FrogResolution(IReadOnlyList<FrogResolvedPackage> packages, IReadOnlyDictionary<string, string> roots,
        IReadOnlyList<FrogHeldBackVersion>? heldBack = null, IReadOnlyDictionary<string, FrogPackageIndex?>? indexes = null)
    {
        Packages = packages;
        Roots = roots;
        HeldBack = heldBack ?? [];
        _indexes = indexes ?? new Dictionary<string, FrogPackageIndex?>();
    }

    /// <summary>The registry index resolution read for <paramref name="name"/>, if it read one.</summary>
    public FrogPackageIndex? Index(string name) => _indexes.GetValueOrDefault(name);

    public IReadOnlyList<FrogResolvedPackage> Packages { get; }

    /// <summary>Newer versions that would have fitted but are younger than the cooldown, newest first per package.</summary>
    public IReadOnlyList<FrogHeldBackVersion> HeldBack { get; }

    /// <summary>The root ranges, by name as the manifest writes it (an old name stays an old name here).</summary>
    public IReadOnlyDictionary<string, string> Roots { get; }

    /// <summary>Packages kept at an older version because the newest that fits declares a forbidden capability.</summary>
    public IReadOnlyList<FrogForbiddenVersion> Forbidden { get; init; } = [];

    /// <summary>
    /// The old names met on the way and the <c>owner.name</c> package each now stands for (the registry's
    /// <see cref="FrogPackageIndex.MovedTo"/>): <see cref="Packages"/> only ever holds canonical names.
    /// </summary>
    public IReadOnlyDictionary<string, string> Aliases { get; init; } = new Dictionary<string, string>();

    /// <summary>The deterministic <c>frog.lock</c> for this resolution.</summary>
    public FletDependencyLock ToLock() => new(
        Roots,
        Packages.Select(package => new FletLockedLibrary(
            package.Name,
            package.Version,
            package.Origin.Kind == FrogOriginKind.Path ? "" : package.Published.Integrity,
            package.Published.Froglet,
            package.Dependencies)
        {
            Kind = package.Published.IsPack ? FletLockedLibrary.PackKind : null,
            Registry = package.Origin.Kind == FrogOriginKind.Registry ? package.Origin.Name : null,
            Path = package.Origin.Kind == FrogOriginKind.Path ? package.Origin.Location : null
        }),
        Packages.Where(package => package.Origin.Kind == FrogOriginKind.Registry)
            .GroupBy(package => package.Origin.Name!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Origin.Location!, StringComparer.Ordinal),
        Aliases);
}

/// <summary>Tunes one resolution.</summary>
public sealed class FrogResolveOptions
{
    /// <summary>
    /// Versions to try first, by package — usually the current lock, so an install changes nothing
    /// that does not have to change. Packages being updated are simply left out.
    /// </summary>
    public IReadOnlyDictionary<string, string> Preferred { get; init; } = new Dictionary<string, string>();

    /// <summary>The language version candidates are checked against.</summary>
    public Version LanguageVersion { get; init; } = FletLanguageVersion.Current;

    /// <summary>How the project appears in conflict explanations.</summary>
    public string RootLabel { get; init; } = "your project";

    /// <summary>Upper bound on explored candidates before giving up.</summary>
    public int MaxSteps { get; init; } = 100_000;

    /// <summary>Called after each index is read: (indexes read, packages known so far, package name).</summary>
    public Action<int, int, string>? IndexRead { get; init; }

    /// <summary>
    /// Versions published less than this long before <see cref="Now"/> are not candidates (see <see cref="FrogCooldown"/>),
    /// except a preferred (locked) version and a version named exactly — by <see cref="Exact"/> or by a root range
    /// that is an exact version. Zero, the default, turns the cooldown off.
    /// </summary>
    public TimeSpan Cooldown { get; init; } = TimeSpan.Zero;

    /// <summary>The clock the cooldown is measured against.</summary>
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// The versions the current lock pins, by package: exempt from the cooldown even while being updated (when they
    /// are no longer <see cref="Preferred"/>), so an update never fails, or moves back, because of a version the
    /// project already uses.
    /// </summary>
    public IReadOnlyDictionary<string, string> Locked { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Exact versions the user named for this run (<c>frog update json@1.4.0</c>): the only candidate for that
    /// package, exempt from the cooldown, and still required to fit every range.
    /// </summary>
    public IReadOnlyDictionary<string, string> Exact { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The project's <c>forbid</c> lines: a forbidden package is never a candidate, nor a version whose index entry
    /// declares a forbidden capability — so an update keeps an older version rather than take one that adds it, and a
    /// new dependency is refused before anything is downloaded. Nothing exempts a candidate from it.
    /// </summary>
    public FletProjectForbids Forbids { get; init; } = FletProjectForbids.None;
}

/// <summary>
/// Picks one version per package so that every range in the graph holds. A depth-first search with
/// backtracking: packages are decided in ordinal name order, candidates newest first (a preferred,
/// locked version before all others; yanked versions only when preferred), so the result depends on
/// nothing but the registry content and the inputs. Shared dependencies (diamonds) get a single
/// version satisfying every requirer. When nothing fits, the deepest dead end is reported with each
/// clashing requirement and who made it.
/// </summary>
public static class FrogResolver
{
    public static async Task<FrogResolution> ResolveAsync(
        IReadOnlyList<FletProjectDependency> roots,
        IFrogIndexSource source,
        FrogResolveOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(source);
        options ??= new FrogResolveOptions();
        IFrogRoutedIndexSource routed = source as IFrogRoutedIndexSource ?? new SingleSource(source);

        // Indexes by package and origin: the same name read from two origins is two different packages.
        Dictionary<(string Name, FrogPackageOrigin Origin), FrogPackageIndex?> indexes = new();
        // Old names met so far and the owner.name package each moved to; every key of the search is canonical.
        Dictionary<string, string> aliases = new(StringComparer.Ordinal);
        Dictionary<string, List<Constraint>> requirements = new(StringComparer.Ordinal);
        Dictionary<string, string> rootNames = new(StringComparer.Ordinal);
        Dictionary<string, FrogPackageOrigin> rootOrigins = new(StringComparer.Ordinal);
        foreach (FletProjectDependency root in roots.OrderBy(root => root.Name, StringComparer.Ordinal))
        {
            FrogPackageOrigin origin = routed.OriginOf(root);
            rootOrigins[root.Name] = origin;
            string name = await Canonical(root.Name, origin).ConfigureAwait(false);
            if (requirements.ContainsKey(name))
            {
                throw new FrogResolutionException(rootNames[name] == root.Name
                    ? $"Dependency '{root.Name}' is declared twice."
                    : $"Dependency '{name}' is declared twice: as '{rootNames[name]}' and as '{root.Name}', an old name of it.", null,
                    "Keep one line, with the new name: frog migrate rewrites old names.");
            }
            rootNames[name] = root.Name;
            requirements[name] = [new Constraint(root.Range, new FrogRequirement(root.Requirement, options.RootLabel, origin.Describe()), origin)];
        }

        // A root range written as an exact version names that version on purpose: the cooldown does not apply to it.
        Dictionary<string, string> exempt = new(StringComparer.Ordinal);
        foreach ((string name, string version) in options.Exact)
        {
            FrogPackageOrigin origin = rootOrigins.GetValueOrDefault(name) ?? FrogPackageOrigin.Default;
            exempt[await Canonical(name, origin).ConfigureAwait(false)] = version;
        }
        Dictionary<string, string> exactOnly = new(exempt, StringComparer.Ordinal);
        foreach (FletProjectDependency root in roots)
        {
            if (root.Range.ExactVersion is { } exact)
                exempt.TryAdd(aliases.GetValueOrDefault(root.Name, root.Name), exact);
        }

        int steps = 0;
        (int Depth, FrogConflict Conflict)? deepest = null;
        Dictionary<string, Pick>? chosen =
            await Search(requirements, new Dictionary<string, Pick>(StringComparer.Ordinal), 0).ConfigureAwait(false);

        if (chosen is null)
        {
            FrogConflict? conflict = deepest?.Conflict;
            string message = conflict is null
                ? "The dependencies could not be resolved."
                : conflict.Explain();
            string? hint = conflict?.Kind switch
            {
                FrogConflictKind.NotFound => "Check the name, or search for it: frog search " + conflict.Package,
                FrogConflictKind.NoMatchingVersion when PackRequirer(conflict) is { } pack =>
                    $"Update the pack (frog update {pack}), or remove the project's own {conflict.Package} line: a pack's ranges " +
                    "are not overridden.",
                FrogConflictKind.NoMatchingVersion => $"Relax one of the ranges in {FletProjectManifest.DefaultFileName}, or update the package that imposes it.",
                FrogConflictKind.LanguageTooOld => "Update Froglet, or ask for an older version of the package.",
                FrogConflictKind.TooNew =>
                    $"Wait, name the exact version to take it now (frog add {conflict.Package}@{conflict.TooNew![0].Version}), " +
                    "or pass --allow-new.",
                FrogConflictKind.Forbidden => FrogForbidMessages.Hint(conflict.Forbid!),
                FrogConflictKind.SourceConflict =>
                    $"Make every requirement on '{conflict.Package}' name the same source, in {FletProjectManifest.DefaultFileName} " +
                    "and in the packages that require it.",
                _ => null
            };
            if (conflict is { Kind: FrogConflictKind.Forbidden, Forbid: { } forbid })
                throw new FrogForbiddenException(conflict.Package, forbid, conflict.Chain);
            throw new FrogResolutionException(message, conflict, hint);
        }

        Dictionary<string, FrogPackageIndex?> chosenIndexes = chosen.ToDictionary(pair => pair.Key,
            pair => indexes.GetValueOrDefault((pair.Key, pair.Value.Source)), StringComparer.Ordinal);
        List<FrogResolvedPackage> packages = [];
        foreach ((string name, Pick pick) in chosen.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            SortedDictionary<string, string> dependencies = new(StringComparer.Ordinal);
            foreach (string dependency in pick.Version.Dependencies.Keys)
            {
                string canonical = aliases.GetValueOrDefault(dependency, dependency);
                dependencies[canonical] = chosen[canonical].Version.Version;
            }
            packages.Add(new FrogResolvedPackage(name, pick.Version, dependencies) { Origin = pick.Source });
        }
        // Only the aliases the final graph uses: a dead branch of the search may have met others.
        Dictionary<string, string> used = aliases.Where(pair => chosen.ContainsKey(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        return new FrogResolution(packages,
            roots.ToDictionary(root => root.Name, root => root.Requirement, StringComparer.Ordinal),
            HeldBack(chosen), chosenIndexes)
        {
            Forbidden = KeptBack(chosen),
            Aliases = used
        };

        // Newer versions every final requirement would accept but that declare a forbidden capability: an update kept
        // the older version rather than take them.
        List<FrogForbiddenVersion> KeptBack(Dictionary<string, Pick> picked)
        {
            List<FrogForbiddenVersion> kept = [];
            if (options.Forbids.IsEmpty)
                return kept;
            foreach ((string name, Pick pick) in picked.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (chosenIndexes.GetValueOrDefault(name) is not { } index)
                    continue;
                List<FletVersionRange> ranges =
                    [.. roots.Where(root => aliases.GetValueOrDefault(root.Name, root.Name) == name).Select(root => root.Range)];
                foreach (Pick requirer in picked.Values)
                {
                    foreach ((string dependency, string text) in requirer.Version.Dependencies)
                    {
                        if (aliases.GetValueOrDefault(dependency, dependency) == name && FletVersionRange.TryParse(text, out FletVersionRange? range))
                            ranges.Add(range!);
                    }
                }
                FrogPublishedVersion? newest = index.Versions
                    .Where(candidate => !candidate.Yanked && candidate.SemanticVersion.CompareTo(pick.Semantic) > 0 &&
                                        ranges.All(range => range.IsSatisfiedBy(candidate.SemanticVersion)) &&
                                        options.Forbids.FirstCapability(candidate.RequiredCapabilities) is not null)
                    .MaxBy(candidate => candidate.SemanticVersion);
                if (newest is not null)
                {
                    kept.Add(new FrogForbiddenVersion(name, pick.Version.Version, newest.Version,
                        options.Forbids.FirstCapability(newest.RequiredCapabilities)!));
                }
            }
            return kept;
        }

        // The name a package is resolved under: the owner.name an old name moved to (one step, never a chain), or the
        // name itself.
        async Task<string> Canonical(string name, FrogPackageOrigin origin)
        {
            if (aliases.TryGetValue(name, out string? known))
                return known;
            // A name the project forbids is refused by that name, its index never read (not even to see whether it moved).
            if (options.Forbids.Package(name) is not null)
                return name;
            FrogPackageIndex? index = await Index(name, origin).ConfigureAwait(false);
            if (index?.MovedTo is not { } target)
                return name;
            FrogPackageIndex? moved = await Index(target, origin).ConfigureAwait(false);
            if (moved?.MovedTo is not null)
            {
                throw new FrogPackageException(
                    $"'{name}' moved to '{target}', which says it moved again (to '{moved.MovedTo}'): a registry moves a name once.");
            }
            aliases[name] = target;
            return target;
        }

        // Young versions newer than the chosen one that every final requirement on the package would accept.
        List<FrogHeldBackVersion> HeldBack(Dictionary<string, Pick> picked)
        {
            List<FrogHeldBackVersion> held = [];
            if (options.Cooldown <= TimeSpan.Zero)
                return held;
            foreach ((string name, Pick pick) in picked.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (exempt.ContainsKey(name) || chosenIndexes.GetValueOrDefault(name) is not { } index)
                    continue;
                List<FletVersionRange> ranges = [];
                foreach (FletProjectDependency root in roots.Where(root => aliases.GetValueOrDefault(root.Name, root.Name) == name))
                    ranges.Add(root.Range);
                foreach (Pick requirer in picked.Values)
                {
                    foreach ((string dependency, string text) in requirer.Version.Dependencies)
                    {
                        if (aliases.GetValueOrDefault(dependency, dependency) == name && FletVersionRange.TryParse(text, out FletVersionRange? range))
                            ranges.Add(range!);
                    }
                }
                foreach (FrogPublishedVersion candidate in index.Versions
                             .Where(candidate => !candidate.Yanked && FrogCooldown.IsTooNew(candidate, options.Cooldown, options.Now))
                             .OrderByDescending(candidate => candidate.SemanticVersion))
                {
                    if (candidate.SemanticVersion.CompareTo(pick.Semantic) > 0 &&
                        ranges.All(range => range.IsSatisfiedBy(candidate.SemanticVersion)))
                        held.Add(FrogCooldown.Hold(name, candidate, options.Cooldown, options.Now));
                }
            }
            return held;
        }

        async Task<Dictionary<string, Pick>?> Search(Dictionary<string, List<Constraint>> needed, Dictionary<string, Pick> picked,
            int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? next = null;
            foreach (string name in needed.Keys)
            {
                if (!picked.ContainsKey(name) && (next is null || string.CompareOrdinal(name, next) < 0))
                    next = name;
            }
            if (next is null)
                return picked;

            List<Constraint> constraints = needed[next];
            // A forbidden package is refused by name, before its index is even read.
            if (options.Forbids.Package(next) is { } nameForbid)
            {
                Record(int.MaxValue, new FrogConflict(FrogConflictKind.Forbidden, next, Origins(constraints), [])
                {
                    Forbid = nameForbid,
                    Chain = Chain(next, needed)
                });
                return null;
            }

            // Every requirement on a name agrees on where it comes from, or nothing is read: a name is never looked
            // for in a second place.
            FrogPackageOrigin from = constraints[0].Source;
            if (constraints.Any(constraint => constraint.Source != from))
            {
                Record(depth, new FrogConflict(FrogConflictKind.SourceConflict, next, Origins(constraints), []));
                return null;
            }

            FrogPackageIndex? index = await Index(next, from).ConfigureAwait(false);
            if (index is null || index.Versions.Count == 0)
            {
                Record(depth, new FrogConflict(FrogConflictKind.NotFound, next, Origins(constraints), [],
                    From: from.Kind == FrogOriginKind.Default ? null : from.Describe()));
                return null;
            }

            bool matched = false;
            string? requiredFroglet = null;
            List<FrogHeldBackVersion> tooNew = [];
            FletForbid? forbidden = null;
            foreach ((FrogPublishedVersion candidate, FletSemanticVersion semantic, bool young) in Candidates(index, next))
            {
                if (++steps > options.MaxSteps)
                {
                    throw new FrogResolutionException(
                        "Resolution is exploring too many combinations: the dependency graph is over-constrained.", null,
                        $"Pin the versions of a few dependencies in {FletProjectManifest.DefaultFileName}.");
                }
                if (!constraints.All(constraint => constraint.Range.IsSatisfiedBy(semantic)))
                    continue;
                if (options.Forbids.FirstCapability(candidate.RequiredCapabilities) is { } capabilityForbid)
                {
                    forbidden ??= capabilityForbid;
                    continue;
                }
                if (young)
                {
                    tooNew.Add(FrogCooldown.Hold(next, candidate, options.Cooldown, options.Now));
                    continue;
                }
                matched = true;
                if (candidate.Froglet is not null &&
                    (!FletPackageMetadata.TryParseLanguageVersion(candidate.Froglet, out Version required) ||
                     Normalize(required) > Normalize(options.LanguageVersion)))
                {
                    requiredFroglet ??= candidate.Froglet;
                    continue;
                }

                Dictionary<string, List<Constraint>> expanded = new(StringComparer.Ordinal);
                foreach ((string name, List<Constraint> list) in needed)
                    expanded[name] = [.. list];
                string requirer = candidate.IsPack ? $"{next} {candidate.Version} (pack)" : $"{next} {candidate.Version}";
                bool consistent = true;
                foreach ((string declared, string rangeText) in candidate.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range))
                    {
                        consistent = false;
                        break;
                    }
                    FrogPackageOrigin origin = routed.DependencyOrigin(next, from, candidate, declared);
                    // A package published before owners names its dependencies by their old names.
                    string dependency = await Canonical(declared, origin).ConfigureAwait(false);
                    if (!expanded.TryGetValue(dependency, out List<Constraint>? list))
                        expanded[dependency] = list = [];
                    list.Add(new Constraint(range!, new FrogRequirement(range!.Text, requirer, origin.Describe()), origin));
                    if (list.Any(constraint => constraint.Source != origin))
                    {
                        Record(depth + 1, new FrogConflict(FrogConflictKind.SourceConflict, dependency, Origins(list), []));
                        consistent = false;
                        break;
                    }
                    if (picked.TryGetValue(dependency, out Pick? already) && !range.IsSatisfiedBy(already.Semantic))
                    {
                        FrogPackageIndex? other = await Index(dependency, already.Source).ConfigureAwait(false);
                        Record(depth + 1, new FrogConflict(FrogConflictKind.NoMatchingVersion, dependency, Origins(list),
                            Available(other), Yanked: Yanked(other)));
                        consistent = false;
                        break;
                    }
                }
                if (!consistent)
                    continue;

                Dictionary<string, Pick> branch = new(picked, StringComparer.Ordinal)
                {
                    [next] = new Pick(candidate, semantic, from)
                };
                Dictionary<string, Pick>? result = await Search(expanded, branch, depth + 1).ConfigureAwait(false);
                if (result is not null)
                    return result;
            }

            if (!matched && tooNew.Count == 0 && forbidden is not null)
            {
                // Every version that fits is forbidden: the clearest dead end there is, whatever its depth.
                Record(int.MaxValue, new FrogConflict(FrogConflictKind.Forbidden, next, Origins(constraints), Available(index))
                {
                    Forbid = forbidden,
                    Chain = Chain(next, needed)
                });
            }
            else if (!matched && tooNew.Count > 0)
                Record(depth, new FrogConflict(FrogConflictKind.TooNew, next, Origins(constraints), Available(index),
                    TooNew: tooNew));
            else if (!matched)
                Record(depth, new FrogConflict(FrogConflictKind.NoMatchingVersion, next, Origins(constraints), Available(index),
                    Yanked: Yanked(index)));
            else if (requiredFroglet is not null)
                Record(depth, new FrogConflict(FrogConflictKind.LanguageTooOld, next, Origins(constraints), Available(index),
                    requiredFroglet));
            return null;
        }

        // Newest first, the preferred (locked) version before all; a young version is listed but flagged, so the
        // search skips it while the explanation can still name it.
        IEnumerable<(FrogPublishedVersion, FletSemanticVersion, bool Young)> Candidates(FrogPackageIndex index, string name)
        {
            options.Preferred.TryGetValue(name, out string? preferred);
            exempt.TryGetValue(name, out string? named);
            exactOnly.TryGetValue(name, out string? only);
            options.Locked.TryGetValue(name, out string? locked);
            List<(FrogPublishedVersion Version, FletSemanticVersion Semantic, bool Young)> ordered = [];
            foreach (FrogPublishedVersion version in index.Versions)
            {
                if (!FletSemanticVersion.TryParse(version.Version, out FletSemanticVersion semantic))
                    continue;
                if (only is not null && !string.Equals(version.Version, only, StringComparison.Ordinal))
                    continue;
                bool isPreferred = string.Equals(version.Version, preferred, StringComparison.Ordinal);
                bool isNamed = string.Equals(version.Version, named, StringComparison.Ordinal);
                if (version.Yanked && !isPreferred && !isNamed)
                    continue;
                bool isLocked = string.Equals(version.Version, locked, StringComparison.Ordinal);
                bool young = !isPreferred && !isNamed && !isLocked && FrogCooldown.IsTooNew(version, options.Cooldown, options.Now);
                ordered.Add((version, semantic, young));
            }
            ordered.Sort((left, right) => right.Semantic.CompareTo(left.Semantic));
            int preferredIndex = ordered.FindIndex(entry => string.Equals(entry.Version.Version, preferred, StringComparison.Ordinal));
            if (preferredIndex > 0)
            {
                (FrogPublishedVersion, FletSemanticVersion, bool) first = ordered[preferredIndex];
                ordered.RemoveAt(preferredIndex);
                ordered.Insert(0, first);
            }
            return ordered;
        }

        async Task<FrogPackageIndex?> Index(string name, FrogPackageOrigin origin)
        {
            if (indexes.TryGetValue((name, origin), out FrogPackageIndex? cached))
                return cached;
            FrogPackageIndex? index = await routed.GetIndexAsync(name, origin, cancellationToken).ConfigureAwait(false);
            if (index is not null && !string.Equals(index.Name, name, StringComparison.Ordinal))
                throw new FrogPackageException($"{origin.Describe()} returned the index of '{index.Name}' for '{name}'.");
            indexes[(name, origin)] = index;
            options.IndexRead?.Invoke(indexes.Count, Math.Max(indexes.Count, CountKnown()), name);
            return index;
        }

        int CountKnown()
        {
            HashSet<string> known = new(indexes.Keys.Select(key => key.Name), StringComparer.Ordinal);
            foreach (FrogPackageIndex? index in indexes.Values)
            {
                if (index is null)
                    continue;
                foreach (FrogPublishedVersion version in index.Versions)
                    known.UnionWith(version.Dependencies.Keys);
            }
            return known.Count;
        }

        // How a package comes in, from the project down: "your project", "weather 1.2.0", "geo ^0.3" — following, from the
        // package up, the first requirement made on each package until the project's own.
        IReadOnlyList<string> Chain(string package, Dictionary<string, List<Constraint>> needed)
        {
            List<string> chain = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            string current = package;
            while (seen.Add(current) && needed.TryGetValue(current, out List<Constraint>? list) &&
                   list.Count > 0)
            {
                FrogRequirement origin = list[0].Origin;
                chain.Add($"{current} {origin.Range}");
                if (string.Equals(origin.RequiredBy, options.RootLabel, StringComparison.Ordinal))
                    break;
                int space = origin.RequiredBy.IndexOf(' ');
                current = space < 0 ? origin.RequiredBy : origin.RequiredBy[..space];
            }
            chain.Add(options.RootLabel);
            chain.Reverse();
            return chain;
        }

        void Record(int depth, FrogConflict conflict)
        {
            if (deepest is null || depth > deepest.Value.Depth)
                deepest = (depth, conflict);
        }
    }

    /// <summary>The pack among the requirers of <paramref name="conflict"/>, if one imposed a range (Docs/DESIGN-PACKS.md §3).</summary>
    private static string? PackRequirer(FrogConflict conflict) =>
        conflict.Requirements.Select(requirement => requirement.RequiredBy)
            .FirstOrDefault(origin => origin.EndsWith(" (pack)", StringComparison.Ordinal))?.Split(' ')[0];

    /// <summary>One requirement during the search: its range, who made it, and where it wants the package from.</summary>
    private sealed record Constraint(FletVersionRange Range, FrogRequirement Origin, FrogPackageOrigin Source);

    /// <summary>A version the search picked, and where it was read from.</summary>
    private sealed record Pick(FrogPublishedVersion Version, FletSemanticVersion Semantic, FrogPackageOrigin Source);

    /// <summary>
    /// A plain index source (one registry, or the Git overlay on it): every package comes from it. A project dependency
    /// on a named registry or a folder, or a version that takes a dependency from another registry, is refused rather
    /// than looked for here — that would be the fallback dependency confusion feeds on.
    /// </summary>
    private sealed class SingleSource(IFrogIndexSource inner) : IFrogRoutedIndexSource
    {
        public FrogPackageOrigin OriginOf(FletProjectDependency root) =>
            root.Registry is not null || root.Path is not null
                ? throw new FrogPackageException(
                    $"'{root.Name}' comes from {(root.Path is not null ? "the folder " + root.Path : "the registry '" + root.Registry + "'")}, " +
                    "and this resolution reads one registry only.")
                : FrogPackageOrigin.Default;

        public Task<FrogPackageIndex?> GetIndexAsync(string name, FrogPackageOrigin origin, CancellationToken cancellationToken = default) =>
            inner.GetIndexAsync(name, cancellationToken);

        public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
            inner.GetIndexAsync(name, cancellationToken);

        public FrogPackageOrigin DependencyOrigin(string package, FrogPackageOrigin from, FrogPublishedVersion version, string dependency) =>
            version.Registries?.ContainsKey(dependency) == true
                ? throw new FrogPackageException(
                    $"{package} {version.Version} takes '{dependency}' from {FletRegistryAddress.Redact(version.Registries[dependency])}, " +
                    "and this resolution reads one registry only.")
                : from;
    }

    private static FrogRequirement[] Origins(IEnumerable<Constraint> constraints) =>
        constraints.Select(constraint => constraint.Origin).ToArray();

    private static string[] Available(FrogPackageIndex? index) => Versions(index, yanked: false);

    /// <summary>The yanked versions, which a range never picks: said when they are why nothing fits.</summary>
    private static string[] Yanked(FrogPackageIndex? index) => Versions(index, yanked: true);

    private static string[] Versions(FrogPackageIndex? index, bool yanked) =>
        index is null
            ? []
            : index.Versions.Where(version => version.Yanked == yanked)
                .Select(version => (version.Version, Semantic: FletSemanticVersion.TryParse(version.Version, out FletSemanticVersion v) ? v : null))
                .Where(entry => entry.Semantic is not null)
                .OrderBy(entry => entry.Semantic)
                .Select(entry => entry.Version)
                .ToArray();

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
