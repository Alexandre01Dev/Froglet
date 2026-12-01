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

            // A build with --artifacts-path puts every project under <artifacts>/bin/<project>/<configuration>:
            // the server is then the test assembly's sibling.
            string artifacts = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "FrogletLanguageServer", configuration.ToLowerInvariant(),
                "FrogletLanguageServer.dll"));
            if (!File.Exists(path) && File.Exists(artifacts))
                path = artifacts;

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

        // Built outside the repository (--artifacts-path): the project recorded where it was.
        string? recorded = typeof(RepositoryLayout).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), inherit: false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "FrogletRepositoryRoot")?.Value;
        if (recorded is not null && File.Exists(Path.Combine(recorded, "FrogEngine.sln")))
            return recorded;

        throw new DirectoryNotFoundException(
            $"No FrogEngine.sln found above '{AppContext.BaseDirectory}'.");
    }
}
