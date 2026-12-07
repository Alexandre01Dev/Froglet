namespace Froglet.Packages.Projects;

/// <summary>
/// What an IDE an extension declares may be, and what a command line may hold. An extension can only describe where to
/// look; what it finds is started by <c>frog config open-ide</c>, so it must be a program the user installed: never a file
/// from the extension's own folder (or frog's), and never one found at a place the extension chose outside the usual
/// installation folders. The first launch of an extension's IDE is asked as well (frog, in a terminal).
/// </summary>
public static class FrogIdeSafety
{
    /// <summary>
    /// Whether <paramref name="executable"/>, found by an extension's detector, may be started: not inside frog's own
    /// folder (<c>~/.frog</c>, which holds the extensions), nor the temporary folder; found by name on the PATH
    /// (<paramref name="viaPath"/>) or inside a folder programs are installed in.
    /// </summary>
    public static bool IsSafeExtensionTarget(string executable, bool viaPath) =>
        IsSafeExtensionTarget(executable, viaPath, InstallRoots());

    /// <summary><see cref="IsSafeExtensionTarget(string, bool)"/> with the installation folders given (tests).</summary>
    public static bool IsSafeExtensionTarget(string executable, bool viaPath, IEnumerable<string> installRoots)
    {
        string full;
        try
        {
            full = Path.GetFullPath(executable);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        // A link is followed: /usr/bin/code may lead into /usr/share, but a link into the extension's folder is that folder.
        string real = full;
        try
        {
            real = new FileInfo(full).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        foreach (string where in new[] { full, real })
        {
            if (IsInside(where, FrogPaths.Home) || IsInside(where, FrogPaths.Extensions) || IsInside(where, Path.GetTempPath()))
                return false;
        }
        if (viaPath)
            return true;
        List<string> roots = installRoots.ToList();
        return roots.Any(root => IsInside(full, root)) && roots.Any(root => IsInside(real, root));
    }

    /// <summary>The folders programs are installed in: what an extension's <c>paths</c> and registry keys may lead to.</summary>
    public static IReadOnlyList<string> InstallRoots()
    {
        List<string> roots = [];
        void Add(string? folder)
        {
            if (!string.IsNullOrWhiteSpace(folder))
                roots.Add(folder);
        }
        if (OperatingSystem.IsWindows())
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            Add(Path.Combine(local, "Programs"));
            Add(Path.Combine(local, "JetBrains", "Toolbox"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            Add("/Applications");
            Add(Path.Combine(FrogPaths.UserHome, "Applications"));
            Add(Path.Combine(FrogPaths.UserHome, "Library", "Application Support", "JetBrains", "Toolbox"));
            Add("/usr");
            Add("/opt");
        }
        else
        {
            foreach (string root in new[] { "/usr", "/opt", "/bin", "/snap", "/var/lib/flatpak" })
                Add(root);
            Add(Path.Combine(FrogPaths.UserHome, ".local", "share", "JetBrains", "Toolbox"));
            Add(Path.Combine(FrogPaths.UserHome, ".local", "share", "flatpak"));
        }
        return roots;
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies under it.</summary>
    public static bool IsInside(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return false;
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(path);
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return candidate.StartsWith(root, comparison) || string.Equals(candidate + Path.DirectorySeparatorChar, root, comparison);
    }

    /// <summary>
    /// What cmd.exe would read as more than a plain argument: <c>&amp; | &lt; &gt; ^ % ! "</c> and (for a folder) parentheses.
    /// A <c>.cmd</c> or <c>.bat</c> IDE is started through <c>cmd /c</c>, which reads these even in a folder name without a space.
    /// </summary>
    public static bool HasCmdMetacharacter(string text, bool allowParentheses = false)
    {
        foreach (char character in text)
        {
            if (character is '&' or '|' or '<' or '>' or '^' or '%' or '!' or '"' || char.IsControl(character))
                return true;
            if (!allowParentheses && character is '(' or ')')
                return true;
        }
        return false;
    }
}
