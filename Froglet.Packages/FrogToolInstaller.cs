using System.Text;
using Froglet.ProjectSystem;
using Froglet.Syntax;

namespace Froglet.Packages;

/// <summary>Writes and removes the launchers of <c>~/.frog/bin</c>: the host's, which knows how its platform starts a program.</summary>
public interface IFrogLauncherWriter
{
    /// <summary>Writes (or replaces) the launcher <paramref name="name"/> that runs <paramref name="command"/> of <paramref name="tool"/>.</summary>
    void Write(FrogToolPaths paths, string name, string tool, string command);

    /// <summary>Removes the launcher <paramref name="name"/>, if it is there.</summary>
    void Remove(FrogToolPaths paths, string name);
}

/// <summary>One <c>frog tool install</c> or <c>frog tool update</c>, before anything is decided.</summary>
public sealed class FrogToolRequest
{
    /// <summary>Where the tools live.</summary>
    public required FrogToolPaths Paths { get; init; }

    /// <summary>The package, <c>owner.name</c>.</summary>
    public required string Package { get; init; }

    /// <summary>The range to install (<c>^1.4.2</c>); for an update, null keeps the receipt's.</summary>
    public string? Range { get; init; }

    /// <summary>Whether the tool is installed already and is being brought up to date.</summary>
    public bool Update { get; init; }

    /// <summary>The registry, and how to write it in the receipt (null: not stored, the default one is used again).</summary>
    public required IFrogRegistry Registry { get; init; }

    /// <summary>The registry as the receipt records it: a folder or a URL without credentials, or null for the default.</summary>
    public string? RegistryLocation { get; init; }

    /// <summary>The shared archive cache.</summary>
    public required FrogCache Cache { get; init; }

    /// <summary>The cooldown, as for libraries.</summary>
    public TimeSpan Cooldown { get; init; }

    /// <summary>The clock (tests).</summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>Whether a new signing key is accepted, as <c>--allow-signer-change</c> says.</summary>
    public bool AllowSignerChange { get; init; }

    /// <summary>Launcher names other than the package's (<c>--as fmt=afmt</c>): package command → launcher name.</summary>
    public IReadOnlyDictionary<string, string> Renames { get; init; } = new Dictionary<string, string>();

    /// <summary>The native-library options, as <c>frog install</c> takes them.</summary>
    public FrogNativeOptions Native { get; init; } = new();

    /// <summary>Progress.</summary>
    public IFrogProgress? Progress { get; init; }

    /// <summary>What the shadowing check reads (the search path); null takes the process's.</summary>
    public Func<FrogToolIndex, string?, FrogShadowContext>? Shadow { get; init; }
}

/// <summary>
/// A tool resolved, verified and unpacked in a staging folder, not yet in place: what the person is shown and asked
/// about. <see cref="FrogToolInstaller.Commit"/> puts it in place, <see cref="FrogToolInstaller.Discard"/> forgets it.
/// No package code has run.
/// </summary>
public sealed class FrogToolPlan
{
    internal FrogToolPlan(FrogToolRequest request, string staging, FrogToolReceipt receipt, FrogToolReceipt? previous,
        FletDependencyLock lockFile, FrogInstallReport report)
    {
        Request = request;
        Staging = staging;
        Receipt = receipt;
        Previous = previous;
        Lock = lockFile;
        Report = report;
    }

    internal FrogToolRequest Request { get; }

    internal string Staging { get; }

    /// <summary>What will be recorded: the commands, the capabilities, the sandbox.</summary>
    public FrogToolReceipt Receipt { get; }

    /// <summary>The receipt of the version installed now, for an update.</summary>
    public FrogToolReceipt? Previous { get; }

    /// <summary>The tool's lock: every package, its version, signer and the capabilities it holds.</summary>
    public FletDependencyLock Lock { get; }

    /// <summary>The install into the staging folder (warnings, notices, held-back versions).</summary>
    public FrogInstallReport Report { get; }

    /// <summary>The locked tool package itself.</summary>
    public FletLockedLibrary Locked => Lock.Find(Receipt.Package)!;

    /// <summary>Each package of the tool and the capabilities it holds, those holding none left out.</summary>
    public IReadOnlyList<(string Name, string Version, IReadOnlyList<string> Capabilities)> PackageCapabilities =>
        Lock.Packages.Where(package => package.GrantedCapabilities.Count > 0)
            .Select(package => (package.Name, package.Version, package.GrantedCapabilities)).ToArray();

    /// <summary>Capabilities the previous receipt did not hold (all of them for an install).</summary>
    public IReadOnlyList<string> AddedCapabilities =>
        Receipt.Capabilities.Where(capability => Previous?.Capabilities.Contains(capability, StringComparer.Ordinal) != true).ToArray();

    /// <summary>Sandbox grants the previous receipt did not hold (all of them for an install).</summary>
    public IReadOnlyList<string> AddedSandbox => (Previous?.Sandbox ?? FletCommandSandbox.Empty).Added(Receipt.Sandbox);

    /// <summary>Launchers this plan adds.</summary>
    public IReadOnlyList<FrogToolCommand> AddedCommands =>
        Receipt.Commands.Where(command => Previous?.Commands.Any(old => old.Name == command.Name) != true).ToArray();

    /// <summary>Launchers this plan removes (an update whose package dropped a command).</summary>
    public IReadOnlyList<FrogToolCommand> RemovedCommands =>
        Previous?.Commands.Where(old => Receipt.Commands.All(command => command.Name != old.Name)).ToArray() ?? [];

    /// <summary>
    /// Whether the person must say yes: an install that grants anything, an update that grants more or adds a
    /// command. An install of a tool that reaches nothing is only shown.
    /// </summary>
    public bool NeedsConsent => Previous is null
        ? Receipt.Capabilities.Count > 0 || !Receipt.Sandbox.IsEmpty
        : AddedCapabilities.Count > 0 || AddedSandbox.Count > 0 || AddedCommands.Count > 0;

    /// <summary>The names that would hide or be hidden by something; the plan cannot be committed while there are any.</summary>
    public IReadOnlyList<FrogCommandConflict> Conflicts { get; internal init; } = [];

    /// <summary>Whether the tool runs native code (<c>ffi</c>): it runs only once its <see cref="Fingerprint"/> is accepted.</summary>
    public bool IsNative => FrogToolPolicy.IsNative(Receipt.Capabilities);

    /// <summary>What the staged tool can run, as <see cref="FrogToolPolicy.Fingerprint"/> computes it once in place.</summary>
    public string Fingerprint { get; internal init; } = "";

    /// <summary>The staging folder, where the native files can be listed before anything is in place.</summary>
    public string StagingFolder => Staging;
}

/// <summary>
/// Installs packages' commands for the whole user (Docs/PACKAGES.md, "Command-line tools"). Each tool is a project of
/// its own under <c>~/.frog/tools/&lt;owner.name&gt;</c>, installed by <see cref="FrogInstaller"/>: the same
/// resolution, cooldown, integrity, signatures and capability grants as libraries, and no package code runs. The
/// install happens in a staging folder; the person sees the commands and what they may reach, and only a yes puts
/// the tool and its launchers in place.
/// </summary>
public static class FrogToolInstaller
{
    /// <summary>Resolves, verifies and unpacks the tool in a staging folder and returns what would change.</summary>
    public static async Task<FrogToolPlan> PrepareAsync(FrogToolRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        FrogToolPaths paths = request.Paths;
        string package = request.Package;
        if (!FletPackageNaming.IsValid(package))
            throw new FrogPackageException($"'{package}' is not a package name: {FletPackageNaming.Refusal(package)}");
        string folder = paths.Tool(package);
        FrogToolReceipt? previous = ReadReceipt(paths, package);
        if (request.Update && previous is null)
            throw new FrogPackageException($"{package} is not installed.", $"Install it: frog tool install {package}");
        if (!request.Update && previous is not null)
        {
            throw new FrogPackageException($"{package} {previous.Version} is installed already.",
                $"Bring it up to date with 'frog tool update {package}', or remove it with 'frog tool uninstall {package}'.");
        }
        string range = request.Range ?? previous?.Range ??
            throw new FrogPackageException($"Give a version range for {package}.");
        if (!FletVersionRange.TryParse(range, out _, out string? rangeError))
            throw new FrogPackageException($"Invalid version range for {package}: {rangeError}");

        Directory.CreateDirectory(paths.Tools);
        string staging = Path.Combine(paths.Tools, ".staging-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(staging);
        try
        {
            File.WriteAllText(Path.Combine(staging, FletProjectManifest.DefaultFileName), ManifestText(package, range),
                new UTF8Encoding(false));
            // An update starts from the lock it had: the signers it pinned stay pinned.
            if (request.Update && File.Exists(Path.Combine(folder, FletPackageLayout.LockFileName)))
                File.Copy(Path.Combine(folder, FletPackageLayout.LockFileName), Path.Combine(staging, FletPackageLayout.LockFileName));

            FrogProject project = FrogProject.LoadExact(staging);
            FrogInstallReport report = await FrogInstaller.InstallAsync(new FrogInstallRequest
            {
                Project = project,
                Registry = request.Registry,
                Cache = request.Cache,
                Progress = request.Progress,
                Update = request.Update ? [] : null,
                // Granted in the staging lock so that the install completes; the person decides on the plan, before
                // anything is in place.
                AllowedCapabilities = FletCapabilities.All,
                Cooldown = request.Cooldown,
                Now = request.Now,
                Native = request.Native,
                AllowSignerChange = request.AllowSignerChange
            }, cancellationToken).ConfigureAwait(false);

            FletLockedLibrary tool = report.Lock.Find(package) ?? throw new FrogPackageException(
                $"The install of {package} does not hold {package}.");
            string packageFolder = FletPackageLayout.PackageDirectory(staging, tool.Name);
            FletPackageMetadata metadata = ReadPackage(packageFolder);
            if (metadata.Commands.Count == 0)
            {
                throw new FrogPackageException($"{package} {tool.Version} declares no commands: it is a library.",
                    $"Use it in a project: frog add {package}");
            }
            FrogToolEntry.WriteEntries(staging, packageFolder, tool.Name, metadata.Commands);

            List<FrogToolCommand> commands = [];
            foreach ((string from, _) in request.Renames)
            {
                if (metadata.Commands.All(command => command.Name != from))
                {
                    throw new FrogPackageException($"--as {from}=…: {package} has no command '{from}'.",
                        "Its commands: " + string.Join(", ", metadata.Commands.Select(command => command.Name)));
                }
            }
            foreach (FletPackageCommand command in metadata.Commands)
            {
                string name = request.Renames.GetValueOrDefault(command.Name) ??
                              previous?.Commands.FirstOrDefault(old => old.Command == command.Name)?.Name ?? command.Name;
                if (FletCommandNames.Refusal(name) is { } refusal)
                    throw new FrogPackageException($"--as {command.Name}={name}: {refusal}");
                if (commands.Any(other => other.Name == name))
                    throw new FrogPackageException($"Two commands of {package} would be named '{name}'.");
                commands.Add(new FrogToolCommand(name, command.Name, command.Function, command.Description));
            }

            FrogToolPolicy.RefuseProcess(package, tool.Version, report.Lock);
            IReadOnlyList<string> capabilities = FletCapabilities.Normalize(
                report.Lock.Packages.SelectMany(locked => locked.GrantedCapabilities));
            FrogToolReceipt receipt = new(package, range, tool.Version, request.RegistryLocation, commands,
                capabilities, metadata.Sandbox, request.Now ?? DateTimeOffset.UtcNow);

            FrogToolIndex index = FrogToolIndex.Load(paths);
            FrogShadowContext context = request.Shadow?.Invoke(index, package) ??
                                        new FrogShadowContext { Bin = paths.Bin, Index = index, Tool = package };
            List<FrogCommandConflict> conflicts = [];
            foreach (FrogToolCommand command in commands)
            {
                // A launcher this tool already has keeps its name: it was checked when it was added.
                if (previous?.Commands.Any(old => old.Name == command.Name) == true)
                    continue;
                conflicts.AddRange(FrogCommandShadowing.Find(command.Name, context));
            }
            return new FrogToolPlan(request, staging, receipt, previous, report.Lock, report)
            {
                Conflicts = conflicts,
                Fingerprint = FrogToolPolicy.Fingerprint(staging)
            };
        }
        catch
        {
            DeleteFolder(staging);
            throw;
        }
    }

    /// <summary>
    /// Puts a planned tool in place: the folder, its receipt, the index, then the launchers. An update keeps the
    /// tool's <c>data</c> folder. Refused while the plan has conflicts.
    /// </summary>
    public static void Commit(FrogToolPlan plan, IFrogLauncherWriter launchers)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(launchers);
        if (plan.Conflicts.Count > 0)
            throw new FrogPackageException("The tool's commands conflict with what is already there; nothing was installed.");
        FrogToolPaths paths = plan.Request.Paths;
        string package = plan.Receipt.Package;
        using IDisposable guard = paths.Lock();
        string folder = paths.Tool(package);
        File.WriteAllBytes(Path.Combine(plan.Staging, FrogToolReceipt.FileName), plan.Receipt.ToBytes());
        string? old = null;
        if (Directory.Exists(folder))
        {
            old = Path.Combine(paths.Tools, ".old-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.Move(folder, old);
            string data = Path.Combine(old, "data");
            if (Directory.Exists(data))
                Directory.Move(data, Path.Combine(plan.Staging, "data"));
        }
        try
        {
            FrogArchive.MoveFolder(plan.Staging, folder);
        }
        catch
        {
            if (old is not null)
            {
                if (Directory.Exists(Path.Combine(plan.Staging, "data")))
                    Directory.Move(Path.Combine(plan.Staging, "data"), Path.Combine(old, "data"));
                Directory.Move(old, folder);
            }
            throw;
        }

        FrogToolIndex index = FrogToolIndex.Load(paths);
        foreach (FrogToolCommand removed in plan.RemovedCommands)
            launchers.Remove(paths, removed.Name);
        index.RemoveTool(package);
        foreach (FrogToolCommand command in plan.Receipt.Commands)
            index.Set(command.Name, package, command.Command);
        index.Save(paths);
        Directory.CreateDirectory(paths.Bin);
        foreach (FrogToolCommand command in plan.Receipt.Commands)
            launchers.Write(paths, command.Name, package, command.Command);
        if (old is not null)
            DeleteFolder(old);
    }

    /// <summary>Forgets a plan: its staging folder is removed, nothing else was touched.</summary>
    public static void Discard(FrogToolPlan plan) => DeleteFolder(plan.Staging);

    /// <summary>
    /// Removes an installed tool: its launchers (only those the index says are its own), its entries in the index,
    /// then its folder, <c>data</c> included. Returns the receipt it had.
    /// </summary>
    public static FrogToolReceipt Uninstall(FrogToolPaths paths, string package, IFrogLauncherWriter launchers)
    {
        using IDisposable guard = paths.Lock();
        string folder = paths.Tool(package);
        FrogToolReceipt receipt = ReadReceipt(paths, package) ??
            throw new FrogPackageException($"{package} is not installed.", "See what is: frog tool list");
        FrogToolIndex index = FrogToolIndex.Load(paths);
        foreach (string name in index.NamesOf(package).ToArray())
        {
            // A name a project's tool also answers to keeps its launcher: it now serves only that project.
            if (!index.Shims.Contains(name))
                launchers.Remove(paths, name);
        }
        index.RemoveTool(package);
        index.Save(paths);
        DeleteFolder(folder);
        return receipt;
    }

    /// <summary>
    /// Writes <c>commands.json</c> and every launcher again from the receipts: after frog itself was replaced (a
    /// Windows launcher is a link to the frog it was made from), or when the index was lost.
    /// </summary>
    public static IReadOnlyList<FrogToolReceipt> Relink(FrogToolPaths paths, IFrogLauncherWriter launchers,
        Func<string, bool>? keepShim = null)
    {
        using IDisposable guard = paths.Lock();
        FrogToolIndex index = new();
        // The projects' shims are kept (those keepShim still wants), their launchers written again; the others go.
        FrogToolIndex old;
        try
        {
            old = FrogToolIndex.Load(paths);
        }
        catch (FrogPackageException)
        {
            old = new FrogToolIndex();
        }
        List<FrogToolReceipt> receipts = [.. Installed(paths)];
        foreach (string shim in old.Shims)
        {
            if (keepShim?.Invoke(shim) == false)
            {
                if (receipts.All(receipt => receipt.Commands.All(command => command.Name != shim)))
                    launchers.Remove(paths, shim);
                continue;
            }
            index.AddShim(shim);
            launchers.Write(paths, shim, "", shim);
        }
        foreach (FrogToolReceipt receipt in receipts)
        {
            foreach (FrogToolCommand command in receipt.Commands)
            {
                index.Set(command.Name, receipt.Package, command.Command);
                launchers.Write(paths, command.Name, receipt.Package, command.Command);
            }
        }
        index.Save(paths);
        return receipts;
    }

    /// <summary>Every installed tool, by name; a folder without a valid receipt is left out.</summary>
    public static IEnumerable<FrogToolReceipt> Installed(FrogToolPaths paths)
    {
        if (!Directory.Exists(paths.Tools))
            yield break;
        foreach (string folder in Directory.EnumerateDirectories(paths.Tools).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(folder);
            if (!FletPackageNaming.IsValid(name))
                continue;
            if (ReadReceipt(paths, name) is { } receipt)
                yield return receipt;
        }
    }

    /// <summary>The receipt of an installed tool, or null when it is not installed; a damaged one is an error.</summary>
    public static FrogToolReceipt? ReadReceipt(FrogToolPaths paths, string package)
    {
        string path = paths.Receipt(package);
        if (!File.Exists(path))
            return null;
        FrogToolReceipt? receipt = FrogToolReceipt.Read(File.ReadAllBytes(path), out string? error);
        if (receipt is null || receipt.Package != package)
        {
            throw new FrogPackageException($"{FrogPaths.Display(path)} is damaged: {error ?? "it names another package"}.",
                $"Install the tool again: frog tool uninstall {package}, then frog tool install {package}");
        }
        return receipt;
    }

    /// <summary>The synthetic manifest of a tool's folder: a project whose one dependency is the tool.</summary>
    internal static string ManifestText(string package, string range) =>
        "// Written by frog tool: the tool's own environment. Do not edit; frog tool update rewrites it.\n" +
        "project {\n" +
        $"    dependencies {{ {package} = {FletManifestMigration.Quote(range)} }}\n" +
        "}\n";

    /// <summary>The manifest of an unpacked package (read as a dependency's: host words are skipped).</summary>
    public static FletPackageMetadata ReadPackage(string packageFolder)
    {
        string? manifest = FletProjectManifest.FindIn(packageFolder);
        if (manifest is null)
            throw new FrogPackageException($"{FrogPaths.Display(packageFolder)} has no manifest.");
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifest, Encoding.UTF8), manifest);
        if (result.Manifest is null)
        {
            throw new FrogPackageException($"The manifest of {FrogPaths.Display(packageFolder)} is invalid: " +
                string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        return result.Manifest.Package;
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file still open (a command running on Windows): the folder is left for the next install to retry.
        }
    }
}

/// <summary>How a command's entry function is found and called: the program frog compiles to run it.</summary>
public static class FrogToolEntry
{
    /// <summary>The name of the function the generated entry module defines.</summary>
    public const string FunctionName = "__frog_command";

    /// <summary>The source file of <paramref name="command"/>'s module in the unpacked <paramref name="package"/>.</summary>
    public static string ModuleFile(string packageFolder, string package, FletPackageCommand command)
    {
        string shortName = FletPackageNaming.ShortName(package);
        string modules = FrogPackageSources.Folder(packageFolder);
        return command.ModulePath.Length == 0
            ? Path.Combine(modules, shortName + ".flet")
            : Path.Combine([modules, shortName, .. command.ModulePath.Split('.')]) + ".flet";
    }

    /// <summary>
    /// How many parameters the exported function <paramref name="function"/> of <paramref name="source"/> takes (0, or 1
    /// for the arguments) and whether it returns the exit code (<c>Int</c>; no result or <c>Void</c> exits with 0), or
    /// why it cannot be a command's entry. Read with the parser only: no package code runs.
    /// </summary>
    public static int Parameters(string source, string path, string function, out bool returnsCode, out string? refusal)
    {
        refusal = null;
        returnsCode = false;
        SyntaxTree tree = SyntaxTree.Parse(source, path);
        FunctionDeclarationSyntax? found = null;
        bool exported = false;
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is FunctionDeclarationSyntax candidate && candidate.Identifier.Text == function && !candidate.IsExtern)
            {
                found = candidate;
                exported = statement is ExportDeclarationSyntax;
                break;
            }
        }
        if (found is null)
        {
            refusal = $"there is no function '{function}' in {Path.GetFileName(path)}";
            return -1;
        }
        if (!exported)
        {
            refusal = $"'{function}' is not exported: write 'export fun {function}…'";
            return -1;
        }
        if (found.Parameters.Count > 1)
        {
            refusal = $"'{function}' takes {found.Parameters.Count} parameters; a command's entry takes none, or one (args: List<String>)";
            return -1;
        }
        if (found.ReturnType is { } type)
        {
            string name = string.Join(".", type.PathSegments.Select(segment => segment.Text));
            bool plain = type.TypeArguments.Count == 0 && type.QuestionToken is null;
            if (plain && name == "Int")
                returnsCode = true;
            else if (!(plain && name == "Void"))
            {
                refusal = $"'{function}' returns {name}; a command's entry returns Int (the exit code) or nothing";
                return -1;
            }
        }
        return found.Parameters.Count;
    }

    /// <summary>
    /// The entry module frog compiles for a command: it imports the function and calls it with the arguments. It is
    /// the only code of the tool's own project; the package's code stays package code, held to its capabilities.
    /// </summary>
    public static string Source(string package, FletPackageCommand command, int parameters, bool returnsCode)
    {
        string module = command.ModulePath.Length == 0 ? package : package + "." + command.ModulePath;
        string call = parameters == 0 ? $"{command.FunctionName}()" : $"{command.FunctionName}(__frog_cli.args())";
        string body = returnsCode ? $"    return {call}\n" : $"    {call}\n    return 0\n";
        return "// Written by frog tool: calls the command's function with the program's arguments. Do not edit.\n" +
               (parameters == 0 ? "" : "include std.cli as __frog_cli\n") +
               $"import {module}.{{{command.FunctionName}}}\n" +
               $"fun {FunctionName}(): Int {{\n" +
               body +
               "}\n";
    }

    /// <summary>The entry module of a command in a tool's folder: <c>commands/&lt;name&gt;.flet</c>.</summary>
    public static string EntryFile(string toolFolder, string command) =>
        Path.Combine(toolFolder, "commands", command.Replace('-', '_') + ".flet");

    /// <summary>
    /// Checks each command's function and writes its entry module into <paramref name="toolFolder"/>; a package whose
    /// command names a missing, private or ill-shaped function is refused before anything is in place.
    /// </summary>
    public static void WriteEntries(string toolFolder, string packageFolder, string package, IEnumerable<FletPackageCommand> commands)
    {
        foreach (FletPackageCommand command in commands)
        {
            string file = ModuleFile(packageFolder, package, command);
            string module = command.ModulePath.Length == 0 ? package : package + "." + command.ModulePath;
            if (!File.Exists(file))
            {
                throw new FrogPackageException(
                    $"The command '{command.Name}' of {package} names {command.Function}, but the package has no module {module}.");
            }
            int parameters = Parameters(File.ReadAllText(file, Encoding.UTF8), file, command.FunctionName,
                out bool returnsCode, out string? refusal);
            if (parameters < 0)
                throw new FrogPackageException($"The command '{command.Name}' of {package} cannot run: {refusal}.");
            string entry = EntryFile(toolFolder, command.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
            File.WriteAllText(entry, Source(package, command, parameters, returnsCode), new UTF8Encoding(false));
        }
    }
}
