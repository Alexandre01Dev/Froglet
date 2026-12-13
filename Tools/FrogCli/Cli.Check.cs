using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── check ─────────────────────────────

    /// <summary>
    /// <c>frog check [file.flet…] [--target platform]</c>: compiles without running and prints every diagnostic with
    /// its source line — for every platform the project's <c>platforms</c> line targets (FROGLET_SPEC.md §15.4.3). Without a file, the project's entry points: the file <c>frog run</c> starts, the library module
    /// <c>&lt;name&gt;.flet</c> and every test file — and, through them, everything they import.
    /// </summary>
    private async Task<int> Check()
    {
        List<string> files;
        if (_args.Positionals.Count > 0)
        {
            files = _args.Positionals.Select(ExistingFletFile).Distinct(StringComparer.Ordinal).ToList();
        }
        else
        {
            FrogProject project = CurrentProject("check",
                "Check a file directly (frog check hello.flet), or create a project: frog new hello");
            files = ProjectEntries(project);
            if (files.Count == 0)
            {
                throw new FrogPackageException("This project has no file to check.",
                    "Add a main.flet, or give a file: frog check game.flet");
            }
        }

        await InstallForFiles(files);
        Stopwatch clock = Stopwatch.StartNew();
        HashSet<string> printed = new(StringComparer.Ordinal);
        List<Diagnostic> all = [];
        int errors = 0;
        int warnings = 0;
        int failedFiles = 0;
        foreach (string file in files)
        {
            using HttpFletModule http = new(new FletEventLoop());
            FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(ProjectOf(file)), http, TargetPlatform(), ProjectRootOf(file));
            FletCompilation source = FletCompilation.Create(await File.ReadAllTextAsync(file, Encoding.UTF8), file);
            source.ReportHints = true;
            FletCompilationResult compilation = source.Compile(host);
            // Two entries importing the same broken module would report its errors twice.
            List<Diagnostic> fresh = compilation.Diagnostics
                .Where(diagnostic => printed.Add($"{diagnostic.FilePath}\0{diagnostic.Position}\0{diagnostic.Code}\0{diagnostic.Message}"))
                .ToList();
            all.AddRange(fresh);
            int fileErrors = PrintDiagnostics(fresh);
            errors += fileErrors;
            warnings += fresh.Count(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Warning);
            if (!compilation.IsSuccess)
                failedFiles++;
        }

        string checkedFiles = Terminal.Truncate(string.Join(", ", files.Select(RelativePath)), Math.Max(30, _out.Width - 24));
        if (failedFiles > 0)
        {
            Fail(errors == 0
                    ? $"{FrogFormat.Count(failedFiles, "file does", "files do")} not compile"
                    : $"{FrogFormat.Count(errors, "error", "errors")} in {FrogFormat.Count(failedFiles, "file", "files")}",
                null, ExplainHint(all) ?? (errors == 1 ? "Fix it" : "Fix them") + ", then run frog check again.");
            return FailureExitCode;
        }
        Succeed(warnings == 0 ? "Everything compiles" : $"Everything compiles, with {FrogFormat.Count(warnings, "warning", "warnings")}",
        [
            _out.Dim($"{FrogFormat.Count(files.Count, "file", "files")} checked in {FrogFormat.Duration(clock.Elapsed)}: {checkedFiles}"),
        ]);
        return 0;
    }

    /// <summary>The files a project is entered through, in this order, without duplicates.</summary>
    private static List<string> ProjectEntries(FrogProject project)
    {
        List<string> entries = [];
        string run = project.Manifest.Startup is { } startup
            ? Path.Combine(project.Directory, startup.FilePath)
            : Path.Combine(project.Directory, "main.flet");
        if (File.Exists(run))
            entries.Add(Path.GetFullPath(run));
        if (project.Package.Name is { } name && File.Exists(Path.Combine(project.Directory, name + ".flet")))
            entries.Add(Path.GetFullPath(Path.Combine(project.Directory, name + ".flet")));
        entries.AddRange(FrogTestRunner.Discover(project.Directory));
        return entries.Distinct(StringComparer.Ordinal).ToList();
    }

    // ───────────────────────────── shared by check and test ─────────────────────────────

    /// <summary>The project of the current folder, or a clear refusal naming <paramref name="verb"/>.</summary>
    private FrogProject CurrentProject(string verb, string hint)
    {
        string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
            $"Nothing to {verb} here: no file given and no Froglet project in this folder.", hint);
        return LoadProjectExact(root);
    }

    private static string ExistingFletFile(string argument)
    {
        string path = Path.GetFullPath(argument);
        if (Directory.Exists(path))
            throw new CliUsageException($"'{argument}' is a folder: give .flet files, or run the command inside the project.");
        if (!File.Exists(path))
            throw new FrogPackageException($"The file '{DisplayPath(path)}' does not exist.");
        if (!path.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) &&
            ProjectSystem.FletProjectManifest.Discover(path).Manifest?.Modularity.Maps(path) != true)
            throw new CliUsageException($"'{argument}' is not a Froglet file (.flet).");
        return path;
    }

    /// <summary>The project governing <paramref name="file"/>, or null for a file on its own.</summary>
    private FrogProject? ProjectOf(string file)
    {
        string? root = FrogProject.FindRoot(Path.GetDirectoryName(Path.GetFullPath(file))!);
        return root is null ? null : LoadProjectExact(root);
    }

    /// <summary>Installs the dependencies of every project these files belong to, when they need it.</summary>
    private async Task InstallForFiles(IEnumerable<string> files)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string file in files)
        {
            FrogProject? project = ProjectOf(file);
            if (project is not null && seen.Add(project.Directory) && NeedsInstall(project))
                await InstallBeforeRun(project);
        }
    }
}
