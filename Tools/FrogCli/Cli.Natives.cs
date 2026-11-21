using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

/// <summary>
/// Native libraries on the command line: the switches that steer downloads and builds (<c>--cc</c>, <c>--cxx</c>,
/// <c>--cargo</c>, <c>--from-source</c>, <c>--prebuilt</c>, <c>--allow-network-build</c>), what an install says it did,
/// and the provenance and licence <c>frog add</c> and <c>frog list</c> show for packages that carry someone else's code.
/// </summary>
internal sealed partial class Cli
{
    private FrogGitFetcher? _gitFetcher;

    /// <summary>The Git fetcher of the running command, shared so a source <c>frog add</c> read is not fetched twice.</summary>
    private FrogGitFetcher GitFetcher => _gitFetcher ??= new FrogGitFetcher();

    /// <summary>Disposes the command's Git checkouts when the outermost command using them ends.</summary>
    private readonly struct GitScope : IDisposable
    {
        private readonly Cli? _owner;

        public GitScope(Cli cli) => _owner = cli._gitFetcher is null ? cli : null;

        public void Dispose()
        {
            if (_owner is null)
                return;
            _owner._gitFetcher?.Dispose();
            _owner._gitFetcher = null;
        }
    }

    /// <summary>The name a Git source's package gives itself, read from its manifest at the tag (or commit) asked for.</summary>
    private async Task<string> GitPackageName(string spec)
    {
        if (!FletGitSource.TryParse(spec, out FletGitSource? source, out string? error))
            throw new CliUsageException(error!);
        FrogGitCheckout checkout = await GitFetcher.CheckoutAsync(source!, null, CancellationToken.None);
        string manifest = Path.Combine(checkout.Directory, FletProjectManifest.DefaultFileName);
        if (!File.Exists(manifest))
            throw new FrogPackageException($"{source!.Spec} is not a Froglet package: it has no {FletProjectManifest.DefaultFileName}.");
        FletPackageMetadata? metadata = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifest), manifest).Manifest?.Package;
        return metadata?.Name ?? throw new FrogPackageException(
            $"{source!.Spec} declares no 'name' in its {FletProjectManifest.DefaultFileName}, so it cannot be a dependency.");
    }

    /// <summary>The install's native options from the command line; frog is the host that builds.</summary>
    private FrogNativeOptions NativeOptions(RiverLoader? loader)
    {
        CheckNativeFlags();
        return new FrogNativeOptions
        {
            Builder = new FrogNativeBuilder(new FrogNativeBuildOptions
            {
                CCompiler = _args.Value("cc"),
                CxxCompiler = _args.Value("cxx"),
                Cargo = _args.Value("cargo")
            }),
            FromSource = _args.Flag("from-source"),
            Prebuilt = _args.Flag("prebuilt"),
            AllowNetworkBuild = _args.Flag("allow-network-build"),
            ConfirmNetworkBuild = CanAsk
                ? request =>
                {
                    loader?.Complete(success: false);
                    return AskNetworkBuild(request);
                }
                : null
        };
    }

    /// <summary>Refuses contradictory native switches before anything is read.</summary>
    private void CheckNativeFlags()
    {
        if (_args.Flag("from-source") && _args.Flag("prebuilt"))
            throw new CliUsageException("choose --from-source or --prebuilt, not both.");
    }

    private bool AskNetworkBuild(FrogNetworkBuildRequest request)
    {
        _out.Line(_out.Yellow(_out.Interactive ? "⚠ " : "warning: ") + request.Describe());
        _out.Line(_out.Dim("  cargo checks every crate against the checksum its Cargo.lock pins."));
        Console.Write("  Allow the download? [y/N] ");
        string? answer = Console.ReadLine();
        return answer is not null && answer.Trim().ToLowerInvariant() is "y" or "yes";
    }

    /// <summary>One line per native library the install put in place (up-to-date ones only when nothing else happened).</summary>
    private IEnumerable<string> NativeLines(FrogInstallReport report)
    {
        foreach (FrogNativeOutcome outcome in report.Natives.Where(outcome => outcome.Origin is not FrogNativeOrigin.UpToDate))
        {
            string owner = outcome.Owner == FrogNativeInstaller.ProjectOwner ? "this project" : outcome.Owner;
            string mark = outcome.Origin switch
            {
                FrogNativeOrigin.Downloaded or FrogNativeOrigin.Cached => _out.Interactive ? "↓ " : "native: ",
                FrogNativeOrigin.Shipped => _out.Interactive ? "· " : "native: ",
                _ => _out.Interactive ? "⚙ " : "native: "
            };
            yield return _out.Cyan(mark) + $"{owner} {_out.Bold(outcome.Library)} " +
                         _out.Dim($"{Path.GetFileName(outcome.Path)} — {outcome.Detail}");
        }
        foreach (string name in report.CargoGranted)
        {
            yield return _out.Yellow(_out.Interactive ? "◆ " : "cargo: ") + $"{name} builds a Rust crate with cargo: " +
                         _out.Dim("cargo runs the crate's build.rs and its dependencies' build scripts on this machine. " +
                                  "frog.lock now allows it for this package only.");
        }
    }

    /// <summary>
    /// Where a package's repackaged code comes from and under which licence, from its unpacked manifest:
    /// <c>license MIT · upstream https://… 1.2.3</c>, or null for a package that carries only its own Froglet code.
    /// </summary>
    private static string? Provenance(FrogProject project, string package)
    {
        string manifest = Path.Combine(FletPackageLayout.PackageDirectory(project.Directory, package), FletProjectManifest.DefaultFileName);
        if (!File.Exists(manifest))
            return null;
        FletPackageMetadata? metadata = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifest), manifest).Manifest?.Package;
        if (metadata is null || (!metadata.HasNativeCode && metadata.Upstreams.Count == 0))
            return null;
        List<string> parts = [$"license {metadata.License ?? "not stated"}"];
        parts.AddRange(metadata.Upstreams.Select(upstream => $"upstream {upstream.Url} {upstream.Version}"));
        if (metadata.Upstreams.Count == 0)
            parts.Add("no upstream stated");
        List<string> kinds = [];
        if (metadata.NativeLibraries.Count > 0)
            kinds.Add("prebuilt files");
        if (metadata.NativeDownloads.Count > 0)
            kinds.Add("downloaded files");
        if (metadata.NativeSources.Any(source => source.Kind == FletNativeSourceKind.C))
            kinds.Add("C/C++ sources");
        if (metadata.NativeSources.Any(source => source.Kind == FletNativeSourceKind.Cargo))
            kinds.Add("a Rust crate");
        if (kinds.Count > 0)
            parts.Add("native: " + string.Join(", ", kinds));
        return string.Join(" · ", parts);
    }

    /// <summary>The native libraries a project's programs load: what the last install put in place for this platform.</summary>
    private static IReadOnlyList<FletNativeLibrary> InstalledNativeLibraries(FrogProject? project)
    {
        if (project is null)
            return [];
        FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(project.Manifest, new Froglet.Diagnostics.DiagnosticBag());
        return FrogNativeInstaller.LoadableLibraries(project, installed);
    }

    /// <summary>
    /// The linker arguments that let a native binary find the libraries it links by path at run time: one
    /// <c>-rpath</c> per folder, for libraries whose install name is <c>@rpath/…</c> or that carry a SONAME.
    /// </summary>
    private static IEnumerable<string> RunPathArguments(IEnumerable<string> linkerArguments)
    {
        if (OperatingSystem.IsWindows())
            yield break;
        HashSet<string> folders = new(StringComparer.Ordinal);
        foreach (string argument in linkerArguments)
        {
            if (Path.IsPathRooted(argument) && File.Exists(argument) && Path.GetDirectoryName(argument) is { } folder &&
                folders.Add(folder))
                yield return "-Wl,-rpath," + folder;
        }
    }
}
