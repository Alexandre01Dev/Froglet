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
    /// <c>frog migrate [folder] [--recursive] [--check]</c>: rewrites a manifest of the old kind as a project block in
    /// <see cref="FletProjectManifest.DefaultFileName"/> (Docs/MANIFEST.md §6): the line format is converted, the legacy
    /// file name replaced. The new text is proved to give the same manifest before anything is written.
    /// </summary>
    private int Migrate()
    {
        string start = Path.GetFullPath(_args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory);
        bool check = _args.Flag("check");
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

        int converted = 0, current = 0, failed = 0;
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
            if (!result.Changed && !rename)
            {
                current++;
                if (folders.Count == 1)
                    _out.Line(_out.Green("✓ ") + shown + _out.Dim(" is already a project block"));
                continue;
            }
            converted++;
            string what = (result.Changed, rename) switch
            {
                (true, true) => $"in the line format, under the old name",
                (true, false) => "in the line format",
                _ => "under the old name",
            };
            if (check)
            {
                _out.Line(_out.Yellow("• ") + shown + _out.Dim(" is " + what));
                continue;
            }
            File.WriteAllText(target, result.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (rename)
                File.Delete(legacy);
            _out.Line(_out.Green("✓ ") + shown + _out.Dim(rename
                ? $" → {FletProjectManifest.DefaultFileName}{(result.Changed ? ", converted to the project block" : "")}"
                : " converted to the project block"));
        }

        if (folders.Count != 1 || failed > 0)
        {
            _out.Line(_out.Dim(
                $"{FrogFormat.Count(converted, check ? "manifest to migrate" : "manifest migrated", check ? "manifests to migrate" : "manifests migrated")}, " +
                $"{current} already current, {failed} with errors."));
        }
        if (failed > 0)
            return FailureExitCode;
        return check && converted > 0 ? FailureExitCode : 0;
    }

    /// <summary>Installed packages and build outputs are not the project's own manifests.</summary>
    private static bool IsInstalledOrBuilt(string start, string path)
    {
        string relative = Path.GetRelativePath(start, path).Replace('\\', '/');
        return relative.Split('/').Any(segment => segment is ".frog" or "bin" or "obj" or "node_modules" or ".git");
    }
}
