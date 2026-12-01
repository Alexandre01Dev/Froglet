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
    public static IEnumerable<(string Folder, LanguageSource Source)> WorkspaceFolders(IEnumerable<string> roots)
    {
        foreach (string root in roots)
        {
            yield return (Path.Combine(root, ".froglet", "languages"), LanguageSource.Workspace);

            string packages = Path.Combine(root, ".frog", "packages");
            string[] installed;
            try
            {
                installed = Directory.Exists(packages)
                    ? Directory.EnumerateDirectories(packages).Order(StringComparer.Ordinal).Take(256).ToArray()
                    : [];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                installed = [];
            }

            foreach (string package in installed)
                yield return (Path.Combine(package, "languages"), LanguageSource.Workspace);
        }
    }
}
