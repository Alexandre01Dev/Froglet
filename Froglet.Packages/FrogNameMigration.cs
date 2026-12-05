using System.Text;
using System.Text.RegularExpressions;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>One file <c>frog migrate</c> changes, and how many names in it.</summary>
public sealed record FrogMigratedFile(string Path, int Changes);

/// <summary>What <c>frog migrate</c> found and did.</summary>
/// <param name="Renames">Old name → new name, for every name the project used that moved (and its own, with an owner).</param>
/// <param name="Files">The files that change (or would change, when nothing is written), paths relative to the project.</param>
/// <param name="Written">Whether the files were written.</param>
public sealed record FrogMigrationReport(IReadOnlyDictionary<string, string> Renames, IReadOnlyList<FrogMigratedFile> Files, bool Written)
{
    public bool HasChanges => Files.Count > 0;
}

/// <summary>
/// <c>frog migrate</c> for names: rewrites a project from the names packages had before owners to <c>owner.name</c>
/// (<c>paged_map</c> → <c>frogengine.paged_map</c>). What moved comes from the lock's aliases and the registry
/// (<see cref="FrogPackageIndex.MovedTo"/>); with an owner, the project's own legacy name moves too
/// (<c>project paged_list {</c> → <c>project frogengine.paged_list {</c>). It rewrites the manifest's dependency keys
/// and name, in either format, and the first segment of every <c>import</c> and <c>include</c> path in the project's <c>.flet</c> files and in
/// the <c>froglet</c> code blocks of its Markdown files. A package's files keep their layout (<c>paged_list.flet</c>,
/// <c>paged_list/</c>): only names change. Nothing is touched under <c>.frog/</c>, <c>bin/</c>, <c>obj/</c> or a hidden
/// folder.
/// </summary>
public static partial class FrogNameMigration
{
    /// <summary>
    /// The renames a project needs: every dependency the lock resolves through an alias, every dependency whose registry
    /// index says it moved (when <paramref name="registry"/> is given), and the project's own name when
    /// <paramref name="owner"/> is given and the name has none yet.
    /// </summary>
    public static async Task<Dictionary<string, string>> FindRenamesAsync(FrogProject project, IFrogIndexSource? registry,
        string? owner = null, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> renames = new(StringComparer.Ordinal);
        FletDependencyLock? locked = project.ReadLock();
        foreach (FletProjectDependency dependency in project.Manifest.Dependencies)
        {
            if (locked?.Aliases.TryGetValue(dependency.Name, out string? target) == true)
            {
                renames[dependency.Name] = target;
                continue;
            }
            if (registry is null || FletGitSource.LooksLikeGit(dependency.Requirement))
                continue;
            FrogPackageIndex? index = await registry.GetIndexAsync(dependency.Name, cancellationToken).ConfigureAwait(false);
            if (index?.MovedTo is { } moved)
                renames[dependency.Name] = moved;
        }
        if (owner is not null)
        {
            if (!FletPackageNaming.IsValidOwner(owner))
                throw new FrogPackageException(FletPackageNaming.Refusal(owner + ".x") ?? $"'{owner}' cannot own packages.");
            string? name = project.Package.Name;
            if (name is null)
                throw new FrogPackageException("This project has no 'name' line: --owner renames a package.");
            if (FletPackageNaming.IsLegacy(name))
                renames[name] = owner + "." + name;
            else if (FletPackageNaming.OwnerOf(name) != owner)
                throw new FrogPackageException($"'{name}' already has an owner: frog migrate does not move a package from one owner to another.");
        }
        return renames;
    }

    /// <summary>
    /// Whether <see cref="FindRenamesAsync"/> needs the registry for this project: a dependency still has a name without
    /// an owner, is not from git, and is not already resolved through an alias of the lock. A project that already uses
    /// <c>owner.name</c> everywhere is migrated without the network.
    /// </summary>
    public static bool NeedsRegistry(FrogProject project)
    {
        FletDependencyLock? locked = project.ReadLock();
        return project.Manifest.Dependencies.Any(dependency =>
            FletPackageNaming.IsLegacy(dependency.Name) &&
            !FletGitSource.LooksLikeGit(dependency.Requirement) &&
            locked?.Aliases.ContainsKey(dependency.Name) != true);
    }

    /// <summary>
    /// Applies <paramref name="renames"/> to the project in <paramref name="directory"/>: its manifest
    /// (<see cref="FletProjectManifest.DefaultFileName"/>, or the legacy one where that is what the folder has) and its
    /// sources (<see cref="RewriteSources"/>). Writes only when <paramref name="write"/>.
    /// </summary>
    public static FrogMigrationReport Apply(string directory, IReadOnlyDictionary<string, string> renames, bool write)
    {
        List<FrogMigratedFile> files = [];
        if (renames.Count == 0)
            return new FrogMigrationReport(renames, files, write);
        if (FletProjectManifest.FindIn(directory) is { } manifestPath)
        {
            string text = File.ReadAllText(manifestPath, Encoding.UTF8);
            string rewritten = RewriteManifest(text, renames, out int changes);
            if (changes > 0)
            {
                files.Add(new FrogMigratedFile(Path.GetFileName(manifestPath), changes));
                if (write)
                    Write(manifestPath, rewritten);
            }
        }
        files.AddRange(RewriteSources(directory, renames, write));
        files.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return new FrogMigrationReport(renames, files, write);
    }

    /// <summary>
    /// The project's sources with <paramref name="renames"/> applied: the first segment of every import and include path
    /// in its <c>.flet</c> files and in the <c>froglet</c> code blocks of its Markdown files. The manifest is left to the
    /// caller (<c>frog migrate</c> renames it in the text it converts, and writes it once). Writes only when
    /// <paramref name="write"/>; returns the files that change, paths relative to <paramref name="directory"/>.
    /// </summary>
    public static IReadOnlyList<FrogMigratedFile> RewriteSources(string directory, IReadOnlyDictionary<string, string> renames, bool write)
    {
        List<FrogMigratedFile> files = [];
        if (renames.Count == 0)
            return files;
        foreach (string path in SourceFiles(directory))
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            bool markdown = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
            string rewritten = markdown ? RewriteMarkdown(text, renames, out int changes) : RewriteSource(text, renames, out changes);
            if (changes == 0)
                continue;
            files.Add(new FrogMigratedFile(Path.GetRelativePath(directory, path).Replace('\\', '/'), changes));
            if (write)
                Write(path, rewritten);
        }
        files.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return files;
    }

    private static void Write(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    /// <summary>
    /// The manifest with its dependencies and its name renamed: the keys of its <c>dependencies</c> blocks and the name of
    /// its project block, or its <c>dependency</c> and <c>name</c> lines in the line format. Comments stay.
    /// </summary>
    public static string RewriteManifest(string text, IReadOnlyDictionary<string, string> renames, out int changes)
    {
        changes = 0;
        foreach ((string from, string to) in renames)
        {
            text = FrogManifestEditor.RenameDependency(text, from, to, out bool renamed);
            if (renamed)
                changes++;
        }
        FletProjectManifestResult parsed = FletProjectManifest.ParsePackageManifest(text);
        if (parsed.Manifest?.Package.Name is { } name && renames.TryGetValue(name, out string? newName))
        {
            text = FrogManifestEditor.SetName(text, newName, out bool changed);
            if (changed)
                changes++;
        }
        return text;
    }

    // `import a.b.{x}`, `export import a.b`, `include a.b as c`: the first segment of the path, when it is followed by the
    // end of the path or a dot. A path include (`include "file.flet"`) has a quote there and never matches.
    [GeneratedRegex(@"^(?<lead>[ \t]*(?:export[ \t]+)?(?:import|include)[ \t]+)(?<first>[a-z][a-z0-9_]*)(?<after>[.;{ \t]|$)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ImportPath();

    /// <summary>A Froglet source with the first segment of its import and include paths renamed.</summary>
    public static string RewriteSource(string source, IReadOnlyDictionary<string, string> renames, out int changes)
    {
        int count = 0;
        string result = ImportPath().Replace(source, match =>
        {
            string first = match.Groups["first"].Value;
            if (!renames.TryGetValue(first, out string? renamed))
                return match.Value;
            // An import already written with the new name starts with its owner, which is not a renamed name: untouched.
            count++;
            return match.Groups["lead"].Value + renamed + match.Groups["after"].Value;
        });
        changes = count;
        return result;
    }

    [GeneratedRegex(@"^([ \t]*)(```+|~~~+)[ \t]*froglet\b[^\n]*\n(.*?)^\1\2[ \t]*$", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex FrogletFence();

    /// <summary>A Markdown file with the import paths of its <c>froglet</c> code blocks renamed (README examples run).</summary>
    public static string RewriteMarkdown(string text, IReadOnlyDictionary<string, string> renames, out int changes)
    {
        int count = 0;
        string result = FrogletFence().Replace(text, match =>
        {
            Group body = match.Groups[3];
            string rewritten = RewriteSource(body.Value, renames, out int inBlock);
            count += inBlock;
            return inBlock == 0
                ? match.Value
                : match.Value[..(body.Index - match.Index)] + rewritten + match.Value[(body.Index - match.Index + body.Length)..];
        });
        changes = count;
        return result;
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        Stack<string> pending = new([directory]);
        while (pending.Count > 0)
        {
            string folder = pending.Pop();
            foreach (string sub in Directory.EnumerateDirectories(folder))
            {
                string name = Path.GetFileName(sub);
                if (name.StartsWith('.') || name is "bin" or "obj" or "node_modules")
                    continue;
                // A nested project is migrated on its own (it has its own manifest and dependencies).
                if (FletProjectManifest.ExistsIn(sub))
                    continue;
                pending.Push(sub);
            }
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (file.EndsWith(".flet", StringComparison.Ordinal) || file.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    yield return file;
            }
        }
    }
}
