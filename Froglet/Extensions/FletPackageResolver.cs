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

    private readonly Dictionary<string, FletResolvedFeature> _featuresByName;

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
            if (!FletLanguageVersion.Supports(package.MinimumFrogletVersion))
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
                bool isSemVer = FletSemanticVersion.TryParse(resolved.SemanticVersion, out FletSemanticVersion version);
                bool compatible = dependency.Constraint is null &&
                    (dependency.MinimumVersion.Revision >= 0 || !isSemVer)
                    ? resolved.Version >= dependency.MinimumVersion
                    : isSemVer &&
                      FletVersionConstraint.TryParse(dependency.EffectiveConstraint, out FletVersionConstraint constraint) &&
                      constraint.Matches(version);
                if (!compatible)
                {
                    diagnostics.Report(
                        "FLET1703",
                        $"Package '{package.Id}' requires '{dependency.Id}' {dependency.EffectiveConstraint}, " +
                        $"but {resolved.SemanticVersion} is installed.",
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

            FletPackageReadResult result;
            try
            {
                FletPackageCandidate candidate = ReadProjectCandidate(fullProjectDirectory, packagePath);
                // Preserve the original absolute SourcePath for existing host consumers.
                candidate = candidate with { Locator = Path.Combine(fullProjectDirectory, candidate.Locator) };
                result = FletPackageSourceResolver.ReadCandidate(candidate);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                diagnostics.Report(
                    "FLET1706",
                    $"Package file '{packagePath}' is unsafe or could not be read: {exception.Message}",
                    source,
                    span);
                continue;
            }
            if (!result.IsSuccess)
            {
                foreach (FletPackageReadIssue issue in result.Issues)
                {
                    diagnostics.Report(
                        issue.Code,
                        $"Package file '{packagePath}' is invalid: {issue.Message}",
                        source,
                        span);
                }
                continue;
            }
            packages.Add(result.Package!);
        }
        return packages;
    }

    /// <summary>
    /// The language packages of the library packages a project depends on directly: a dependency that ships a
    /// <c>froglet-package.json</c> at its root brings its syntax with it (still inactive until a file says
    /// <c>use</c>, and still held to what the project's <c>features</c> line grants).
    /// </summary>
    public static IReadOnlyList<FletPackage> LoadInstalledLanguagePackages(
        ProjectSystem.FletInstalledPackageSet installed,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span)
    {
        List<FletPackage> packages = [];
        foreach (ProjectSystem.FletInstalledPackage package in installed.Packages)
        {
            if (!installed.DirectDependencies.Contains(package.Name, StringComparer.Ordinal))
                continue;
            string root = Path.GetFullPath(package.RootDirectory);
            string path = Path.Combine(root, "froglet-package.json");
            if (!File.Exists(path))
                continue;
            FletPackageReadResult result;
            try
            {
                EnsureNoLinks(root, path);
                result = FletPackageSourceResolver.ReadCandidate(new FletPackageCandidate(path, ReadBounded(path)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                diagnostics.Report(
                    "FLET1706",
                    $"The language package of '{package.Name}' could not be read: {exception.Message}",
                    source,
                    span);
                continue;
            }
            if (!result.IsSuccess)
            {
                foreach (FletPackageReadIssue issue in result.Issues)
                {
                    diagnostics.Report(
                        issue.Code,
                        $"The language package of '{package.Name}' is invalid: {issue.Message}",
                        source,
                        span);
                }
                continue;
            }
            // Importing the library is what `with syntax` and a required syntax look for.
            packages.Add(result.Package! with { Libraries = [package.Name] });
        }
        return packages;
    }

    internal static FletPackageCandidate ReadProjectCandidate(string root, string packagePath)
    {
        if (string.IsNullOrWhiteSpace(packagePath) || Path.IsPathRooted(packagePath) ||
            packagePath.Split('/', '\\').Any(segment => segment is "." or ".."))
            throw new IOException("Package path must be project-relative without '.' or '..' segments.");
        string fullPath = Path.GetFullPath(Path.Combine(root, packagePath));
        EnsureNoLinks(root, fullPath);
        if (Directory.Exists(fullPath))
        {
            fullPath = Path.Combine(fullPath, "froglet-package.json");
            EnsureNoLinks(root, fullPath);
        }
        return new FletPackageCandidate(Path.GetRelativePath(root, fullPath).Replace('\\', '/'), ReadBounded(fullPath));
    }

    /// <summary>
    /// Reads a package file, but never more than one byte past <see cref="FletPackageLimits.MaxFileBytes"/>: a larger
    /// file is reported as too large (FLET1740) without being loaded into memory.
    /// </summary>
    private static byte[] ReadBounded(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.None);
        byte[] buffer = new byte[FletPackageLimits.MaxFileBytes + 1];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
                break;
            total += read;
        }
        return buffer.AsSpan(0, total).ToArray();
    }

    internal static void EnsureNoLinks(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("Package path escapes the project directory.");
        string current = root;
        foreach (string segment in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Symbolic links are not allowed in package paths: '{segment}'.");
        }
    }

    private static void ReportDependencyCycles(
        SortedDictionary<string, FletPackage> packages,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span)
    {
        // Depth-first: a package met again while still on the path closes a cycle; one finished is cycle-free.
        HashSet<string> onPath = new(StringComparer.Ordinal);
        HashSet<string> finished = new(StringComparer.Ordinal);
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
            if (finished.Contains(id))
                return null;
            if (!onPath.Add(id))
                return id;
            foreach (FletPackageDependency dependency in package.Dependencies)
            {
                if (Visit(dependency.Id) is { } cycle)
                    return cycle.StartsWith(id, StringComparison.Ordinal) ? cycle : $"{id} -> {cycle}";
            }
            onPath.Remove(id);
            finished.Add(id);
            return null;
        }
    }
}
