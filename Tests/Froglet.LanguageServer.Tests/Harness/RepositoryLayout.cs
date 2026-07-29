namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>Locates repository paths the tests need from the test assembly's own location.</summary>
public static class RepositoryLayout
{
    private static readonly Lazy<string> RootLazy = new(FindRoot);

    /// <summary>Absolute path of the repository (or worktree) root.</summary>
    public static string Root => RootLazy.Value;

    /// <summary>
    /// Absolute path of the built language server assembly, matching the configuration the
    /// tests themselves were built in.
    /// </summary>
    public static string ServerAssemblyPath
    {
        get
        {
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            string path = Path.Combine(
                Root, "Tools", "FrogletLanguageServer", "bin", configuration, "net10.0",
                "FrogletLanguageServer.dll");

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"The language server was not built at '{path}'. " +
                    "The test project references it so that `dotnet test` builds it first.",
                    path);
            }

            return path;
        }
    }

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FrogEngine.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"No FrogEngine.sln found above '{AppContext.BaseDirectory}'.");
    }
}
