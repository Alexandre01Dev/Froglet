using System.Text;
using Froglet.CodeRun;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

/// <summary>
/// The commands that go with frogpkg (DESIGN-FROGPKG.md): <c>frog doc</c> (the documentation model of a library),
/// <c>frog key</c> (the publisher's Ed25519 signing key) and <c>frog yank</c>.
/// </summary>
internal sealed partial class Cli
{
    /// <summary>Where <c>frog key generate</c> keeps the signing key: <c>FROG_SIGNING_KEY</c>, else <c>~/.frog/keys/default.ed25519</c>.</summary>
    private string SigningKeyPath() =>
        _args.Value("key") ?? Environment.GetEnvironmentVariable("FROG_SIGNING_KEY") ??
        Path.Combine(FrogPaths.Home, "keys", "default.ed25519");

    /// <summary>The signing key to publish with, or null: none exists, or <c>--no-sign</c>.</summary>
    private byte[]? SigningKey()
    {
        if (_args.Flag("no-sign"))
            return null;
        string path = SigningKeyPath();
        if (!File.Exists(path))
        {
            if (_args.Value("key") is not null)
                throw new FrogPackageException($"No signing key at {DisplayPath(path)}.", "Create one with: frog key generate");
            return null;
        }
        return FrogSignatures.ParsePrivateKey(File.ReadAllText(path));
    }

    // ───────────────────────────── frog doc ─────────────────────────────

    /// <summary>
    /// <c>frog doc [folder] [--json] [--output path]</c>: the documentation package of a library (FrogDocPackage) —
    /// what <c>frog publish</c> puts in the archive under <c>docs/</c> and the registry shows — written to a folder
    /// (<c>.frog/doc</c> by default) after the same checks the registry makes. <c>--json</c> prints its <c>api.json</c>
    /// instead: the symbols in frog-docs' common model, read from the sources by the parser (nothing compiled or run).
    /// </summary>
    private int Doc()
    {
        if (BundledDoc() is { } bundled)
            return bundled;
        string folder = _args.Positionals.FirstOrDefault() ?? Environment.CurrentDirectory;
        string? root = FrogProject.FindRoot(Path.GetFullPath(folder)) ??
            throw new FrogPackageException($"No {FletProjectManifest.DefaultFileName} in {DisplayPath(folder)} or above it.", "frog doc documents a library project.");
        if (_args.Flag("json"))
        {
            byte[] json = FrogDocModel.FromDirectory(root).ToJson();
            if (_args.Value("output") is { } output)
            {
                File.WriteAllBytes(output, json);
                _out.Line($"Wrote {DisplayPath(output)} ({FrogFormat.Bytes(json.Length)}).");
            }
            else
            {
                using Stream stdout = Console.OpenStandardOutput();
                stdout.Write(json);
            }
            return 0;
        }

        byte[] archive = FrogArchive.Pack(root, FrogDocPackage.Build(root));
        FrogDocPackage package = FrogDocPackage.FromArchive(archive)!;
        string target = Path.GetFullPath(_args.Value("output") ?? Path.Combine(root, ".frog", "doc"));
        if (Directory.Exists(target))
            Directory.Delete(target, recursive: true);
        foreach ((string path, byte[] bytes) in FrogArchive.ReadBinaryEntries(archive,
                     path => path.StartsWith(FrogDocPackage.Folder, StringComparison.Ordinal), FrogDocPackage.MaxApiBytes, FrogDocPackage.MaxTotalBytes))
        {
            string file = Path.Combine(target, path[FrogDocPackage.Folder.Length..].Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        Succeed($"Documentation package of {package.Name} {package.Version}",
        [
            "in " + DisplayPath(target),
            $"{FrogFormat.Count(package.Pages.Count, "page", "pages")} · {FrogFormat.Count(package.Modules.Count, "module", "modules")} · " +
            $"{FrogFormat.Count(package.Symbols.Count, "symbol", "symbols")} · {FrogFormat.Count(package.Examples.Count, "example", "examples")}",
            .. package.Pages.Select(page => "  " + page.Path + _out.Dim("  " + page.Title)),
            _out.Dim("frog publish puts the same under docs/ in the archive; the registry shows it on /docs/<name>/<version>/."),
        ]);
        if (package.Pages.Count == 0)
            Warn("No page: add a README.md or docs/*.md.");
        return 0;
    }

    // ───────────────────────────── runnable examples ─────────────────────────────

    /// <summary>
    /// Runs every runnable example of the package's README and docs pages (<c>```froglet run</c>, FrogRunnableExamples)
    /// against the package as it is about to be published, with the runner the registry's pages use (CodeRunner: the
    /// same workspace, instruction budget, virtual clock and absence of network, files and processes): each must give
    /// what it says (its <c>```output</c> block, <c>exit=</c>, <c>expect=</c>), and one that declares a capability
    /// must compile. Returns how many were checked; a failure throws, so nothing is published. A package the browser
    /// cannot run (capabilities, native code) has its examples shown without Run, and they are not run here either.
    /// </summary>
    private int CheckRunnableExamples(FrogProject project, FrogPublisher.FrogPackPreview preview)
    {
        IReadOnlyDictionary<string, string> pages = FrogArchive.ReadTextEntries(preview.Archive,
            path => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                    (path.StartsWith(FrogDocPackage.Folder, StringComparison.Ordinal) || !path.Contains('/')),
            _ => FrogDocPackage.MaxPageBytes, FrogDocPackage.MaxTotalBytes);
        List<FrogRunnableExample> examples = [.. pages.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => FrogRunnableExamples.Extract(pair.Key, pair.Value))];
        foreach (FrogRunnableExample elsewhere in examples.Where(example => !FrogRunnableExamples.Surfaces.Contains(example.Surface)))
        {
            Warn($"The runnable example at {elsewhere.Page}:{elsewhere.Line} asks for the surface '{elsewhere.Surface}', which does not exist " +
                 "yet: it is not checked, and is shown without Run.");
        }
        examples.RemoveAll(example => !FrogRunnableExamples.Surfaces.Contains(example.Surface));
        if (examples.Count == 0)
            return 0;

        List<FrogRunnablePackage> packages = [new(preview.Name, preview.Version, preview.Integrity, preview.Archive)];
        FrogCache cache = new(FrogPaths.Cache);
        foreach (FletLockedLibrary locked in project.ReadLock()?.Packages ?? [])
        {
            if (!cache.TryRead(locked.Integrity, out byte[] archive))
            {
                throw new FrogPackageException($"The runnable examples need {locked.Name} {locked.Version}, which is not in frog's cache.",
                    "Run frog install, then publish again.");
            }
            packages.Add(new FrogRunnablePackage(locked.Name, locked.Version, locked.Integrity, archive));
        }
        foreach (FrogRunnablePackage package in packages)
        {
            if (FrogRunnableWorkspace.WhyNotRunnable(package.Name, FrogFolderRegistry.Describe(package.Archive, out _)) is { } reason)
            {
                Warn($"{FrogFormat.Count(examples.Count, "runnable example", "runnable examples")} not checked, and shown without Run: {reason}");
                return 0;
            }
        }

        // Read as frog examples check and the docs site read them (expect=, exit=, caps=, norun on the fence), and run by
        // the runner the registry's pages use: what passes here is what a reader sees.
        HashSet<string> checkedPlaces = new(examples.Select(example => $"{example.Page}:{example.Line}"), StringComparer.Ordinal);
        List<CodeRunExampleRead> reads = [.. pages.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .SelectMany(pair => CodeRunExampleReader.ReadMarkdown(pair.Key, pair.Value))
            .Where(read => checkedPlaces.Contains(read.Origin))];
        string root = Path.Combine(Path.GetTempPath(), "frog-examples-" + Guid.NewGuid().ToString("N"));
        try
        {
            CodeRunner runner = new(root, packages);
            foreach (CodeRunExampleRead read in reads)
            {
                if (read.Example is not { } example)
                {
                    throw new FrogPackageException($"The runnable example at {read.Origin} is not valid; nothing was published:\n  {read.Error}",
                        "Fix its fence: frog help examples lists the words it takes.");
                }
                if (example.IsCommand)
                {
                    // A frog command (frog=…) runs frog itself: frog examples check runs it, publish keeps to the page's runner.
                    Warn($"The command example at {read.Origin} ({example.CommandLine}) is not checked by publish: frog examples check runs it.");
                    continue;
                }
                foreach (ExampleOutcome outcome in CheckExample(example, runner, onlyTiers: null).Where(outcome => outcome.Failed))
                {
                    throw new FrogPackageException($"The runnable example at {read.Origin} fails: {outcome.Detail}\nNothing was published.",
                        "Fix the example or its ```output block, or mark it norun on its fence.");
                }
            }
            return reads.Count(read => read.Example is not { IsCommand: true });
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    // ───────────────────────────── frog key ─────────────────────────────

    /// <summary><c>frog key generate | show | register [--label text]</c>.</summary>
    private async Task<int> Key()
    {
        string path = SigningKeyPath();
        switch (_args.Positionals.FirstOrDefault())
        {
            case "generate":
            {
                (byte[] seed, byte[] publicKey) = FrogSignatures.Generate();
                FrogSignatures.WritePrivateKey(path, seed);
                Succeed("Created a signing key",
                [
                    "private key " + DisplayPath(path) + _out.Dim(" (only you can read it; back it up, never share it)"),
                    "public key  " + _out.Bold(Convert.ToBase64String(publicKey)),
                    "key id      " + FrogSignatures.Fingerprint(publicKey),
                    _out.Dim("Register it: ") + Code("frog key register --registry <url> --token <token>") +
                    _out.Dim(", or paste the public key on your account page."),
                    _out.Dim("Once registered, the registry refuses your unsigned publishes."),
                ]);
                return 0;
            }
            case "show":
            {
                if (!File.Exists(path))
                    throw new FrogPackageException($"No signing key at {DisplayPath(path)}.", "Create one with: frog key generate");
                byte[] publicKey = FrogSignatures.PublicKeyOf(FrogSignatures.ParsePrivateKey(await File.ReadAllTextAsync(path)));
                _out.Line(Convert.ToBase64String(publicKey));
                _out.Line(_out.Dim(FrogSignatures.Fingerprint(publicKey)));
                return 0;
            }
            case "register":
            {
                if (!File.Exists(path))
                    throw new FrogPackageException($"No signing key at {DisplayPath(path)}.", "Create one with: frog key generate");
                byte[] publicKey = FrogSignatures.PublicKeyOf(FrogSignatures.ParsePrivateKey(await File.ReadAllTextAsync(path)));
                using RegistryScope scope = new(OpenRegistry(TryLoadProject()));
                if (scope.Registry is not FrogHttpRegistry http)
                    throw new FrogPackageException("Keys are registered on an HTTP registry (frogpkg).", "Pass --registry <url>.");
                await http.RegisterKeyAsync(Convert.ToBase64String(publicKey), _args.Value("label"), Token(scope.Registry));
                Succeed("Registered the signing key", [FrogSignatures.Fingerprint(publicKey), "on " + DisplayRegistry(scope.Registry)]);
                return 0;
            }
            default:
                throw new CliUsageException("expected 'frog key generate', 'frog key show' or 'frog key register'.");
        }
    }

    private FrogProject? TryLoadProject()
    {
        try
        {
            return LoadProject(Environment.CurrentDirectory);
        }
        catch (FrogPackageException)
        {
            return null;
        }
    }

    // ───────────────────────────── frog yank ─────────────────────────────

    /// <summary>
    /// <c>frog yank &lt;package&gt;@&lt;version&gt; [--undo]</c>: ranges stop picking the version; projects whose lock
    /// holds it still install it.
    /// </summary>
    private async Task<int> Yank()
    {
        string spec = _args.Positionals.FirstOrDefault() ?? throw new CliUsageException("expected 'frog yank <package>@<version>'.");
        int at = spec.IndexOf('@');
        if (at <= 0)
            throw new CliUsageException("expected 'frog yank <package>@<version>' with an exact version.");
        string name = spec[..at];
        string version = spec[(at + 1)..];
        bool undo = _args.Flag("undo");
        using RegistryScope scope = new(OpenRegistry(TryLoadProject()));
        if (scope.Registry is not FrogHttpRegistry http)
            throw new FrogPackageException("Yanking goes through an HTTP registry (frogpkg).", "Pass --registry <url>.");
        await http.YankAsync(name, version, undo, Token(scope.Registry));
        Succeed(undo ? $"Restored {name} {version}" : $"Yanked {name} {version}",
        [
            undo
                ? "Ranges may pick it again."
                : "Ranges no longer pick it. Projects whose frog.lock holds it still install it: tell them to update.",
        ]);
        return 0;
    }
}
