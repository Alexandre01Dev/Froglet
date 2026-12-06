using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// What a registry requires of a pack (Docs/DESIGN-PACKS.md §5), checked by <c>frog publish</c> before it sends
/// anything and again by every registry on what it receives, so the two never disagree:
/// <list type="bullet">
/// <item>no code: no <c>.flet</c> file and no native code in the archive (the manifest already refuses every setting
/// that would bring some, FLET1749);</item>
/// <item>every member published under the name written, not an old name that moved, with a version its range takes
/// that is not yanked;</item>
/// <item>the members resolvable together;</item>
/// <item>the pack's <c>capabilities</c> line covering everything it brings: its members and what they depend on.</item>
/// </list>
/// </summary>
public static class FrogPackRules
{
    /// <summary>Throws when the archive of a pack carries code (<paramref name="files"/> are its archive paths).</summary>
    public static void ValidateFiles(FletPackageMetadata pack, IReadOnlyList<string> files)
    {
        string name = pack.Name ?? "the pack";
        string? flet = files.FirstOrDefault(file => file.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) ||
                                                    file.EndsWith(".fleti", StringComparison.OrdinalIgnoreCase));
        // ForeignCodeExample says what it found in its own words, quotes included.
        string? code = flet is null ? FrogPublishRules.ForeignCodeExample(pack, files) : $"'{flet}'";
        if (code is not null)
        {
            throw new FrogPackageException(
                $"'{name}' is a pack, and a pack has no code, but its archive holds {code}.",
                "Put the code in a package of its own and add that package to the pack's packages { }.");
        }
    }

    /// <summary>
    /// Checks a pack's members against <paramref name="source"/> (the registry it is published to) and returns what they
    /// resolve to today. <paramref name="pack"/> is the version as the registry describes it: its dependencies are its
    /// members, its capabilities its declared bound.
    /// </summary>
    public static async Task<FrogResolution> CheckMembersAsync(string name, FrogPublishedVersion pack, IFrogIndexSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(source);
        List<FletProjectDependency> members = [];
        foreach ((string member, string rangeText) in pack.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range))
                throw new FrogPackageException($"The pack '{name}' asks '{member}' for '{rangeText}', which is not a version range.");
            FrogPackageIndex? index = await source.GetIndexAsync(member, cancellationToken).ConfigureAwait(false);
            if (index is null || index.Versions.Count == 0)
            {
                throw new FrogPackageException($"The pack '{name}' brings '{member}', which this registry does not have.",
                    $"Publish '{member}' first, or check its name: frog search {member}");
            }
            if (index.MovedTo is { } moved)
            {
                throw new FrogPackageException($"The pack '{name}' brings '{member}', an old name of '{moved}'.",
                    $"Write '{moved}' in the pack's packages {{ }}: an old name is an alias that will go away.");
            }
            if (!index.Versions.Any(version => !version.Yanked && range!.IsSatisfiedBy(version.SemanticVersion)))
            {
                throw new FrogPackageException(
                    $"The pack '{name}' asks '{member}' for {rangeText}, and no published version that is not yanked fits.",
                    "Widen the range to a version that is published.");
            }
            members.Add(new FletProjectDependency(member, range!, 0));
        }

        FrogResolution resolution;
        try
        {
            resolution = await FrogResolver.ResolveAsync(members, source, new FrogResolveOptions { RootLabel = $"the pack {name}" },
                cancellationToken).ConfigureAwait(false);
        }
        catch (FrogResolutionException exception)
        {
            throw new FrogPackageException($"The packages of the pack '{name}' cannot be installed together. {exception.Message}",
                exception.Hint);
        }

        IReadOnlyList<string> brought = Union(resolution);
        IReadOnlyList<string> missing = FletCapabilities.Missing(brought, pack.DeclaredCapabilities);
        if (missing.Count > 0)
        {
            string who = string.Join(", ", resolution.Packages
                .Where(package => FletCapabilities.Missing(package.Published.DeclaredCapabilities, pack.DeclaredCapabilities).Count > 0)
                .Select(package => $"{package.Name} {package.Version} [{string.Join(", ", package.Published.DeclaredCapabilities)}]"));
            throw new FrogPackageException(
                $"The pack '{name}' brings packages that use {string.Join(", ", missing.Select(capability => $"'{capability}'"))}, " +
                $"which its capabilities line does not declare: {who}.",
                $"Write 'capabilities {string.Join(", ", brought)}' in the pack: whoever adds it sees what it brings before installing.");
        }
        return resolution;
    }

    /// <summary>How much a new version of a pack changes for its users (Docs/DESIGN-PACKS.md §6).</summary>
    public enum Bump
    {
        Patch,
        Minor,
        Major
    }

    /// <summary>
    /// The bump <paramref name="next"/> needs after <paramref name="previous"/> (members as name → range): a member
    /// removed, or a range moved to another compatibility line (<c>^0.3</c> → <c>^0.4</c>, <c>^1</c> → <c>^2</c>), is
    /// major; a member added is minor; anything else is a patch. With the reason, for the warning.
    /// </summary>
    public static (Bump Bump, string? Reason) Needed(IReadOnlyDictionary<string, string> previous, IReadOnlyDictionary<string, string> next)
    {
        foreach (string removed in previous.Keys.Where(name => !next.ContainsKey(name)).Order(StringComparer.Ordinal))
            return (Bump.Major, $"{removed} is no longer in the pack, so code that imports it stops compiling");
        foreach ((string name, string range) in next.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (previous.TryGetValue(name, out string? before) && CompatibilityLine(before) != CompatibilityLine(range))
                return (Bump.Major, $"{name} moves from {before} to {range}, another line of versions whose API may differ");
        }
        foreach (string added in next.Keys.Where(name => !previous.ContainsKey(name)).Order(StringComparer.Ordinal))
            return (Bump.Minor, $"{added} joins the pack");
        return (Bump.Patch, null);
    }

    /// <summary>
    /// The warning <c>frog publish</c> prints when <paramref name="version"/> bumps less than the members' changes since
    /// <paramref name="previous"/> need (a warning, never a refusal: the author knows better), or null.
    /// </summary>
    public static string? BumpWarning(FrogPublishedVersion previous, FrogPublishedVersion version)
    {
        (Bump needed, string? reason) = Needed(previous.Dependencies, version.Dependencies);
        FletSemanticVersion before = previous.SemanticVersion, after = version.SemanticVersion;
        // Before 1.0, a minor step is the breaking one, and a patch step the compatible one.
        Bump made = after.Major != before.Major ? Bump.Major
            : after.Minor != before.Minor ? (before.Major == 0 ? Bump.Major : Bump.Minor)
            : before.Major == 0 && after.Patch != before.Patch ? Bump.Minor : Bump.Patch;
        if (made >= needed || reason is null)
            return null;
        string suggested = needed switch
        {
            Bump.Major when before.Major == 0 => $"{before.Major}.{before.Minor + 1}.0",
            Bump.Major => $"{before.Major + 1}.0.0",
            _ when before.Major == 0 => $"{before.Major}.{before.Minor}.{before.Patch + 1}",
            _ => $"{before.Major}.{before.Minor + 1}.0"
        };
        return $"{version.Version} after {previous.Version} reads as a {made.ToString().ToLowerInvariant()} change, but {reason}: " +
               $"{suggested} says so to the projects that use the pack.";
    }

    /// <summary>A member whose newest release falls outside the range its pack gives it, and the bump taking it needs.</summary>
    public sealed record Outdated(string Name, string Range, string Newest, Bump Bump);

    /// <summary>
    /// The members (name → range) whose newest release that is not yanked falls outside their range, for
    /// <c>frog update</c> in a pack's folder, in name order.
    /// </summary>
    public static async Task<IReadOnlyList<Outdated>> OutsideRangesAsync(IReadOnlyDictionary<string, string> members,
        IFrogIndexSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(source);
        List<Outdated> outdated = [];
        foreach ((string name, string rangeText) in members.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range))
                continue;
            FrogPackageIndex? index = await source.GetIndexAsync(name, cancellationToken).ConfigureAwait(false);
            FrogPublishedVersion? newest = index?.Versions.Where(version => !version.Yanked)
                .MaxBy(version => version.SemanticVersion);
            if (newest is null || range!.IsSatisfiedBy(newest.SemanticVersion))
                continue;
            string next = "^" + newest.Version;
            Bump bump = CompatibilityLine(rangeText) == CompatibilityLine(next) ? Bump.Patch : Bump.Major;
            outdated.Add(new Outdated(name, rangeText, newest.Version, bump));
        }
        return outdated;
    }

    /// <summary>The compatibility line a range starts on: the major version, or <c>0.minor</c> before 1.0.</summary>
    private static string CompatibilityLine(string range)
    {
        int start = 0;
        while (start < range.Length && !char.IsAsciiDigit(range[start]))
            start++;
        int end = start;
        while (end < range.Length && (char.IsAsciiDigit(range[end]) || range[end] == '.'))
            end++;
        string[] parts = range[start..end].Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return range;
        return parts[0] == "0" && parts.Length > 1 ? "0." + parts[1] : parts[0];
    }

    /// <summary>
    /// Everything <paramref name="pack"/> brings according to <paramref name="graph"/>: its members, their own
    /// dependencies, and so on, each once, nearest first, with the path from the pack to it (the pack excluded).
    /// </summary>
    public static IEnumerable<(FletLockedLibrary Package, IReadOnlyList<FletLockedLibrary> Path)> Closure(
        FletDependencyLock graph, FletLockedLibrary pack)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(pack);
        HashSet<string> seen = new(StringComparer.Ordinal) { pack.Name };
        Queue<(FletLockedLibrary Package, IReadOnlyList<FletLockedLibrary> Path)> queue = new();
        queue.Enqueue((pack, []));
        while (queue.TryDequeue(out (FletLockedLibrary Package, IReadOnlyList<FletLockedLibrary> Path) current))
        {
            foreach (string name in current.Package.Dependencies.Keys.Order(StringComparer.Ordinal))
            {
                if (!seen.Add(name) || graph.Find(name) is not { } next)
                    continue;
                (FletLockedLibrary, IReadOnlyList<FletLockedLibrary>) found = (next, [.. current.Path, next]);
                queue.Enqueue(found);
                yield return found;
            }
        }
    }

    /// <summary>The capabilities of everything a resolution holds, in documented order.</summary>
    public static IReadOnlyList<string> Union(FrogResolution resolution) =>
        FletCapabilities.Normalize(resolution.Packages.SelectMany(package => package.Published.DeclaredCapabilities));
}
