using System.Text;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── facts ─────────────────────────────

    /// <summary>
    /// <c>frog facts [file.flet…] [--json] [--no-packages] [--syntax-only]</c>: what the project's files declare, include and use, as
    /// the compiler resolves it (<see cref="FrogFacts"/>), for tools that show how a project is linked (pond).
    /// Without a file: every <c>.flet</c> file of the project, and the declarations of its installed packages.
    /// Nothing is installed, written or run.
    /// </summary>
    private int Facts()
    {
        string root;
        List<string> files;
        List<string> packageFiles = [];
        if (_args.Positionals.Count > 0)
        {
            files = _args.Positionals.Select(ExistingFactsFile).Distinct(StringComparer.Ordinal).ToList();
            root = FrogProject.FindRoot(Path.GetDirectoryName(files[0])!) ?? Path.GetDirectoryName(files[0])!;
            if (files.FirstOrDefault(file => FrogFacts.Relative(root, file) is null) is { } outside)
                throw new CliUsageException($"'{DisplayPath(outside)}' is not inside the project of '{DisplayPath(files[0])}': give files of one project.");
        }
        else
        {
            FrogProject project = CurrentProject("describe",
                "Run it inside a project, or give files: frog facts game.flet");
            root = project.Directory;
            files = ProjectFletFiles(root).ToList();
            if (!_args.Flag("no-packages"))
                packageFiles = PackageFletFiles(root).ToList();
        }

        if (FrogProject.FindRoot(root) is { } projectRoot && LoadProjectExact(projectRoot) is { } owner && NeedsInstall(owner))
            _out.Error(_out.Yellow("The project's packages are not installed: files that use them do not compile. Run frog install."));

        List<HttpFletModule> servers = [];
        try
        {
            Dictionary<string, FletHost> hosts = new(StringComparer.Ordinal);
            FletHost HostFor(string file)
            {
                string key = ProjectRootOf(file) ?? "";
                if (hosts.TryGetValue(key, out FletHost? cached))
                    return cached;
                HttpFletModule http = new(new FletEventLoop());
                servers.Add(http);
                FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(ProjectOf(file)), http, TargetPlatform(), ProjectRootOf(file));
                hosts[key] = host;
                return host;
            }

            List<FrogFactFile> facts = [.. FrogFacts.Collect(root, files, HostFor, compile: !_args.Flag("syntax-only"))];
            if (packageFiles.Count > 0)
                facts.AddRange(FrogFacts.Collect(root, packageFiles, HostFor, compile: false));

            if (_args.Flag("json"))
            {
                using Stream stdout = Console.OpenStandardOutput();
                FrogFacts.Write(stdout, root, FrogVersion.Text, facts);
                return 0;
            }

            int own = facts.Count(file => file.Package is null);
            int failed = facts.Count(file => file.Package is null && !file.Compiled);
            _out.Line($"{FrogFormat.Count(own, "file", "files")}, {FrogFormat.Count(facts.Sum(file => file.Declarations.Count), "declaration", "declarations")}, " +
                      $"{FrogFormat.Count(facts.Sum(file => file.Uses.Count), "use", "uses")}, " +
                      $"{FrogFormat.Count(facts.Sum(file => file.Imports.Count), "include", "includes")}" +
                      (packageFiles.Count > 0 ? $"; {FrogFormat.Count(facts.Count - own, "package file", "package files")}" : ""));
            foreach (FrogFactFile file in facts.Where(file => file.Package is null && !file.Compiled))
                _out.Line(_out.Yellow($"  {file.Path}: not compiled") + (file.Diagnostic is null ? "" : _out.Dim($" ({file.Diagnostic})")));
            if (failed > 0)
                _out.Line(_out.Dim("Their declarations and includes are listed; their uses are not."));
            return 0;
        }
        finally
        {
            foreach (HttpFletModule http in servers)
                http.Dispose();
        }
    }

    /// <summary>The project's own <c>.flet</c> files: hidden folders (<c>.frog</c>, <c>.git</c>) and build outputs left out.</summary>
    internal static IEnumerable<string> ProjectFletFiles(string root)
    {
        Stack<string> folders = new([root]);
        while (folders.Count > 0)
        {
            string folder = folders.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal).ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue; // a link may lead out of the project
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!name.StartsWith('.') && name is not ("build" or "node_modules" or "bin" or "obj" or "target"))
                        folders.Push(entry);
                }
                else if (name.EndsWith(".flet", StringComparison.Ordinal) || name.EndsWith(".fletx", StringComparison.Ordinal))
                {
                    yield return Path.GetFullPath(entry);
                }
            }
        }
    }

    /// <summary>A file named on the command line: a <c>.flet</c> file or a component file (<c>.fletx</c>).</summary>
    private static string ExistingFactsFile(string argument) =>
        argument.EndsWith(".fletx", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.GetFullPath(argument))
            ? Path.GetFullPath(argument)
            : ExistingFletFile(argument);

    /// <summary>The <c>.flet</c> and <c>.fletx</c> files of the packages installed in <c>.frog/packages</c>.</summary>
    internal static IEnumerable<string> PackageFletFiles(string root)
    {
        string packages = Path.Combine(root, ".frog", "packages");
        if (!Directory.Exists(packages))
            return [];
        return Directory.EnumerateDirectories(packages)
            .Where(folder => (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
            .OrderBy(folder => folder, StringComparer.Ordinal)
            .SelectMany(folder => ProjectFletFiles(folder));
    }
}
