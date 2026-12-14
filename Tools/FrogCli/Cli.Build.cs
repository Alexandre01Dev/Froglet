using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    private async Task<int> BuildNativeExecutable()
    {
        string? file = _args.Positionals.FirstOrDefault();
        string entry;
        FrogProject? project;
        if (file is not null)
        {
            entry = Path.GetFullPath(file);
            if (!File.Exists(entry))
                throw new FrogPackageException($"The file '{DisplayPath(entry)}' does not exist.");
            string? root = FrogProject.FindRoot(Path.GetDirectoryName(entry)!);
            project = root is null ? null : LoadProjectExact(root);
        }
        else
        {
            string root = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
                "Nothing to build here: no file given and no Froglet project in this folder.");
            project = LoadProjectExact(root);
            entry = project.Manifest.Startup is { } startup
                ? Path.Combine(project.Directory, startup.FilePath)
                : Path.Combine(project.Directory, "main.flet");
            if (!File.Exists(entry))
                throw new FrogPackageException($"Nothing to build: '{DisplayPath(entry)}' does not exist.");
        }

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        FletProjectStartup? startupLine = file is null ? project?.Manifest.Startup : null;
        string? entryFunction = _args.Value("entry") ??
            (startupLine is { Kind: FletProjectStartupKind.Function } ? startupLine.Target : null);

        FletEventLoop loop = new();
        using HttpFletModule http = new(loop, TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http,
            projectRoot: project?.Directory ?? ProjectRootOf(entry), grants: GrantsOf(project));
        long compileStart = Stopwatch.GetTimestamp();
        FletCompilationResult compilation = FletCompilation.Create(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry).Compile(host);
        ReportPhase("front end", compileStart);
        if (!compilation.IsSuccess)
        {
            int errors = PrintDiagnostics(compilation.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compilation.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }
        if (compilation.Diagnostics.Count > 0)
            PrintDiagnostics(compilation.Diagnostics);

        RunContext run = new(entry, compilation.Module!, host, long.MaxValue, entryFunction, null, http, loop, [],
            project?.Manifest.Allocator ?? FletNativeAllocator.Auto, project?.Manifest.Hybrid ?? FletNativeHybrid.Off);
        (string? binary, int code) = await BuildNativeProgram(run, tracy: null, feedback: null, exitFromEntry: true);
        if (binary is null)
            return code;

        string ext = OperatingSystem.IsWindows() ? ".exe" : "";
        string defaultName = (project?.Package.Name ?? Path.GetFileNameWithoutExtension(entry)) + ext;
        string outputPath = _args.Value("output") is { Length: > 0 } requested
            ? Path.GetFullPath(requested)
            : Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", defaultName);
        if (Directory.Exists(outputPath))
            outputPath = Path.Combine(outputPath, defaultName);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.Copy(binary, outputPath, overwrite: true);
        _out.Line($"Built native executable: {DisplayPath(outputPath)}");
        return 0;
    }

    // ───────────────────────────── build --lib (the C ABI) ─────────────────────────────

    /// <summary>
    /// <c>frog build --lib [file.flet] [--static | --shared] [-o dir] [--name name] [--cc compiler]</c>: the module's
    /// exported functions as a C library — <c>lib&lt;name&gt;.a</c>, <c>lib&lt;name&gt;.dylib</c> (<c>.so</c>,
    /// <c>.dll</c>) and <c>&lt;name&gt;.h</c> — with CCMEL compiled in and nothing else to link but libc and libm.
    /// Docs/froglet/c-abi.md is the contract.
    /// </summary>
    private async Task<int> Build()
    {
        // frog build --target jvm: the program as a jar java -jar runs (Cli.JvmProgram.cs).
        if (TargetsJvm && !_args.Flag("java"))
            return await JvmProgram(run: false);
        string? platform = TargetPlatform();
        if (_args.Flag("print-native-files"))
            return PrintNativeFiles(platform);
        if (_args.Flag("bytecode"))
            return await BuildBytecode();
        if (_args.Flag("native") || _args.Flag("ccmel"))
            return await BuildNativeExecutable();
        if (_args.Flag("java"))
            return await BuildJava();
        if (_args.Flag("python"))
            return await BuildPython();
        if (_args.Flag("mod"))
        {
            if (_args.Flag("lib") || platform is not null)
                throw new CliUsageException("--mod builds a .fletmod, which runs wherever the game runs: no --lib, no --target.");
            return BuildMod();
        }
        if (_args.Flag("package"))
        {
            if (_args.Flag("lib") || platform is not null)
                throw new CliUsageException("--package precompiles a library for every target: no --lib, no --target.");
            return BuildPackage();
        }
        FletBuildTarget target = platform is null ? FletBuildTarget.Native : FletPlatforms.TargetOf(platform);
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
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        // The runtime's allocator (Docs/froglet/memory.md, FletCMimalloc.Choose): --malloc, then FROGLET_MIMALLOC, then
        // the manifest's allocator line, then auto — the C library's malloc for a library, which a host loads and
        // budgets: smaller at rest than mimalloc on Linux and Windows. mimalloc, one heap per world, when asked for.
        FletAllocatorChoice allocator = FletCMimalloc.Choose(_args.Value("malloc"),
            Environment.GetEnvironmentVariable("FROGLET_MIMALLOC"), project?.Manifest.Allocator ?? FletNativeAllocator.Auto,
            FletNativeArtifact.Library, windowsTarget: false, FletCMimalloc.IsAvailable);
        if (allocator.Error is { } allocatorError)
            throw new CliUsageException(allocatorError);
        bool mimalloc = allocator.UsesMimalloc;
        // One code base for every platform (FROGLET_SPEC.md §15.4.4): logic.android.flet, logic.mobile.flet or
        // logic.native.flet, when there is one, is the build's.
        entry = FletPlatforms.ResolveSourceFile(entry, platform ?? FletPlatforms.DefaultFor(FletBuildTarget.Native));
        if (RefuseWebPage(entry) is { } refused)
            return refused;
        // A site's library is named after its application's file, the name the host looks it up by (scalpel.fletx's
        // library is .lily/froglet/libscalpel.so, scalpel.native.fletx's too).
        FletProjectManifest? manifest = project?.Manifest;
        string? site = manifest?.FullPathOf(manifest.SiteFolder);
        string? siteName = site is null ? null : Path.GetFileNameWithoutExtension(FletPage.ApplicationFile(entry) ?? entry);
        string name = _args.Value("name") is { } requested
            ? FletCLibrary.IsValidName(requested)
                ? requested
                : throw new CliUsageException($"--name '{requested}' is not a C identifier: use letters, digits and '_'.")
            : FletCLibrary.TryNormalizeName(siteName ?? project?.Package.Name ?? Path.GetFileNameWithoutExtension(entry))
                ?? throw new CliUsageException("The library needs a name: --name mylib.");
        // A project with a site folder (FROGLET_SPEC.md §15.1.3) builds the whole site there: the library where the
        // host loads it (<site>/.lily/froglet), the page, its style sheets and the public files beside it.
        string output = Path.GetFullPath(_args.Value("output") ?? (site is not null
            ? Path.Combine(site, ".lily", "froglet")
            : Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build")));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, platform, project?.Directory);
        // The module, compiled with the glue its exported classes' members are called through (FletCLibrary.CompileSource).
        long compileStart = Stopwatch.GetTimestamp();
        FletCLibraryResult library = FletCLibrary.CompileSource(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry, name, host,
            out FletCompilationResult compiled, Path.GetFileName(entry));
        ReportPhase("Froglet and C emission", compileStart);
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

        IReadOnlyList<Froglet.Compilation.Foreign.FletForeignFile> foreign = Froglet.Compilation.Foreign.FletForeignBindings
            .Generate(compiled.Module!.Externs, platform ?? FletPlatforms.DefaultFor(FletBuildTarget.Native));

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
            build = await BuildLibrary(compiler, library, output, wantStatic, wantShared, linker, foreign, platform, mimalloc,
                _args.Flag("dev"));
            loader.Complete(success: build.Error is null);
        }
        ReportPhase("C compiler", Stopwatch.GetTimestamp() - (long)(clock.Elapsed.TotalSeconds * Stopwatch.Frequency));
        if (build.Error is not null)
        {
            Fail("The C compiler rejected the library", Terminal.Truncate(build.Error.Trim(), 4000),
                foreign.Any(file => file.Name == "froglet_foreign_jni.c") && build.Error.Contains("jni.h", StringComparison.Ordinal)
                    ? "The Kotlin glue needs JNI: build for android with the NDK's clang, --cc " +
                      "<ndk>/toolchains/llvm/prebuilt/<host>/bin/aarch64-linux-android30-clang."
                    : "That is a defect of frog build --lib, not of your module: please report it with the module.");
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
        if (wantShared && project is not null)
        {
            foreach (string copied in CopyProjectNativeLibraries(host, library.NativeLibraries, project.Directory, output,
                         Path.GetDirectoryName(entry), build.Files))
                details.Add($"{DisplayPath(copied)}  copied beside it: a native library of the project it loads");
        }
        details.Add($"built with {Path.GetFileName(compiler)} ({(_args.Flag("dev") ? "dev, -O1" : "release, -O2")}" +
            (build.Parts is { } parts ? $", {parts.Describe()}" : "") +
            $") in {FrogFormat.Duration(clock.Elapsed)}; the C sources are in " +
            DisplayPath(Path.Combine(output, "src")));
        if (site is not null && manifest!.FullPathOf(manifest.PublicFolder) is { } publicFolder)
            details.Add(CopyPublic(publicFolder, site));
        long pageStart = Stopwatch.GetTimestamp();
        string? pageNote = WritePage(entry, compiled, manifest, site);
        ReportPhase("page", pageStart);
        if (pageNote is not null)
            details.Add(pageNote);
        Succeed($"Built the C library {name}", details);
        return 0;
    }

    /// <summary>
    /// The page of a module with markup (Froglet.Compilation.FletPage): an application (a .fletx file exporting App)
    /// gets its whole page, &lt;name&gt;.html beside it or --page; a page that exists gets the templates the
    /// components clone. Answers what was done, for the report.
    /// </summary>
    /// <summary>
    /// Copies the project's public folder into the site as it is (a web app manifest, icons): a file is written only
    /// when it differs, so a build that changes nothing leaves the site's dates alone. Answers what was done.
    /// </summary>
    private string CopyPublic(string publicFolder, string site)
    {
        if (!Directory.Exists(publicFolder))
            return $"{DisplayPath(publicFolder)} does not exist: no public file copied";
        int copied = 0;
        int total = 0;
        foreach (string file in Directory.EnumerateFiles(publicFolder, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(site, Path.GetRelativePath(publicFolder, file));
            total++;
            if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(file).Length &&
                File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(file)))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            copied++;
        }
        return $"{DisplayPath(site)}  the site, with {FrogFormat.Count(total, "public file", "public files")} " +
            $"({copied} copied)";
    }

    /// <summary>
    /// A --page that a web build wrote (a module script, froglet-page.js, and no application/froglet script) is refused
    /// before anything is compiled: it would get the templates and a native host would still run nothing in it, which
    /// shows only as an empty page. Answers the exit code, or null when the page is fine (or absent, or generated).
    /// </summary>
    private int? RefuseWebPage(string entry)
    {
        if (_args.Value("page") is not { } given || Path.GetFullPath(given) is not { } page || !File.Exists(page))
            return null;
        // A page a build generated is written again whole, as a native page (WritePage): only a merged one is refused.
        string html = File.ReadAllText(page, Encoding.UTF8);
        if (FletPage.IsGenerated(html) || !FletPage.IsWebOnlyPage(html))
            return null;
        // The source page beside the entry that runs it natively, when there is one, is the page to give instead.
        string? source = Directory.EnumerateFiles(Path.GetDirectoryName(entry)!, "*.html")
            .Order(StringComparer.Ordinal)
            .FirstOrDefault(candidate => !FletPage.IsWebOnlyPage(File.ReadAllText(candidate, Encoding.UTF8)) &&
                File.ReadAllText(candidate, Encoding.UTF8).Contains(Path.GetFileName(entry), StringComparison.Ordinal));
        Fail($"--page {DisplayPath(page)} is a web page, not a native one",
            "It loads its logic with <script type=\"module\"> (the web build's froglet-page.js) and has no " +
            "<script type=\"application/froglet\">, the script a native host runs the library for: " +
            "built into it, the library would run nothing.",
            source is not null
                ? $"Native page expected, module script found: use {DisplayPath(source)}, the source page."
                : $"Native page expected, module script found: use the source page (src/index.html), whose script is " +
                  $"<script type=\"application/froglet\" src=\"{Path.GetFileName(entry)}\">.");
        return FailureExitCode;
    }

    private string? WritePage(string entry, FletCompilationResult compiled, FletProjectManifest? manifest, string? site)
    {
        IReadOnlyDictionary<string, string> templates = FletPage.TemplatesOf(compiled.Module!);
        IReadOnlyDictionary<string, string> sheets = FletPage.StyleSheetsOf(compiled);
        // (A native entry, app.native.fletx, may leave App out: its page is still app.fletx's, app.html.)
        string? application = FletPage.ApplicationFile(entry);
        string? page = _args.Value("page") is { } given ? Path.GetFullPath(given)
            : application is null ? null
            : site is not null ? Path.Combine(site, Path.GetFileNameWithoutExtension(application) + ".html")
            : Path.ChangeExtension(application, ".html");
        if (page is not null)
            Directory.CreateDirectory(Path.GetDirectoryName(page)!);
        // The style modules' CSS (a .moss file's), beside the page, or beside the entry when there is no page.
        string sheetFolder = Path.GetDirectoryName(page ?? entry)!;
        foreach ((string sheet, string css) in sheets)
        {
            string sheetPath = Path.Combine(sheetFolder, sheet);
            if (!File.Exists(sheetPath) || File.ReadAllText(sheetPath, Encoding.UTF8) != css)
                File.WriteAllText(sheetPath, css, new UTF8Encoding(false));
        }
        if (page is null)
        {
            return templates.Count == 0
                ? sheets.Count == 0 ? null : $"{FrogFormat.Count(sheets.Count, "style sheet", "style sheets")} written beside the entry"
                : $"{FrogFormat.Count(templates.Count, "template", "templates")} not written: name the page that holds them with --page page.html";
        }
        string? existing = File.Exists(page) ? File.ReadAllText(page, Encoding.UTF8) : null;
        string html = existing is not null && !FletPage.IsGenerated(existing)
            ? FletPage.WithTemplates(existing, templates)
            : FletPage.Generate(
                FletPage.TitleOf(manifest, Path.GetFileNameWithoutExtension(application ?? entry)),
                Path.GetFileName(application ?? entry),
                Froglet.Js.Web.FletWebSite.StyleSheetsBeside(page), templates, FletPage.ManifestBeside(page),
                FletPageTheme.Of(manifest), FletPageWindow.Of(manifest));
        if (html != existing)
            File.WriteAllText(page, html, new UTF8Encoding(false));
        return $"{DisplayPath(page)}  the page, with {FrogFormat.Count(templates.Count, "template", "templates")}";
    }

    /// <summary>
    /// <c>frog build --target &lt;platform&gt; --print-native-files</c> (FROGLET_SPEC.md §15.4.9): the systems' own files
    /// for the platform — Info.plist and entitlements, AndroidManifest.xml, a Windows manifest, a .desktop file and a
    /// Flatpak manifest — made from project.pad and platforms/&lt;platform&gt;/, written under
    /// .frog/build/&lt;platform&gt;/ and printed, without building anything.
    /// </summary>
    private int PrintNativeFiles(string? platform)
    {
        platform ??= FletPlatforms.DefaultFor(FletBuildTarget.Native);
        FrogProject project = CurrentProject("generate", "Run it inside a project: frog new hello, then frog build --target ios --print-native-files");
        string manifestPath = FletProjectManifest.PathIn(project.Directory);
        FletProjectManifestResult manifest = FletProjectManifest.Parse(File.ReadAllText(manifestPath, Encoding.UTF8), manifestPath);
        if (!manifest.IsSuccess)
        {
            int manifestErrors = PrintDiagnostics(manifest.Diagnostics);
            Fail($"{FletProjectManifest.DefaultFileName} has {FrogFormat.Count(manifestErrors, "error", "errors")}", null,
                ExplainHint(manifest.Diagnostics) ?? "frog check lists every problem.");
            return FailureExitCode;
        }
        Froglet.ProjectSystem.SystemFiles.FletSystemFilesResult files =
            Froglet.ProjectSystem.SystemFiles.FletSystemFiles.Generate(manifest.Manifest!, platform, project.Directory);
        int errors = PrintDiagnostics(files.Diagnostics);
        if (!files.IsSuccess)
        {
            Fail($"The {platform} files cannot be made: {FrogFormat.Count(errors, "error", "errors")}", null,
                ExplainHint(files.Diagnostics) ?? "frog explain <code> says why.");
            return FailureExitCode;
        }
        string output = Path.Combine(project.Directory, ".frog", "build", platform);
        Directory.CreateDirectory(output);
        foreach (Froglet.ProjectSystem.SystemFiles.FletSystemFile file in files.Files)
        {
            string path = Path.GetFullPath(Path.Combine(output, file.Path));
            if (!path.StartsWith(Path.GetFullPath(output) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (file.SourcePath is { } source)
            {
                File.Copy(source, path, overwrite: true);
                continue;
            }
            File.WriteAllText(path, file.Content, new UTF8Encoding(false));
            _out.Line($"── {DisplayPath(path)}");
            _out.Line(file.Content.TrimEnd('\n'));
        }
        Succeed($"Made the {platform} files", [DisplayPath(output)]);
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
            if (!entry.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) && !Froglet.Lexing.Lexer.IsMarkupFile(entry) &&
                !(_args.Flag("bytecode") && FletProjectManifest.Discover(entry).Manifest?.Modularity.Maps(entry) == true))
                throw new CliUsageException($"'{file}' is not a Froglet file (.flet, .fletx).");
            string? root = FrogProject.FindRoot(Path.GetDirectoryName(entry)!);
            return (entry, root is null ? null : LoadProjectExact(root));
        }

        string projectRoot = FrogProject.FindRoot(Environment.CurrentDirectory) ?? throw new FrogPackageException(
            "Nothing to build here: no file given and no Froglet project in this folder.",
            "Build a file directly (frog build --lib scoring.flet), or create a library: frog new mylib --lib");
        FrogProject project = LoadProjectExact(projectRoot);
        string library = Path.Combine(project.Directory, (project.Package.Name ?? "") + ".flet");
        if (project.Package.Name is null || !File.Exists(library))
        {
            throw new FrogPackageException(
                $"This project has no library module: '{DisplayPath(library)}' does not exist.",
                "A library's exports live in <name>.flet, named after the project; or give the file: frog build --lib file.flet");
        }
        return (library, project);
    }

    private sealed record LibraryBuild(IReadOnlyList<string> Files, string? Error, NativeBuildReport? Parts = null);

    /// <summary>
    /// Writes the sources to <c>output/src</c>, compiles the one translation unit, and makes the static archive and
    /// the shared library from it. Built in a staging folder and moved into place, so a failed build leaves the
    /// previous library intact. Every step is deterministic: no timestamp, no absolute path in the outputs.
    /// </summary>
    private static async Task<LibraryBuild> BuildLibrary(string compiler, FletCLibraryResult library, string output,
        bool wantStatic, bool wantShared, IReadOnlyList<string> linker,
        IReadOnlyList<Froglet.Compilation.Foreign.FletForeignFile>? foreign = null, string? platform = null, bool mimalloc = false,
        bool dev = false)
    {
        foreign ??= [];
        // The library's format: android is ELF whatever machine builds it (the NDK's clang runs on macOS and Windows
        // too); any other target is built by the host's compiler, in the host's format.
        bool android = platform == "android";
        bool windows = !android && OperatingSystem.IsWindows();
        bool apple = !android && OperatingSystem.IsMacOS();
        // clang on Windows finds the C library's headers (math.h) and import libraries through Visual C++'s variables,
        // as frog run --native does: set once in this process when the shell has none.
        if (windows)
            Froglet.Tiering.FletMsvcEnvironment.Ensure();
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
            // The Kotlin or Swift glue Froglet generated (FROGLET_SPEC.md §15.4.15): its C files are part of the library's
            // one translation unit; the Kotlin check and the Swift shims go to the application's own project.
            string source = library.Source + string.Concat(foreign
                .Where(file => file.Name.EndsWith(".c", StringComparison.Ordinal))
                .Select(file => $"\n#include \"{file.Name}\"\n"));
            await File.WriteAllTextAsync(Path.Combine(sources, library.SourceFileName), source);
            foreach ((string file, string text) in FletCLibraryResult.SupportFiles)
                await File.WriteAllTextAsync(Path.Combine(sources, file), text);
            foreach (Froglet.Compilation.Foreign.FletForeignFile file in foreign)
            {
                await File.WriteAllTextAsync(Path.Combine(sources, file.Name), file.Content);
                Directory.CreateDirectory(Path.Combine(staging, "bindings"));
                await File.WriteAllTextAsync(Path.Combine(staging, "bindings", file.Name), file.Content);
            }

            // The machine the compiler builds for by itself: LLVM for Windows' clang answers MSVC's, whose headers and
            // libraries Ensure above set; clang for MinGW, or gcc, answer MinGW's.
            string? compilerTarget = windows ? await FrogNativeTools.TargetAsync(compiler) : null;
            string[] flags = [.. LibraryCompilerFlags(sources, windows, dev, compiler, compilerTarget), .. allocatorFlags];
            NativeBuildReport? partsReport = null;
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
                string archive = windows ? library.Name + "_static.lib" : "lib" + library.Name + ".a";
                (code, error) = await Archive(compiler, Path.Combine(staging, archive), objects, sources);
                foreach (string file in objects)
                    File.Delete(file);
                if (code != 0)
                    return new LibraryBuild([], error);
                produced.Add(archive);
            }
            if (wantShared)
            {
                string shared = windows ? library.Name + ".dll"
                    : apple ? "lib" + library.Name + ".dylib" : "lib" + library.Name + ".so";
                List<string> arguments = ["-shared"];
                if (apple)
                    arguments.AddRange(["-Wl,-install_name,@rpath/" + shared, "-Wl,-x"]);
                else if (!windows)
                    arguments.AddRange(["-Wl,-soname," + shared, "-s"]);
                // Android 15 devices may use 16 KB pages, and Google Play refuses a library whose segments are aligned
                // to 4 KB for an application targeting it: NDK r28 and later align to 16 KB, older ones (the default of
                // Android Gradle Plugin 8) are told to.
                if (android)
                    arguments.Add("-Wl,-z,max-page-size=16384");
                // A MinGW toolchain's runtime is linked in, so the DLL needs only the system's (FrogNativeTools.LinkArguments).
                arguments.AddRange(FrogNativeTools.LinkArguments(compilerTarget ?? await FrogNativeTools.TargetAsync(compiler), linker));
                // Visual C++'s linker stamps the DLL with the time it ran; /Brepro (link.exe and lld-link) puts a hash of
                // the contents there instead, so two builds of the same module are the same bytes.
                if (compilerTarget is not null && compilerTarget.Contains("-windows-msvc", StringComparison.OrdinalIgnoreCase))
                    arguments.Add("-Wl,/Brepro");
                // In parts compiled side by side and cached, as frog run --native builds a program, when the unit can be
                // cut: one compiler process on Tadpole's unit took 14 minutes at -O2.
                if (foreign.Any(file => file.Name.EndsWith(".c", StringComparison.Ordinal)) || NativeProgramBuild.Jobs() < 2 ||
                    SplittableLibrarySource(library.Source ?? "") is not { } splittable)
                {
                    arguments = [.. flags, library.SourceFileName, .. allocatorSource is null ? [] : new[] { allocatorSource },
                        "-o", Path.Combine(staging, shared), .. arguments];
                    if (!windows)
                        arguments.Add("-lm");
                    (int code, string error) = await Execute(compiler, arguments, sources, null);
                    if (code != 0)
                        return new LibraryBuild([], error);
                }
                else
                {
                    string partsFolder = Path.Combine(staging, "parts");
                    Dictionary<string, string> beside = FletCLibraryResult.SupportFiles
                        .Where(file => file.Key != "froglet-rt.c")
                        .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
                    beside[library.HeaderFileName] = library.Header ?? "";
                    // The prefix map names the sources folder, whose path differs at every build: the parts' keys would
                    // never match. Nothing the parts compile names its own path (no __FILE__, no debug information).
                    string[] partFlags = [.. flags.Where(flag => !flag.StartsWith("-ffile-prefix-map=", StringComparison.Ordinal))];
                    partsReport = await NativeProgramBuild.BuildAsync(compiler, partFlags, arguments, partsFolder, shared,
                        splittable, NativeProgramBuild.Jobs(), allocatorSource is null ? null : [allocatorSource], beside);
                    if (partsReport.ExitCode != 0)
                        return new LibraryBuild([], partsReport.Error);
                    File.Move(Path.Combine(partsFolder, shared), Path.Combine(staging, shared));
                }
                produced.Add(shared);
            }

            // Into place: the files this build makes replace their previous versions; nothing else in the folder moves.
            Directory.CreateDirectory(output);
            string target = Path.Combine(output, "src");
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.Move(sources, target);
            string bindings = Path.Combine(output, "bindings");
            if (Directory.Exists(bindings))
                Directory.Delete(bindings, recursive: true);
            List<string> files = [];
            if (Directory.Exists(Path.Combine(staging, "bindings")))
            {
                Directory.Move(Path.Combine(staging, "bindings"), bindings);
                files.AddRange(Directory.EnumerateFiles(bindings).Order(StringComparer.Ordinal));
            }
            foreach (string file in produced)
            {
                string destination = Path.Combine(output, file);
                File.Move(Path.Combine(staging, file), destination, overwrite: true);
                files.Add(destination);
            }
            return new LibraryBuild(files, null, partsReport);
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
    /// <param name="target">On Windows, what the compiler builds for by itself (<c>-dumpmachine</c>), when known.</param>
    internal static string[] LibraryCompilerFlags(string sources, bool windows, bool dev = false, string? compiler = null,
        string? target = null)
    {
        List<string> flags = ["-std=c11", dev ? "-O1" : "-O2", "-fvisibility=hidden", "-ffile-prefix-map=" + sources + "=."];
        // clang.exe from an LLVM for Windows builds for MSVC: it keeps that target, with the headers and libraries of
        // Visual C++ and the Windows SDK that FletMsvcEnvironment.Ensure set, as frog run --native builds a program.
        // Forced to MinGW's, it looked for MinGW's headers, which LLVM for Windows does not ship (math.h not found).
        // A DLL needs no -fPIC, which the MSVC target refuses. A compiler of a GNU toolchain (gcc, clang for MinGW)
        // and one whose target is unknown keep MinGW's target and -fPIC, as before.
        bool windowsClang = windows && compiler is not null &&
            Path.GetFileName(compiler).StartsWith("clang", StringComparison.OrdinalIgnoreCase);
        bool msvc = windows && target is not null && target.Contains("-windows-msvc", StringComparison.OrdinalIgnoreCase);
        if (windowsClang && !msvc)
            flags.Add("--target=x86_64-w64-windows-gnu");
        if (!windows || (windowsClang && !msvc))
            flags.Add("-fPIC");
        // For MSVC clang stamps each object with the time it ran, for Visual C++'s incremental linker: without, an
        // archive built twice is the same bytes.
        if (windowsClang && msvc)
            flags.Add("-mno-incremental-linker-compatible");
        return [.. flags];
    }

    /// <summary>
    /// The library's unit made ready to cut into parts: the runtime (froglet-rt.c) leaves it for a unit of its own,
    /// compiled once and cached, and is no longer private (static) to the unit, which the parts could not share. Its
    /// symbols stay inside the shared library all the same: -fvisibility=hidden, and a DLL exports only what is marked.
    /// Null when the unit is not laid out as FletCLibrary writes it.
    /// </summary>
    internal static string? SplittableLibrarySource(string source)
    {
        const string privateRuntime = "#define FROGLET_RT_PRIVATE 1\n";
        const string runtimeUnit = "#include \"froglet-rt.c\"";
        string text = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!text.Contains(privateRuntime, StringComparison.Ordinal) || !text.Contains(runtimeUnit, StringComparison.Ordinal))
            return null;
        return text.Replace(privateRuntime, "", StringComparison.Ordinal).Replace(runtimeUnit, "", StringComparison.Ordinal);
    }

    /// <summary>
    /// Copies into <paramref name="output"/> the native libraries of the project (those frog built or installed under
    /// its .frog/native folder) that the shared library loads: a host loading it by its path finds them beside it
    /// (Windows looks in the DLL's own folder for what it imports, never in the project). Answers the copies.
    /// </summary>
    private static List<string> CopyProjectNativeLibraries(FletHost host, IReadOnlyList<string> libraries,
        string projectDirectory, string output, string? sourceDirectory, IReadOnlyCollection<string> built)
    {
        List<string> copied = [];
        if (host.NativeLibraries is not { } natives)
            return copied;
        string root = Path.GetFullPath(FrogNativeInstaller.NativeRoot(projectDirectory)) + Path.DirectorySeparatorChar;
        foreach (string name in libraries.Distinct(StringComparer.Ordinal))
        {
            IReadOnlyList<string> candidates = natives.GetCandidates(name, sourceDirectory);
            if (candidates.Count != 1)
                continue;
            string file = Path.GetFullPath(candidates[0]);
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                continue;
            string target = Path.Combine(output, Path.GetFileName(file));
            // (Never over a file the build wrote: a native library named as the library itself stays where it is.)
            if (built.Any(path => string.Equals(Path.GetFullPath(path), target, StringComparison.OrdinalIgnoreCase)))
                continue;
            try
            {
                File.Copy(file, target, overwrite: true);
                copied.Add(target);
            }
            catch (IOException)
            {
                // A copy a running host has loaded cannot be replaced on Windows: the one there stays.
            }
        }
        return copied;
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
