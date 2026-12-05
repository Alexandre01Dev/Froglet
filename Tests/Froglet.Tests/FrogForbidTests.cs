using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The project's <c>forbid</c> lines (DECISIONS.md, 05/12/2026, « Froglet, droits des projets et modding sûr »): every
/// refusal path — the manifest, <c>frog add</c> before download, transitive dependencies, <c>frog update</c> keeping the
/// old version, the archive check before unpacking, the compiler on the project's code and on installed packages, no
/// flag or prompt overriding a ban, and <c>frog search</c> hiding what could not be added.
/// </summary>
public sealed class FrogForbidTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-forbid-" + Guid.NewGuid().ToString("N"));

    public FrogForbidTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── the manifest ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task ForbidLinesAreReadWithTheirLine() => Run(() =>
    {
        FletProjectManifest manifest = Manifest("include std\nforbid ffi net   # no network\nforbid module std.process http\nforbid package left_pad\n");
        FletProjectForbids forbids = manifest.Forbids;
        Assert.Equal(["net", "ffi"], forbids.Capabilities);
        Assert.Equal(2, forbids.Capability("net")!.Line);
        Assert.Equal("forbid ffi net", forbids.Capability("net")!.Text);
        Assert.Equal("line 2 of froglet.fletproj ('forbid ffi net')", forbids.Capability("net")!.Origin);
        Assert.Null(forbids.Capability("fs"));
        Assert.NotNull(forbids.Module("std.process"));
        Assert.NotNull(forbids.Module("std.process.child"));
        Assert.Null(forbids.Module("std"));
        Assert.Null(forbids.Module("std.processing"));
        Assert.NotNull(forbids.Module("http"));
        Assert.Equal(4, forbids.Package("left_pad")!.Line);
        Assert.Null(forbids.Package("left"));
        Assert.Equal("left_pad", forbids.Refuses("left_pad", [])!.Name);
        Assert.Equal("net", forbids.Refuses("weather", ["fs", "net"])!.Name);
        Assert.Null(forbids.Refuses("weather", ["fs"]));

        Assert.True(Manifest("include std\n").Forbids.IsEmpty);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("forbid\n")]
    [InlineData("forbid gpu\n")]
    [InlineData("forbid net net\n")]
    [InlineData("forbid net\nforbid net\n")]
    [InlineData("forbid module\n")]
    [InlineData("forbid module 1http\n")]
    [InlineData("forbid module std..process\n")]
    [InlineData("forbid package\n")]
    [InlineData("forbid package LeftPad\n")]
    [InlineData("forbid package left-pad\n")]
    [InlineData("capabilities net\nforbid net\n")]
    [InlineData("dependency left_pad ^1.0.0\nforbid package left_pad\n")]
    [InlineData("include http\nforbid module http\n")]
    public Task MalformedOrContradictoryForbidLinesAreRefused(string lines) => Run(() =>
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("include std\n" + lines);
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1522", diagnostic.Code);
        // Reported on the forbid line, where a person (and the language server) looks.
        int forbidLine = ("include std\n" + lines).Split('\n').ToList().FindIndex(line => line.StartsWith("forbid", StringComparison.Ordinal)) + 1;
        if (lines.Contains("forbid net\nforbid net"))
            forbidLine++;
        Assert.Equal(forbidLine, diagnostic.Position.Line);
    });

    // ───────────────────────────── the installer, before anything is downloaded ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task ADependencyNeedingAForbiddenCapabilityIsRefusedBeforeDownload()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", Pure));
        string app = App("weather", forbid: "forbid net\n");
        CountingRegistry counting = new(registry);

        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, counting, adding: ["weather"]));
        Assert.Equal("weather", refused.Package);
        Assert.Equal(FletForbidKind.Capability, refused.Forbid.Kind);
        Assert.Contains("Package 'weather' needs the 'net' capability", refused.Message);
        Assert.Contains("line 2 of froglet.fletproj ('forbid net')", refused.Message);
        Assert.Contains("Only editing line 2 of froglet.fletproj lifts the ban; no option does.", refused.Hint);
        Assert.Equal(0, counting.Downloads);
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "weather")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ATransitiveDependencyIsRefusedWithItsChain()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("geo", "1.0.0", "net", Pure));
        await Publish(registry, Lib("weather", "1.0.0", null, Pure, dependencies: "dependency geo ^1.0.0\n"));
        string app = App("weather", forbid: "forbid net\n");
        CountingRegistry counting = new(registry);

        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, counting, adding: ["weather"]));
        Assert.Equal("geo", refused.Package);
        Assert.Equal(["your project", "weather ^1.0.0", "geo ^1.0.0"], refused.Chain);
        Assert.Contains("How it comes in: your project → weather ^1.0.0 → geo ^1.0.0", refused.Message);
        Assert.Equal(0, counting.Downloads);
    }

    [Theory(Timeout = Timeout)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AForbiddenPackageIsRefusedByNameDirectOrTransitive(bool direct)
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("left_pad", "1.0.0", null, Pure));
        await Publish(registry, Lib("weather", "1.0.0", null, Pure, dependencies: "dependency left_pad ^1.0.0\n"));
        string app = direct
            ? Project("app", "include std\ndependency weather ^1.0.0\nforbid package left_pad\n", ("main.flet", "print(1);\n"))
            : App("weather", forbid: "forbid package left_pad\n");
        CountingRegistry counting = new(registry);

        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, counting));
        Assert.Equal("left_pad", refused.Package);
        Assert.Equal(FletForbidKind.Package, refused.Forbid.Kind);
        Assert.Contains("Package 'left_pad' is forbidden by this project", refused.Message);
        // Refused by its name, before its index is even read.
        Assert.DoesNotContain("left_pad", counting.IndexesRead);
        Assert.Equal(0, counting.Downloads);
    }

    [Fact(Timeout = Timeout)]
    public async Task NoFlagAndNoPromptOverridesAForbid()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", Pure));
        string app = App("weather", forbid: "forbid net\n");
        bool asked = false;
        await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, registry, adding: ["weather"], allowed: ["net"],
            confirm: _ =>
            {
                asked = true;
                return true;
            }));
        Assert.False(asked);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnUpdateKeepsTheVersionThatDoesNotAddAForbiddenCapability()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", null, Pure));
        string app = App("weather", forbid: "forbid net\n");
        await Install(app, registry, adding: ["weather"]);
        await Publish(registry, Lib("weather", "1.1.0", null, Pure));
        await Publish(registry, Lib("weather", "1.2.0", "net", Pure));

        FrogInstallReport report = await Install(app, registry, update: ["weather"]);
        Assert.Equal("1.1.0", report.Lock.Find("weather")!.Version);
        FrogForbiddenVersion kept = Assert.Single(report.KeptBack);
        Assert.Equal(("weather", "1.1.0", "1.2.0", "net"), (kept.Name, kept.Kept, kept.Newer, kept.Forbid.Name));
        Assert.Contains("weather stays at 1.1.0: 1.2.0 declares 'net'", kept.Describe());

        // Every newer version adds it: the update changes nothing and says why.
        await Publish(registry, Lib("weather", "1.3.0", "net", Pure));
        FrogInstallReport again = await Install(app, registry, update: ["weather"]);
        Assert.Equal("1.1.0", again.Lock.Find("weather")!.Version);
        Assert.Empty(again.Changes);
        Assert.Equal("1.3.0", Assert.Single(again.KeptBack).Newer);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnArchiveDeclaringAForbiddenCapabilityTheIndexHidIsRefusedBeforeUnpacking()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", Pure));
        string app = App("weather", forbid: "forbid net\n");
        StrippingRegistry lying = new(registry);

        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, lying, adding: ["weather"]));
        Assert.Equal("net", refused.Forbid.Name);
        Assert.Equal(["your project", "weather 1.0.0"], refused.Chain);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "weather")));
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageNamingAForbiddenModuleIsRefusedBeforeUnpacking()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("runner", "1.0.0", "process", "include std.process as process;\n" + Pure));
        string app = App("runner", forbid: "forbid module std.process\n");

        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() => Install(app, registry, adding: ["runner"]));
        Assert.Equal(FletForbidKind.Module, refused.Forbid.Kind);
        Assert.Contains("reaches module 'std.process'", refused.Message);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "runner")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ALockHoldingAPackageForbiddenLaterIsResolvedAgain()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", null, Pure));
        await Publish(registry, Lib("weather", "1.1.0", "net", Pure));
        string app = App("weather");
        await Install(app, registry, adding: ["weather"]);
        Assert.Equal("1.1.0", InstalledVersion(app, "weather"));

        // The project now forbids net: the compiler refuses the installed package, on the forbid line …
        File.AppendAllText(Path.Combine(app, "froglet.fletproj"), "forbid net\n");
        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet")).Diagnostics);
        Assert.Equal("FLET1747", diagnostic.Code);
        Assert.EndsWith("froglet.fletproj", diagnostic.FilePath);
        Assert.Equal(3, diagnostic.Position.Line);
        Assert.Contains("Package 'weather' 1.1.0 is installed, but it declares the 'net' capability", diagnostic.Message);

        // … and frog install moves back to the version that does not need it.
        FrogInstallReport report = await Install(app, registry);
        Assert.Equal("1.0.0", report.Lock.Find("weather")!.Version);
        Assert.Equal("1.0.0", InstalledVersion(app, "weather"));
        Assert.True(Compile(Path.Combine(app, "main.flet")).IsSuccess);
    }

    // ───────────────────────────── the compiler ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("forbid net\n", "include http;\nprint(escapeHtml(\"<a>\"));\n", "reaches module 'http', which needs the 'net' capability")]
    [InlineData("forbid module http\n", "import http.{escapeHtml};\nprint(escapeHtml(\"<a>\"));\n", "reaches module 'http'")]
    [InlineData("forbid module http\n", "import http.escapeHtml;\nprint(escapeHtml(\"<a>\"));\n", "reaches module 'http'")]
    [InlineData("forbid ffi\nnative c\n", "extern \"c\" fun abs(x: Int32): Int32\nprint(1);\n", "declares native code (extern \"c\" fun abs)")]
    public Task TheProjectsOwnCodeIsHeldToItsForbidLines(string forbid, string program, string expected) => Run(() =>
    {
        string app = Project("own", "include std\n" + forbid, ("main.flet", program));
        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet")).Diagnostics, d => d.Code == "FLET1739");
        Assert.Contains("This project " + expected, diagnostic.Message);
        Assert.Contains("the project forbids it (line 2 of froglet.fletproj", diagnostic.Message);
        Assert.Contains("No command-line option overrides a 'forbid'", diagnostic.Message);
        Assert.EndsWith("main.flet", diagnostic.FilePath);
    });

    [Fact(Timeout = Timeout)]
    public async Task PackageCodeIsHeldToTheProjectsForbidLinesWhateverItsGrant()
    {
        // The package is installed while the project allows it, then the project forbids the module it uses; the lock
        // still grants net, so only the forbid line can refuse it.
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", "include http;\nexport fun shout(t: String): String { return escapeHtml(t); }\n"));
        string app = App("escaper");
        await Install(app, registry, adding: ["escaper"]);
        Assert.True(Compile(Path.Combine(app, "main.flet")).IsSuccess);

        File.AppendAllText(Path.Combine(app, "froglet.fletproj"), "forbid module http\n");
        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet")).Diagnostics);
        Assert.Equal("FLET1739", diagnostic.Code);
        Assert.Contains("Package 'escaper' 1.0.0 reaches module 'http'", diagnostic.Message);
        Assert.EndsWith("escaper.flet", diagnostic.FilePath);
    }

    [Fact(Timeout = Timeout)]
    public Task HostGeneratedCodeIsChargedWhereItIsImported() => Run(() =>
    {
        string app = Project("gen", "include std\nforbid net\n", ("main.flet", "import netwrap.{escape};\nprint(escape(\"<a>\"));\n"));
        string entry = Path.Combine(app, "main.flet");
        FletHost host = Host(new StringWriter(), builder => builder.AddGeneratedModuleProvider(new NetWrapper()));
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1739");
        Assert.Contains("reaches module 'http' through module 'netwrap', which needs the 'net' capability", diagnostic.Message);

        string byModule = Project("gen2", "include std\nforbid module http\n", ("main.flet", "import netwrap.{escape};\nprint(escape(\"<a>\"));\n"));
        string entry2 = Path.Combine(byModule, "main.flet");
        FletCompilationResult result2 = FletCompilation.Create(File.ReadAllText(entry2), entry2).Compile(host);
        Diagnostic diagnostic2 = Assert.Single(result2.Diagnostics, d => d.Code == "FLET1739");
        Assert.Contains("reaches module 'http' through module 'netwrap'", diagnostic2.Message);
    });

    [Fact(Timeout = Timeout)]
    public Task AnAllowedProgramStillCompilesAndRuns() => Run(() =>
    {
        string app = Project("fine", "include std\nforbid net fs process env ffi\nforbid module std.process\nforbid package left_pad\n",
            ("main.flet", "print(\"pure\");\n"));
        string entry = Path.Combine(app, "main.flet");
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        using FletVirtualMachine vm = new(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("pure\n", output.ToString().Replace("\r\n", "\n"));
    });

    [Fact(Timeout = Timeout)]
    public Task TheIlAndCBackendsOnlyEverSeeCodeTheGraphAccepted() => Run(() =>
    {
        // The IL and C backends compile a BytecodeModule, and the only way to get one from sources is this compilation:
        // a refused program has no module to hand them. (The web backend has its own test in Froglet.Js.Tests.)
        string app = Project("backends", "include std\nforbid net\n", ("main.flet", "include http;\nprint(escapeHtml(\"<a>\"));\n"));
        FletCompilationResult result = Compile(Path.Combine(app, "main.flet"));
        Assert.False(result.IsSuccess);
        Assert.Null(result.Module);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1739");
    });

    // ───────────────────────────── frog search ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task SearchHidesWhatTheProjectCouldNotAdd()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", Pure));
        await Publish(registry, Lib("clock", "1.0.0", null, Pure));
        await Publish(registry, Lib("clock", "2.0.0", "net", Pure));
        await Publish(registry, Lib("left_pad", "1.0.0", null, Pure));
        await Publish(registry, Lib("pure", "1.0.0", null, Pure));
        FletProjectForbids forbids = Manifest("include std\nforbid net\nforbid package left_pad\n").Forbids;

        IReadOnlyList<FrogSearchHit> hits = await registry.SearchAsync("");
        FrogSearchFilter.Result result = await FrogSearchFilter.ApplyAsync(hits, forbids, registry);
        Assert.Equal([("clock", "1.0.0"), ("pure", "1.0.0")],
            result.Shown.Select(hit => (hit.Name, hit.Version)).OrderBy(hit => hit.Name));
        Assert.Equal(["left_pad", "weather"], result.Hidden.Select(hidden => hidden.Name).Order());
        Assert.Contains("needs 'net', forbidden by line 2", result.Hidden.Single(hidden => hidden.Name == "weather").Reason);

        // A registry that does not send capabilities with its hits: the index says.
        FrogSearchHit[] bare = hits.Select(hit => hit with { Capabilities = null }).ToArray();
        FrogSearchFilter.Result fromIndex = await FrogSearchFilter.ApplyAsync(bare, forbids, registry);
        Assert.Equal(result.Shown.Select(hit => hit.Name).Order(), fromIndex.Shown.Select(hit => hit.Name).Order());
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private const string Pure = "export fun shout(text: String): String {\n    return text + \"!\";\n}\n";

    private static Task Run(Action body) => Task.Run(body);

    private static FletProjectManifest Manifest(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return result.Manifest!;
    }

    private FrogFolderRegistry Registry() => new(Path.Combine(_root, "registry"));

    private string Project(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), manifest);
        foreach ((string path, string content) in files)
            File.WriteAllText(Path.Combine(directory, path), content);
        return directory;
    }

    private string Lib(string name, string version, string? capabilities, string source, string dependencies = "") =>
        Project($"{name}-{version}", $"name {name}\nversion {version}\nfroglet 0.1\nlicense MIT\ninclude std\n" +
            (capabilities is null ? "" : $"capabilities {capabilities}\n") + dependencies, ($"{name}.flet", source));

    private string App(string dependency, string forbid = "") =>
        Project("app", $"include std\n{forbid}dependency {dependency} ^1.0.0\n",
            ("main.flet", $"import {dependency}.{{shout}};\nprint(shout(\"<hi>\"));\n"));

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(directory)).Archive, null);

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, IReadOnlyCollection<string>? update = null,
        IReadOnlyCollection<string>? adding = null, IReadOnlyCollection<string>? allowed = null,
        Func<IReadOnlyList<FrogCapabilityRequest>, bool>? confirm = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Update = update,
            Adding = adding ?? [],
            AllowedCapabilities = allowed ?? [],
            ConfirmCapabilities = confirm
        });

    private static string? InstalledVersion(string app, string package) =>
        FletProjectManifest.ParsePackageManifest(File.ReadAllText(Path.Combine(app, ".frog", "packages", package,
            "froglet.fletproj"))).Manifest?.Package.Version?.ToString();

    private static FletHost Host(TextWriter output, Action<FletHostBuilder>? configure = null)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new HttpFletModule(new FletEventLoop()))
            .AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())
            .AllowNativeLibraries();
        configure?.Invoke(builder);
        return builder.Build();
    }

    private static FletCompilationResult Compile(string entry)
    {
        FletCompilation compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry);
        return compilation.Compile(Host(new StringWriter()));
    }

    /// <summary>A registry that counts what it serves.</summary>
    private sealed class CountingRegistry(IFrogRegistry inner) : DelegatingRegistry(inner)
    {
        public int Downloads { get; private set; }

        public List<string> IndexesRead { get; } = [];

        public override Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
        {
            IndexesRead.Add(name);
            return base.GetIndexAsync(name, cancellationToken);
        }

        public override Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default)
        {
            Downloads++;
            return base.DownloadAsync(name, version, cancellationToken);
        }
    }

    /// <summary>A registry whose index says nothing of capabilities, as an older or a dishonest one may.</summary>
    private sealed class StrippingRegistry(IFrogRegistry inner) : DelegatingRegistry(inner)
    {
        public override async Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
        {
            FrogPackageIndex? index = await base.GetIndexAsync(name, cancellationToken);
            return index is null ? null : index with { Versions = index.Versions.Select(version => version with { Capabilities = null }).ToArray() };
        }
    }

    /// <summary>A host-generated module that wraps the http module.</summary>
    private sealed class NetWrapper : IFletGeneratedModuleProvider
    {
        public string ModuleName => "netwrap";

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "1");

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
            FletGeneratedModuleResult.Success("include http;\n\nexport fun escape(text: String): String {\n    return escapeHtml(text);\n}\n");
    }
}

/// <summary>A registry that passes everything to another; tests override what they watch.</summary>
internal abstract class DelegatingRegistry(IFrogRegistry inner) : IFrogRegistry
{
    public string Location => inner.Location;

    public virtual Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
        inner.GetIndexAsync(name, cancellationToken);

    public virtual Task<byte[]> DownloadAsync(string name, string version, CancellationToken cancellationToken = default) =>
        inner.DownloadAsync(name, version, cancellationToken);

    public Task<IReadOnlyList<FrogSearchHit>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
        inner.SearchAsync(query, cancellationToken);

    public Task<FrogPublishedVersion> PublishAsync(byte[] archive, string? token, CancellationToken cancellationToken = default) =>
        inner.PublishAsync(archive, token, cancellationToken);
}
