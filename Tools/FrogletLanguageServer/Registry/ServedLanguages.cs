namespace Froglet.LanguageServer.Registry;

/// <summary>
/// The registry the running server answers with. Set once before the server starts (the shipped languages and the
/// configured folders), then again when the client names its workspace folders (their language packages).
/// </summary>
/// <remarks>
/// Static because the protocol handlers' registration options (document selectors, the token legend) are static
/// properties computed when the client registers them; a registry swap is a single reference write.
/// </remarks>
public static class ServedLanguages
{
    private static volatile LanguageRegistry s_registry = LanguageRegistry.Empty;

    /// <summary>The current registry.</summary>
    public static LanguageRegistry Registry
    {
        get => s_registry;
        set => s_registry = value ?? LanguageRegistry.Empty;
    }

    /// <summary>The environment variable naming more language folders (separated like PATH).</summary>
    public const string EnvironmentVariable = "FROGLET_LANGUAGES";

    /// <summary>A workspace root with more installed packages than this has none of their languages read.</summary>
    public const int MaximumPackages = 256;

    /// <summary>The registry with the language packages of the workspace roots, and the reasons any were refused.</summary>
    public static LanguageRegistry WithWorkspace(LanguageRegistry registry, IEnumerable<string> roots)
    {
        List<LanguageRegistryProblem> problems = [];
        string[] directories = roots.ToArray();
        registry = registry.With(WorkspaceFolders(directories, problems));
        Dictionary<string, LanguageManifest> projects = new(StringComparer.Ordinal);
        foreach (string directory in directories.Take(LanguageRegistry.MaximumManifestsPerLoad))
        {
            try
            {
                if (LanguageRegistry.ProjectAt(directory, ancestors: false) is not { } project)
                    continue;
                foreach (string suffix in project.Modularity.LanguageExtensions.Take(LanguageRegistry.MaximumManifestsPerFolder))
                {
                    if (LanguageRegistry.ProjectEntry(project, "file" + suffix) is { } entry && registry.Find(entry.Id) is null)
                        projects.TryAdd(entry.Id, entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                problems.Add(new(directory, ex.Message));
            }
        }
        return registry.With(projects.Values).WithProblems(problems);
    }

    /// <summary>The shipped languages, the folders given on the command line, then those of <c>FROGLET_LANGUAGES</c>.</summary>
    public static LanguageRegistry LoadInitial(IEnumerable<string> configuredFolders, string? environmentValue)
    {
        List<(string, LanguageSource)> folders = [(LanguageRegistry.BuiltinFolder, LanguageSource.Builtin)];
        folders.AddRange(configuredFolders.Select(folder => (Path.GetFullPath(folder), LanguageSource.Configured)));
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            folders.AddRange(environmentValue
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Path.IsPathFullyQualified)
                .Select(folder => (folder, LanguageSource.Configured)));
        }
        return LanguageRegistry.Load(folders);
    }

    /// <summary>
    /// The language folders of the workspace roots: <c>.froglet/languages</c>, and the <c>languages</c> folder of each
    /// package <c>frog add</c> installed (<c>.frog/packages/&lt;package&gt;/languages</c>).
    /// </summary>
    /// <remarks>
    /// More than <see cref="MaximumPackages"/> packages in a root is refused whole: none of their languages is read, and
    /// the reason goes to <paramref name="problems"/> (filled as the folders are enumerated).
    /// </remarks>
    public static IEnumerable<(string Folder, LanguageSource Source)> WorkspaceFolders(
        IEnumerable<string> roots, ICollection<LanguageRegistryProblem>? problems = null)
    {
        foreach (string root in roots)
        {
            yield return (Path.Combine(root, ".froglet", "languages"), LanguageSource.Workspace);

            string packages = Path.Combine(root, ".frog", "packages");
            string[] installed;
            try
            {
                installed = Directory.Exists(packages)
                    ? Directory.EnumerateDirectories(packages).Take(MaximumPackages + 1).ToArray()
                    : [];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems?.Add(new LanguageRegistryProblem(packages, $"could not list the packages: {exception.Message}"));
                installed = [];
            }

            if (installed.Length > MaximumPackages)
            {
                problems?.Add(new LanguageRegistryProblem(packages,
                    $"refused: more than {MaximumPackages} packages, none of their languages read"));
                installed = [];
            }
            Array.Sort(installed, StringComparer.Ordinal);

            foreach (string package in installed)
                yield return (Path.Combine(package, "languages"), LanguageSource.Workspace);
        }
    }
}
