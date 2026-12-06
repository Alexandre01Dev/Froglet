using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.Packages;
using Froglet.Packages.Mods;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── build --mod (a .fletmod) ─────────────────────────────

    /// <summary>
    /// <c>frog build --mod [--strip] [--no-sign] [--key file] [-o folder]</c>: the project as a <c>.fletmod</c>
    /// (FROGLET_SPEC.md §15.9) — its code compiled against the game's API description (<c>mod api</c>), verified as
    /// the game will verify it, written as bytecode, with the files of its assets folder, signed with the author's
    /// key when there is one.
    /// </summary>
    private int BuildMod()
    {
        FrogProject project = CurrentProject("build a mod from", "Run frog build --mod inside the mod's project.");
        string manifestName = Path.GetFileName(project.ManifestPath);
        bool block = FletManifestSyntax.IsBlock(project.ManifestText);
        FrogModProject mod = FrogModProject.Parse(project.ManifestText, out IReadOnlyList<string> errors);
        if (errors.Count > 0)
            throw new FrogPackageException($"The mod settings of {manifestName} are invalid:\n  " + string.Join("\n  ", errors));
        if (project.Package.Version is not { } version)
            throw new FrogPackageException($"A mod needs a version: add {(block ? "'version = \"1.0.0\"'" : "'version 1.0.0'")} to {manifestName}.");

        FrogModApi? api = null;
        if (mod.ApiFile is { } apiFile)
        {
            string apiPath = Path.GetFullPath(Path.Combine(project.Directory, apiFile));
            if (!File.Exists(apiPath))
                throw new FrogPackageException($"The game API description '{DisplayPath(apiPath)}' does not exist.",
                    "The game exports it for mod authors (FrogModApi.Export); 'mod api <file>' names it.");
            api = FrogModApi.Read(File.ReadAllBytes(apiPath));
            if (mod.Game is { } game && !string.Equals(game, api.Game, StringComparison.Ordinal))
                throw new FrogPackageException($"'mod game {game}' and the API description, which is {api.Game}'s, disagree.");
        }

        // Only what a game gives mods: the standard library and the game's API. No files, network or processes.
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(Console.Out), exposeGlobally: true)
            .AddManifestDirectiveProvider(new FrogModProjectDirective());
        foreach (IFletModule module in api?.StubModules() ?? [])
            builder.AddModule(module);
        FletHost host = builder.Build();

        string entry = project.Manifest.Startup is { } startup
            ? Path.Combine(project.Directory, startup.FilePath)
            : Path.Combine(project.Directory, "main.flet");
        if (!File.Exists(entry))
            throw new FrogPackageException($"Nothing to build: '{DisplayPath(entry)}' does not exist.");
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!compilation.IsSuccess)
        {
            int count = PrintDiagnostics(compilation.Diagnostics);
            Fail($"Compilation failed: {FrogFormat.Count(count, "error", "errors")}", null,
                "A mod sees the standard library and the game's API only (mod api <file>).");
            return FailureExitCode;
        }
        BytecodeModule compiled = compilation.Module!;

        List<string> allowed = ["std", .. api?.Modules.Select(model => model.ModuleName) ?? []];
        IReadOnlyList<FletVerificationError> refused = FletBytecodeVerifier.Verify(compiled, host, allowed);
        if (refused.Count > 0)
        {
            foreach (FletVerificationError error in refused)
                _out.Line("  " + error);
            Fail("The game would refuse this mod", null, "frog explain FLET6011 says what the verifier checks.");
            return FailureExitCode;
        }

        bool strip = _args.Flag("strip");
        byte[] code;
        try
        {
            code = FletBytecodeFile.Write(compiled, host, new FletBytecodeWriteOptions { Strip = strip, SourceRoot = project.Directory });
        }
        catch (FletBytecodeFormatException exception)
        {
            throw new FrogPackageException(exception.Message);
        }

        Dictionary<string, byte[]> assets = new(StringComparer.Ordinal);
        string assetsFolder = Path.GetFullPath(Path.Combine(project.Directory, mod.AssetsFolder ?? "assets"));
        if (Directory.Exists(assetsFolder))
        {
            foreach (string file in Directory.EnumerateFiles(assetsFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                assets.Add(Path.GetRelativePath(assetsFolder, file).Replace('\\', '/'), File.ReadAllBytes(file));
        }
        else if (mod.AssetsFolder is not null)
        {
            throw new FrogPackageException($"'mod assets {mod.AssetsFolder}': '{DisplayPath(assetsFolder)}' is not a folder.");
        }

        FrogModManifest manifest = new()
        {
            Name = project.Package.Name ?? throw new FrogPackageException($"A mod needs a name: {(block ? "'project <name> { … }'" : "'name <name>'")} in {manifestName}."),
            Version = version.ToString(),
            Author = string.Join(", ", project.Package.Authors),
            Description = project.Package.Description ?? "",
            Game = mod.Game,
            GameApi = mod.GameApi,
            Rights = FrogModLoader.RightsOf(compiled, host),
            Stripped = strip,
            Code = new FrogModFile(FrogModArchive.CodeEntry, 0, "")
        };
        byte[]? key = SigningKey();
        byte[] archive = FrogModArchive.Create(manifest, code, assets, key);

        string folder = Path.GetFullPath(_args.Value("output") ?? Path.Combine(project.Directory, "build"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"{manifest.Name}-{manifest.Version}{FrogModArchive.Extension}");
        File.WriteAllBytes(path, archive);

        List<string> details =
        [
            DisplayPath(path) + $" ({FrogFormat.Count(archive.Length, "byte", "bytes")})",
            "code: " + FrogFormat.Count(code.Length, "byte", "bytes") + (strip ? ", stripped" : ", with its sources and debug information"),
            "assets: " + FrogFormat.Count(assets.Count, "file", "files"),
            "rights: " + (manifest.Rights.Count == 0 ? "none beyond the standard library" : string.Join(", ", manifest.Rights)),
            key is null
                ? "unsigned" + (_args.Flag("no-sign") ? "" : " (no signing key: frog key generate makes one)")
                : "signed by " + FrogSignatures.Fingerprint(FrogSignatures.PublicKeyOf(key))
        ];
        Succeed($"Built the mod {manifest.Name} {manifest.Version}", details);
        return 0;
    }
}
