using System.Security.Cryptography;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>Raw package document bytes and a stable, source-defined locator. Sources are supplied by the host.</summary>
public sealed record FletPackageCandidate(string Locator, byte[] Content);

/// <summary>Lists available versions for an id. Froglet does not fetch packages or access a network.</summary>
public interface IFletPackageSource
{
    IReadOnlyList<FletPackageCandidate> GetCandidates(string packageId);
}

/// <summary>A root package id and its SemVer constraint.</summary>
public sealed record FletPackageRequirement(string Id, string Constraint);

/// <summary>Opt-in deterministic dependency resolution for hosts; the ordinary AddPackage API remains unchanged.</summary>
public static class FletPackageSourceResolver
{
    internal static FletPackageReadResult ReadCandidate(FletPackageCandidate candidate)
    {
        try
        {
            byte[] bytes = candidate.Content;
            if (bytes.Length > FletPackageLimits.MaxFileBytes)
            {
                return FletPackageReadResult.Failure(FletPackageCodes.FileTooLarge,
                    $"the package document is larger than {FletPackageLimits.MaxFileBytes / 1024} KB");
            }
            int start = bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
            string json = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
            FletPackageReadResult result = FletPackageJsonReader.Read(json, candidate.Locator);
            return result.Package is null ? result : result with
            {
                Package = result.Package with { ContentHash = Convert.ToHexString(SHA256.HashData(bytes)) }
            };
        }
        catch (DecoderFallbackException exception)
        {
            return FletPackageReadResult.Failure("FLET1701", $"invalid UTF-8: {exception.Message}");
        }
    }

    /// <summary>Resolves all roots, backtracking in descending version order if dependencies conflict.</summary>
    public static FletPackageSet? Resolve(
        IReadOnlyList<FletPackageRequirement> roots, IReadOnlyList<IFletPackageSource> sources,
        DiagnosticBag diagnostics, SourceText source, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(sources);
        int initialErrors = diagnostics.Count;
        Dictionary<string, List<FletVersionConstraint>> requirements = new(StringComparer.Ordinal);
        foreach (FletPackageRequirement root in roots.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (requirements.ContainsKey(root.Id))
            {
                diagnostics.Report("FLET1705", $"Root package '{root.Id}' is declared more than once.", source, span);
                continue;
            }
            if (!FletVersionConstraint.TryParse(root.Constraint, out FletVersionConstraint constraint))
            {
                diagnostics.Report("FLET1703", $"Invalid constraint '{root.Constraint}' for '{root.Id}'.", source, span);
                continue;
            }
            requirements.Add(root.Id, [constraint]);
        }
        if (diagnostics.Count != initialErrors) return null;
        Dictionary<string, IReadOnlyList<FletPackage>> cache = new(StringComparer.Ordinal);
        string? failureId = null;
        bool incompatibleFroglet = false;
        Diagnostic[]? graphErrors = null;
        Dictionary<string, FletPackage>? selected = Search(requirements, new Dictionary<string, FletPackage>(StringComparer.Ordinal));
        if (diagnostics.Count != initialErrors) return null;
        if (selected is null)
        {
            if (graphErrors is not null)
            {
                diagnostics.AddRange(graphErrors);
                return null;
            }
            diagnostics.Report(incompatibleFroglet ? "FLET1702" : "FLET1703",
                incompatibleFroglet ? $"No compatible Froglet version is available for package '{failureId}'." :
                $"No package version satisfies the requirements for '{failureId}'.", source, span);
            return null;
        }
        FletPackageSet set = FletPackageResolver.Resolve(selected.Values.ToArray(), diagnostics, source, span);
        return diagnostics.Count == initialErrors ? set : null;

        Dictionary<string, FletPackage>? Search(
            Dictionary<string, List<FletVersionConstraint>> needed, Dictionary<string, FletPackage> chosen)
        {
            foreach ((string id, FletPackage package) in chosen)
            {
                FletSemanticVersion version = CandidateVersion(package);
                if (needed.TryGetValue(id, out List<FletVersionConstraint>? constraints) &&
                    constraints.Any(c => !c.Matches(version)))
                {
                    failureId = id;
                    incompatibleFroglet = false;
                    return null;
                }
            }
            string? next = needed.Keys.Where(id => !chosen.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).FirstOrDefault();
            if (next is null)
            {
                DiagnosticBag graphDiagnostics = new();
                FletPackageResolver.Resolve(chosen.Values.ToArray(), graphDiagnostics, source, span);
                if (graphDiagnostics.Count == 0) return chosen;
                graphErrors ??= graphDiagnostics.ToArray();
                return null;
            }
            if (!cache.TryGetValue(next, out IReadOnlyList<FletPackage>? candidates))
            {
                candidates = ReadCandidates(next, sources, diagnostics, source, span);
                cache.Add(next, candidates);
            }
            bool matched = false;
            bool compatible = false;
            foreach (FletPackage candidate in candidates)
            {
                FletSemanticVersion version = CandidateVersion(candidate);
                if (needed[next].Any(c => !c.Matches(version))) continue;
                matched = true;
                if (!FletLanguageVersion.Supports(candidate.MinimumFrogletVersion)) continue;
                compatible = true;
                Dictionary<string, List<FletVersionConstraint>> expanded = needed.ToDictionary(
                    pair => pair.Key, pair => new List<FletVersionConstraint>(pair.Value), StringComparer.Ordinal);
                bool valid = true;
                foreach (FletPackageDependency dependency in candidate.Dependencies)
                {
                    if (!FletVersionConstraint.TryParse(dependency.EffectiveConstraint, out FletVersionConstraint constraint))
                    {
                        valid = false;
                        break;
                    }
                    if (!expanded.TryGetValue(dependency.Id, out List<FletVersionConstraint>? list))
                        expanded.Add(dependency.Id, list = []);
                    list.Add(constraint);
                }
                if (!valid) continue;
                Dictionary<string, FletPackage> branch = new(chosen, StringComparer.Ordinal) { [next] = candidate };
                Dictionary<string, FletPackage>? result = Search(expanded, branch);
                if (result is not null) return result;
            }
            if (!matched || !compatible)
            {
                failureId = next;
                incompatibleFroglet = matched && !compatible;
            }
            return null;
        }
    }

    internal static IReadOnlyList<FletPackage> ReadCandidates(string id, IReadOnlyList<IFletPackageSource> sources,
        DiagnosticBag diagnostics, SourceText source, TextSpan span)
    {
        List<FletPackage> packages = [];
        List<FletPackageCandidate> all = [];
        foreach (IFletPackageSource packageSource in sources)
        {
            try
            {
                all.AddRange(packageSource.GetCandidates(id));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                diagnostics.Report(exception is FormatException ? "FLET1701" : "FLET1706",
                    $"Package source could not provide '{id}': {exception.Message}", source, span);
            }
        }
        foreach (FletPackageCandidate candidate in all.OrderBy(c => c.Locator, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(candidate.Locator) || candidate.Content is null)
            {
                diagnostics.Report("FLET1701", $"Source returned an invalid candidate for '{id}'.", source, span);
                continue;
            }
            FletPackageReadResult result = ReadCandidate(candidate);
            if (!result.IsSuccess || result.Package!.Id != id)
            {
                string code = !result.IsSuccess && result.Issues.Count > 0 ? result.Issues[0].Code : "FLET1701";
                diagnostics.Report(code, $"Invalid candidate '{candidate.Locator}' for '{id}': " +
                    (result.IsSuccess ? $"declares '{result.Package!.Id}'" : string.Join("; ", result.Errors)), source, span);
                continue;
            }
            if (!FletSemanticVersion.TryParse(result.Package!.SemanticVersion, out _) ||
                result.Package.Dependencies.Any(d => !FletVersionConstraint.TryParse(d.EffectiveConstraint, out _)))
            {
                diagnostics.Report("FLET1701", $"Candidate '{candidate.Locator}' uses a legacy non-SemVer version; " +
                    "install it explicitly or migrate it before source resolution.", source, span);
                continue;
            }
            packages.Add(result.Package);
        }
        foreach (IGrouping<string, FletPackage> group in packages.GroupBy(p => p.SourcePath, StringComparer.Ordinal))
        {
            if (group.Select(p => p.ContentHash).Distinct(StringComparer.Ordinal).Skip(1).Any())
                diagnostics.Report("FLET1705", $"Locator '{group.Key}' refers to different package contents.", source, span);
        }
        return packages.OrderByDescending(CandidateVersion)
            .ThenBy(p => p.SourcePath, StringComparer.Ordinal).ThenBy(p => p.ContentHash, StringComparer.Ordinal).ToArray();
    }

    // ReadCandidates keeps only the candidates whose version is SemVer, so every package the search sees parses.
    private static FletSemanticVersion CandidateVersion(FletPackage package) =>
        FletSemanticVersion.TryParse(package.SemanticVersion, out FletSemanticVersion version)
            ? version
            : throw new InvalidOperationException(
                $"Candidate '{package.Id}' reached the search with the non-SemVer version '{package.SemanticVersion}'.");
}
