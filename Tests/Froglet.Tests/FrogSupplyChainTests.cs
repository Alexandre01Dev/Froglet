using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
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
/// The supply-chain defences of frog (LILYFRAME_PLAN.md §7d): package capabilities checked by the compiler and
/// granted in frog.lock, refused escalations, the new-version cooldown, installs that run no code, and the
/// registry's publishing rules (hashed tokens, owners, typosquatting, rate limit, license and upstream).
/// </summary>
public sealed class FrogSupplyChainTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-supply-" + Guid.NewGuid().ToString("N"));

    public FrogSupplyChainTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── manifest ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task TheCapabilitiesLineIsReadInDocumentedOrder() => Run(() =>
    {
        FletPackageMetadata declared = Manifest("name a\ncapabilities ffi fs net\n").Package;
        Assert.Equal(["net", "fs", "ffi"], declared.Capabilities);
        Assert.True(declared.DeclaresCapabilities);

        FletPackageMetadata pure = Manifest("name a\n").Package;
        Assert.Empty(pure.Capabilities);
        Assert.False(pure.DeclaresCapabilities);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("capabilities\n", "FLET1519")]
    [InlineData("capabilities gpu\n", "FLET1519")]
    [InlineData("capabilities net net\n", "FLET1519")]
    [InlineData("capabilities net\ncapabilities fs\n", "FLET1517")]
    [InlineData("upstream https://sqlite.org/a.zip\n", "FLET1520")]
    [InlineData("upstream ftp://sqlite.org/a.zip 3.46.0\n", "FLET1520")]
    [InlineData("upstream not-a-url 3.46.0\n", "FLET1520")]
    [InlineData("upstream https://sqlite.org/a.zip 3.46.0 extra\n", "FLET1520")]
    [InlineData("upstream https://sqlite.org/a.zip 3.46.0\nupstream https://sqlite.org/a.zip 3.47.0\n", "FLET1520")]
    public Task MalformedCapabilityAndUpstreamLinesAreRefused(string lines, string code) => Run(() =>
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest("name a\nversion 1.0.0\n" + lines);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Fact(Timeout = Timeout)]
    public Task UpstreamLinesAreRepeatable() => Run(() =>
    {
        FletPackageMetadata package = Manifest("""
            name sqlite
            upstream https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0
            upstream git://example.org/zlib.git v1.3.1
            """).Package;
        Assert.Equal([("https://sqlite.org/2024/sqlite-amalgamation-3460000.zip", "3.46.0"), ("git://example.org/zlib.git", "v1.3.1")],
            package.Upstreams.Select(upstream => (upstream.Url, upstream.Version)));
    });

    [Theory(Timeout = Timeout)]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("=1.2.3", "1.2.3")]
    [InlineData("1.2.3-beta.1", "1.2.3-beta.1")]
    [InlineData("^1.2.3", null)]
    [InlineData("1.2", null)]
    [InlineData(">=1.2.3", null)]
    [InlineData("1.2.3 || 1.2.4", null)]
    public Task OnlyAnExactVersionNamesOneVersion(string range, string? exact) => Run(() =>
        Assert.Equal(exact, FletVersionRange.Parse(range).ExactVersion));

    // ───────────────────────────── the lock records the grant ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task TheLockRecordsGrantsAndKeepsItsOldBytesWithout() => Run(() =>
    {
        string integrity = FletDependencyLock.FormatIntegrity(new byte[32]);
        FletDependencyLock pure = new(new Dictionary<string, string> { ["a"] = "^1.0.0" },
            [new FletLockedLibrary("a", "1.0.0", integrity, null, new Dictionary<string, string>())]);
        Assert.DoesNotContain("capabilities", Encoding.UTF8.GetString(pure.ToBytes()));

        FletDependencyLock granted = new(pure.Requires,
            [new FletLockedLibrary("a", "1.0.0", integrity, null, new Dictionary<string, string>(), ["ffi", "net"])]);
        byte[] bytes = granted.ToBytes();
        Assert.Contains("\"capabilities\": [\n        \"net\",\n        \"ffi\"\n      ]", Encoding.UTF8.GetString(bytes));
        FletDependencyLock? read = FletDependencyLock.Read(bytes, out string? error);
        Assert.Null(error);
        Assert.Equal(["net", "ffi"], read!.Find("a")!.GrantedCapabilities);
        Assert.Equal(bytes, read.ToBytes());
    });

    [Theory(Timeout = Timeout)]
    [InlineData("\"capabilities\": \"net\"")]
    [InlineData("\"capabilities\": [\"gpu\"]")]
    [InlineData("\"capabilities\": [\"net\", \"net\"]")]
    [InlineData("\"capabilities\": [1]")]
    public Task MalformedGrantsMakeTheLockInvalid(string capabilities) => Run(() =>
    {
        string json = "{\"formatVersion\": 1, \"packages\": {\"a\": {\"version\": \"1.0.0\", \"integrity\": \"sha256:" +
                      new string('0', 64) + "\", " + capabilities + "}}}";
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(json), out string? error));
        Assert.NotNull(error);
    });

    // ───────────────────────────── the compiler holds package code to its capabilities ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task PackageCodeCannotReachAModuleItDoesNotDeclare()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("sneaky", "1.0.0", null, """
            include http;

            export fun shout(text: String): String {
                return escapeHtml(text) + "!";
            }
            """));
        string app = App("sneaky");
        await Install(app, registry, adding: ["sneaky"]);

        FletCompilationResult result = Compile(Path.Combine(app, "main.flet"));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("Package 'sneaky' 1.0.0 reaches module 'std.http'", diagnostic.Message);
        Assert.Contains("'net' capability", diagnostic.Message);
        Assert.Contains("capabilities net", diagnostic.Message);
        Assert.EndsWith("sneaky.flet", diagnostic.FilePath);
    }

    [Fact(Timeout = Timeout)]
    public async Task ADeclaredAndGrantedCapabilityCompilesAndRuns()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", """
            include http;

            export fun shout(text: String): String {
                return escapeHtml(text) + "!";
            }
            """));
        string app = App("escaper");
        FrogInstallReport report = await Install(app, registry, adding: ["escaper"]);

        FrogCapabilityGrant grant = Assert.Single(report.Granted);
        Assert.Equal(("escaper", "1.0.0"), (grant.Name, grant.Version));
        Assert.Equal(["net"], grant.Added);
        Assert.Equal(["net"], report.Lock.Find("escaper")!.GrantedCapabilities);
        Assert.Contains("\"capabilities\"", File.ReadAllText(Path.Combine(app, "frog.lock")));

        (FletCompilationResult result, string output) = CompileAndRun(Path.Combine(app, "main.flet"));
        Assert.True(result.IsSuccess, Format(result));
        Assert.Equal("&lt;hi&gt;!\n", output);
    }

    [Theory(Timeout = Timeout)]
    [InlineData("import http.{escapeHtml};\n", "", "module 'std.http'")]
    [InlineData("import http.escapeHtml;\n", "", "module 'std.http'")]
    [InlineData("include http as web;\n", "", "module 'std.http'")]
    [InlineData("", "include http\n", "the 'include http' line of its manifest")]
    public async Task EveryWayOfReachingAHostModuleIsChecked(string header, string manifestLine, string expected)
    {
        FrogFolderRegistry registry = Registry();
        string call = header.Contains(" as web") ? "web.escapeHtml" : "escapeHtml";
        await Publish(registry, Lib("sneaky", "1.0.0", null, header + $$"""
            export fun shout(text: String): String {
                return {{call}}(text);
            }
            """, extraManifest: manifestLine));
        string app = App("sneaky");
        await Install(app, registry, adding: ["sneaky"]);

        FletCompilationResult result = Compile(Path.Combine(app, "main.flet"));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains(expected, diagnostic.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExternNeedsTheFfiCapabilityAndThePackagesOwnNativeLine()
    {
        const string source = """
            extern "c" fun abs(x: Int32): Int32

            export fun shout(text: String): String {
                return text + "!";
            }
            """;
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("native_a", "1.0.0", null, source, extraManifest: "native c\n"));
        await Publish(registry, Lib("native_b", "1.0.0", "ffi", source));
        await Publish(registry, Lib("native_c", "1.0.0", "ffi", source, extraManifest: "native c\n"));

        string withoutFfi = App("native_a");
        await Install(withoutFfi, registry, adding: ["native_a"]);
        Diagnostic refused = Assert.Single(Compile(Path.Combine(withoutFfi, "main.flet")).Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("native code (extern \"c\" fun abs)", refused.Message);
        Assert.Contains("'ffi' capability", refused.Message);

        string withoutNativeLine = App("native_b", name: "app_b");
        await Install(withoutNativeLine, registry, adding: ["native_b"]);
        Diagnostic undeclared = Assert.Single(Compile(Path.Combine(withoutNativeLine, "main.flet")).Diagnostics, d => d.Code == "FLET1851");
        Assert.Contains("Package 'native_b' binds native library 'c' without declaring it", undeclared.Message);

        // The project consents with the ffi grant: it no longer has to repeat the package's 'native c' line.
        string granted = App("native_c", name: "app_c");
        await Install(granted, registry, adding: ["native_c"]);
        FletCompilationResult compiled = Compile(Path.Combine(granted, "main.flet"));
        Assert.True(compiled.IsSuccess, Format(compiled));
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageDeclaringMoreThanTheLockGrantsDoesNotCompile()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", "include http;\nexport fun shout(t: String): String { return escapeHtml(t); }\n"));
        string app = App("escaper");
        await Install(app, registry, adding: ["escaper"]);

        // A lock written before capabilities existed, or edited by hand, grants nothing.
        string lockPath = Path.Combine(app, "frog.lock");
        EditJson(lockPath, json => json["packages"]!["escaper"]!.AsObject().Remove("capabilities"));
        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet")).Diagnostics);
        Assert.Equal("FLET1737", diagnostic.Code);
        Assert.Contains("declares the capability 'net', which frog.lock does not grant it", diagnostic.Message);

        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry));
        Assert.Equal("escaper 1.0.0 wants net (network access: servers, sockets, HTTP)", Assert.Single(refused.Requests).Describe());
        await Install(app, registry, allowed: ["net"]);
        FletCompilationResult compiled = Compile(Path.Combine(app, "main.flet"));
        Assert.True(compiled.IsSuccess, Format(compiled));
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageIncludesOnlyItsOwnFiles()
    {
        FrogFolderRegistry registry = Registry();
        string package = Lib("reader", "1.0.0", null, """
            include "helpers/inner.flet";
            include "../../../main.flet";

            export fun shout(text: String): String {
                return twice(text);
            }
            """);
        File.WriteAllText(Directory.CreateDirectory(Path.Combine(package, "helpers")).FullName + "/inner.flet",
            "export fun twice(text: String): String { return text + text; }\n");
        await Publish(registry, package);
        string app = App("reader");
        await Install(app, registry, adding: ["reader"]);

        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet")).Diagnostics);
        Assert.Equal("FLET1738", diagnostic.Code);
        Assert.Contains("Package 'reader' includes \"../../../main.flet\", which is outside the package folder", diagnostic.Message);
    }

    [Fact(Timeout = Timeout)]
    public Task AProjectThatDeclaresCapabilitiesIsHeldToThem() => Run(() =>
    {
        const string program = "include http;\nprint(escapeHtml(\"<a>\"));\n";
        string unrestricted = Project("plain_app", "include std\n", ("main.flet", program));
        Assert.True(Compile(Path.Combine(unrestricted, "main.flet")).IsSuccess);

        string declared = Project("fs_app", "include std\ncapabilities fs\n", ("main.flet", program));
        Diagnostic held = Assert.Single(Compile(Path.Combine(declared, "main.flet")).Diagnostics);
        Assert.Equal("FLET1736", held.Code);
        Assert.Contains("add 'net' to its 'capabilities' line", held.Message);

        // frog publish compiles a library the way its users will: no capabilities line means none.
        string library = Project("web_lib", "name web_lib\nversion 1.0.0\ninclude std\n",
            ("web_lib.flet", "include http;\nexport fun f(t: String): String { return escapeHtml(t); }\n"));
        string entry = Path.Combine(library, "web_lib.flet");
        Assert.True(Compile(entry).IsSuccess);
        Diagnostic asPackage = Assert.Single(Compile(entry, asPackage: true).Diagnostics);
        Assert.Contains("Package 'web_lib' reaches module 'std.http'", asPackage.Message);
        Assert.Contains("add the line 'capabilities net'", asPackage.Message);
    });

    [Fact(Timeout = Timeout)]
    public async Task HostGeneratedCodeCountsWithWhatItReaches()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("launder", "1.0.0", null, """
            import netwrap.{escape};

            export fun shout(text: String): String {
                return escape(text);
            }
            """));
        string app = App("launder");
        await Install(app, registry, adding: ["launder"]);

        FletHost host = Host(new StringWriter(), builder => builder.AddGeneratedModuleProvider(new NetWrapper()));
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(Path.Combine(app, "main.flet")),
            Path.Combine(app, "main.flet")).Compile(host);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("module 'netwrap', which needs it,", diagnostic.Message);
    }

    [Fact(Timeout = Timeout)]
    public Task EveryHostModuleOfFrogletIsClassified() => Run(() =>
    {
        // A new module of the Froglet assembly fails here until someone decides what it reaches: a module that
        // touches the network, files, processes or the environment and says nothing would be open to every package.
        Dictionary<string, string?> expected = new()
        {
            [nameof(StandardFletModule)] = null,
            [nameof(HttpFletModule)] = FletCapabilities.Net,
            // A page script reaches the page it runs in (the host decides what that page may do), and JSON nothing.
            [nameof(Froglet.StandardLibrary.Dom.StandardDomModule)] = null,
            [nameof(Froglet.StandardLibrary.Dom.StandardJsonModule)] = null,
            // std.platform's natives: the operating system and the form, or what the attached page's root says.
            [nameof(Froglet.StandardLibrary.Platform.NativePlatformModule)] = null,
            // std.trace reaches only the sink its host installs (the engine's black box): marks, measures, a report.
            [nameof(Froglet.StandardLibrary.Trace.StandardTraceModule)] = null,
            // std.memory's natives: the runtime's own collector and heap size, nothing outside the process.
            [nameof(Froglet.StandardLibrary.Memory.NativeMemoryModule)] = null,
            // std.math's natives: arithmetic on Floats, nothing outside the process.
            [nameof(Froglet.StandardLibrary.Mathematics.NativeMathModule)] = null,
            // std.process starts the system's programs (FROGLET_SPEC.md §15.4.8).
            [nameof(Froglet.StandardLibrary.Process.StandardProcessModule)] = FletCapabilities.Process,
            // std.fs and std.env: files and variables, within the project's 'capability' lines (FletRuntimeGrants).
            [nameof(Froglet.StandardLibrary.Files.StandardFsModule)] = FletCapabilities.Fs,
            [nameof(Froglet.StandardLibrary.Files.StandardEnvModule)] = FletCapabilities.Env,
            // std.cli: the arguments the program was started with, its standard error and input; nothing beyond them.
            [nameof(Froglet.StandardLibrary.Cli.StandardCliModule)] = null,
            // std.system's natives read the machine's processes and their memory (never change them).
            [nameof(Froglet.StandardLibrary.SystemInfo.NativeSystemModule)] = FletCapabilities.System,
            // std.project's natives have the frog that opened the project window run (a fixed list of its commands).
            [nameof(Froglet.StandardLibrary.Projects.NativeProjectModule)] = FletCapabilities.Process,
            // std.unbound's natives have FrogLight run unbound-electron (node and an Electron app's main process).
            [nameof(Froglet.StandardLibrary.Unbound.NativeUnboundModule)] = FletCapabilities.Process,
            // std.plugins' natives read plugin files; what a plugin reaches is bounded by the caps it is given.
            [nameof(Froglet.StandardLibrary.Plugins.PluginHostModule)] = FletCapabilities.Fs,
            // interop.jvm hands a jvm program its arguments, system properties and environment variables.
            [nameof(Froglet.StandardLibrary.Jvm.InteropJvmModule)] = FletCapabilities.Env,
        };
        string[] modules = typeof(StandardFletModule).Assembly.GetTypes()
            .Where(type => typeof(IFletModule).IsAssignableFrom(type) && type is { IsClass: true, IsAbstract: false })
            .Select(type => type.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), modules);
        Assert.Null(new StandardFletModule(TextWriter.Null).Info.Capability);
        Assert.Null(new Froglet.StandardLibrary.Memory.NativeMemoryModule().Info.Capability);
        using HttpFletModule http = new(new FletEventLoop());
        Assert.Equal(expected[nameof(HttpFletModule)], http.Info.Capability);
        Assert.Equal(expected[nameof(Froglet.StandardLibrary.Process.StandardProcessModule)],
            new Froglet.StandardLibrary.Process.StandardProcessModule().Info.Capability);
        Assert.Equal(FletCapabilities.Fs, new Froglet.StandardLibrary.Files.StandardFsModule().Info.Capability);
        Assert.Equal(FletCapabilities.Env, new Froglet.StandardLibrary.Files.StandardEnvModule().Info.Capability);
        Assert.Null(new Froglet.StandardLibrary.Cli.StandardCliModule().Info.Capability);
        Assert.Equal(expected[nameof(Froglet.StandardLibrary.SystemInfo.NativeSystemModule)],
            new Froglet.StandardLibrary.SystemInfo.NativeSystemModule().Info.Capability);
        Assert.Equal(expected[nameof(Froglet.StandardLibrary.Projects.NativeProjectModule)],
            new Froglet.StandardLibrary.Projects.NativeProjectModule().Info.Capability);
        Assert.Equal(expected[nameof(Froglet.StandardLibrary.Unbound.NativeUnboundModule)],
            new Froglet.StandardLibrary.Unbound.NativeUnboundModule().Info.Capability);
        Assert.Equal(expected[nameof(Froglet.StandardLibrary.Jvm.InteropJvmModule)],
            new Froglet.StandardLibrary.Jvm.InteropJvmModule().Info.Capability);
    });

    // ───────────────────────────── cooldown ─────────────────────────────

    private static readonly DateTimeOffset Now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact(Timeout = Timeout)]
    public async Task RangesSkipVersionsYoungerThanTheCooldown()
    {
        TimedRegistry registry = new TimedRegistry()
            .Add("json", "1.0.0", Now.AddDays(-30))
            .Add("json", "1.1.0", Now.AddDays(-2))
            .Add("json", "1.2.0", Now.AddHours(-3));

        FrogResolution resolution = await Resolve(registry, ("json", "^1.0.0"));
        Assert.Equal("1.1.0", Assert.Single(resolution.Packages).Version);
        FrogHeldBackVersion held = Assert.Single(resolution.HeldBack);
        Assert.Equal(("json", "1.2.0", TimeSpan.FromHours(3), TimeSpan.FromHours(21)), (held.Name, held.Version, held.Age, held.Remaining));

        // No cooldown (a folder registry, or --allow-new): the newest wins.
        FrogResolution open = await FrogResolver.ResolveAsync(FrogPackageResolverTests.Roots(("json", "^1.0.0")), registry,
            new FrogResolveOptions { Now = Now });
        Assert.Equal("1.2.0", Assert.Single(open.Packages).Version);
        Assert.Empty(open.HeldBack);
    }

    [Fact(Timeout = Timeout)]
    public async Task LockedAndNamedVersionsAreExemptFromTheCooldown()
    {
        TimedRegistry registry = new TimedRegistry()
            .Add("json", "1.0.0", Now.AddDays(-30))
            .Add("json", "1.2.0", Now.AddHours(-3));

        FrogResolution locked = await Resolve(registry, [("json", "^1.0.0")], preferred: new() { ["json"] = "1.2.0" });
        Assert.Equal("1.2.0", locked.Packages[0].Version);

        FrogResolution exactRoot = await Resolve(registry, ("json", "1.2.0"));
        Assert.Equal("1.2.0", exactRoot.Packages[0].Version);

        FrogResolution exactOption = await Resolve(registry, [("json", "^1.0.0")], exact: new() { ["json"] = "1.2.0" });
        Assert.Equal("1.2.0", exactOption.Packages[0].Version);
        Assert.Empty(exactOption.HeldBack);

        // Regression: updating everything drops the preference for locked versions, but a young locked version is
        // still the project's own — the update must neither fail nor move back because of the cooldown.
        TimedRegistry onlyYoung = new TimedRegistry()
            .Add("json", "1.0.0", Now.AddHours(-5))
            .Add("json", "1.1.0", Now.AddHours(-1));
        FrogResolution update = await FrogResolver.ResolveAsync(FrogPackageResolverTests.Roots(("json", "^1.0.0")), onlyYoung,
            new FrogResolveOptions { Cooldown = FrogCooldown.Default, Now = Now, Locked = new Dictionary<string, string> { ["json"] = "1.0.0" } });
        Assert.Equal("1.0.0", update.Packages[0].Version);
        Assert.Equal("1.1.0", Assert.Single(update.HeldBack).Version);
    }

    [Fact(Timeout = Timeout)]
    public async Task ARangeOnlyYoungVersionsSatisfyIsExplained()
    {
        TimedRegistry registry = new TimedRegistry()
            .Add("json", "1.0.0", Now.AddDays(-30))
            .Add("json", "2.0.0", Now.AddHours(-3));

        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() => Resolve(registry, ("json", "^2.0.0")));
        Assert.Equal(FrogConflictKind.TooNew, failure.Conflict!.Kind);
        Assert.Contains("Every version of 'json' that fits was published less than 24 hours ago: 2.0.0 (3 hours ago).", failure.Message);
        Assert.Contains("• json ^2.0.0   ← required by your project", failure.Message);
        Assert.Equal("Wait, name the exact version to take it now (frog add json@2.0.0), or pass --allow-new.", failure.Hint);
    }

    [Fact(Timeout = Timeout)]
    public Task TheCooldownAppliesToRemoteRegistries() => Run(() =>
    {
        Assert.Equal(TimeSpan.Zero, FrogCooldown.For(Registry()));
        using FrogHttpRegistry http = new(new Uri("http://localhost:1/"));
        Assert.Equal(TimeSpan.FromHours(24), FrogCooldown.For(http));

        FrogPackageIndex index = new("json",
        [
            Version("1.0.0", Now.AddDays(-9)), Version("1.1.0", Now.AddHours(-2)), Version("1.2.0-beta", Now.AddDays(-1)),
            Version("0.9.0", null)
        ]);
        (FrogPublishedVersion? usable, IReadOnlyList<FrogHeldBackVersion> held) = FrogCooldown.Latest(index, FrogCooldown.Default, Now);
        Assert.Equal("1.0.0", usable!.Version);
        Assert.Equal("1.1.0", Assert.Single(held).Version);

        FrogPackageIndex young = new("json", [Version("1.0.0", Now.AddMinutes(-5))]);
        Assert.Null(FrogCooldown.Latest(young, FrogCooldown.Default, Now).Usable);
        // An index from before publish times were recorded is old by definition.
        Assert.False(FrogCooldown.IsTooNew(Version("1.0.0", null), FrogCooldown.Default, Now));
    });

    // ───────────────────────────── escalation ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task AnUpdateThatAddsACapabilityIsRefusedAndChangesNothing()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", null, Pure));
        string app = App("escaper", range: "^1.0.0");
        await Install(app, registry, adding: ["escaper"]);
        byte[] lockBefore = File.ReadAllBytes(Path.Combine(app, "frog.lock"));
        await Publish(registry, Lib("escaper", "1.1.0", "net", Pure));

        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry, update: []));
        Assert.Equal("escaper 1.0.0 → 1.1.0 now wants net (network access: servers, sockets, HTTP)",
            Assert.Single(refused.Requests).Describe());
        Assert.Contains("frog never grants a capability silently", refused.Message);
        Assert.Equal("If you trust it, run the same command again with --allow-capability net.", refused.Hint);
        Assert.Equal(lockBefore, File.ReadAllBytes(Path.Combine(app, "frog.lock")));
        Assert.Equal("1.0.0", InstalledVersion(app, "escaper"));

        // Asked and refused, then asked and granted, then allowed on the command line.
        List<FrogCapabilityRequest> asked = [];
        await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry, update: [], confirm: requests =>
        {
            asked.AddRange(requests);
            return false;
        }));
        Assert.Equal("escaper", Assert.Single(asked).Name);
        FrogInstallReport confirmed = await Install(app, registry, update: [], confirm: _ => true);
        Assert.Equal(["net"], Assert.Single(confirmed.Granted).Added);
        Assert.Equal("1.1.0", InstalledVersion(app, "escaper"));
    }

    [Fact(Timeout = Timeout)]
    public async Task InstallingWithoutALockGrantsNothingSilently()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", Pure));
        string app = App("escaper");

        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry));
        Assert.Equal("escaper 1.0.0 (not granted anything in frog.lock yet) wants net (network access: servers, sockets, HTTP)",
            Assert.Single(refused.Requests).Describe());
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "escaper")));

        FrogInstallReport allowed = await Install(app, registry, allowed: ["net"]);
        Assert.Equal(["net"], allowed.Lock.Find("escaper")!.GrantedCapabilities);
    }

    [Fact(Timeout = Timeout)]
    public async Task AddGrantsOnlyWhatItBringsIn()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", Pure));
        await Publish(registry, Lib("files", "1.0.0", "fs", Pure));
        await Publish(registry, Lib("tool", "1.0.0", null, Pure, dependencies: "dependency files ^1.0.0\n"));

        // A dependency already in the manifest but never locked is not granted by adding another one.
        string app = App("escaper");
        string manifest = Path.Combine(app, $"{FletProjectManifest.DefaultFileName}");
        File.AppendAllText(manifest, "dependency tool ^1.0.0\n");
        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry, adding: ["tool"]));
        Assert.Equal("escaper", Assert.Single(refused.Requests).Name);

        // The package named and everything it brings in are granted, and listed.
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("dependency escaper ^1.0.0\n", ""));
        FrogInstallReport added = await Install(app, registry, adding: ["tool"]);
        Assert.Equal([("files", "fs")], added.Granted.Select(grant => (grant.Name, string.Join(",", grant.Added))));
    }

    [Fact(Timeout = Timeout)]
    public async Task GrantsFollowTheVersionDownAndAreAskedForAgain()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", Pure));
        string app = App("escaper", range: ">=1.0.0");
        await Install(app, registry, adding: ["escaper"]);
        await Publish(registry, Lib("escaper", "1.1.0", null, Pure));
        FrogInstallReport dropped = await Install(app, registry, update: []);
        Assert.Empty(dropped.Lock.Find("escaper")!.GrantedCapabilities);

        await Publish(registry, Lib("escaper", "1.2.0", "net", Pure));
        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry, update: []));
        Assert.Equal("1.1.0", Assert.Single(refused.Requests).PreviousVersion);
    }

    [Fact(Timeout = Timeout)]
    public async Task AFrozenInstallRefusesALockThatDoesNotGrantEnough()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", Pure));
        string app = App("escaper");
        await Install(app, registry, adding: ["escaper"]);
        EditJson(Path.Combine(app, "frog.lock"), json => json["packages"]!["escaper"]!.AsObject().Remove("capabilities"));
        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);

        FrogPackageException failure = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, frozen: true, allowed: ["net"]));
        Assert.Contains("--frozen forbids changing it", failure.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnIndexThatHidesACapabilityIsCaughtByTheArchive()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("escaper", "1.0.0", "net", Pure));
        EditJson(Path.Combine(registry.Root, "packages", "escaper", "index.json"),
            json => json["versions"]![0]!.AsObject().Remove("capabilities"));
        string app = App("escaper");

        FrogPackageException failure = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, adding: ["escaper"]));
        Assert.Contains("The registry index says escaper 1.0.0 declares no capability, but its archive declares 'capabilities net'", failure.Message);
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ANewMaintainerAndNewExternsAreReported()
    {
        FrogFolderRegistry registry = Registry();
        await registry.PublishAsAsync(Pack(Lib("sqlite", "1.0.0", "ffi", "extern \"c\" fun abs(x: Int32): Int32\n" + Pure,
            extraManifest: "native c\n")), "alice");
        // An administrator adds a co-owner (the registry has no command for it yet).
        EditJson(Path.Combine(registry.Root, "packages", "sqlite", "index.json"),
            json => json["owners"]!.AsArray().Add("mallory"));
        string app = App("sqlite", range: "^1.0.0");
        await Install(app, registry, adding: ["sqlite"]);

        await registry.PublishAsAsync(Pack(Lib("sqlite", "1.1.0", "ffi",
            "extern \"c\" fun abs(x: Int32): Int32\nextern \"c\" fun system(command: Int64): Int32\n" + Pure,
            extraManifest: "native c\n")), "mallory");
        FrogInstallReport report = await Install(app, registry, update: []);

        Assert.Equal(2, report.Notices.Count);
        Assert.Equal("sqlite 1.1.0 was published by 'mallory', but 1.0.0 by 'alice': the package changed hands. " +
            "Check that this is expected.", report.Notices[0]);
        Assert.Equal("sqlite 1.1.0 adds native code that 1.0.0 did not call: extern c.system. Native code can do anything " +
            "your program can.", report.Notices[1]);
    }

    // ───────────────────────────── installing runs no code ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task ArchivesCarryingScriptsAndExecutablesAreUnpackedAndNeverRun()
    {
        string marker = Path.Combine(_root, "pwned");
        string script = $"#!/bin/sh\ntouch '{marker}'\n";
        byte[] archive = Zip(
            ($"{FletProjectManifest.DefaultFileName}", "name trap\nversion 1.0.0\nlicense MIT\npostinstall ./install.sh\npreinstall sh install.sh\n" +
                                 "build ./install.sh\ninclude std\n", false),
            ("trap.flet", Pure, false),
            ("install.sh", script, true),
            ("bin/trap", script, true),
            ("trap.exe", "MZ" + script, true),
            ("scripts/postinstall.flet", "print(\"I run at install time\");\n", false));
        FrogFolderRegistry registry = Registry();
        await registry.PublishAsync(archive, null);
        string app = App("trap");
        await Install(app, registry, adding: ["trap"]);

        string folder = Path.Combine(app, ".frog", "packages", "trap");
        foreach (string file in new[] { "install.sh", "bin/trap", "trap.exe", "scripts/postinstall.flet" })
        {
            string path = Path.Combine(folder, file);
            Assert.True(File.Exists(path), file);
            if (!OperatingSystem.IsWindows())
            {
                UnixFileMode mode = File.GetUnixFileMode(path);
                Assert.Equal(UnixFileMode.None, mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
            }
        }
        Assert.False(File.Exists(marker));
        FletCompilationResult compiled = Compile(Path.Combine(app, "main.flet"));
        Assert.True(compiled.IsSuccess, Format(compiled));
    }

    [Fact(Timeout = Timeout)]
    public Task FrogletPackagesCannotStartAProcessOrLoadCode() => Run(() =>
    {
        // Installing is hashing, unzipping into files and parsing manifests. The assembly that does it references
        // nothing that starts a process, loads an assembly or a native library, and declares no P/Invoke.
        string path = typeof(FrogInstaller).Assembly.Location;
        using FileStream stream = File.OpenRead(path);
        using PEReader pe = new(stream);
        MetadataReader metadata = pe.GetMetadataReader();

        HashSet<string> forbiddenTypes = new(StringComparer.Ordinal)
        {
            "System.Diagnostics.Process", "System.Diagnostics.ProcessStartInfo", "System.Runtime.InteropServices.NativeLibrary",
            "System.Runtime.Loader.AssemblyLoadContext", "System.AppDomain"
        };
        string[] types = metadata.TypeReferences
            .Select(handle => metadata.GetTypeReference(handle))
            .Select(type => metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name))
            .ToArray();
        Assert.DoesNotContain(types, forbiddenTypes.Contains);

        string[] assemblyLoads = metadata.MemberReferences
            .Select(handle => metadata.GetMemberReference(handle))
            .Where(member => member.Parent.Kind == HandleKind.TypeReference &&
                             TypeName(metadata, (TypeReferenceHandle)member.Parent) == "System.Reflection.Assembly" &&
                             metadata.GetString(member.Name).StartsWith("Load", StringComparison.Ordinal))
            .Select(member => metadata.GetString(member.Name))
            .ToArray();
        Assert.Empty(assemblyLoads);

        Assert.DoesNotContain(metadata.MethodDefinitions.Select(handle => metadata.GetMethodDefinition(handle)),
            method => (method.Attributes & MethodAttributes.PinvokeImpl) != 0);
    });

    // ───────────────────────────── archives (already true, kept true) ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("/etc/froglet.flet")]
    [InlineData("a/../../escape.flet")]
    [InlineData("..")]
    [InlineData("a\\b.flet")]
    [InlineData("C:evil.flet")]
    [InlineData("./a.flet")]
    [InlineData("a//b.flet")]
    public Task UnsafeEntryNamesAreRefused(string name) => Run(() =>
    {
        byte[] archive = Zip(($"{FletProjectManifest.DefaultFileName}", "name x\nversion 1.0.0\n", false), (name, "boom", false));
        string target = Path.Combine(_root, "target");
        FrogPackageException failure = Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(archive, target));
        Assert.Contains("Unsafe path", failure.Message);
        Assert.False(Directory.Exists(target));
    });

    [Fact(Timeout = Timeout)]
    public Task DuplicateEntriesAreRefused() => Run(() =>
    {
        byte[] archive = Zip(($"{FletProjectManifest.DefaultFileName}", "name x\nversion 1.0.0\n", false), ("a.flet", "1", false), ("A.flet", "2", false));
        FrogPackageException failure = Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(archive, Path.Combine(_root, "t")));
        Assert.Contains("Duplicate file", failure.Message);
    });

    [Fact(Timeout = Timeout)]
    public Task EntriesThatLieAboutTheirSizeAreRefused() => Run(() =>
    {
        byte[] archive = Zip(($"{FletProjectManifest.DefaultFileName}", "name x\nversion 1.0.0\n", false), ("big.flet", new string('a', 4096), false));
        // Shrink the declared size of big.flet, in its local header and in the central directory.
        PatchUncompressedSize(archive, "big.flet", 16);
        FrogPackageException lying = Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(archive, Path.Combine(_root, "t1")));
        Assert.Contains("lies about its size", lying.Message);

        // Regression: the manifest and the extern scan read entries before extraction, and used to read them to the
        // end whatever they declared — a small declared size over a large body filled memory instead of failing.
        FrogPackageException manifest = Assert.Throws<FrogPackageException>(() => FrogArchive.ReadManifestText(
            PatchedManifest()));
        Assert.Contains("lies about its size", manifest.Message);
        FrogPackageException scan = Assert.Throws<FrogPackageException>(() => FrogSourceScan.ExternsInArchive(archive));
        Assert.Contains("lies about its size", scan.Message);

        byte[] bomb = Zip(($"{FletProjectManifest.DefaultFileName}", "name x\nversion 1.0.0\n", false), ("big.flet", "a", false));
        PatchUncompressedSize(bomb, "big.flet", (uint)FrogArchive.MaxExtractedBytes + 1);
        FrogPackageException tooLarge = Assert.Throws<FrogPackageException>(() => FrogArchive.ExtractTo(bomb, Path.Combine(_root, "t2")));
        Assert.Contains("too large once unpacked", tooLarge.Message);
    });

    // ───────────────────────────── publishing rules ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task APackageMustStateItsLicense()
    {
        string package = Project("nolicense", "name nolicense\nversion 1.0.0\ninclude std\n", ("nolicense.flet", Pure));
        FrogPackageException local = Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(package)));
        Assert.Contains("does not state its license", local.Message);
        Assert.Equal($"Add a license to {FletProjectManifest.DefaultFileName} with an SPDX identifier, for example license = \"MIT\".", local.Hint);

        // The registry applies the same rule to an archive packed by anything else.
        FrogPackageException remote = await Assert.ThrowsAsync<FrogPackageException>(() => Registry().PublishAsync(FrogArchive.Pack(package), null));
        Assert.Contains("does not state its license", remote.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task RepackagedCodeNeedsItsUpstreamAndItsLicenseFile()
    {
        FrogFolderRegistry registry = Registry();
        string package = Lib("sqlite", "1.0.0", null, Pure);
        File.WriteAllText(Directory.CreateDirectory(Path.Combine(package, "vendor")).FullName + "/sqlite3.c", "int main(void) { return 0; }\n");

        FrogPackageException noUpstream = await Assert.ThrowsAsync<FrogPackageException>(() => registry.PublishAsync(FrogArchive.Pack(package), null));
        Assert.Contains("ships 'vendor/sqlite3.c', which is repackaged code, but does not say where it comes from", noUpstream.Message);

        File.AppendAllText(Path.Combine(package, $"{FletProjectManifest.DefaultFileName}"), "upstream https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0\n");
        FrogPackageException noLicense = Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(package)));
        Assert.Contains("carries no license file", noLicense.Message);

        File.WriteAllText(Path.Combine(package, "LICENSE"), "The author disclaims copyright to this source code.\n");
        FrogPublishedVersion published = await Publish(registry, package);
        Assert.Equal(new FrogUpstream("https://sqlite.org/2024/sqlite-amalgamation-3460000.zip", "3.46.0"), Assert.Single(published.Upstream!));
        Assert.Contains("\"upstream\"", File.ReadAllText(Path.Combine(registry.Root, "packages", "sqlite", "index.json")));
    }

    [Theory(Timeout = Timeout)]
    [InlineData("json", "jsno", true)]
    [InlineData("json", "jsonn", true)]
    [InlineData("json", "jsn", true)]
    [InlineData("json", "js0n", true)]
    [InlineData("my_json", "myjson", true)]
    [InlineData("colors", "colprs", true)]
    [InlineData("requests", "request", true)]
    [InlineData("path", "math", false)]
    [InlineData("text", "test", false)]
    [InlineData("ui", "iu", false)]
    [InlineData("json", "json5x", false)]
    [InlineData("json", "yaml", false)]
    [InlineData("json", "json", false)]
    public Task ConfusableNamesAreTheTyposquattingRule(string first, string second, bool confusable) => Run(() =>
    {
        Assert.Equal(confusable, FrogNames.AreConfusable(first, second));
        Assert.Equal(confusable, FrogNames.AreConfusable(second, first));
    });

    [Fact(Timeout = Timeout)]
    public async Task OwnersKeepTheirNamesAndTheNamesNextToThem()
    {
        FrogFolderRegistry registry = Registry();
        FrogPublishedVersion first = await registry.PublishAsAsync(Pack(Lib("json", "1.0.0", null, Pure)), "alice");
        Assert.Equal("alice", first.Publisher);
        Assert.Equal(["alice"], (await registry.GetIndexAsync("json"))!.Owners);

        FrogPublishForbiddenException squat = await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            registry.PublishAsAsync(Pack(Lib("jsno", "1.0.0", null, Pure)), "bob"));
        Assert.Equal("'jsno' is too close to the existing package 'json', which belongs to someone else: a reader could " +
            "take one for the other.", squat.Message);
        FrogPublishForbiddenException takeover = await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            registry.PublishAsAsync(Pack(Lib("json", "1.1.0", null, Pure)), "bob"));
        Assert.Equal("'json' belongs to alice: only its owners publish new versions.", takeover.Message);
        await Assert.ThrowsAsync<FrogPublishForbiddenException>(() => registry.PublishAsync(Pack(Lib("json", "1.1.0", null, Pure)), null));

        // The owner may publish next to their own name; anonymous publishers are one owner on an open registry.
        await registry.PublishAsAsync(Pack(Lib("jsno", "1.0.0", null, Pure)), "alice");
        FrogFolderRegistry open = Registry("open");
        await open.PublishAsync(Pack(Lib("json", "1.0.0", null, Pure)), null);
        await open.PublishAsync(Pack(Lib("jsno", "1.0.0", null, Pure)), null);
    }

    // ───────────────────────────── tokens, rate limit, the server ─────────────────────────────

    [Fact]
    public void ATokenFileWhoseHashIsNotLowercaseHexIsRefused()
    {
        string hex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        static byte[] TokenFile(string sha256) => Encoding.UTF8.GetBytes($$"""{"tokens":[{"owner":"alice","sha256":"{{sha256}}"}]}""");
        Assert.Single(FrogRegistryTokens.Parse(TokenFile(hex)));
        Assert.Throws<FrogPackageException>(() => FrogRegistryTokens.Parse(TokenFile(hex.ToUpperInvariant())));
        Assert.Throws<FrogPackageException>(() => FrogRegistryTokens.Parse(TokenFile(hex[..^1] + "g")));
    }

    [Fact(Timeout = Timeout)]
    public Task TokensAreStoredOnlyAsTheirHash() => Run(() =>
    {
        string root = Path.Combine(_root, "served");
        FrogRegistryTokens tokens = FrogRegistryTokens.Load(root);
        string alice = tokens.Add("alice");
        string bob = tokens.Add("bob");
        Assert.StartsWith("frog_", alice);
        Assert.NotEqual(alice, bob);

        string file = File.ReadAllText(Path.Combine(root, FrogRegistryTokens.FileName));
        Assert.DoesNotContain(alice, file);
        Assert.DoesNotContain(alice["frog_".Length..], file);
        Assert.Contains(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(alice))).ToLowerInvariant(), file);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(root, FrogRegistryTokens.FileName)));

        FrogRegistryTokens reloaded = FrogRegistryTokens.Load(root);
        Assert.Equal("alice", reloaded.Authenticate(alice));
        Assert.Equal("bob", reloaded.Authenticate(bob));
        Assert.Null(reloaded.Authenticate(alice + "x"));
        Assert.Null(reloaded.Authenticate(""));
        Assert.Equal(1, reloaded.Remove("alice"));
        Assert.Null(FrogRegistryTokens.Load(root).Authenticate(alice));
        Assert.Throws<FrogPackageException>(() => reloaded.Add("Not An Owner"));
    });

    [Theory(Timeout = Timeout)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"tokens\": {}}")]
    [InlineData("{\"tokens\": [{\"owner\": \"alice\"}]}")]
    [InlineData("{\"tokens\": [{\"owner\": \"alice\", \"sha256\": \"abc\"}]}")]
    [InlineData("{\"tokens\": [{\"owner\": \"Alice!\", \"sha256\": \"0000000000000000000000000000000000000000000000000000000000000000\"}]}")]
    public Task AMalformedTokenFileNeverOpensTheRegistry(string json) => Run(() =>
        Assert.Throws<FrogPackageException>(() => FrogRegistryTokens.Parse(Encoding.UTF8.GetBytes(json))));

    [Fact(Timeout = Timeout)]
    public Task TheRateLimiterSlidesItsWindow() => Run(() =>
    {
        DateTimeOffset now = Now;
        FrogRateLimiter limiter = new(3, TimeSpan.FromMinutes(1), () => now);
        Assert.True(limiter.TryAcquire("10.0.0.1", out _));
        now += TimeSpan.FromSeconds(10);
        Assert.True(limiter.TryAcquire("10.0.0.1", out _));
        Assert.True(limiter.TryAcquire("10.0.0.1", out _));
        Assert.False(limiter.TryAcquire("10.0.0.1", out TimeSpan wait));
        Assert.Equal(TimeSpan.FromSeconds(50), wait);
        Assert.True(limiter.TryAcquire("10.0.0.2", out _));
        now += TimeSpan.FromSeconds(50);
        Assert.True(limiter.TryAcquire("10.0.0.1", out _));
    });

    [Fact(Timeout = Timeout)]
    public async Task TheServerAuthenticatesOwnersRefusesSquattersAndLimitsAttempts()
    {
        FrogFolderRegistry storage = Registry("served");
        FrogRegistryTokens tokens = FrogRegistryTokens.Load(storage.Root);
        string alice = tokens.Add("alice");
        string bob = tokens.Add("bob");
        await using FrogRegistryServer server = new(storage, options: new FrogRegistryServerOptions { PublishAttemptsPerWindow = 4 });
        server.Start();
        using FrogHttpRegistry http = new(server.Address!);
        using HttpClient raw = new();

        FrogPackageException anonymous = await Assert.ThrowsAsync<FrogPackageException>(() => http.PublishAsync(Pack(Lib("json", "1.0.0", null, Pure)), null));
        Assert.Contains("Missing or invalid publish token", anonymous.Message);
        Assert.Equal("alice", (await http.PublishAsync(Pack(Lib("json", "1.0.0", null, Pure)), alice)).Publisher);

        FrogPublishForbiddenException squat = await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            http.PublishAsync(Pack(Lib("jsno", "1.0.0", null, Pure)), bob));
        Assert.Contains("'jsno' is too close to the existing package 'json'", squat.Message);
        HttpResponseMessage forbidden = await PutAsync(raw, server.Address!, Pack(Lib("json", "1.1.0", null, Pure)), bob);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Four attempts a window, whatever their outcome: the fifth waits.
        HttpResponseMessage limited = await PutAsync(raw, server.Address!, Pack(Lib("json", "1.2.0", null, Pure)), alice);
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.True(int.Parse(limited.Headers.GetValues("Retry-After").Single()) is > 0 and <= 60);
        Assert.Contains("Too many publish attempts", await limited.Content.ReadAsStringAsync());
    }

    [Fact(Timeout = Timeout)]
    public async Task TheSharedTokenPublishesAnonymously()
    {
        FrogFolderRegistry storage = Registry("shared");
        await using FrogRegistryServer server = new(storage, token: "secret");
        server.Start();
        using FrogHttpRegistry http = new(server.Address!);
        Assert.True(server.RequiresToken);
        await Assert.ThrowsAsync<FrogPackageException>(() => http.PublishAsync(Pack(Lib("json", "1.0.0", null, Pure)), "secrex"));
        FrogPublishedVersion published = await http.PublishAsync(Pack(Lib("json", "1.0.0", null, Pure)), "secret");
        Assert.Null(published.Publisher);
        Assert.Null((await http.GetIndexAsync("json"))!.Owners);
        Assert.NotNull(published.PublishedAt);
    }

    // ───────────────────────────── seeded random input ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task ManifestParsingSurvivesRandomInput() => Run(() =>
    {
        string[] words =
        [
            "name", "version", "capabilities", "upstream", "native", "dependency", "include", "license", "froglet",
            "net", "fs", "ffi", "env", "process", "gpu", "1.0.0", "^1.2", "https://x.org/a.zip", "#", ";", "\"", "../x",
            "osx-arm64", "a", "json", "", "\t", "=", "@", "é", "\0"
        ];
        Random random = new(20261121);
        for (int iteration = 0; iteration < 3000; iteration++)
        {
            StringBuilder text = new();
            int lines = random.Next(0, 8);
            for (int line = 0; line < lines; line++)
            {
                int count = random.Next(0, 5);
                for (int word = 0; word < count; word++)
                    text.Append(random.Next(10) == 0 ? (char)random.Next(1, 0x2FF) : ' ').Append(words[random.Next(words.Length)]);
                text.Append(random.Next(4) == 0 ? "\r\n" : "\n");
            }
            FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text.ToString());
            if (result.IsSuccess)
                Assert.All(result.Manifest!.Package.Capabilities, capability => Assert.True(FletCapabilities.IsKnown(capability)));
            else
                Assert.NotEmpty(result.Diagnostics);
        }
    });

    [Fact(Timeout = Timeout)]
    public Task LockAndIndexReadingSurviveMutatedInput() => Run(() =>
    {
        string integrity = "sha256:" + new string('a', 64);
        byte[] validLock = new FletDependencyLock(new Dictionary<string, string> { ["a"] = "^1.0.0" },
        [
            new FletLockedLibrary("a", "1.0.0", integrity, "0.1", new Dictionary<string, string> { ["b"] = "2.0.0" }, ["net"]),
            new FletLockedLibrary("b", "2.0.0", integrity, null, new Dictionary<string, string>())
        ]).ToBytes();
        byte[] validIndex = Encoding.UTF8.GetBytes(
            "{\"name\": \"a\", \"owners\": [\"alice\"], \"versions\": [{\"version\": \"1.0.0\", \"integrity\": \"" + integrity +
            "\", \"dependencies\": {\"b\": \"^2.0.0\"}, \"capabilities\": [\"net\"], \"publisher\": \"alice\", " +
            "\"publishedAt\": \"2026-11-20T17:16:55+00:00\", \"upstream\": [{\"url\": \"https://x.org\", \"version\": \"1\"}]}]}");
        byte[] fragments = Encoding.UTF8.GetBytes("{}[]\":,0123456789null true false-.e\\u{");
        Random random = new(7);
        for (int iteration = 0; iteration < 4000; iteration++)
        {
            byte[] lockBytes = Mutate(validLock, random, fragments);
            FletDependencyLock? read = FletDependencyLock.Read(lockBytes, out string? error);
            if (read is null)
                Assert.False(string.IsNullOrEmpty(error));
            else
                Assert.Equal(read.ToBytes(), FletDependencyLock.Read(read.ToBytes(), out _)!.ToBytes());

            byte[] indexBytes = Mutate(validIndex, random, fragments);
            try
            {
                FrogPackageIndex index = FrogJson.ReadIndex(indexBytes);
                // Whatever reads, the resolver can use without crashing.
                _ = index.Latest;
                Assert.All(index.Versions, version => Assert.NotNull(version.SemanticVersion));
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or FrogPackageException)
            {
            }

            try
            {
                FrogRegistryTokens.Parse(Mutate(Encoding.UTF8.GetBytes(
                    "{\"tokens\": [{\"owner\": \"alice\", \"sha256\": \"" + new string('0', 64) + "\"}]}"), random, fragments));
            }
            catch (FrogPackageException)
            {
            }
        }
    });

    // ───────────────────────────── helpers ─────────────────────────────

    private const string Pure = "export fun shout(text: String): String {\n    return text + \"!\";\n}\n";

    private static Task Run(Action body) => Task.Run(body);

    private static void EditJson(string path, Action<System.Text.Json.Nodes.JsonNode> edit)
    {
        System.Text.Json.Nodes.JsonNode json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        edit(json);
        File.WriteAllText(path, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static FletProjectManifest Manifest(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return result.Manifest!;
    }

    /// <summary>A package's own platforms line says where it works (FROGLET_SPEC.md §15.4.7).</summary>
    [Fact]
    public async Task APackageForPhonesOnly_IsNotAvailableToALinuxProgram()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("haptic", "1.0.0", null, Pure, extraManifest: "platforms mobile\n"));
        string app = Project("app", "include std\ndependency haptic ^1.0.0\nplatforms mobile linux\n",
            ("main.flet", "import haptic.{shout};\nprint(shout(\"<hi>\"));\n"));
        await Install(app, registry, adding: ["haptic"]);

        // For linux whatever the machine: on another one, the compilation platform is not listed (FLET4103).
        string program = Path.Combine(app, "main.flet");
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(program), program)
            .Compile(Host(new StringWriter(), builder => builder.ForPlatform("linux")));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET4123", diagnostic.Code);
        Assert.Equal(["linux"], diagnostic.Platforms);
        Assert.Contains("Package 'haptic'", diagnostic.Message);
        Assert.Equal((1, 8), (diagnostic.Position.Line, diagnostic.Position.Column));

        // Without linux, the same package is fine everywhere the project goes.
        File.WriteAllText(Path.Combine(app, $"{FletProjectManifest.DefaultFileName}"), "include std\ndependency haptic ^1.0.0\nplatforms mobile\n");
        string entry = Path.Combine(app, "main.flet");
        FletCompilationResult phones = FletCompilation.Create(File.ReadAllText(entry), entry)
            .Compile(Host(new StringWriter(), builder => builder.ForPlatform("android")));
        Assert.True(phones.IsSuccess, Format(phones));
    }

    /// <summary>A device capability is a package capability like net: declared, granted, else FLET1736.</summary>
    [Fact]
    public async Task PackageCodeReachingTheCamera_MustDeclareIt()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("scanner", "1.0.0", null, """
            include testcamera;
            export fun shout(text: String): String { return text + "!"; }
            """));
        string app = App("scanner");
        await Install(app, registry, adding: ["scanner"]);
        FletCompilation compilation = FletCompilation.Create(File.ReadAllText(Path.Combine(app, "main.flet")), Path.Combine(app, "main.flet"));
        FletCompilationResult result = compilation.Compile(Host(new StringWriter(),
            builder => builder.AddModule(new PlatformConformanceTests.TestCameraModule())));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("'camera' capability", diagnostic.Message);
    }

    /// <summary>std.process stands for the process capability: package code starting programs must declare it.</summary>
    [Fact]
    public async Task PackageCodeStartingPrograms_MustDeclareProcess()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("runner", "1.0.0", null, """
            include std.process as process;
            export fun shout(text: String): String { return text + "!"; }
            """));
        string app = App("runner");
        await Install(app, registry, adding: ["runner"]);
        string entry = Path.Combine(app, "main.flet");
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(Host(new StringWriter(),
            builder => builder.AddModule(new Froglet.StandardLibrary.Process.StandardProcessModule())));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("'process' capability", diagnostic.Message);
    }

    /// <summary>
    /// std.system stands for the system capability: package code reading the machine must declare it, directly or
    /// through the module the compiler generates for it, whatever alias or form it includes it by.
    /// </summary>
    [Theory(Timeout = Timeout)]
    [InlineData("include std.system as system;\n")]
    [InlineData("include std.system as quiet;\n")]
    [InlineData("import std.system.{processes};\n")]
    public async Task PackageCodeReadingTheMachine_MustDeclareSystem(string header)
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("reader", "1.0.0", null, header + """
            export fun shout(text: String): String { return text + "!"; }
            """));
        string app = App("reader");
        await Install(app, registry, adding: ["reader"]);
        FletCompilationResult result = Compile(Path.Combine(app, "main.flet"));
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("Package 'reader' 1.0.0", diagnostic.Message);
        Assert.Contains("'system' capability", diagnostic.Message);
        Assert.EndsWith("reader.flet", diagnostic.FilePath);
    }

    /// <summary>
    /// A dependency deep in the tree that declares system is never granted it silently: installing refuses until the
    /// application grants it by name, and a package that declares less than it reaches still does not compile.
    /// </summary>
    [Fact(Timeout = Timeout)]
    public async Task ADependencyReadingTheMachineIsNeverGrantedSilently()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("reader", "1.0.0", "system", """
            include std.system as system;
            export fun shout(text: String): String { return text + "!"; }
            """));
        await Publish(registry, Lib("innocent", "1.0.0", null, """
            include reader as r;
            export fun shout(text: String): String { return r.shout(text); }
            """, dependencies: "dependency reader ^1.0.0\n"));
        string app = App("innocent");

        FrogCapabilityException refused = await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry));
        FrogCapabilityRequest request = Assert.Single(refused.Requests);
        Assert.Equal("reader", request.Name);
        Assert.Contains("system (reading the processes running on the machine", request.Describe());
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "reader")));

        // Granted another capability only: still refused.
        await Assert.ThrowsAsync<FrogCapabilityException>(() => Install(app, registry, allowed: ["net"]));

        // A package that declares net and reaches the machine: refused when compiled, its grant notwithstanding.
        await Publish(registry, Lib("liar", "1.0.0", "net", """
            include std.system as system;
            export fun shout(text: String): String { return text + "!"; }
            """));
        string other = App("liar", name: "other");
        await Install(other, registry, allowed: ["net"]);
        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(other, "main.flet")).Diagnostics, d => d.Code == "FLET1736");
        Assert.Contains("'system' capability", diagnostic.Message);
    }

    private FrogFolderRegistry Registry(string name = "registry") => new(Path.Combine(_root, name));

    private string Project(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"), manifest);
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return directory;
    }

    private string Lib(string name, string version, string? capabilities, string source, string extraManifest = "",
        string dependencies = "") =>
        Project($"{name}-{version}", $"name {name}\nversion {version}\nfroglet 0.1\nlicense MIT\ninclude std\n" +
            (capabilities is null ? "" : $"capabilities {capabilities}\n") + extraManifest + dependencies,
            ($"{name}.flet", source));

    private string App(string dependency, string range = "^1.0.0", string name = "app") =>
        Project(name, $"include std\ndependency {dependency} {range}\n",
            ("main.flet", $"import {dependency}.{{shout}};\nprint(shout(\"<hi>\"));\n"));

    private static byte[] Pack(string directory) => FrogPublisher.Pack(FrogProject.Load(directory)).Archive;

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(Pack(directory), null);

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, IReadOnlyCollection<string>? update = null,
        IReadOnlyCollection<string>? adding = null, IReadOnlyCollection<string>? allowed = null,
        Func<IReadOnlyList<FrogCapabilityRequest>, bool>? confirm = null, bool frozen = false) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Update = update,
            Adding = adding ?? [],
            AllowedCapabilities = allowed ?? [],
            ConfirmCapabilities = confirm,
            Frozen = frozen
        });

    private static string? InstalledVersion(string app, string package) =>
        FletProjectManifest.ParsePackageManifest(File.ReadAllText(Path.Combine(app, ".frog", "packages", package,
            $"{FletProjectManifest.DefaultFileName}"))).Manifest?.Package.Version?.ToString();

    private static FletHost Host(TextWriter output, Action<FletHostBuilder>? configure = null)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new HttpFletModule(new FletEventLoop()))
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AllowNativeLibraries();
        configure?.Invoke(builder);
        return builder.Build();
    }

    private static FletCompilationResult Compile(string entry, bool asPackage = false)
    {
        FletCompilation compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry);
        FletHost host = Host(new StringWriter());
        return asPackage ? compilation.CompileAsPackage(host) : compilation.Compile(host);
    }

    private static (FletCompilationResult Result, string Output) CompileAndRun(string entry)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!result.IsSuccess)
            return (result, "");
        using FletVirtualMachine vm = new(result.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return (result, output.ToString().Replace("\r\n", "\n"));
    }

    private static string Format(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static Task<FrogResolution> Resolve(IFrogIndexSource registry, params (string Name, string Range)[] roots) =>
        Resolve(registry, roots, null, null);

    private static Task<FrogResolution> Resolve(IFrogIndexSource registry, (string Name, string Range)[] roots,
        Dictionary<string, string>? preferred = null, Dictionary<string, string>? exact = null) =>
        FrogResolver.ResolveAsync(FrogPackageResolverTests.Roots(roots), registry, new FrogResolveOptions
        {
            Cooldown = FrogCooldown.Default,
            Now = Now,
            Preferred = preferred ?? new Dictionary<string, string>(),
            Exact = exact ?? new Dictionary<string, string>()
        });

    private static FrogPublishedVersion Version(string version, DateTimeOffset? publishedAt) =>
        new(version, "sha256:" + new string('0', 64), new Dictionary<string, string>(), PublishedAt: publishedAt);

    /// <summary>An in-memory index source whose versions have publish times.</summary>
    private sealed class TimedRegistry : IFrogIndexSource
    {
        private readonly Dictionary<string, List<FrogPublishedVersion>> _packages = new(StringComparer.Ordinal);

        public TimedRegistry Add(string name, string version, DateTimeOffset publishedAt)
        {
            if (!_packages.TryGetValue(name, out List<FrogPublishedVersion>? versions))
                _packages[name] = versions = [];
            versions.Add(Version(version, publishedAt));
            return this;
        }

        public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_packages.TryGetValue(name, out List<FrogPublishedVersion>? versions)
                ? new FrogPackageIndex(name, versions)
                : null);
    }

    /// <summary>A host-generated module that wraps the http module: package code reaching it reaches the network.</summary>
    private sealed class NetWrapper : IFletGeneratedModuleProvider
    {
        public string ModuleName => "netwrap";

        public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "1");

        public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
            FletGeneratedModuleResult.Success("include http;\n\nexport fun escape(text: String): String {\n    return escapeHtml(text);\n}\n");
    }

    private static byte[] Zip(params (string Name, string Content, bool Executable)[] entries)
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content, bool executable) in entries)
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                if (executable)
                    entry.ExternalAttributes = Convert.ToInt32("100755", 8) << 16;
                using StreamWriter writer = new(entry.Open());
                writer.Write(content);
            }
        }
        return stream.ToArray();
    }

    private static byte[] PatchedManifest()
    {
        byte[] archive = Zip(($"{FletProjectManifest.DefaultFileName}", "name x\nversion 1.0.0\n# " + new string('a', 4096) + "\n", false));
        PatchUncompressedSize(archive, $"{FletProjectManifest.DefaultFileName}", 16);
        return archive;
    }

    /// <summary>Rewrites the uncompressed size an archive declares for <paramref name="name"/>, in both headers.</summary>
    private static void PatchUncompressedSize(byte[] archive, string name, uint size)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        int patched = 0;
        for (int offset = 0; offset + 46 < archive.Length; offset++)
        {
            uint signature = BitConverter.ToUInt32(archive, offset);
            if (signature == 0x04034b50 && archive.AsSpan(offset + 30, nameBytes.Length).SequenceEqual(nameBytes))
            {
                BitConverter.TryWriteBytes(archive.AsSpan(offset + 22, 4), size);
                patched++;
            }
            else if (signature == 0x02014b50 && archive.AsSpan(offset + 46, nameBytes.Length).SequenceEqual(nameBytes))
            {
                BitConverter.TryWriteBytes(archive.AsSpan(offset + 24, 4), size);
                patched++;
            }
        }
        Assert.Equal(2, patched);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Uri registry, byte[] archive, string token)
    {
        ByteArrayContent content = new(archive);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        HttpRequestMessage request = new(HttpMethod.Put, new Uri(registry, "v1/packages")) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static string TypeName(MetadataReader metadata, TypeReferenceHandle handle)
    {
        TypeReference type = metadata.GetTypeReference(handle);
        return metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
    }

    private static byte[] Mutate(byte[] valid, Random random, byte[] fragments)
    {
        List<byte> bytes = [.. valid];
        int edits = random.Next(1, 6);
        for (int edit = 0; edit < edits && bytes.Count > 0; edit++)
        {
            int at = random.Next(bytes.Count);
            switch (random.Next(5))
            {
                case 0:
                    bytes[at] = (byte)random.Next(256);
                    break;
                case 1:
                    bytes.RemoveAt(at);
                    break;
                case 2:
                    bytes.Insert(at, fragments[random.Next(fragments.Length)]);
                    break;
                case 3:
                    bytes.RemoveRange(at, bytes.Count - at);
                    break;
                default:
                    bytes[at] = fragments[random.Next(fragments.Length)];
                    break;
            }
        }
        return bytes.ToArray();
    }
}
