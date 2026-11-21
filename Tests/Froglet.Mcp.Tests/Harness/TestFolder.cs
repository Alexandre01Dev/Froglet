using System.Text;

namespace Froglet.Mcp.Tests.Harness;

/// <summary>A temporary folder of Froglet files, deleted at the end of the test.</summary>
public sealed class TestFolder : IDisposable
{
    public TestFolder()
    {
        // Resolved: on macOS the temporary folder is reached through a symbolic link (/var → /private/var), and
        // a child process started there sees the resolved path as its current folder.
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "froglet-mcp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Path = Resolve(root);
    }

    public string Path { get; }

    /// <summary>Writes a file (folders created) and returns its full path.</summary>
    public string Write(string relativePath, string content)
    {
        string full = System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content, new UTF8Encoding(false));
        return full;
    }

    public string Read(string relativePath) =>
        File.ReadAllText(System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    public string Full(string relativePath) =>
        System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>The path with every symbolic link of its folders resolved.</summary>
    private static string Resolve(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        string? parent = System.IO.Path.GetDirectoryName(full);
        if (parent is null)
            return full;
        string resolvedParent = Resolve(parent);
        string candidate = System.IO.Path.Combine(resolvedParent, System.IO.Path.GetFileName(full));
        FileSystemInfo? target = Directory.Exists(candidate) ? new DirectoryInfo(candidate).ResolveLinkTarget(true) : null;
        return target?.FullName ?? candidate;
    }

    public void Dispose()
    {
        try
        {
            // Navigation caches rendered contracts read-only, which Windows refuses to delete as they are.
            foreach (string file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary folder is harmless.
        }
    }
}
