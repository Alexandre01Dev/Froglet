using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>One requirement on a package and who made it.</summary>
/// <param name="Range">The version range, as written.</param>
/// <param name="RequiredBy">"votre projet", or the requiring package as <c>name version</c>.</param>
public sealed record FrogRequirement(string Range, string RequiredBy);

/// <summary>Why resolution failed for one package.</summary>
public enum FrogConflictKind
{
    /// <summary>The registry does not know the package.</summary>
    NotFound,

    /// <summary>No published version satisfies every requirement at once.</summary>
    NoMatchingVersion,

    /// <summary>Matching versions exist, but each needs a newer Froglet.</summary>
    LanguageTooOld
}

/// <summary>The most informative dead end the search met: a package and the requirements that clash.</summary>
public sealed record FrogConflict(
    FrogConflictKind Kind,
    string Package,
    IReadOnlyList<FrogRequirement> Requirements,
    IReadOnlyList<string> Available,
    string? RequiredFroglet = null)
{
    /// <summary>A French explanation, several lines, ready to print.</summary>
    public string Explain()
    {
        string requirements = string.Join("\n", Requirements.Select(requirement =>
            $"  • {Package} {requirement.Range}   ← demandé par {requirement.RequiredBy}"));
        return Kind switch
        {
            FrogConflictKind.NotFound =>
                $"Le paquet « {Package} » n'existe pas dans le registre.\n{requirements}",
            FrogConflictKind.LanguageTooOld =>
                $"Les versions de « {Package} » qui conviennent demandent Froglet {RequiredFroglet}, " +
                $"mais ce compilateur implémente Froglet {FletLanguageVersion.Current.ToString(2)}.\n{requirements}",
            _ => (Requirements.Count > 1
                    ? $"Aucune version de « {Package} » ne satisfait toutes ces contraintes à la fois :\n"
                    : $"Aucune version de « {Package} » ne satisfait cette contrainte :\n") +
                requirements + "\n" +
                (Available.Count == 0
                    ? "  Aucune version n'est publiée."
                    : $"  Versions publiées : {string.Join(", ", Available.Count > 12 ? Available.TakeLast(12).Prepend("…") : Available)}")
        };
    }
}

/// <summary>Resolution failed; <see cref="Conflict"/> says where and why.</summary>
public sealed class FrogResolutionException(string message, FrogConflict? conflict, string? hint = null)
    : FrogPackageException(message, hint)
{
    public FrogConflict? Conflict { get; } = conflict;
}

/// <summary>One package chosen by resolution.</summary>
public sealed record FrogResolvedPackage(
    string Name,
    FrogPublishedVersion Published,
    IReadOnlyDictionary<string, string> Dependencies)
{
    public string Version => Published.Version;
}

/// <summary>The outcome of a successful resolution: one version per package, ordered by name.</summary>
public sealed class FrogResolution
{
    internal FrogResolution(IReadOnlyList<FrogResolvedPackage> packages, IReadOnlyDictionary<string, string> roots)
    {
        Packages = packages;
        Roots = roots;
    }

    public IReadOnlyList<FrogResolvedPackage> Packages { get; }

    /// <summary>The root ranges, by name.</summary>
    public IReadOnlyDictionary<string, string> Roots { get; }

    /// <summary>The deterministic <c>frog.lock</c> for this resolution.</summary>
    public FletDependencyLock ToLock() => new(
        Roots,
        Packages.Select(package => new FletLockedLibrary(
            package.Name,
            package.Version,
            package.Published.Integrity,
            package.Published.Froglet,
            package.Dependencies)));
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
    public string RootLabel { get; init; } = "votre projet";

    /// <summary>Upper bound on explored candidates before giving up.</summary>
    public int MaxSteps { get; init; } = 100_000;

    /// <summary>Called after each index is read: (indexes read, packages known so far, package name).</summary>
    public Action<int, int, string>? IndexRead { get; init; }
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

        Dictionary<string, FrogPackageIndex?> indexes = new(StringComparer.Ordinal);
        Dictionary<string, List<(FletVersionRange Range, FrogRequirement Origin)>> requirements = new(StringComparer.Ordinal);
        foreach (FletProjectDependency root in roots.OrderBy(root => root.Name, StringComparer.Ordinal))
        {
            if (requirements.ContainsKey(root.Name))
                throw new FrogResolutionException($"La dépendance « {root.Name} » est déclarée deux fois.", null);
            requirements[root.Name] = [(root.Range, new FrogRequirement(root.Range.Text, options.RootLabel))];
        }

        int steps = 0;
        (int Depth, FrogConflict Conflict)? deepest = null;
        Dictionary<string, (FrogPublishedVersion Version, FletSemanticVersion Semantic)>? chosen =
            await Search(requirements, new Dictionary<string, (FrogPublishedVersion, FletSemanticVersion)>(StringComparer.Ordinal), 0)
                .ConfigureAwait(false);

        if (chosen is null)
        {
            FrogConflict? conflict = deepest?.Conflict;
            string message = conflict is null
                ? "Les dépendances n'ont pas pu être résolues."
                : conflict.Explain();
            string? hint = conflict?.Kind switch
            {
                FrogConflictKind.NotFound => "Vérifiez le nom, ou cherchez-le : frog search " + conflict.Package,
                FrogConflictKind.NoMatchingVersion => "Assouplissez une des contraintes dans froglet.fletproj, ou mettez à jour le paquet qui l'impose.",
                FrogConflictKind.LanguageTooOld => "Mettez à jour Froglet, ou demandez une version plus ancienne du paquet.",
                _ => null
            };
            throw new FrogResolutionException(message, conflict, hint);
        }

        List<FrogResolvedPackage> packages = [];
        foreach ((string name, (FrogPublishedVersion version, _)) in chosen.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            SortedDictionary<string, string> dependencies = new(StringComparer.Ordinal);
            foreach (string dependency in version.Dependencies.Keys)
                dependencies[dependency] = chosen[dependency].Version.Version;
            packages.Add(new FrogResolvedPackage(name, version, dependencies));
        }
        return new FrogResolution(packages,
            roots.ToDictionary(root => root.Name, root => root.Range.Text, StringComparer.Ordinal));

        async Task<Dictionary<string, (FrogPublishedVersion, FletSemanticVersion)>?> Search(
            Dictionary<string, List<(FletVersionRange Range, FrogRequirement Origin)>> needed,
            Dictionary<string, (FrogPublishedVersion Version, FletSemanticVersion Semantic)> picked,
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

            FrogPackageIndex? index = await Index(next).ConfigureAwait(false);
            List<(FletVersionRange Range, FrogRequirement Origin)> constraints = needed[next];
            if (index is null || index.Versions.Count == 0)
            {
                Record(depth, new FrogConflict(FrogConflictKind.NotFound, next, Origins(constraints), []));
                return null;
            }

            bool matched = false;
            string? requiredFroglet = null;
            foreach ((FrogPublishedVersion candidate, FletSemanticVersion semantic) in Candidates(index, next))
            {
                if (++steps > options.MaxSteps)
                {
                    throw new FrogResolutionException(
                        "La résolution explore trop de combinaisons : le graphe de dépendances est trop contraint.", null,
                        "Précisez les versions de quelques dépendances dans froglet.fletproj.");
                }
                if (!constraints.All(constraint => constraint.Range.IsSatisfiedBy(semantic)))
                    continue;
                matched = true;
                if (candidate.Froglet is not null &&
                    (!FletPackageMetadata.TryParseLanguageVersion(candidate.Froglet, out Version required) ||
                     Normalize(required) > Normalize(options.LanguageVersion)))
                {
                    requiredFroglet ??= candidate.Froglet;
                    continue;
                }

                Dictionary<string, List<(FletVersionRange, FrogRequirement)>> expanded = new(StringComparer.Ordinal);
                foreach ((string name, List<(FletVersionRange, FrogRequirement)> list) in needed)
                    expanded[name] = [.. list];
                string requirer = $"{next} {candidate.Version}";
                bool consistent = true;
                foreach ((string dependency, string rangeText) in candidate.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range))
                    {
                        consistent = false;
                        break;
                    }
                    if (!expanded.TryGetValue(dependency, out List<(FletVersionRange, FrogRequirement)>? list))
                        expanded[dependency] = list = [];
                    list.Add((range!, new FrogRequirement(range!.Text, requirer)));
                    if (picked.TryGetValue(dependency, out (FrogPublishedVersion Version, FletSemanticVersion Semantic) already) &&
                        !range.IsSatisfiedBy(already.Semantic))
                    {
                        FrogPackageIndex? other = await Index(dependency).ConfigureAwait(false);
                        Record(depth + 1, new FrogConflict(FrogConflictKind.NoMatchingVersion, dependency, Origins(list),
                            Available(other)));
                        consistent = false;
                        break;
                    }
                }
                if (!consistent)
                    continue;

                Dictionary<string, (FrogPublishedVersion, FletSemanticVersion)> branch = new(picked, StringComparer.Ordinal)
                {
                    [next] = (candidate, semantic)
                };
                Dictionary<string, (FrogPublishedVersion, FletSemanticVersion)>? result =
                    await Search(expanded, branch, depth + 1).ConfigureAwait(false);
                if (result is not null)
                    return result;
            }

            if (!matched)
                Record(depth, new FrogConflict(FrogConflictKind.NoMatchingVersion, next, Origins(constraints), Available(index)));
            else if (requiredFroglet is not null)
                Record(depth, new FrogConflict(FrogConflictKind.LanguageTooOld, next, Origins(constraints), Available(index),
                    requiredFroglet));
            return null;
        }

        IEnumerable<(FrogPublishedVersion, FletSemanticVersion)> Candidates(FrogPackageIndex index, string name)
        {
            options.Preferred.TryGetValue(name, out string? preferred);
            List<(FrogPublishedVersion Version, FletSemanticVersion Semantic)> ordered = [];
            foreach (FrogPublishedVersion version in index.Versions)
            {
                if (!FletSemanticVersion.TryParse(version.Version, out FletSemanticVersion semantic))
                    continue;
                bool isPreferred = string.Equals(version.Version, preferred, StringComparison.Ordinal);
                if (version.Yanked && !isPreferred)
                    continue;
                ordered.Add((version, semantic));
            }
            ordered.Sort((left, right) => right.Semantic.CompareTo(left.Semantic));
            int preferredIndex = ordered.FindIndex(entry => string.Equals(entry.Version.Version, preferred, StringComparison.Ordinal));
            if (preferredIndex > 0)
            {
                (FrogPublishedVersion, FletSemanticVersion) first = ordered[preferredIndex];
                ordered.RemoveAt(preferredIndex);
                ordered.Insert(0, first);
            }
            return ordered;
        }

        async Task<FrogPackageIndex?> Index(string name)
        {
            if (indexes.TryGetValue(name, out FrogPackageIndex? cached))
                return cached;
            FrogPackageIndex? index = await source.GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
            if (index is not null && !string.Equals(index.Name, name, StringComparison.Ordinal))
                throw new FrogPackageException($"Le registre a renvoyé l'index de « {index.Name} » pour « {name} ».");
            indexes[name] = index;
            options.IndexRead?.Invoke(indexes.Count, Math.Max(indexes.Count, CountKnown()), name);
            return index;
        }

        int CountKnown()
        {
            HashSet<string> known = new(indexes.Keys, StringComparer.Ordinal);
            foreach (FrogPackageIndex? index in indexes.Values)
            {
                if (index is null)
                    continue;
                foreach (FrogPublishedVersion version in index.Versions)
                    known.UnionWith(version.Dependencies.Keys);
            }
            return known.Count;
        }

        void Record(int depth, FrogConflict conflict)
        {
            if (deepest is null || depth > deepest.Value.Depth)
                deepest = (depth, conflict);
        }
    }

    private static IReadOnlyList<FrogRequirement> Origins(IEnumerable<(FletVersionRange Range, FrogRequirement Origin)> constraints) =>
        constraints.Select(constraint => constraint.Origin).ToArray();

    private static IReadOnlyList<string> Available(FrogPackageIndex? index) =>
        index is null
            ? []
            : index.Versions.Where(version => !version.Yanked)
                .Select(version => (version.Version, Semantic: FletSemanticVersion.TryParse(version.Version, out FletSemanticVersion v) ? v : null))
                .Where(entry => entry.Semantic is not null)
                .OrderBy(entry => entry.Semantic)
                .Select(entry => entry.Version)
                .ToArray();

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
