using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Native;

/// <summary>What a build may use: the tools named on the command line, and time.</summary>
public sealed class FrogNativeBuildOptions
{
    /// <summary>The C compiler (<c>--cc</c>); null looks at <c>FROGLET_CC</c>, <c>CC</c>, then clang, gcc and cc.</summary>
    public string? CCompiler { get; init; }

    /// <summary>The C++ compiler (<c>--cxx</c>); null looks at <c>FROGLET_CXX</c>, <c>CXX</c>, then clang++, g++ and c++.</summary>
    public string? CxxCompiler { get; init; }

    /// <summary>cargo (<c>--cargo</c>); null takes the one on PATH or in <c>~/.cargo/bin</c>.</summary>
    public string? Cargo { get; init; }

    /// <summary>How long one build (all its compiler runs, or the cargo run) may take.</summary>
    public TimeSpan BuildTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Builds native libraries from sources, for the running platform only, without CMake, vcpkg or Conan.
/// <para>
/// <b>C and C++</b> (<c>native fnv source csrc fnv1a.c</c>, <c>native stats source shim stats.cpp</c>): each file is
/// compiled to an object with flags frog chooses so every machine builds the same library — <c>-O2 -Wall -fPIC</c>,
/// <c>-std=c11</c> for C and <c>-std=c++20</c> for C++ (with libc++ when the compiler is clang), the source folder and
/// frog's <see cref="BoundaryHeader"/> on the include path, <c>-ffile-prefix-map</c> so no absolute path leaks into the
/// binary, <c>SOURCE_DATE_EPOCH</c> fixed for <c>__DATE__</c>, and the package's <c>-D</c> definitions — then linked
/// into one shared library by the C driver, or the C++ driver when there is C++. The C compiler is the one
/// <c>frog run --native</c> uses (<see cref="FrogNativeTools.FindCCompiler"/>). Warnings are shown; an error stops the
/// install with the compiler's output.
/// </para>
/// <para>
/// <b>Rust</b> (<c>native rfnv cargo crate</c>): <c>cargo rustc --release --lib --crate-type cdylib</c> on the wrapper
/// crate's <c>Cargo.toml</c>, <c>--offline</c> unless the installer allowed the network for this crate
/// (<see cref="FrogNativeBuildRequest.AllowNetwork"/>), <c>--locked</c> when it downloads or when the install is frozen.
/// cargo runs <c>build.rs</c>, so the installer only gets here for a package the user added by name.
/// </para>
/// </summary>
public sealed class FrogNativeBuilder(FrogNativeBuildOptions options) : IFrogNativeBuilder
{
    /// <summary>A fixed build date (2000-01-01), so <c>__DATE__</c> and <c>__TIME__</c> do not change the bytes.</summary>
    public const string SourceDateEpoch = "946684800";

    /// <summary>The name of <see cref="BoundaryHeader"/> on the include path of every C and C++ build.</summary>
    public const string BoundaryHeaderName = "froglet_boundary.hpp";

    /// <summary>
    /// The header frog puts on the include path of C++ builds: a C++ exception must never cross an <c>extern "C"</c>
    /// boundary into Froglet — the VM, the IL tier and native C are not C++ and cannot be unwound through. A boundary
    /// function is <c>FROGLET_EXPORT … noexcept</c> and runs its body in <c>froglet::guard</c>, which catches every
    /// exception, records a code for the thread and returns a fallback value; <c>FROGLET_ERRORS(prefix)</c> defines
    /// <c>prefix_take_error()</c>, which the package's Froglet wrapper calls to turn that code into a Froglet error.
    /// Because the function is <c>noexcept</c>, a body that forgot its guard ends the process with
    /// <c>std::terminate</c> rather than unwinding through foreign frames.
    /// </summary>
    public const string BoundaryHeader = """
        /* froglet_boundary.hpp — written by frog on the include path of every C++ build of a native library.
           A C++ exception must never cross an extern "C" boundary into Froglet: the VM, the IL tier and native C
           are not C++ and cannot be unwound through. Every exported function is FROGLET_EXPORT ... noexcept and runs
           its body in froglet::guard, which catches everything, records a code and returns a fallback value. */
        #ifndef FROGLET_BOUNDARY_HPP
        #define FROGLET_BOUNDARY_HPP

        #include <cstdint>
        #include <exception>
        #include <new>
        #include <stdexcept>
        #include <type_traits>

        #if defined(_WIN32)
        #  define FROGLET_EXPORT extern "C" __declspec(dllexport)
        #else
        #  define FROGLET_EXPORT extern "C" __attribute__((visibility("default")))
        #endif

        namespace froglet {

        /* The codes a guard records; a library records its own, from 100 on, with froglet::fail. */
        enum : std::int64_t {
            no_error = 0,
            std_exception = 1,     /* any other std::exception */
            invalid_argument = 2,  /* std::invalid_argument, std::domain_error */
            out_of_range = 3,      /* std::out_of_range, std::length_error */
            out_of_memory = 4,     /* std::bad_alloc */
            unknown_exception = 5  /* anything else thrown */
        };

        inline std::int64_t& last_error() noexcept {
            static thread_local std::int64_t code = no_error;
            return code;
        }

        inline void fail(std::int64_t code) noexcept { last_error() = code; }

        /* Called inside a catch block: the code of the exception being handled. */
        inline std::int64_t classify() noexcept {
            try {
                throw;
            } catch (const std::bad_alloc&) {
                return out_of_memory;
            } catch (const std::invalid_argument&) {
                return invalid_argument;
            } catch (const std::domain_error&) {
                return invalid_argument;
            } catch (const std::out_of_range&) {
                return out_of_range;
            } catch (const std::length_error&) {
                return out_of_range;
            } catch (const std::exception&) {
                return std_exception;
            } catch (...) {
                return unknown_exception;
            }
        }

        /* Runs body and returns its result; if it throws, records the error and returns fallback instead. */
        template <class Body, class Result = std::invoke_result_t<Body&>>
        Result guard(Body&& body, Result fallback) noexcept {
            try {
                return body();
            } catch (...) {
                last_error() = classify();
                return fallback;
            }
        }

        /* The same for a body that returns nothing. */
        template <class Body>
        void guard(Body&& body) noexcept {
            try {
                body();
            } catch (...) {
                last_error() = classify();
            }
        }

        } /* namespace froglet */

        /* FROGLET_ERRORS(prefix) defines int64_t prefix_take_error(void): the code of the last exception a guard
           caught on this thread (0 for none), cleared as it is read. Once per library. */
        #define FROGLET_ERRORS(prefix)                                              \
            FROGLET_EXPORT std::int64_t prefix##_take_error(void) noexcept {        \
                std::int64_t code = ::froglet::last_error();                        \
                ::froglet::last_error() = ::froglet::no_error;                      \
                return code;                                                        \
            }

        #endif

        """;

    private static readonly string[] CppExtensions = [".cpp", ".cc", ".cxx"];

    private readonly Dictionary<string, string> _versions = new(StringComparer.Ordinal);
    private FrogTool? _c;
    private FrogTool? _cxx;
    private FrogTool? _cargo;

    public FrogNativeBuilder() : this(new FrogNativeBuildOptions())
    {
    }

    /// <summary>Whether a source file is C++ rather than C.</summary>
    public static bool IsCpp(string file) =>
        CppExtensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public Task<FrogNativeBuildPlan> PlanAsync(FrogNativeBuildRequest request, string staging, CancellationToken cancellationToken) =>
        request.Source.Kind == FletNativeSourceKind.Cargo
            ? PlanCargoAsync(request, cancellationToken)
            : PlanCompiledAsync(request, staging, cancellationToken);

    /// <inheritdoc />
    public async Task<FrogNativeBuildResult> BuildAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan, string staging,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(staging);
        // A compiler that targets MSVC finds no header outside a Developer Command Prompt: frog sets the variables
        // vcvars64.bat gives, as it does before compiling a program (nothing elsewhere or when they are set).
        if (request.Source.Kind != FletNativeSourceKind.Cargo)
            Froglet.Tiering.FletMsvcEnvironment.Ensure();
        return request.Source.Kind == FletNativeSourceKind.Cargo
            ? await BuildCargoAsync(request, plan, staging, cancellationToken).ConfigureAwait(false)
            : await BuildCompiledAsync(request, plan, staging, cancellationToken).ConfigureAwait(false);
    }

    // ───────────────────────────── C and C++ ─────────────────────────────

    private async Task<FrogNativeBuildPlan> PlanCompiledAsync(FrogNativeBuildRequest request, string staging,
        CancellationToken cancellationToken)
    {
        string folder = SourceFolder(request);
        IReadOnlyList<string> files = SourceFiles(request, folder);
        bool cpp = files.Any(IsCpp);

        FrogTool c = _c ??= FrogNativeTools.FindCCompiler(options.CCompiler) ?? throw new FrogPackageException(
            $"{request.Owner} builds its native library '{request.Source.Name}' from sources, and no C compiler was " +
            $"found: frog looked for --cc, {FrogNativeTools.CompilerVariable}, CC, then clang, gcc and cc on PATH.",
            FrogNativeTools.MissingCompilerHint());
        FrogTool? cxx = null;
        if (cpp)
        {
            cxx = _cxx ??= FrogNativeTools.FindCxxCompiler(options.CxxCompiler, c) ?? throw new FrogPackageException(
                $"{request.Owner} builds its native library '{request.Source.Name}' from C++ sources, and no C++ compiler " +
                $"was found: frog looked for --cxx, {FrogNativeTools.CxxCompilerVariable}, CXX, the C++ driver next to " +
                $"{c.Name}, then clang++, g++ and c++ on PATH.",
                "Install clang (it brings clang++), or name a C++ compiler with --cxx <path>.");
        }
        string cVersion = await VersionAsync(c, cancellationToken).ConfigureAwait(false);
        string? cxxVersion = cxx is null ? null : await VersionAsync(cxx, cancellationToken).ConfigureAwait(false);
        bool libcxx = cxx is not null && cxxVersion is not null && FrogNativeTools.IsClang(cxxVersion) && !OperatingSystem.IsWindows();

        string include = Path.Combine(request.BuildDirectory, "include");
        // clang for MSVC refuses -fPIC, and a DLL needs none (as frog build --lib).
        List<string> common = ["-O2", "-Wall", .. OperatingSystem.IsWindows() ? [] : (string[])["-fPIC"], "-ffile-prefix-map=" + folder + "=."];
        common.AddRange(request.Source.Defines.Select(define => "-D" + define));
        common.AddRange(["-I", folder, "-I", include]);

        List<FrogNativeBuildStep> steps = [];
        List<string> objects = [];
        for (int index = 0; index < files.Count; index++)
        {
            string file = files[index];
            string objectFile = Path.Combine(staging, "obj", $"{index:D3}-{Path.GetFileNameWithoutExtension(file)}.o");
            objects.Add(objectFile);
            List<string> arguments = IsCpp(file)
                ? ["-std=c++20", .. libcxx ? ["-stdlib=libc++"] : Array.Empty<string>(), .. common]
                : ["-std=c11", .. common];
            arguments.AddRange(["-c", file, "-o", objectFile]);
            steps.Add(new FrogNativeBuildStep(IsCpp(file) ? cxx! : c, arguments));
        }

        string output = Path.Combine(staging, Path.GetFileName(request.OutputPath));
        List<string> link = OperatingSystem.IsMacOS()
            ? ["-dynamiclib", "-install_name", request.OutputPath]
            : ["-shared"];
        link.AddRange(objects);
        link.AddRange(["-o", output]);
        if (libcxx)
            link.Add("-stdlib=libc++");
        if (OperatingSystem.IsLinux())
            link.Add("-lm");
        // A MinGW toolchain's runtime (libgcc, winpthread, libstdc++) is linked in, so the library loads without MinGW
        // on PATH (FrogNativeTools.LinkArguments).
        link.AddRange(FrogNativeTools.LinkArguments(
            await FrogNativeTools.TargetAsync((cpp ? cxx! : c).Path, cancellationToken).ConfigureAwait(false), []));
        steps.Add(new FrogNativeBuildStep(cpp ? cxx! : c, link));

        string stamp = Stamp(request, steps, staging,
            [(c.Path, cVersion), .. cxx is null ? [] : new[] { (cxx.Path, cxxVersion!) }],
            files.Concat(Headers(folder)), BoundaryHeader);
        return new FrogNativeBuildPlan(steps, stamp, files);
    }

    private async Task<FrogNativeBuildResult> BuildCompiledAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan,
        string staging, CancellationToken cancellationToken)
    {
        string folder = SourceFolder(request);
        string include = Path.Combine(request.BuildDirectory, "include");
        Directory.CreateDirectory(include);
        await File.WriteAllTextAsync(Path.Combine(include, BoundaryHeaderName), BoundaryHeader, cancellationToken)
            .ConfigureAwait(false);
        Directory.CreateDirectory(Path.Combine(staging, "obj"));

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(options.BuildTimeout);
        List<string> warnings = [];
        foreach (FrogNativeBuildStep step in plan.Steps)
        {
            FrogProcessResult result = await FrogProcess.RunAsync(step.Tool.Path, step.Arguments, folder, options.BuildTimeout,
                new Dictionary<string, string> { ["SOURCE_DATE_EPOCH"] = SourceDateEpoch }, limit.Token).ConfigureAwait(false);
            string printed = (result.Error + result.Output).Trim();
            if (result.ExitCode != 0)
            {
                throw new FrogPackageException(
                    $"{step.Tool.Name} could not build the native library '{request.Source.Name}' of {request.Owner}:\n" +
                    Indent(Truncate(printed, 6000)),
                    $"The sources of {request.Owner} do not build with {step.Tool.Path}. Try another compiler with --cc or " +
                    "--cxx, or report it to the package's author.");
            }
            warnings.AddRange(Warnings(printed));
        }

        string staged = Path.Combine(staging, Path.GetFileName(request.OutputPath));
        if (!File.Exists(staged))
            throw new FrogPackageException($"{plan.Tool.Name} reported success but wrote no '{Path.GetFileName(staged)}'.");
        // clang for MSVC names a DLL's import library after its stem (fletvm_tier.lib). The build cache keeps the one
        // named as cargo names it (fletvm_tier.dll.lib, FrogNativeInstaller): without it, a library taken from the cache
        // reaches the linker as the DLL itself, which lld-link refuses.
        string importLibrary = Path.ChangeExtension(staged, ".lib");
        if (OperatingSystem.IsWindows() && File.Exists(importLibrary) && !File.Exists(staged + ".lib"))
            File.Copy(importLibrary, staged + ".lib");
        DeleteQuietly(Path.Combine(staging, "obj"));
        int cppFiles = plan.Inputs.Count(IsCpp);
        string what = cppFiles == 0 ? FrogFormat.Count(plan.Inputs.Count, "C file", "C files")
            : cppFiles == plan.Inputs.Count ? FrogFormat.Count(cppFiles, "C++ file", "C++ files")
            : $"{FrogFormat.Count(plan.Inputs.Count - cppFiles, "C file", "C files")} and {FrogFormat.Count(cppFiles, "C++ file", "C++ files")}";
        return new FrogNativeBuildResult(staged, $"built from {what} with {plan.Tool.Name}", warnings.Distinct().ToArray());
    }

    // ───────────────────────────── Rust ─────────────────────────────

    private async Task<FrogNativeBuildPlan> PlanCargoAsync(FrogNativeBuildRequest request, CancellationToken cancellationToken)
    {
        FrogTool cargo = _cargo ??= FrogNativeTools.FindCargo(options.Cargo) ?? throw new FrogPackageException(
            $"{request.Owner} builds its native library '{request.Source.Name}' from a Rust crate, and cargo was not " +
            "found (frog looked on PATH and in ~/.cargo/bin).",
            "Install Rust from https://rustup.rs, or name cargo with --cargo <path>.");
        string version = await VersionAsync(cargo, cancellationToken).ConfigureAwait(false);

        string folder = SourceFolder(request);
        string manifest = Path.Combine(folder, "Cargo.toml");
        if (!File.Exists(manifest))
        {
            throw new FrogPackageException(
                $"{request.Owner} declares the Rust crate '{request.Source.Folder}' for '{request.Source.Name}', but it has " +
                "no Cargo.toml.");
        }

        List<string> arguments =
        [
            "rustc", "--release", "--lib", "--crate-type", "cdylib",
            "--manifest-path", manifest,
            "--target-dir", Path.Combine(request.BuildDirectory, "target"),
            "--message-format", "json-render-diagnostics"
        ];
        bool shipsLock = File.Exists(Path.Combine(folder, "Cargo.lock"));
        if (!request.AllowNetwork)
            arguments.Add("--offline");
        // A download is held to the versions and checksums the crate's Cargo.lock pins; so is a frozen install.
        if (shipsLock && (request.AllowNetwork || request.Frozen))
            arguments.Add("--locked");
        if (OperatingSystem.IsMacOS())
            arguments.AddRange(["--", "-C", "link-arg=-Wl,-install_name," + request.OutputPath]);

        IEnumerable<string> crateFiles = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Replace('\\', '/').StartsWith("target/", StringComparison.Ordinal));
        List<FrogNativeBuildStep> steps = [new(cargo, arguments)];
        string stamp = Stamp(request, steps, null, [(cargo.Path, version)], crateFiles, null);
        return new FrogNativeBuildPlan(steps, stamp, [manifest]);
    }

    private async Task<FrogNativeBuildResult> BuildCargoAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan,
        string staging, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(request.BuildDirectory);
        Dictionary<string, string> environment = new()
        {
            ["CARGO_TERM_COLOR"] = "never",
            ["SOURCE_DATE_EPOCH"] = SourceDateEpoch
        };
        if (!request.AllowNetwork)
            environment["CARGO_NET_OFFLINE"] = "true";
        FrogNativeBuildStep step = plan.Steps[0];
        FrogProcessResult result = await FrogProcess.RunAsync(step.Tool.Path, step.Arguments, SourceFolder(request),
            options.BuildTimeout, environment, cancellationToken).ConfigureAwait(false);

        string printed = result.Error.Trim();
        if (result.ExitCode != 0)
        {
            if (!request.AllowNetwork && printed.Contains("offline", StringComparison.OrdinalIgnoreCase))
            {
                throw new FrogPackageException(
                    $"The Rust crate of {request.Owner} ('{request.Source.Name}') needs crates that are not on this machine, " +
                    "and frog builds offline unless you allow cargo to download them (and run their build scripts).\n" +
                    Indent(Truncate(printed, 3000)),
                    "If you accept that, run the same command with --allow-network-build; the crate must ship its Cargo.lock.");
            }
            throw new FrogPackageException(
                $"cargo could not build the native library '{request.Source.Name}' of {request.Owner}:\n" +
                Indent(Truncate(printed, 6000)),
                "Build the crate yourself (cargo build in its folder) to see the whole error, or report it to the " +
                "package's author.");
        }

        string built = FindCdylib(result.Output, Path.GetFullPath(plan.Inputs[0])) ?? throw new FrogPackageException(
            $"cargo built the crate of {request.Owner} but produced no C library ('{request.Source.Name}').",
            "The wrapper crate's lib target must build as a cdylib exporting #[no_mangle] extern \"C\" functions.");
        string staged = Path.Combine(staging, Path.GetFileName(request.OutputPath));
        File.Copy(built, staged, overwrite: true);
        // With MSVC a program links a DLL through its import library, which cargo writes beside it (frogsys.dll.lib):
        // it goes with the DLL (FletNativeLibraries.GetLinkerArguments links it).
        if (OperatingSystem.IsWindows() && File.Exists(built + ".lib"))
            File.Copy(built + ".lib", staged + ".lib", overwrite: true);
        return new FrogNativeBuildResult(staged,
            $"built with {plan.Tool.Name} (Rust{(request.AllowNetwork ? ", crates downloaded as its Cargo.lock pins" : ", offline")})",
            Warnings(printed));
    }

    /// <summary>The shared library cargo reports for the crate at <paramref name="manifest"/>, from its JSON messages.</summary>
    private static string? FindCdylib(string messages, string manifest)
    {
        string extension = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        string? found = null;
        foreach (string line in messages.Split('\n'))
        {
            if (!line.StartsWith('{'))
                continue;
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                if (root.TryGetProperty("reason", out JsonElement reason) && reason.GetString() == "compiler-artifact" &&
                    root.TryGetProperty("manifest_path", out JsonElement path) &&
                    string.Equals(Path.GetFullPath(path.GetString() ?? ""), manifest, StringComparison.Ordinal) &&
                    root.TryGetProperty("filenames", out JsonElement filenames))
                {
                    foreach (JsonElement filename in filenames.EnumerateArray())
                    {
                        if (filename.GetString() is { } file && file.EndsWith(extension, StringComparison.Ordinal))
                            found = file;
                    }
                }
            }
            catch (JsonException)
            {
                // Not one of cargo's messages.
            }
        }
        return found;
    }

    // ───────────────────────────── shared ─────────────────────────────

    private async Task<string> VersionAsync(FrogTool tool, CancellationToken cancellationToken)
    {
        if (!_versions.TryGetValue(tool.Path, out string? version))
            _versions[tool.Path] = version = await FrogNativeTools.VersionAsync(tool, cancellationToken).ConfigureAwait(false);
        return version;
    }

    private static string SourceFolder(FrogNativeBuildRequest request)
    {
        string folder = Path.GetFullPath(Path.Combine(request.PackageRoot, request.Source.Folder));
        string root = Path.GetFullPath(request.PackageRoot);
        if (!folder.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            !Directory.Exists(folder))
        {
            throw new FrogPackageException(
                $"{request.Owner} declares the source folder '{request.Source.Folder}' for '{request.Source.Name}', " +
                "but the package has no such folder.");
        }
        return folder;
    }

    private static IReadOnlyList<string> SourceFiles(FrogNativeBuildRequest request, string folder)
    {
        if (request.Source.Files.Count > 0)
        {
            List<string> files = [];
            foreach (string file in request.Source.Files)
            {
                string path = Path.GetFullPath(Path.Combine(folder, file));
                if (!File.Exists(path))
                {
                    throw new FrogPackageException(
                        $"{request.Owner} lists '{request.Source.Folder}/{file}' for '{request.Source.Name}', but the file is missing.");
                }
                files.Add(path);
            }
            return files;
        }

        string[] found = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(file => FletNativeFiles.IsSourceFile(Path.GetFileName(file)))
            .Order(StringComparer.Ordinal).ToArray();
        if (found.Length == 0)
        {
            throw new FrogPackageException(
                $"{request.Owner} has no C or C++ file in '{request.Source.Folder}' for '{request.Source.Name}'.");
        }
        return found;
    }

    private static IEnumerable<string> Headers(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".h", StringComparison.Ordinal) || file.EndsWith(".hpp", StringComparison.Ordinal) ||
                           file.EndsWith(".hh", StringComparison.Ordinal) || file.EndsWith(".hxx", StringComparison.Ordinal) ||
                           file.EndsWith(".inl", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    /// <summary>A hash of everything that decides the built bytes: tools and versions, the commands, every input file.</summary>
    private static string Stamp(FrogNativeBuildRequest request, IReadOnlyList<FrogNativeBuildStep> steps, string? staging,
        IEnumerable<(string Path, string Version)> tools, IEnumerable<string> inputs, string? extra)
    {
        StringBuilder material = new();
        material.Append(FrogVersion.Text).Append('\n').Append(request.Source.Kind).Append('\n');
        foreach ((string path, string version) in tools)
            material.Append(path).Append('=').Append(version).Append('\n');
        foreach (FrogNativeBuildStep step in steps)
        {
            material.Append(step.Tool.Path).Append('\u001f')
                .AppendJoin('\u001f', step.Arguments.Select(argument => staging is null ? argument : argument.Replace(staging, "<out>")))
                .Append('\n');
        }
        string root = Path.GetFullPath(request.PackageRoot);
        foreach (string input in inputs.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            material.Append(Path.GetRelativePath(root, input)).Append('=').Append(FrogNativeFetcher.HashFile(input)).Append('\n');
        material.Append(extra);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString()))).ToLowerInvariant();
    }

    /// <summary>The lines of a compiler's or cargo's output that are warnings.</summary>
    private static List<string> Warnings(string printed)
    {
        List<string> warnings = [];
        foreach (string line in printed.Split('\n'))
        {
            string trimmed = line.TrimEnd();
            if (trimmed.Contains("warning:", StringComparison.Ordinal) &&
                !trimmed.Contains("warnings generated", StringComparison.Ordinal) &&
                !trimmed.Contains("warning emitted", StringComparison.Ordinal) &&
                !trimmed.Contains("warnings emitted", StringComparison.Ordinal))
                warnings.Add(trimmed.Trim());
        }
        return warnings;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length] + "\n…";

    private static string Indent(string text) => string.Join("\n", text.Split('\n').Select(line => "  " + line));
}
