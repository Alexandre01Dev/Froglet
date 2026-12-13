using System.Text;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A project folder seen by the package manager: its manifest, lock and install state.</summary>
public sealed class FrogProject
{
    private FrogProject(string directory, string manifestPath, string manifestText, FletProjectManifest manifest)
    {
        Directory = directory;
        ManifestPath = manifestPath;
        ManifestText = manifestText;
        Manifest = manifest;
    }

    /// <summary>
    /// FLET1523 when the manifest is of the old kind — the line format or the old file name, read until their end of
    /// support (Docs/MANIFEST.md) — else null. frog prints it once per command.
    /// </summary>
    public Diagnostic? LegacyWarning => FletManifestMigration.LegacyWarning(ManifestText, ManifestPath);

    public string Directory { get; }

    /// <summary>The manifest's path: <see cref="FletProjectManifest.DefaultFileName"/>, or the legacy name while it is read.</summary>
    public string ManifestPath { get; }

    public string LockPath => FletPackageLayout.LockPath(Directory);

    public string PackagesDirectory => Path.Combine(Directory, ".frog", "packages");

    public string ManifestText { get; }

    public FletProjectManifest Manifest { get; }

    public FletPackageMetadata Package => Manifest.Package;

    /// <summary>The nearest folder at or above <paramref name="start"/> holding a manifest, under either name.</summary>
    public static string? FindRoot(string start)
    {
        string? directory = Path.GetFullPath(start);
        while (directory is not null)
        {
            if (FletProjectManifest.ExistsIn(directory))
                return directory;
            directory = Path.GetDirectoryName(directory);
        }
        return null;
    }

    /// <summary>Loads the project of <paramref name="directory"/> (or the nearest parent with a manifest).</summary>
    public static FrogProject Load(string directory)
    {
        string root = FindRoot(directory) ?? throw new FrogPackageException(
            $"No Froglet project here: no {FletProjectManifest.DefaultFileName} in '{Path.GetFullPath(directory)}' " +
            "or above.", "Create one with: frog init");
        return LoadExact(root);
    }

    /// <summary>Loads the manifest of exactly <paramref name="directory"/>.</summary>
    public static FrogProject LoadExact(string directory)
    {
        string root = Path.GetFullPath(directory);
        string path = FletProjectManifest.PathIn(root);
        string text;
        try
        {
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new FrogPackageException($"Cannot read {path}: {exception.Message}", exception);
        }

        // Tolerant: the CLI does not know the directive keywords a host such as the Studio claims.
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text, path);
        if (!result.IsSuccess)
        {
            string details = string.Join("\n", result.Diagnostics.Select(diagnostic =>
                $"  {Path.GetFileName(diagnostic.FilePath)}:{diagnostic.Position.Line} {diagnostic.Message}"));
            throw new FrogPackageException($"The {Path.GetFileName(path)} manifest is invalid:\n{details}");
        }
        return new FrogProject(root, path, text, result.Manifest!);
    }

    /// <summary>The current lock, or null when there is none. A malformed lock is an error.</summary>
    public FletDependencyLock? ReadLock()
    {
        if (!File.Exists(LockPath))
            return null;
        byte[] bytes = File.ReadAllBytes(LockPath);
        FletDependencyLock? packageLock = FletDependencyLock.Read(bytes, out string? error);
        return packageLock ?? throw new FrogPackageException(
            $"{FletPackageLayout.LockFileName} is unreadable: {error}.",
            FletDependencyLock.WrittenByNewerFrog(bytes)
                ? FletDependencyLock.UpdateFrogHint
                : $"Delete {FletPackageLayout.LockFileName}, then run: frog install");
    }

    /// <summary>Rewrites the manifest with <paramref name="text"/> and returns the reloaded project.</summary>
    public FrogProject WithManifestText(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text, ManifestPath);
        if (!result.IsSuccess)
        {
            throw new FrogPackageException("The change would make the manifest invalid: " +
                string.Join(" ; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        File.WriteAllText(ManifestPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new FrogProject(Directory, ManifestPath, text, result.Manifest!);
    }
}

/// <summary>Where the frog tooling keeps user-level state: <c>FROG_HOME</c>, or <c>~/.frog</c>.</summary>
public static class FrogPaths
{
    public static string Home
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("FROG_HOME");
            return !string.IsNullOrWhiteSpace(configured)
                ? Path.GetFullPath(configured)
                : Path.Combine(UserHome, ".frog");
        }
    }

    /// <summary>
    /// The user's home folder, even when it does not exist yet (a fresh account, a container): never
    /// empty, so <c>~/.frog</c> can never silently turn into a path relative to the current folder.
    /// </summary>
    public static string UserHome
    {
        get
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(home))
                home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetEnvironmentVariable("USERPROFILE") ?? "";
            return string.IsNullOrWhiteSpace(home) ? Path.GetTempPath() : Path.GetFullPath(home);
        }
    }

    /// <summary>Shortens a path under the home folder to <c>~/…</c> for display.</summary>
    public static string Display(string path)
    {
        string home = UserHome.TrimEnd(Path.DirectorySeparatorChar);
        return home.Length > 1 && (path == home || path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            ? "~" + path[home.Length..]
            : path;
    }

    /// <summary>The content-addressed archive cache shared by every project of the user.</summary>
    public static string Cache => Path.Combine(Home, "cache");

    /// <summary>The registry used when nothing else is configured: a local folder, usable offline.</summary>
    public static string DefaultRegistry => Path.Combine(Home, "registry");

    /// <summary>Installed project-window / CLI extensions (<c>~/.frog/extensions</c>).</summary>
    public static string Extensions => Path.Combine(Home, "extensions");
}

/// <summary>
/// The content-addressed archive cache: <c>&lt;cache&gt;/&lt;sha256&gt;.zip</c>. Every read is re-hashed,
/// so a corrupted entry is discarded rather than installed.
/// </summary>
public sealed class FrogCache(string directory)
{
    public string Directory { get; } = Path.GetFullPath(directory);

    private string PathOf(string integrity) =>
        Path.Combine(Directory, integrity["sha256:".Length..] + ".zip");

    public bool TryRead(string integrity, out byte[] archive)
    {
        archive = [];
        if (!FletDependencyLock.IsIntegrity(integrity))
            return false;
        string path = PathOf(integrity);
        if (!File.Exists(path))
            return false;
        byte[] bytes = File.ReadAllBytes(path);
        if (FrogArchive.Integrity(bytes) != integrity)
        {
            File.Delete(path);
            return false;
        }
        archive = bytes;
        return true;
    }

    public void Write(string integrity, byte[] archive)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string path = PathOf(integrity);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, archive);
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>
/// Line-level edits of <c>project.pad</c> that keep everything else — comments, order, blank
/// lines, line endings — exactly as the user wrote it.
/// </summary>
public static class FrogManifestEditor
{
    /// <summary>Adds <c>dependency name range</c>, or replaces the range of an existing line.</summary>
    public static string SetDependency(string text, string name, string range)
    {
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.SetDependency(text, name, range);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(text);
        int lastDependency = -1;
        for (int index = 0; index < lines.Count; index++)
        {
            if (!IsDependencyLine(lines[index], out string? existing))
                continue;
            lastDependency = index;
            if (existing != name)
                continue;
            string line = lines[index];
            int comment = line.IndexOf('#');
            string trailing = comment >= 0 ? "  " + line[comment..] : "";
            string indent = line[..(line.Length - line.TrimStart().Length)];
            lines[index] = $"{indent}dependency {name} {range}{trailing}";
            return Join(lines, newline, text);
        }

        string added = $"dependency {name} {range}";
        if (lastDependency >= 0)
        {
            lines.Insert(lastDependency + 1, added);
        }
        else
        {
            // The first dependency goes at the end, right under a closing comment such as the
            // "# Dependencies, added by 'frog add <package>':" header frog new and frog init write,
            // otherwise after one blank line.
            while (lines.Count > 0 && lines[^1].Trim().Length == 0)
                lines.RemoveAt(lines.Count - 1);
            if (lines.Count > 0 && !lines[^1].TrimStart().StartsWith('#'))
                lines.Add("");
            lines.Add(added);
        }
        return Join(lines, newline, text, forceFinalNewline: true);
    }

    /// <summary>
    /// Adds or replaces a dependency on a named registry (<paramref name="registry"/>) or a folder (<paramref name="path"/>):
    /// <c>name { version = "^1.2", registry = work }</c>, <c>name { path = "../mylib" }</c>, or the line forms
    /// <c>dependency name ^1.2 registry work</c> and <c>dependency name path ../mylib</c>.
    /// </summary>
    public static string SetDependency(string text, string name, string? range, string? registry, string? path)
    {
        if (registry is null && path is null)
            return SetDependency(text, name, range ?? throw new ArgumentNullException(nameof(range)));
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.SetDependencyBlock(text, name, path is null ? range : null, path is null ? registry : null, path);
        if (path is not null && path.Any(char.IsWhiteSpace))
        {
            throw new FrogPackageException(
                $"The folder '{path}' has spaces, which the line format of {FletProjectManifest.DefaultFileName} cannot hold.",
                "Write the manifest as a project block (see frog help manifest), then add it again.");
        }
        return SetDependency(text, name, path is not null ? "path " + path : range + " registry " + registry);
    }

    /// <summary>
    /// Turns a library's syntax on for the whole project: adds <paramref name="name"/> to <c>syntax = [...]</c>
    /// (FROGLET_SPEC.md §15.1, "Library syntax"), or a <c>syntax name</c> line in the line format.
    /// </summary>
    /// <example><c>FrogManifestEditor.EnableSyntax(text, "acme.units")</c> on <c>project game { }</c> writes <c>syntax = [acme.units]</c>.</example>
    public static string EnableSyntax(string text, string name)
    {
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.AddToList(text, FletSyntaxSettings.EnableKey, name);
        List<string> lines = SplitLines(text);
        if (lines.Any(line => line.Trim() == $"{FletSyntaxSettings.EnableKey} {name}"))
            return text;
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
            lines.RemoveAt(lines.Count - 1);
        lines.Add($"{FletSyntaxSettings.EnableKey} {name}");
        return Join(lines, newline, text, forceFinalNewline: true);
    }

    /// <summary>Removes the <c>dependency name …</c> line; <paramref name="removed"/> says whether one existed.</summary>
    public static string RemoveDependency(string text, string name, out bool removed)
    {
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.RemoveDependency(text, name, out removed);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(text);
        int before = lines.Count;
        lines.RemoveAll(line => IsDependencyLine(line, out string? existing) && existing == name);
        removed = lines.Count != before;
        return removed ? Join(lines, newline, text) : text;
    }

    /// <summary>
    /// Renames a dependency in place (<c>dependency paged_map ^0.1</c> → <c>dependency frogengine.paged_map ^0.1</c>),
    /// keeping its range, position, indentation and comment.
    /// </summary>
    public static string RenameDependency(string text, string from, string to, out bool renamed)
    {
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.RenameDependency(text, from, to, out renamed);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(text);
        renamed = false;
        for (int index = 0; index < lines.Count; index++)
        {
            if (!IsDependencyLine(lines[index], out string? existing) || existing != from)
                continue;
            lines[index] = ReplaceSecondWord(lines[index], to);
            renamed = true;
        }
        return renamed ? Join(lines, newline, text) : text;
    }

    /// <summary>Changes the <c>name</c> line's value (<c>name paged_map</c> → <c>name frogengine.paged_map</c>).</summary>
    public static string SetName(string text, string name, out bool changed)
    {
        if (FletManifestSyntax.IsBlock(text))
            return FrogManifestBlockEditor.SetName(text, name, out changed);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = SplitLines(text);
        changed = false;
        for (int index = 0; index < lines.Count; index++)
        {
            string content = lines[index];
            int comment = content.IndexOf('#');
            string[] parts = (comment >= 0 ? content[..comment] : content).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[0] != "name" || parts[1] == name)
                continue;
            lines[index] = ReplaceSecondWord(lines[index], name);
            changed = true;
            break;
        }
        return changed ? Join(lines, newline, text) : text;
    }

    /// <summary>The line with its second word replaced, everything around it kept.</summary>
    private static string ReplaceSecondWord(string line, string word)
    {
        int index = 0;
        while (index < line.Length && char.IsWhiteSpace(line[index]))
            index++;
        while (index < line.Length && !char.IsWhiteSpace(line[index]))
            index++;
        while (index < line.Length && char.IsWhiteSpace(line[index]))
            index++;
        int end = index;
        while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] != '#' && line[end] != ';')
            end++;
        return line[..index] + word + line[end..];
    }

    private static bool IsDependencyLine(string line, out string? name)
    {
        name = null;
        string content = line;
        int comment = content.IndexOf('#');
        if (comment >= 0)
            content = content[..comment];
        string[] parts = content.Trim().TrimEnd(';').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "dependency")
            return false;
        name = parts[1];
        return true;
    }

    private static List<string> SplitLines(string text)
    {
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string Join(List<string> lines, string newline, string original, bool forceFinalNewline = false)
    {
        bool finalNewline = forceFinalNewline || original.Length == 0 || original.EndsWith('\n');
        return string.Join(newline, lines) + (finalNewline && lines.Count > 0 ? newline : "");
    }
}
