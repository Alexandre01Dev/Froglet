using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Native;

/// <summary>What a build may use: the tools named on the command line, the network, time.</summary>
public sealed class FrogNativeBuildOptions
{
    /// <summary>The C compiler (<c>--cc</c>); null looks at <c>FROGLET_CC</c>, <c>CC</c>, then clang, gcc and cc.</summary>
    public string? CCompiler { get; init; }

    /// <summary>cargo (<c>--cargo</c>); null takes the one on PATH or in <c>~/.cargo/bin</c>.</summary>
    public string? Cargo { get; init; }

    /// <summary>Let cargo download crates (<c>--allow-network-build</c>); builds are offline otherwise.</summary>
    public bool AllowNetworkBuild { get; init; }

    /// <summary>How long one build (a compiler run, a cargo run) may take.</summary>
    public TimeSpan BuildTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Builds native libraries from sources, for the running platform only, without CMake, vcpkg or Conan.
/// <para>
/// <b>C</b> (<c>native fnv source csrc fnv1a.c -DFNV_WIDE=1</c>): one invocation of the C compiler <c>frog run --native</c>
/// uses (<see cref="FrogNativeTools.FindCCompiler"/>), with flags frog chooses so every machine builds the same library:
/// <c>-std=c11 -O2 -Wall -fPIC</c>, the folder as include path, <c>-ffile-prefix-map</c> so no absolute path leaks into
/// the binary, <c>SOURCE_DATE_EPOCH</c> fixed for <c>__DATE__</c>, and the package's <c>-D</c> definitions. Warnings are
/// shown; a compile error stops the install with the compiler's output.
/// </para>
/// <para>
/// <b>Rust</b> (<c>native rfnv cargo crate</c>): <c>cargo rustc --release --lib --crate-type cdylib --offline</c> on the
/// wrapper crate's <c>Cargo.toml</c>, <c>--locked</c> when it ships a <c>Cargo.lock</c>. A crate that needs to download
/// dependencies is refused unless the user allowed it (<c>--allow-network-build</c>). cargo runs <c>build.rs</c>, so the
/// installer only gets here for a package the user added by name.
/// </para>
/// </summary>
public sealed class FrogNativeBuilder(FrogNativeBuildOptions options) : IFrogNativeBuilder
{
    public FrogNativeBuilder() : this(new FrogNativeBuildOptions())
    {
    }

    /// <inheritdoc />
    public Task<FrogNativeBuildPlan> PlanAsync(FrogNativeBuildRequest request, string staging, CancellationToken cancellationToken) =>
        request.Source.Kind == FletNativeSourceKind.Cargo
            ? PlanCargoAsync(request, request.Frozen, cancellationToken)
            : PlanCAsync(request, staging, cancellationToken);

    /// <inheritdoc />
    public Task<FrogNativeBuildResult> BuildAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan, string staging,
        CancellationToken cancellationToken) =>
        request.Source.Kind == FletNativeSourceKind.Cargo
            ? BuildCargoAsync(request, plan, staging, cancellationToken)
            : BuildCAsync(request, plan, staging, cancellationToken);

    /// <summary>A fixed build date (2000-01-01), so <c>__DATE__</c> and <c>__TIME__</c> do not change the bytes.</summary>
    public const string SourceDateEpoch = "946684800";

    private FrogTool? _compiler;
    private string? _compilerVersion;
    private FrogTool? _cargo;
    private string? _cargoVersion;

    /// <summary>The C compiler and its exact command for <paramref name="request"/>, without running it.</summary>
    public async Task<FrogNativeBuildPlan> PlanCAsync(FrogNativeBuildRequest request, string staging,
        CancellationToken cancellationToken)
    {
        FrogTool compiler = _compiler ??= FrogNativeTools.FindCCompiler(options.CCompiler) ?? throw new FrogPackageException(
            $"{request.Owner} builds its native library '{request.Source.Name}' from C sources, and no C compiler was " +
            $"found: frog looked for --cc, {FrogNativeTools.CompilerVariable}, CC, then clang, gcc and cc on PATH.",
            FrogNativeTools.MissingCompilerHint());
        string version = _compilerVersion ??= await FrogNativeTools.VersionAsync(compiler, cancellationToken).ConfigureAwait(false);

        string folder = SourceFolder(request);
        IReadOnlyList<string> files = CFiles(request, folder);
        string output = Path.Combine(staging, Path.GetFileName(request.OutputPath));
        List<string> arguments = ["-std=c11", "-O2", "-Wall", "-fPIC", "-ffile-prefix-map=" + folder + "=."];
        arguments.AddRange(request.Source.Defines.Select(define => "-D" + define));
        arguments.AddRange(["-I", folder]);
        if (OperatingSystem.IsMacOS())
            arguments.AddRange(["-dynamiclib", "-install_name", request.OutputPath]);
        else
            arguments.Add("-shared");
        arguments.AddRange(files);
        arguments.AddRange(["-o", output]);
        if (OperatingSystem.IsLinux())
            arguments.Add("-lm");

        string stamp = Stamp(request, compiler, version, arguments.Select(argument => argument.Replace(staging, "<out>")),
            files.Concat(Headers(folder)));
        return new FrogNativeBuildPlan(compiler, arguments, stamp, files);
    }

    /// <summary>Compiles <paramref name="plan"/>; the library ends up in <paramref name="staging"/>.</summary>
    public async Task<FrogNativeBuildResult> BuildCAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan,
        string staging, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(staging);
        FrogProcessResult result = await FrogProcess.RunAsync(plan.Tool.Path, plan.Arguments, SourceFolder(request),
            options.BuildTimeout, new Dictionary<string, string> { ["SOURCE_DATE_EPOCH"] = SourceDateEpoch },
            cancellationToken).ConfigureAwait(false);
        string printed = (result.Error + result.Output).Trim();
        if (result.ExitCode != 0)
        {
            throw new FrogPackageException(
                $"{plan.Tool.Name} could not build the native library '{request.Source.Name}' of {request.Owner}:\n" +
                Indent(Truncate(printed, 6000)),
                $"The C sources of {request.Owner} do not build with {plan.Tool.Path}. Try another compiler with --cc, " +
                "or report it to the package's author.");
        }

        string staged = Path.Combine(staging, Path.GetFileName(request.OutputPath));
        if (!File.Exists(staged))
            throw new FrogPackageException($"{plan.Tool.Name} reported success but wrote no '{Path.GetFileName(staged)}'.");
        return new FrogNativeBuildResult(staged,
            $"built from {FrogFormat.Count(plan.Inputs.Count, "C file", "C files")} with {plan.Tool.Name}",
            Warnings(printed));
    }

    /// <summary>cargo and its exact command for <paramref name="request"/>, without running it.</summary>
    public async Task<FrogNativeBuildPlan> PlanCargoAsync(FrogNativeBuildRequest request, bool frozen,
        CancellationToken cancellationToken)
    {
        FrogTool cargo = _cargo ??= FrogNativeTools.FindCargo(options.Cargo) ?? throw new FrogPackageException(
            $"{request.Owner} builds its native library '{request.Source.Name}' from a Rust crate, and cargo was not " +
            "found (frog looked on PATH and in ~/.cargo/bin).",
            "Install Rust from https://rustup.rs, or name cargo with --cargo <path>.");
        string version = _cargoVersion ??= await FrogNativeTools.VersionAsync(cargo, cancellationToken).ConfigureAwait(false);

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
        if (!options.AllowNetworkBuild)
            arguments.Add("--offline");
        // --frozen holds cargo to the crate's own lock too; otherwise cargo may write one next to Cargo.toml.
        if (frozen && File.Exists(Path.Combine(folder, "Cargo.lock")))
            arguments.Add("--locked");
        if (OperatingSystem.IsMacOS())
            arguments.AddRange(["--", "-C", "link-arg=-Wl,-install_name," + request.OutputPath]);

        IEnumerable<string> crateFiles = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Replace('\\', '/').StartsWith("target/", StringComparison.Ordinal));
        string stamp = Stamp(request, cargo, version, arguments, crateFiles);
        return new FrogNativeBuildPlan(cargo, arguments, stamp, [manifest]);
    }

    /// <summary>Runs cargo for <paramref name="plan"/> and copies the cdylib into <paramref name="staging"/>.</summary>
    public async Task<FrogNativeBuildResult> BuildCargoAsync(FrogNativeBuildRequest request, FrogNativeBuildPlan plan,
        string staging, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(request.BuildDirectory);
        Dictionary<string, string> environment = new()
        {
            ["CARGO_TERM_COLOR"] = "never",
            ["SOURCE_DATE_EPOCH"] = SourceDateEpoch
        };
        if (!options.AllowNetworkBuild)
            environment["CARGO_NET_OFFLINE"] = "true";
        FrogProcessResult result = await FrogProcess.RunAsync(plan.Tool.Path, plan.Arguments, SourceFolder(request),
            options.BuildTimeout, environment, cancellationToken).ConfigureAwait(false);

        string printed = result.Error.Trim();
        if (result.ExitCode != 0)
        {
            if (!options.AllowNetworkBuild && printed.Contains("offline", StringComparison.OrdinalIgnoreCase))
            {
                throw new FrogPackageException(
                    $"The Rust crate of {request.Owner} ('{request.Source.Name}') needs crates that are not on this machine, " +
                    "and frog builds offline: cargo would download them and run their build scripts.\n" +
                    Indent(Truncate(printed, 3000)),
                    "If you accept that cargo downloads them from crates.io, run the same command with --allow-network-build.");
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
        return new FrogNativeBuildResult(staged, $"built with {plan.Tool.Name} (Rust)", Warnings(printed));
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

    private static IReadOnlyList<string> CFiles(FrogNativeBuildRequest request, string folder)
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

        string[] found = Directory.EnumerateFiles(folder, "*.c", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.Ordinal).ToArray();
        if (found.Length == 0)
            throw new FrogPackageException($"{request.Owner} has no .c file in '{request.Source.Folder}' for '{request.Source.Name}'.");
        return found;
    }

    private static IEnumerable<string> Headers(string folder) =>
        Directory.EnumerateFiles(folder, "*.h", SearchOption.AllDirectories).Order(StringComparer.Ordinal);

    /// <summary>A hash of everything that decides the built bytes: tool, its version, the command, every input file.</summary>
    private static string Stamp(FrogNativeBuildRequest request, FrogTool tool, string version, IEnumerable<string> arguments,
        IEnumerable<string> inputs)
    {
        StringBuilder material = new();
        material.Append(FrogVersion.Text).Append('\n').Append(request.Source.Kind).Append('\n')
            .Append(tool.Path).Append('\n').Append(version).Append('\n')
            .AppendJoin('\u001f', arguments).Append('\n');
        string root = Path.GetFullPath(request.PackageRoot);
        foreach (string input in inputs.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            material.Append(Path.GetRelativePath(root, input)).Append('=').Append(FrogNativeFetcher.HashFile(input)).Append('\n');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())))
            .ToLowerInvariant();
    }

    /// <summary>The lines of a compiler's or cargo's output that are warnings, with the line under each one.</summary>
    private static IReadOnlyList<string> Warnings(string printed)
    {
        List<string> warnings = [];
        foreach (string line in printed.Split('\n'))
        {
            string trimmed = line.TrimEnd();
            if (trimmed.Contains("warning:", StringComparison.Ordinal) &&
                !trimmed.Contains("warnings generated", StringComparison.Ordinal))
                warnings.Add(trimmed.Trim());
        }
        return warnings;
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length] + "\n…";

    private static string Indent(string text) => string.Join("\n", text.Split('\n').Select(line => "  " + line));
}
