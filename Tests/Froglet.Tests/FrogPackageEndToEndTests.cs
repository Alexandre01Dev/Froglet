using System.IO.Compression;
using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Publish real packages to a registry, install them into a project with the installer, compile the
/// project with the ordinary compiler and run it on the VM — through a folder registry and through
/// the HTTP server.
/// </summary>
public sealed class FrogPackageEndToEndTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-e2e-" + Guid.NewGuid().ToString("N"));

    public FrogPackageEndToEndTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task PublishedPackagesInstallCompileAndRunOnTheVm()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        await PublishJson(registry, "1.0.0", "^0.1.0");

        string app = Project("meteo", """
            name meteo
            version 0.1.0
            include std
            dependency json ^1.0.0
            """, ("main.flet", """
            import json.{champ};
            import json.format.{objet};

            export String resultat = objet(champ("ville", "Lyon"));
            print(resultat);
            """));

        FrogInstallReport report = await Install(app, registry);

        Assert.Equal(["json", "texte"], report.Lock.Packages.Select(package => package.Name));
        Assert.Equal([new FrogInstallChange("json", null, "1.0.0"), new FrogInstallChange("texte", null, "0.1.0")], report.Changes);
        Assert.True(File.Exists(Path.Combine(app, "frog.lock")));
        Assert.True(File.Exists(Path.Combine(app, ".frog", "packages", "texte", "texte.flet")));

        (FletCompilationResult compilation, string output, FletVirtualMachine? vm) = CompileAndRun(Path.Combine(app, "main.flet"));
        Assert.True(compilation.IsSuccess, Format(compilation));
        Assert.Equal("{ \"ville\": [Lyon] }\n", output.Replace("\r\n", "\n"));
        Assert.True(vm!.TryGetGlobal("resultat", out FletValue value));
        Assert.Equal(FletValue.FromString("{ \"ville\": [Lyon] }"), value);
        vm.Dispose();
    }

    [Fact]
    public async Task OnlyDeclaredDependenciesAreImportable()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        await PublishJson(registry, "1.0.0", "^0.1.0");
        string app = Project("app", "include std\ndependency json ^1\n", ("main.flet", """
            import texte.{encadrer};
            print(encadrer("x"));
            """));
        await Install(app, registry);

        FletCompilationResult compilation = CompileAndRun(Path.Combine(app, "main.flet")).Compilation;

        Diagnostic diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1734", diagnostic.Code);
        Assert.Contains("frog add texte", diagnostic.Message);
    }

    [Fact]
    public async Task MissingStaleOrIncompleteInstallsAreReportedBeforeCompiling()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        string app = Project("app", "include std\ndependency texte ^0.1\n", ("main.flet", "import texte.{encadrer};\nprint(encadrer(\"x\"));\n"));
        string entry = Path.Combine(app, "main.flet");

        Assert.Equal("FLET1730", Assert.Single(CompileAndRun(entry).Compilation.Diagnostics).Code);

        await Install(app, registry);
        Assert.True(CompileAndRun(entry).Compilation.IsSuccess);

        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);
        Assert.Equal("FLET1733", Assert.Single(CompileAndRun(entry).Compilation.Diagnostics).Code);

        File.AppendAllText(Path.Combine(app, "froglet.fletproj"), "dependency json ^1\n");
        Assert.Equal("FLET1732", Assert.Single(CompileAndRun(entry).Compilation.Diagnostics).Code);
    }

    [Fact]
    public async Task InstallKeepsLockedVersionsUntilUpdateAndPrunesRemovedPackages()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        await PublishJson(registry, "1.0.0", "^0.1.0");
        string app = Project("app", "include std\ndependency json ^1\n", ("main.flet", "print(1);\n"));
        await Install(app, registry);
        byte[] firstLock = File.ReadAllBytes(Path.Combine(app, "frog.lock"));

        await PublishTexte(registry, "0.1.1");
        FrogInstallReport again = await Install(app, registry);
        Assert.Empty(again.Changes);
        Assert.False(again.Resolved);
        Assert.False(again.LockWritten);
        Assert.Equal(firstLock, File.ReadAllBytes(Path.Combine(app, "frog.lock")));

        FrogInstallReport updated = await Install(app, registry, update: ["texte"]);
        Assert.Equal([new FrogInstallChange("texte", "0.1.0", "0.1.1")], updated.Changes);
        Assert.Equal("0.1.1", ProjectVersionOf(app, "texte"));

        File.WriteAllText(Path.Combine(app, "froglet.fletproj"),
            FrogManifestEditor.RemoveDependency(File.ReadAllText(Path.Combine(app, "froglet.fletproj")), "json", out _));
        FrogInstallReport pruned = await Install(app, registry);
        Assert.Equal(2, pruned.Changes.Count(change => change.To is null));
        Assert.Empty(pruned.Lock.Packages);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "json")));
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "texte")));
    }

    [Fact]
    public async Task FrozenInstallRefusesToChangeTheLock()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        string app = Project("app", "include std\ndependency texte ^0.1\n", ("main.flet", "print(1);\n"));

        FrogPackageException failure = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, frozen: true));
        Assert.Contains("--frozen", failure.Message);
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));

        await Install(app, registry);
        Assert.Empty((await Install(app, registry, frozen: true)).Changes);
    }

    [Fact]
    public async Task TamperedArchivesAreRefused()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        string app = Project("app", "include std\ndependency texte ^0.1\n", ("main.flet", "print(1);\n"));
        await Install(app, registry);

        // Someone rewrites the published archive; a fresh machine (empty cache, no install) must notice.
        string archive = Path.Combine(_root, "registry", "packages", "texte", "0.1.0.zip");
        File.WriteAllBytes(archive, FrogArchive.Pack(Project("evil", "name texte\nversion 0.1.0\n",
            ("texte.flet", "export fun encadrer(m: String): String { return m; }\n"))));
        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);

        FrogPackageException failure = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(app, registry, cache: new FrogCache(Path.Combine(_root, "fresh-cache"))));
        Assert.Contains("empreinte", failure.Message);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "texte")));
    }

    [Fact]
    public async Task PublishedVersionsAreImmutable()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await PublishTexte(registry, "0.1.0");
        FrogPublishConflictException conflict = await Assert.ThrowsAsync<FrogPublishConflictException>(() => PublishTexte(registry, "0.1.0"));
        Assert.Contains("déjà publié", conflict.Message);
    }

    [Fact]
    public async Task TheHttpRegistryServesTheSameWorkflow()
    {
        FrogFolderRegistry storage = new(Path.Combine(_root, "served"));
        await using FrogRegistryServer server = new(storage, token: "secret");
        server.Start();
        using FrogHttpRegistry http = new(server.Address!);

        // Publishing needs the token.
        byte[] texte = FrogArchive.Pack(TexteProject("0.1.0"));
        FrogPackageException unauthorized = await Assert.ThrowsAsync<FrogPackageException>(() => http.PublishAsync(texte, null));
        Assert.Contains("Jeton", unauthorized.Message);
        FrogPublishedVersion published = await http.PublishAsync(texte, "secret");
        Assert.Equal("0.1.0", published.Version);
        Assert.Equal(FrogArchive.Integrity(texte), published.Integrity);
        await Assert.ThrowsAsync<FrogPackageException>(() => http.PublishAsync(texte, "secret"));
        await http.PublishAsync(FrogArchive.Pack(JsonProject("1.0.0", "^0.1.0")), "secret");

        FrogPackageIndex? index = await http.GetIndexAsync("json");
        Assert.Equal("^0.1.0", index!.Find("1.0.0")!.Dependencies["texte"]);
        Assert.Null(await http.GetIndexAsync("inconnu"));
        Assert.Equal("texte", Assert.Single(await http.SearchAsync("encadr")).Name);

        string app = Project("app", "include std\ndependency json ^1\n",
            ("main.flet", "import json.{champ};\nprint(champ(\"a\", \"b\"));\n"));
        await Install(app, http);

        (FletCompilationResult compilation, string output, FletVirtualMachine? vm) = CompileAndRun(Path.Combine(app, "main.flet"));
        Assert.True(compilation.IsSuccess, Format(compilation));
        Assert.Equal("\"a\": [b]\n", output.Replace("\r\n", "\n"));
        vm?.Dispose();
    }

    [Fact]
    public void ArchivesAreDeterministicAndLeaveLocalStateOut()
    {
        string package = TexteProject("0.1.0");
        Directory.CreateDirectory(Path.Combine(package, ".frog", "packages", "x"));
        File.WriteAllText(Path.Combine(package, ".frog", "packages", "x", "froglet.fletproj"), "name x\n");
        File.WriteAllText(Path.Combine(package, "frog.lock"), "{}");
        Directory.CreateDirectory(Path.Combine(package, ".git"));
        File.WriteAllText(Path.Combine(package, ".git", "HEAD"), "ref");
        Directory.CreateDirectory(Path.Combine(package, "texte"));
        File.WriteAllText(Path.Combine(package, "texte", "outils.flet"), "export fun f(): Int { return 1; }\n");

        byte[] first = FrogArchive.Pack(package);
        byte[] second = FrogArchive.Pack(package);

        Assert.Equal(first, second);
        Assert.Equal(["froglet.fletproj", "texte.flet", "texte/outils.flet"], FrogArchive.ListEntries(first));
    }

    [Fact]
    public void ExtractionRefusesPathsEscapingThePackage()
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (StreamWriter writer = new(zip.CreateEntry("froglet.fletproj").Open()))
                writer.Write("name evil\nversion 1.0.0\n");
            using (StreamWriter writer = new(zip.CreateEntry("../../outside.flet").Open()))
                writer.Write("boom");
        }
        string target = Path.Combine(_root, "target");

        Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(stream.ToArray(), target));
        Assert.False(Directory.Exists(target));
        Assert.False(File.Exists(Path.Combine(_root, "outside.flet")));
    }

    [Fact]
    public async Task PackagesWithoutTheirNamespaceModuleCannotBePublished()
    {
        string package = Project("vide", "name vide\nversion 1.0.0\n", ("autre.flet", "export fun f(): Int { return 1; }\n"));
        FrogPackageException failure = Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(package)));
        Assert.Contains("vide.flet", failure.Message);
        await Task.CompletedTask;
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private string TexteProject(string version) => Project("texte-" + version, $"""
        name texte
        version {version}
        froglet 0.1
        description Petits outils de texte
        keywords texte encadrer
        include std
        """, ("texte.flet", """
        export fun encadrer(mot: String): String {
            return "[" + mot + "]";
        }
        """));

    private string JsonProject(string version, string texteRange) => Project("json-" + version, $"""
        name json
        version {version}
        froglet 0.1
        include std
        dependency texte {texteRange}
        """, ("json.flet", """
        import texte.{encadrer};

        export fun champ(nom: String, valeur: String): String {
            return "\"" + nom + "\": " + encadrer(valeur);
        }
        """), ("json/format.flet", """
        export fun objet(contenu: String): String {
            return "{ " + contenu + " }";
        }
        """));

    private async Task PublishTexte(IFrogRegistry registry, string version) =>
        await registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(TexteProject(version))).Archive, null);

    private async Task PublishJson(IFrogRegistry registry, string version, string texteRange) =>
        await registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(JsonProject(version, texteRange))).Archive, null);

    private string Project(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), manifest + "\n");
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return directory;
    }

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, IReadOnlyCollection<string>? update = null,
        bool frozen = false, FrogCache? cache = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = cache ?? new FrogCache(Path.Combine(_root, "cache")),
            Update = update,
            Frozen = frozen
        });

    private static string? ProjectVersionOf(string app, string package) =>
        FletProjectManifest.ParsePackageManifest(File.ReadAllText(
            Path.Combine(app, ".frog", "packages", package, "froglet.fletproj"))).Manifest?.Package.Version?.ToString();

    private static (FletCompilationResult Compilation, string Output, FletVirtualMachine? Vm) CompileAndRun(string entry)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!compilation.IsSuccess)
            return (compilation, "", null);
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return (compilation, output.ToString(), vm);
    }

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
