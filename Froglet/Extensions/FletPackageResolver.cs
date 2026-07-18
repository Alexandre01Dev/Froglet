using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>One resolved feature with its owning package and its equivalent installed manifest.</summary>
public sealed record FletResolvedFeature(
    FletPackage Package,
    FletPackageFeature Feature,
    FletFeatureManifest Manifest);

/// <summary>
/// The deterministic, validated set of installed packages available to one compilation.
/// Resolution is a pure function of the package contents: packages are ordered by id, features by
/// name, and the combined content hash makes the set cache-invalidation friendly.
/// </summary>
public sealed class FletPackageSet
{
    public static FletPackageSet Empty { get; } = new([], []);

    internal FletPackageSet(
        IReadOnlyList<FletPackage> packages,
        IReadOnlyList<FletResolvedFeature> features)
    {
        Packages = packages;
        Features = features;
        _featuresByName = features.ToDictionary(feature => feature.Feature.Name, StringComparer.Ordinal);
        ContentHash = string.Join("|", packages.Select(package => $"{package.Id}@{package.ContentHash}"));
    }

    private readonly IReadOnlyDictionary<string, FletResolvedFeature> _featuresByName;

    public IReadOnlyList<FletPackage> Packages { get; }

    public IReadOnlyList<FletResolvedFeature> Features { get; }

    /// <summary>A stable hash of every installed package's content, for deterministic caching.</summary>
    public string ContentHash { get; }

    public bool TryGetFeature(string name, out FletResolvedFeature? feature) =>
        _featuresByName.TryGetValue(name, out feature);
}

/// <summary>
/// Validates and combines installed packages into one deterministic <see cref="FletPackageSet"/>:
/// duplicate ids, Froglet-version compatibility, dependency presence and minimum versions,
/// dependency cycles, and duplicate feature names across packages all produce stable diagnostics.
/// No network, no implicit registry, and no assembly loading are involved.
/// </summary>
public static class FletPackageResolver
{
    public static FletPackageSet Resolve(
        IReadOnlyList<FletPackage> packages,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(diagnostics);

        SortedDictionary<string, FletPackage> byId = new(StringComparer.Ordinal);
        foreach (FletPackage package in packages.OrderBy(package => package.Id, StringComparer.Ordinal))
        {
            if (!byId.TryAdd(package.Id, package))
            {
                diagnostics.Report(
                    "FLET1705",
                    $"Package '{package.Id}' is installed more than once " +
                    $"(from '{byId[package.Id].SourcePath}' and '{package.SourcePath}').",
                    source,
                    span);
            }
        }

        foreach (FletPackage package in byId.Values)
        {
            if (package.MinimumFrogletVersion > FletLanguageVersion.Current)
            {
                diagnostics.Report(
                    "FLET1702",
                    $"Package '{package.Id}' requires Froglet {package.MinimumFrogletVersion} " +
                    $"but this compiler implements Froglet {FletLanguageVersion.Current}.",
                    source,
                    span);
            }

            foreach (FletPackageDependency dependency in package.Dependencies)
            {
                if (!byId.TryGetValue(dependency.Id, out FletPackage? resolved))
                {
                    diagnostics.Report(
                        "FLET1703",
                        $"Package '{package.Id}' depends on '{dependency.Id}', which is not installed.",
                        source,
                        span);
                    continue;
                }
                if (resolved.Version < dependency.MinimumVersion)
                {
                    diagnostics.Report(
                        "FLET1703",
                        $"Package '{package.Id}' requires '{dependency.Id}' {dependency.MinimumVersion} " +
                        $"or newer, but {resolved.Version} is installed.",
                        source,
                        span);
                }
            }
        }

        ReportDependencyCycles(byId, diagnostics, source, span);

        List<FletResolvedFeature> features = [];
        Dictionary<string, FletResolvedFeature> featuresByName = new(StringComparer.Ordinal);
        foreach (FletPackage package in byId.Values)
        {
            foreach (FletPackageFeature feature in package.Features
                         .OrderBy(feature => feature.Name, StringComparer.Ordinal))
            {
                FletResolvedFeature resolved = new(package, feature, feature.ToManifest(package.Version));
                if (!featuresByName.TryAdd(feature.Name, resolved))
                {
                    diagnostics.Report(
                        "FLET1705",
                        $"Feature '{feature.Name}' is declared by packages " +
                        $"'{featuresByName[feature.Name].Package.Id}' and '{package.Id}'.",
                        source,
                        span);
                    continue;
                }
                features.Add(resolved);
            }
        }

        return new FletPackageSet(byId.Values.ToArray(), features);
    }

    /// <summary>
    /// Loads package JSON files referenced by a project manifest. Paths are project-relative, must
    /// stay inside the project directory, and must point at a readable JSON file or a directory
    /// containing `froglet-package.json`. Arbitrary assembly paths are structurally impossible:
    /// only JSON documents are read and they carry no executable payload.
    /// </summary>
    public static IReadOnlyList<FletPackage> LoadProjectPackages(
        IReadOnlyList<string> packagePaths,
        string projectDirectory,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span)
    {
        List<FletPackage> packages = [];
        string fullProjectDirectory = Path.GetFullPath(projectDirectory);
        foreach (string packagePath in packagePaths)
        {
            if (Path.IsPathRooted(packagePath) ||
                packagePath.Split('/', '\\').Any(segment => segment is "." or ".."))
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package path '{packagePath}' must be a project-relative path without '.' or '..' segments.",
                    source,
                    span);
                continue;
            }

            string fullPath = Path.GetFullPath(Path.Combine(fullProjectDirectory, packagePath));
            if (!fullPath.StartsWith(fullProjectDirectory, StringComparison.Ordinal))
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package path '{packagePath}' escapes the project directory.",
                    source,
                    span);
                continue;
            }
            if (Directory.Exists(fullPath))
                fullPath = Path.Combine(fullPath, "froglet-package.json");
            if (!File.Exists(fullPath))
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package file '{packagePath}' was not found in the project.",
                    source,
                    span);
                continue;
            }

            string json;
            try
            {
                json = File.ReadAllText(fullPath);
            }
            catch (IOException exception)
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package file '{packagePath}' could not be read: {exception.Message}",
                    source,
                    span);
                continue;
            }

            FletPackageReadResult result = FletPackageJsonReader.Read(json, fullPath);
            if (!result.IsSuccess)
            {
                foreach (string error in result.Errors)
                {
                    diagnostics.Report(
                        "FLET1701",
                        $"Package file '{packagePath}' is invalid: {error}",
                        source,
                        span);
                }
                continue;
            }
            packages.Add(result.Package!);
        }
        return packages;
    }

    private static void ReportDependencyCycles(
        SortedDictionary<string, FletPackage> packages,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span)
    {
        Dictionary<string, int> states = new(StringComparer.Ordinal);
        foreach (string id in packages.Keys)
        {
            if (Visit(id) is { } cycle)
            {
                diagnostics.Report(
                    "FLET1704",
                    $"Package dependencies form a cycle: {cycle}.",
                    source,
                    span);
                return;
            }
        }

        string? Visit(string id)
        {
            if (!packages.TryGetValue(id, out FletPackage? package))
                return null;
            if (states.TryGetValue(id, out int state))
                return state == 1 ? id : null;
            states[id] = 1;
            foreach (FletPackageDependency dependency in package.Dependencies)
            {
                if (Visit(dependency.Id) is { } cycle)
                    return cycle.StartsWith(id, StringComparison.Ordinal) ? cycle : $"{id} -> {cycle}";
            }
            states[id] = 2;
            return null;
        }
    }
}
