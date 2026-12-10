namespace Froglet.ProjectSystem;

/// <summary>
/// The folder packages a project reaches through its manifests: its own <c>name { path = "…" }</c> dependencies, then
/// theirs, transitively. A lock may record a package as a folder only when it is one of these, under the same name:
/// <c>frog.lock</c> is data a change can edit, and a folder entry carries no integrity, so an entry the manifests do
/// not lead to (a registry package switched to <c>"path": "&lt;any folder&gt;"</c>) must not be taken.
/// </summary>
public static class FletPathDependencies
{
    private const int MaxFolders = 1000;

    /// <summary>
    /// The version of a folder package whose manifest declares none. Resolution accepts it; only publishing a package
    /// that depends on such a folder warns.
    /// </summary>
    public const string ImplicitVersion = "0.0.0-path";

    /// <summary>
    /// Folder (relative to the project, '/' separators, as the lock records it) → package name, for every folder the
    /// manifests reach. A folder whose manifest is missing or unreadable ends the walk there (its own dependencies are
    /// unknown); the caller reports the folder itself.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Reachable(string projectDirectory, IEnumerable<FletProjectDependency> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        string project = Path.GetFullPath(projectDirectory);
        Dictionary<string, string> reached = new(StringComparer.Ordinal);
        Queue<(string Name, string Relative)> pending = new();
        foreach (FletProjectDependency root in roots.Where(root => root.Path is not null))
            pending.Enqueue((root.Name, Relative(project, project, root.Path!)));
        while (pending.Count > 0 && reached.Count < MaxFolders)
        {
            (string name, string relative) = pending.Dequeue();
            if (!reached.TryAdd(relative, name))
                continue;
            string directory = Path.GetFullPath(Path.Combine(project, relative));
            string manifestPath = FletProjectManifest.PathIn(directory);
            if (!File.Exists(manifestPath))
                continue;
            FletProjectManifestResult result;
            try
            {
                result = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (!result.IsSuccess)
                continue;
            foreach (FletProjectDependency dependency in result.Manifest!.Package.Dependencies.Where(dependency => dependency.Path is not null))
                pending.Enqueue((dependency.Name, Relative(project, directory, dependency.Path!)));
        }
        return reached;
    }

    /// <summary>
    /// The first folder entry of <paramref name="packageLock"/> that the manifests do not lead to under its name, or
    /// null when every one is reached.
    /// </summary>
    public static FletLockedLibrary? Unreached(FletDependencyLock packageLock, IReadOnlyDictionary<string, string> reachable)
    {
        ArgumentNullException.ThrowIfNull(packageLock);
        ArgumentNullException.ThrowIfNull(reachable);
        return packageLock.Packages.FirstOrDefault(package =>
            package.Path is not null &&
            !(reachable.TryGetValue(package.Path, out string? name) && string.Equals(name, package.Name, StringComparison.Ordinal)));
    }

    /// <summary>A folder relative to the project, '/' separators, from a path written relative to <paramref name="baseDirectory"/>.</summary>
    public static string Relative(string projectDirectory, string baseDirectory, string written)
    {
        string full = Path.GetFullPath(Path.Combine(baseDirectory, written.Replace('/', Path.DirectorySeparatorChar)));
        return Path.GetRelativePath(projectDirectory, full).Replace('\\', '/').TrimEnd('/');
    }
}
