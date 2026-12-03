using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── build --lib (the C ABI) ─────────────────────────────

    /// <summary>
    /// <c>frog build --lib [file.flet] [--static | --shared] [-o dir] [--name name] [--cc compiler]</c>: the module's
    /// exported functions as a C library — <c>lib&lt;name&gt;.a</c>, <c>lib&lt;name&gt;.dylib</c> (<c>.so</c>,
    /// <c>.dll</c>) and <c>&lt;name&gt;.h</c> — with CCMEL compiled in and nothing else to link but libc and libm.
    /// Docs/froglet/c-abi.md is the contract.
    /// </summary>
    private async Task<int> Build()
    {
        FletBuildTarget target = _args.Value("target") is null ? FletBuildTarget.Native : FletBuildTargets.Parse(_args.Value("target"))
            ?? throw new CliUsageException($"--target '{_args.Value("target")}' is not a target: native or web.");
        if (target == FletBuildTarget.Web)
        {
            if (_args.Flag("lib"))
                throw new CliUsageException("--lib builds a C library, which is native: frog build --target web builds for browsers.");
            return BuildWeb();
        }
        if (!_args.Flag("lib"))
        {
            throw new CliUsageException(
                "frog build makes C libraries and web builds: frog build --lib [file.flet], frog build --target web [site | file.flet]. " +
                "To run a program natively, use frog run --native.");
        }
        bool wantStatic = _args.Flag("static") || !_args.Flag("shared");
        bool wantShared = _args.Flag("shared") || !_args.Flag("static");
        // The runtime's allocator (Docs/froglet/memory.md): the C library's malloc by default — measured smaller at
        // rest and no slower than mimalloc — or mimalloc, one heap per world, when asked for.
        bool mimalloc = _args.Value("malloc") switch
        {
            null => false,
            "mimalloc" => FletCMimalloc.IsAvailable ? true : throw new CliUsageException(
                "--malloc mimalloc: mimalloc's sources were not found (beside frog in mimalloc/, in FROGLET_MIMALLOC_DIR, " +
                "or in the repository's ThirdParty/mimalloc)."),
            "system" => false,
            string other => throw new CliUsageException($"--malloc '{other}' is not an allocator: mimalloc or system.")
        };

        (string entry, FrogProject? project) = ResolveLibraryEntry();
        // One code base for every target (FROGLET_SPEC.md §15.3): logic.native.flet, when there is one, is the native build's.
        entry = FletBuildTargets.ResolveSourceFile(entry, FletBuildTarget.Native);
        string name = _args.Value("name") is { } requested
            ? FletCLibrary.IsValidName(requested)
                ? requested
                : throw new CliUsageException($"--name '{requested}' is not a C identifier: use letters, digits and '_'.")
            : FletCLibrary.TryNormalizeName(project?.Package.Name ?? Path.GetFileNameWithoutExtension(entry))
                ?? throw new CliUsageException("The library needs a name: --name mylib.");
        string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build"));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http);
        // The module, compiled with the glue its exported classes' members are called through (FletCLibrary.CompileSource).
        FletCLibraryResult library = FletCLibrary.CompileSource(File.ReadAllText(entry, Encoding.UTF8), entry, name, host,
            out FletCompilationResult compiled, Path.GetFileName(entry));
        if (!compiled.IsSuccess)
        {
            int errors = PrintDiagnostics(compiled.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compiled.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }

        if (!library.IsSuccess)
        {
            Fail($"'{Path.GetFileName(entry)}' cannot be built as a C library",
                string.Join("\n", library.Diagnostics.Select(reason => Wrap(reason.ToString(), Math.Clamp(_out.Width - 8, 40, 100)))),
                "frog explain " + library.Diagnostics[0].Code + " says why; Docs/froglet/c-abi.md lists what crosses the C ABI.");
            return FailureExitCode;
        }

        // What is exported but left out — a class member that cannot cross, an exported struct — said before building.
        foreach (FletCFallbackReason warning in library.Warnings)
            Warn(Wrap(warning.ToString(), Math.Clamp(_out.Width - 12, 40, 100)).Replace("\n", "\n    "));

        string? compiler = FindCCompiler(_args.Value("cc"));
        if (compiler is null)
        {
            Fail("No C compiler found",
                "frog build --lib compiles the library with clang, gcc or cc: --cc <path>, FROGLET_CC or CC choose one.",
                OperatingSystem.IsMacOS() ? "On macOS: xcode-select --install"
                    : OperatingSystem.IsWindows() ? "On Windows: install LLVM (clang)." : "On Linux: install gcc or clang.");
            return FailureExitCode;
        }

        Stopwatch clock = Stopwatch.StartNew();
        LibraryBuild build;
        using (RiverLoader loader = new(_out, "Building the library"))
        {
            loader.Report(0.2, "Building the library", Path.GetFileName(compiler));
            // The libraries the module's externs come from: the shared library links them; a program linking the
            // static one names them itself (the report lists them).
            IReadOnlyList<string> linker = host.NativeLibraries?.GetLinkerArguments(
                library.NativeLibraries, Path.GetDirectoryName(entry)) ?? [];
            build = await BuildLibrary(compiler, library, output, wantStatic, wantShared, linker, mimalloc);
            loader.Complete(success: build.Error is null);
        }
        if (build.Error is not null)
        {
            Fail("The C compiler rejected the library", Terminal.Truncate(build.Error.Trim(), 4000),
                "That is a defect of frog build --lib, not of your module: please report it with the module.");
            return FailureExitCode;
        }

        List<string> details = [];
        foreach (string file in build.Files)
            details.Add($"{DisplayPath(file)}  {FrogFormat.Bytes(new FileInfo(file).Length)}");
        details.Add($"{FrogFormat.Count(library.Functions.Count, "function", "functions")} exported: " +
            string.Join(", ", library.Functions.Select(function => function.Symbol)));
        if (library.Warnings.Count > 0)
            details.Add($"{FrogFormat.Count(library.Warnings.Count, "export", "exports")} left out (FLETC1518), listed above and in the header");
        if (library.NativeLibraries.Count > 0)
            details.Add("A program linking the static library also links: " + string.Join(", ", library.NativeLibraries));
        details.Add($"built with {Path.GetFileName(compiler)} in {FrogFormat.Duration(clock.Elapsed)}; the C sources are in " +
            DisplayPath(Path.Combine(output, "src")));
        Succeed($"Built the C library {name}", details);
        return 0;
    }

    /// <summary>The module to build: the file given, else the project's library module &lt;name&gt;.flet.</summary>
    private (string Entry, FrogProject? Project) ResolveLibraryEntry()
    {
        if (_args.Positionals.FirstOrDefault() is { } file)
        {
            string entry = Path.GetFullPath(file);
            if (!File.Exists(entry))
                throw new FrogPackageException($"The file '{DisplayPath(entry)}' does not exist.");
            if (!entry.EndsWith(".flet", StringComparison.OrdinalIgnoreCase))
                throw new CliUsageException($"'{file}' is not a Froglet file (.flet).");
            string? root = FrogProject.FindRoot(Path.GetDirectoryName(entry)!);
            return (entry, root is null ? null : FrogProject.LoadExact(root));
        }

        string projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
            "Nothing to build here: no file given and no Froglet project in this folder.",
            "Build a file directly (frog build --lib scoring.flet), or create a library: frog new mylib --lib");
        FrogProject project = FrogProject.LoadExact(projectRoot);
        string library = Path.Combine(project.Directory, (project.Package.Name ?? "") + ".flet");
        if (project.Package.Name is null || !File.Exists(library))
        {
            throw new FrogPackageException(
                $"This project has no library module: '{DisplayPath(library)}' does not exist.",
                "A library's exports live in <name>.flet, named after the project; or give the file: frog build --lib file.flet");
        }
        return (library, project);
    }

    private sealed record LibraryBuild(IReadOnlyList<string> Files, string? Error);

    /// <summary>
    /// Writes the sources to <c>output/src</c>, compiles the one translation unit, and makes the static archive and
    /// the shared library from it. Built in a staging folder and moved into place, so a failed build leaves the
    /// previous library intact. Every step is deterministic: no timestamp, no absolute path in the outputs.
    /// </summary>
    private static async Task<LibraryBuild> BuildLibrary(string compiler, FletCLibraryResult library, string output,
        bool wantStatic, bool wantShared, IReadOnlyList<string> linker, bool mimalloc = false)
    {
        // mimalloc's arguments: its macro, mode and headers for the library's unit, and its single-file build as a
        // second unit (FletCMimalloc). The last one is the source file; the rest are flags.
        IReadOnlyList<string> allocator = mimalloc ? FletCMimalloc.CompilerArguments() : [];
        string[] allocatorFlags = allocator.Count > 0 ? [.. allocator.Take(allocator.Count - 1)] : [];
        string? allocatorSource = allocator.Count > 0 ? allocator[^1] : null;
        string staging = output + "." + Guid.NewGuid().ToString("N")[..12] + ".tmp";
        string sources = Path.Combine(staging, "src");
        Directory.CreateDirectory(sources);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(staging, library.HeaderFileName), library.Header);
            await File.WriteAllTextAsync(Path.Combine(sources, library.HeaderFileName), library.Header);
            await File.WriteAllTextAsync(Path.Combine(sources, library.SourceFileName), library.Source);
            foreach ((string file, string text) in FletCLibraryResult.SupportFiles)
                await File.WriteAllTextAsync(Path.Combine(sources, file), text);

            string[] flags = [.. LibraryCompilerFlags(sources), .. allocatorFlags];
            List<string> produced = [library.HeaderFileName];
            if (wantStatic)
            {
                string objectFile = Path.Combine(staging, library.Name + ".o");
                (int code, string error) = await Execute(compiler,
                    [.. flags, "-c", library.SourceFileName, "-o", objectFile], sources, null);
                if (code != 0)
                    return new LibraryBuild([], error);
                List<string> objects = [objectFile];
                if (allocatorSource is not null)
                {
                    // Its own object in the archive: a program linking two Froglet libraries pulls it once.
                    string allocatorObject = Path.Combine(staging, library.Name + "-mimalloc.o");
                    (code, error) = await Execute(compiler, [.. flags, "-c", allocatorSource, "-o", allocatorObject], sources, null);
                    if (code != 0)
                        return new LibraryBuild([], error);
                    objects.Add(allocatorObject);
                }
                string archive = OperatingSystem.IsWindows() ? library.Name + "_static.lib" : "lib" + library.Name + ".a";
                (code, error) = await Archive(compiler, Path.Combine(staging, archive), objects, sources);
                foreach (string file in objects)
                    File.Delete(file);
                if (code != 0)
                    return new LibraryBuild([], error);
                produced.Add(archive);
            }
            if (wantShared)
            {
                string shared = OperatingSystem.IsWindows() ? library.Name + ".dll"
                    : OperatingSystem.IsMacOS() ? "lib" + library.Name + ".dylib" : "lib" + library.Name + ".so";
                List<string> arguments = [.. flags, "-shared", library.SourceFileName, .. allocatorSource is null ? [] : new[] { allocatorSource },
                    "-o", Path.Combine(staging, shared)];
                if (OperatingSystem.IsMacOS())
                    arguments.AddRange(["-Wl,-install_name,@rpath/" + shared, "-Wl,-x"]);
                else if (!OperatingSystem.IsWindows())
                    arguments.AddRange(["-Wl,-soname," + shared, "-s"]);
                arguments.AddRange(linker);
                if (!OperatingSystem.IsWindows())
                    arguments.Add("-lm");
                (int code, string error) = await Execute(compiler, arguments, sources, null);
                if (code != 0)
                    return new LibraryBuild([], error);
                produced.Add(shared);
            }

            // Into place: the files this build makes replace their previous versions; nothing else in the folder moves.
            Directory.CreateDirectory(output);
            string target = Path.Combine(output, "src");
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.Move(sources, target);
            List<string> files = [];
            foreach (string file in produced)
            {
                string destination = Path.Combine(output, file);
                File.Move(Path.Combine(staging, file), destination, overwrite: true);
                files.Add(destination);
            }
            return new LibraryBuild(files, null);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// The flags a library is compiled with: optimised, position independent, every symbol hidden but the exports,
    /// and the build folder mapped away so no absolute path reaches the output.
    /// </summary>
    internal static string[] LibraryCompilerFlags(string sources)
    {
        List<string> flags = ["-std=c11", "-O2", "-fvisibility=hidden", "-ffile-prefix-map=" + sources + "=."];
        if (!OperatingSystem.IsWindows())
            flags.Add("-fPIC");
        return [.. flags];
    }

    /// <summary>
    /// The static archive, deterministic: GNU and LLVM ar take the D modifier (no timestamps, uids or modes); Apple's
    /// ar honours ZERO_AR_DATE instead. An llvm-ar beside the compiler is preferred, so --cc picks the whole toolchain.
    /// </summary>
    private static Task<(int Code, string Error)> Archive(string compiler, string archive, IReadOnlyList<string> objects, string directory)
    {
        string? sibling = Path.GetDirectoryName(compiler) is { Length: > 0 } folder
            ? ResolveExecutable(Path.Combine(folder, OperatingSystem.IsWindows() ? "llvm-ar.exe" : "llvm-ar"))
            : null;
        string? tool = sibling ?? ResolveExecutable("llvm-ar") ?? ResolveExecutable("ar");
        if (tool is null)
            return Task.FromResult((1, "No archiver found: frog build --lib makes the static library with ar or llvm-ar."));
        bool apple = OperatingSystem.IsMacOS() && !Path.GetFileName(tool).StartsWith("llvm-", StringComparison.Ordinal);
        if (File.Exists(archive))
            File.Delete(archive);
        return Execute(tool, [apple ? "rcs" : "rcsD", archive, .. objects], directory,
            apple ? new Dictionary<string, string> { ["ZERO_AR_DATE"] = "1" } : null);
    }

    private static async Task<(int Code, string Error)> Execute(string file, IEnumerable<string> arguments,
        string directory, IReadOnlyDictionary<string, string>? environment)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        foreach ((string key, string value) in environment ?? new Dictionary<string, string>())
            info.Environment[key] = value;
        using Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {file}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await stderr) + (await stdout));
    }
}
