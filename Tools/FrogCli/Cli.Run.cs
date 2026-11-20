using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;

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
    /// <c>frog run [fichier.flet] [--vm|--il|--native] [--entry fonction]</c>. A file runs on its own when no
    /// manifest governs it; inside a project, dependencies are installed first if needed.
    /// </summary>
    private async Task<int> RunProject()
    {
        RunTier tier = SelectTier();
        string? file = _args.Positionals.FirstOrDefault();
        string entry;
        FrogProject? project;
        if (file is not null)
        {
            entry = Path.GetFullPath(file);
            if (!File.Exists(entry))
                throw new FrogPackageException($"Le fichier « {DisplayPath(entry)} » n'existe pas.");
            if (!entry.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
                throw new CliUsageException($"« {file} » n'est pas un fichier Froglet (.flet).");
            // The project is the one governing the file, wherever frog is launched from — or none at all.
            string? root = FrogProject.FindRoot(Path.GetDirectoryName(entry)!);
            project = root is null ? null : FrogProject.LoadExact(root);
        }
        else
        {
            string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
                "Rien à exécuter ici : aucun fichier indiqué et aucun projet Froglet dans ce dossier.",
                "Lancez un fichier directement (frog run hello.flet), ou créez un projet : frog init");
            project = FrogProject.LoadExact(root);
            entry = project.Manifest.Startup is { } startup
                ? Path.Combine(project.Directory, startup.FilePath)
                : Path.Combine(project.Directory, "main.flet");
            if (!File.Exists(entry))
            {
                throw new FrogPackageException($"Rien à exécuter : « {DisplayPath(entry)} » n'existe pas.",
                    "Indiquez un fichier (frog run jeu.flet) ou une ligne « startup » dans froglet.fletproj.");
            }
        }

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        // A command-line run has no budget unless asked for one: Ctrl+C stops a runaway loop, and the
        // embedding default (a million instructions, meant for game scripts) would stop ordinary programs.
        long budget = long.MaxValue;
        if (_args.Value("max-instructions") is { } text && (!long.TryParse(text, out budget) || budget <= 0))
            throw new CliUsageException("--max-instructions attend un entier positif.");

        // The manifest's startup applies when frog picked the file from it, not to an explicit file.
        FletProjectStartup? startupLine = file is null ? project?.Manifest.Startup : null;
        string? entryFunction = _args.Value("entry") ??
            (startupLine is { Kind: FletProjectStartupKind.Function } ? startupLine.Target : null);
        string? startupEvent = startupLine is { Kind: FletProjectStartupKind.Event } ? startupLine.Target : null;

        FletHost host = CreateHost(Console.Out, InstalledNativeLibraries(project));
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!compilation.IsSuccess)
        {
            Fail("La compilation a échoué",
                string.Join("\n", compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())), null);
            return FailureExitCode;
        }

        RunContext run = new(entry, compilation.Module!, host, budget, entryFunction, startupEvent);
        return tier switch
        {
            RunTier.Il => RunOnIl(run),
            RunTier.Native => await RunNative(run),
            _ => RunOnVm(run)
        };
    }

    private sealed record RunContext(
        string Entry,
        Froglet.Bytecode.BytecodeModule Module,
        FletHost Host,
        long Budget,
        string? EntryFunction,
        string? StartupEvent);

    private RunTier SelectTier()
    {
        RunTier[] chosen = new (string Flag, RunTier Tier)[] { ("vm", RunTier.Vm), ("il", RunTier.Il), ("native", RunTier.Native) }
            .Where(option => _args.Flag(option.Flag))
            .Select(option => option.Tier)
            .ToArray();
        if (chosen.Length > 1)
            throw new CliUsageException("choisissez un seul tier d'exécution : --vm, --il ou --native.");
        return chosen.Length == 0 ? RunTier.Vm : chosen[0];
    }

    private async Task InstallBeforeRun(FrogProject project)
    {
        using RegistryScope scope = new(OpenRegistry(project));
        FrogInstallReport report;
        using (RiverLoader loader = new(_out, "Résolution des dépendances"))
        {
            report = await FrogInstaller.InstallAsync(new FrogInstallRequest
            {
                Project = project,
                Registry = scope.Registry,
                Cache = new FrogCache(FrogPaths.Cache),
                Progress = new InstallProgress(loader)
            });
            loader.Complete(success: true);
        }
        _out.Error(_out.Dim($"  {FrogFormat.Count(report.Lock.Packages.Count, "dépendance installée", "dépendances installées")}" +
            $" en {FrogFormat.Duration(report.Elapsed)}"));
    }

    private static bool NeedsInstall(FrogProject project)
    {
        if (project.Manifest.Dependencies.Count == 0 && !File.Exists(project.LockPath))
            return false;
        FletDependencyLock? packageLock = project.ReadLock();
        if (packageLock is null || !packageLock.MatchesManifest(project.Manifest.Dependencies))
            return true;
        return packageLock.Packages.Any(package => !File.Exists(Path.Combine(
            FletPackageLayout.PackageDirectory(project.Directory, package.Name), FletProjectManifest.DefaultFileName)));
    }

    /// <summary>The native files the installed packages ship, so <c>extern</c> calls find them.</summary>
    private static IReadOnlyList<FletNativeLibrary> InstalledNativeLibraries(FrogProject? project)
    {
        if (project is null)
            return [];
        FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(project.Manifest, new DiagnosticBag());
        if (installed is null)
            return [];
        HashSet<string> mapped = new(StringComparer.Ordinal);
        return installed.Packages
            .SelectMany(package => package.NativeLibraries)
            .Where(library => library.Platform == FletNativeLibrary.CurrentPlatform && mapped.Add(library.Name))
            .ToArray();
    }

    // ───────────────────────────── VM ─────────────────────────────

    private int RunOnVm(RunContext run)
    {
        using FletVirtualMachine machine = new(run.Module, run.Host);
        FletExecutionOptions options = new() { InstructionBudget = run.Budget };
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
        Console.Out.Flush();
        if (!result.IsSuccess)
        {
            bool budgetExceeded = result.Error?.Code == "FLET5001";
            Fail(budgetExceeded ? "Le budget d'instructions est épuisé" : "Erreur à l'exécution", result.Error?.ToString(),
                budgetExceeded ? "Augmentez --max-instructions, ou retirez-le : frog run n'a pas de limite par défaut." : null);
            return RuntimeErrorExitCode;
        }
        return 0;
    }

    // ───────────────────────────── IL ─────────────────────────────

    private int RunOnIl(RunContext run)
    {
        if (run.EntryFunction is not null)
        {
            return RefusedTier(run, "Le tier IL ne sait pas encore démarrer sur une fonction",
                $"La fonction d'entrée « {run.EntryFunction} » (ligne startup ou --entry) se lance sur la VM ; " +
                "le tier IL exécute le code de haut niveau du fichier et ses événements.");
        }

        FletIlModuleCompilationResult il = new FletIlCompiler(run.Module, run.Host).CompileModule();
        if (!il.IsSuccess)
        {
            return RefusedTier(run, "Le tier IL ne sait pas encore compiler ce programme",
                "Le tier IL couvre le code typé ; un programme qu'il refuse tourne tel quel sur la VM.",
                il.FailureReason);
        }

        using FletIlCompiledModule module = il.Module!;
        try
        {
            module.Initialize();
            if (run.StartupEvent is not null)
                module.InvokeEventValues(run.StartupEvent);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            while (exception is TargetInvocationException { InnerException: { } inner })
                exception = inner;
            Console.Out.Flush();
            Fail("Erreur à l'exécution", IlDynamicOperations.GetExceptionValue(exception).AsError().ToString(), null);
            return RuntimeErrorExitCode;
        }
        Console.Out.Flush();
        return 0;
    }

    // ───────────────────────────── native (C backend) ─────────────────────────────

    private async Task<int> RunNative(RunContext run)
    {
        string function = run.EntryFunction ?? "main";
        Froglet.Bytecode.FletFunction? declared = run.Module.Functions.FirstOrDefault(candidate => candidate.Name == function);
        if (declared is null)
        {
            return RefusedTier(run, "Le backend C compile une fonction, pas un script",
                $"Ce fichier n'a pas de fonction « {function} ». Le backend C ne compile pas le code de haut niveau : " +
                $"il part d'une fonction sans paramètre, par défaut main (ou celle de --entry / « startup … function »), " +
                "et affiche ce qu'elle renvoie.\n" +
                "Par exemple :  fun main(): Int { return fib(30); }");
        }
        if (declared.ParameterCount != 0)
        {
            return RefusedTier(run, "La fonction d'entrée prend des paramètres",
                $"« {function} » attend {FrogFormat.Count(declared.ParameterCount, "paramètre", "paramètres")} ; " +
                "le programme natif l'appelle sans argument.");
        }

        FletCCompilationResult emitted = new FletCCompiler(run.Module, run.Host).CompileFunction(function);
        if (!emitted.IsSuccess)
        {
            return RefusedTier(run, "Le backend C ne sait pas encore compiler ce programme",
                "Il compile pour l'instant les nombres, booléens, records, énumérations et listes ; " +
                "les chaînes de caractères et print n'existent pas encore en natif.",
                emitted.FailureReason?.ToString());
        }

        if (!TryReadEntrySignature(emitted.Source!, emitted.EntryPointName!, out string returnType))
        {
            return RefusedTier(run, "Le backend C a produit une fonction d'entrée inattendue",
                $"La signature de « {function} » n'a pas pu être lue dans le C généré.");
        }

        string? compiler = FindCCompiler();
        if (compiler is null)
        {
            return RefusedTier(run, "Aucun compilateur C trouvé",
                "Le backend natif construit le programme avec clang, gcc ou cc (ou la variable CC).\n" +
                (OperatingSystem.IsMacOS()
                    ? "Sur macOS : xcode-select --install"
                    : OperatingSystem.IsWindows() ? "Sur Windows : installez LLVM (clang)." : "Sur Linux : installez gcc ou clang."));
        }

        string mainSource = NativeMainSource(emitted.EntryPointName!, returnType);
        IReadOnlyList<string> linkerArguments = run.Host.NativeLibraries?.GetLinkerArguments(
            emitted.NativeLibraries, Path.GetDirectoryName(run.Entry)) ?? [];
        string[] flags = ["-std=c11", "-O2"];
        string key = NativeCacheKey(compiler, flags, linkerArguments, emitted.Source!, mainSource);
        string directory = Path.Combine(FrogPaths.Cache, "native", key);
        string binary = Path.Combine(directory, OperatingSystem.IsWindows() ? "programme.exe" : "programme");

        if (!File.Exists(binary))
        {
            Stopwatch clock = Stopwatch.StartNew();
            (int exitCode, string error) build;
            using (RiverLoader loader = new(_out, "Compilation native"))
            {
                loader.Report(0.2, "Compilation native", Path.GetFileName(compiler));
                build = await BuildNative(compiler, flags, linkerArguments, directory, binary, emitted.Source!, mainSource);
                loader.Complete(success: build.exitCode == 0);
            }
            if (build.exitCode != 0)
            {
                Fail("Le compilateur C a refusé le code généré",
                    Terminal.Truncate(build.error.Trim(), 4000),
                    "C'est un défaut du backend C, pas de votre programme : il tourne sur la VM (--vm).");
                return FailureExitCode;
            }
            _out.Error(_out.Dim($"  compilé en natif avec {Path.GetFileName(compiler)} en {FrogFormat.Duration(clock.Elapsed)}, " +
                "mis en cache"));
        }

        return RunBinary(binary);
    }

    /// <summary>Reads the C return type of the entry function and checks it takes only the status pointer.</summary>
    private static bool TryReadEntrySignature(string source, string entryPoint, out string returnType)
    {
        returnType = "";
        Match match = Regex.Match(source,
            @"^(?<type>[A-Za-z_][A-Za-z0-9_ \*]*?)\s*\b" + Regex.Escape(entryPoint) + @"\((?<parameters>[^)]*)\);",
            RegexOptions.Multiline);
        if (!match.Success)
            return false;
        string parameters = match.Groups["parameters"].Value.Trim();
        if (!parameters.StartsWith("FrogletStatus", StringComparison.Ordinal) || parameters.Contains(','))
            return false;
        returnType = match.Groups["type"].Value.Trim();
        return true;
    }

    /// <summary>The <c>main</c> of the native program: call the entry, report a Froglet error, print the result.</summary>
    private static string NativeMainSource(string entryPoint, string returnType)
    {
        string print = returnType switch
        {
            "void" => "",
            "bool" => "    puts(result ? \"true\" : \"false\");\n",
            "double" => "    froglet_print_double(result);\n",
            "float" => "    froglet_print_double((double)result);\n",
            "int64_t" or "int32_t" or "int16_t" or "int8_t" or "int" or "long" or "long long" =>
                "    printf(\"%lld\\n\", (long long)result);\n",
            "uint64_t" or "uint32_t" or "uint16_t" or "uint8_t" =>
                "    printf(\"%llu\\n\", (unsigned long long)result);\n",
            _ => "    (void)result;\n"
        };
        string call = returnType == "void"
            ? $"    {entryPoint}(&status);\n"
            : $"    {returnType} result = {entryPoint}(&status);\n";
        return $$"""
            /* Generated by frog run --native. */
            #include "froglet-rt.h"
            #include <stdio.h>
            #include <stdlib.h>

            {{returnType}} {{entryPoint}}(FrogletStatus *);

            /* The shortest of %.15g and %.17g that reads back exactly, like the VM's number formatting. */
            static void froglet_print_double(double value) {
                char text[64];
                snprintf(text, sizeof text, "%.15g", value);
                if (strtod(text, NULL) != value)
                    snprintf(text, sizeof text, "%.17g", value);
                puts(text);
            }

            int main(void) {
                FrogletStatus status = FROGLET_OK;
            {{call}}    if (status.code != NULL) {
                    fprintf(stderr, "%s: %s\n", status.code, status.message != NULL ? status.message : "");
                    return 2;
                }
            {{print}}    return 0;
            }

            """;
    }

    private static string NativeCacheKey(string compiler, string[] flags, IReadOnlyList<string> linkerArguments,
        string source, string mainSource)
    {
        StringBuilder material = new();
        material.Append(FrogVersion.Text).Append('\0').Append(compiler).Append('\0')
            .AppendJoin(' ', flags).Append('\0').AppendJoin(' ', linkerArguments).Append('\0')
            .Append(FletCCompiler.RuntimeHeaderSource).Append('\0').Append(FletCCompiler.RuntimeSource).Append('\0')
            .Append(source).Append('\0').Append(mainSource);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())))[..24].ToLowerInvariant();
    }

    private static async Task<(int ExitCode, string Error)> BuildNative(string compiler, string[] flags,
        IReadOnlyList<string> linkerArguments, string directory, string binary, string source, string mainSource)
    {
        // Built in a sibling folder and moved into place, so a failed or interrupted build never leaves a
        // half-written binary in the cache.
        string staging = directory + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            await File.WriteAllTextAsync(Path.Combine(staging, "programme.c"), source);
            await File.WriteAllTextAsync(Path.Combine(staging, "main.c"), mainSource);
            string output = Path.Combine(staging, Path.GetFileName(binary));
            List<string> arguments = [.. flags, "-I", staging, Path.Combine(staging, "programme.c"),
                Path.Combine(staging, "froglet-rt.c"), Path.Combine(staging, "main.c"), "-o", output, .. linkerArguments];
            if (!OperatingSystem.IsWindows())
                arguments.Add("-lm");

            ProcessStartInfo info = new(compiler)
            {
                WorkingDirectory = staging,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in arguments)
                info.ArgumentList.Add(argument);
            using Process process = Process.Start(info) ?? throw new FrogPackageException($"Impossible de lancer {compiler}.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string error = (await stderr) + (await stdout);
            if (process.ExitCode != 0)
                return (process.ExitCode, error);

            Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            Directory.Move(staging, directory);
            return (0, error);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static int RunBinary(string binary)
    {
        Console.Out.Flush();
        ProcessStartInfo info = new(binary) { UseShellExecute = false };
        using Process process = Process.Start(info) ?? throw new FrogPackageException($"Impossible de lancer {binary}.");
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>The C compiler: <c>CC</c> if set, else the first of clang, gcc and cc that answers.</summary>
    private static string? FindCCompiler()
    {
        List<string> candidates = [];
        if (Environment.GetEnvironmentVariable("CC") is { Length: > 0 } configured)
            candidates.Add(configured);
        candidates.AddRange(["clang", "gcc", "cc"]);
        foreach (string candidate in candidates)
        {
            string? path = ResolveExecutable(candidate);
            if (path is not null)
                return path;
        }
        return null;
    }

    private static string? ResolveExecutable(string name)
    {
        if (Path.IsPathRooted(name))
            return File.Exists(name) ? name : null;
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ""] : [""];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                string path = Path.Combine(directory, name + extension);
                if (File.Exists(path))
                    return path;
            }
        }
        return null;
    }

    // ───────────────────────────── refused tier ─────────────────────────────

    /// <summary>
    /// A tier that cannot take this program says why, in plain French, and offers the VM, which runs every
    /// Froglet program: on a terminal it asks, elsewhere it prints the command to rerun.
    /// </summary>
    private int RefusedTier(RunContext run, string title, string details, string? technical = null)
    {
        int width = Math.Clamp(_out.Width - 8, 40, 84);
        details = Wrap(details, width);
        string? reason = technical is null ? null : Wrap("Détail : " + technical, width);
        string rerun = $"frog run {Path.GetRelativePath(Environment.CurrentDirectory, run.Entry)} --vm";
        bool canAsk = _out.Interactive && !Console.IsInputRedirected;
        if (!canAsk)
        {
            Fail(title, reason is null ? details : details + "\n" + reason,
                "La VM exécute tous les programmes Froglet : " + rerun);
            return FailureExitCode;
        }

        Console.Out.Flush();
        _out.Error();
        _out.Error("  " + _out.Yellow("⚠ ") + _out.Bold(title));
        _out.Error(Indent(details, "    "));
        if (reason is not null)
            _out.Error(_out.Dim(Indent(reason, "    ")));
        _out.Error();
        Console.Error.Write("  Exécuter sur la VM à la place ? " + _out.Dim("[O/n] "));
        string? answer = Console.ReadLine()?.Trim();
        if (answer is { Length: > 0 } && answer[0] is 'n' or 'N')
        {
            _out.Error(_out.Dim("  Rien n'a été exécuté. Plus tard : " + rerun));
            return FailureExitCode;
        }
        _out.Error(_out.Dim("  ↳ sur la VM"));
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
