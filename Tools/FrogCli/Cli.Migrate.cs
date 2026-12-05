using System.Text;
using Froglet.Diagnostics;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── the manifest's format ─────────────────────────────

    /// <summary>The manifests already warned about in this command: FLET1523 is said once per file.</summary>
    private readonly HashSet<string> _lineFormatWarned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary><see cref="FrogProject.Load"/>, and the line format's warning the first time a manifest is read.</summary>
    private FrogProject LoadProject(string directory) => WarnLineFormat(FrogProject.Load(directory));

    /// <summary><see cref="FrogProject.LoadExact"/>, and the line format's warning the first time a manifest is read.</summary>
    private FrogProject LoadProjectExact(string directory) => WarnLineFormat(FrogProject.LoadExact(directory));

    private FrogProject WarnLineFormat(FrogProject project)
    {
        if (project.LineFormatWarning is { } warning && _lineFormatWarned.Add(project.ManifestPath))
            PrintDiagnostics([warning with { Help = "frog migrate rewrites it as a project block, comments included." }]);
        return project;
    }

    /// <summary>
    /// <c>frog migrate [folder] [--recursive] [--check]</c>: rewrites froglet.fletproj from the line format to the
    /// project block (Docs/MANIFEST.md §6). The new text is proved to give the same manifest before it is written.
    /// </summary>
    private int Migrate()
    {
        string start = Path.GetFullPath(_args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory);
        bool check = _args.Flag("check");
        List<string> manifests;
        if (_args.Flag("recursive"))
        {
            manifests = Directory.EnumerateFiles(start, FletProjectManifest.DefaultFileName, SearchOption.AllDirectories)
                .Where(path => !IsInstalledOrBuilt(start, path))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
        }
        else
        {
            string? root = File.Exists(Path.Combine(start, FletProjectManifest.DefaultFileName)) ? start : FrogProject.FindRoot(start);
            if (root is null)
            {
                throw new FrogPackageException(
                    $"No {FletProjectManifest.DefaultFileName} in '{DisplayPath(start)}' or above it.",
                    "Pass a project folder, or --recursive to convert every project below one.");
            }
            manifests = [Path.Combine(root, FletProjectManifest.DefaultFileName)];
        }

        int converted = 0, current = 0, failed = 0;
        foreach (string path in manifests)
        {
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
            if (!result.Changed)
            {
                current++;
                if (manifests.Count == 1)
                    _out.Line(_out.Green("✓ ") + shown + _out.Dim(" is already a project block"));
                continue;
            }
            converted++;
            if (check)
            {
                _out.Line(_out.Yellow("• ") + shown + _out.Dim(" is in the line format"));
                continue;
            }
            File.WriteAllText(path, result.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _out.Line(_out.Green("✓ ") + shown + _out.Dim(" converted to the project block"));
        }

        if (manifests.Count != 1 || failed > 0)
        {
            _out.Line(_out.Dim(
                $"{FrogFormat.Count(converted, check ? "manifest to convert" : "manifest converted", check ? "manifests to convert" : "manifests converted")}, " +
                $"{current} already in the block, {failed} with errors."));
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
