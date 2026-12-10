using System.Text;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Files;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The run-time half of the capabilities (DECISIONS.md, 05/12/2026, « Froglet, droits des projets et modding sûr »): the
/// endpoints, folders and variables a project's <c>capability</c> lines grant, checked by the host modules on the VM and
/// on IL alike; and the optional capabilities of a package, which a project may forbid and still use the package.
/// </summary>
public sealed class FrogGrantsTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-grants-" + Guid.NewGuid().ToString("N"));

    public FrogGrantsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── reading the lines ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task TheCapabilityLinesBecomeGrants() => Run(() =>
    {
        string app = Project("lines", "include std\n" +
            "capability net localhost:8080 *.example.com:443 https://api.test.org [::1]:9000 *:7000\n" +
            "capability fs ./saves\ncapability fs-read ./assets\ncapability env HOME FROG_*\n");
        FletRuntimeGrants grants = FletRuntimeGrants.FromManifest(Manifest(app), out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.False(grants.IsUnrestricted);
        Assert.Equal(["localhost:8080", "*.example.com:443", "api.test.org:443", "[::1]:9000", "*:7000"],
            grants.Net!.Select(grant => grant.ToString()));
        Assert.Equal([Path.Combine(app, "saves")], grants.WriteFolders);
        Assert.Equal([Path.Combine(app, "assets")], grants.ReadFolders);
        Assert.Equal(["HOME", "FROG_*"], grants.Env);
        Assert.Equal(app, grants.BaseDirectory);
    });

    [Fact(Timeout = Timeout)]
    public Task TheProjectBlockGrantsTheSameWithQuotedValuesAndSuggestsThem() => Run(() =>
    {
        // PACKAGES.md's example, with an origin that a comment would cut short if it were not quoted.
        string app = Path.Combine(_root, "projects", "block");
        Directory.CreateDirectory(app);
        string path = Path.Combine(app, FletProjectManifest.DefaultFileName);
        File.WriteAllText(path, "project app {\n" +
            "    include std\n" +
            "    capability net \"localhost:8080\", \"*.example.com:443\", \"https://api.test.org\"  // endpoints\n" +
            "    capability fs \"saves\"\n" +
            "    capability fs-read \"assets\", \"config\"\n" +
            "    capability env HOME, \"FROG_*\"\n" +
            "}\n");
        FletProjectManifestResult parsed = FletProjectManifest.Parse(File.ReadAllText(path), path);
        Assert.True(parsed.IsSuccess, string.Join("\n", parsed.Diagnostics.Select(diagnostic => diagnostic.Message)));
        FletRuntimeGrants grants = FletRuntimeGrants.FromManifest(parsed.Manifest!, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal(["localhost:8080", "*.example.com:443", "api.test.org:443"], grants.Net!.Select(grant => grant.ToString()));
        Assert.Equal([Path.Combine(app, "saves")], grants.WriteFolders);
        Assert.Equal([Path.Combine(app, "assets"), Path.Combine(app, "config")], grants.ReadFolders);
        Assert.Equal(["HOME", "FROG_*"], grants.Env);
        Assert.Equal(FletProjectManifest.DefaultFileName, grants.ManifestName);
        FletRuntimeGrants empty = FletRuntimeGrants.FromManifest(FletProjectManifest.Parse("project app {\n}\n", path).Manifest!, out _);
        Assert.Equal("the network (other.org:1) is not granted: add 'capability net \"other.org:1\"' to project.pad.",
            empty.CheckNet("other.org", 1));

        // The legacy file is answered in its own form: a line, unquoted.
        FletRuntimeGrants legacy = FletRuntimeGrants.FromManifest(Manifest(Project("legacy", "include std\n")), out _);
        Assert.Equal(FletProjectManifest.LegacyFileName, legacy.ManifestName);
        Assert.EndsWith("add 'capability net other.org:1' to froglet.fletproj.", legacy.CheckNet("other.org", 1));
        Assert.EndsWith("add 'capability fs <folder>' to froglet.fletproj.", legacy.CheckWrite("a.txt"));
    });

    [Fact(Timeout = Timeout)]
    public Task WithoutALineNothingIsGrantedAndWithoutWordsEverything() => Run(() =>
    {
        FletRuntimeGrants none = FletRuntimeGrants.FromManifest(Manifest(Project("none", "include std\n")), out _);
        Assert.Null(none.Net);
        Assert.Null(none.Env);
        Assert.Empty(none.WriteFolders);
        Assert.Empty(none.ReadFolders);
        Assert.Contains("add 'capability net localhost:80'", none.CheckNet("localhost", 80));
        Assert.Contains("add 'capability env HOME'", none.CheckEnv("HOME"));
        Assert.StartsWith("files are not granted", none.CheckRead("a.txt"));

        string app = Project("all", "include std\ncapability net\ncapability env\ncapability fs\n");
        FletRuntimeGrants all = FletRuntimeGrants.FromManifest(Manifest(app), out _);
        Assert.Null(all.CheckNet("anywhere.org", 1));
        Assert.Null(all.CheckEnv("ANY_NAME"));
        Assert.Equal([app], all.WriteFolders);

        Assert.True(FletRuntimeGrants.Unrestricted.IsUnrestricted);
        Assert.Null(FletRuntimeGrants.Unrestricted.CheckRead("/anything"));
        Assert.Null(FletRuntimeGrants.Unrestricted.CheckWrite("/anything"));
        Assert.Null(FletRuntimeGrants.Unrestricted.CheckEnv("X"));
        Assert.Null(FletRuntimeGrants.Unrestricted.CheckNet("x", 1));
        Assert.NotNull(FletRuntimeGrants.None.CheckNet("x", 1));
    });

    [Theory(Timeout = Timeout)]
    [InlineData("capability net localhost:0\n", "the port must be a number from 1 to 65535")]
    [InlineData("capability net localhost:http\n", "the port must be a number")]
    [InlineData("capability net ::1:80\n", "write an IPv6 address in brackets")]
    [InlineData("capability net [::1\n", "an IPv6 address ends with ']'")]
    [InlineData("capability net [::1]x\n", "is not host:port")]
    [InlineData("capability net ftp://files.org\n", "only http, https, ws and wss origins")]
    [InlineData("capability net exa$mple.com\n", "is not an endpoint")]
    [InlineData("capability env HO-ME\n", "is not an environment variable name")]
    [InlineData("capability env *\n", "is not an environment variable name")]
    public Task AMalformedGrantIsAnErrorWithItsLine(string line, string expected) => Run(() =>
    {
        FletRuntimeGrants.FromManifest(Manifest(Project("bad", "include std\n" + line)), out IReadOnlyList<string> errors);
        string error = Assert.Single(errors);
        Assert.StartsWith("line 2 of froglet.fletproj: ", error);
        Assert.Contains(expected, error);
    });

    [Fact(Timeout = Timeout)]
    public Task AForbidAndACapabilityLineForTheSameThingContradict() => Run(() =>
    {
        foreach (string lines in new[] { "forbid net\ncapability net localhost:80\n", "capability fs-read ./a\nforbid fs\n", "forbid env\ncapability env HOME\n" })
        {
            Diagnostic diagnostic = Assert.Single(FletProjectManifest.Parse("include std\n" + lines).Diagnostics);
            Assert.Equal("FLET1526", diagnostic.Code);
            Assert.Contains("grants it ('capability ", diagnostic.Message);
        }
    });

    // ───────────────────────────── the network ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("localhost", 8080, true)]
    [InlineData("127.0.0.1", 8080, true)]
    [InlineData("::1", 8080, true)]
    [InlineData("[::1]", 8080, true)]
    [InlineData("LOCALHOST", 8080, true)]
    [InlineData("localhost", 8081, false)]
    [InlineData("0.0.0.0", 8080, false)]
    [InlineData("api.example.com", 443, true)]
    [InlineData("a.b.example.com", 443, true)]
    [InlineData("example.com", 443, false)]
    [InlineData("badexample.com", 443, false)]
    [InlineData("api.example.com", 80, false)]
    [InlineData("10.0.0.1", 7000, true)]
    [InlineData("10.0.0.1", 7001, false)]
    [InlineData("db.local", 1, true)]
    [InlineData("db.local", 65535, true)]
    public Task AnEndpointIsGrantedOnlyAsWritten(string host, int port, bool allowed) => Run(() =>
    {
        FletRuntimeGrants grants = FletRuntimeGrants.Create(_root, net: ["localhost:8080", "*.example.com:443", "*:7000", "db.local"]);
        string? refusal = grants.CheckNet(host, port);
        Assert.Equal(allowed, refusal is null);
        if (!allowed)
            Assert.Contains("is not among the endpoints granted (localhost:8080, *.example.com:443, *:7000, db.local)", refusal);
    });

    [Fact(Timeout = Timeout)]
    public Task APortTheHostImposedIsTheHostsChoice() => Run(() =>
    {
        FletRuntimeGrants grants = FletRuntimeGrants.Create(_root, net: ["localhost:8080"]);
        Assert.Null(grants.CheckNet("localhost", null));
        Assert.NotNull(grants.CheckNet("10.1.1.1", null));
    });

    [Fact(Timeout = Timeout)]
    public Task ListenIsCheckedOnTheVmAndOnIl() => Run(() =>
    {
        const string program = "include http;\nvar server = HttpServer();\nserver.listen(8099);\nserver.stop();\nprint(\"listened\");\n";
        string app = Project("listen", "include std\n", ("main.flet", program));
        foreach (bool il in new[] { false, true })
        {
            (string output, string? error) = Execute(app, FletRuntimeGrants.Create(app, net: ["localhost:9000"]), il);
            Assert.Contains("FLET3006", error);
            Assert.Contains("listen refused: 127.0.0.1:8099 is not among the endpoints granted (localhost:9000)", error);
            Assert.DoesNotContain("listened", output);

            (string allowedOutput, string? allowedError) = Execute(app, FletRuntimeGrants.Create(app, net: ["localhost:8099"]), il);
            Assert.True(allowedError is null, allowedError);
            Assert.Contains("listened", allowedOutput);
        }
    });

    // ───────────────────────────── files ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task FilesAreReadAndWrittenInTheirFoldersOnly() => Run(() =>
    {
        string app = Project("files", "include std\n");
        Directory.CreateDirectory(Path.Combine(app, "saves"));
        Directory.CreateDirectory(Path.Combine(app, "assets"));
        File.WriteAllText(Path.Combine(app, "assets", "level.txt"), "level 1");
        File.WriteAllText(Path.Combine(app, "secret.txt"), "secret");
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"], readFolders: ["assets"]);

        Assert.Null(grants.CheckRead("assets/level.txt"));
        Assert.Null(grants.CheckRead("saves/slot.txt"));
        Assert.Null(grants.CheckWrite("saves/slot.txt"));
        Assert.Null(grants.CheckWrite("saves/sub/deep.txt"));
        Assert.Null(grants.CheckRead("saves"));
        Assert.Contains("may only be read", grants.CheckWrite("assets/level.txt"));
        Assert.Contains("is outside the folders granted to read", grants.CheckRead("secret.txt"));
        Assert.Contains("is outside the folders granted to write", grants.CheckWrite("secret.txt"));
        Assert.NotNull(grants.CheckRead("saves/../secret.txt"));
        Assert.NotNull(grants.CheckRead("savesX/a.txt"));
        Assert.NotNull(grants.CheckRead(Path.Combine(app, "saves") + "X"));
        Assert.Null(grants.CheckRead(Path.Combine(app, "saves", "x.txt")));
        Assert.NotNull(grants.CheckRead(Path.GetTempPath()));
    });

    [Fact(Timeout = Timeout)]
    public Task ALinkInAGrantedFolderThatLeadsOutsideIsOutside() => Run(() =>
    {
        string app = Project("links", "include std\n");
        string saves = Directory.CreateDirectory(Path.Combine(app, "saves")).FullName;
        string outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "data.txt"), "outside");
        string link = Path.Combine(saves, "escape");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return; // Windows without the privilege to create links: nothing to check here.
        }
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"]);
        // A dangling link: writing through it would create its target, outside.
        File.CreateSymbolicLink(Path.Combine(saves, "dangling.txt"), Path.Combine(outside, "created.txt"));
        Assert.NotNull(grants.CheckWrite("saves/dangling.txt"));
        Assert.NotNull(grants.CheckRead("saves/escape/data.txt"));
        Assert.NotNull(grants.CheckWrite("saves/escape/new.txt"));
        Assert.NotNull(grants.CheckRead("saves/escape"));

        // A link that stays inside is fine, and a granted folder that is itself a link is its target.
        string inner = Directory.CreateDirectory(Path.Combine(saves, "real")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(saves, "alias"), inner);
        Assert.Null(grants.CheckRead("saves/alias/x.txt"));
        string viaLink = Path.Combine(app, "via");
        Directory.CreateSymbolicLink(viaLink, outside);
        FletRuntimeGrants linked = FletRuntimeGrants.Create(app, readFolders: ["via"]);
        Assert.Equal([outside], linked.ReadFolders);
        Assert.Null(linked.CheckRead(Path.Combine(outside, "data.txt")));
    });

    [Fact(Timeout = Timeout)]
    public Task DevicesAndSharesAreNeverGranted() => Run(() =>
    {
        if (OperatingSystem.IsWindows())
        {
            FletRuntimeGrants grants = FletRuntimeGrants.Create(_root, writeFolders: ["."]);
            Assert.Contains("device or a network share", grants.CheckRead(@"\\server\share\a.txt"));
            Assert.Contains("device or a network share", grants.CheckRead(@"\\?\C:\a.txt"));
            Assert.Contains("device or a network share", grants.CheckRead("//server/share"));
            Assert.Contains("device or a network share", grants.CheckWrite("NUL"));
            Assert.Contains("device or a network share", grants.CheckWrite("sub/com1.txt"));
            Assert.Contains("device or a network share", grants.CheckRead("CON"));
            Assert.Null(grants.CheckRead("console.txt"));
            Assert.Null(grants.CheckRead("com0.txt"));
            Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create(_root, readFolders: [@"\\server\share"]));
        }
        else
        {
            FletRuntimeGrants root = FletRuntimeGrants.Create("/", readFolders: ["/"]);
            Assert.Contains("device", root.CheckRead("/proc/self/environ"));
            Assert.Contains("device", root.CheckRead("/dev/sda"));
            Assert.Contains("device", root.CheckRead("/sys/kernel"));
            Assert.Null(root.CheckRead("/etc/hostname"));
            Assert.Null(root.CheckRead("/devices.txt"));
            Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create("/", readFolders: ["/proc"]));
        }
    });

    [Fact(Timeout = Timeout)]
    public Task StdFsWorksInsideItsGrantOnTheVmAndOnIl() => Run(() =>
    {
        const string program = """
            include std.fs as fs;
            fs.writeText("saves/slot.txt", "level 3");
            print(fs.readText("saves/slot.txt"));
            print(fs.exists("saves/slot.txt"));
            print(fs.exists("saves/none.txt"));
            print(fs.list("saves"));
            print(fs.readText("assets/intro.txt"));
            """;
        string app = Project("stdfs", "include std\n", ("main.flet", program));
        Directory.CreateDirectory(Path.Combine(app, "saves"));
        Directory.CreateDirectory(Path.Combine(app, "assets"));
        File.WriteAllText(Path.Combine(app, "assets", "intro.txt"), "welcome");
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"], readFolders: ["assets"]);
        foreach (bool il in new[] { false, true })
        {
            File.Delete(Path.Combine(app, "saves", "slot.txt"));
            (string output, string? error) = Execute(app, grants, il);
            Assert.True(error is null, error);
            Assert.Equal("level 3\ntrue\nfalse\n[slot.txt]\nwelcome\n", output);
        }
    });

    [Theory(Timeout = Timeout)]
    [InlineData("include std.fs as fs;\nprint(fs.readText(\"../outside.txt\"));\n", "is outside the folders granted to read")]
    [InlineData("include std.fs as fs;\nfs.writeText(\"assets/intro.txt\", \"x\");\n", "may only be read")]
    [InlineData("include std.fs as fs;\nprint(fs.exists(\"/\"));\n", "is outside the folders granted to read")]
    [InlineData("include std.fs as fs;\nprint(fs.list(\"..\"));\n", "is outside the folders granted to read")]
    public Task StdFsRefusesOutsideItsGrantOnTheVmAndOnIl(string program, string expected) => Run(() =>
    {
        string app = Project("stdfs-refused", "include std\n", ("main.flet", program));
        Directory.CreateDirectory(Path.Combine(app, "assets"));
        File.WriteAllText(Path.Combine(app, "assets", "intro.txt"), "welcome");
        File.WriteAllText(Path.Combine(_root, "projects", "outside.txt"), "secret");
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"], readFolders: ["assets"]);
        foreach (bool il in new[] { false, true })
        {
            (string output, string? error) = Execute(app, grants, il);
            Assert.Contains("FLET3006", error);
            Assert.Contains(expected, error);
            Assert.DoesNotContain("secret", output);
        }
        Assert.Equal("welcome", File.ReadAllText(Path.Combine(app, "assets", "intro.txt")));
    });

    [Fact(Timeout = Timeout)]
    public Task StdFsReportsBadArgumentsAndMissingFiles() => Run(() =>
    {
        string app = Project("stdfs-bad", "include std\n", ("main.flet", "include std.fs as fs;\nprint(fs.readText(\"saves/none.txt\"));\n"));
        Directory.CreateDirectory(Path.Combine(app, "saves"));
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"]);
        (_, string? error) = Execute(app, grants, il: false);
        Assert.Contains("FLET3005", error);
        Assert.Contains("cannot be read", error);

        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.fs as fs;\nprint(fs.readText(\"\"));\n");
        (_, string? empty) = Execute(app, grants, il: false);
        Assert.Contains("FLET3002", empty);
    });

    // ───────────────────────────── the environment ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task VariablesAreReadWhenGrantedOnTheVmAndOnIl() => Run(() =>
    {
        string name = "FROG_GRANT_TEST_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        Environment.SetEnvironmentVariable(name, "on");
        try
        {
            string app = Project("env", "include std\n", ("main.flet",
                $"include std.env as env;\nprint(env.get(\"{name}\") ?? \"unset\");\nprint(env.get(\"{name}_NONE\") ?? \"unset\");\n"));
            foreach (bool il in new[] { false, true })
            {
                (string output, string? error) = Execute(app, FletRuntimeGrants.Create(app, env: ["FROG_GRANT_TEST_*"]), il);
                Assert.True(error is null, error);
                Assert.Equal("on\nunset\n", output);

                (_, string? refused) = Execute(app, FletRuntimeGrants.Create(app, env: ["HOME"]), il);
                Assert.Contains("FLET3006", refused);
                Assert.Contains($"the variable '{name}' is not among those granted (HOME)", refused);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    });

    [Theory(Timeout = Timeout)]
    [InlineData("HOME", "HOME", true)]
    [InlineData("HOME", "HOMEPATH", false)]
    [InlineData("HOME", "home", false)]
    [InlineData("FROG_*", "FROG_", true)]
    [InlineData("FROG_*", "FROG_X", true)]
    [InlineData("FROG_*", "FRO", false)]
    [InlineData("FROG_*", "XFROG_A", false)]
    public Task AVariableIsGrantedByNameOrPrefix(string pattern, string name, bool allowed) => Run(() =>
        Assert.Equal(allowed, FletRuntimeGrants.Create(_root, env: [pattern]).CheckEnv(name) is null));

    // ───────────────────────────── optional capabilities ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task AQuestionMarkMakesACapabilityOptional() => Run(() =>
    {
        FletPackageMetadata package = FletProjectManifest.ParsePackageManifest(
            "name weather\nversion 1.0.0\nlicense MIT\ncapabilities fs net?\n").Manifest!.Package;
        Assert.Equal(["net", "fs"], package.Capabilities);
        Assert.Equal(["net"], package.OptionalCapabilities);
        Assert.Equal(["fs"], package.RequiredCapabilities);
        Assert.False(FletProjectManifest.ParsePackageManifest("name w\nversion 1.0.0\ncapabilities gpu?\n").IsSuccess);
        Assert.False(FletProjectManifest.ParsePackageManifest("name w\nversion 1.0.0\ncapabilities net net?\n").IsSuccess);
        Assert.False(FletProjectManifest.ParsePackageManifest("name w\nversion 1.0.0\ncapabilities ?\n").IsSuccess);
    });

    [Fact(Timeout = Timeout)]
    public async Task APackageWorksWithoutTheOptionalCapabilityAProjectForbids()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, OptionalWeather("1.0.0"));
        string app = Project("app", "include std\nforbid net\ndependency weather ^1.0.0\n",
            ("main.flet", "import weather.{forecast};\nprint(forecast());\n"));

        FrogInstallReport report = await Install(app, registry, adding: ["weather"]);
        Assert.Equal([], report.Lock.Find("weather")!.GrantedCapabilities);
        Assert.Contains(report.Notices, notice => notice.Contains("weather 1.0.0 works without its optional 'net'", StringComparison.Ordinal));

        // The part that does without it compiles and runs …
        (string output, string? error) = Execute(app, FletRuntimeGrants.None, il: false);
        Assert.True(error is null, error);
        Assert.Equal("sunny\n", output);

        // … the part that needs it is refused by the forbid line, once.
        File.WriteAllText(Path.Combine(app, "main.flet"), "import weather.live.{fetch};\nprint(fetch(\"<a>\"));\n");
        Diagnostic refused = Assert.Single(Compile(Path.Combine(app, "main.flet"), new StringWriter()).Diagnostics);
        Assert.Equal("FLET1739", refused.Code);
        Assert.Contains("Package 'weather' 1.0.0 reaches module 'std.http'", refused.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnOptionalCapabilityNotGrantedRefusesOnlyTheCodeThatNeedsIt()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, OptionalWeather("1.0.0"));
        string app = Project("app", "include std\ndependency weather ^1.0.0\n",
            ("main.flet", "import weather.live.{fetch};\nprint(fetch(\"<a>\"));\n"));
        await Install(app, registry, adding: ["weather"]);
        // Granted when nothing forbids it, like any capability; taken back by hand here, as an older lock would have it.
        string lockPath = Path.Combine(app, "frog.lock");
        FletDependencyLock granted = FletDependencyLock.Read(File.ReadAllBytes(lockPath), out _)!;
        Assert.Equal(["net"], granted.Find("weather")!.GrantedCapabilities);
        FletLockedLibrary weather = granted.Find("weather")!;
        File.WriteAllBytes(lockPath, new FletDependencyLock(granted.Requires,
            [weather with { Capabilities = null }]).ToBytes());

        Diagnostic diagnostic = Assert.Single(Compile(Path.Combine(app, "main.flet"), new StringWriter()).Diagnostics);
        Assert.Equal("FLET1736", diagnostic.Code);
        Assert.Contains("declares it optional ('net?') and this project has not granted it", diagnostic.Message);

        File.WriteAllText(Path.Combine(app, "main.flet"), "import weather.{forecast};\nprint(forecast());\n");
        Assert.True(Compile(Path.Combine(app, "main.flet"), new StringWriter()).IsSuccess);
    }

    [Fact(Timeout = Timeout)]
    public async Task ResolverAndSearchCountOnlyRequiredCapabilities()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, OptionalWeather("1.0.0"));
        FrogPackageIndex index = (await registry.GetIndexAsync("weather"))!;
        FrogPublishedVersion published = Assert.Single(index.Versions);
        Assert.Equal(["net"], published.DeclaredCapabilities);
        Assert.Equal(["net"], published.DeclaredOptionalCapabilities);
        Assert.Empty(published.RequiredCapabilities);

        FletProjectForbids forbids = FletProjectManifest.Parse("include std\nforbid net\n").Manifest!.Forbids;
        FrogSearchFilter.Result result = await FrogSearchFilter.ApplyAsync(await registry.SearchAsync(""), forbids, registry);
        Assert.Equal("weather", Assert.Single(result.Shown).Name);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnIndexThatCallsARequiredCapabilityOptionalIsCaught()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", "include http;\nexport fun forecast(): String { return escapeHtml(\"sunny\"); }\n"));
        string app = Project("app", "include std\nforbid net\ndependency weather ^1.0.0\n", ("main.flet", "print(1);\n"));
        FrogForbiddenException refused = await Assert.ThrowsAsync<FrogForbiddenException>(() =>
            Install(app, new OptionalLyingRegistry(registry), adding: ["weather"]));
        Assert.Equal("net", refused.Forbid.Name);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "weather")));
    }

    // ───────────────────────────── edges the mutants found ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task UnrestrictedGrantsEverythingAndPathsAreTakenFromTheBaseFolder() => Run(() =>
    {
        Assert.Empty(FletRuntimeGrants.Unrestricted.Net!);
        Assert.Empty(FletRuntimeGrants.Unrestricted.Env!);
        Assert.Equal(Path.GetFullPath("x.txt"), FletRuntimeGrants.Unrestricted.FullPath("x.txt"));
        Assert.Equal(Path.Combine(_root, "x.txt"), FletRuntimeGrants.Create(_root).FullPath("x.txt"));
        Assert.Throws<ArgumentNullException>(() => FletRuntimeGrants.FromManifest(null!, out _));
        Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create(" "));
        Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create(_root, env: ["HO-ME"]));
        Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create(_root, readFolders: ["a\0b"]));
        Assert.Equal(["A"], FletRuntimeGrants.Create(_root, env: ["A"]).Env);
        Assert.Contains("is not a path: it holds a NUL character", FletRuntimeGrants.Create(_root, readFolders: ["."]).CheckRead("a\0b"));
    });

    [Fact(Timeout = Timeout)]
    public Task RefusalsSayWhatWasAskedAndWhatToAdd() => Run(() =>
    {
        Assert.Equal("the network (example.com) is not granted: add 'capability net \"example.com\"' to project.pad.",
            FletRuntimeGrants.None.CheckNet("example.com", null));
        Assert.Equal("the network (example.com:80) is not granted: add 'capability net \"example.com:80\"' to project.pad.",
            FletRuntimeGrants.None.CheckNet("example.com", 80));
        FletRuntimeGrants net = FletRuntimeGrants.Create(_root, net: ["localhost:1"]);
        Assert.StartsWith("other.org is not among the endpoints granted (localhost:1): add it to the 'capability net' line",
            net.CheckNet("other.org", null));
        Assert.StartsWith("other.org:80 is not among", net.CheckNet("other.org", 80));

        FletRuntimeGrants env = FletRuntimeGrants.Create(_root, env: ["HOME", "PATH"]);
        Assert.Null(env.CheckEnv("PATH"));
        Assert.Equal("the variable 'X' is not among those granted (HOME, PATH): add it to the 'capability env' line of project.pad.",
            env.CheckEnv("X"));

        Directory.CreateDirectory(Path.Combine(_root, "a"));
        Directory.CreateDirectory(Path.Combine(_root, "b"));
        FletRuntimeGrants read = FletRuntimeGrants.Create(_root, readFolders: ["a", "b"]);
        Assert.Equal("'b/x.txt' may only be read: it is in a 'capability fs-read' folder; add 'capability fs \"<folder>\"' to " +
            "project.pad to change it.", read.CheckWrite("b/x.txt"));
        Assert.EndsWith("add 'capability fs-read \"<folder>\" (or capability fs \"<folder>\")' to project.pad.", read.CheckRead("c.txt"));
        Assert.Equal("files are not granted: 'a.txt' cannot be written; add 'capability fs \"<folder>\"' to project.pad.",
            FletRuntimeGrants.None.CheckWrite("a.txt"));
        Assert.StartsWith("files are not granted: 'a.txt' cannot be read;", FletRuntimeGrants.None.CheckRead("a.txt"));
    });

    [Theory(Timeout = Timeout)]
    [InlineData("[::1]", "::1", null)]
    [InlineData("[::1]:80", "::1", 80)]
    [InlineData("localhost:1", "localhost", 1)]
    [InlineData("localhost:65535", "localhost", 65535)]
    [InlineData("https://x.org:*", "x.org", null)]
    [InlineData("https://api.org/v1/path", "api.org", 443)]
    [InlineData("ws://api.org", "api.org", 80)]
    [InlineData("*.example.com", "*.example.com", null)]
    [InlineData("a", "a", null)]
    public Task AnEndpointIsReadAsWritten(string word, string host, int? port) => Run(() =>
    {
        Assert.True(FletNetGrant.TryParse(word, out FletNetGrant? grant, out string? error), error);
        Assert.Equal(new FletNetGrant(host, port), grant);
    });

    [Theory(Timeout = Timeout)]
    [InlineData(":80")]
    [InlineData("localhost:65536")]
    [InlineData("*.")]
    [InlineData("://x.org")]
    [InlineData("https://")]
    public Task AMalformedEndpointIsRefused(string word) => Run(() =>
        Assert.False(FletNetGrant.TryParse(word, out _, out _)));

    [Fact(Timeout = Timeout)]
    public Task AWildcardNeedsAtLeastOneLabelBeforeTheDomain() => Run(() =>
    {
        FletNetGrant grant = new("*.example.com", null);
        Assert.False(grant.Matches(".example.com", 443));
        Assert.True(grant.Matches("a.example.com", 443));
    });

    [Fact(Timeout = Timeout)]
    public Task MoreThanFortyLinksInAPathAreRefused() => Run(() =>
    {
        string chain = Directory.CreateDirectory(Path.Combine(_root, "chain")).FullName;
        string[] folders = Enumerable.Range(0, 42).Select(index => Directory.CreateDirectory(Path.Combine(chain, "d" + index)).FullName).ToArray();
        try
        {
            for (int index = 0; index < 41; index++)
                Directory.CreateSymbolicLink(Path.Combine(folders[index], "n"), folders[index + 1]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return; // Windows without the privilege to create links.
        }
        FletRuntimeGrants grants = FletRuntimeGrants.Create(chain, readFolders: ["."]);
        string Through(int links) => Path.Combine(["d0", .. Enumerable.Repeat("n", links), "file.txt"]);
        Assert.Null(grants.CheckRead(Through(40)));
        Assert.Contains("cannot be resolved: too many links", grants.CheckRead(Through(41)));
    });

    [Fact(Timeout = Timeout)]
    public Task AGrantedFolderOrAPathThatLeadsToADeviceIsRefused() => Run(() =>
    {
        if (OperatingSystem.IsWindows())
            return; // Devices are names there, tested above.
        string app = Project("devices", "include std\n");
        Directory.CreateSymbolicLink(Path.Combine(app, "devices"), "/dev");
        ArgumentException folder = Assert.Throws<ArgumentException>(() => FletRuntimeGrants.Create(app, readFolders: ["devices"]));
        Assert.Contains("'devices' leads to a device ('/dev')", folder.Message);
        Assert.Equal("'devices/null' leads to a device ('/dev/null'), which is never granted.",
            FletRuntimeGrants.Create(app, readFolders: ["."]).CheckRead("devices/null"));
    });

    [Fact(Timeout = Timeout)]
    public Task StdFsWritesWithoutABomListsInOrderAndReportsWhatFails() => Run(() =>
    {
        string app = Project("stdfs-more", "include std\n", ("main.flet", """
            include std.fs as fs;
            fs.writeText("saves/b.txt", "é");
            fs.writeText("saves/a.txt", "a");
            print(fs.list("saves"));
            """));
        Directory.CreateDirectory(Path.Combine(app, "saves"));
        FletRuntimeGrants grants = FletRuntimeGrants.Create(app, writeFolders: ["saves"]);
        (string output, string? error) = Execute(app, grants, il: false);
        Assert.True(error is null, error);
        Assert.Equal("[a.txt, b.txt]\n", output);
        Assert.Equal([0xC3, 0xA9], File.ReadAllBytes(Path.Combine(app, "saves", "b.txt")));

        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.fs as fs;\nprint(fs.list(\"saves/a.txt\"));\n");
        Assert.Contains("'saves/a.txt' cannot be listed", Execute(app, grants, il: false).Error);
        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.fs as fs;\nfs.writeText(\"saves/none/a.txt\", \"x\");\n");
        Assert.Contains("'saves/none/a.txt' cannot be written", Execute(app, grants, il: false).Error);
        File.WriteAllText(Path.Combine(app, "main.flet"),
            "include std.fs as fs;\nfs.createFolder(\"saves/gen/deep\");\nfs.createFolder(\"saves/gen/deep\");\n" +
            "fs.writeText(\"saves/gen/deep/a.txt\", \"x\");\nprint(fs.list(\"saves/gen\"));\n");
        Assert.Equal(("[deep]\n", (string?)null), Execute(app, grants, il: false));
        Assert.Equal(("[deep]\n", (string?)null), Execute(app, grants, il: true));
        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.fs as fs;\nfs.createFolder(\"saves/a.txt\");\n");
        Assert.Contains("'saves/a.txt' cannot be created", Execute(app, grants, il: false).Error);
        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.fs as fs;\nfs.createFolder(\"elsewhere\");\n");
        Assert.NotNull(Execute(app, grants, il: false).Error);
        File.WriteAllText(Path.Combine(app, "main.flet"), "include std.env as env;\nprint(env.get(\"A=B\") ?? \"unset\");\n");
        (_, string? badName) = Execute(app, FletRuntimeGrants.Create(app, env: ["A*"]), il: false);
        Assert.Contains("FLET3002", badName);
        Assert.Contains("without '=' or NUL", badName);
    });

    [Fact(Timeout = Timeout)]
    public Task APortTheHostImposesIsNotCheckedAgainstTheGrantedPorts() => Run(() =>
    {
        string app = Project("imposed", "include std\n", ("main.flet",
            "include http;\nvar server = HttpServer();\nserver.listen(8099);\nserver.stop();\nprint(\"listened\");\n"));
        System.Net.Sockets.TcpListener probe = new(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int free = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new HttpFletModule(new FletEventLoop()) { PortOverride = free })
            .UseGrants(FletRuntimeGrants.Create(app, net: ["localhost:9000"]))
            .Build();
        string entry = Path.Combine(app, "main.flet");
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        using FletVirtualMachine vm = new(result.Module!, host);
        FletExecutionResult run = vm.Execute();
        Assert.True(run.IsSuccess, run.Error?.ToString());
        Assert.Equal("listened\n", output.ToString().ReplaceLineEndings("\n"));
    });

    [Fact(Timeout = Timeout)]
    public async Task AnIndexThatDisagreesWithTheArchiveOnCapabilitiesIsRefused()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("weather", "1.0.0", "net", "include http;\nexport fun forecast(): String { return escapeHtml(\"sunny\"); }\n"));
        string app = Project("app", "include std\ndependency weather ^1.0.0\n", ("main.flet", "print(1);\n"));
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(app, new OptionalLyingRegistry(registry), adding: ["weather"]));
        Assert.Contains("The registry index says weather 1.0.0 declares 'capabilities net?', but its archive declares " +
            "'capabilities net'", refused.Message);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "weather")));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static Task Run(Action body) => Task.Run(body);

    private FrogFolderRegistry Registry() => new(Path.Combine(_root, "registry"));

    private string Project(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), manifest);
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return directory;
    }

    private string Lib(string name, string version, string? capabilities, string source,
        params (string Path, string Content)[] more) =>
        Project($"{name}-{version}", $"name {name}\nversion {version}\nfroglet 0.1\nlicense MIT\ninclude std\n" +
            (capabilities is null ? "" : $"capabilities {capabilities}\n"), [($"{name}.flet", source), .. more]);

    /// <summary>weather: a pure forecast, and weather.live, which needs the network, behind an optional 'net?'.</summary>
    private string OptionalWeather(string version) => Lib("weather", version, "net?",
        "export fun forecast(): String { return \"sunny\"; }\n",
        (Path.Combine("weather", "live.flet"), "include http;\nexport fun fetch(t: String): String { return escapeHtml(t); }\n"));

    private static FletProjectManifest Manifest(string directory) =>
        FletProjectManifest.Parse(File.ReadAllText(Path.Combine(directory, "froglet.fletproj")),
            Path.Combine(directory, "froglet.fletproj")).Manifest!;

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(directory)).Archive, null);

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, IReadOnlyCollection<string>? adding = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Adding = adding ?? []
        });

    private static FletHost Host(TextWriter output, FletRuntimeGrants? grants = null)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new HttpFletModule(new FletEventLoop()))
            .AddModule(new StandardFsModule())
            .AddModule(new StandardEnvModule());
        if (grants is not null)
            builder.UseGrants(grants);
        return builder.Build();
    }

    private static FletCompilationResult Compile(string entry, TextWriter output) =>
        FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(Host(output));

    /// <summary>Runs the project's main.flet on the VM or on IL with these grants: what it printed, and its error.</summary>
    private static (string Output, string? Error) Execute(string app, FletRuntimeGrants grants, bool il)
    {
        string entry = Path.Combine(app, "main.flet");
        StringWriter output = new();
        FletHost host = Host(output, grants);
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        string? error = null;
        if (il)
        {
            FletIlModuleCompilationResult compiled = new FletIlCompiler(result.Module!, host).CompileModule();
            Assert.True(compiled.IsSuccess, compiled.FailureReason);
            using FletIlCompiledModule module = compiled.Module!;
            try
            {
                module.Initialize();
            }
            catch (Exception exception)
            {
                error = exception.ToString();
            }
        }
        else
        {
            using FletVirtualMachine vm = new(result.Module!, host);
            FletExecutionResult run = vm.Execute();
            if (!run.IsSuccess)
                error = run.Error?.ToString();
        }
        return (output.ToString().ReplaceLineEndings("\n"), error);
    }

    /// <summary>An index that marks every declared capability optional, whatever the archive says.</summary>
    private sealed class OptionalLyingRegistry(IFrogRegistry inner) : DelegatingRegistry(inner)
    {
        public override async Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
        {
            FrogPackageIndex? index = await base.GetIndexAsync(name, cancellationToken);
            return index is null ? null : index with
            {
                Versions = index.Versions.Select(version => version with { OptionalCapabilities = version.Capabilities }).ToArray()
            };
        }
    }
}
