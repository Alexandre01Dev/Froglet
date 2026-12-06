using Froglet.Extensions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// Hides from <c>frog search</c> the packages a project's <c>forbid</c> lines would refuse at <c>frog add</c>: a forbidden
/// name, or no published version without a forbidden capability. A package whose newest version is forbidden but an
/// older one is not stays listed, at the newest allowed version, which is the one <c>frog add</c> would start from.
/// The capabilities come from the search hit when the registry sends them, else from the package's index.
/// </summary>
public static class FrogSearchFilter
{
    /// <summary>A hit left out, and why, in words.</summary>
    public sealed record HiddenHit(string Name, string Reason);

    /// <summary>What to show, and what was hidden.</summary>
    public sealed record Result(IReadOnlyList<FrogSearchHit> Shown, IReadOnlyList<HiddenHit> Hidden);

    public static async Task<Result> ApplyAsync(IReadOnlyList<FrogSearchHit> hits, FletProjectForbids forbids,
        IFrogIndexSource registry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(forbids);
        ArgumentNullException.ThrowIfNull(registry);
        List<FrogSearchHit> shown = [];
        List<HiddenHit> hidden = [];
        foreach (FrogSearchHit hit in hits)
        {
            if (forbids.Package(hit.Name) is { } nameForbid)
            {
                hidden.Add(new HiddenHit(hit.Name, $"forbidden by {nameForbid.Origin}"));
                continue;
            }
            if (hit.Capabilities is { } declared && forbids.FirstCapability(declared) is null)
            {
                shown.Add(hit);
                continue;
            }
            if (forbids.Capabilities.Count == 0)
            {
                shown.Add(hit);
                continue;
            }

            // The hit does not say what it needs, or its newest version is forbidden: an older one may not be.
            FrogPackageIndex? index = await registry.GetIndexAsync(hit.Name, cancellationToken).ConfigureAwait(false);
            FrogPublishedVersion? newest = index?.Versions
                .Where(version => !version.Yanked && !version.Version.Contains('-') &&
                                  FletSemanticVersion.TryParse(version.Version, out _))
                .OrderByDescending(version => version.SemanticVersion)
                .FirstOrDefault(version => forbids.FirstCapability(version.DeclaredCapabilities) is null);
            if (newest is not null)
            {
                shown.Add(hit with { Version = newest.Version, Capabilities = newest.DeclaredCapabilities });
                continue;
            }
            FletForbid? forbid = forbids.FirstCapability(hit.Capabilities ??
                                                         index?.Find(hit.Version)?.DeclaredCapabilities ?? []);
            hidden.Add(new HiddenHit(hit.Name, forbid is null
                ? "no version without a forbidden capability"
                : $"needs '{forbid.Name}', forbidden by {forbid.Origin}"));
        }
        return new Result(shown, hidden);
    }
}
