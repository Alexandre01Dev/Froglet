using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>How <c>frog install</c> obtains native libraries: the command-line switches and the limits.</summary>
public sealed class FrogNativeOptions
{
    /// <summary>
    /// Builds libraries from sources. The package library never starts a process, so builds happen only when the host
    /// provides one (frog passes <c>Froglet.Packages.Native.FrogNativeBuilder</c>); without it a build is refused.
    /// </summary>
    public IFrogNativeBuilder? Builder { get; init; }

    /// <summary>
    /// Build every library that has sources even when a prebuilt file exists for this platform (<c>--from-source</c>).
    /// Remembered by the project (<c>.frog/native/index.json</c>) until <see cref="Prebuilt"/>.
    /// </summary>
    public bool FromSource { get; init; }

    /// <summary>Go back to prebuilt files where they exist (<c>--prebuilt</c>), forgetting an earlier <see cref="FromSource"/>.</summary>
    public bool Prebuilt { get; init; }

    /// <summary>The largest native file a download may be.</summary>
    public long MaxDownloadBytes { get; init; } = FrogNativeFetcher.DefaultMaxBytes;

    /// <summary>The HTTP handler for downloads; tests pass one, null uses a handler that never redirects by itself.</summary>
    public HttpMessageHandler? HttpHandler { get; init; }

    /// <summary>How long one download may take.</summary>
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Let cargo download the crates a wrapper crate's <c>Cargo.lock</c> pins (<c>--allow-network-build</c>). Without it,
    /// and without a yes from <see cref="ConfirmNetworkBuild"/>, such a crate is refused before anything is unpacked.
    /// </summary>
    public bool AllowNetworkBuild { get; init; }

    /// <summary>Asked, on a terminal, before a cargo build that downloads crates; true allows it. Null refuses.</summary>
    public Func<FrogNetworkBuildRequest, bool>? ConfirmNetworkBuild { get; init; }
}

/// <summary>A cargo build that would download crates from the network and run their build scripts.</summary>
/// <param name="Owner">The package, as people read it.</param>
/// <param name="Library">The native library the crate builds.</param>
/// <param name="Crates">The crates its <c>Cargo.lock</c> pins from a registry or a Git repository, <c>name version</c>.</param>
public sealed record FrogNetworkBuildRequest(string Owner, string Library, IReadOnlyList<string> Crates)
{
    /// <summary>The question for a terminal.</summary>
    public string Describe() =>
        $"{Owner} builds '{Library}' with cargo, which would download {FrogFormat.Count(Crates.Count, "crate", "crates")} " +
        $"({string.Join(", ", Crates.Take(6))}{(Crates.Count > 6 ? ", …" : "")}) and run their build.rs scripts on this machine.";
}

/// <summary>How a native library got onto this machine.</summary>
public enum FrogNativeOrigin
{
    /// <summary>A file inside the package archive.</summary>
    Shipped,

    /// <summary>Downloaded now and verified.</summary>
    Downloaded,

    /// <summary>Taken from the download cache, verified.</summary>
    Cached,

    /// <summary>Compiled now from C or C++ sources.</summary>
    BuiltFromSource,

    /// <summary>Built now with cargo.</summary>
    BuiltWithCargo,

    /// <summary>Already in place from an earlier install, inputs unchanged.</summary>
    UpToDate,

    /// <summary>Built earlier, with the very same inputs and tools, and taken from the build cache.</summary>
    FromBuildCache
}

/// <summary>One native library this install made loadable.</summary>
/// <param name="Owner">The package, or <see cref="FrogNativeInstaller.ProjectOwner"/> for the project's own.</param>
/// <param name="Library">The logical library name.</param>
/// <param name="Origin">What happened.</param>
/// <param name="Path">The absolute file <c>extern</c> loads.</param>
/// <param name="Detail">One line for people (size, compiler…).</param>
public sealed record FrogNativeOutcome(string Owner, string Library, FrogNativeOrigin Origin, string Path, string Detail);

/// <summary>
/// The native-library step of an install, in three stages <see cref="FrogInstaller"/> calls in order:
/// <list type="number">
/// <item><see cref="Plan"/>, once every archive is verified: records each package's downloaded files in the lock
/// (every platform's, so the lock is the same on every machine), grants cargo to a package the user added by name,
/// refuses what must be refused (a package fetching or building native code without the <c>ffi</c> capability, a
/// cargo build nobody allowed, a <c>--frozen</c> lock that does not list a file), and decides per library what this
/// platform gets: the prebuilt file (shipped or downloaded) when there is one, else the build, or the build first
/// with <c>--from-source</c>;</item>
/// <item><see cref="FetchAsync"/>, before anything is unpacked: downloads the current platform's files only, each
/// checked against its SHA-256 (<see cref="FrogNativeFetcher"/>);</item>
/// <item><see cref="MaterializeAsync"/>, once packages are unpacked: copies or builds each library into
/// <c>.frog/native/&lt;package&gt;/&lt;library&gt;/</c>, removes what is no longer needed, and writes
/// <c>.frog/native/index.json</c>, the map <see cref="LoadableLibraries"/> reads for <c>frog run</c>.</item>
/// </list>
/// The project's own <c>native … source</c>, <c>… cargo</c> and downloaded lines are handled the same way, under the
/// owner <see cref="ProjectOwner"/>, so a package's author runs and tests it before publishing.
/// </summary>
public sealed class FrogNativeInstaller
{
    /// <summary>The owner name of the project's own native libraries (no package name can start with '_').</summary>
    public const string ProjectOwner = "_project";

    public const string NativeDirectoryName = "native";
    public const string IndexFileName = "index.json";

    private readonly FrogInstallRequest _request;
    private readonly FrogNativeOptions _options;
    private readonly FrogProject _project;
    private readonly string _platform = FletNativeLibrary.CurrentPlatform;
    private readonly List<PlannedLibrary> _planned = [];
    private readonly Dictionary<string, FrogFetchedNativeFile> _fetched = new(StringComparer.Ordinal);
    private readonly NativeIndex? _index;
    private readonly bool _fromSource;

    private FrogNativeInstaller(FrogInstallRequest request, FletDependencyLock target)
    {
        _request = request;
        _options = request.Native;
        _project = request.Project;
        Lock = target;
        _index = NativeIndex.Read(_project.Directory);
        _fromSource = _options.FromSource || (_index?.FromSource == true && !_options.Prebuilt);
    }

    /// <summary>The lock with every package's downloaded files and cargo grant.</summary>
    public FletDependencyLock Lock { get; private set; }

    /// <summary>Warnings found while planning and installing (no build for this platform, compiler warnings…).</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>What a person should know (a redirect to another host, a cargo grant).</summary>
    public List<string> Notices { get; } = [];

    /// <summary>The packages this install allowed to build with cargo.</summary>
    public List<string> CargoGranted { get; } = [];

    /// <summary>Every native library made loadable, filled by <see cref="MaterializeAsync"/>.</summary>
    public List<FrogNativeOutcome> Outcomes { get; } = [];

    /// <summary>Bytes downloaded by <see cref="FetchAsync"/>.</summary>
    public long DownloadedBytes { get; private set; }

    /// <summary>
    /// Stage 1, see the class summary. <paramref name="archives"/> holds the verified archives being installed; the
    /// other packages are read from their unpacked folders.
    /// </summary>
    public static FrogNativeInstaller Plan(
        FrogInstallRequest request,
        FletDependencyLock? current,
        FletDependencyLock target,
        IReadOnlyDictionary<string, byte[]> archives)
    {
        FrogNativeInstaller installer = new(request, target);
        installer.PlanAll(current, archives);
        return installer;
    }

    private void PlanAll(FletDependencyLock? current, IReadOnlyDictionary<string, byte[]> archives)
    {
        List<FletLockedLibrary> packages = [];
        foreach (FletLockedLibrary package in Lock.Packages)
        {
            FletPackageMetadata metadata = ReadMetadata(package, archives);
            if (package.Path is not null)
            {
                // Read in place from its folder: nothing to download or build for it.
                if (metadata.HasNativeCode)
                {
                    throw new FrogPackageException(
                        $"{package.Name} is a path dependency ({package.Path}) with native code, which frog does not build in place.",
                        "Publish it to a folder registry (frog publish --registry <folder>) and depend on that version.");
                }
                packages.Add(package);
                continue;
            }
            FletLockedLibrary? before = current?.Find(package.Name);
            bool buildsWithCargo = metadata.NativeSources.Any(source => source.Kind == FletNativeSourceKind.Cargo);
            bool cargoAllowed = buildsWithCargo &&
                                (before?.CargoAllowed == true || _request.Adding.Contains(package.Name, StringComparer.Ordinal));
            if (buildsWithCargo && cargoAllowed && before?.CargoAllowed != true)
                CargoGranted.Add(package.Name);

            FletLockedLibrary locked = package with
            {
                NativeFiles = metadata.NativeDownloads
                    .Select(download => new FletLockedNativeFile(download.Name, download.Platform, download.Url, download.Sha256))
                    .OrderBy(file => file.Library, StringComparer.Ordinal)
                    .ThenBy(file => file.Platform, StringComparer.Ordinal)
                    .ToArray(),
                CargoAllowed = cargoAllowed
            };
            if (_request.Frozen && before is not null)
                CheckFrozen(before, locked);
            packages.Add(locked);

            if ((metadata.NativeDownloads.Count > 0 || metadata.NativeSources.Count > 0) &&
                !metadata.Capabilities.Contains(FletCapabilities.Ffi, StringComparer.Ordinal))
            {
                throw new FrogPackageException(
                    $"{package.Name} {package.Version} downloads or builds native code but does not declare " +
                    $"'capabilities {FletCapabilities.Ffi}': frog fetches or builds native code only for a package that " +
                    "says it calls it.",
                    "Ask the package's author to declare it; registries refuse such a package.");
            }

            string folder = FletPackageLayout.PackageDirectory(_project.Directory, package.Name);
            byte[]? archive = archives.GetValueOrDefault(package.Name);
            PlanOwner(package.Name, $"{package.Name} {package.Version}", metadata, folder, package.Integrity, cargoAllowed,
                relative => archive is not null ? FrogArchive.TryReadEntryText(archive, relative) : ReadText(folder, relative),
                isDirect: _project.Manifest.Dependencies.Any(dependency => dependency.Name == package.Name),
                requiredBy: Lock.Packages.Where(other => other.Dependencies.ContainsKey(package.Name))
                    .Select(other => other.Name).FirstOrDefault());
        }
        Lock = Lock.WithPackages(packages);

        FletPackageMetadata own = _project.Package;
        if (own.HasNativeCode)
        {
            PlanOwner(ProjectOwner, "this project", own, _project.Directory, ProjectInputs(_project, own), cargoAllowed: true,
                relative => ReadText(_project.Directory, relative), isDirect: true, requiredBy: null);
        }
    }

    private static void CheckFrozen(FletLockedLibrary before, FletLockedLibrary locked)
    {
        FletLockedNativeFile? missing = locked.NativeFiles.FirstOrDefault(file => !before.NativeFiles.Contains(file));
        if (missing is not null)
        {
            throw new FrogPackageException(
                $"{FletPackageLayout.LockFileName} does not record the native file '{missing.Library}' ({missing.Platform}) " +
                $"of {locked.Name} {locked.Version}, and --frozen downloads nothing the lock does not list.",
                "Run 'frog install' without --frozen to record it, review the lock, then commit it.");
        }
        if (before.NativeFiles.Count != locked.NativeFiles.Count)
        {
            throw new FrogPackageException(
                $"{FletPackageLayout.LockFileName} records native files {locked.Name} {locked.Version} no longer declares, " +
                "and --frozen forbids changing the lock.",
                "Run 'frog install' without --frozen, then commit the new lock.");
        }
        if (locked.CargoAllowed && !before.CargoAllowed)
        {
            throw new FrogPackageException(
                $"{FletPackageLayout.LockFileName} does not allow {locked.Name} to build with cargo, and --frozen forbids " +
                "changing the lock.",
                $"Allow it with 'frog add {locked.Name}' on a development machine, then commit the lock.");
        }
    }

    private void PlanOwner(string owner, string display, FletPackageMetadata metadata, string root, string inputs,
        bool cargoAllowed, Func<string, string?> readFile, bool isDirect, string? requiredBy)
    {
        IEnumerable<string> libraries = metadata.NativeLibraries.Select(library => library.Name)
            .Concat(metadata.NativeDownloads.Select(download => download.Name))
            .Concat(metadata.NativeSources.Select(source => source.Name))
            .Distinct(StringComparer.Ordinal);
        foreach (string library in libraries)
        {
            FletNativeLibrary? shipped = metadata.NativeLibraries.FirstOrDefault(entry => entry.Name == library && entry.Platform == _platform);
            FletNativeDownload? download = metadata.NativeDownloads.FirstOrDefault(entry => entry.Name == library && entry.Platform == _platform);
            FletNativeSource? source = metadata.NativeSources.FirstOrDefault(entry => entry.Name == library);
            bool canBuild = source is not null && _platform != "browser-wasm";
            bool hasPrebuilt = shipped is not null || download is not null;

            PlannedKind kind;
            if (canBuild && (_fromSource || !hasPrebuilt))
                kind = source!.Kind == FletNativeSourceKind.C ? PlannedKind.BuildC : PlannedKind.BuildCargo;
            else if (shipped is not null)
                kind = PlannedKind.Shipped;
            else if (download is not null)
                kind = PlannedKind.Download;
            else
            {
                IEnumerable<string> platforms = metadata.NativeLibraries.Where(entry => entry.Name == library).Select(entry => entry.Platform)
                    .Concat(metadata.NativeDownloads.Where(entry => entry.Name == library).Select(entry => entry.Platform))
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
                Warnings.Add($"{display} ships no native library '{library}' for {_platform} " +
                             $"(only {string.Join(", ", platforms)}) and no sources to build it.");
                continue;
            }

            if (kind == PlannedKind.BuildCargo && !cargoAllowed)
            {
                string why = isDirect
                    ? $"it was not added with 'frog add {owner}'"
                    : $"it comes in through {requiredBy ?? "another package"}, and frog runs cargo only for a package you add yourself";
                throw new FrogPackageException(
                    $"{display} builds its native library '{library}' from a Rust crate with cargo, which runs the crate's " +
                    $"build.rs and its dependencies' build scripts on this machine — not allowed: {why}.",
                    $"If you trust it, add it by name: frog add {owner}");
            }
            if (_options.FromSource && source is null)
                Warnings.Add($"{display} has no sources for '{library}': --from-source keeps its prebuilt file.");

            bool network = kind == PlannedKind.BuildCargo && AllowsNetwork(display, library, source!, readFile);
            _planned.Add(new PlannedLibrary(owner, display, library, kind, shipped, download, source, root, inputs, network));
        }
    }

    /// <summary>
    /// Whether the wrapper crate's cargo build may use the network: never needed when its <c>Cargo.lock</c> pins only
    /// path crates (or it ships none — cargo then builds offline and says so if it lacks a crate); otherwise only with
    /// <see cref="FrogNativeOptions.AllowNetworkBuild"/> or a yes, refused here, before anything is unpacked.
    /// </summary>
    private bool AllowsNetwork(string display, string library, FletNativeSource source, Func<string, string?> readFile)
    {
        IReadOnlyList<string> remote = RemoteCrates(readFile(source.Folder + "/Cargo.lock"));
        if (remote.Count == 0)
            return false;
        FrogNetworkBuildRequest ask = new(display, library, remote);
        bool allowed = _options.AllowNetworkBuild || (!_request.Frozen && _options.ConfirmNetworkBuild?.Invoke(ask) == true);
        if (!allowed)
        {
            throw new FrogPackageException(
                ask.Describe() + " frog builds offline unless you allow it.",
                "If you trust the package and its crates, run the same command with --allow-network-build " +
                "(cargo then downloads exactly what the crate's Cargo.lock pins, and checks each crate's checksum).");
        }
        Notices.Add(ask.Describe().Replace(" would download ", " downloads ", StringComparison.Ordinal) +
                    " The versions and checksums are the ones its Cargo.lock pins.");
        return true;
    }

    /// <summary>The crates a <c>Cargo.lock</c> takes from a registry or Git (not path crates), as <c>name version</c>.</summary>
    public static IReadOnlyList<string> RemoteCrates(string? cargoLock)
    {
        if (cargoLock is null)
            return [];
        List<string> remote = [];
        string? name = null;
        string? version = null;
        string? source = null;
        foreach (string raw in cargoLock.Split('\n').Append("[[package]]"))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (name is not null && source is not null &&
                    (source.StartsWith("registry+", StringComparison.Ordinal) || source.StartsWith("sparse+", StringComparison.Ordinal) ||
                     source.StartsWith("git+", StringComparison.Ordinal)))
                    remote.Add(version is null ? name : $"{name} {version}");
                name = version = source = null;
                continue;
            }
            if (TomlString(line, "name") is { } value)
                name = value;
            else if (TomlString(line, "version") is { } pinned)
                version = pinned;
            else if (TomlString(line, "source") is { } origin)
                source = origin;
        }
        return remote;
    }

    private static string? TomlString(string line, string key)
    {
        if (!line.StartsWith(key, StringComparison.Ordinal))
            return null;
        string rest = line[key.Length..].TrimStart();
        if (!rest.StartsWith('='))
            return null;
        rest = rest[1..].Trim();
        return rest.Length >= 2 && rest[0] == '"' && rest[^1] == '"' ? rest[1..^1] : null;
    }

    private static string? ReadText(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    /// <summary>Stage 2: downloads (or takes from the cache) every file this platform gets, verifying each.</summary>
    public async Task FetchAsync(CancellationToken cancellationToken)
    {
        List<PlannedLibrary> downloads = _planned.Where(library => library.Kind == PlannedKind.Download).ToList();
        if (downloads.Count == 0)
            return;
        using FrogNativeFetcher fetcher = new(Path.Combine(_request.Cache.Directory, "native-files"), _options.MaxDownloadBytes,
            _options.HttpHandler, _options.DownloadTimeout);
        foreach (PlannedLibrary library in downloads)
        {
            if (IsUpToDate(library, DownloadStamp(library.Download!)))
                continue;
            _request.Progress?.Report(FrogPhase.Download, 1, $"{library.Owner} native {library.Library}");
            FrogFetchedNativeFile fetched = await fetcher.FetchAsync(library.Download!, library.Display, cancellationToken)
                .ConfigureAwait(false);
            _fetched[Key(library)] = fetched;
            Notices.AddRange(fetched.Notices);
            if (fetched.Downloaded)
                DownloadedBytes += fetched.Bytes;
        }
    }

    /// <summary>Stage 3: puts every planned library in place, prunes the rest, writes the index.</summary>
    public async Task MaterializeAsync(CancellationToken cancellationToken)
    {
        string nativeRoot = NativeRoot(_project.Directory);
        if (_planned.Count == 0 && !Directory.Exists(nativeRoot))
            return;

        List<NativeIndexEntry> entries = [];
        foreach (PlannedLibrary library in _planned)
        {
            _request.Progress?.Report(FrogPhase.Install, 0.95, $"{library.Owner} native {library.Library}");
            NativeIndexEntry? entry = library.Kind switch
            {
                PlannedKind.Shipped => PlaceShipped(library),
                PlannedKind.Download => PlaceDownload(library),
                _ => await PlaceBuild(library, cancellationToken).ConfigureAwait(false)
            };
            if (entry is not null)
                entries.Add(entry);
        }

        Prune(nativeRoot, entries);
        new NativeIndex(_platform, _fromSource, entries).Write(_project.Directory);
    }

    private NativeIndexEntry? PlaceShipped(PlannedLibrary library)
    {
        string path = Path.GetFullPath(Path.Combine(library.Root, library.Shipped!.Path));
        if (!File.Exists(path))
        {
            Warnings.Add($"{library.Display} declares '{library.Shipped.Path}' for {_platform}, but the file is missing from the package.");
            return null;
        }
        Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library, FrogNativeOrigin.Shipped, path, "shipped in the package"));
        return new NativeIndexEntry(library.Owner, library.Library, "shipped", Relative(path), "shipped:" + library.Inputs, library.Inputs);
    }

    private NativeIndexEntry PlaceDownload(PlannedLibrary library)
    {
        string stamp = DownloadStamp(library.Download!);
        string output = OutputPath(library, library.Download!.FileName);
        if (!_fetched.TryGetValue(Key(library), out FrogFetchedNativeFile? fetched))
        {
            Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library, FrogNativeOrigin.UpToDate, output, "already in place"));
            return new NativeIndexEntry(library.Owner, library.Library, "download", Relative(output), stamp, library.Inputs);
        }

        string staging = StagingDirectory();
        try
        {
            File.Copy(fetched.CachePath, Path.Combine(staging, Path.GetFileName(output)));
            Promote(staging, Path.GetDirectoryName(output)!);
        }
        finally
        {
            DeleteQuietly(staging);
        }
        Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library,
            fetched.Downloaded ? FrogNativeOrigin.Downloaded : FrogNativeOrigin.Cached, output,
            $"{(fetched.Downloaded ? "downloaded" : "from the cache")}, {FrogFormat.Bytes(fetched.Bytes)}, sha256 verified"));
        return new NativeIndexEntry(library.Owner, library.Library, "download", Relative(output), stamp, library.Inputs);
    }

    private async Task<NativeIndexEntry> PlaceBuild(PlannedLibrary library, CancellationToken cancellationToken)
    {
        IFrogNativeBuilder builder = _options.Builder ?? throw new FrogPackageException(
            $"{library.Display} builds its native library '{library.Library}' from sources, and this program does not " +
            "build native code: the package library runs no compiler by itself.",
            "Install with the frog command, which builds it.");
        string output = OutputPath(library, FletNativeFiles.ConventionalFileName(library.Library, _platform));
        string buildDirectory = Path.Combine(NativeRoot(_project.Directory), ".build", library.Owner, library.Library);
        FrogNativeBuildRequest request = new(library.Display, library.Source!, library.Root, output, buildDirectory,
            _request.Frozen, library.AllowNetwork);
        string staging = StagingDirectory();
        try
        {
            bool cargo = library.Kind == PlannedKind.BuildCargo;
            FrogNativeBuildPlan plan = await builder.PlanAsync(request, staging, cancellationToken).ConfigureAwait(false);
            string origin = cargo ? "cargo" : "source";
            if (IsUpToDate(library, plan.Stamp))
            {
                Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library, FrogNativeOrigin.UpToDate, output, "already built"));
                return new NativeIndexEntry(library.Owner, library.Library, origin, Relative(output), plan.Stamp, library.Inputs);
            }

            // The build cache: the same stamp (tools, versions, flags, every input, the output path) is the same library.
            string cached = Path.Combine(_request.Cache.Directory, "native-builds", plan.Stamp, Path.GetFileName(output));
            if (File.Exists(cached))
            {
                File.Copy(cached, Path.Combine(staging, Path.GetFileName(output)), overwrite: true);
                // A DLL's import library, when the build left one (FrogNativeBuilder, cargo with MSVC).
                if (File.Exists(cached + ".lib"))
                    File.Copy(cached + ".lib", Path.Combine(staging, Path.GetFileName(output) + ".lib"), overwrite: true);
                Promote(staging, Path.GetDirectoryName(output)!);
                Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library, FrogNativeOrigin.FromBuildCache, output,
                    "from the build cache, same sources and tools"));
                return new NativeIndexEntry(library.Owner, library.Library, origin, Relative(output), plan.Stamp, library.Inputs);
            }

            _request.Progress?.Report(FrogPhase.Install, 0.97, $"building {library.Library} with {plan.Tool.Name}");
            FrogNativeBuildResult result = await builder.BuildAsync(request, plan, staging, cancellationToken).ConfigureAwait(false);
            StoreInBuildCache(result.StagedFile, cached);
            if (File.Exists(result.StagedFile + ".lib"))
                StoreInBuildCache(result.StagedFile + ".lib", cached + ".lib");
            Promote(staging, Path.GetDirectoryName(output)!);
            Warnings.AddRange(result.Warnings.Select(warning => $"{library.Display} ({library.Library}): {warning}"));
            Outcomes.Add(new FrogNativeOutcome(library.Owner, library.Library,
                cargo ? FrogNativeOrigin.BuiltWithCargo : FrogNativeOrigin.BuiltFromSource, output, result.Summary));
            return new NativeIndexEntry(library.Owner, library.Library, origin, Relative(output), plan.Stamp, library.Inputs);
        }
        finally
        {
            DeleteQuietly(staging);
        }
    }

    private static void StoreInBuildCache(string built, string cached)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            string temporary = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(built, temporary);
            File.Move(temporary, cached, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cache is an optimization: a library that cannot be cached is simply rebuilt next time.
        }
    }

    private bool IsUpToDate(PlannedLibrary library, string stamp)
    {
        NativeIndexEntry? entry = _index?.Platform == _platform
            ? _index.Libraries.FirstOrDefault(candidate => candidate.Owner == library.Owner && candidate.Library == library.Library)
            : null;
        if (entry is null || entry.Stamp != stamp)
            return false;
        string path = Path.Combine(_project.Directory, entry.Path);
        if (!File.Exists(path))
            return false;
        // A downloaded file in place is re-verified: the project folder is not the cache, anyone may have touched it.
        return library.Kind != PlannedKind.Download || FrogNativeFetcher.HashFile(path) == library.Download!.Sha256;
    }

    /// <summary>Moves a staged folder over the library's output folder.</summary>
    private static void Promote(string staging, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (Directory.Exists(destination))
            Directory.Delete(destination, recursive: true);
        Directory.Move(staging, destination);
    }

    /// <summary>Removes the output folders of libraries and packages no longer installed.</summary>
    private static void Prune(string nativeRoot, List<NativeIndexEntry> entries)
    {
        if (!Directory.Exists(nativeRoot))
            return;
        HashSet<string> owners = entries.Select(entry => entry.Owner).ToHashSet(StringComparer.Ordinal);
        foreach (string ownerFolder in Directory.EnumerateDirectories(nativeRoot))
        {
            string owner = Path.GetFileName(ownerFolder);
            if (owner.StartsWith('.'))
                continue;
            if (!owners.Contains(owner))
            {
                DeleteQuietly(ownerFolder);
                DeleteQuietly(Path.Combine(nativeRoot, ".build", owner));
                continue;
            }
            foreach (string libraryFolder in Directory.EnumerateDirectories(ownerFolder))
            {
                string library = Path.GetFileName(libraryFolder);
                if (!entries.Any(entry => entry.Owner == owner && entry.Library == library && entry.Origin != "shipped"))
                    DeleteQuietly(libraryFolder);
            }
        }
    }

    private string OutputPath(PlannedLibrary library, string fileName) =>
        Path.Combine(NativeRoot(_project.Directory), library.Owner, library.Library, fileName);

    private string StagingDirectory()
    {
        string staging = Path.Combine(NativeRoot(_project.Directory), ".staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        return staging;
    }

    private string Relative(string path) => Path.GetRelativePath(_project.Directory, path).Replace('\\', '/');

    private static string Key(PlannedLibrary library) => library.Owner + "/" + library.Library;

    private static string DownloadStamp(FletNativeDownload download) => "download:" + download.Sha256;

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A library still loaded (Windows) stays until the next install.
        }
    }

    private FletPackageMetadata ReadMetadata(FletLockedLibrary package, IReadOnlyDictionary<string, byte[]> archives)
    {
        string text;
        string path;
        if (archives.TryGetValue(package.Name, out byte[]? archive))
        {
            text = FrogArchive.ReadManifestText(archive);
            path = $"{package.Name}/{FletProjectManifest.DefaultFileName}";
        }
        else
        {
            path = FletProjectManifest.PathIn(FletPackageLayout.PackageRoot(_project.Directory, package));
            text = File.Exists(path) ? File.ReadAllText(path) : "";
        }
        return FletProjectManifest.ParsePackageManifest(text, path).Manifest?.Package ?? FletPackageMetadata.Empty;
    }

    // ───────────────────────────── reading what is installed ─────────────────────────────

    /// <summary>The folder holding a project's native libraries: <c>.frog/native</c>.</summary>
    public static string NativeRoot(string projectDirectory) =>
        Path.Combine(projectDirectory, FletPackageLayout.StateDirectory, NativeDirectoryName);

    /// <summary>
    /// The native libraries a project's programs load on this platform, logical name to absolute file, from the last
    /// install: the project's own first, then each package's; a name two of them provide goes to the first. Packages
    /// installed before native libraries were indexed fall back to the files they ship.
    /// </summary>
    public static IReadOnlyList<FletNativeLibrary> LoadableLibraries(FrogProject project, FletInstalledPackageSet? installed)
    {
        string platform = FletNativeLibrary.CurrentPlatform;
        List<FletNativeLibrary> result = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        NativeIndex? index = NativeIndex.Read(project.Directory);
        if (index?.Platform == platform)
        {
            foreach (NativeIndexEntry entry in index.Libraries.OrderBy(entry => entry.Owner == ProjectOwner ? 0 : 1)
                         .ThenBy(entry => entry.Owner, StringComparer.Ordinal))
            {
                string path = Path.GetFullPath(Path.Combine(project.Directory, entry.Path));
                if (File.Exists(path) && names.Add(entry.Library))
                    result.Add(new FletNativeLibrary(entry.Library, platform, path, 0));
            }
        }
        foreach (FletInstalledPackage package in installed?.Packages ?? [])
        {
            foreach (FletNativeLibrary library in package.NativeLibraries)
            {
                if (library.Platform == platform && File.Exists(library.Path) && names.Add(library.Name))
                    result.Add(library);
            }
        }
        return result;
    }

    /// <summary>
    /// The library files the last install mapped for this platform (<c>.frog/native/index.json</c>), relative to the
    /// project with <c>/</c>: shipped in a package, downloaded or built. Only paths inside the project's <c>.frog</c>.
    /// </summary>
    public static IReadOnlyList<string> IndexedFiles(string projectDirectory)
    {
        NativeIndex? index = NativeIndex.Read(projectDirectory);
        if (index is null || index.Platform != FletNativeLibrary.CurrentPlatform)
            return [];
        return index.Libraries.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Whether the project (or one of its unpacked packages) declares native libraries to download or build that the
    /// last install did not put in place for this platform — the cheap check <c>frog run</c> makes before running.
    /// </summary>
    public static bool NeedsInstall(FrogProject project)
    {
        NativeIndex? index = NativeIndex.Read(project.Directory);
        FletDependencyLock? packageLock = project.ReadLock();
        List<(string Owner, FletPackageMetadata Metadata, string Inputs)> owners = [];
        if (project.Package.NativeDownloads.Count > 0 || project.Package.NativeSources.Count > 0)
            owners.Add((ProjectOwner, project.Package, ProjectInputs(project, project.Package)));
        foreach (FletLockedLibrary package in packageLock?.Packages ?? [])
        {
            string manifest = FletProjectManifest.PathIn(FletPackageLayout.PackageRoot(project.Directory, package));
            if (!File.Exists(manifest))
                continue;
            FletPackageMetadata? metadata = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifest), manifest)
                .Manifest?.Package;
            if (metadata is not null && (metadata.NativeDownloads.Count > 0 || metadata.NativeSources.Count > 0))
                owners.Add((package.Name, metadata, package.Integrity));
        }
        if (owners.Count == 0)
            return false;
        if (index is null || index.Platform != FletNativeLibrary.CurrentPlatform)
            return true;

        string platform = FletNativeLibrary.CurrentPlatform;
        foreach ((string owner, FletPackageMetadata metadata, string inputs) in owners)
        {
            IEnumerable<string> expected = metadata.NativeDownloads.Where(download => download.Platform == platform)
                .Select(download => download.Name)
                .Concat(platform == "browser-wasm" ? [] : metadata.NativeSources.Select(source => source.Name))
                .Distinct(StringComparer.Ordinal);
            foreach (string library in expected)
            {
                NativeIndexEntry? entry = index.Libraries.FirstOrDefault(candidate => candidate.Owner == owner && candidate.Library == library);
                if (entry is null || entry.Inputs != inputs || !File.Exists(Path.Combine(project.Directory, entry.Path)))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// What the project's own native libraries are made from, cheaply: its manifest and every file of its source and
    /// crate folders (a crate's <c>target/</c> aside). A change means the next <c>frog run</c> installs again.
    /// </summary>
    private static string ProjectInputs(FrogProject project, FletPackageMetadata metadata)
    {
        StringBuilder material = new();
        material.Append(project.ManifestText).Append('\0');
        foreach (FletNativeSource source in metadata.NativeSources)
        {
            string folder = Path.Combine(project.Directory, source.Folder);
            if (!Directory.Exists(folder))
                continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                if (relative.StartsWith("target/", StringComparison.Ordinal) || relative == "Cargo.lock")
                    continue;
                material.Append(relative).Append('=').Append(FrogNativeFetcher.HashFile(file)).Append('\0');
            }
        }
        return "project:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString()))).ToLowerInvariant();
    }

    private enum PlannedKind
    {
        Shipped,
        Download,
        BuildC,
        BuildCargo
    }

    private sealed record PlannedLibrary(
        string Owner,
        string Display,
        string Library,
        PlannedKind Kind,
        FletNativeLibrary? Shipped,
        FletNativeDownload? Download,
        FletNativeSource? Source,
        string Root,
        string Inputs,
        bool AllowNetwork);

    /// <summary>One library in <c>.frog/native/index.json</c>.</summary>
    private sealed record NativeIndexEntry(string Owner, string Library, string Origin, string Path, string Stamp, string Inputs);

    /// <summary>
    /// <c>.frog/native/index.json</c>: what the last install put in place for which platform, so <c>frog run</c> maps
    /// logical names to files without recomputing anything, and the next install skips what is unchanged.
    /// </summary>
    private sealed record NativeIndex(string Platform, bool FromSource, IReadOnlyList<NativeIndexEntry> Libraries)
    {
        private const int FormatVersion = 1;

        public static NativeIndex? Read(string projectDirectory)
        {
            string path = Path.Combine(NativeRoot(projectDirectory), IndexFileName);
            if (!File.Exists(path))
                return null;
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                JsonElement root = document.RootElement;
                if (root.GetProperty("formatVersion").GetInt32() != FormatVersion)
                    return null;
                List<NativeIndexEntry> libraries = [];
                foreach (JsonElement entry in root.GetProperty("libraries").EnumerateArray())
                {
                    string relative = entry.GetProperty("path").GetString()!;
                    // The index is project state anyone could edit: it may only point inside the project's .frog folder.
                    if (!FletNativeFiles.IsContainedPath(relative) ||
                        !relative.StartsWith(FletPackageLayout.StateDirectory + "/", StringComparison.Ordinal))
                        continue;
                    libraries.Add(new NativeIndexEntry(
                        entry.GetProperty("owner").GetString()!,
                        entry.GetProperty("library").GetString()!,
                        entry.GetProperty("origin").GetString()!,
                        relative,
                        entry.GetProperty("stamp").GetString()!,
                        entry.GetProperty("inputs").GetString()!));
                }
                return new NativeIndex(root.GetProperty("platform").GetString()!, root.GetProperty("fromSource").GetBoolean(), libraries);
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException
                                                  or IOException or NullReferenceException)
            {
                // A damaged index only costs a reinstall of the native libraries.
                return null;
            }
        }

        public void Write(string projectDirectory)
        {
            string directory = NativeRoot(projectDirectory);
            Directory.CreateDirectory(directory);
            using MemoryStream stream = new();
            using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("formatVersion", FormatVersion);
                writer.WriteString("platform", Platform);
                writer.WriteBoolean("fromSource", FromSource);
                writer.WriteStartArray("libraries");
                foreach (NativeIndexEntry entry in Libraries.OrderBy(entry => entry.Owner, StringComparer.Ordinal)
                             .ThenBy(entry => entry.Library, StringComparer.Ordinal))
                {
                    writer.WriteStartObject();
                    writer.WriteString("owner", entry.Owner);
                    writer.WriteString("library", entry.Library);
                    writer.WriteString("origin", entry.Origin);
                    writer.WriteString("path", entry.Path);
                    writer.WriteString("stamp", entry.Stamp);
                    writer.WriteString("inputs", entry.Inputs);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            string path = Path.Combine(directory, IndexFileName);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temporary, stream.ToArray());
            File.Move(temporary, path, overwrite: true);
        }
    }
}
