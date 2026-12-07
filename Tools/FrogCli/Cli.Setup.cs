using System.Net;
using System.Net.Http.Headers;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.Packages.Projects;

namespace Froglet.Cli;

/// <summary>
/// <c>frog setup</c>, <c>frog doctor</c> and <c>frog update --self</c>: what goes around frog — the language server,
/// the VS Code extension, FrogLight, the registry — installed from frog's releases (<see cref="FrogToolchain"/>),
/// checked, and kept up to date.
/// </summary>
internal sealed partial class Cli
{
    private static readonly string[] SetupComponents = ["registry", "lsp", "vscode", "froglight", "pond"];

    private enum Health { Ok, Missing, Optional }

    private sealed record HealthCheck(string Key, string Title, Health Health, string Detail, string? Fix = null);

    // ───────────────────────────── frog doctor ─────────────────────────────

    /// <summary><c>frog doctor</c>: each part of the toolchain, whether it is there, and the command that fixes it.</summary>
    private async Task<int> Doctor()
    {
        if (_args.Flag("ides"))
        {
            _out.Line(FrogProjectCatalog.IdesJson(FrogIdeDetectorService.DetectAll()));
            return 0;
        }
        List<HealthCheck> checks = await CheckToolchain();
        _out.Line(_out.Bold("frog doctor") + _out.Dim($" · frog {FrogVersion.Text} · {FrogToolchain.RuntimeIdentifier}"));
        _out.Line();
        PrintChecks(checks);
        _out.Line();
        int missing = checks.Count(check => check.Health == Health.Missing);
        if (missing == 0)
        {
            _out.Line(_out.Green(_out.Interactive ? "✓ " : "") + "Nothing is missing.");
            return 0;
        }
        _out.Line(_out.Yellow(_out.Interactive ? "→ " : "") +
                  $"{missing} missing. {Code("frog setup")} installs what it can, asking first.");
        return FailureExitCode;
    }

    private void PrintChecks(IEnumerable<HealthCheck> checks)
    {
        foreach (HealthCheck check in checks)
        {
            string mark = check.Health switch
            {
                Health.Ok => _out.Green(_out.Interactive ? "✓" : "ok"),
                Health.Missing => _out.Red(_out.Interactive ? "✗" : "missing"),
                _ => _out.Yellow(_out.Interactive ? "–" : "optional")
            };
            _out.Line("  " + Terminal.PadVisible(mark, _out.Interactive ? 2 : 9) + Terminal.PadVisible(_out.Bold(check.Title), 20) +
                      check.Detail);
            if (check.Fix is not null && check.Health != Health.Ok)
                _out.Line("  " + new string(' ', (_out.Interactive ? 2 : 9) + 20) + _out.Dim("→ ") + check.Fix);
        }
    }

    private async Task<List<HealthCheck>> CheckToolchain()
    {
        VsCode? code = FindVsCode();
        string? extensionVersion = code is null ? null : await InstalledExtensionVersion(code);
        return
        [
            CheckFrog(),
            await CheckRegistry(),
            await CheckLanguageServer(code, extensionVersion),
            CheckExtension(code, extensionVersion),
            CheckFrogLight(),
            CheckProjectWindow(),
            await CheckPond(),
            CheckCompiler(),
            .. CheckIdes(),
        ];
    }

    private static IEnumerable<HealthCheck> CheckIdes()
    {
        IReadOnlyList<FrogDetectedIde> ides = FrogIdeDetectorService.DetectAll();
        FrogDetectedIde? tadpole = ides.FirstOrDefault(ide => ide.Id == "tadpole");
        if (tadpole is not null)
        {
            yield return tadpole.Available
                ? new HealthCheck("ide-tadpole", "Tadpole IDE", Health.Ok, DisplayPath(tadpole.Executable!))
                : new HealthCheck("ide-tadpole", "Tadpole IDE", Health.Optional, "pond not found (optional visual IDE)",
                    "install pond on PATH or in ~/.frog/bin");
        }
        List<FrogDetectedIde> others = ides.Where(ide => ide.Id != "tadpole" && ide.Available).ToList();
        yield return others.Count > 0
            ? new HealthCheck("ides", "IDEs", Health.Ok, string.Join(", ", others.Select(ide => $"{ide.Name} ({ide.Id})")))
            : new HealthCheck("ides", "IDEs", Health.Optional, "no editor detected (VS Code, Cursor, Zed, Windsurf)");
    }

    /// <summary>The project window (<c>frog new --gui</c>, <c>frog config --gui</c>): its folder, and FrogLight to run it.</summary>
    private static HealthCheck CheckProjectWindow()
    {
        string? froglight = FrogProjectWindow.FindFrogLight();
        string? site = FrogProjectWindow.FindSite(FrogProjectWindow.FrogExecutable(), froglight);
        if (site is null)
            return new HealthCheck("project-window", "project window", Health.Optional,
                "not installed (frog new --gui, frog config --gui; frog new asks in the terminal)",
                "it comes with FrogLight's release archive: frog setup --only froglight --force");
        if (froglight is null)
            return new HealthCheck("project-window", "project window", Health.Optional, $"{DisplayPath(site)}, but FrogLight is missing to show it",
                "frog setup --only froglight");
        return new HealthCheck("project-window", "project window", Health.Ok, DisplayPath(site));
    }

    private static HealthCheck CheckFrog()
    {
        string? path = Environment.ProcessPath;
        if (path is null || !Path.GetFileNameWithoutExtension(path).Equals("frog", StringComparison.OrdinalIgnoreCase))
            return new HealthCheck("frog", "frog", Health.Ok, $"{FrogVersion.Text}, run from a build ({path ?? "?"})");
        string folder = Path.GetDirectoryName(path)!;
        string shown = $"{FrogVersion.Text}, {DisplayPath(path)}";
        if (!IsOnPath(folder))
            return new HealthCheck("frog", "frog", Health.Missing, shown + ", not on the PATH",
                $"add {DisplayPath(folder)} to the PATH (the installers do: install.ps1, install.sh, the Windows setup)");
        // Another frog earlier on the PATH (a wrapper around a checkout, an older copy) is the one a terminal runs.
        if (FirstOnPath("frog") is { } first && !SamePath(first, path))
            return new HealthCheck("frog", "frog", Health.Optional, shown + $", but the PATH finds {DisplayPath(first)} first",
                $"remove it, or put {DisplayPath(folder)} before {DisplayPath(Path.GetDirectoryName(first)!)} in the PATH");
        return new HealthCheck("frog", "frog", Health.Ok, shown);
    }

    /// <summary>What a shell runs for a bare name: the first PATH folder holding it, with PATHEXT's extensions on Windows.</summary>
    private static string? FirstOnPath(string name)
    {
        string[] extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").ToLowerInvariant()
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                try
                {
                    string candidate = Path.Combine(Environment.ExpandEnvironmentVariables(directory.Trim('"')), name + extension);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch (ArgumentException)
                {
                    // A malformed PATH entry holds nothing.
                }
            }
        }
        return null;
    }

    private static async Task<HealthCheck> CheckRegistry()
    {
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        string? configured = FrogUserConfig.Load().Registry;
        string? registry = string.IsNullOrWhiteSpace(environment) ? configured : environment;
        if (registry is null)
            return new HealthCheck("registry", "registry", Health.Missing,
                $"none configured (packages come from the folder {DisplayPath(FrogPaths.DefaultRegistry)})",
                "frog setup --only registry");
        string origin = string.IsNullOrWhiteSpace(environment) ? DisplayPath(FrogUserConfig.DefaultPath) : "FROG_REGISTRY";
        // FROG_REGISTRY wins over the file: say so when they disagree, or the file's line looks ignored for no reason.
        if (!string.IsNullOrWhiteSpace(environment) && configured is not null && configured != environment)
            origin += $", which wins over {DisplayPath(FrogUserConfig.DefaultPath)}'s {configured}";
        if (!Uri.TryCreate(registry, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return new HealthCheck("registry", "registry", Health.Ok, $"{registry} ({origin})");
        string? problem = await ProbeRegistry(uri);
        if (problem is null)
            return new HealthCheck("registry", "registry", Health.Ok, $"{registry} ({origin}), answers");
        // Unreachable is a warning, not a failure: a registry on the home network is out of reach off it, and frog
        // still runs, builds and tests; only fetching packages waits for it.
        string where = FrogToolchain.IsLocalNetworkHost(uri)
            ? $"it is on a local network ({uri.Host}), reachable only from that network: off it, frog add, install, " +
              "update and search cannot fetch packages; run, build and test still work"
            : "frog add, install, update and search cannot fetch packages until it answers";
        return new HealthCheck("registry", "registry", Health.Optional, $"{registry} ({origin}) is unreachable: {problem}",
            where + ". Another registry for one command: --registry <url|folder>");
    }

    /// <summary>Why a registry cannot be used, in words, or null when it answers.</summary>
    private static async Task<string?> ProbeRegistry(Uri uri)
    {
        const int seconds = 4;
        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(seconds) };
            using HttpResponseMessage response = await client.GetAsync(uri);
            return (int)response.StatusCode >= 500 ? $"it answers with an error ({(int)response.StatusCode})" : null;
        }
        catch (TaskCanceledException)
        {
            return $"no answer within {seconds} s";
        }
        catch (HttpRequestException exception)
        {
            return exception.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => $"the name {uri.Host} is not found",
                HttpRequestError.ConnectionError => "the connection is refused or the machine is out of reach",
                HttpRequestError.SecureConnectionError => "the secure connection failed",
                _ => exception.Message
            };
        }
    }

    private static async Task<HealthCheck> CheckLanguageServer(VsCode? code, string? extensionVersion)
    {
        if (FindLanguageServer() is { } server)
            return new HealthCheck("lsp", "language server", Health.Ok, DisplayPath(server));
        // The extension carries a portable server that needs the .NET 10 runtime (Editors/VSCode/scripts/bundle-server.js).
        if (extensionVersion is not null && await HasDotnetRuntime(10))
            return new HealthCheck("lsp", "language server", Health.Ok, "the one in the VS Code extension (.NET 10 runtime found)");
        return new HealthCheck("lsp", "language server", code is null ? Health.Optional : Health.Missing,
            "froglet-lsp is not installed" + (extensionVersion is null ? "" : ", and the extension's own needs the .NET 10 runtime"),
            "frog setup --only lsp");
    }

    private static HealthCheck CheckExtension(VsCode? code, string? version)
    {
        if (code is null)
            return new HealthCheck("vscode", "VS Code extension", Health.Optional, "VS Code not found",
                "install VS Code (code.visualstudio.com), then: frog setup --only vscode");
        return version is null
            ? new HealthCheck("vscode", "VS Code extension", Health.Missing, $"{FrogToolchain.ExtensionId} is not installed",
                "frog setup --only vscode")
            : new HealthCheck("vscode", "VS Code extension", Health.Ok, $"{FrogToolchain.ExtensionId} {version}");
    }

    private static HealthCheck CheckFrogLight()
    {
        string? found = FrogNativeTools.ResolveExecutable("froglight") ?? Installed("froglight");
        return found is null
            ? new HealthCheck("froglight", "FrogLight", Health.Optional, "not installed (runs LilyFrame pages)",
                "frog setup --only froglight")
            : new HealthCheck("froglight", "FrogLight", Health.Ok, DisplayPath(found));
    }

    private static HealthCheck CheckCompiler()
    {
        FrogTool? compiler;
        try
        {
            compiler = FrogNativeTools.FindCCompiler();
        }
        catch (FrogPackageException exception)
        {
            return new HealthCheck("cc", "C compiler", Health.Missing, exception.Message, "fix FROGLET_CC");
        }
        if (compiler is not null)
            return new HealthCheck("cc", "C compiler", Health.Ok, $"{DisplayPath(compiler.Path)} ({compiler.Origin})");
        string fix = OperatingSystem.IsMacOS()
            ? "xcode-select --install"
            : OperatingSystem.IsWindows()
                ? "install clang or gcc for MinGW, e.g. winget install -e --id MartinStorsjo.LLVM-MinGW.UCRT, then open a new terminal"
                : "install gcc or clang (sudo apt install gcc, sudo dnf install gcc…)";
        return new HealthCheck("cc", "C compiler", Health.Optional, "none found (needed only by --native and native libraries)", fix);
    }

    // ───────────────────────────── frog setup ─────────────────────────────

    /// <summary>
    /// <c>frog setup [--only registry,lsp,vscode,froglight] [--yes] [--from &lt;release&gt;] [--force]</c>: installs what is
    /// missing around frog, asking before each part.
    /// </summary>
    private async Task<int> Setup()
    {
        HashSet<string> wanted = SelectedComponents();
        using ReleaseSource source = new(_args.Value("from"), preferShare: true);
        bool force = _args.Flag("force");
        int failures = 0;
        List<string> done = [];

        foreach (string component in SetupComponents.Where(wanted.Contains))
        {
            try
            {
                string? result = component switch
                {
                    "registry" => SetupRegistry(force),
                    "lsp" => await SetupLanguageServer(source, force),
                    "vscode" => await SetupExtension(source, force),
                    "froglight" => await SetupFrogLight(source, force),
                    "pond" => await SetupPond(force),
                    _ => null
                };
                if (result is not null)
                    done.Add(result);
            }
            catch (FrogPackageException exception)
            {
                failures++;
                Fail($"{ComponentTitle(component)}: not installed", exception.Message, exception.Hint);
            }
        }

        // The C compiler is checked, not installed: frog never installs a toolchain behind the user's back.
        if (_args.Value("only") is null)
        {
            HealthCheck compiler = CheckCompiler();
            _out.Line();
            PrintChecks([compiler]);
        }

        _out.Line();
        if (done.Count > 0)
            Succeed("frog setup", done);
        else if (failures == 0)
            _out.Line(_out.Dim("Nothing to do. ") + Code("frog doctor") + _out.Dim(" shows each part."));
        return failures == 0 ? 0 : FailureExitCode;
    }

    private HashSet<string> SelectedComponents()
    {
        string? only = _args.Value("only");
        if (only is null)
            return [.. SetupComponents.Where(component => component != "pond" || !_args.Flag("no-pond"))];
        HashSet<string> selected = new(StringComparer.Ordinal);
        foreach (string part in only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = part.ToLowerInvariant() switch
            {
                "server" or "language-server" or "froglet-lsp" => "lsp",
                "code" or "extension" => "vscode",
                string other => other
            };
            if (!SetupComponents.Contains(name))
                throw new CliUsageException($"unknown part '{part}'. Parts: {string.Join(", ", SetupComponents)}.");
            selected.Add(name);
        }
        return selected;
    }

    private static string ComponentTitle(string component) => component switch
    {
        "registry" => "the registry",
        "lsp" => "the language server",
        "vscode" => "the VS Code extension",
        "froglight" => "FrogLight",
        "pond" => "pond",
        _ => component
    };

    private string? SetupRegistry(bool force)
    {
        FrogUserConfig config = FrogUserConfig.Load();
        // A registry already chosen — FROG_REGISTRY or the file — is the user's: kept, unless --force.
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        if (!string.IsNullOrWhiteSpace(environment) && !force)
        {
            Already("registry", environment + " (FROG_REGISTRY)");
            return null;
        }
        if (config.Registry is { } current && !force)
        {
            Already("registry", current);
            return null;
        }
        if (!Confirm($"Use the registry {FrogToolchain.RegistryUrl} for every project (written to {DisplayPath(config.Path)})?"))
            return null;
        config.Set("registry", FrogToolchain.RegistryUrl);
        if (!string.IsNullOrWhiteSpace(environment) && environment != FrogToolchain.RegistryUrl)
            Warn($"FROG_REGISTRY ({environment}) still wins over {DisplayPath(config.Path)}.");
        return $"registry: {FrogToolchain.RegistryUrl}";
    }

    private Task<string?> SetupLanguageServer(ReleaseSource source, bool force) =>
        SetupProgram(source, force, "froglet-lsp", "language server", FindLanguageServer(),
            "Install the language server (froglet-lsp) into " + DisplayPath(FrogToolchain.Bin) + "?");

    private async Task<string?> SetupFrogLight(ReleaseSource source, bool force)
    {
        string? existing = FrogNativeTools.ResolveExecutable("froglight") ?? Installed("froglight");
        string? done = await SetupProgram(source, force, "froglight", "FrogLight", existing,
            "Install FrogLight (LilyFrame pages in a window) into " + DisplayPath(FrogToolchain.Bin) + "?");
        // A FrogLight that was there before the project window was made: the window alone comes from the release's archive.
        if (done is null && existing is not null && !force && FrogProjectWindow.FindSite(FrogProjectWindow.FrogExecutable(), existing) is null)
            return await InstallProjectWindowAlone(source);
        return done;
    }

    /// <summary>The project window of the release's FrogLight archive, into <c>~/.frog/project-window</c>, FrogLight left as it is.</summary>
    private async Task<string?> InstallProjectWindowAlone(ReleaseSource source)
    {
        string archive = FrogToolchain.ArchiveName("froglight", FrogToolchain.RuntimeIdentifier);
        FrogRelease? release = await source.TryResolveAsync(candidate => candidate.Files.ContainsKey(archive));
        if (release is null || !release.Files.ContainsKey(archive) || !Confirm("Install the project window (frog new --gui) into " + DisplayPath(Path.Combine(FrogPaths.Home, FrogProjectWindow.FolderName)) + "?"))
            return null;
        using TemporaryFolder work = new();
        string downloaded = await source.FetchAsync(release, archive, work.Path);
        string unpacked = Path.Combine(work.Path, "unpacked");
        FrogToolchain.Extract(downloaded, unpacked);
        string window = Path.Combine(unpacked, FrogProjectWindow.FolderName);
        if (!FrogProjectWindow.IsSite(window))
        {
            Warn($"The release {release.Version}'s FrogLight archive carries no project window.");
            return null;
        }
        string target = Path.Combine(FrogPaths.Home, FrogProjectWindow.FolderName);
        ReplaceFolder(window, target);
        return $"project window (frog {release.Version}'s): {DisplayPath(target)}";
    }

    /// <summary>
    /// Installs a program of the release into ~/.frog/bin. One already there is kept: the user's own (elsewhere on
    /// the PATH) always, the one frog setup installed unless the release at hand is newer — so the Windows setup's
    /// upgrade brings its parts up to date without --force.
    /// </summary>
    private async Task<string?> SetupProgram(ReleaseSource source, bool force, string program, string title, string? existing, string question)
    {
        if (existing is not null && !force)
        {
            string? installedVersion = FrogUserConfig.Load(InstalledVersionsPath).Get(program);
            string archive = FrogToolchain.ArchiveName(program, FrogToolchain.RuntimeIdentifier);
            FrogRelease? offered = Installed(program) is { } mine && SamePath(mine, existing)
                ? await source.TryResolveAsync(release => release.Files.ContainsKey(archive))
                : null;
            if (offered is null || !offered.Files.ContainsKey(archive) ||
                (installedVersion is not null && !FrogToolchain.IsNewer(offered.Version, installedVersion)))
            {
                Already(title, existing);
                return null;
            }
            question = $"Update the {title} {installedVersion ?? "(unknown version)"} → {offered.Version}?";
        }
        if (!Confirm(question))
            return null;
        return await InstallProgram(source, program, title);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private async Task<string?> SetupExtension(ReleaseSource source, bool force)
    {
        VsCode code = FindVsCode() ?? throw new FrogPackageException("VS Code was not found (neither `code` on the PATH nor its usual folders).",
            "Install VS Code from code.visualstudio.com, then run: frog setup --only vscode");
        string? installed = await InstalledExtensionVersion(code);
        FrogRelease? release = null;
        if (installed is not null && !force)
        {
            // Installed: replaced only by a newer one from the release, and only if the release is at hand.
            release = await source.TryResolveAsync(HasExtension);
            if (release?.Extension is not { } offered || !FrogToolchain.IsNewer(offered.Version, installed))
            {
                Already("VS Code extension", $"{FrogToolchain.ExtensionId} {installed}");
                return null;
            }
        }
        release ??= await source.ResolveAsync(HasExtension);
        (string name, string version) = release.Extension ??
            throw new FrogPackageException($"The release {release.Version} carries no VS Code extension.");
        string verb = installed is null ? "Install" : $"Update ({installed} → {version})";
        if (!Confirm($"{verb} the VS Code extension {FrogToolchain.ExtensionId} {version}?"))
            return null;
        using TemporaryFolder work = new();
        string vsix = await source.FetchAsync(release, name, work.Path);
        await InstallExtension(code, vsix);
        return $"VS Code extension {version} (reload VS Code's windows)";
    }

    private static bool HasExtension(FrogRelease release) => release.Extension is not null;

    private void Already(string title, string what) =>
        _out.Line("  " + _out.Green(_out.Interactive ? "✓ " : "ok ") + _out.Bold(title) + _out.Dim(" already there: " + DisplayPath(what)));

    /// <summary>Downloads (or takes from the release folder) a program's archive and puts it in <c>~/.frog/bin</c>.</summary>
    private async Task<string> InstallProgram(ReleaseSource source, string program, string title, FrogRelease? release = null)
    {
        string archive = FrogToolchain.ArchiveName(program, FrogToolchain.RuntimeIdentifier);
        release ??= await source.ResolveAsync(candidate => candidate.Files.ContainsKey(archive));
        if (!release.Files.ContainsKey(archive))
            throw new FrogPackageException($"{title} is not published for {FrogToolchain.RuntimeIdentifier} in the release {release.Version}.",
                program == "froglight" ? "FrogLight is built from the lilyframe repository: native/froglight (cargo build --release)." : null);
        using TemporaryFolder work = new();
        string downloaded = await source.FetchAsync(release, archive, work.Path);
        string unpacked = Path.Combine(work.Path, "unpacked");
        FrogToolchain.Extract(downloaded, unpacked);
        string executable = FrogToolchain.ExecutableName(program);
        string candidate = Path.Combine(unpacked, executable);
        if (!File.Exists(candidate))
            throw new FrogPackageException($"{archive} holds no {executable}.");
        // The libraries it loads from beside itself first (FrogLight's engine): a machine without FrogEngine has them
        // nowhere else. Signed on macOS like the program, which could not load them otherwise.
        foreach (string library in Directory.GetFiles(unpacked).Where(f => FrogToolchain.IsCompanionLibrary(Path.GetFileName(f))))
        {
            MakeExecutable(library);
            FrogToolchain.Replace(library, Path.Combine(FrogToolchain.Bin, Path.GetFileName(library)));
        }
        // FrogLight's archive carries the project window (frog new --gui): replaced whole, so no file of an older one stays.
        string window = Path.Combine(unpacked, FrogProjectWindow.FolderName);
        if (program == "froglight" && FrogProjectWindow.IsSite(window))
            ReplaceFolder(window, Path.Combine(FrogPaths.Home, FrogProjectWindow.FolderName));
        MakeExecutable(candidate);
        string target = Path.Combine(FrogToolchain.Bin, executable);
        FrogToolchain.Replace(candidate, target);
        FrogUserConfig.Load(InstalledVersionsPath).Set(program, release.Version);
        string where = DisplayPath(target);
        if (!IsOnPath(FrogToolchain.Bin))
            Warn($"{DisplayPath(FrogToolchain.Bin)} is not on the PATH: editors will not find {program} until it is.");
        return $"{title} (frog {release.Version}'s): {where}";
    }

    /// <summary>What <c>frog setup</c> installed, and from which release: <c>~/.frog/bin/.installed</c>.</summary>
    private static string InstalledVersionsPath => Path.Combine(FrogToolchain.Bin, ".installed");

    /// <summary>Puts <paramref name="source"/> at <paramref name="target"/>, the old folder moved aside first and removed after.</summary>
    private static void ReplaceFolder(string source, string target)
    {
        string old = target + ".old";
        if (Directory.Exists(old))
            Directory.Delete(old, recursive: true);
        if (Directory.Exists(target))
            Directory.Move(target, old);
        CopyFolder(source, target);
        try
        {
            if (Directory.Exists(old))
                Directory.Delete(old, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A window still open holds its library: removed by the next setup.
        }
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (string folder in Directory.GetDirectories(source))
            CopyFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
    }

    private bool Confirm(string question)
    {
        if (_args.Flag("yes"))
            return true;
        if (!_out.Interactive || Console.IsInputRedirected)
        {
            _out.Line("  " + _out.Dim("skipped (no terminal to ask; --yes accepts): ") + question);
            return false;
        }
        Console.Out.Write("  " + question + " [Y/n] ");
        string? answer = Console.ReadLine()?.Trim();
        return answer is null or "" || answer.StartsWith('y') || answer.StartsWith('Y') || answer.StartsWith('o') || answer.StartsWith('O');
    }

    // ───────────────────────────── frog update --self ─────────────────────────────

    /// <summary>
    /// <c>frog update --self</c> (or <c>frog update</c> outside a project): frog, then the parts <c>frog setup</c>
    /// installed, from the newest release.
    /// </summary>
    private async Task<int> UpdateSelf()
    {
        string? path = Environment.ProcessPath;
        if (path is null || !Path.GetFileNameWithoutExtension(path).Equals("frog", StringComparison.OrdinalIgnoreCase))
            throw new FrogPackageException($"This frog runs from a build ({path ?? "?"}), not an installed copy.",
                "Pull and build the checkout instead, or install frog (installer/frog/install.ps1 or install.sh).");
        string real = ResolveLink(path);
        if (real.Contains("/Cellar/", StringComparison.Ordinal) || real.Contains("/homebrew/", StringComparison.OrdinalIgnoreCase))
            throw new FrogPackageException("This frog was installed by Homebrew, which updates it.", "brew upgrade frog");

        using ReleaseSource source = new(_args.Value("from"), preferShare: false);
        _out.Line(_out.Dim("Looking for the newest frog…"));
        FrogRelease release = await source.ResolveAsync();
        bool force = _args.Flag("force");
        List<string> done = [];

        if (FrogToolchain.IsNewer(release.Version, FrogVersion.Text) || force)
        {
            if (Confirm($"Update frog {FrogVersion.Text} → {release.Version}?"))
            {
                string archive = FrogToolchain.ArchiveName("frog", FrogToolchain.RuntimeIdentifier);
                if (!release.Files.ContainsKey(archive))
                    throw new FrogPackageException($"The release {release.Version} has no frog for {FrogToolchain.RuntimeIdentifier}.");
                using TemporaryFolder work = new();
                string downloaded = await source.FetchAsync(release, archive, work.Path);
                string unpacked = Path.Combine(work.Path, "unpacked");
                FrogToolchain.Extract(downloaded, unpacked);
                string candidate = Path.Combine(unpacked, FrogToolchain.ExecutableName("frog"));
                if (!File.Exists(candidate))
                    throw new FrogPackageException($"{archive} holds no frog.");
                MakeExecutable(candidate);
                // The new frog runs before it replaces this one, so a broken download never takes its place.
                FrogProcessResult probe = await FrogProcess.RunAsync(candidate, ["--version", "--plain"], work.Path,
                    TimeSpan.FromSeconds(60), null, CancellationToken.None);
                if (probe.ExitCode != 0 || !probe.Output.StartsWith("frog ", StringComparison.Ordinal))
                    throw new FrogPackageException($"The downloaded frog does not start on this machine ({FrogToolchain.RuntimeIdentifier}).");
                FrogToolchain.Replace(candidate, real);
                done.Add($"frog {release.Version}: {DisplayPath(real)}");
                RelinkAfterSelfUpdate();
            }
        }
        else
        {
            _out.Line("  " + _out.Green(_out.Interactive ? "✓ " : "ok ") + $"frog {FrogVersion.Text} is the newest.");
        }

        // After frog itself was replaced, a part that cannot be updated (a file an editor holds, a folder a scanner has) is
        // said, not turned into a failed update: what was replaced stays replaced, and a second run finishes the rest.
        string? problem = null;
        try
        {
            // The parts frog setup installed follow the release.
            FrogUserConfig installed = FrogUserConfig.Load(InstalledVersionsPath);
            foreach ((string program, string title) in new[] { ("froglet-lsp", "language server"), ("froglight", "FrogLight") })
            {
                if (Installed(program) is null || installed.Get(program) is not { } version)
                    continue;
                if (!FrogToolchain.IsNewer(release.Version, version) && !force)
                    continue;
                if (!release.Files.ContainsKey(FrogToolchain.ArchiveName(program, FrogToolchain.RuntimeIdentifier)))
                    continue;
                if (Confirm($"Update {title} {version} → {release.Version}?"))
                    done.Add(await InstallProgram(source, program, title, release));
            }
            if (FindVsCode() is { } code && await InstalledExtensionVersion(code) is { } extension &&
                release.Extension is { } offered && (FrogToolchain.IsNewer(offered.Version, extension) || force) &&
                Confirm($"Update the VS Code extension {extension} → {offered.Version}?"))
            {
                using TemporaryFolder work = new();
                await InstallExtension(code, await source.FetchAsync(release, offered.Name, work.Path));
                done.Add($"VS Code extension {offered.Version} (reload VS Code's windows)");
            }
        }
        catch (Exception exception) when (done.Count > 0 && exception is IOException or UnauthorizedAccessException)
        {
            problem = FrogFormat.Describe(exception);
        }

        if (done.Count > 0)
            Succeed("frog update --self", done);
        if (problem is not null)
            Warn("the rest of the update stopped: " + problem + " (frog update --self again finishes it)");
        return 0;
    }

    /// <summary>
    /// Makes a release's program runnable here: an archive built on Windows may carry no execute bit, and a program
    /// built off a Mac is unsigned, which Apple Silicon refuses to run; an ad-hoc signature made here is enough.
    /// </summary>
    private static void MakeExecutable(string file)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserRead | UnixFileMode.UserWrite |
            UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/codesign"))
        {
            using System.Diagnostics.Process? sign = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "/usr/bin/codesign", ["--force", "--sign", "-", file]) { RedirectStandardError = true, RedirectStandardOutput = true });
            sign?.WaitForExit(60_000);
        }
    }

    private static string ResolveLink(string path)
    {
        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            return path;
        }
    }

    // ───────────────────────────── finding things ─────────────────────────────

    private static string? Installed(string program)
    {
        string path = Path.Combine(FrogToolchain.Bin, FrogToolchain.ExecutableName(program));
        return File.Exists(path) ? path : null;
    }

    /// <summary>The standalone language server, found as the extension's resolver finds it on the PATH, or in ~/.frog/bin.</summary>
    private static string? FindLanguageServer() =>
        FrogNativeTools.ResolveExecutable("froglet-lsp") ??
        FrogNativeTools.ResolveExecutable("FrogletLanguageServer") ??
        Installed("froglet-lsp");

    private static bool IsOnPath(string folder)
    {
        string wanted = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(entry.Trim('"')))), wanted, comparison))
                    return true;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // A malformed PATH entry is not this folder.
            }
        }
        return false;
    }

    private static async Task<bool> HasDotnetRuntime(int major)
    {
        string? dotnet = FrogNativeTools.ResolveExecutable("dotnet");
        if (dotnet is null)
            return false;
        try
        {
            FrogProcessResult result = await FrogProcess.RunAsync(dotnet, ["--list-runtimes"], FrogPaths.UserHome,
                TimeSpan.FromSeconds(20), null, CancellationToken.None);
            return result.Output.Split('\n').Any(line => line.StartsWith($"Microsoft.NETCore.App {major}.", StringComparison.Ordinal));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>VS Code's command-line launcher (<c>code</c>, <c>code.cmd</c> on Windows).</summary>
    private sealed record VsCode(string Launcher);

    private static VsCode? FindVsCode()
    {
        if (FrogNativeTools.ResolveExecutable("code") is { } onPath)
            return new VsCode(onPath);
        List<string> known = [];
        if (OperatingSystem.IsWindows())
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            known.Add(Path.Combine(local, "Programs", "Microsoft VS Code", "bin", "code.cmd"));
            known.Add(Path.Combine(programs, "Microsoft VS Code", "bin", "code.cmd"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            const string inside = "Visual Studio Code.app/Contents/Resources/app/bin/code";
            known.Add("/Applications/" + inside);
            known.Add(Path.Combine(FrogPaths.UserHome, "Applications", inside));
        }
        else
        {
            known.AddRange(["/usr/bin/code", "/usr/local/bin/code", "/snap/bin/code"]);
        }
        return known.FirstOrDefault(File.Exists) is { } found ? new VsCode(found) : null;
    }

    private static async Task<FrogProcessResult> RunCode(VsCode code, IEnumerable<string> arguments) =>
        await FrogProcess.RunAsync(code.Launcher, arguments, FrogPaths.UserHome, TimeSpan.FromMinutes(3), null, CancellationToken.None);

    /// <summary>The extension's installed version (<c>code --list-extensions --show-versions</c>), or null.</summary>
    private static async Task<string?> InstalledExtensionVersion(VsCode code)
    {
        FrogProcessResult result;
        try
        {
            result = await RunCode(code, ["--list-extensions", "--show-versions"]);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or TimeoutException)
        {
            return null;
        }
        string prefix = FrogToolchain.ExtensionId + "@";
        foreach (string line in result.Output.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return trimmed[prefix.Length..];
        }
        return null;
    }

    private static async Task InstallExtension(VsCode code, string vsix)
    {
        FrogProcessResult result = await RunCode(code, ["--install-extension", vsix, "--force"]);
        if (result.ExitCode != 0 || await InstalledExtensionVersion(code) is null)
            throw new FrogPackageException("VS Code refused the extension.",
                (result.Error + result.Output).Trim() is { Length: > 0 } said ? Terminal.Truncate(said, 400) : null);
    }

    // ───────────────────────────── releases ─────────────────────────────

    /// <summary>A temporary folder, deleted when disposed.</summary>
    private sealed class TemporaryFolder : IDisposable
    {
        public TemporaryFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "frog-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Where a release comes from: <c>--from</c> (a folder or an https URL), else <c>FROG_DOWNLOAD_BASE</c>, else — for
    /// <c>frog setup</c> — what the Windows setup left in <c>~/.frog/share</c> when it is this frog's release, else the
    /// forge's newest <c>frog-v…</c> release. Every file is checked against the SHA-256 the release names.
    /// </summary>
    private sealed class ReleaseSource(string? from, bool preferShare) : IDisposable
    {
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
        private FrogRelease? _release;

        public void Dispose() => _http.Dispose();

        private bool _fromShare;

        public async Task<FrogRelease?> TryResolveAsync(Func<FrogRelease, bool>? needs = null)
        {
            try
            {
                return await ResolveAsync(needs);
            }
            catch (FrogPackageException)
            {
                return null;
            }
        }

        /// <summary>
        /// The release; <paramref name="needs"/> says whether it holds what the caller wants. The Windows setup's copy
        /// holds only the parts that were ticked: for another one, the release is looked up as if it were not there.
        /// </summary>
        public async Task<FrogRelease> ResolveAsync(Func<FrogRelease, bool>? needs = null)
        {
            if (_release is null && from is null && DownloadBase is null && preferShare)
            {
                string share = Path.Combine(FrogToolchain.Share, FrogToolchain.ManifestName);
                if (File.Exists(share))
                {
                    FrogRelease local = FrogRelease.Parse(await File.ReadAllTextAsync(share), FrogToolchain.Share);
                    if (local.Version == FrogVersion.Text)
                    {
                        Dictionary<string, string> present = local.Files
                            .Where(file => File.Exists(Path.Combine(FrogToolchain.Share, file.Key)))
                            .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
                        _release = local with { Files = present };
                        _fromShare = true;
                    }
                }
            }
            if (_release is not null && (needs is null || needs(_release) || !_fromShare))
                return _release;
            _fromShare = false;
            string location = from ?? DownloadBase ?? await LatestForgeRelease();
            string manifest = await ReadTextAsync(Combine(location, FrogToolchain.ManifestName));
            return _release = FrogRelease.Parse(manifest, location);
        }

        private static string? DownloadBase => NonEmpty(Environment.GetEnvironmentVariable(FrogToolchain.DownloadBaseVariable));

        private async Task<string> LatestForgeRelease()
        {
            string api = $"{FrogToolchain.ForgeUrl}/api/v1/repos/{FrogToolchain.ForgeRepository}/releases?limit=50";
            string json = await ReadTextAsync(api);
            string tag = FrogToolchain.LatestTag(json) ??
                throw new FrogPackageException($"The forge has no frog release yet ({FrogToolchain.ForgeRepository}, tags {FrogToolchain.TagPrefix}…).",
                    "Give a release folder: --from <folder>, or FROG_DOWNLOAD_BASE.");
            return $"{FrogToolchain.ForgeUrl}/{FrogToolchain.ForgeRepository}/releases/download/{tag}";
        }

        /// <summary>Fetches one file of the release into <paramref name="folder"/> and checks its SHA-256.</summary>
        public async Task<string> FetchAsync(FrogRelease release, string name, string folder)
        {
            if (!FrogRelease.IsPlainName(name) || !release.Files.TryGetValue(name, out string? expected))
                throw new FrogPackageException($"The release {release.Version} does not list {name}.");
            string target = Path.Combine(folder, name);
            string source = Combine(release.Location, name);
            if (IsUrl(source))
            {
                using HttpResponseMessage response = await SendAsync(source);
                await using FileStream output = File.Create(target);
                await response.Content.CopyToAsync(output);
            }
            else
            {
                File.Copy(source, target, overwrite: true);
            }
            string actual = FrogToolchain.Sha256Of(target);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new FrogPackageException($"{name} does not match the release's checksum (expected {expected[..12]}…, got {actual[..12]}…).",
                    "Download again; if it persists, the release or the connection is damaged.");
            return target;
        }

        private async Task<string> ReadTextAsync(string location)
        {
            if (!IsUrl(location))
            {
                if (!File.Exists(location))
                    throw new FrogPackageException($"{location} not found.", "A release folder holds release.json and the archives it names.");
                return await File.ReadAllTextAsync(location);
            }
            using HttpResponseMessage response = await SendAsync(location);
            return await response.Content.ReadAsStringAsync();
        }

        private async Task<HttpResponseMessage> SendAsync(string url)
        {
            Uri uri = new(url);
            if (uri.Scheme != Uri.UriSchemeHttps)
                throw new FrogPackageException($"Refused: {url} is not encrypted.", "Use an https:// address or a folder.");
            using HttpRequestMessage request = new(HttpMethod.Get, uri);
            // The token goes to the forge only, never to another host a release or a variable names.
            if (NonEmpty(Environment.GetEnvironmentVariable(FrogToolchain.DownloadTokenVariable)) is { } token &&
                string.Equals(uri.Host, new Uri(FrogToolchain.ForgeUrl).Host, StringComparison.OrdinalIgnoreCase))
                request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                throw new FrogPackageException($"Could not reach {uri.Host}: {exception.Message}",
                    "Check the connection, or give a release folder: --from <folder>.");
            }
            if (response.IsSuccessStatusCode)
                return response;
            HttpStatusCode status = response.StatusCode;
            response.Dispose();
            throw status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? new FrogPackageException($"{uri.Host} refused the download ({(int)status}).",
                    $"The forge needs a token: set {FrogToolchain.DownloadTokenVariable}, or give a release folder: --from <folder>.")
                : new FrogPackageException($"{url} answered {(int)status}.");
        }

        private static bool IsUrl(string location) =>
            location.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || location.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        private static string Combine(string location, string name) =>
            IsUrl(location) ? location.TrimEnd('/') + "/" + Uri.EscapeDataString(name) : Path.Combine(location, name);

        private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
