using System.Text;
using Froglet.Diagnostics;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── the manifest's format ─────────────────────────────

    /// <summary>The manifests already warned about in this command: FLET1523 is said once per file.</summary>
    private readonly HashSet<string> _legacyWarned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary><see cref="FrogProject.Load"/>, and the old manifest's warning the first time a manifest is read.</summary>
    private FrogProject LoadProject(string directory) => WarnLegacy(FrogProject.Load(directory));

    /// <summary><see cref="FrogProject.LoadExact"/>, and the old manifest's warning the first time a manifest is read.</summary>
    private FrogProject LoadProjectExact(string directory) => WarnLegacy(FrogProject.LoadExact(directory));

    private FrogProject WarnLegacy(FrogProject project)
    {
        if (project.LegacyWarning is { } warning && _legacyWarned.Add(project.ManifestPath))
        {
            PrintDiagnostics([warning with
            {
                Help = $"frog migrate writes it as a project block in {FletProjectManifest.DefaultFileName}, comments included."
            }]);
        }
        return project;
    }

    /// <summary>
    /// <c>frog migrate [folder] [--recursive] [--check] [--owner &lt;owner&gt;] [--offline] [--no-install]</c>: brings a
    /// project up to date in one pass, one file written per manifest.
    /// <list type="bullet">
    /// <item>The format (Docs/MANIFEST.md §6): a manifest of the old kind is rewritten as a project block in
    /// <see cref="FletProjectManifest.DefaultFileName"/>, the legacy file name replaced. The new text is proved to give the
    /// same manifest before anything is written.</item>
    /// <item>The names (Docs/PACKAGES.md, "Moving to owner.name"): the packages it depends on under a name without an
    /// owner that moved (<c>paged_map</c> → <c>frogengine.paged_map</c>, from the lock's aliases and the registry), and
    /// with <c>--owner</c> its own name, are renamed in the converted text and in the imports of its sources
    /// (<see cref="FrogNameMigration"/>).</item>
    /// </list>
    /// For one project whose names changed, the lock is written again under the new names by an install, unless
    /// <c>--no-install</c>.
    /// </summary>
    private async Task<int> Migrate()
    {
        string start = Path.GetFullPath(_args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory);
        bool check = _args.Flag("check");
        string? owner = _args.Value("owner");
        bool offline = _args.Flag("offline");
        List<string> folders;
        if (_args.Flag("recursive"))
        {
            folders = new[] { FletProjectManifest.DefaultFileName, FletProjectManifest.LegacyFileName }
                .SelectMany(name => Directory.EnumerateFiles(start, name, SearchOption.AllDirectories))
                .Where(path => !IsInstalledOrBuilt(start, path))
                .Select(path => Path.GetDirectoryName(path)!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
        }
        else
        {
            string? root = FletProjectManifest.ExistsIn(start) ? start : FrogProject.FindRoot(start);
            if (root is null)
            {
                throw new FrogPackageException(
                    $"No {FletProjectManifest.DefaultFileName} or {FletProjectManifest.LegacyFileName} in " +
                    $"'{DisplayPath(start)}' or above it.",
                    "Pass a project folder, or --recursive to convert every project below one.");
            }
            folders = [root];
        }

        int migrated = 0, current = 0, failed = 0;
        string? renamedProject = null;
        foreach (string folder in folders)
        {
            string target = Path.Combine(folder, FletProjectManifest.DefaultFileName);
            string legacy = Path.Combine(folder, FletProjectManifest.LegacyFileName);
            if (File.Exists(target) && File.Exists(legacy))
            {
                failed++;
                _out.Error(_out.Red("✗ ") + DisplayPath(folder) + $": both {FletProjectManifest.DefaultFileName} and " +
                           $"{FletProjectManifest.LegacyFileName} are here; {FletProjectManifest.DefaultFileName} is the one " +
                           $"read. Delete {FletProjectManifest.LegacyFileName} once nothing in it is missing from the other.");
                continue;
            }

            string path = File.Exists(target) ? target : legacy;
            bool rename = !string.Equals(path, target, StringComparison.Ordinal);
            string text = File.ReadAllText(path, Encoding.UTF8);
            FletManifestMigrationResult result = FletManifestMigration.Migrate(text, path);
            string shown = DisplayPath(path);
            if (!result.IsSuccess)
            {
                failed++;
                _out.Error(_out.Red("✗ ") + shown + ": " + result.Error);
                PrintDiagnostics(result.Diagnostics);
                continue;
            }

            Dictionary<string, string> renames;
            try
            {
                renames = await FindRenames(folder, owner, offline);
            }
            catch (FrogPackageException error)
            {
                failed++;
                _out.Error(_out.Red("✗ ") + shown + ": " + error.Message);
                continue;
            }

            // The names are renamed in the converted text: one write of the manifest, in its new format and file.
            string manifest = FrogNameMigration.RewriteManifest(result.Text!, renames, out int manifestNames);
            bool format = result.Changed || rename;
            if (!check && (format || manifestNames > 0))
            {
                File.WriteAllText(target, manifest, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                if (rename)
                    File.Delete(legacy);
            }
            IReadOnlyList<FrogMigratedFile> sources = FrogNameMigration.RewriteSources(folder, renames, write: !check);
            bool names = manifestNames > 0 || sources.Count > 0;

            if (!format && !names)
            {
                current++;
                if (folders.Count == 1)
                {
                    _out.Line(_out.Green("✓ ") + shown + _out.Dim(renames.Count == 0
                        ? " is already a project block, and every name it uses is current"
                        : " is already a project block, and its files already use the new names"));
                }
                continue;
            }

            migrated++;
            if (names && folders.Count == 1)
                renamedProject = folder;
            if (check)
            {
                List<string> needs = [];
                if (format)
                    needs.Add(result.Changed ? (rename ? "in the line format, under the old file name" : "in the line format") : "under the old file name");
                if (names)
                    needs.Add("uses old package names");
                _out.Line(_out.Yellow("• ") + shown + _out.Dim(" is " + string.Join(", and ", needs)));
            }
            else if (format)
            {
                _out.Line(_out.Green("✓ ") + shown + _out.Dim(rename
                    ? $" → {FletProjectManifest.DefaultFileName}{(result.Changed ? ", converted to the project block" : "")}"
                    : " converted to the project block"));
            }
            else
            {
                _out.Line(_out.Green("✓ ") + shown + _out.Dim(" renamed"));
            }
            if (names)
            {
                foreach ((string from, string to) in renames.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    _out.Line("  " + _out.Yellow("~ ") + from + " → " + _out.Bold(to));
                if (manifestNames > 0)
                    _out.Line(_out.Dim($"    {FletProjectManifest.DefaultFileName} ({FrogFormat.Count(manifestNames, "name", "names")})"));
                foreach (FrogMigratedFile file in sources)
                    _out.Line(_out.Dim($"    {file.Path} ({FrogFormat.Count(file.Changes, "name", "names")})"));
            }
        }

        if (folders.Count != 1 || failed > 0)
        {
            _out.Line(_out.Dim(
                $"{FrogFormat.Count(migrated, check ? "manifest to migrate" : "manifest migrated", check ? "manifests to migrate" : "manifests migrated")}, " +
                $"{current} already current, {failed} with errors."));
        }
        if (failed > 0)
            return FailureExitCode;
        if (check)
        {
            if (migrated > 0)
                _out.Line("  " + _out.Dim("Run ") + Code("frog migrate") + _out.Dim(" to rewrite them."));
            return migrated > 0 ? FailureExitCode : 0;
        }

        // The lock still holds the old names: install from the rewritten manifest writes it under the new ones.
        if (renamedProject is not null)
        {
            FrogProject project = FrogProject.LoadExact(renamedProject);
            if (project.Manifest.Dependencies.Count > 0)
            {
                if (_args.Flag("no-install"))
                {
                    _out.Line("  " + _out.Dim("Run ") + Code("frog install") + _out.Dim(" to write frog.lock with the new names."));
                    return 0;
                }
                return await Install(update: null, verb: "install", project, title: "Migrated");
            }
        }
        return 0;
    }

    /// <summary>
    /// The renames of the project in <paramref name="folder"/> (<see cref="FrogNameMigration.FindRenamesAsync"/>): the
    /// registry is asked only when a dependency still has a name without an owner that the lock does not resolve, and
    /// never with <c>--offline</c>.
    /// </summary>
    private async Task<Dictionary<string, string>> FindRenames(string folder, string? owner, bool offline)
    {
        FrogProject project = FrogProject.LoadExact(folder);
        if (offline || !FrogNameMigration.NeedsRegistry(project))
            return await FrogNameMigration.FindRenamesAsync(project, registry: null, owner);
        using RegistryScope scope = new(OpenRegistry(project));
        return await FrogNameMigration.FindRenamesAsync(project, scope.Registry, owner);
    }

    /// <summary>Installed packages and build outputs are not the project's own manifests.</summary>
    private static bool IsInstalledOrBuilt(string start, string path)
    {
        string relative = Path.GetRelativePath(start, path).Replace('\\', '/');
        return relative.Split('/').Any(segment => segment is ".frog" or "bin" or "obj" or "node_modules" or ".git");
    }
}
