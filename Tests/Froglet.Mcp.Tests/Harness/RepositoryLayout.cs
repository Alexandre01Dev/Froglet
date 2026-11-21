namespace Froglet.Mcp.Tests.Harness;

/// <summary>Finds the built <c>frog</c> the end-to-end tests start.</summary>
public static class RepositoryLayout
{
    private static readonly Lazy<string> RootLazy = new(FindRoot);

    public static string Root => RootLazy.Value;

    /// <summary>The built frog assembly, in the configuration the tests were built in.</summary>
    public static string FrogAssemblyPath
    {
        get
        {
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            string path = Path.Combine(Root, "Tools", "FrogCli", "bin", configuration, "net10.0", "frog.dll");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"frog was not built at '{path}'. The test project references it so the build makes it first.", path);
            }
            return path;
        }
    }

    /// <summary>The apphost beside <see cref="FrogAssemblyPath"/>: what a user runs as <c>frog</c>.</summary>
    public static string FrogExecutablePath =>
        Path.Combine(Path.GetDirectoryName(FrogAssemblyPath)!, OperatingSystem.IsWindows() ? "frog.exe" : "frog");

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FrogEngine.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException($"No FrogEngine.sln found above '{AppContext.BaseDirectory}'.");
    }
}
