using System.Text;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary.Cli;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

/// <summary>
/// <c>frog tool</c> and <c>frog x</c>: packages' commands on the command line (Docs/PACKAGES.md, "Command-line tools").
/// </summary>
internal sealed partial class Cli
{
    private static FrogToolPaths ToolPaths => new(FrogPaths.Home);

    /// <summary><c>frog tool install | update | uninstall | list | relink | exec</c>.</summary>
    private async Task<int> Tool()
    {
        string verb = _args.Positionals.FirstOrDefault() ??
            throw new CliUsageException("frog tool install <package> | update | uninstall | list | relink");
        string[] rest = _args.Positionals.Skip(1).ToArray();
        FrogLaunchers.CleanRenamed(ToolPaths);
        return verb switch
        {
            "install" or "i" => await ToolInstall(rest),
            "update" or "up" => await ToolUpdate(rest),
            "uninstall" or "remove" or "rm" => ToolUninstall(rest),
            "list" or "ls" => ToolList(),
            "relink" => ToolRelink(),
            "exec" => await ToolExec(rest),
            "shim" => await ToolShim(rest),
            "which" => ToolWhich(rest),
            _ => throw new CliUsageException($"unknown 'frog tool {verb}': install, update, uninstall, list, relink or which.")
        };
    }

    // ───────────────────────────── install / update ─────────────────────────────

    private async Task<int> ToolInstall(string[] specs)
    {
        if (specs.Length != 1)
            throw new CliUsageException("name one package: frog tool install alice.fmt  (or alice.fmt@^1.4)");
        _ = AllowedCapabilities();
        FrogLaunchers launchers = new();
        launchers.Check(ToolPaths);
        using RegistryScope scope = new(OpenToolRegistry(null));
        (string name, string? range) = await RegistrySpec(scope.Registry, specs[0]);
        if (range is null)
            range = await LatestRange(scope.Registry, name);
        return await ToolApply(new FrogToolRequest
        {
            Paths = ToolPaths,
            Package = name,
            Range = range,
            Registry = scope.Registry,
            RegistryLocation = StorableRegistry(),
            Cache = new FrogCache(FrogPaths.Cache),
            Cooldown = _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(scope.Registry),
            AllowSignerChange = _args.Flag("allow-signer-change"),
            Renames = Renames(),
        }, launchers);
    }

    private async Task<int> ToolUpdate(string[] names)
    {
        _ = AllowedCapabilities();
        // Each name resolved once, before any update changes what is installed.
        (string Name, string? Range)[] specs = names.Select(InstalledSpec).ToArray();
        List<FrogToolReceipt> targets = [];
        if (names.Length == 0 || _args.Flag("all"))
        {
            targets.AddRange(FrogToolInstaller.Installed(ToolPaths));
            if (targets.Count == 0)
            {
                _out.Line("No tools installed. Install one: " + Code("frog tool install <package>"));
                return 0;
            }
        }
        else
        {
            foreach ((string name, _) in specs)
            {
                targets.Add(FrogToolInstaller.ReadReceipt(ToolPaths, name) ??
                    throw new FrogPackageException($"{name} is not installed.", $"Install it: frog tool install {name}"));
            }
        }
        FrogLaunchers launchers = new();
        launchers.Check(ToolPaths);
        int failures = 0;
        foreach (FrogToolReceipt receipt in targets)
        {
            string? range = specs.FirstOrDefault(spec => spec.Name == receipt.Package).Range;
            using RegistryScope scope = new(OpenToolRegistry(receipt));
            try
            {
                int code = await ToolApply(new FrogToolRequest
                {
                    Paths = ToolPaths,
                    Package = receipt.Package,
                    Range = range,
                    Update = true,
                    Registry = scope.Registry,
                    RegistryLocation = _args.Value("registry") is null ? receipt.Registry : StorableRegistry(),
                    Cache = new FrogCache(FrogPaths.Cache),
                    Cooldown = _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(scope.Registry),
                    AllowSignerChange = _args.Flag("allow-signer-change"),
                    Renames = Renames(),
                }, launchers);
                if (code != 0)
                    failures++;
            }
            catch (FrogPackageException exception) when (targets.Count > 1)
            {
                Fail($"{receipt.Package} was not updated", exception.Message, exception.Hint);
                failures++;
            }
        }
        return failures == 0 ? 0 : FailureExitCode;
    }

    /// <summary>Prepares, shows, asks, then commits or forgets one install or update.</summary>
    private async Task<int> ToolApply(FrogToolRequest request, FrogLaunchers launchers)
    {
        FrogToolPlan plan;
        using (RiverLoader loader = new(_out, request.Update ? $"Updating {request.Package}" : $"Resolving {request.Package}"))
        {
            plan = await FrogToolInstaller.PrepareAsync(new FrogToolRequest
            {
                Paths = request.Paths,
                Package = request.Package,
                Range = request.Range,
                Update = request.Update,
                Registry = request.Registry,
                RegistryLocation = request.RegistryLocation,
                Cache = request.Cache,
                Cooldown = request.Cooldown,
                AllowSignerChange = request.AllowSignerChange,
                Renames = request.Renames,
                Native = NativeOptions(loader),
                Progress = new InstallProgress(loader),
            });
            loader.Complete(success: true);
        }
        try
        {
            if (plan.Conflicts.Count > 0)
            {
                Fail($"{plan.Receipt.Package} was not installed: its commands would hide, or be hidden by, what is already there",
                    string.Join("\n", plan.Conflicts.Select(conflict => $"{conflict.Name}: {conflict.What}")),
                    "Give the command another name: " + string.Join(" ", plan.Conflicts.Select(conflict => conflict.Name).Distinct()
                        .Select(name => $"--as {plan.Receipt.Commands.First(command => command.Name == name).Command}={name}-x")));
                FrogToolInstaller.Discard(plan);
                return FailureExitCode;
            }
            if (request.Update && plan.Previous is { } previous && previous.Version == plan.Receipt.Version &&
                previous.Range == plan.Receipt.Range && !plan.NeedsConsent && plan.RemovedCommands.Count == 0 &&
                previous.Commands.SequenceEqual(plan.Receipt.Commands))
            {
                _out.Line("  " + _out.Green(_out.Interactive ? "✓ " : "ok ") + $"{previous.Package} {previous.Version} is up to date.");
                PrintHeldBack(plan.Report);
                FrogToolInstaller.Discard(plan);
                return 0;
            }

            ShowPlan(plan);
            if (plan.NeedsConsent && !ConsentTo(plan))
            {
                FrogToolInstaller.Discard(plan);
                return FailureExitCode;
            }
            if (plan.IsNative && !ConsentToNative(plan.Receipt.Package, plan.Receipt.Version, plan.StagingFolder, plan.Fingerprint,
                    $"Accept it: frog tool {(request.Update ? "update" : "install")} {plan.Receipt.Package} --allow-native-tool {plan.Receipt.Package}"))
            {
                _out.Error(_out.Dim(plan.Previous is null ? "  Nothing was installed." : "  Nothing changed."));
                FrogToolInstaller.Discard(plan);
                return FailureExitCode;
            }
            FrogToolInstaller.Commit(plan, launchers);
        }
        catch
        {
            FrogToolInstaller.Discard(plan);
            throw;
        }

        List<string> lines = [];
        foreach (FrogToolCommand command in plan.Receipt.Commands)
            lines.Add(_out.Green("+ ") + Code(command.Name) + (command.Description is { } description ? "  " + _out.Dim(description) : ""));
        foreach (FrogToolCommand removed in plan.RemovedCommands)
            lines.Add(_out.Red("- ") + removed.Name);
        Succeed(plan.Previous is null
            ? $"Installed {plan.Receipt.Package} {plan.Receipt.Version}"
            : $"Updated {plan.Receipt.Package} {plan.Previous.Version} → {plan.Receipt.Version}", lines);
        foreach (string notice in plan.Report.Notices.Concat(plan.Report.Warnings))
            Warn(notice);
        PrintHeldBack(plan.Report);
        if (!OnPath(ToolPaths.Bin))
        {
            Warn($"{DisplayPath(ToolPaths.Bin)} is not on your PATH: the commands are there, but your shell does not look there.");
            _out.Line("  " + _out.Dim("frog setup adds it; or add it to PATH yourself."));
        }
        return 0;
    }

    private void PrintHeldBack(FrogInstallReport report)
    {
        foreach (FrogHeldBackVersion held in report.HeldBack)
        {
            _out.Line("  " + _out.Dim($"{held.Name} {held.Version} is held back for {FrogFormat.Age(held.Remaining)} more " +
                $"(published {FrogFormat.Age(held.Age)} ago); --allow-new takes it now."));
        }
    }

    /// <summary>What the tool adds and may reach, before anything is in place.</summary>
    private void ShowPlan(FrogToolPlan plan)
    {
        FrogToolReceipt receipt = plan.Receipt;
        Console.Out.Flush();
        _out.Error();
        _out.Error("  " + _out.Bold($"{receipt.Package} {receipt.Version}") +
            (plan.Previous is { } previous && previous.Version != receipt.Version ? _out.Dim($" (installed: {previous.Version})") : ""));
        IReadOnlyList<FrogToolCommand> added = plan.AddedCommands;
        if (added.Count > 0)
        {
            _out.Error("  " + (plan.Previous is null ? "Commands it adds to your shell:" : "New commands:"));
            foreach (FrogToolCommand command in added)
            {
                string renamed = command.Name == command.Command ? "" : _out.Dim($" (its '{command.Command}')");
                _out.Error("    " + Terminal.PadVisible(Code(command.Name) + renamed, 22) + "  " + _out.Dim(command.Description ?? command.Function));
            }
        }
        foreach (FrogToolCommand removed in plan.RemovedCommands)
            _out.Error("  " + _out.Dim($"Removed by this version: {removed.Name}"));

        if (receipt.Capabilities.Count == 0)
        {
            _out.Error("  " + _out.Green("It reaches nothing: no network, no files, no programs, no environment."));
        }
        else
        {
            _out.Error("  What it may reach when you run it:");
            IReadOnlyList<string> addedCapabilities = plan.AddedCapabilities;
            foreach (string capability in receipt.Capabilities)
            {
                string mark = plan.Previous is not null && addedCapabilities.Contains(capability) ? _out.Yellow("new ") : "";
                _out.Error("    • " + mark + _out.Bold(capability) + " " + _out.Dim("(" + FletCapabilities.Describe(capability) + ")") +
                    " — " + Reach(capability, receipt.Sandbox));
            }
            foreach ((string name, string version, IReadOnlyList<string> capabilities) in plan.PackageCapabilities)
                _out.Error(_out.Dim($"      {name} {version}: {string.Join(", ", capabilities)}"));
        }
        if (plan.Locked.Signer is { } signer)
            _out.Error(_out.Dim($"  Signed by {signer}"));
        _out.Error(_out.Dim($"  {FrogFormat.Count(plan.Lock.Packages.Count, "package", "packages")}, verified against their checksums; none of their code has run."));
        _out.Error();
    }

    /// <summary>How far a capability reaches under the tool's sandbox.</summary>
    private string Reach(string capability, FletCommandSandbox sandbox)
    {
        if (capability is FletCapabilities.Process or FletCapabilities.Ffi)
            return _out.Yellow("outside the sandbox: whatever you can do yourself");
        List<string> places = [];
        foreach (string key in FletCommandSandbox.Keys.Where(key => FletCommandSandbox.CapabilityOf(key) == capability))
        {
            foreach (string value in sandbox.Get(key))
                places.Add((key == "fs-read" ? "read " : "") + DescribeSandboxValue(key, value));
        }
        return places.Count == 0 ? "nowhere: the tool declares no place to reach" : "only " + string.Join(", ", places);
    }

    private static string DescribeSandboxValue(string key, string value) => key switch
    {
        "fs" or "fs-read" => value switch
        {
            "cwd" => "the folder you run it in",
            "project" => "the project you run it in",
            "data" => "its own data folder",
            "temp" => "a temporary folder of its own",
            _ => value
        },
        "env" => "the variable " + value,
        _ => value
    };

    /// <summary>
    /// The yes to a plan: asked on a terminal (no is the default); elsewhere every capability the plan adds must be
    /// named with <c>--allow-capability</c>, and an update under <c>--frozen</c> takes nothing new.
    /// </summary>
    private bool ConsentTo(FrogToolPlan plan)
    {
        IReadOnlyList<string> needed = FletCapabilities.Normalize(plan.AddedCapabilities
            .Concat(plan.AddedSandbox.Select(entry => FletCommandSandbox.CapabilityOf(entry.Split(' ')[0]))));
        if (_args.Flag("frozen"))
        {
            Fail($"{plan.Receipt.Package} {plan.Receipt.Version} wants more than you accepted; nothing changed (--frozen)",
                string.Join("\n", plan.AddedCapabilities.Select(capability => "capability " + capability)
                    .Concat(plan.AddedSandbox.Select(entry => "sandbox " + entry))
                    .Concat(plan.AddedCommands.Select(command => "command " + command.Name))),
                $"Run it without --frozen to be asked: frog tool update {plan.Receipt.Package}");
            return false;
        }
        IReadOnlyCollection<string> allowed = AllowedCapabilities();
        if (needed.Count > 0 && needed.All(allowed.Contains))
            return true;
        if (needed.Count == 0 && _args.Flag("yes"))
            return true;
        if (!CanAsk)
        {
            Fail($"{plan.Receipt.Package} needs your approval; " + (plan.Previous is null ? "nothing was installed" : "nothing changed"),
                needed.Count == 0 ? "It adds commands." : "It may reach: " + string.Join(", ", needed),
                needed.Count == 0
                    ? "Pass --yes to accept."
                    : $"Pass --allow-capability {string.Join(",", needed)} to accept what is shown above.");
            return false;
        }
        Console.Error.Write("  " + (plan.Previous is null ? "Install it? " : "Accept what it adds? ") + _out.Dim("[y/N] "));
        string? answer = Console.ReadLine()?.Trim();
        bool yes = answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
        _out.Error(_out.Dim(yes ? "  ↳ accepted" : "  ↳ nothing changed"));
        return yes;
    }

    /// <summary>
    /// The yes to a native tool (<c>ffi</c>): its native files are listed and, unless the person already accepted
    /// these exact files (<see cref="FrogNativeConsent"/>), asked about on a terminal; elsewhere only
    /// <c>--allow-native-tool &lt;owner.name&gt;</c> accepts it (<c>--allow-capability ffi</c> does not). Recorded per
    /// person, never in the project. <paramref name="soft"/>: a refusal is a warning (frog install of a project whose
    /// tool will ask before it runs).
    /// </summary>
    private bool ConsentToNative(string tool, string version, string folder, string fingerprint, string retry, bool soft = false)
    {
        FrogNativeConsent consent = FrogNativeConsent.Load(ToolPaths);
        if (consent.Holds(tool, fingerprint))
            return true;
        IReadOnlyList<(string Path, long Size, string Sha256)> files = _jsonRefusal is not null && !CanAsk ? [] : FrogToolPolicy.NativeFiles(folder);
        if (_jsonRefusal is null || CanAsk)
            _out.Error("  " + _out.Yellow($"{tool} {version} runs native code with your rights") +
            ": it can read, write and start anything you can, and frog cannot sandbox it.");
        foreach ((string path, long size, string sha256) in files)
            _out.Error(_out.Dim($"    {path}  {FrogFormat.Bytes(size)}  sha256 {sha256[..8]}"));
        if (files.Count == 0 && (_jsonRefusal is null || CanAsk))
            _out.Error(_out.Dim("    (no native file of its own: it calls the system's libraries)"));
        bool accepted;
        if (_args.Repeated.Any(option => option.Name == "allow-native-tool" &&
                                         option.Value.Split(',', StringSplitOptions.TrimEntries).Contains(tool, StringComparer.Ordinal)))
        {
            accepted = true;
        }
        else if (!_args.Flag("frozen") && CanAsk)
        {
            Console.Error.Write("  Run its native code? " + _out.Dim("[y/N] "));
            string? answer = Console.ReadLine()?.Trim();
            accepted = answer is { Length: > 0 } && answer[0] is 'y' or 'Y';
            _out.Error(_out.Dim(accepted ? "  ↳ accepted" : "  ↳ refused"));
        }
        else
        {
            string title = _args.Flag("frozen")
                ? $"{tool} {version}'s native code was not accepted before (--frozen accepts nothing new)"
                : $"{tool} {version} runs native code and needs your approval";
            if (soft)
                Warn(title + $"; it will ask before it runs. {retry}");
            else
                Fail(title, null, retry);
            return false;
        }
        if (!accepted)
            return false;
        consent.Add(tool, fingerprint);
        consent.Save(ToolPaths);
        return true;
    }

    /// <summary>
    /// Before a tool runs: <c>process</c> refused (a receipt from before the rule), a native tool held to the files
    /// the person accepted.
    /// </summary>
    private bool MayRun(FrogToolReceipt receipt, string folder, string retry)
    {
        if (!FrogToolPolicy.ToolsMayStartPrograms && receipt.Capabilities.Contains(FletCapabilities.Process, StringComparer.Ordinal))
        {
            if (_jsonRefusal is not null)
                _jsonRefusal.Error = "process";
            throw new FrogPackageException($"{receipt.Package} {receipt.Version} holds 'process', which no tool may have in this version of frog.",
                $"Remove it: frog tool uninstall {receipt.Package}, or take it out of tools {{ }}.");
        }
        if (_jsonRefusal is not null)
            _jsonRefusal.Error = "native-consent";
        bool may = !FrogToolPolicy.IsNative(receipt.Capabilities) ||
                   ConsentToNative(receipt.Package, receipt.Version, folder, FrogToolPolicy.Fingerprint(folder), retry);
        if (_jsonRefusal is not null)
            _jsonRefusal.Error = "refused";
        return may;
    }

    /// <summary>The package <paramref name="name"/> pins and every package it depends on, transitively.</summary>
    private static IEnumerable<FletLockedLibrary> Closure(FletDependencyLock lockFile, string name)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<FletLockedLibrary> pending = new();
        if (lockFile.Find(name) is { } root)
            pending.Push(root);
        while (pending.Count > 0)
        {
            FletLockedLibrary package = pending.Pop();
            if (!seen.Add(package.Name))
                continue;
            yield return package;
            foreach ((string dependency, string version) in package.Dependencies)
            {
                if (lockFile.Find(dependency) is { } next && next.Version == version)
                    pending.Push(next);
            }
        }
    }

    /// <summary><c>--as fmt=afmt</c>: a package command installed under another name.</summary>
    private Dictionary<string, string> Renames()
    {
        Dictionary<string, string> renames = new(StringComparer.Ordinal);
        foreach ((string option, string value) in _args.Repeated)
        {
            if (option != "as")
                continue;
            int equals = value.IndexOf('=');
            if (equals <= 0 || equals == value.Length - 1)
                throw new CliUsageException("--as needs command=name: --as fmt=afmt");
            string from = value[..equals];
            string to = value[(equals + 1)..];
            if (FletCommandNames.Refusal(to) is { } refusal)
                throw new CliUsageException($"--as {value}: {refusal}");
            if (!renames.TryAdd(from, to))
                throw new CliUsageException($"--as {from}=… is given twice.");
        }
        return renames;
    }

    /// <summary>
    /// A tool to install: <c>owner.name[@range]</c> as written, or a short name (<c>hyla</c>, <c>hyla@^0.1</c>) that
    /// stands for the one package of the registry whose own name it is (<see cref="FrogToolNames.FromRegistry"/>),
    /// said before anything is resolved. Its consent is the one every install asks.
    /// </summary>
    private async Task<(string Name, string? Range)> RegistrySpec(IFrogRegistry registry, string spec)
    {
        if (!FrogToolNames.IsShort(spec))
            return ParseSpec(spec);
        (string shortName, string? range) = SplitRange(spec);
        if (!FrogToolNames.IsValidShort(shortName))
        {
            throw new CliUsageException($"'{shortName}' is not a package name: owner.name, or its own part alone " +
                "(lowercase letters, digits and _, starting with a letter).");
        }
        // An old name without owner is still a package: it is installed as before, or where it moved.
        if (await registry.GetIndexAsync(shortName) is { } exact)
        {
            if (exact.MovedTo is not { } moved)
                return ParseSpec(spec);
            _out.Line(_out.Dim($"  {shortName} moved to {moved}"));
            return ParseSpec(range is null ? moved : moved + "@" + range);
        }
        FrogToolNameMatch match = FrogToolNames.FromRegistry(shortName, await registry.SearchAsync(shortName));
        string package = match.Package ?? throw new FrogPackageException(match.Refusal!,
            match.Candidates.Count > 1
                ? "Name one: " + string.Join("  ", match.Candidates.Select(candidate => "frog tool install " + candidate))
                : $"Search for it: frog search {shortName}  (registry {DisplayRegistry(registry)})");
        _out.Line(_out.Dim($"  {shortName} is {package}"));
        return ParseSpec(range is null ? package : package + "@" + range);
    }

    /// <summary>
    /// An installed tool: <c>owner.name[@range]</c> as written, or the short name or a command of one installed
    /// (<see cref="FrogToolNames.Installed"/>).
    /// </summary>
    private (string Name, string? Range) InstalledSpec(string spec)
    {
        if (!FrogToolNames.IsShort(spec))
            return ParseSpec(spec);
        (string shortName, string? range) = SplitRange(spec);
        FrogToolNameMatch match = FrogToolNames.Installed(shortName, FrogToolInstaller.Installed(ToolPaths));
        string package = match.Package ?? throw new FrogPackageException(match.Refusal!, "See them: frog tool list");
        if (package != shortName)
            _out.Line(_out.Dim($"  {shortName} is {package}"));
        return ParseSpec(range is null ? package : package + "@" + range);
    }

    private static (string Name, string? Range) SplitRange(string spec)
    {
        int at = spec.IndexOf('@');
        return at < 0 ? (spec, null) : (spec[..at], spec[(at + 1)..]);
    }

    private async Task<string> LatestRange(IFrogRegistry registry, string name)
    {
        FrogPackageIndex index = await registry.GetIndexAsync(name) ?? throw new FrogResolutionException(
            $"Package '{name}' does not exist in the registry {DisplayRegistry(registry)}.", null, "Search for it: frog search " + name);
        if (index.MovedTo is { } moved)
            throw new FrogPackageException($"'{name}' moved to '{moved}'.", $"frog tool install {moved}");
        if (index.Latest is null)
            throw new FrogPackageException($"'{name}' has no published version.");
        TimeSpan cooldown = _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(registry);
        (FrogPublishedVersion? usable, IReadOnlyList<FrogHeldBackVersion> held) = FrogCooldown.Latest(index, cooldown, DateTimeOffset.UtcNow);
        if (usable is null)
        {
            FrogHeldBackVersion newest = held[0];
            throw new FrogPackageException(
                $"Every version of '{name}' was published less than {FrogFormat.Age(FrogCooldown.Default)} ago " +
                $"(the newest, {newest.Version}, {FrogFormat.Age(newest.Age)} ago).\nfrog waits before using a new version, " +
                "so that one published from a hijacked account can be caught and yanked first.",
                $"Name it to take it now: frog tool install {name}@{newest.Version} --allow-new");
        }
        return "^" + usable.Version;
    }

    /// <summary>The registry of a tool: <c>--registry</c>, else the one it was installed from, else the default.</summary>
    private IFrogRegistry OpenToolRegistry(FrogToolReceipt? receipt) =>
        _args.Value("registry") is null && receipt?.Registry is { } recorded ? FrogRegistries.Open(recorded) : OpenRegistry(null);

    /// <summary><c>--registry</c> as a receipt may record it: a folder, or a URL without credentials.</summary>
    private string? StorableRegistry()
    {
        string? flag = _args.Value("registry");
        if (flag is null)
            return null;
        if (!flag.Contains("://", StringComparison.Ordinal))
            flag = Path.GetFullPath(flag);
        return FrogToolRegistry.IsStorable(flag) ? flag : null;
    }

    private static bool OnPath(string folder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(entry =>
            {
                try
                {
                    return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.Trim('"'))), full, comparison);
                }
                catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return false;
                }
            });
    }

    // ───────────────────────────── uninstall / list / relink ─────────────────────────────

    private int ToolUninstall(string[] names)
    {
        if (names.Length == 0)
            throw new CliUsageException("name the tool to remove: frog tool uninstall alice.fmt  (a project's command: frog tool uninstall --shim pond)");
        FrogLaunchers launchers = new();
        if (_args.Flag("shim"))
        {
            using IDisposable guard = ToolPaths.Lock();
            FrogToolIndex index = FrogToolIndex.Load(ToolPaths);
            List<string> removed = [];
            foreach (string name in names)
            {
                if (!index.RemoveShim(name))
                    throw new FrogPackageException($"'{name}' is not a project's command in your shell.", "See them: frog tool list");
                // The launcher stays while an installed tool still has the name.
                if (!index.Entries.ContainsKey(name))
                    launchers.Remove(ToolPaths, name);
                removed.Add(_out.Red("- ") + name);
            }
            index.Save(ToolPaths);
            Succeed("Removed from your shell", removed);
            return 0;
        }
        foreach (string spec in names)
        {
            (string name, _) = InstalledSpec(spec);
            FrogToolReceipt receipt = FrogToolInstaller.Uninstall(ToolPaths, name, launchers);
            Succeed($"Removed {receipt.Package} {receipt.Version}",
                receipt.Commands.Select(command => _out.Red("- ") + command.Name).ToArray());
        }
        return 0;
    }

    private int ToolList()
    {
        FrogToolReceipt[] tools = FrogToolInstaller.Installed(ToolPaths).ToArray();
        IReadOnlySet<string> shims = File.Exists(ToolPaths.CommandsIndex) ? FrogToolIndex.Load(ToolPaths).Shims : new HashSet<string>();
        if (_args.Flag("json"))
        {
            _out.Line(System.Text.Json.JsonSerializer.Serialize(new
            {
                tools = tools.Select(tool => new
                {
                    package = tool.Package,
                    version = tool.Version,
                    range = tool.Range,
                    commands = tool.Commands.Select(command => command.Name),
                    capabilities = tool.Capabilities,
                }),
                projectCommands = shims,
            }));
            return 0;
        }
        if (tools.Length == 0 && shims.Count == 0)
        {
            _out.Line("No tools installed. Install one: " + Code("frog tool install <package>"));
            return 0;
        }
        if (shims.Count > 0)
        {
            _out.Line(_out.Bold("Projects' commands in your shell") + "  " + _out.Dim("(the project you are in decides; frog tool which <name>)"));
            _out.Line("  " + string.Join("  ", shims.Select(Code)));
        }
        foreach (FrogToolReceipt tool in tools)
        {
            _out.Line(_out.Bold(tool.Package) + " " + _out.Dim(tool.Version + "  (" + tool.Range + ")") +
                (tool.Capabilities.Count == 0 ? "" : "  " + _out.Dim("may use " + string.Join(", ", tool.Capabilities))));
            foreach (FrogToolCommand command in tool.Commands)
                _out.Line("  " + Terminal.PadVisible(Code(command.Name), 20) + "  " + _out.Dim(command.Description ?? command.Function));
        }
        return 0;
    }

    private int ToolRelink()
    {
        FrogLaunchers launchers = new();
        launchers.Check(ToolPaths);
        // --prune: a project's command no recorded project (still on disk) answers to any more leaves the shell.
        FrogProjectToolTrust? trust = _args.Flag("prune") ? FrogProjectToolTrust.Load(ToolPaths) : null;
        IReadOnlyList<FrogToolReceipt> receipts = FrogToolInstaller.Relink(ToolPaths, launchers,
            trust is null ? null : trust.AnyProjectAnswers);
        Succeed("Commands written again", receipts.SelectMany(receipt => receipt.Commands.Select(command =>
            Code(command.Name) + " " + _out.Dim(receipt.Package + " " + receipt.Version))).ToArray());
        return 0;
    }

    /// <summary>After frog replaced itself: the Windows launchers are links to the frog that was there before.</summary>
    private void RelinkAfterSelfUpdate()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(ToolPaths.CommandsIndex))
            return;
        try
        {
            IReadOnlyList<FrogToolReceipt> receipts = FrogToolInstaller.Relink(ToolPaths, new FrogLaunchers());
            if (receipts.Count > 0)
                _out.Line("  " + _out.Dim($"{FrogFormat.Count(receipts.Count, "tool's commands", "tools' commands")} linked to the new frog"));
        }
        catch (Exception exception) when (exception is FrogPackageException or IOException or UnauthorizedAccessException)
        {
            Warn("the tools' commands still run the previous frog: " + exception.Message + " (frog tool relink)");
        }
    }

    // ───────────────────────────── bare names: shim and which ─────────────────────────────

    private enum ShimKind { Project, Global, Blocked, None }

    /// <summary>What typing <c>name</c> here runs, and why, step by step.</summary>
    private sealed record ShimResolution(ShimKind Kind, IReadOnlyList<string> Steps, string? Message = null, string? Hint = null,
        string? Project = null, string? Tool = null, string? Command = null, string? Version = null, string Error = "not-found");

    /// <summary>
    /// The refusals of a command whose tool declares <c>json-errors</c> and whose arguments hold <c>--json</c>: one
    /// JSON line on standard output, the envelope then <c>error</c>, <c>message</c>, <c>command</c> (<see cref="Fail"/>).
    /// </summary>
    private sealed class JsonRefusal(IReadOnlyList<FletJsonErrorField> envelope, string command)
    {
        public IReadOnlyList<FletJsonErrorField> Envelope { get; } = envelope;
        public string Command { get; } = command;
        public string Error { get; set; } = "refused";
    }

    private JsonRefusal? _jsonRefusal;

    /// <summary>
    /// From here on, frog's refusals are JSON when the tool of <paramref name="packageFolder"/> declares
    /// <c>json-errors</c> and the command's arguments hold <c>--json</c>; <paramref name="label"/> is how it was called.
    /// </summary>
    private void ExpectJsonRefusals(string packageFolder, string label)
    {
        if (_jsonRefusal is not null || !_args.Passthrough.Contains("--json", StringComparer.Ordinal))
            return;
        IReadOnlyList<FletJsonErrorField> envelope;
        try
        {
            envelope = FletProjectManifest.FindIn(packageFolder) is null ? [] : FrogToolInstaller.ReadPackage(packageFolder).JsonErrors;
        }
        catch (Exception exception) when (exception is FrogPackageException or IOException or UnauthorizedAccessException)
        {
            return;
        }
        if (envelope.Count == 0)
            return;
        string command = string.Join(" ", [label, .. _args.Passthrough.TakeWhile(argument => !argument.StartsWith('-'))]);
        _jsonRefusal = new JsonRefusal(envelope, command);
    }

    /// <summary>Writes a refusal as the tool's JSON; false when the command did not ask for it.</summary>
    private bool TryWriteJsonRefusal(string title, string? hint)
    {
        if (_jsonRefusal is not { } refusal)
            return false;
        using MemoryStream stream = new();
        using (System.Text.Json.Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            foreach (FletJsonErrorField field in refusal.Envelope)
            {
                if (field.IsNumber)
                    writer.WriteNumber(field.Name, long.Parse(field.Value, System.Globalization.CultureInfo.InvariantCulture));
                else
                    writer.WriteString(field.Name, field.Value);
            }
            writer.WriteString("error", refusal.Error);
            writer.WriteString("message", hint is null ? title : title.TrimEnd('.') + ". " + hint);
            writer.WriteString("command", refusal.Command);
            writer.WriteEndObject();
        }
        Console.Out.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
        Console.Out.Flush();
        return true;
    }

    /// <summary>
    /// The project around the current folder decides first: if it declares a tool with the command, that tool runs at
    /// the version <c>frog.lock</c> pins — only when this frog installed its folder here and nothing changed since
    /// (<see cref="FrogProjectTools.IsTrusted"/>); else nothing runs and <c>frog install</c> is the way. Never a
    /// download. Then the installed tool with that name, then nothing.
    /// </summary>
    private ShimResolution ResolveShim(string name)
    {
        List<string> steps = [];
        string cwd = Environment.CurrentDirectory;
        string? root = FrogProject.FindRoot(cwd);
        if (root is not null)
        {
            steps.Add($"project: {root}");
            FrogProject project;
            try
            {
                project = LoadProject(root);
            }
            catch (FrogPackageException exception)
            {
                return new ShimResolution(ShimKind.Blocked, steps, $"{FletProjectManifest.DefaultFileName} of {root} does not read: {exception.Message}",
                    "Fix it, or run the command from another folder.", Error: "manifest");
            }
            FrogProjectToolTrust trust = FrogProjectToolTrust.Load(ToolPaths);
            FletDependencyLock? lockFile = project.ReadLock();
            foreach (FletProjectDependency tool in project.Package.Tools)
            {
                FrogToolReceipt? receipt = FrogProjectTools.ReadReceipt(root, tool.Name);
                bool answers = receipt?.Commands.Any(command => command.Name == name) ??
                               (trust.Find(root, tool.Name)?.Commands.Contains(name, StringComparer.Ordinal) == true ||
                                FletPackageNaming.ShortName(tool.Name) == name);
                if (!answers)
                    continue;
                steps.Add($"declares {tool.Name} {tool.Requirement}, which has the command {name}");
                if (lockFile is null || !lockFile.Tools.TryGetValue(tool.Name, out FletDependencyLock? locked) ||
                    !locked.Requires.TryGetValue(tool.Name, out string? range) || range != tool.Requirement)
                {
                    return new ShimResolution(ShimKind.Blocked, steps, $"{tool.Name} is declared by this project but not in its frog.lock.",
                        "Run frog install: it resolves it and asks about what it may reach.", root, tool.Name, Error: "not-locked");
                }
                string version = locked.Find(tool.Name)?.Version ?? "?";
                steps.Add($"frog.lock pins {tool.Name} {version}");
                if (receipt is null || !FrogProjectTools.IsReady(root, tool.Name, locked))
                {
                    return new ShimResolution(ShimKind.Blocked, steps, $"{tool.Name} {version} is declared by this project but not installed.",
                        "Run frog install (the command never downloads anything itself).", root, tool.Name, Version: version, Error: "not-installed");
                }
                if (!FrogProjectTools.IsTrusted(trust, root, tool.Name, locked))
                {
                    return new ShimResolution(ShimKind.Blocked, steps,
                        $"{tool.Name} {version} in .frog/tools is not what frog installed for you here, or its files changed since.",
                        "Run frog install: it installs it again from frog.lock, checked against its checksums.", root, tool.Name, Version: version, Error: "untrusted");
                }
                steps.Add("installed here by this frog, files unchanged");
                string command = receipt.Commands.First(candidate => candidate.Name == name).Command;
                return new ShimResolution(ShimKind.Project, steps, Project: root, Tool: tool.Name, Command: command, Version: version);
            }
            steps.Add($"declares no tool with the command {name}");
        }
        else
        {
            steps.Add("no project around this folder");
        }
        FrogToolIndex index = File.Exists(ToolPaths.CommandsIndex) ? FrogToolIndex.Load(ToolPaths) : new FrogToolIndex();
        if (index.Entries.TryGetValue(name, out (string Tool, string Command) entry))
        {
            string? version = FrogToolInstaller.ReadReceipt(ToolPaths, entry.Tool)?.Version;
            steps.Add($"installed for your account: {entry.Tool} {version}");
            return new ShimResolution(ShimKind.Global, steps, Tool: entry.Tool, Command: entry.Command, Version: version);
        }
        steps.Add($"no tool installed for your account has the command {name}");
        return new ShimResolution(ShimKind.None, steps, $"Nothing here answers to '{name}'.",
            $"In a project: tools {{ owner.{name} = \"^1.0\" }} in {FletProjectManifest.DefaultFileName}, then frog install. " +
            $"For your account: frog tool install <owner>.{name}");
    }

    /// <summary><c>frog tool shim &lt;name&gt; -- args…</c>: what every launcher of <c>~/.frog/bin</c> runs.</summary>
    private async Task<int> ToolShim(string[] words)
    {
        if (words.Length != 1 || !FletCommandNames.IsValid(words[0]))
            throw new CliUsageException("frog tool shim <name> -- <arguments>: what a command of ~/.frog/bin runs.");
        string name = words[0];
        ShimResolution resolution = ResolveShim(name);
        if (resolution.Tool is { } shimTool)
        {
            string toolFolder = resolution.Project is { } project ? FrogProjectTools.Folder(project, shimTool) : ToolPaths.Tool(shimTool);
            ExpectJsonRefusals(FletPackageLayout.PackageDirectory(toolFolder, shimTool), name);
        }
        if (_jsonRefusal is not null && resolution.Kind is ShimKind.Blocked or ShimKind.None)
            _jsonRefusal.Error = resolution.Error;
        switch (resolution.Kind)
        {
            case ShimKind.Project:
            {
                string folder = FrogProjectTools.Folder(resolution.Project!, resolution.Tool!);
                FrogToolReceipt receipt = FrogProjectTools.ReadReceipt(resolution.Project!, resolution.Tool!)!;
                if (!MayRun(receipt, folder, $"Accept it once in a terminal ({name}), or: frog install --allow-native-tool {resolution.Tool}"))
                    return FailureExitCode;
                return await RunToolCommand(folder, FrogToolEntry.EntryFile(folder, resolution.Command!), receipt.Sandbox,
                    Path.Combine(folder, "data"), $"{resolution.Tool}:{resolution.Command}");
            }
            case ShimKind.Global:
                return await ToolExec([resolution.Tool!, resolution.Command!]);
            default:
                Fail($"{name}: " + resolution.Message, string.Join("\n", resolution.Steps), resolution.Hint);
                return FailureExitCode;
        }
    }

    /// <summary><c>frog tool which &lt;name&gt; [--json]</c>: what typing the name here would run, and why.</summary>
    private int ToolWhich(string[] words)
    {
        if (words.Length != 1 || !FletCommandNames.IsValid(words[0]))
            throw new CliUsageException("frog tool which <name> [--json]: what typing the name here would run, and why.");
        string name = words[0];
        ShimResolution resolution = ResolveShim(name);
        FrogShadowContext context = new()
        {
            Bin = ToolPaths.Bin,
            Index = File.Exists(ToolPaths.CommandsIndex) ? FrogToolIndex.Load(ToolPaths) : new FrogToolIndex()
        };
        string[] elsewhere = FrogCommandShadowing.OnPath(name, context).ToArray();
        bool inShell = context.Index.Has(name);
        if (_args.Flag("json"))
        {
            _out.Line(System.Text.Json.JsonSerializer.Serialize(new
            {
                name,
                runs = resolution.Kind switch
                {
                    ShimKind.Project => "project",
                    ShimKind.Global => "installed",
                    ShimKind.Blocked => "refused",
                    _ => "nothing"
                },
                project = resolution.Project,
                tool = resolution.Tool,
                version = resolution.Version,
                command = resolution.Command,
                inShell,
                otherPrograms = elsewhere,
                steps = resolution.Steps,
                message = resolution.Message,
                hint = resolution.Hint,
            }));
            return resolution.Kind is ShimKind.Project or ShimKind.Global ? 0 : FailureExitCode;
        }
        foreach (string step in resolution.Steps)
            _out.Line("  " + _out.Dim("· ") + step);
        switch (resolution.Kind)
        {
            case ShimKind.Project:
                _out.Line(_out.Green("→ ") + $"{name} runs {resolution.Tool} {resolution.Version} of this project");
                break;
            case ShimKind.Global:
                _out.Line(_out.Green("→ ") + $"{name} runs {resolution.Tool} {resolution.Version}, installed for your account");
                break;
            default:
                _out.Line(_out.Yellow("→ ") + resolution.Message);
                if (resolution.Hint is not null)
                    _out.Line("  " + _out.Dim(resolution.Hint));
                break;
        }
        if (!inShell && resolution.Kind is ShimKind.Project or ShimKind.Global)
            _out.Line("  " + _out.Dim($"{name} is not in your shell ({DisplayPath(ToolPaths.Bin)}): frog x {name} runs it."));
        foreach (string program in elsewhere)
            _out.Line("  " + _out.Dim($"also on your PATH: {program} (the first folder of PATH wins)"));
        return resolution.Kind is ShimKind.Project or ShimKind.Global ? 0 : FailureExitCode;
    }

    // ───────────────────────────── running a command ─────────────────────────────

    /// <summary><c>frog tool exec &lt;owner.name&gt; &lt;command&gt; -- args…</c>: what a launcher runs.</summary>
    private async Task<int> ToolExec(string[] words)
    {
        if (words.Length != 2)
            throw new CliUsageException("frog tool exec <package> <command> -- <arguments>: what a tool's launcher runs.");
        (string name, _) = ParseSpec(words[0]);
        ExpectJsonRefusals(FletPackageLayout.PackageDirectory(ToolPaths.Tool(name), name), words[1]);
        FrogToolReceipt receipt = FrogToolInstaller.ReadReceipt(ToolPaths, name) ??
            throw new FrogPackageException($"{name} is not installed.", $"Install it again: frog tool install {name}");
        FrogToolCommand command = receipt.Commands.FirstOrDefault(candidate => candidate.Command == words[1]) ??
            throw new FrogPackageException($"{name} {receipt.Version} has no command '{words[1]}'.", "frog tool relink rewrites the commands.");
        string folder = ToolPaths.Tool(name);
        if (!MayRun(receipt, folder, $"Accept it in a terminal (run {command.Name} there); if you did not change it, install it again: frog tool uninstall {name}, then frog tool install {name} --allow-native-tool {name}"))
            return FailureExitCode;
        return await RunToolCommand(folder, FrogToolEntry.EntryFile(folder, command.Command), receipt.Sandbox,
            ToolPaths.Data(name), $"{name}:{command.Command}");
    }

    /// <summary>
    /// <c>frog x &lt;command&gt; [args…]</c>: a command of a tool the project declares, or of a package it depends on,
    /// at the version <c>frog.lock</c> pins. Never resolves a version: what is not locked needs <c>frog install</c>.
    /// Outside a project, or when the project has no command of that name, a tool installed for the account
    /// (<c>frog tool install</c>) runs, as its launcher would.
    /// </summary>
    private async Task<int> X()
    {
        string wanted = _args.Positionals.FirstOrDefault() ?? (_args.Flag("list") ? "--list" :
            throw new CliUsageException("name the command: frog x fmt [arguments]  (frog x --list shows them)"));
        if (FrogProject.FindRoot(Environment.CurrentDirectory) is null)
        {
            if (wanted == "--list" || _args.Flag("list"))
                return ListInstalledCommands();
            return await XInstalled(wanted) ?? throw new FrogPackageException(
                $"No tool installed for you has a command '{wanted}', and this folder is in no project.",
                "Install one: frog tool install <name>  (frog tool list shows them)");
        }
        FrogProject project = LoadProject(Environment.CurrentDirectory);
        FletDependencyLock? lockFile = project.ReadLock();
        IReadOnlyList<FletProjectDependency> declared = project.Package.Tools;
        if (declared.Count > 0 && (lockFile is null || !lockFile.MatchesTools(declared)))
        {
            throw new FrogPackageException($"The tools of {FletProjectManifest.DefaultFileName} are not all in frog.lock.",
                "Run frog install: it resolves them and asks about what they may reach.");
        }

        // Every command in reach: the project's tools, then its direct dependencies.
        List<(string Package, FletPackageCommand Command, bool Tool)> candidates = [];
        foreach (FletProjectDependency tool in declared)
        {
            FletDependencyLock locked = lockFile!.Tools[tool.Name];
            FrogProjectToolTrust trust = FrogProjectToolTrust.Load(ToolPaths);
            if (!FrogProjectTools.IsTrusted(trust, project.Directory, tool.Name, locked))
            {
                // Locked: fetched as the lock says (versions, checksums, signers), nothing resolved; said, since it may
                // download. A folder in place that this frog did not install, or whose files changed, is replaced.
                _out.Error(_out.Dim(FrogProjectTools.IsReady(project.Directory, tool.Name, locked)
                    ? $"  {tool.Name} in .frog/tools is not what frog installed here; installing it again from frog.lock…"
                    : $"  Putting {tool.Name} {locked.Find(tool.Name)?.Version} in place, as frog.lock pins it…"));
                using RegistryScope scope = new(OpenRegistry(project));
                FrogProjectTool done = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
                {
                    ProjectDirectory = project.Directory,
                    Tool = tool,
                    Locked = locked,
                    Registry = scope.Registry,
                    Cache = new FrogCache(FrogPaths.Cache),
                    Reinstall = true,
                });
                RecordTrust(project.Directory, tool.Name, done);
            }
            string toolPackage = FletPackageLayout.PackageDirectory(FrogProjectTools.Folder(project.Directory, tool.Name), tool.Name);
            candidates.AddRange(FrogToolInstaller.ReadPackage(toolPackage).Commands.Select(command => (tool.Name, command, true)));
        }
        // A dependency's folder: its own for a path dependency (dependencies { lily.app { path = "…" } }), else where
        // frog install put it.
        string DependencyFolder(string name) => lockFile?.Find(name) is { } locked
            ? FletPackageLayout.PackageRoot(project.Directory, locked)
            : FletPackageLayout.PackageDirectory(project.Directory, name);
        // A dependency not in place yet may have the command: no installed tool stands in for it.
        List<string> notInPlace = [];
        foreach (FletProjectDependency dependency in project.Manifest.Dependencies)
        {
            string folder = DependencyFolder(dependency.Name);
            if (!Directory.Exists(folder))
                notInPlace.Add(dependency.Name);
            if (FletProjectManifest.FindIn(folder) is null)
                continue;
            foreach (FletPackageCommand command in FrogToolInstaller.ReadPackage(folder).Commands)
                candidates.Add((dependency.Name, command, false));
        }

        if (wanted == "--list" || _args.Flag("list"))
        {
            foreach ((string package, FletPackageCommand command, bool tool) in candidates)
                _out.Line("  " + Terminal.PadVisible(Code(command.Name), 20) + "  " + _out.Dim(package + (tool ? " (tool)" : "")));
            return ListInstalledCommands();
        }

        string? owner = null;
        string commandName = wanted;
        int colon = wanted.IndexOf(':');
        if (colon > 0)
        {
            owner = wanted[..colon];
            commandName = wanted[(colon + 1)..];
        }
        var matches = candidates.Where(candidate => candidate.Command.Name == commandName &&
            (owner is null || candidate.Package == owner)).ToList();
        // The tools installed for the account come after the project's own commands, and only when the project
        // cannot have the command: every dependency in place, and no `owner:` naming one of its packages.
        bool ownerInProject = owner is not null && (declared.Any(tool => tool.Name == owner) ||
            project.Manifest.Dependencies.Any(dependency => dependency.Name == owner));
        if (matches.Count == 0 && notInPlace.Count > 0)
        {
            throw new FrogPackageException($"No package in place has a command '{wanted}', and {string.Join(", ", notInPlace)} " +
                (notInPlace.Count == 1 ? "is" : "are") + " not installed yet.", "Run frog install, then frog x " + wanted + " again.");
        }
        if (matches.Count == 0 && !ownerInProject && await XInstalled(wanted) is { } installedExit)
            return installedExit;
        if (matches.Count == 0)
        {
            throw new FrogPackageException($"No package of this project has a command '{wanted}'.",
                candidates.Count == 0
                    ? $"Declare a tool in {FletProjectManifest.DefaultFileName} (tools {{ alice.fmt = \"^1.4\" }}), then frog install."
                    : "Its commands: " + string.Join(", ", candidates.Select(candidate => candidate.Command.Name).Distinct()));
        }
        if (matches.Count > 1)
        {
            throw new FrogPackageException($"Several packages have a command '{commandName}'.",
                "Name one: " + string.Join("  ", matches.Select(match => $"frog x {match.Package}:{commandName}")));
        }
        (string chosen, FletPackageCommand chosenCommand, bool isTool) = matches[0];
        ExpectJsonRefusals(isTool
            ? FletPackageLayout.PackageDirectory(FrogProjectTools.Folder(project.Directory, chosen), chosen)
            : DependencyFolder(chosen), "frog x " + wanted);

        if (isTool)
        {
            string folder = FrogProjectTools.Folder(project.Directory, chosen);
            FrogToolReceipt receipt = FrogProjectTools.ReadReceipt(project.Directory, chosen) ??
                throw new FrogPackageException($"{chosen} is not in place.", "Run frog install.");
            FrogToolCommand command = receipt.Commands.FirstOrDefault(candidate => candidate.Command == commandName) ??
                throw new FrogPackageException($"{chosen} {receipt.Version} has no command '{commandName}'.",
                    "Its commands: " + string.Join(", ", receipt.Commands.Select(candidate => candidate.Command)));
            if (!MayRun(receipt, folder, $"Accept it once in a terminal (frog x {commandName}), or: frog x --allow-native-tool {chosen} {commandName}"))
                return FailureExitCode;
            return await RunToolCommand(folder, FrogToolEntry.EntryFile(folder, command.Command), receipt.Sandbox,
                Path.Combine(folder, "data"), $"{chosen}:{command.Command}");
        }

        // A dependency's command: compiled in the project, the package's code held to what frog.lock grants it.
        if (lockFile?.Find(chosen) is null)
            throw new FrogPackageException($"{chosen} is not in frog.lock.", "Run frog install.");
        // A dependency's command runs with the project's grants, with no consent of its own: nothing that starts
        // programs or runs native code. Such a command runs as a tool, where those rules apply.
        string[] beyond = Closure(lockFile, chosen)
            .SelectMany(package => package.GrantedCapabilities.Where(capability => capability == FletCapabilities.Ffi || (capability == FletCapabilities.Process && !FrogToolPolicy.ToolsMayStartPrograms))
                .Select(capability => $"{package.Name} {package.Version}: {capability}"))
            .ToArray();
        if (beyond.Length > 0)
        {
            throw new FrogPackageException($"The command {chosenCommand.Name} of {chosen} would run with {string.Join(", ", beyond)}.",
                $"A dependency's command cannot start programs or run native code. Declare it as a tool: tools {{ {chosen} = \"…\" }}, then frog install.");
        }
        string packageFolder = DependencyFolder(chosen);
        string entries = Path.Combine(project.Directory, FletPackageLayout.StateDirectory, "x", chosen);
        FrogToolEntry.WriteEntries(entries, packageFolder, chosen, [chosenCommand]);
        FletCommandSandbox sandbox = FrogToolInstaller.ReadPackage(packageFolder).Sandbox;
        return await RunToolCommand(project.Directory, FrogToolEntry.EntryFile(entries, chosenCommand.Name), sandbox,
            Path.Combine(project.Directory, FletPackageLayout.StateDirectory, "data", chosen), $"{chosen}:{chosenCommand.Name}");
    }

    /// <summary>
    /// <c>frog x</c> on the tools installed for the account: the one with a command <paramref name="wanted"/>
    /// (<c>owner.name:command</c> to pick one), run as <c>frog tool exec</c> runs it; null when none has it.
    /// </summary>
    private async Task<int?> XInstalled(string wanted)
    {
        string? owner = null;
        string commandName = wanted;
        int colon = wanted.IndexOf(':');
        if (colon > 0)
        {
            owner = wanted[..colon];
            commandName = wanted[(colon + 1)..];
        }
        IReadOnlyList<FrogToolReceipt> found = FrogToolNames.WithCommand(commandName,
            FrogToolInstaller.Installed(ToolPaths).Where(receipt => owner is null || receipt.Package == owner));
        if (found.Count == 0)
            return null;
        if (found.Count > 1)
        {
            throw new FrogPackageException($"Several tools installed for you have a command '{commandName}'.",
                "Name one: " + string.Join("  ", found.Select(receipt => $"frog x {receipt.Package}:{commandName}")));
        }
        FrogToolReceipt receipt = found[0];
        FrogToolCommand command = FrogToolNames.CommandOf(receipt, commandName)!;
        string folder = ToolPaths.Tool(receipt.Package);
        _out.Error(_out.Dim($"  {commandName}: {receipt.Package} {receipt.Version}, installed for you"));
        ExpectJsonRefusals(FletPackageLayout.PackageDirectory(folder, receipt.Package), "frog x " + wanted);
        if (!MayRun(receipt, folder, $"Accept it in a terminal (run {command.Name} there); if you did not change it, install it again: frog tool uninstall {receipt.Package}, then frog tool install {receipt.Package} --allow-native-tool {receipt.Package}"))
            return FailureExitCode;
        return await RunToolCommand(folder, FrogToolEntry.EntryFile(folder, command.Command), receipt.Sandbox,
            ToolPaths.Data(receipt.Package), $"{receipt.Package}:{command.Command}");
    }

    /// <summary>The commands of the tools installed for the account, under <c>frog x --list</c>.</summary>
    private int ListInstalledCommands()
    {
        foreach (FrogToolReceipt receipt in FrogToolInstaller.Installed(ToolPaths).OrderBy(receipt => receipt.Package, StringComparer.Ordinal))
        {
            foreach (FrogToolCommand command in receipt.Commands)
                _out.Line("  " + Terminal.PadVisible(Code(command.Name), 20) + "  " + _out.Dim(receipt.Package + " (installed)"));
        }
        return 0;
    }

    /// <summary>
    /// Compiles a command's entry module and runs it on the VM with the arguments after <c>--</c>, within the
    /// sandbox: the folders it names (<c>cwd</c>, <c>project</c>, <c>data</c>, <c>temp</c>), the endpoints and the
    /// variables. The exit code is the function's <c>Int</c>.
    /// </summary>
    private async Task<int> RunToolCommand(string projectFolder, string entry, FletCommandSandbox sandbox, string dataFolder, string label)
    {
        if (!File.Exists(entry))
            throw new FrogPackageException($"The command {label} is not in place ({DisplayPath(entry)} is missing).", "Install the tool again.");
        string cwd = Environment.CurrentDirectory;
        string? temp = null;
        try
        {
            string? Folder(string word)
            {
                switch (word)
                {
                    case "cwd":
                        return cwd;
                    case "project":
                        return FrogProject.FindRoot(cwd);
                    case "data":
                        Directory.CreateDirectory(dataFolder);
                        return dataFolder;
                    case "temp":
                        temp ??= Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "frog-tool-" + Guid.NewGuid().ToString("N")[..12])).FullName;
                        return temp;
                    default:
                        throw new FrogPackageException($"The sandbox of {label} names '{word}', which is not a place frog knows.");
                }
            }
            FletRuntimeGrants grants = FletRuntimeGrants.Create(cwd,
                net: sandbox.Net.Count == 0 ? null : sandbox.Net,
                writeFolders: sandbox.Fs.Select(Folder).OfType<string>().ToArray(),
                readFolders: sandbox.FsRead.Select(Folder).OfType<string>().ToArray(),
                env: sandbox.Env.Count == 0 ? null : sandbox.Env,
                holder: "the tool " + label);

            FrogProject? project = FrogProject.FindRoot(Path.GetDirectoryName(entry)!) is { } root ? FrogProject.LoadExact(root) : null;
            FletEventLoop loop = new();
            using HttpFletModule http = new(loop, Console.Out);
            StandardCliModule cli = new(_args.Passthrough.ToArray(), Console.Error, Console.In, frogPath: FrogLaunchers.FrogExecutable());
            FletHost host = CreateHost(Console.Out, InstalledNativeLibraries(project), http,
                projectRoot: project?.Directory ?? projectFolder, grants: grants, cli: cli);
            FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
            if (!compilation.IsSuccess)
            {
                Console.Out.Flush();
                PrintDiagnostics(compilation.Diagnostics);
                Fail($"{label} does not compile", null, "Install the tool again, or tell its author.");
                return FailureExitCode;
            }

            using FletVirtualMachine machine = new(compilation.Module!, host);
            FletExecutionOptions options = new() { InstructionBudget = long.MaxValue };
            http.AttachRuntime(machine);
            http.HandlerExecutionOptions = options;
            FletExecutionResult result = machine.Execute(options);
            if (result.IsSuccess)
                result = machine.InvokeFunction(FrogToolEntry.FunctionName, ReadOnlySpan<FletValue>.Empty, options);
            Console.Out.Flush();
            if (!result.IsSuccess)
            {
                if (result.Error is { } error)
                    PrintRuntimeError(error);
                return RuntimeErrorExitCode;
            }
            int code = result.Value.Kind == FletValueKind.Integer
                ? (int)Math.Clamp(result.Value.AsInteger(), int.MinValue, int.MaxValue)
                : 0;
            if (http.IsServing)
                Serve(new RunContext(entry, compilation.Module!, host, long.MaxValue, null, null, http, loop, []));
            await Console.Out.FlushAsync();
            return code;
        }
        finally
        {
            if (temp is not null)
            {
                try
                {
                    Directory.Delete(temp, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A file the command left open: the system's temporary folder cleans it up.
                }
            }
        }
    }

    // ───────────────────────────── project tools at install ─────────────────────────────

    /// <summary>
    /// After <c>frog install</c>: puts the project's tools in place, resolving those not in <c>frog.lock</c> yet
    /// (capabilities asked about as for dependencies), and records their locks under <c>"tools"</c>.
    /// </summary>
    private async Task<IReadOnlyList<string>> InstallProjectTools(FrogProject project, IFrogRegistry registry)
    {
        IReadOnlyList<FletProjectDependency> declared = project.Package.Tools;
        FrogProjectTools.RemoveUndeclared(project.Directory, declared.Select(tool => tool.Name));
        ForgetUndeclared(project.Directory, declared);
        if (declared.Count == 0)
            return [];
        FletDependencyLock current = project.ReadLock() ?? throw new FrogPackageException("frog.lock is missing after the install.");
        Dictionary<string, FletDependencyLock> locks = new(current.Tools, StringComparer.Ordinal);
        List<string> lines = [];
        List<FrogToolReceipt> receipts = [];
        List<string> skillWarnings = [];
        FrogProjectToolTrust trust = FrogProjectToolTrust.Load(ToolPaths);
        foreach (FletProjectDependency tool in declared)
        {
            FletDependencyLock? locked = locks.TryGetValue(tool.Name, out FletDependencyLock? existing) &&
                                         existing.Requires.TryGetValue(tool.Name, out string? range) && range == tool.Requirement
                ? existing
                : null;
            if (locked is null && _args.Flag("frozen"))
                throw new FrogPackageException($"The tool {tool.Name} is not in frog.lock (--frozen changes nothing).", "Run frog install without --frozen.");
            // A folder in place that this frog did not install (copied, committed) or whose files changed: installed again.
            bool reinstall = locked is not null && FrogProjectTools.IsReady(project.Directory, tool.Name, locked) &&
                             !FrogProjectTools.IsTrusted(trust, project.Directory, tool.Name, locked);
            FrogProjectTool done;
            using (RiverLoader loader = new(_out, $"Tool {tool.Name}"))
            {
                done = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
                {
                    ProjectDirectory = project.Directory,
                    Tool = tool,
                    Locked = locked,
                    Registry = registry,
                    Cache = new FrogCache(FrogPaths.Cache),
                    Cooldown = _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(registry),
                    AllowedCapabilities = AllowedCapabilities(),
                    AllowSignerChange = _args.Flag("allow-signer-change"),
                    Native = NativeOptions(loader),
                    Progress = new InstallProgress(loader),
                    ConfirmCapabilities = CanAsk
                        ? requests =>
                        {
                            loader.Complete(success: false);
                            return AskCapabilities(requests);
                        }
                        : null,
                    Reinstall = reinstall,
                });
                loader.Complete(success: true);
            }
            // Installed anew, the folder's lock holds no accepted AI skill: the ones the project accepted come back
            // when the installed bytes are the same (frog ai enable reads a changed one).
            locks[tool.Name] = done.Report is null
                ? done.Lock
                : FrogAiProject.CarryToolSkills(existing, done.Lock, tool.Name, project.Directory,
                    await PublishedSkills(registry, tool.Name, done.Receipt.Version, existing), [registry.Location], skillWarnings);
            receipts.Add(done.Receipt);
            if (done.Report is not null || trust.Find(project.Directory, tool.Name) is null)
                RecordTrust(project.Directory, tool.Name, done);
            if (FrogToolPolicy.IsNative(done.Receipt.Capabilities))
            {
                ConsentToNative(tool.Name, done.Receipt.Version, done.Folder, FrogToolPolicy.Fingerprint(done.Folder),
                    $"Accept it: frog install --allow-native-tool {tool.Name}, or run it once in a terminal.", soft: true);
            }
            if (done.Report is not null)
            {
                lines.Add(_out.Green("+ ") + $"tool {tool.Name} " + _out.Dim(done.Receipt.Version) + "  " +
                    string.Join(" ", done.Receipt.Commands.Select(command => Code("frog x " + command.Name))));
                foreach (string capability in done.Receipt.Capabilities)
                    lines.Add("    " + _out.Bold(capability) + " — " + Reach(capability, done.Receipt.Sandbox));
            }
        }
        FletDependencyLock updated = current.WithTools(locks.Where(pair => declared.Any(tool => tool.Name == pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        byte[] bytes = updated.ToBytes();
        if (!File.Exists(project.LockPath) || !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(project.LockPath)))
        {
            if (_args.Flag("frozen"))
                throw new FrogPackageException("frog.lock's tools would change (--frozen changes nothing).", "Run frog install without --frozen.");
            string temporary = project.LockPath + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, project.LockPath, overwrite: true);
            FrogAiProject.RefreshAfterInstall(project, updated, registry.Location, skillWarnings);
        }
        foreach (string warning in skillWarnings)
            Warn(warning);
        lines.AddRange(AddProjectShims(receipts));
        return lines;
    }

    /// <summary>
    /// The registry's list of a tool version's AI skills (which are held back), read only when the project accepted some
    /// of the tool's skills before; null when the registry cannot say (the accepted bytes are then kept as they are).
    /// </summary>
    private async Task<IReadOnlyList<FrogPublishedSkill>?> PublishedSkills(IFrogRegistry registry, string tool, string version, FletDependencyLock? before)
    {
        if (before?.Find(tool) is not { AiSkills.Count: > 0 } || _args.Flag("offline"))
            return null;
        try
        {
            return (await registry.GetIndexAsync(tool))?.Find(version)?.Ai;
        }
        catch (Exception exception) when (exception is FrogPackageException or HttpRequestException or IOException or TaskCanceledException)
        {
            Warn($"The registry could not be read ({exception.Message.Split('\n')[0]}): the quarantine of {tool}'s AI skills is not checked.");
            return null;
        }
    }

    /// <summary>Records that this frog installed <paramref name="done"/> for the project, as it is now.</summary>
    private static void RecordTrust(string projectDirectory, string tool, FrogProjectTool done)
    {
        using IDisposable guard = ToolPaths.Lock();
        FrogProjectToolTrust trust = FrogProjectToolTrust.Load(ToolPaths);
        trust.Record(projectDirectory, tool, new FrogProjectToolRecord(FrogProjectTools.LockHash(done.Lock),
            FrogToolPolicy.Fingerprint(done.Folder), done.Receipt.Commands.Select(command => command.Name).ToArray()));
        trust.Save(ToolPaths);
    }

    private static void ForgetUndeclared(string projectDirectory, IReadOnlyList<FletProjectDependency> declared)
    {
        if (!File.Exists(FrogProjectToolTrust.PathIn(ToolPaths)))
            return;
        using IDisposable guard = ToolPaths.Lock();
        FrogProjectToolTrust trust = FrogProjectToolTrust.Load(ToolPaths);
        trust.Keep(projectDirectory, declared.Select(tool => tool.Name));
        trust.Save(ToolPaths);
    }

    /// <summary>
    /// Puts the commands of a project's tools in the shell (Docs/PACKAGES.md, "Command-line tools"): a launcher in
    /// <c>~/.frog/bin</c> per name, which runs the version of the project the person is in. A name that would hide a
    /// program on the PATH, a shell word or frog itself is left to <c>frog x</c>; one an installed tool already has
    /// shares its launcher. Returns the lines to show.
    /// </summary>
    private IReadOnlyList<string> AddProjectShims(IReadOnlyList<FrogToolReceipt> receipts)
    {
        string[] names = receipts.SelectMany(receipt => receipt.Commands.Select(command => command.Name)).Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length == 0)
            return [];
        FrogLaunchers launchers = new();
        try
        {
            launchers.Check(ToolPaths);
        }
        catch (FrogPackageException)
        {
            return ["  " + _out.Dim($"Not added to your shell (frog is not installed in {DisplayPath(ToolPaths.Bin)}): frog x {names[0]} runs it.")];
        }
        List<string> lines = [];
        using IDisposable guard = ToolPaths.Lock();
        FrogToolIndex index = FrogToolIndex.Load(ToolPaths);
        bool changed = false;
        foreach (string name in names)
        {
            if (index.Shims.Contains(name))
                continue;
            if (index.Entries.ContainsKey(name))
            {
                // The installed tool's launcher answers to this name already; in the project, the project's version runs.
                index.AddShim(name);
                changed = true;
                lines.Add(_out.Green("+ ") + Code(name) + "  " + _out.Dim("in your shell: this project's version here, the installed one elsewhere"));
                continue;
            }
            FrogShadowContext context = new() { Bin = ToolPaths.Bin, Index = index };
            IReadOnlyList<FrogCommandConflict> conflicts = FrogCommandShadowing.Find(name, context);
            if (conflicts.Count > 0)
            {
                lines.Add("  " + _out.Dim($"{name} is not added to your shell: it would hide {string.Join(", ", conflicts.Select(conflict => conflict.What))}. frog x {name} runs it."));
                continue;
            }
            launchers.Write(ToolPaths, name, "", name);
            index.AddShim(name);
            changed = true;
            lines.Add(_out.Green("+ ") + Code(name) + "  " + _out.Dim("in your shell, in this project"));
        }
        if (changed)
        {
            index.Save(ToolPaths);
            if (!OnPath(ToolPaths.Bin))
                lines.Add("  " + _out.Dim($"{DisplayPath(ToolPaths.Bin)} is not on your PATH: frog setup adds it."));
        }
        return lines;
    }
}
