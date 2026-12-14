using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Fory;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.Packages.Projects;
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
    private int _checkedExamples;

    public async Task<int> RunAsync()
    {
        // What frog update --self moved aside on Windows (a running program can be renamed, not overwritten): only
        // beside an installed frog, never in the folder of the `dotnet` that runs a build.
        if (Environment.ProcessPath is { } self && Path.GetFileNameWithoutExtension(self).Equals("frog", StringComparison.OrdinalIgnoreCase) &&
            Path.GetDirectoryName(self) is { } selfFolder)
            FrogToolchain.CleanReplaced(selfFolder);

        // Load enabled extensions' contributed project settings at startup (warnings shown unless --json).
        IReadOnlyList<string> extensionWarnings = FrogExtensions.RefreshSchema();
        if (!_args.Flag("json"))
        {
            foreach (string warning in extensionWarnings)
                Warn($"extension: {warning}");
        }

        if (_args.Flag("version") && _args.Command is null)
        {
            _out.Line($"frog {FrogVersion.Text} · Froglet {FletLanguageVersion.Current.ToString(2)}");
            _out.Line(_out.Dim($"native runtime: {NativeRuntimeName}"));
            return 0;
        }

        // --page-reset=scoped (or FROGLET_PAGE_RESET=scoped): every MOSS sheet's page base resets only inside
        // [data-lf-root], as if each said `page scoped`, for a site that embeds a Froglet component.
        string? pageReset = _args.Value("page-reset") ?? Environment.GetEnvironmentVariable("FROGLET_PAGE_RESET");
        if (pageReset is not (null or "scoped" or "global" or "sheet"))
            throw new CliUsageException($"--page-reset '{pageReset}': scoped, global or sheet (each sheet says, the default).");
        PageReset = pageReset ?? "sheet";

        // --moss-classes=stable (or FROGLET_MOSS_CLASSES=stable): MOSS classes named by where a declaration is written,
        // not by its value, so an edited value changes the style sheet alone (a development build: FrogLight's --watch
        // then restyles the running page instead of reloading it). atomic, the default, is what a shipped site uses.
        string? mossClasses = _args.Value("moss-classes") ?? Environment.GetEnvironmentVariable("FROGLET_MOSS_CLASSES");
        if (mossClasses is not (null or "" or "atomic" or "stable"))
            throw new CliUsageException($"--moss-classes '{mossClasses}': atomic (the default) or stable (a development build).");
        MossClasses = string.IsNullOrEmpty(mossClasses) ? "atomic" : mossClasses;

        string? command = _args.Command;
        if (command is null || command is "help" || _args.Flag("help"))
            return Help(command is null or "help" ? _args.Positionals.FirstOrDefault() : command);

        return command switch
        {
            "new" => await New(),
            "init" => Init(),
            "config" or "project" => await Config(),
            "extension" or "ext" => await Extension(),
            "migrate" => await Migrate(),
            "check" => await Check(),
            "facts" => Facts(),
            "test" => await Test(),
            "examples" => Examples(),
            "explain" => Explain(),
            "fmt" or "format" => Format(),
            "add" => await Add(),
            "remove" or "rm" => await Remove(),
            "install" or "i" => await InstallCommand(),
            // Outside a project, with nothing named, there are no dependencies to update: frog itself is meant.
            "update" or "up" => _args.Flag("self") || (_args.Positionals.Count == 0 && TryLoadProject() is null)
                ? await UpdateSelf()
                : await Update(),
            "setup" => await Setup(),
            "doctor" => await Doctor(),
            "publish" => await Publish(),
            "search" => await Search(),
            "info" or "show" => await Info(),
            "list" or "ls" => List(),
            "run" => await RunProject(),
            "build" => await Build(),
            "registry" => await RegistryCommand(),
            "showcase" => Showcase(),
            "mcp" => await Mcp(),
            "ai" => await Ai(),
            "debug" => Debug(),
            "trace" => Trace(),
            "diagnose" => await Diagnose(),
            "doc" => Doc(),
            "api" => await Api(),
            "bundled" => BundledCommand(),
            "key" => await Key(),
            "yank" => await Yank(),
            "login" => Login(),
            "logout" => Logout(),
            "bind" => await Bind(),
            "lower" => Lower(),
            "tier" => Tier(),
            "python" => PythonCommand(),
            "java" => JavaCommand(),
            // `frog tools …` reads as people say it (`frog tools install hyla`).
            "tool" or "tools" => await Tool(),
            "x" => await X(),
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
        "new", "init", "config", "extension", "migrate", "run", "build", "check", "facts", "test", "examples", "explain", "bind", "add", "remove", "install", "update", "publish",
        "search", "info", "list", "registry", "login", "logout", "mcp", "ai", "debug", "trace", "diagnose", "doc", "api", "bundled", "key", "yank", "setup", "doctor",
        "help", "lower", "tier", "python", "java", "tool", "x"
    ];

    public static bool IsCommand(string name) => Commands.Contains(name) || name is "fmt" or "format" or "project" or "ext" or "tools";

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
        if (TryWriteJsonRefusal(title, hint))
            return;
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
    /// <c>registry</c> line, then the <c>registry</c> of <c>~/.frog/config</c> (which the installers and
    /// <c>frog setup</c> write), then the user's local folder registry.
    /// </summary>
    private IFrogRegistry OpenRegistry(FrogProject? project)
    {
        string? flag = _registryFlagNamedSource ? null : _args.Value("registry");
        if (flag is not null)
        {
            // --registry work: a registry the project names, at the address the project gives it.
            if (project?.Package.Registries.TryGetValue(flag, out string? named) == true)
                return FrogRegistries.Open(named!, project.Directory, Tokens, Warn);
            return FrogRegistries.Open(flag, null, Tokens, Warn);
        }
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        if (!string.IsNullOrWhiteSpace(environment))
            return FrogRegistries.Open(environment, null, Tokens, Warn);
        if (project?.Package.Registry is { } pinned)
            return FrogRegistries.Open(pinned, project.Directory, Tokens, Warn);
        if (FrogUserConfig.Load().Registry is { } configured)
            return FrogRegistries.Open(configured, null, Tokens, Warn);
        return FrogRegistries.Open(FrogPaths.DefaultRegistry);
    }

    /// <summary>
    /// Which token goes where (<see cref="FrogTokenSource"/>): <c>--token</c> and <c>FROG_TOKEN</c> only to the registry the
    /// user named by address (<c>--registry &lt;url&gt;</c>, else <c>FROG_REGISTRY</c>); every other registry only the
    /// token <c>frog login</c> stored for its exact address. A name a project declares is not the user naming an address.
    /// </summary>
    private FrogTokenSource Tokens => _tokens ??= new FrogTokenSource(
        UserRegistryAddress(),
        _args.Value("token"),
        Environment.GetEnvironmentVariable("FROG_TOKEN"),
        () => FrogCredentials.Load());

    private FrogTokenSource? _tokens;

    private string? UserRegistryAddress()
    {
        string? flag = _args.Value("registry");
        if (flag is not null)
            return FrogRegistryAddress.IsHttp(flag) ? flag : null;
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        return string.IsNullOrWhiteSpace(environment) ? null : environment;
    }

    /// <summary>The token to give <paramref name="target"/> for a write (publish, yank, keys).</summary>
    private string? Token(IFrogRegistry target)
    {
        Tokens.CheckExplicitTarget(target.Location);
        return FrogRegistryAddress.IsHttp(target.Location) ? Tokens.TokenFor(target.Location) : null;
    }

    private static string DisplayRegistry(IFrogRegistry registry) => FrogPaths.Display(registry.Location);

    // ───────────────────────────── install / add / remove / update ─────────────────────────────

    private async Task<int> Install(IReadOnlyCollection<string>? update, string verb, FrogProject? project = null,
        string? title = null, IReadOnlyList<string>? headline = null, IReadOnlyCollection<string>? adding = null,
        IReadOnlyDictionary<string, string>? exact = null, bool allowNew = false)
    {
        IReadOnlyCollection<string> allowed = AllowedCapabilities();
        CheckNativeFlags();
        project ??= LoadProject(Environment.CurrentDirectory);
        using RegistryScope scope = new(OpenRegistry(project));
        using GitScope git = new(this);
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
                Progress = new InstallProgress(loader),
                Cooldown = allowNew || _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(scope.Registry),
                AllowedCapabilities = allowed,
                Adding = adding ?? [],
                Exact = exact,
                Native = NativeOptions(loader),
                Git = GitFetcher,
                OpenRegistry = address => FrogRegistries.Open(address, project.Directory, Tokens, Warn),
                AllowSignerChange = _args.Flag("allow-signer-change"),
                ConfirmCapabilities = CanAsk
                    ? requests =>
                    {
                        loader.Complete(success: false);
                        return AskCapabilities(requests);
                    }
                    : null,
                ConfirmAiSkills = CanAsk
                    ? changes =>
                    {
                        loader.Complete(success: false);
                        return AskAiSkillChanges(changes);
                    }
                    : null
            });
            loader.Complete(success: true);
        }
        // The project's tools (tools { … }), each locked apart in frog.lock.
        IReadOnlyList<string> toolLines = await InstallProjectTools(project, scope.Registry);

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
        foreach (FrogCapabilityGrant grant in report.Granted)
        {
            lines.Add(_out.Cyan(_out.Interactive ? "◆ " : "granted: ") + $"{grant.Name} {_out.Dim(grant.Version)} may use " +
                string.Join(", ", grant.Added.Select(capability => _out.Bold(capability) + " " +
                    _out.Dim("(" + FletCapabilities.Describe(capability) + ")"))));
        }
        lines.AddRange(NativeLines(report));
        lines.AddRange(toolLines);
        lines.AddRange(PackLines(report));
        // Where repackaged code comes from, for every package this install added or changed.
        foreach (FrogInstallChange change in report.Changes.Where(change => change.To is not null))
        {
            if (Provenance(project, change.Name) is { } provenance)
                lines.Add(_out.Dim($"  {change.Name}: {provenance}"));
        }

        Succeed(title ?? (report.Changes.Count == 0 && verb == "install" ? "Already up to date" : verb switch
        {
            "update" => "Updated",
            _ => "Installed"
        }), lines);
        foreach (string notice in report.Notices)
            Warn(notice);
        foreach (FrogHeldBackVersion held in report.HeldBack)
        {
            _out.Line("  " + _out.Dim($"{held.Name} {held.Version} is held back for {FrogFormat.Age(held.Remaining)} more " +
                $"(published {FrogFormat.Age(held.Age)} ago); take it now with ") +
                Code($"frog update {held.Name}@{held.Version}"));
        }
        foreach (FrogForbiddenVersion kept in report.KeptBack)
            _out.Line("  " + _out.Dim(kept.Describe()));
        foreach (string warning in report.Warnings)
            Warn(warning);
        return 0;
    }

    /// <summary>Whether frog may ask a question: a real terminal on both ends.</summary>
    private bool CanAsk => _out.Interactive && !Console.IsInputRedirected;

    /// <summary>The capabilities <c>--allow-capability</c> allows (repeatable, or comma-separated).</summary>
    private HashSet<string> AllowedCapabilities()
    {
        HashSet<string> allowed = new(StringComparer.Ordinal);
        foreach ((string name, string value) in _args.Repeated)
        {
            if (name != "allow-capability")
                continue;
            foreach (string capability in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!FletCapabilities.IsKnown(capability))
                {
                    throw new CliUsageException(
                        $"unknown capability '{capability}' for --allow-capability; expected one of {string.Join(", ", FletCapabilities.All)}.");
                }
                allowed.Add(capability);
            }
        }
        return allowed;
    }

    /// <summary>Asks on the terminal whether to grant new capabilities; no is the default.</summary>
    private bool AskCapabilities(IReadOnlyList<FrogCapabilityRequest> requests)
    {
        Console.Out.Flush();
        _out.Error();
        _out.Error("  " + _out.Yellow("⚠ ") + _out.Bold(requests.Count == 1
            ? "A package would reach more than frog.lock grants it"
            : "Packages would reach more than frog.lock grants them"));
        foreach (FrogCapabilityRequest request in requests)
            _out.Error("    • " + request.Describe());
        _out.Error(_out.Dim("    A version that suddenly wants more is how a taken-over package starts."));
        _out.Error();
        Console.Error.Write("  Grant " + (requests.Count == 1 ? "it" : "them") + "? " + _out.Dim("[y/N] "));
        string? answer = Console.ReadLine()?.Trim();
        bool yes = answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
        _out.Error(_out.Dim(yes ? "  ↳ granted" : "  ↳ not granted"));
        return yes;
    }

    private async Task<int> Add()
    {
        if (_args.Positionals.Count == 0)
            throw new CliUsageException("name at least one package: frog add json  (or json@^1.2)");
        // A package that ships with Froglet is explained, not added (Docs/DESIGN-BUNDLED-PACKAGES.md §4.4).
        IReadOnlyList<string> specs = ExplainBundledAdds(_args.Positionals);
        if (specs.Count == 0)
            return 0;
        _ = AllowedCapabilities();

        FrogProject project = LoadProject(Environment.CurrentDirectory);
        string original = project.ManifestText;
        string text = original;
        List<string> added = [];
        List<string> names = [];
        List<string> headline = [];
        bool allowNew = _args.Flag("allow-new");
        // frog add acme --registry work: from the registry the project names 'work', written into the dependency.
        string? namedRegistry = _args.Value("registry") is { } flag && project.Package.Registries.ContainsKey(flag) ? flag : null;
        using GitScope git = new(this);
        using (RegistryScope scope = new(OpenRegistry(project)))
        {
            TimeSpan cooldown = allowNew ? TimeSpan.Zero : FrogCooldown.For(scope.Registry);
            foreach (string spec in specs)
            {
                if (IsFolderSpec(spec))
                {
                    // A folder on this machine, read in place: its manifest says the package's name.
                    (string folderName, string relative) = FolderPackage(project, spec);
                    text = FrogManifestEditor.SetDependency(text, folderName, null, null, relative);
                    added.Add($"{folderName} ({relative})");
                    names.Add(folderName);
                    continue;
                }
                if (FletGitSource.LooksLikeGit(spec))
                {
                    // Git-first: the package names itself in its manifest, at the tag asked for.
                    string gitName = await GitPackageName(spec);
                    if (gitName == project.Package.Name)
                        throw new FrogPackageException($"Project '{gitName}' cannot depend on itself.");
                    // TryParse sets error whenever it returns false, and source whenever it returns true.
                    if (!FletGitSource.TryParse(spec, out FletGitSource? source, out string? error))
                        throw new CliUsageException(error!);
                    text = FrogManifestEditor.SetDependency(text, gitName, source!.Spec);
                    added.Add($"{gitName} {source.Spec}");
                    names.Add(gitName);
                    continue;
                }
                (string name, string? range) = ParseSpec(spec);
                // A name that moved to owner.name (paged_map → frogengine.paged_map) is added under its new name.
                FrogPackageIndex? found = await scope.Registry.GetIndexAsync(name);
                if (found?.MovedTo is { } movedTo)
                {
                    headline.Add(_out.Dim($"'{name}' is an old name of '{movedTo}': added as {movedTo}."));
                    name = movedTo;
                    found = await scope.Registry.GetIndexAsync(name);
                }
                if (name == project.Package.Name)
                    throw new FrogPackageException($"Project '{name}' cannot depend on itself.");
                FletProjectForbids forbids = project.Manifest.Forbids;
                if (forbids.Package(name) is { } nameForbid)
                    throw new FrogForbiddenException(name, nameForbid, ["your project", name]);
                if (range is null)
                {
                    FrogPackageIndex? index = found ?? throw new FrogResolutionException(
                        $"Package '{name}' does not exist in the registry {DisplayRegistry(scope.Registry)}.", null,
                        "Search for it: frog search " + name);
                    if (index.Latest is null)
                        throw new FrogPackageException($"'{name}' has no published version.");
                    // Start from the newest version the project's forbid lines allow; refuse when none is.
                    FrogPackageIndex allowed = index with
                    {
                        Versions = index.Versions.Where(version => forbids.FirstCapability(version.RequiredCapabilities) is null).ToArray()
                    };
                    if (allowed.Latest is null)
                    {
                        throw new FrogForbiddenException(name, forbids.FirstCapability(index.Latest.RequiredCapabilities)!,
                            ["your project", name]);
                    }
                    if (allowed.Latest.Version != index.Latest.Version)
                    {
                        headline.Add(_out.Dim($"{name} {index.Latest.Version} needs " +
                            $"'{forbids.FirstCapability(index.Latest.RequiredCapabilities)?.Name}', which this project " +
                            $"forbids: started from {allowed.Latest.Version}."));
                    }
                    index = allowed;
                    (FrogPublishedVersion? usable, IReadOnlyList<FrogHeldBackVersion> held) =
                        FrogCooldown.Latest(index, cooldown, DateTimeOffset.UtcNow);
                    if (usable is null && held.Count > 0)
                    {
                        // Every release is younger than the cooldown: a brand-new package, or only new versions.
                        FrogHeldBackVersion newest = held[0];
                        string why = $"Every version of '{name}' was published less than {FrogFormat.Age(FrogCooldown.Default)} " +
                            $"ago (the newest, {newest.Version}, {FrogFormat.Age(newest.Age)} ago).";
                        if (!CanAsk || !AskYoung(why, name, newest.Version))
                        {
                            throw new FrogPackageException(why + "\nfrog waits before using a new version, so that one " +
                                "published from a hijacked account can be caught and yanked first.",
                                $"Name it to take it now: frog add {name}@{newest.Version} (or pass --allow-new).");
                        }
                        allowNew = true;
                        usable = index.Find(newest.Version);
                    }
                    FrogPublishedVersion chosen = usable ?? index.Latest;
                    range = "^" + chosen.Version;
                    if (usable is not null && held.Count > 0)
                    {
                        headline.Add(_out.Dim($"{name} {held[0].Version} is newer but only {FrogFormat.Age(held[0].Age)} old: " +
                            $"started from {chosen.Version}. ") + Code($"frog add {name}@{held[0].Version}") + _out.Dim(" takes it."));
                    }
                }
                text = FrogManifestEditor.SetDependency(text, name, range, namedRegistry, null);
                added.Add(namedRegistry is null ? $"{name} {range}" : $"{name} {range} from {namedRegistry}");
                names.Add(name);
            }
        }

        // The install takes every other package from the project's own registry, not from the one named for this add.
        _registryFlagNamedSource = namedRegistry is not null;
        project = project.WithManifestText(text);
        int status;
        try
        {
            status = await Install(update: null, verb: "add", project,
                title: "Added " + string.Join(", ", added), headline: headline, adding: names, allowNew: allowNew);
        }
        catch
        {
            // The manifest change and the install succeed or fail together.
            await File.WriteAllTextAsync(project.ManifestPath, original, new UTF8Encoding(false));
            throw;
        }
        if (status == 0)
            await OfferLibrarySyntax(names);
        return status;
    }

    private bool _registryFlagNamedSource;

    /// <summary>Whether an argument of <c>frog add</c> is a folder rather than a package name or a Git source.</summary>
    private static bool IsFolderSpec(string spec) =>
        !FletGitSource.LooksLikeGit(spec) &&
        (spec.StartsWith('.') || spec.StartsWith('~') || spec.Contains('/') || spec.Contains('\\') || Path.IsPathRooted(spec));

    /// <summary>The package a folder holds and the folder relative to the project, as the manifest records it.</summary>
    private static (string Name, string Relative) FolderPackage(FrogProject project, string spec)
    {
        string full = Path.GetFullPath(spec.StartsWith('~') ? Path.Combine(FrogPaths.UserHome, spec.TrimStart('~', '/', '\\')) : spec);
        if (!Directory.Exists(full) || !FletProjectManifest.ExistsIn(full))
        {
            throw new FrogPackageException($"{spec} is not a folder with a {FletProjectManifest.DefaultFileName}.",
                "Give the folder of a Froglet library: frog add ../mylib");
        }
        string manifestPath = FletProjectManifest.PathIn(full);
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath);
        string? name = result.Manifest?.Package.Name;
        if (!result.IsSuccess || name is null)
            throw new FrogPackageException($"{spec} holds no library: its {FletProjectManifest.DefaultFileName} declares no valid name.");
        if (name == project.Package.Name ||
            string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(project.Directory),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new FrogPackageException($"Project '{name}' cannot depend on itself.");
        string relative = Path.GetRelativePath(project.Directory, full).Replace('\\', '/');
        return (name, relative);
    }

    /// <summary>
    /// What each pack this install added or changed brings (Docs/DESIGN-PACKS.md §7): its packages with their
    /// version, owner, signer and capabilities, then what they may use together, so a pack is never a blind trust.
    /// </summary>
    private List<string> PackLines(FrogInstallReport report)
    {
        List<string> lines = [];
        HashSet<string> changed = [.. report.Changes.Where(change => change.To is not null).Select(change => change.Name)];
        foreach (FletLockedLibrary pack in report.Lock.Packages.Where(package => package.IsPack && changed.Contains(package.Name)))
        {
            lines.Add($"{_out.Bold(pack.Name)} brings {FrogFormat.Count(pack.Dependencies.Count, "package", "packages")}:");
            foreach ((string name, string version) in pack.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                FletLockedLibrary? member = report.Lock.Find(name);
                string owner = name.Contains('.') ? name[..name.IndexOf('.')] : name;
                string capabilities = member is null || member.IsPack ? "" :
                    member.GrantedCapabilities.Count == 0 ? " · no capability" : " · " + string.Join(", ", member.GrantedCapabilities);
                string signer = member?.Signer is { } key ? " · signed " + key : " · unsigned";
                lines.Add("  " + name + " " + _out.Dim(version + " · " + owner + (member?.IsPack == true ? " · a pack" : "") +
                    capabilities + signer));
            }
            IReadOnlyList<string> union = FletCapabilities.Normalize(FrogPackRules.Closure(report.Lock, pack)
                .SelectMany(brought => brought.Package.GrantedCapabilities));
            lines.Add(_out.Dim("  together they may use " + (union.Count == 0 ? "no capability" : string.Join(", ", union))));
        }
        return lines;
    }

    /// <summary>Asks whether to take a version younger than the cooldown; no is the default.</summary>
    private bool AskYoung(string why, string name, string version)
    {
        Console.Out.Flush();
        _out.Error();
        _out.Error("  " + _out.Yellow("⚠ ") + why);
        Console.Error.Write($"  Add {name} {version} anyway? " + _out.Dim("[y/N] "));
        string? answer = Console.ReadLine()?.Trim();
        return answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
    }

    private static (string Name, string? Range) ParseSpec(string spec)
    {
        int at = spec.IndexOf('@');
        string name = at < 0 ? spec : spec[..at];
        string? range = at < 0 ? null : spec[(at + 1)..];
        if (!FletPackageMetadata.IsValidName(name))
        {
            throw new CliUsageException(FletPackageNaming.Refusal(name) ??
                $"'{name}' is not a valid package name: owner.name, each part lowercase letters, digits and _, starting with a letter.");
        }
        if (range is not null && !FletVersionRange.TryParse(range, out _, out string? error))
            throw new CliUsageException($"invalid version range for {name}: {error}");
        return (name, range);
    }

    private async Task<int> Remove()
    {
        if (_args.Positionals.Count == 0)
            throw new CliUsageException("name the package to remove: frog remove json");
        FrogProject project = LoadProject(Environment.CurrentDirectory);
        string original = project.ManifestText;
        string text = original;
        foreach (string name in _args.Positionals)
        {
            RefuseBundledRemove(name);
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
            await File.WriteAllTextAsync(project.ManifestPath, original, new UTF8Encoding(false));
            throw;
        }
    }

    private async Task<int> Update()
    {
        _ = AllowedCapabilities();
        FrogProject project = LoadProject(Environment.CurrentDirectory);
        FletDependencyLock? current = project.ReadLock();
        List<string> names = [];
        Dictionary<string, string> exact = new(StringComparer.Ordinal);
        foreach (string spec in _args.Positionals)
        {
            // json@1.4.0 names one exact version: the update takes it (if every range allows it), cooldown or not.
            int at = spec.IndexOf('@');
            string name = at < 0 ? spec : spec[..at];
            if (at >= 0)
            {
                string version = spec[(at + 1)..];
                if (!FletPackageMetadata.TryParseVersion(version, out FletSemanticVersion parsed))
                    throw new CliUsageException($"'{version}' is not an exact version: frog update {name}@1.4.0");
                exact[name] = parsed.ToString();
            }
            if (current?.Find(name) is null && project.Manifest.Dependencies.All(dependency => dependency.Name != name))
                throw new FrogPackageException($"'{name}' is not among the dependencies.", "See: frog list");
            names.Add(name);
        }
        int code = await Install(update: names, verb: "update", project, exact: exact);
        if (code == 0 && project.Package.IsPack)
        {
            // In a pack's own folder: which members have moved past the ranges the pack gives them.
            using RegistryScope scope = new(OpenRegistry(project));
            Dictionary<string, string> members = project.Manifest.Dependencies
                .ToDictionary(dependency => dependency.Name, dependency => dependency.Requirement, StringComparer.Ordinal);
            foreach (FrogPackRules.Outdated outdated in await FrogPackRules.OutsideRangesAsync(members, scope.Registry))
            {
                Warn($"{outdated.Name} {outdated.Newest} is out, outside {outdated.Range}: write " +
                     $"{outdated.Name} = \"^{outdated.Newest}\" in packages {{ }} (a {outdated.Bump.ToString().ToLowerInvariant()} " +
                     "change for the pack's users).");
            }
        }
        return code;
    }

    // ───────────────────────────── list / search ─────────────────────────────

    private int List()
    {
        FrogProject project = LoadProject(Environment.CurrentDirectory);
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
        if (packageLock is null || !packageLock.MatchesManifest(project.Manifest.Package))
        {
            foreach (FletProjectDependency dependency in project.Manifest.Dependencies)
                _out.Line($"  {dependency.Name} {_out.Dim(dependency.Requirement)}");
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
                (package.IsPack ? " " + _out.Dim("(pack)") : "") +
                (package.GrantedCapabilities.Count == 0 ? "" : " " + _out.Cyan("[" + string.Join(" ", package.GrantedCapabilities) + "]")) +
                (installed ? "" : " " + _out.Yellow("(not installed)"));
            if (!shown.Add(package.Name))
            {
                _out.Line(prefix + _out.Dim(branch) + label + _out.Dim(" (listed above)"));
                return;
            }
            _out.Line(prefix + _out.Dim(branch) + label);
            string childPrefix = prefix + _out.Dim(last ? "    " : "│   ");
            if (Provenance(project, package.Name) is { } provenance)
                _out.Line(childPrefix + _out.Dim(provenance));
            List<FletLockedLibrary> children = package.Dependencies.Keys.Order(StringComparer.Ordinal)
                .Select(name => packageLock.Find(name)!).ToList();
            for (int index = 0; index < children.Count; index++)
                Print(children[index], childPrefix, index == children.Count - 1);
        }
    }

    private async Task<int> Search()
    {
        string query = string.Join(' ', _args.Positionals);
        if (_args.Flag("json"))
            return await SearchJson(query);
        int bundled = PrintBundledMatches(query);
        string? projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory);
        FrogProject? project = projectRoot is null ? null : TryLoad(projectRoot);
        using RegistryScope scope = new(OpenRegistry(project));
        IReadOnlyList<FrogSearchHit> hits = await scope.Registry.SearchAsync(query);
        // A project's forbid lines hide what it could not add, unless --all asks to see everything.
        FrogSearchFilter.Result? filtered = null;
        if (project is not null && !project.Manifest.Forbids.IsEmpty && !_args.Flag("all"))
        {
            filtered = await FrogSearchFilter.ApplyAsync(hits, project.Manifest.Forbids, scope.Registry);
            hits = filtered.Shown;
        }
        if (filtered is { Hidden.Count: > 0 })
        {
            _out.Line(_out.Dim($"  {FrogFormat.Count(filtered.Hidden.Count, "package is", "packages are")} hidden by this " +
                "project's forbid lines (frog search --all shows them):"));
            foreach (FrogSearchFilter.HiddenHit hidden in filtered.Hidden)
                _out.Line(_out.Dim($"    {hidden.Name}: {hidden.Reason}"));
        }
        if (hits.Count == 0)
        {
            if (bundled > 0)
                return 0;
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
            // A package that provides commands says which, and what they may use: frog tool install puts them in a shell.
            if (hit.Commands is { Count: > 0 } commands)
            {
                _out.Line("  " + new string(' ', nameWidth + versionWidth + 4) + _out.Cyan("commands: " + string.Join(", ", commands)) +
                    (hit.Capabilities is { Count: > 0 } capabilities ? _out.Dim(" · may use " + string.Join(", ", capabilities)) : ""));
            }
        }
        if (_out.Interactive)
        {
            _out.Line(_out.Dim($"  {FrogFormat.Count(hits.Count, "result", "results")} · {DisplayRegistry(scope.Registry)}" +
                " · add one with frog add <package>"));
        }
        return 0;
    }

    private FrogProject? TryLoad(string directory)
    {
        try
        {
            return LoadProjectExact(directory);
        }
        catch (FrogPackageException)
        {
            return null;
        }
    }

    // ───────────────────────────── publish ─────────────────────────────

    private async Task<int> Publish()
    {
        FrogProject project = LoadProject(Environment.CurrentDirectory);
        FrogPublisher.FrogPackPreview preview;
        using (RiverLoader loader = new(_out, "Checking"))
        {
            loader.Report(0.1, "Checking", project.Package.Name ?? "");
            CheckCompiles(project);
            loader.Report(0.4, "Packing", project.Package.Name ?? "");
            preview = FrogPublisher.Pack(project);
            loader.Report(0.5, "Running the examples", project.Package.Name ?? "");
            int examples = CheckRunnableExamples(project, preview);
            _checkedExamples = examples;
            // A pack: what it brings is checked against the registry it goes to, exactly as the registry will.
            List<string> packLines = [];
            string? bumpWarning = null;
            if (project.Package.IsPack)
            {
                loader.Report(0.55, "Resolving the pack's packages", project.Package.Name ?? "");
                using RegistryScope packScope = new(OpenRegistry(project));
                (packLines, bumpWarning) = await CheckPack(preview, packScope.Registry);
            }
            // The commit and tag it is published from, when the manifest names its repository (Docs/PACKAGES.md).
            FrogGitSourceProbeResult source = project.Package.Repository is null || _args.Flag("no-source")
                ? new(null, null)
                : await FrogGitSourceProbe.ReadAsync(project.Directory, preview.Version);
            if (_args.Flag("dry-run"))
            {
                loader.Complete(success: true);
                List<string> lines =
                [
                    .. packLines,
                    _out.Dim($"{FrogFormat.Count(preview.Files.Count, "file", "files")} · " +
                             $"{FrogFormat.Bytes(preview.Archive.LongLength)} · {preview.Integrity[..19]}…"),
                    _out.Dim(examples > 0 ? $"{FrogFormat.Count(examples, "runnable example", "runnable examples")} checked" : "no runnable example"),
                    .. SourceLines(source),
                    .. AiSkillLines(preview.AiSkills),
                    .. preview.Files.Select(file => "  " + file)
                ];
                Succeed($"Ready to publish {preview.Name} {preview.Version} (dry run)", lines);
                foreach (string warning in preview.Warnings.Append(bumpWarning).OfType<string>())
                    Warn(warning);
                return 0;
            }

            using RegistryScope scope = new(OpenRegistry(project));
            loader.Report(0.6, "Uploading", DisplayRegistry(scope.Registry));
            byte[]? signingKey = SigningKey();
            FrogPublishedVersion published = await FrogPublisher.PublishAsync(preview, scope.Registry, Token(scope.Registry), signingKey, source.Source);
            loader.Complete(success: true);
            Succeed($"Published {preview.Name} {published.Version}",
            [
                "to " + DisplayRegistry(scope.Registry),
                _out.Dim($"{FrogFormat.Count(preview.Files.Count, "file", "files")} · " +
                         $"{FrogFormat.Bytes(preview.Archive.LongLength)} · {published.Integrity[..19]}…"),
                published.Signature is { } signature ? _out.Dim("signed by " + signature.KeyId) : _out.Dim("unsigned (frog key generate)"),
                .. SourceLines(source),
                .. packLines,
                _checkedExamples > 0 ? _out.Dim($"{FrogFormat.Count(_checkedExamples, "runnable example", "runnable examples")} checked") : _out.Dim("no runnable example"),
                .. AiSkillLines(preview.AiSkills),
                _out.Dim("To use it: ") + Code($"frog add {preview.Name}"),
            ]);
            if (bumpWarning is not null)
                Warn(bumpWarning);
        }
        foreach (string warning in preview.Warnings)
            Warn(warning);
        return 0;
    }

    /// <summary>The commit and tag a publish records, or why it records none.</summary>
    private IEnumerable<string> SourceLines(FrogGitSourceProbeResult probe)
    {
        if (probe.Source is { } source)
            yield return _out.Dim("from " + (source.Tag is null ? "" : $"tag {source.Tag}, ") + $"commit {source.Commit?[..12]}");
        else if (probe.Note is { } note)
            yield return _out.Yellow(note);
    }

    /// <summary>One line per AI skill an archive carries, with what its review flagged.</summary>
    private IEnumerable<string> AiSkillLines(IReadOnlyList<FrogAiReviewedSkill> skills)
    {
        foreach (FrogAiReviewedSkill skill in skills)
        {
            yield return _out.Dim($"AI skill {skill.Skill.Name} ({skill.Skill.Origin})") +
                         (skill.Review.FlaggedCount > 0 ? _out.Yellow($" · {skill.Review.FlaggedCount} flagged, shown with it on the registry") : "");
            foreach (FrogAiFinding finding in skill.Review.Findings)
                yield return "  " + _out.Yellow(finding.Code) + _out.Dim($" line {finding.Line}: {finding.Why}");
        }
    }

    /// <summary>
    /// Checks a pack before it is sent (Docs/DESIGN-PACKS.md §5): its packages resolve on <paramref name="registry"/>,
    /// its capabilities line covers what they bring; and warns when its version bumps less than its changes need.
    /// Returns what it brings today, one line per package, and the warning about its version if there is one.
    /// </summary>
    private async Task<(List<string> Lines, string? BumpWarning)> CheckPack(FrogPublisher.FrogPackPreview preview, IFrogRegistry registry)
    {
        FrogPublishedVersion described = FrogFolderRegistry.Describe(preview.Archive, out string name);
        FrogResolution resolution = await FrogPackRules.CheckMembersAsync(name, described, registry);
        List<string> lines = [_out.Dim($"brings {FrogFormat.Count(described.Dependencies.Count, "package", "packages")} today:")];
        // Its packages first, then what they bring in turn (installed with them, imported only by them).
        foreach (FrogResolvedPackage package in resolution.Packages.OrderBy(package => !described.Dependencies.ContainsKey(package.Name)))
        {
            string capabilities = package.Published.DeclaredCapabilities.Count == 0
                ? ""
                : " [" + string.Join(", ", package.Published.DeclaredCapabilities) + "]";
            string through = described.Dependencies.ContainsKey(package.Name) ? "" : "through them: ";
            lines.Add(_out.Dim($"  {through}{package.Name} {package.Version}{capabilities}"));
        }
        FrogPublishedVersion? previous = (await registry.GetIndexAsync(name))?.Versions
            .Where(version => version.SemanticVersion.CompareTo(described.SemanticVersion) < 0)
            .MaxBy(version => version.SemanticVersion);
        return (lines, previous is null ? null : FrogPackRules.BumpWarning(previous, described));
    }

    /// <summary>Compiles the package's root module so a broken library is never published.</summary>
    private static void CheckCompiles(FrogProject project)
    {
        string? name = project.Package.Name;
        if (name is null)
            return;
        string entry = Path.Combine(project.Directory, name + ".flet");
        if (!File.Exists(entry))
            return;
        // As its users will compile it: held to the capabilities its manifest declares (FLET1736).
        FletCompilationResult compilation = Compile(entry, Console.Out, asPackage: true);
        if (!compilation.IsSuccess)
        {
            throw new FrogPackageException($"{name}.flet does not compile; nothing was published:\n" +
                string.Join("\n", compilation.Diagnostics.Take(8).Select(diagnostic => "  " + diagnostic)),
                "Fix these errors, then run frog publish again.");
        }
    }

    private static FletCompilationResult Compile(string entry, TextWriter output, bool asPackage = false)
    {
        string source = File.ReadAllText(entry, Encoding.UTF8);
        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = CreateHost(output, null, http);
        FletCompilation compilation = FletCompilation.Create(source, entry);
        return asPackage ? compilation.CompileAsPackage(host) : compilation.Compile(host);
    }

    /// <summary>
    /// The host every frog command compiles and runs with: the standard library, the <c>http</c> module
    /// (a file opts in with <c>include http;</c>), and native libraries allowed — the project still has to
    /// list each one with a <c>native</c> line — with the files installed packages ship for this platform
    /// mapped to their logical names. What a run may reach of the network, the files and the environment is
    /// <paramref name="grants"/>: nothing unless given (<see cref="GrantsOf"/> reads the project's lines).
    /// </summary>
    private static FletHost CreateHost(TextWriter output, IReadOnlyList<FletNativeLibrary>? packageLibraries,
        HttpFletModule http, string? platform = null, string? projectRoot = null, FletRuntimeGrants? grants = null,
        Froglet.StandardLibrary.Cli.StandardCliModule? cli = null, Action<FletHostBuilder>? configure = null)
    {
        FletHostBuilder builder = new();
        // What a caller adds: frog examples check, the runner's readLine().
        configure?.Invoke(builder);
        // include "tavern.dlg" as tavern;  — a file of a language declared as data (Docs/DESIGN-LANG-WORKBENCH.md).
        AddWorkbenchLanguages(builder, projectRoot);
        // The platform code is generated for (FROGLET_SPEC.md §15.4.2): --target, else the machine's. Every
        // compilation still checks each platform the project's 'platforms' line targets.
        if (platform is not null)
            builder.ForPlatform(platform);
        // LilyFrame's hosts read these capability lines (lilyframe-host/src/grants.rs); frog knows their names
        // (net, fs, fs-read and env the compiler knows itself: frog grants them at run time, FletRuntimeGrants).
        foreach (string capability in Froglet.ProjectSystem.FletDeviceCapabilities.LilyFrameHostCapabilities)
            builder.AddCapability(capability);
        // interop.jvm: Java's parameters, on the jvm target only (its module info says so; Docs/froglet/java.md).
        builder.AddModule(new Froglet.StandardLibrary.Jvm.InteropJvmModule());
        return builder
            .UseGrants(grants ?? FletRuntimeGrants.None)
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(http)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardCsvModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardDatasetModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardDotEnvModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardIniModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardKdlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardTomlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardXmlModule())
            .AddModule(new Froglet.StandardLibrary.Data.StandardYamlModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule())
            // std.process: the system's programs; a project requests it with 'capability process' (FLET4202).
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            // std.fs and std.env: files and variables, within the project's 'capability fs|fs-read|env' lines.
            .AddModule(new Froglet.StandardLibrary.Files.StandardFsModule())
            .AddModule(new Froglet.StandardLibrary.Files.StandardEnvModule())
            // std.cli: the arguments, standard error and input of a command-line program (frog tool, frog x).
            .AddModule(cli ?? new Froglet.StandardLibrary.Cli.StandardCliModule())
            // std.plugins: Froglet code loaded at run time (Docs/froglet/plugins.md), over these natives.
            .AddModule(new Froglet.StandardLibrary.Plugins.PluginHostModule())
            .AddForyModules()
            .AddSourceModuleProviders(SourceModuleProviders())
            .AllowNativeLibraries(options =>
            {
                foreach (FletNativeLibrary library in packageLibraries ?? [])
                {
                    if (library.Platform == FletNativeLibrary.CurrentPlatform && File.Exists(library.Path))
                        options.Map(library.Name, library.Path);
                }
                // extern "python3" of froglet.python, in a project whose project.pad says 'interop python'.
                AddPythonRuntime(options, projectRoot);
            })
            .Build();
    }

    /// <summary>
    /// The platform <c>--target</c> names (FROGLET_SPEC.md §15.4.2): a platform of §15.4.1, <c>native</c> for the
    /// machine's own, or null without the option.
    /// </summary>
    private string? TargetPlatform()
    {
        string? target = _args.Value("target");
        if (target is null)
            return null;
        if (target == "native")
            return FletPlatforms.DefaultFor(FletBuildTarget.Native);
        if (FletPlatforms.IsPlatform(target))
            return target;
        string? suggestion = FletPlatforms.Suggest(target);
        throw new CliUsageException(
            $"--target '{target}' is not a target: native, web, jvm, windows, macos, linux, android or ios" +
            (suggestion is not null && FletPlatforms.IsPlatform(suggestion) ? $" (did you mean '{suggestion}'?)." : "."));
    }
}

internal sealed partial class Cli
{
    /// <summary>The MOSS page base this run asks for: --page-reset (scoped, global), else what each sheet says.</summary>
    internal static string PageReset { get; private set; } = "sheet";

    /// <summary>How the MOSS classes are named: atomic (by declaration, the default) or stable (--moss-classes).</summary>
    internal static string MossClasses { get; private set; } = "atomic";

    /// <summary>
    /// The providers of the files a module includes by path: MOSS (<c>include "app.moss" as s;</c>) when frog was
    /// built with LilyFrame's MOSS compiler (Froglet.Moss; FROGLET_MOSS), none otherwise.
    /// </summary>
    internal static IReadOnlyList<IFletSourceModuleProvider> SourceModuleProviders() =>
#if FROGLET_MOSS
        [new Froglet.Moss.MossSourceModuleProvider
        {
            PageReset = PageReset switch
            {
                "scoped" => Froglet.Moss.MossPageReset.Scoped,
                "global" => Froglet.Moss.MossPageReset.Global,
                _ => Froglet.Moss.MossPageReset.AsTheSheetSays,
            },
            StableClassNames = MossClasses == "stable",
        }];
#else
        [];
#endif
}

internal static class CliHostExtensions
{
    public static FletHostBuilder AddSourceModuleProviders(this FletHostBuilder builder, IEnumerable<IFletSourceModuleProvider> providers)
    {
        foreach (IFletSourceModuleProvider provider in providers)
            builder.AddSourceModuleProvider(provider);
        return builder;
    }
}

/// <summary>Disposes HTTP registries at the end of a command.</summary>
internal readonly struct RegistryScope(IFrogRegistry registry) : IDisposable
{
    public IFrogRegistry Registry { get; } = registry;

    public void Dispose() => (Registry as IDisposable)?.Dispose();
}
