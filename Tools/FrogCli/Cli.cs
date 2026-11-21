using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

/// <summary>
/// The <c>frog</c> commands: the one command-line tool of Froglet — projects (new, init), running and
/// checking code (run, check, test) and packages (add, install, publish…).
/// </summary>
internal sealed partial class Cli(Terminal terminal, CliArguments arguments)
{
    public const int FailureExitCode = 1;
    public const int UsageExitCode = 64;

    private readonly Terminal _out = terminal;
    private readonly CliArguments _args = arguments;

    public async Task<int> RunAsync()
    {
        if (_args.Flag("version") && _args.Command is null)
        {
            _out.Line($"frog {FrogVersion.Text} · Froglet {FletLanguageVersion.Current.ToString(2)}");
            _out.Line(_out.Dim($"native runtime: {NativeRuntimeName}"));
            return 0;
        }

        string? command = _args.Command;
        if (command is null || command is "help" || _args.Flag("help"))
            return Help(command is null or "help" ? _args.Positionals.FirstOrDefault() : command);

        return command switch
        {
            "new" => New(),
            "init" => Init(),
            "check" => await Check(),
            "test" => await Test(),
            "explain" => Explain(),
            "fmt" or "format" => Format(),
            "add" => await Add(),
            "remove" or "rm" => await Remove(),
            "install" or "i" => await Install(update: null, verb: "install"),
            "update" or "up" => await Update(),
            "publish" => await Publish(),
            "search" => await Search(),
            "list" or "ls" => List(),
            "run" => await RunProject(),
            "build" => await Build(),
            "registry" => await RegistryCommand(),
            "showcase" => Showcase(),
            "mcp" => await Mcp(),
            "ai" => Ai(),
            "debug" => Debug(),
            _ => throw new CliUsageException(SuggestCommand(command))
        };
    }

    /// <summary>
    /// The code name of the native C backend's runtime (Froglet/Native/froglet-rt.h): a recursive acronym in the
    /// spirit of GNU, and a nod to a classic Belgian chocolate milk, because frogs love chocolate. The options and
    /// the documentation keep calling it "native"; `--ccmel` is a hidden alias of `--native`.
    /// </summary>
    internal const string NativeRuntimeName = "CCMEL (CCMEL's Chocolate Milk Execution Layer)";

    private static readonly string[] Commands =
    [
        "new", "init", "run", "build", "check", "test", "explain", "add", "remove", "install", "update", "publish", "search", "list",
        "registry", "mcp", "ai", "debug", "help"
    ];

    public static bool IsCommand(string name) => Commands.Contains(name) || name is "fmt" or "format";

    /// <summary>
    /// <c>frog fmt</c> has a name but no formatter yet: Froglet has none, not even in the language server,
    /// and frog will reuse that one rather than ship a second set of rules.
    /// </summary>
    private int Format()
    {
        Fail("frog fmt is not available yet",
            "Froglet has no formatter yet. When the language server gets one, frog fmt will use the same\n" +
            "rules, so the editor and the command line never disagree about layout.", null);
        return FailureExitCode;
    }

    private static string SuggestCommand(string command)
    {
        string? close = Commands
            .Select(candidate => (candidate, distance: Distance(candidate, command)))
            .Where(pair => pair.distance <= 2)
            .OrderBy(pair => pair.distance)
            .Select(pair => pair.candidate)
            .FirstOrDefault();
        return close is null
            ? $"unknown command '{command}'."
            : $"unknown command '{command}'. Did you mean 'frog {close}'?";

        static int Distance(string a, string b)
        {
            int[,] d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }
    }

    // ───────────────────────────── output helpers ─────────────────────────────

    /// <summary>The happy frog with a title and detail lines (plain: the lines alone).</summary>
    private void Succeed(string title, IReadOnlyList<string> details)
    {
        if (!_out.Interactive)
        {
            _out.Line(title);
            foreach (string detail in details)
                _out.Line("  " + detail);
            return;
        }
        _out.Line();
        List<string> lines = ["", _out.Bold(_out.BrightGreen(title)), .. details];
        foreach (string line in Frogs.Beside(Frogs.Happy(_out), lines))
            _out.Line(line);
        _out.Line();
    }

    /// <summary>The sad frog, the reason, and what to try next. Written to standard error.</summary>
    public void Fail(string title, string? details, string? hint)
    {
        if (!_out.Interactive)
        {
            _out.Error("error: " + title + (details is null ? "" : "\n" + Indent(details, "  ")));
            if (hint is not null)
                _out.Error("  → " + hint);
            return;
        }
        Console.Out.Flush();
        _out.Error();
        foreach (string line in Frogs.Beside(Frogs.Sad(_out), ["", _out.Bold(_out.Red(title))]))
            _out.Error(line);
        if (details is not null)
        {
            _out.Error();
            _out.Error(Indent(details, "  "));
        }
        if (hint is not null)
        {
            _out.Error();
            _out.Error("  " + _out.Yellow("→ ") + hint);
        }
        _out.Error();
    }

    private static string Indent(string text, string prefix) =>
        string.Join("\n", text.Split('\n').Select(line => prefix + line));

    private void Warn(string message) =>
        _out.Line("  " + _out.Yellow(_out.Interactive ? "⚠ " : "warning: ") + message);

    private string Code(string text) => _out.Cyan(text);

    // ───────────────────────────── registry selection ─────────────────────────────

    /// <summary>
    /// The registry to use: <c>--registry</c>, then <c>FROG_REGISTRY</c>, then the manifest's
    /// <c>registry</c> line, then the user's local folder registry.
    /// </summary>
    private IFrogRegistry OpenRegistry(FrogProject? project)
    {
        string? flag = _args.Value("registry");
        if (flag is not null)
            return FrogRegistries.Open(flag);
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        if (!string.IsNullOrWhiteSpace(environment))
            return FrogRegistries.Open(environment);
        if (project?.Package.Registry is { } pinned)
            return FrogRegistries.Open(pinned, project.Directory);
        return FrogRegistries.Open(FrogPaths.DefaultRegistry);
    }

    private string? Token() => _args.Value("token") ?? Environment.GetEnvironmentVariable("FROG_TOKEN");

    private static string DisplayRegistry(IFrogRegistry registry) => FrogPaths.Display(registry.Location);

    // ───────────────────────────── install / add / remove / update ─────────────────────────────

    private async Task<int> Install(IReadOnlyCollection<string>? update, string verb, FrogProject? project = null,
        string? title = null, IReadOnlyList<string>? headline = null)
    {
        project ??= FrogProject.Load(Environment.CurrentDirectory);
        using RegistryScope scope = new(OpenRegistry(project));
        FrogInstallReport report;
        using (RiverLoader loader = new(_out, "Resolving dependencies"))
        {
            report = await FrogInstaller.InstallAsync(new FrogInstallRequest
            {
                Project = project,
                Registry = scope.Registry,
                Cache = new FrogCache(FrogPaths.Cache),
                Frozen = _args.Flag("frozen"),
                Update = update,
                Progress = new InstallProgress(loader)
            });
            loader.Complete(success: true);
        }

        List<string> lines = [.. headline ?? []];
        foreach (FrogInstallChange change in report.Changes)
        {
            lines.Add(change switch
            {
                { From: null } => _out.Green("+ ") + change.Name + " " + _out.Dim(change.To!),
                { To: null } => _out.Red("- ") + change.Name + " " + _out.Dim(change.From!),
                _ => _out.Yellow("~ ") + change.Name + " " + _out.Dim(change.From!) + " → " + change.To
            });
        }

        int total = report.Lock.Packages.Count;
        string summary = report.Changes.Count == 0
            ? (total == 0 ? "No dependencies" : $"{FrogFormat.Count(total, "package", "packages")}, all up to date")
            : $"{FrogFormat.Count(total, "package", "packages")} in {FrogFormat.Duration(report.Elapsed)}" +
              (report.Downloaded > 0
                  ? $" · {report.Downloaded} downloaded ({FrogFormat.Bytes(report.DownloadedBytes)})"
                  : "");
        lines.Add(_out.Dim(summary));

        Succeed(title ?? (report.Changes.Count == 0 && verb == "install" ? "Already up to date" : verb switch
        {
            "update" => "Updated",
            _ => "Installed"
        }), lines);
        foreach (string warning in report.Warnings)
            Warn(warning);
        return 0;
    }

    private async Task<int> Add()
    {
        if (_args.Positionals.Count == 0)
            throw new CliUsageException("name at least one package: frog add json  (or json@^1.2)");

        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        string original = project.ManifestText;
        string text = original;
        List<string> added = [];
        using (RegistryScope scope = new(OpenRegistry(project)))
        {
            foreach (string spec in _args.Positionals)
            {
                (string name, string? range) = ParseSpec(spec);
                if (name == project.Package.Name)
                    throw new FrogPackageException($"Project '{name}' cannot depend on itself.");
                if (range is null)
                {
                    FrogPackageIndex? index = await scope.Registry.GetIndexAsync(name) ?? throw new FrogResolutionException(
                        $"Package '{name}' does not exist in the registry {DisplayRegistry(scope.Registry)}.", null,
                        "Search for it: frog search " + name);
                    FrogPublishedVersion latest = index.Latest ?? throw new FrogPackageException($"'{name}' has no published version.");
                    range = "^" + latest.Version;
                }
                text = FrogManifestEditor.SetDependency(text, name, range);
                added.Add($"{name} {range}");
            }
        }

        project = project.WithManifestText(text);
        try
        {
            return await Install(update: null, verb: "add", project,
                title: "Added " + string.Join(", ", added));
        }
        catch
        {
            // The manifest change and the install succeed or fail together.
            File.WriteAllText(project.ManifestPath, original, new UTF8Encoding(false));
            throw;
        }
    }

    private static (string Name, string? Range) ParseSpec(string spec)
    {
        int at = spec.IndexOf('@');
        string name = at < 0 ? spec : spec[..at];
        string? range = at < 0 ? null : spec[(at + 1)..];
        if (!FletPackageMetadata.IsValidName(name))
        {
            throw new CliUsageException(
                $"'{name}' is not a valid package name (lowercase letters, digits and _, starting with a letter).");
        }
        if (range is not null && !FletVersionRange.TryParse(range, out _, out string? error))
            throw new CliUsageException($"invalid version range for {name}: {error}");
        return (name, range);
    }

    private async Task<int> Remove()
    {
        if (_args.Positionals.Count == 0)
            throw new CliUsageException("name the package to remove: frog remove json");
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        string original = project.ManifestText;
        string text = original;
        foreach (string name in _args.Positionals)
        {
            text = FrogManifestEditor.RemoveDependency(text, name, out bool removed);
            if (!removed)
            {
                throw new FrogPackageException($"'{name}' is not a dependency of this project.",
                    "See the dependencies: frog list");
            }
        }
        project = project.WithManifestText(text);
        try
        {
            return await Install(update: null, verb: "remove", project,
                title: "Removed " + string.Join(", ", _args.Positionals));
        }
        catch
        {
            File.WriteAllText(project.ManifestPath, original, new UTF8Encoding(false));
            throw;
        }
    }

    private async Task<int> Update()
    {
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        FletDependencyLock? current = project.ReadLock();
        foreach (string name in _args.Positionals)
        {
            if (current?.Find(name) is null && project.Manifest.Dependencies.All(dependency => dependency.Name != name))
                throw new FrogPackageException($"'{name}' is not among the dependencies.", "See: frog list");
        }
        return await Install(update: _args.Positionals.ToArray(), verb: "update", project);
    }

    // ───────────────────────────── list / search ─────────────────────────────

    private int List()
    {
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        FletDependencyLock? packageLock = project.ReadLock();
        string root = project.Package.Name is null
            ? Path.GetFileName(project.Directory)
            : $"{project.Package.Name} {project.Package.Version}";
        _out.Line(_out.Bold(root));
        if (project.Manifest.Dependencies.Count == 0)
        {
            _out.Line(_out.Dim("  (no dependencies — add one with frog add <package>)"));
            return 0;
        }
        if (packageLock is null || !packageLock.MatchesManifest(project.Manifest.Dependencies))
        {
            foreach (FletProjectDependency dependency in project.Manifest.Dependencies)
                _out.Line($"  {dependency.Name} {_out.Dim(dependency.Range.Text)}");
            Warn("frog.lock is out of date: run frog install.");
            return 0;
        }

        HashSet<string> shown = new(StringComparer.Ordinal);
        List<FletLockedLibrary> roots = project.Manifest.Dependencies
            .Select(dependency => packageLock.Find(dependency.Name)!)
            .OrderBy(package => package.Name, StringComparer.Ordinal)
            .ToList();
        for (int index = 0; index < roots.Count; index++)
            Print(roots[index], "", index == roots.Count - 1);

        int indirect = packageLock.Packages.Count - roots.Count;
        _out.Line(_out.Dim($"{FrogFormat.Count(roots.Count, "direct dependency", "direct dependencies")}" +
            (indirect > 0 ? $", {indirect} indirect" : "")));
        return 0;

        void Print(FletLockedLibrary package, string prefix, bool last)
        {
            string branch = last ? "└── " : "├── ";
            bool installed = File.Exists(Path.Combine(FletPackageLayout.PackageDirectory(project.Directory, package.Name),
                FletProjectManifest.DefaultFileName));
            string label = package.Name + " " + _out.Dim(package.Version) +
                (installed ? "" : " " + _out.Yellow("(not installed)"));
            if (!shown.Add(package.Name))
            {
                _out.Line(prefix + _out.Dim(branch) + label + _out.Dim(" (listed above)"));
                return;
            }
            _out.Line(prefix + _out.Dim(branch) + label);
            string childPrefix = prefix + _out.Dim(last ? "    " : "│   ");
            List<FletLockedLibrary> children = package.Dependencies.Keys.Order(StringComparer.Ordinal)
                .Select(name => packageLock.Find(name)!).ToList();
            for (int index = 0; index < children.Count; index++)
                Print(children[index], childPrefix, index == children.Count - 1);
        }
    }

    private async Task<int> Search()
    {
        string query = string.Join(' ', _args.Positionals);
        string? projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory);
        FrogProject? project = projectRoot is null ? null : TryLoad(projectRoot);
        using RegistryScope scope = new(OpenRegistry(project));
        IReadOnlyList<FrogSearchHit> hits = await scope.Registry.SearchAsync(query);
        if (hits.Count == 0)
        {
            _out.Line(query.Length == 0
                ? $"The registry {DisplayRegistry(scope.Registry)} is empty so far."
                : $"No package matches '{query}' in {DisplayRegistry(scope.Registry)}.");
            if (_out.Interactive)
                _out.Line(_out.Dim("  Publish yours: frog publish"));
            return 0;
        }

        int nameWidth = Math.Min(28, hits.Max(hit => hit.Name.Length));
        int versionWidth = Math.Min(16, hits.Max(hit => hit.Version.Length));
        int descriptionWidth = Math.Max(16, _out.Width - nameWidth - versionWidth - 8);
        foreach (FrogSearchHit hit in hits)
        {
            string description = Terminal.Truncate(hit.Description ?? "", descriptionWidth);
            _out.Line("  " + Terminal.PadVisible(_out.Bold(_out.Green(hit.Name)), nameWidth) + "  " +
                Terminal.PadVisible(_out.Dim(hit.Version), versionWidth) + "  " + description);
        }
        if (_out.Interactive)
        {
            _out.Line(_out.Dim($"  {FrogFormat.Count(hits.Count, "result", "results")} · {DisplayRegistry(scope.Registry)}" +
                " · add one with frog add <package>"));
        }
        return 0;
    }

    private static FrogProject? TryLoad(string directory)
    {
        try
        {
            return FrogProject.LoadExact(directory);
        }
        catch (FrogPackageException)
        {
            return null;
        }
    }

    // ───────────────────────────── publish ─────────────────────────────

    private async Task<int> Publish()
    {
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        FrogPublisher.FrogPackPreview preview;
        using (RiverLoader loader = new(_out, "Checking"))
        {
            loader.Report(0.1, "Checking", project.Package.Name ?? "");
            CheckCompiles(project);
            loader.Report(0.4, "Packing", project.Package.Name ?? "");
            preview = FrogPublisher.Pack(project);
            if (_args.Flag("dry-run"))
            {
                loader.Complete(success: true);
                List<string> lines =
                [
                    _out.Dim($"{FrogFormat.Count(preview.Files.Count, "file", "files")} · " +
                             $"{FrogFormat.Bytes(preview.Archive.LongLength)} · {preview.Integrity[..19]}…"),
                    .. preview.Files.Select(file => "  " + file)
                ];
                Succeed($"Ready to publish {preview.Name} {preview.Version} (dry run)", lines);
                foreach (string warning in preview.Warnings)
                    Warn(warning);
                return 0;
            }

            using RegistryScope scope = new(OpenRegistry(project));
            loader.Report(0.6, "Uploading", DisplayRegistry(scope.Registry));
            FrogPublishedVersion published = await FrogPublisher.PublishAsync(preview, scope.Registry, Token());
            loader.Complete(success: true);
            Succeed($"Published {preview.Name} {published.Version}",
            [
                "to " + DisplayRegistry(scope.Registry),
                _out.Dim($"{FrogFormat.Count(preview.Files.Count, "file", "files")} · " +
                         $"{FrogFormat.Bytes(preview.Archive.LongLength)} · {published.Integrity[..19]}…"),
                _out.Dim("To use it: ") + Code($"frog add {preview.Name}"),
            ]);
        }
        foreach (string warning in preview.Warnings)
            Warn(warning);
        return 0;
    }

    /// <summary>Compiles the package's root module so a broken library is never published.</summary>
    private void CheckCompiles(FrogProject project)
    {
        string? name = project.Package.Name;
        if (name is null)
            return;
        string entry = Path.Combine(project.Directory, name + ".flet");
        if (!File.Exists(entry))
            return;
        FletCompilationResult compilation = Compile(entry, Console.Out);
        if (!compilation.IsSuccess)
        {
            throw new FrogPackageException($"{name}.flet does not compile; nothing was published:\n" +
                string.Join("\n", compilation.Diagnostics.Take(8).Select(diagnostic => "  " + diagnostic)),
                "Fix these errors, then run frog publish again.");
        }
    }

    private static FletCompilationResult Compile(string entry, TextWriter output)
    {
        string source = File.ReadAllText(entry, Encoding.UTF8);
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(output, null, http);
        return FletCompilation.Create(source, entry).Compile(host);
    }

    /// <summary>
    /// The host every frog command compiles and runs with: the standard library, the <c>http</c> module
    /// (a file opts in with <c>include http;</c>), and native libraries allowed — the project still has to
    /// list each one with a <c>native</c> line — with the files installed packages ship for this platform
    /// mapped to their logical names.
    /// </summary>
    private static FletHost CreateHost(TextWriter output, IReadOnlyList<FletNativeLibrary>? packageLibraries,
        HttpFletModule http) =>
        new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(http)
            .AllowNativeLibraries(options =>
            {
                foreach (FletNativeLibrary library in packageLibraries ?? [])
                {
                    if (library.Platform == FletNativeLibrary.CurrentPlatform && File.Exists(library.Path))
                        options.Map(library.Name, library.Path);
                }
            })
            .Build();
}

/// <summary>Disposes HTTP registries at the end of a command.</summary>
internal readonly struct RegistryScope(IFrogRegistry registry) : IDisposable
{
    public IFrogRegistry Registry { get; } = registry;

    public void Dispose() => (Registry as IDisposable)?.Dispose();
}
