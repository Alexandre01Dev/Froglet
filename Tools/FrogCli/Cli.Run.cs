using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

/// <summary>The three ways <c>frog run</c> can execute a program.</summary>
internal enum RunTier
{
    /// <summary>The bytecode virtual machine: runs every Froglet program.</summary>
    Vm,

    /// <summary>The typed IL tier: compiled to .NET IL and JIT-compiled, for the programs it supports.</summary>
    Il,

    /// <summary>The C backend: emitted as C, built by the system compiler, run as a native binary.</summary>
    Native
}

internal sealed partial class Cli
{
    private const int RuntimeErrorExitCode = 2;

    /// <summary>
    /// <c>frog run [file.flet] [--vm|--il|--native] [--entry function] [--port n] [--invoke event [--arg v]…]</c>.
    /// A file runs on its own when no manifest governs it; inside a project, dependencies are installed first
    /// if needed. A program that starts an <c>http</c> server keeps running until Ctrl+C or SIGTERM.
    /// </summary>
    private async Task<int> RunProject()
    {
        // frog run --target jvm: the program built as a jar and run by java (Cli.JvmProgram.cs).
        if (TargetsJvm)
            return await JvmProgram(run: true);
        RunTier tier = SelectTier();
        IReadOnlyList<EventInvocation> invocations = ParseInvocations();
        int? port = null;
        if (_args.Value("port") is { } portText)
        {
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value > 65535)
                throw new CliUsageException("--port needs a TCP port between 0 and 65535 (0 picks a free one).");
            port = value;
        }
        if (tier != RunTier.Vm && _args.Value("max-instructions") is not null)
            throw new CliUsageException("--max-instructions caps the VM only; the IL tier and the C backend have no instruction budget.");
        if (tier == RunTier.Native && invocations.Count > 0)
            throw new CliUsageException("--invoke needs the VM or the IL tier: the C backend runs one function.");
        string? file = _args.Positionals.FirstOrDefault();
        string entry;
        FrogProject? project;
        if (file is not null)
        {
            entry = Path.GetFullPath(file);
            if (!File.Exists(entry))
                throw new FrogPackageException($"The file '{DisplayPath(entry)}' does not exist.");
            if (!entry.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) &&
                FletProjectManifest.Discover(entry).Manifest?.Modularity.Maps(entry) != true)
                throw new CliUsageException($"'{file}' is not a Froglet file (.flet).");
            // The project is the one governing the file, wherever frog is launched from — or none at all.
            string? root = FrogProject.FindRoot(Path.GetDirectoryName(entry)!);
            project = root is null ? null : LoadProjectExact(root);
        }
        else
        {
            string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
                "Nothing to run here: no file given and no Froglet project in this folder.",
                "Run a file directly (frog run hello.flet), or create a project: frog init");
            project = LoadProjectExact(root);
            entry = project.Manifest.Startup is { } startup
                ? Path.Combine(project.Directory, startup.FilePath)
                : Path.Combine(project.Directory, "main.flet");
            if (!File.Exists(entry))
            {
                throw new FrogPackageException($"Nothing to run: '{DisplayPath(entry)}' does not exist.",
                    $"Give a file (frog run game.flet) or add startup = \"game.flet\" to {FletProjectManifest.DefaultFileName}.");
            }
        }

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        // A command-line run has no budget unless asked for one: Ctrl+C stops a runaway loop, and the
        // embedding default (a million instructions, meant for game scripts) would stop ordinary programs.
        long budget = long.MaxValue;
        // The words after `--` are the program's own arguments. A native program receives them as its argv; on the
        // VM and the IL tier the program runs inside this process, so they are named for frogsys (canon.process.args,
        // Packages/canon/sys/frogsys): the variables hold them and this process's id, which only this process reads.
        Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS", string.Join('\u001F', _args.Passthrough));
        Environment.SetEnvironmentVariable("FROGLET_PROGRAM_ARGS_PID",
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        if (_args.Value("max-instructions") is { } text && (!long.TryParse(text, out budget) || budget <= 0))
            throw new CliUsageException("--max-instructions needs a positive integer.");

        // The manifest's startup applies when frog picked the file from it, not to an explicit file.
        FletProjectStartup? startupLine = file is null ? project?.Manifest.Startup : null;
        string? entryFunction = _args.Value("entry") ??
            (startupLine is { Kind: FletProjectStartupKind.Function } ? startupLine.Target : null);
        string? startupEvent = startupLine is { Kind: FletProjectStartupKind.Event } ? startupLine.Target : null;

        // Froglet runs on this thread only. The http module serves sockets on the thread pool and posts each
        // request to this loop, which Serve drains for as long as a server listens.
        FletEventLoop loop = new();
        using HttpFletModule http = new(loop, Console.Out) { PortOverride = port, LogRequests = true };
        FletHost host = CreateHost(Console.Out, InstalledNativeLibraries(project), http,
            projectRoot: project?.Directory ?? ProjectRootOf(entry), grants: GrantsOf(project));
        long compileStart = Stopwatch.GetTimestamp();
        FletCompilationResult compilation = FletCompilation.Create(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry).Compile(host);
        ReportPhase("front end", compileStart);
        if (!compilation.IsSuccess)
        {
            Console.Out.Flush();
            int errors = PrintDiagnostics(compilation.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compilation.Diagnostics) ?? "frog check lists every problem of the project without running it.");
            return FailureExitCode;
        }
        if (compilation.Diagnostics.Count > 0)
            PrintDiagnostics(compilation.Diagnostics);

        RunContext run = new(entry, compilation.Module!, host, budget, entryFunction, startupEvent, http, loop, invocations,
            project?.Manifest.Allocator ?? FletNativeAllocator.Auto, project?.Manifest.Hybrid ?? FletNativeHybrid.Off);
        if (_diagnosing)
            return await DiagnoseNative(run);
        return tier switch
        {
            RunTier.Il => RunOnIl(run),
            RunTier.Native => await RunNative(run),
            _ => RunOnVm(run)
        };
    }

    /// <summary>
    /// What a run of <paramref name="project"/>'s code may reach: its <c>capability net|fs|fs-read|env</c> lines, and
    /// nothing for a file outside any project. A malformed line stops the command before anything runs.
    /// </summary>
    private static FletRuntimeGrants GrantsOf(FrogProject? project)
    {
        if (project is null)
            return FletRuntimeGrants.None;
        FletRuntimeGrants grants = FletRuntimeGrants.FromManifest(project.Manifest, out IReadOnlyList<string> errors);
        if (errors.Count > 0)
        {
            throw new FrogPackageException($"The capability statements of {grants.ManifestName} cannot be granted:\n" +
                string.Join("\n", errors.Select(error => "  " + error)),
                "Fix them: 'capability net \"host:port\"', 'capability fs \"<folder>\"', 'capability fs-read \"<folder>\"', " +
                "'capability env NAME'.");
        }
        return grants;
    }

    private sealed record RunContext(
        string Entry,
        Froglet.Bytecode.BytecodeModule Module,
        FletHost Host,
        long Budget,
        string? EntryFunction,
        string? StartupEvent,
        HttpFletModule Http,
        FletEventLoop Loop,
        IReadOnlyList<EventInvocation> Invocations,
        FletNativeAllocator Allocator = FletNativeAllocator.Auto,
        FletNativeHybrid Hybrid = FletNativeHybrid.Off);

    /// <summary>An event to dispatch after initialization: <c>--invoke name --arg value…</c>.</summary>
    internal sealed record EventInvocation(string EventName, IReadOnlyList<FletValue> Arguments);

    private EventInvocation[] ParseInvocations()
    {
        List<(string Name, List<FletValue> Arguments)> invocations = [];
        foreach ((string option, string value) in _args.Repeated)
        {
            if (option == "invoke")
            {
                invocations.Add((value, []));
                continue;
            }
            if (invocations.Count == 0)
                throw new CliUsageException("--arg belongs to the --invoke before it: --invoke tick --arg 0.5");
            invocations[^1].Arguments.Add(ParseArgument(value));
        }
        return invocations.Select(invocation => new EventInvocation(invocation.Name, invocation.Arguments)).ToArray();
    }

    /// <summary>A command-line value as Froglet sees it: null, a Bool, an Int, a Float, else a String.</summary>
    internal static FletValue ParseArgument(string text)
    {
        if (string.Equals(text, "null", StringComparison.Ordinal))
            return FletValue.Null;
        if (bool.TryParse(text, out bool boolean))
            return FletValue.FromBoolean(boolean);
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
            return FletValue.FromInteger(integer);
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            return FletValue.FromFloat(number);
        return FletValue.FromString(text);
    }

    /// <summary>
    /// Keeps the process alive while a server the program started is listening, running each request's
    /// handler on this thread. Ctrl+C and SIGTERM (what a container or a service manager sends) stop the
    /// servers, and the process then exits normally instead of being torn down mid-response.
    /// </summary>
    private void Serve(RunContext run)
    {
        if (!run.Http.IsServing)
            return;
        Console.Out.Flush();
        if (_out.Interactive)
            _out.Error(_out.Dim("  Serving until Ctrl+C."));

        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = true;
            // On a terminal, \r writes over the "^C" it echoed.
            _out.Error((_out.Interactive ? "\r" : "") + _out.Dim("  Stopping the server…"));
            run.Http.StopAll();
        }

        using PosixSignalRegistration onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using PosixSignalRegistration onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        run.Loop.RunUntil(() => !run.Http.IsServing, Timeout.InfiniteTimeSpan);
        Console.Out.Flush();
        _out.Error(_out.Dim("  Server stopped."));
    }

    private RunTier SelectTier()
    {
        // `--ccmel` is a hidden alias of `--native`, after the native runtime's code name (Cli.NativeRuntimeName).
        RunTier[] chosen = new (string Flag, RunTier Tier)[]
            {
                ("vm", RunTier.Vm), ("il", RunTier.Il), ("native", RunTier.Native), ("ccmel", RunTier.Native),
            }
            .Where(option => _args.Flag(option.Flag))
            .Select(option => option.Tier)
            .Distinct()
            .ToArray();
        if (chosen.Length > 1)
            throw new CliUsageException("choose a single execution tier: --vm, --il or --native.");
        // --tracy instruments the native build (Cli.Diagnose.cs): it is the native tier, and no other.
        if (WantsTracy)
        {
            if (chosen.Length == 1 && chosen[0] != RunTier.Native)
                throw new CliUsageException("--tracy instruments the native build: it goes with --native, not with --vm or --il.");
            return RunTier.Native;
        }
        return chosen.Length == 0 ? RunTier.Vm : chosen[0];
    }

    private async Task InstallBeforeRun(FrogProject project)
    {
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
                Progress = new InstallProgress(loader),
                // The same rules as frog install: young versions wait, new capabilities are asked about.
                Cooldown = _args.Flag("allow-new") ? TimeSpan.Zero : FrogCooldown.For(scope.Registry),
                AllowedCapabilities = AllowedCapabilities(),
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
                    : null
            });
            loader.Complete(success: true);
        }
        _out.Error(_out.Dim($"  {FrogFormat.Count(report.Lock.Packages.Count, "dependency installed", "dependencies installed")}" +
            $" in {FrogFormat.Duration(report.Elapsed)}"));
        foreach (FrogCapabilityGrant grant in report.Granted)
            _out.Error(_out.Dim($"  granted: {grant.Name} {grant.Version} may use {string.Join(", ", grant.Added)}"));
        foreach (string line in NativeLines(report))
            _out.Error("  " + line);
        foreach (string notice in report.Notices.Concat(report.Warnings))
            _out.Error("  " + _out.Yellow(_out.Interactive ? "⚠ " : "warning: ") + notice);
    }

    private static bool NeedsInstall(FrogProject project)
    {
        // Native libraries to download or build, the project's own included, that are not in place for this platform.
        if (FrogNativeInstaller.NeedsInstall(project))
            return true;
        if (project.Manifest.Dependencies.Count == 0 && !File.Exists(project.LockPath))
            return false;
        FletDependencyLock? packageLock = project.ReadLock();
        if (packageLock is null || !packageLock.MatchesManifest(project.Manifest.Package))
            return true;
        return packageLock.Packages.Any(package => !File.Exists(Path.Combine(
            FletPackageLayout.PackageDirectory(project.Directory, package.Name), FletProjectManifest.DefaultFileName)));
    }

    // ───────────────────────────── VM ─────────────────────────────

    private int RunOnVm(RunContext run)
    {
        using FletVirtualMachine machine = new(run.Module, run.Host);
        FletExecutionOptions options = new() { InstructionBudget = run.Budget };
        run.Http.AttachRuntime(machine);
        run.Http.HandlerExecutionOptions = options;
        FletExecutionResult result = machine.Execute(options);
        if (result.IsSuccess && run.EntryFunction is not null)
        {
            result = machine.InvokeFunction(run.EntryFunction, ReadOnlySpan<FletValue>.Empty, options);
            // An entry function's result is shown, as the native tier shows it.
            if (result.IsSuccess && result.Value.Kind != FletValueKind.Null)
                Console.Out.WriteLine(result.Value.ToDisplayString());
        }
        if (result.IsSuccess && run.StartupEvent is not null)
            result = machine.InvokeEvent(run.StartupEvent, ReadOnlySpan<FletValue>.Empty, options);
        foreach (EventInvocation invocation in run.Invocations)
        {
            if (!result.IsSuccess)
                break;
            result = machine.InvokeEvent(invocation.EventName, invocation.Arguments.ToArray(), options);
        }
        Console.Out.Flush();
        if (!result.IsSuccess)
        {
            bool budgetExceeded = result.Error?.Code == "FLET5001";
            if (result.Error is { } error)
                PrintRuntimeError(error);
            Fail(budgetExceeded ? "The instruction budget ran out" : "Runtime error", null,
                budgetExceeded ? "Raise --max-instructions, or drop it: frog run has no cap by default." : null);
            return RuntimeErrorExitCode;
        }
        Serve(run);
        return 0;
    }

    // ───────────────────────────── IL ─────────────────────────────

    /// <summary>
    /// FROGLET_PHASE_TIMES=1 writes how long each phase of a run took to stderr, so that a timing of the whole
    /// process can be split into compiling and running.
    /// </summary>
    private static readonly bool PhaseTimes = Environment.GetEnvironmentVariable("FROGLET_PHASE_TIMES") == "1";

    private static void ReportPhase(string phase, long start)
    {
        if (PhaseTimes)
            Console.Error.WriteLine($"phase {phase}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms");
    }

    private int RunOnIl(RunContext run)
    {
        long compileStart = Stopwatch.GetTimestamp();
        FletIlModuleCompilationResult il = new FletIlCompiler(run.Module, run.Host).CompileModule(run.EntryFunction);
        ReportPhase("IL compile", compileStart);
        if (!il.IsSuccess)
        {
            return RefusedTier(run, "The IL tier cannot compile this program yet",
                "The IL tier covers typed code; a program it refuses runs unchanged on the VM.",
                il.FailureReason);
        }

        using FletIlCompiledModule module = il.Module!;
        run.Http.AttachRuntime(module);
        try
        {
            long runStart = Stopwatch.GetTimestamp();
            module.Initialize();
            ReportPhase("IL run", runStart);
            if (run.EntryFunction is not null)
            {
                // As on the VM: the entry function runs after the top-level code, and what it returns is shown.
                FletExecutionResult entry = module.InvokeFunction(run.EntryFunction, ReadOnlySpan<FletValue>.Empty);
                if (!entry.IsSuccess)
                {
                    Console.Out.Flush();
                    if (entry.Error is { } error)
                        PrintRuntimeError(error);
                    Fail("Runtime error", null, null);
                    return RuntimeErrorExitCode;
                }
                if (entry.Value.Kind != FletValueKind.Null)
                    Console.Out.WriteLine(entry.Value.ToDisplayString());
            }
            if (run.StartupEvent is not null)
                module.InvokeEventValues(run.StartupEvent);
            foreach (EventInvocation invocation in run.Invocations)
                module.InvokeEventValues(invocation.EventName, invocation.Arguments.ToArray());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            while (exception is TargetInvocationException { InnerException: { } inner })
                exception = inner;
            Console.Out.Flush();
            Fail("Runtime error", IlDynamicOperations.GetExceptionValue(exception).AsError().ToString(), null);
            return RuntimeErrorExitCode;
        }
        Console.Out.Flush();
        Serve(run);
        return 0;
    }

    // ───────────────────────────── native (C backend) ─────────────────────────────

    /// <summary>
    /// The whole program in C: its top-level code runs first, then the entry function if there is one — the
    /// one named by --entry or a 'startup … function' line, else a parameterless <c>main</c> the file declares —
    /// and what that function returns is printed. A Froglet error ends the program with the VM's report and
    /// exit code 2.
    /// </summary>
    private async Task<int> RunNative(RunContext run)
    {
        TracyBuild? tracy = null;
        if (WantsTracy)
        {
            tracy = await PrepareTracyBuild();
            if (tracy is null)
                return FailureExitCode;
        }
        HybridFeedback? feedback = null;
        if (Environment.GetEnvironmentVariable("FROGLET_HYBRID_REUSE") == "1" &&
            (_args.Flag("hybrid") || run.Hybrid == FletNativeHybrid.On) && tracy is null &&
            !_args.Flag("llvm") && !_args.Flag("llvm-jit") && run.Hybrid != FletNativeHybrid.Llvm &&
            _args.Value("hybrid-profile") is null &&
            Environment.GetEnvironmentVariable("FROGLET_HYBRID") is null or "" or "on")
            feedback = new HybridFeedback();
        (string? binary, int refused) = await BuildNativeProgram(run, tracy, feedback);
        if (binary is null)
            return refused;
        if (_args.Value("native-out") is { Length: > 0 } nativeOut)
        {
            string destination = Path.GetFullPath(nativeOut);
            if (Path.GetDirectoryName(destination) is { Length: > 0 } parent)
                Directory.CreateDirectory(parent);
            File.Copy(binary, destination, overwrite: true);
            return 0;
        }
        if (tracy is not null)
            AnnounceTracyRun();
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        if (tracy is not null && _args.Flag("tracy-wait"))
        {
            foreach ((string name, string value) in TracyWaitEnvironment)
                environment[name] = value;
        }
        // Windows finds a DLL a program links in the program's folder or on the PATH, and the packages' libraries
        // stay in .frog/native: their folders go first on the PATH the program starts with.
        // The host's own library folders too (an `interop python` project's python3.dll, which the program links).
        List<string> folders = NativeLibraryFolders(ProjectOf(run.Entry));
        if (run.Host.NativeLibraries is { } libraries)
        {
            folders.AddRange(libraries.SearchDirectories);
            folders.AddRange(libraries.Mappings.Values.Select(Path.GetDirectoryName).OfType<string>());
        }
        folders = folders.Where(folder => folder.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string searchVariable = OperatingSystem.IsWindows() ? "PATH"
            : OperatingSystem.IsMacOS() ? "DYLD_LIBRARY_PATH" : "LD_LIBRARY_PATH";
        if (folders.Count > 0)
        {
            string? current = Environment.GetEnvironmentVariable(searchVariable);
            environment[searchVariable] = string.Join(Path.PathSeparator, folders) +
                                          (string.IsNullOrEmpty(current) ? "" : Path.PathSeparator + current);
        }
        return RunBinary(binary, environment, feedback);
    }

    /// <summary>The folders of the native libraries the project's last install put in place for this platform.</summary>
    private static List<string> NativeLibraryFolders(FrogProject? project) =>
        InstalledNativeLibraries(project)
            .Select(library => Path.GetDirectoryName(Path.GetFullPath(library.Path)))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Builds the program natively, or finds it in the cache: its path, or null and the exit code after the reason
    /// was shown. With <paramref name="tracy"/>, every function is instrumented and Tracy's client is linked in.
    /// </summary>
    private async Task<(string? Binary, int ExitCode)> BuildNativeProgram(RunContext run, TracyBuild? tracy,
        HybridFeedback? feedback = null, bool exitFromEntry = false)
    {
        // The entry is what the virtual machine and IL start from: the module's top-level code, then the function
        // --entry or the manifest's startup names, if any. A `main` is not called unless one of them names it.
        string? function = run.EntryFunction;
        if (function is not null)
        {
            Froglet.Bytecode.FletFunction? declared = run.Module.Functions.FirstOrDefault(candidate => candidate.Name == function);
            if (declared is null)
            {
                return (null, RefusedTier(run, $"There is no function '{function}' to start from",
                    $"--entry or the manifest's 'startup' function names '{function}', which this program " +
                    "does not declare."));
            }
            if (declared.ParameterCount != 0)
            {
                return (null, RefusedTier(run, "The entry function takes parameters",
                    $"'{function}' expects {FrogFormat.Count(declared.ParameterCount, "parameter", "parameters")}; " +
                    "the native program calls it without arguments."));
            }
        }

        // --hybrid (HybridBuild.cs, Docs/froglet/hybrid.md): the module's JIT program goes into the binary. --llvm-jit
        // (or `hybrid = llvm` in project.pad) adds the optional LLVM tier: FletLlvm's IR of the hooked functions.
        FletCHybridPlan? hybrid = null;
        string? hybridJit = null;
        bool llvmTier = (_args.Flag("llvm-jit") || run.Hybrid == FletNativeHybrid.Llvm) && tracy is null;
        // Asked for on the command line, a missing piece stops the build; asked for by project.pad, the program is
        // built without it and a line says why (a project must still build on a machine without FletVm or FletLlvm).
        bool fromManifest = !_args.Flag("hybrid") && !_args.Flag("llvm-jit");
        if ((_args.Flag("hybrid") || llvmTier || run.Hybrid == FletNativeHybrid.On) && tracy is null)
        {
            string? why = null;
            hybridJit = HybridBuild.JitDirectory();
            if (hybridJit is null)
                why = "--hybrid: fletvm_jit.c was not found (FROGLET_HYBRID_JIT_DIR names its folder).";
            else
            {
                hybrid = HybridBuild.Prepare(run.Module, run.Host, _args.Value("hybrid-profile"), out string? hybridError);
                why = hybrid is null ? "--hybrid: " + hybridError : null;
            }
            if (hybrid is not null && llvmTier)
            {
                FletCHybridPlan? withLlvm = HybridBuild.PrepareLlvm(hybrid, run.Module, run.Host, out string? llvmError);
                if (withLlvm is null)
                {
                    why = "--llvm-jit: " + llvmError;
                    llvmTier = false;
                    if (!fromManifest)
                        hybrid = null;
                }
                else
                    hybrid = withLlvm;
            }
            if (why is not null && !fromManifest)
                throw new CliUsageException(why);
            if (why is not null)
                _out.Error(_out.Dim($"  project.pad asks for hybrid mode, built without it: {why}"));
            if (hybrid is null)
            {
                hybridJit = null;
                llvmTier = false;
            }
        }
        // --llvm (Docs/froglet/hybrid.md, "LLVM builds"): every function FletLlvm's library mode compiles is built
        // from its IR, the others from the C; with --hybrid or --llvm-jit too, the hooks wrap the LLVM-built code.
        string? llvmLibrary = null;
        if (_args.Flag("llvm") && tracy is null)
        {
            FletCHybridPlan? withLibrary = HybridBuild.PrepareLlvmLibrary(hybrid ?? FletCHybridPlan.Empty, run.Module, run.Host,
                Path.Combine(FrogPaths.Cache, "hybrid"), out llvmLibrary, out string? libraryError);
            hybrid = withLibrary ?? throw new CliUsageException("--llvm: " + libraryError);
        }
        if (feedback is not null && hybrid is not null && hybridJit is not null)
            hybrid = feedback.Apply(hybrid, run.Module, run.Host, function, hybridJit, _args.Value("cc"));
        FletCCompilationResult emitted = new FletCCompiler(run.Module, run.Host) { InstrumentFunctions = tracy is not null, Hybrid = hybrid }
            .CompileProgram(function);
        if (!emitted.IsSuccess)
        {
            // The headline is the backend's own reason: its code and message, where it stopped, and the code to
            // look up — never a guess at what the program contains.
            FletCFallbackReason refused = emitted.FailureReason!;
            return (null, RefusedTier(run, $"{refused.Code}: {refused.Message}",
                $"The native backend does not compile this program yet{NativeRefusalPlace(run, refused)}; the VM " +
                $"runs it as written. frog explain {refused.Code} says what the code covers."));
        }

        string? returnType = null;
        if (emitted.EntryFunctionName is { } entryName)
        {
            if (!TryReadFunctionSignature(emitted.Source!, entryName, out string declaredReturn))
            {
                return (null, RefusedTier(run, "The C backend produced an unexpected entry function",
                    $"The signature of '{function}' could not be read from the generated C."));
            }
            if (NativePrint(declaredReturn) is null)
            {
                return (null, RefusedTier(run, $"'{function}' returns a value the native program cannot print yet",
                    "Natively, an entry function can return nothing, a number or a Bool; it returns a " +
                    $"{declaredReturn} here."));
            }
            returnType = declaredReturn;
        }

        string? compiler = FindCCompiler(_args.Value("cc"));
        if (compiler is null)
        {
            return (null, RefusedTier(run, "No C compiler found",
                "The native backend builds the program with clang, gcc or cc (--cc, FROGLET_CC or CC choose one).\n" +
                (OperatingSystem.IsMacOS()
                    ? "On macOS: xcode-select --install"
                    : OperatingSystem.IsWindows() ? "On Windows: install LLVM (clang)." : "On Linux: install gcc or clang.")));
        }

        // The program's main is appended to the emitted unit rather than compiled apart: every function but the
        // top-level entry is static, so only code in the same translation unit can call the entry function.
        string source = emitted.Source! +
            NativeMainSource(emitted.EntryPointName!, emitted.EntryFunctionName, returnType, run.Host.Grants,
                Environment.ProcessPath, tracy is not null, exitFromEntry);
        IReadOnlyList<string> linkerArguments = run.Host.NativeLibraries?.GetLinkerArguments(
            emitted.NativeLibraries, Path.GetDirectoryName(run.Entry)) ?? [];
        linkerArguments = [.. linkerArguments, .. RunPathArguments(linkerArguments)];
        // A MinGW toolchain's runtime is linked in: the program runs without MinGW on PATH (FrogNativeTools.LinkArguments).
        string? target = await FrogNativeTools.TargetAsync(compiler);
        linkerArguments = FrogNativeTools.LinkArguments(target, linkerArguments);
        // The allocator (Docs/froglet/memory.md, FletCMimalloc.Choose): --malloc, then FROGLET_MIMALLOC, then the
        // manifest's allocator line, then auto — mimalloc for a program built for Windows, where it is faster, the C
        // library's malloc elsewhere. Its arguments are part of the cache key, so the two builds are told apart. A
        // Tracy build is not given mimalloc by auto: Tracy sees the blocks of malloc only (Docs/froglet/tracy.md).
        FletAllocatorChoice allocator = FletCMimalloc.Choose(_args.Value("malloc"),
            Environment.GetEnvironmentVariable("FROGLET_MIMALLOC"), run.Allocator, FletNativeArtifact.Executable,
            windowsTarget: tracy is null && FletCMimalloc.IsWindowsTarget(target), FletCMimalloc.IsAvailable);
        if (allocator.Error is { } allocatorError)
            throw new CliUsageException(allocatorError);
        // FROGLET_STANDALONE: a program on its own has no page host, so its std.trace has none of the page runtime.
        // The last of mimalloc's arguments is its single-file build, a unit of its own; the rest are flags.
        IReadOnlyList<string> mimalloc = allocator.UsesMimalloc ? FletCMimalloc.CompilerArguments() : [];
        // release (-O2) unless --dev (-O1): NativeProfile says what each costs.
        NativeProfile profile = _args.Flag("dev") ? NativeProfile.Dev : NativeProfile.Release;
        string[] flags = [.. profile.Flags, "-DFROGLET_STANDALONE=1", .. mimalloc.Take(Math.Max(0, mimalloc.Count - 1)),
            .. emitted.ExtraCompilerArguments];
        string[] extraSources = mimalloc.Count > 0 ? [mimalloc[^1]] : [];
        Dictionary<string, string> extraFiles = [];
        // clang's profile-guided optimisation (Docs/froglet/hybrid.md): --pgo-generate <file> builds a program that
        // writes its profile there at exit; --pgo-use <file> builds with it (a .profraw is merged by llvm-profdata).
        if (_args.Value("pgo-generate") is { Length: > 0 } pgoOut)
            flags = [.. flags, "-fprofile-instr-generate=" + Path.GetFullPath(pgoOut)];
        if (_args.Value("pgo-use") is { Length: > 0 } pgoIn)
            flags = [.. flags, "-fprofile-instr-use=" + await PgoProfile(compiler, Path.GetFullPath(pgoIn)), "-Wno-profile-instr-out-of-date",
                "-Wno-profile-instr-unprofiled"];
        if (llvmLibrary is not null)
        {
            extraSources = [.. extraSources, llvmLibrary];
            extraFiles["froglet-hybrid.h"] = FletCCompiler.HybridHeaderSource;
            // FROGLET_LLVM_LTO=1: clang's ThinLTO over the C and FletLlvm's IR, so either side inlines the other.
            if (Environment.GetEnvironmentVariable("FROGLET_LLVM_LTO") is "1" or "on")
            {
                flags = [.. flags, "-flto=thin"];
                if (FletCMimalloc.IsWindowsTarget(target))
                    linkerArguments = [.. linkerArguments, "-fuse-ld=lld"];
            }
        }
        if (hybrid is not null && hybridJit is not null)
        {
            extraSources = [.. extraSources, .. HybridBuild.Sources(Path.Combine(FrogPaths.Cache, "hybrid"), hybridJit, llvmTier)];
            extraFiles["froglet-hybrid.h"] = FletCCompiler.HybridHeaderSource;
            flags = [.. flags, "-I", Path.Combine(FrogPaths.Cache, "hybrid")];
            if (llvmTier)
            {
                // The LLVM tier loads LLVM's library at run time (dlopen, a thread of its own): nothing of LLVM is linked.
                extraFiles["froglet-llvmjit.h"] = FletCCompiler.LlvmJitHeaderSource;
                flags = [.. flags, FletCHybridPlan.LlvmTierDefine];
                if (!FletCMimalloc.IsWindowsTarget(target))
                    linkerArguments = [.. linkerArguments, "-ldl", "-lpthread"];
            }
        }
        if (tracy is not null)
        {
            // Debug information and frame pointers, for the call stacks of memory events; the profiler's header in
            // the runtime's unit too, so that its allocations are seen.
            flags = [.. flags, "-g", "-fno-omit-frame-pointer", .. FrogTracy.ClientDefines,
                "-DFROGLET_TRACY_STACK_DEPTH=" + tracy.StackDepth.ToString(CultureInfo.InvariantCulture),
                "-I", Path.Combine(tracy.SourceDirectory, "public"), "-include", TracyHeaderFileName];
            extraFiles[TracyHeaderFileName] = FletCCompiler.TracyHeaderSource;
            linkerArguments = [.. linkerArguments, tracy.ClientObject, .. FrogTracy.LinkerArguments(clang: IsClangDriver(compiler))];
        }
        // A hybrid build's runtime and JIT are units of their own, which the cache knows by path: their text goes in the key.
        string keyed = hybridJit is null ? source : source + '\0' + FletCCompiler.HybridRuntimeSource + '\0' +
            (llvmTier ? FletCCompiler.LlvmJitRuntimeSource + '\0' : "") +
            File.GetLastWriteTimeUtc(Path.Combine(hybridJit, "fletvm_jit.c")).Ticks + '\0' +
            File.GetLastWriteTimeUtc(Path.Combine(hybridJit, "fletvm_jit_stencils.h")).Ticks;
        string key = NativeCacheKey(compiler, [.. flags, .. extraSources], linkerArguments,
            tracy is null ? keyed : keyed + '\0' + FletCCompiler.TracyHeaderSource + '\0' + tracy.ClientKey);
        string directory = Path.Combine(FrogPaths.Cache, "native", key);
        string binary = Path.Combine(directory, OperatingSystem.IsWindows() ? "program.exe" : "program");

        if (!File.Exists(binary))
        {
            Stopwatch clock = Stopwatch.StartNew();
            NativeBuildReport build;
            using (RiverLoader loader = new(_out, "Compiling natively"))
            {
                loader.Report(0.2, "Compiling natively", Path.GetFileName(compiler));
                build = await NativeProgramBuild.BuildAsync(compiler, flags, linkerArguments, directory, binary, source,
                    NativeProgramBuild.Jobs(), extraSources, extraFiles);
                loader.Complete(success: build.ExitCode == 0);
            }
            if (build.ExitCode != 0)
            {
                // A missing standard header is the machine's set-up (no Visual C++), which the error already explains.
                bool setUp = Froglet.Tiering.FletMsvcEnvironment.HintFor(build.Error) is not null;
                Fail(setUp ? "The C compiler is not set up" : "The C compiler rejected the generated code",
                    Terminal.Truncate(build.Error.Trim(), 4000),
                    setUp
                        ? "Until then, your program runs on the VM (--vm)."
                        : "That is a C backend defect, not a problem with your program: it runs on the VM (--vm).");
                return (null, FailureExitCode);
            }
            _out.Error(_out.Dim($"  compiled natively with {Path.GetFileName(compiler)} in {FrogFormat.Duration(clock.Elapsed)} " +
                $"({profile.Name}, {build.Describe()}), cached"));
        }

        return (binary, 0);
    }

    /// <summary>
    /// The .profdata clang reads for --pgo-use: the file itself, or a .profraw merged beside it with the llvm-profdata
    /// next to the compiler. The merged file's name carries the raw one's size and date, so a new run merges again.
    /// </summary>
    private static async Task<string> PgoProfile(string compiler, string path)
    {
        if (!File.Exists(path))
            throw new CliUsageException($"--pgo-use: there is no profile at {path}.");
        if (!path.EndsWith(".profraw", StringComparison.OrdinalIgnoreCase))
            return path;
        FileInfo raw = new(path);
        string merged = Path.ChangeExtension(path, $"{raw.Length}-{raw.LastWriteTimeUtc.Ticks}.profdata");
        if (File.Exists(merged))
            return merged;
        string tool = Path.Combine(Path.GetDirectoryName(compiler) ?? "", OperatingSystem.IsWindows() ? "llvm-profdata.exe" : "llvm-profdata");
        if (!File.Exists(tool))
            tool = "llvm-profdata";
        ProcessStartInfo info = new(tool) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "merge", "-o", merged, path })
            info.ArgumentList.Add(argument);
        using Process process = Process.Start(info) ?? throw new CliUsageException("--pgo-use: llvm-profdata did not start.");
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new CliUsageException($"--pgo-use: llvm-profdata could not merge {path}: {error.Trim()}");
        return merged;
    }

    /// <summary>
    /// Where the C backend stopped, as " in 'f' at line 12" — the line when the instruction is in the entry file — or
    /// nothing when the reason is not tied to an instruction.
    /// </summary>
    private static string NativeRefusalPlace(RunContext run, FletCFallbackReason refused)
    {
        string place = refused.FunctionName is { } name && name != "$module" ? $" in '{name}'" : "";
        if (refused.SourceOffset < 0 || refused.SourceIndex != 0)
            return place;
        try
        {
            string text = File.ReadAllText(run.Entry);
            int line = 1;
            for (int index = 0; index < Math.Min(refused.SourceOffset, text.Length); index++)
            {
                if (text[index] == '\n')
                    line++;
            }
            return $"{place} at line {line}";
        }
        catch (IOException)
        {
            return place;
        }
    }

    /// <summary>
    /// Reads the C return type of a function the unit declares and checks it takes only the status pointer.
    /// The entry function is static, so its forward declaration may carry storage-class words first.
    /// </summary>
    private static bool TryReadFunctionSignature(string source, string name, out string returnType)
    {
        returnType = "";
        Match match = Regex.Match(source,
            @"^(?:FROGLET_MAYBE_UNUSED\s+)?(?:static\s+)?(?<type>[A-Za-z_][A-Za-z0-9_ \*]*?)\s*\b" + Regex.Escape(name) +
            @"\((?<parameters>[^)]*)\);",
            RegexOptions.Multiline | RegexOptions.NonBacktracking);
        if (!match.Success)
            return false;
        string parameters = match.Groups["parameters"].Value.Trim();
        if (!parameters.StartsWith("FrogletStatus", StringComparison.Ordinal) || parameters.Contains(','))
            return false;
        returnType = match.Groups["type"].Value.Trim();
        return true;
    }

    /// <summary>The C statement that prints an entry function's result, or null for a type it cannot print.</summary>
    private static string? NativePrint(string returnType) => returnType switch
    {
        "void" => "",
        "bool" => "puts(result ? \"true\" : \"false\");",
        "double" => "froglet_print_double(result);",
        "float" => "froglet_print_double((double)result);",
        "int64_t" or "int32_t" or "int16_t" or "int8_t" or "int" or "long" or "long long" =>
            "printf(\"%lld\\n\", (long long)result);",
        "uint64_t" or "uint32_t" or "uint16_t" or "uint8_t" =>
            "printf(\"%llu\\n\", (unsigned long long)result);",
        _ => null
    };

    private static string NativeCString(string? text)
    {
        if (text is null)
            return "NULL";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        StringBuilder sb = new(bytes.Length + 2);
        sb.Append('"');
        foreach (byte b in bytes)
        {
            switch (b)
            {
                case (byte)'"': sb.Append("\\\""); break;
                case (byte)'\\': sb.Append("\\\\"); break;
                case (byte)'?': sb.Append("\\?"); break;
                case >= 0x20 and < 0x7F: sb.Append((char)b); break;
                default: sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0')); break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string NativeGrantsSetup(FletRuntimeGrants grants)
    {
        StringBuilder sb = new();
        if (grants.WriteFolders.Count > 0)
        {
            sb.Append("static const char *const flet_grant_write_folders[] = { ");
            sb.AppendJoin(", ", grants.WriteFolders.Select(NativeCString));
            sb.AppendLine(" };");
        }
        if (grants.ReadFolders.Count > 0)
        {
            sb.Append("static const char *const flet_grant_read_folders[] = { ");
            sb.AppendJoin(", ", grants.ReadFolders.Select(NativeCString));
            sb.AppendLine(" };");
        }
        if (grants.Env is { Count: > 0 } envPatterns)
        {
            sb.Append("static const char *const flet_grant_env_patterns[] = { ");
            sb.AppendJoin(", ", envPatterns.Select(NativeCString));
            sb.AppendLine(" };");
        }
        sb.AppendLine("static const FrogletRuntimeGrants flet_program_grants = {");
        sb.Append("    ").Append(grants.IsUnrestricted ? "true" : "false").AppendLine(",");
        sb.Append("    ").Append(NativeCString(grants.BaseDirectory)).AppendLine(",");
        sb.Append("    ").Append(grants.WriteFolders.Count > 0 ? "flet_grant_write_folders" : "NULL").Append(", ")
            .Append(grants.WriteFolders.Count).AppendLine("u,");
        sb.Append("    ").Append(grants.ReadFolders.Count > 0 ? "flet_grant_read_folders" : "NULL").Append(", ")
            .Append(grants.ReadFolders.Count).AppendLine("u,");
        sb.Append("    ").Append(grants.Env is not null ? "true" : "false").AppendLine(",");
        sb.Append("    ").Append(grants.Env is { Count: > 0 } ? "flet_grant_env_patterns" : "NULL").Append(", ")
            .Append(grants.Env?.Count ?? 0).AppendLine("u,");
        sb.Append("    ").Append(NativeCString(grants.ManifestName)).AppendLine(",");
        sb.Append("    ").Append(NativeCString(grants.Holder)).AppendLine();
        sb.AppendLine("};");
        return sb.ToString();
    }

    /// <summary>
    /// The native program's <c>main</c>: run the top-level code, then the entry function and print its result,
    /// report a Froglet error as "CODE: message" on standard error with exit code 2, and release the globals.
    /// </summary>
    private static string NativeMainSource(string program, string? entryFunction, string? returnType,
        FletRuntimeGrants grants, string? frogPath = null, bool tracy = false, bool exitFromEntry = false)
    {
        // An instrumented build (froglet-tracy.h): the tee of standard output.
        string start = tracy ? "    froglet_tracy_program_start();\n" : "";
        string end = tracy ? "    froglet_tracy_program_end();\n" : "";
        string grantsTable = NativeGrantsSetup(grants);
        string frogPathInit = frogPath is not null
            ? $"    froglet_cli_set_frog_path({NativeCString(frogPath)});\n"
            : "";
        string call;
        if (entryFunction is null)
        {
            call = "";
        }
        else if (returnType == "void")
        {
            call = $$"""
                  if (status.code == NULL)
                      {{entryFunction}}(&status);

              """;
        }
        else if (exitFromEntry && returnType is "int64_t" or "int32_t" or "int16_t" or "int8_t" or "int" or "long" or "long long")
        {
            call = $$"""
                  if (status.code == NULL) {
                      {{returnType}} result = {{entryFunction}}(&status);
                      if (status.code == NULL)
                          exit_code = (int)result;
                  }

              """;
        }
        else
        {
            call = $$"""
                  if (status.code == NULL) {
                      {{returnType}} result = {{entryFunction}}(&status);
                      if (status.code == NULL)
                          {{NativePrint(returnType!)}}
                  }

              """;
        }
        return $$"""

            /* ───── Added by frog run --native: the program's main. ───── */
            #include <stdio.h>
            #include <stdlib.h>

            /* The shortest of %.15g and %.17g that reads back exactly, like the VM's number formatting. */
            FROGLET_MAYBE_UNUSED static void froglet_print_double(double value) {
                char text[64];
                snprintf(text, sizeof text, "%.15g", value);
                if (strtod(text, NULL) != value)
                    snprintf(text, sizeof text, "%.17g", value);
                puts(text);
            }

            {{grantsTable}}
            int main(int argc, char **argv) {
                froglet_cli_set_args(argc, argv);
            {{frogPathInit}}    froglet_grants_init(&flet_program_grants);
            {{start}}    FrogletStatus status = FROGLET_OK;
                int exit_code = 0;
                {{program}}(&status);
            {{call}}    if (status.code != NULL) {
                    fflush(stdout);
                    fprintf(stderr, "%s: %s\n", status.code, status.message != NULL ? status.message : "");
                    exit_code = 2;
                }
                flet_program_release();
            {{end}}    return exit_code;
            }

            """;
    }

    private static string NativeCacheKey(string compiler, string[] flags, IReadOnlyList<string> linkerArguments,
        string source)
    {
        StringBuilder material = new();
        material.Append(FrogVersion.Text).Append('\0').Append(compiler).Append('\0')
            .AppendJoin(' ', flags).Append('\0').AppendJoin(' ', linkerArguments).Append('\0')
            .Append(FletCCompiler.RuntimeHeaderSource).Append('\0').Append(FletCCompiler.RuntimeSource).Append('\0')
            .Append(source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())))[..24].ToLowerInvariant();
    }

    /// <summary>
    /// Runs the native program with its output streaming through. Its standard error is read: a Froglet error
    /// arrives there as "CODE: message" with exit code 2, and is reported the way the VM reports one.
    /// </summary>
    private int RunBinary(string binary, IReadOnlyDictionary<string, string>? environment = null, HybridFeedback? feedback = null)
    {
        Console.Out.Flush();
        ProcessStartInfo info = new(binary) { UseShellExecute = false, RedirectStandardError = true };
        if (feedback?.Enabled == true)
            info.Environment["FROGLET_HYBRID_DECISION_TAG"] = feedback.Tag;
        foreach (string argument in _args.Passthrough)
            info.ArgumentList.Add(argument);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            info.Environment[name] = value;
        using Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {binary}.");
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (feedback?.Enabled == true)
            error = feedback.Finish(error, process.ExitCode);
        Match failure = Regex.Match(error, @"^(?<code>FLET[A-Z]*\d+): (?<message>.*)$", RegexOptions.Multiline | RegexOptions.NonBacktracking);
        if (process.ExitCode == RuntimeErrorExitCode && failure.Success)
        {
            string code = failure.Groups["code"].Value;
            bool budgetExceeded = code == "FLET5001";
            _out.Error(_out.Bold(_out.Red("error")) + " " + _out.Dim(code) + ": " + _out.Bold(failure.Groups["message"].Value.TrimEnd()));
            Fail(budgetExceeded ? "The instruction budget ran out" : "Runtime error", null,
                FrogDiagnosticCatalog.Find(code) is { HasExamples: true }
                    ? $"frog explain {code} shows why, with an example and its fix."
                    : "The native program has no source positions yet: frog run --vm shows the line.");
            return RuntimeErrorExitCode;
        }
        if (error.Length > 0)
            Console.Error.Write(error);
        // Windows stops a program whose DLL it cannot load before its first line, and says nothing.
        if (OperatingSystem.IsWindows() && process.ExitCode is DllNotFound or DllEntryPointNotFound)
        {
            Fail("The native program did not start",
                process.ExitCode == DllNotFound
                    ? "Windows did not find a DLL it links (STATUS_DLL_NOT_FOUND): a library of a 'native' line, or " +
                      "python3.dll for 'interop python', is neither beside the program nor on the PATH."
                    : "A DLL it links lacks a function it calls (STATUS_ENTRYPOINT_NOT_FOUND): an older version of the " +
                      "library is first on the PATH.",
                "The VM loads the same libraries and names the missing one: frog run --vm.");
            return FailureExitCode;
        }
        return process.ExitCode;
    }

    /// <summary>STATUS_DLL_NOT_FOUND, 0xC0000135, as a process exit code.</summary>
    private const int DllNotFound = unchecked((int)0xC0000135);

    /// <summary>STATUS_ENTRYPOINT_NOT_FOUND, 0xC0000139, as a process exit code.</summary>
    private const int DllEntryPointNotFound = unchecked((int)0xC0000139);

    /// <summary>
    /// The C compiler, found as every frog command finds it (<see cref="FrogNativeTools.FindCCompiler"/>): <c>--cc</c>,
    /// else <c>FROGLET_CC</c>, else <c>CC</c>, else the first of clang, gcc and cc on the PATH — the order the
    /// benchmarks use too. A compiler named by <c>--cc</c> or <c>FROGLET_CC</c> that does not exist is an error naming
    /// it, the same for <c>frog run --native</c>, <c>frog build</c> and native libraries built from sources.
    /// </summary>
    private static string? FindCCompiler(string? requested = null) => FrogNativeTools.FindCCompiler(requested)?.Path;

    private static string? ResolveExecutable(string name) => FrogNativeTools.ResolveExecutable(name);

    // ───────────────────────────── refused tier ─────────────────────────────

    /// <summary>
    /// A tier that cannot take this program says why, in plain words, and offers the VM, which runs every
    /// Froglet program: on a terminal it asks, elsewhere it prints the command to rerun.
    /// </summary>
    private int RefusedTier(RunContext run, string title, string details, string? technical = null)
    {
        int width = Math.Clamp(_out.Width - 8, 40, 84);
        details = Wrap(details, width);
        string? reason = technical is null ? null : Wrap("Detail: " + technical, width);
        string rerun = $"frog run {Path.GetRelativePath(Environment.CurrentDirectory, run.Entry)} --vm";
        bool canAsk = _out.Interactive && !Console.IsInputRedirected;
        if (!canAsk)
        {
            Fail(title, reason is null ? details : details + "\n" + reason,
                "The VM runs every Froglet program: " + rerun);
            return FailureExitCode;
        }

        Console.Out.Flush();
        _out.Error();
        _out.Error("  " + _out.Yellow("⚠ ") + _out.Bold(title));
        _out.Error(Indent(details, "    "));
        if (reason is not null)
            _out.Error(_out.Dim(Indent(reason, "    ")));
        _out.Error();
        Console.Error.Write("  Run it on the VM instead? " + _out.Dim("[Y/n] "));
        string? answer = Console.ReadLine()?.Trim();
        if (answer is { Length: > 0 } && answer[0] is 'n' or 'N')
        {
            _out.Error(_out.Dim("  Nothing was run. Later: " + rerun));
            return FailureExitCode;
        }
        _out.Error(_out.Dim("  ↳ on the VM"));
        _out.Error();
        return RunOnVm(run);
    }

    /// <summary>Wraps each line of <paramref name="text"/> at word boundaries; long words are left whole.</summary>
    internal static string Wrap(string text, int width)
    {
        StringBuilder wrapped = new();
        foreach (string line in text.Split('\n'))
        {
            if (wrapped.Length > 0)
                wrapped.Append('\n');
            int column = 0;
            foreach (string word in line.Split(' '))
            {
                if (column > 0 && column + 1 + word.Length > width)
                {
                    wrapped.Append('\n');
                    column = 0;
                }
                else if (column > 0)
                {
                    wrapped.Append(' ');
                    column++;
                }
                wrapped.Append(word);
                column += word.Length;
            }
        }
        return wrapped.ToString();
    }
}
