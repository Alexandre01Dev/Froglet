using System.Security.Cryptography;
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
/// Packs (Docs/DESIGN-PACKS.md): a package with no code whose <c>packages { }</c> names the packages it brings. The
/// manifest and its refusals, resolution with packs, the lock's kind, what a project sees through a pack, the pack's
/// capabilities line as a bound at install and at publish, forbid lines, and the version bump hints.
/// </summary>
public sealed class FrogPackTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-pack-" + Guid.NewGuid().ToString("N"));

    public FrogPackTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── the manifest ─────────────────────────────

    [Fact]
    public void APackIsReadWithItsMembers()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(PackText("frogengine.gamekit", "0.1.0", "net",
            ("frogengine.gpu", "^0.3.0"), ("frogengine.audio", "^1.2.0")));

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        FletProjectManifest manifest = result.Manifest!;
        Assert.True(manifest.Package.IsPack);
        Assert.Equal("frogengine.gamekit", manifest.Package.Name);
        Assert.Equal(["net"], manifest.Package.Capabilities);
        Assert.Equal(["frogengine.audio", "frogengine.gpu"], manifest.Dependencies.Select(member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal("^0.3.0", manifest.Dependencies.Single(member => member.Name == "frogengine.gpu").Requirement);
    }

    [Fact]
    public void AProjectIsNotAPack()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("project alice.app {\n    dependencies { frogengine.gpu = \"^0.3.0\" }\n}\n");
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.False(result.Manifest!.Package.IsPack);
    }

    [Theory]
    [InlineData("    include std\n", "has no code")]
    [InlineData("    startup = \"main.flet\"\n", "has no code")]
    [InlineData("    native m\n", "no native code")]
    [InlineData("    forbid net\n", "cannot make it for its users")]
    [InlineData("    dependencies { frogengine.audio = \"^1.0.0\" }\n", "A pack lists what it brings")]
    [InlineData("    packages { json = \"^1.0.0\" }\n", "owner first")]
    [InlineData("    packages { frogengine.audio = \"git+https://example.com/audio.git\" }\n", "Git source")]
    [InlineData("    features { core.ecs = [runtime] }\n", "has no code")]
    [InlineData("    extensions = [\"ext/units\"]\n", "has no code")]
    [InlineData("    upstream { url = \"https://example.com/x\", version = \"1.0.0\" }\n", "no native code")]
    [InlineData("    edition = strict\n", "has no place in a pack")]
    public void APackRefusesWhatItCannotHold(string line, string reason)
    {
        string text = "pack frogengine.gamekit {\n    version = \"0.1.0\"\n    packages { frogengine.gpu = \"^0.3.0\" }\n" + line + "}\n";
        FletProjectManifestResult result = FletProjectManifest.Parse(text);

        Assert.False(result.IsSuccess);
        // One refusal, and nothing read past it.
        Diagnostic refusal = Assert.Single(result.Diagnostics);
        Assert.Equal(FletPackManifest.Code, refusal.Code);
        Assert.Contains(reason, refusal.Message);
        // On the offending line, where a person (and the language server) looks.
        Assert.Equal(4, refusal.Position.Line);
    }

    [Fact]
    public void APackDescribesItselfWithEveryDescribingSetting()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            pack frogengine.kit {
                version     = "1.0.0"
                froglet     = "0.1"
                description = "A kit"
                license     = "MIT"
                authors     = ["Ada", "Bea"]
                repository  = "https://example.com/kit"
                keywords    = ["games", "kit"]
                registry    = "https://frogpkg.example/"
                capabilities net, fs
                packages { frogengine.gpu = "^0.3.0" }
            }
            """);

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(["net", "fs"], result.Manifest!.Package.Capabilities);
        Assert.Equal("A kit", result.Manifest.Package.Description);
        Assert.Equal(["frogengine.gpu"], result.Manifest.Dependencies.Select(member => member.Name));
    }

    [Theory]
    [InlineData("pack \"frogengine.kit\" {\n    packages { frogengine.gpu = \"^0.3.0\" }\n}\n", "The pack's name is written without quotes: pack frogengine.gamekit")]
    [InlineData("project \"weather\" {\n}\n", "The project's name is written without quotes: project weather")]
    [InlineData("pack frogengine.kit\n    version = \"1.0.0\"\n}\n", "Expected '{' after 'pack frogengine.kit'.")]
    [InlineData("pack\n", "Expected '{' after 'pack'.")]
    public void AMalformedHeaderSaysWhichHeader(string text, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void AProjectHasNoPackagesBlock()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("project alice.app {\n    packages { frogengine.gpu = \"^0.3.0\" }\n}\n");
        Diagnostic refusal = Assert.Single(result.Diagnostics);
        Assert.Equal(FletPackManifest.Code, refusal.Code);
        Assert.Contains("Only a pack", refusal.Message);
    }

    [Fact]
    public void AnEmptyPackLoadsButIsNotPublished()
    {
        // frog new --kind pack makes one, frog add fills it: loading it is fine, publishing it is not.
        FletProjectManifestResult result = FletProjectManifest.Parse(
            "pack frogengine.gamekit {\n    version = \"0.1.0\"\n    license = \"MIT\"\n    packages { }\n}\n");
        Assert.Empty(result.Diagnostics);
        FletPackageMetadata pack = result.Manifest!.Package;
        Assert.True(pack.IsPack);
        Assert.Empty(pack.Dependencies);
        FrogPackageException refusal = Assert.Throws<FrogPackageException>(() => FrogPublishRules.Validate(pack, [FletProjectManifest.DefaultFileName]));
        Assert.Equal("'frogengine.gamekit' is a pack that brings no package yet.", refusal.Message);
    }

    [Fact]
    public void APackIsNamed()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("pack {\n    packages { frogengine.gpu = \"^0.3.0\" }\n}\n");
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message.Contains("pack owner.name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    public void APackBringsAtMostSixtyFourPackages(int count, bool accepted)
    {
        (string, string)[] members = [.. Enumerable.Range(0, count).Select(index => ($"frogengine.m{index:D2}", "^1.0.0"))];
        FletProjectManifestResult result = FletProjectManifest.Parse(PackText("frogengine.big", "0.1.0", null, members));

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
            Assert.Equal("FLET1525", Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void TheLineFormatHasNoPacks()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("name frogengine.gamekit\npack\ndependency frogengine.gpu ^0.3.0\n",
            FletProjectManifest.LegacyFileName);
        Diagnostic refusal = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == FletPackManifest.Code);
        Assert.Contains("written in the project block", refusal.Message);
        Assert.Equal(2, refusal.Position.Line);
    }

    [Fact]
    public void AddAndRemoveEditThePacksPackagesBlock()
    {
        string text = PackText("frogengine.gamekit", "0.1.0", null, ("frogengine.gpu", "^0.3.0"));
        string added = FrogManifestEditor.SetDependency(text, "frogengine.audio", "^1.0.0");
        Assert.Contains("frogengine.audio = \"^1.0.0\"", added);
        Assert.DoesNotContain("dependencies", added);
        Assert.Single(added.Split("packages {")[1..]); // into the block that is there
        FletProjectManifest manifest = FletProjectManifest.Parse(added).Manifest!;
        Assert.Equal(["frogengine.audio", "frogengine.gpu"], manifest.Dependencies.Select(member => member.Name).Order(StringComparer.Ordinal));

        string removed = FrogManifestEditor.RemoveDependency(added, "frogengine.gpu", out bool found);
        Assert.True(found);
        Assert.Equal(["frogengine.audio"], FletProjectManifest.Parse(removed).Manifest!.Dependencies.Select(member => member.Name));

        // A pack without its block gets one, named for a pack.
        string bare = "pack frogengine.gamekit {\n    version = \"0.1.0\"\n}\n";
        string first = FrogManifestEditor.SetDependency(bare, "frogengine.audio", "^1.0.0");
        Assert.Contains("packages { frogengine.audio = \"^1.0.0\" }", first);
        Assert.True(FletProjectManifest.Parse(first).IsSuccess);
        // And a project keeps its dependencies.
        Assert.Contains("dependencies {", FrogManifestEditor.SetDependency("project alice.app {\n}\n", "frogengine.audio", "^1.0.0"));
    }

    // ───────────────────────────── resolution and the lock ─────────────────────────────

    [Fact]
    public async Task TwoPacksSharingAMemberResolveItOnce()
    {
        Index index = new Index()
            .Add("frogengine.gpu", "0.3.0").Add("frogengine.gpu", "0.3.4").Add("frogengine.gpu", "0.4.0")
            .Add("frogengine.audio", "1.2.0")
            .Pack("frogengine.gamekit", "1.0.0", ("frogengine.gpu", "^0.3.0"), ("frogengine.audio", "^1.0.0"))
            .Pack("frogengine.render", "1.0.0", ("frogengine.gpu", "^0.3.2"));

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("frogengine.gamekit", "^1.0.0"), ("frogengine.render", "^1.0.0")), index);

        Assert.Equal("0.3.4", resolution.Packages.Single(package => package.Name == "frogengine.gpu").Version);
        FletDependencyLock graph = resolution.ToLock();
        Assert.True(graph.Find("frogengine.gamekit")!.IsPack);
        Assert.False(graph.Find("frogengine.gpu")!.IsPack);
        Assert.Null(graph.Find("frogengine.gamekit")!.Capabilities);
    }

    [Fact]
    public async Task AConflictWithAPacksRangeNamesThePack()
    {
        Index index = new Index()
            .Add("frogengine.gpu", "0.3.0").Add("frogengine.gpu", "0.4.0")
            .Pack("frogengine.gamekit", "1.0.0", ("frogengine.gpu", "^0.3.0"));

        FrogResolutionException refused = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("frogengine.gamekit", "^1.0.0"), ("frogengine.gpu", "^0.4.0")), index));

        Assert.Contains("frogengine.gamekit 1.0.0 (pack)", refused.Message);
        Assert.Contains("frog update frogengine.gamekit", refused.Hint);
        Assert.Contains("not overridden", refused.Hint);
    }

    [Fact]
    public async Task APackInsideAPackResolves()
    {
        Index index = new Index()
            .Add("frogengine.gpu", "0.3.0")
            .Pack("frogengine.render", "1.0.0", ("frogengine.gpu", "^0.3.0"))
            .Pack("frogengine.gamekit", "1.0.0", ("frogengine.render", "^1.0.0"));

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("frogengine.gamekit", "^1.0.0")), index);
        Assert.Equal(["frogengine.gamekit", "frogengine.gpu", "frogengine.render"], resolution.Packages.Select(package => package.Name).Order(StringComparer.Ordinal));
        Assert.True(resolution.ToLock().Find("frogengine.render")!.IsPack);
    }

    [Fact]
    public void TheLockKeepsAPacksKind()
    {
        FletDependencyLock graph = new(
            new Dictionary<string, string> { ["frogengine.gamekit"] = "^1.0.0" },
            [
                new FletLockedLibrary("frogengine.gamekit", "1.0.0", Integrity("a"), null,
                    new Dictionary<string, string> { ["frogengine.gpu"] = "0.3.0" }) { Kind = FletLockedLibrary.PackKind },
                new FletLockedLibrary("frogengine.gpu", "0.3.0", Integrity("b"), null, new Dictionary<string, string>(), ["ffi"])
            ]);

        byte[] bytes = graph.ToBytes();
        Assert.Contains("\"kind\": \"pack\"", Encoding.UTF8.GetString(bytes));
        Assert.Single(Encoding.UTF8.GetString(bytes).Split("\"kind\"")[1..]);
        FletDependencyLock read = FletDependencyLock.Read(bytes, out string? error)!;
        Assert.Null(error);
        Assert.True(read.Find("frogengine.gamekit")!.IsPack);
        Assert.False(read.Find("frogengine.gpu")!.IsPack);
        Assert.Equal(bytes, read.ToBytes());

        // A kind this frog does not know is refused rather than taken for a library.
        string unknown = Encoding.UTF8.GetString(bytes).Replace("\"kind\": \"pack\"", "\"kind\": \"bundle\"");
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(unknown), out string? refusal));
        Assert.Contains("invalid kind for 'frogengine.gamekit'", refusal);
        // So is a kind that is not a string.
        string number = Encoding.UTF8.GetString(bytes).Replace("\"kind\": \"pack\"", "\"kind\": 1");
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(number), out string? notText));
        Assert.Contains("invalid kind", notText);
    }

    // ───────────────────────────── install, visibility, the bound ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task AProjectImportsThePacksPackagesButNotThePack()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.text", "1.0.0", null));
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null, ("frogengine.text", "^1.0.0")));
        await Publish(registry, Lib("frogengine.whisper", "1.0.0", null));
        await Publish(registry, Pack("frogengine.voices", "1.0.0", null, ("frogengine.shout", "^1.0.0"), ("frogengine.whisper", "^1.0.0")));
        string app = App("frogengine.voices", "import frogengine.shout.{shout};\nimport frogengine.whisper.{whisper};\nprint(shout(\"a\") + whisper(\"b\"));\n");

        FrogInstallReport report = await Install(app, registry);

        Assert.True(report.Lock.Find("frogengine.voices")!.IsPack);
        Assert.Equal("[a][b]\n", Run(Path.Combine(app, "main.flet")));

        // A member's own dependency is not the project's to import.
        File.WriteAllText(Path.Combine(app, "hidden.flet"), "import frogengine.text.{text};\nprint(text(\"c\"));\n");
        Assert.Contains(Compile(Path.Combine(app, "hidden.flet")).Diagnostics, diagnostic => diagnostic.Code == "FLET1734");

        // The pack itself has no code.
        File.WriteAllText(Path.Combine(app, "pack.flet"), "import frogengine.voices.{voices};\nprint(1);\n");
        Diagnostic pack = Assert.Single(Compile(Path.Combine(app, "pack.flet")).Diagnostics);
        Assert.Equal("FLET1748", pack.Code);
        Assert.Equal("'frogengine.voices' is a pack and has no code: import its packages (frogengine.shout, frogengine.whisper) " +
                     "by their own names.", pack.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task APackInsideAPackShowsItsPackages()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        await Publish(registry, Pack("frogengine.voices", "1.0.0", null, ("frogengine.shout", "^1.0.0")));
        await Publish(registry, Pack("frogengine.kit", "1.0.0", null, ("frogengine.voices", "^1.0.0")));
        string app = App("frogengine.kit", "import frogengine.shout.{shout};\nprint(shout(\"a\"));\n");

        await Install(app, registry);
        Assert.Equal("[a]\n", Run(Path.Combine(app, "main.flet")));
    }

    [Fact(Timeout = Timeout)]
    public async Task PacksNestMoreThanFourDeepAreRefused()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        string inner = "frogengine.shout";
        for (int level = 1; level <= 5; level++)
        {
            string name = $"frogengine.p{level}";
            // The outermost also brings a library directly: the deepest chain is what counts.
            await Publish(registry, level == 5
                ? Pack(name, "1.0.0", null, (inner, "^1.0.0"), ("frogengine.shout", "^1.0.0"))
                : Pack(name, "1.0.0", null, (inner, "^1.0.0")));
            inner = name;
        }

        await Install(App("frogengine.p4", "print(1);\n"), registry);
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(App("frogengine.p5", "print(1);\n"), registry));
        Assert.Contains("more than 4 deep", refused.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageOverThePacksBoundIsRefusedAtInstall()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.geo", "1.0.0", null));
        await Publish(registry, Lib("frogengine.weather", "1.0.0", null, ("frogengine.geo", "^1.0.0")));
        await Publish(registry, Pack("frogengine.kit", "1.0.0", null, ("frogengine.weather", "^1.0.0")));
        // After the pack: a member's own dependency starts to reach the network.
        await Publish(registry, Lib("frogengine.geo", "1.1.0", "net"));
        bool asked = false;

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(App("frogengine.kit", "print(1);\n"), registry, allowed: ["net"], confirm: _ => asked = true));

        Assert.Contains("frogengine.geo 1.1.0 wants 'net'", refused.Message);
        Assert.Contains("the pack frogengine.kit 1.0.0", refused.Message);
        Assert.Contains("frogengine.kit 1.0.0 → frogengine.weather 1.0.0 → frogengine.geo 1.1.0", refused.Message);
        Assert.False(asked);
    }

    [Fact(Timeout = Timeout)]
    public async Task APackWithinItsBoundIsGrantedMemberByMember()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.weather", "1.0.0", "net"));
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        await Publish(registry, Pack("frogengine.kit", "1.0.0", "net", ("frogengine.weather", "^1.0.0"), ("frogengine.shout", "^1.0.0")));

        string app = App("frogengine.kit", "import frogengine.shout.{shout};\nprint(shout(\"a\"));\n");
        FrogInstallReport report = await Install(app, registry, allowed: ["net"]);

        Assert.Equal(["net"], report.Lock.Find("frogengine.weather")!.GrantedCapabilities);
        Assert.Empty(report.Lock.Find("frogengine.shout")!.GrantedCapabilities);
        Assert.Null(report.Lock.Find("frogengine.kit")!.Capabilities);
        // The pack declares net and is granted nothing: it has no code to hold to it, so that is no FLET1737.
        Assert.Equal("[a]\n", Run(Path.Combine(app, "main.flet")));
    }

    [Fact(Timeout = Timeout)]
    public async Task AnIndexThatHidesAPacksKindIsCaughtByItsArchive()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        await Publish(registry, Pack("frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(App("frogengine.kit", "print(1);\n"), new KindHidingRegistry(registry)));
        Assert.Contains("The registry index says frogengine.kit 1.0.0 is a library, but its archive is a pack.", refused.Message);
        Assert.Contains("tampered with", refused.Hint);
    }

    [Fact(Timeout = Timeout)]
    public async Task ForbidLinesReachThroughAPack()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Lib("frogengine.weather", "1.0.0", "net"));
        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        await Publish(registry, Pack("frogengine.kit", "1.0.0", "net", ("frogengine.weather", "^1.0.0"), ("frogengine.shout", "^1.0.0")));

        FrogForbiddenException capability = await Assert.ThrowsAsync<FrogForbiddenException>(() =>
            Install(App("frogengine.kit", "print(1);\n", "forbid net\n"), registry, allowed: ["net"]));
        Assert.Equal(FletForbidKind.Capability, capability.Forbid.Kind);

        FrogForbiddenException member = await Assert.ThrowsAsync<FrogForbiddenException>(() =>
            Install(App("frogengine.kit", "print(1);\n", "forbid package frogengine.shout\n"), registry, allowed: ["net"]));
        Assert.Equal("frogengine.shout", member.Package);
    }

    // ───────────────────────────── publishing ─────────────────────────────

    [Theory]
    [InlineData("kit.flet")]
    [InlineData("kit.fleti")]
    [InlineData("native/kit.c")]
    public void APackWithCodeIsNotPublished(string file)
    {
        string pack = Pack("frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0"));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(pack, file))!);
        File.WriteAllText(Path.Combine(pack, file), "export fun f(): Int { return 1; }\n");

        FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(pack)));
        Assert.Contains($"'frogengine.kit' is a pack, and a pack has no code, but its archive holds '{file}'", refused.Message);
        Assert.Contains("a package of its own", refused.Hint);
    }

    [Fact(Timeout = Timeout)]
    public async Task TheFolderRegistryChecksAPacksPackages()
    {
        FrogFolderRegistry registry = Registry();
        FrogPackageException missing = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Publish(registry, Pack("frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0"))));
        Assert.Contains("does not have", missing.Message);

        await Publish(registry, Lib("frogengine.shout", "1.0.0", null));
        FrogPublishedVersion published = await Publish(registry, Pack("frogengine.kit", "1.0.0", null, ("frogengine.shout", "^1.0.0")));
        Assert.True(published.IsPack);
        FrogPackageIndex index = (await registry.GetIndexAsync("frogengine.kit"))!;
        Assert.True(index.Versions.Single().IsPack);
        Assert.Equal("^1.0.0", index.Versions.Single().Dependencies["frogengine.shout"]);
        Assert.Contains(await registry.SearchAsync("kit"), hit => hit.Name == "frogengine.kit" && hit.Kind == FrogPublishedVersion.PackKind);
    }

    [Fact]
    public async Task APacksPackagesMustBePublishedUnderTheirNameUnyankedAndWithinItsCapabilities()
    {
        Index index = new Index()
            .Add("frogengine.gpu", "0.3.0", capabilities: ["ffi"])
            .Add("frogengine.old", "1.0.0", yanked: true)
            .Add("paged_map", "1.0.0").Move("paged_map", "frogengine.paged_map")
            .Add("frogengine.audio", "0.9.0", yanked: true).Add("frogengine.audio", "1.0.0")
            .Add("frogengine.mixer", "1.0.0", capabilities: ["fs"], dependencies: [])
            .Add("frogengine.sound", "1.0.0", dependencies: [("frogengine.mixer", "^1.0.0")])
            .Add("frogengine.geo", "1.0.0").Add("frogengine.geo", "2.0.0")
            .Add("frogengine.left", "1.0.0", dependencies: [("frogengine.geo", "^1.0.0")])
            .Add("frogengine.right", "1.0.0", dependencies: [("frogengine.geo", "^2.0.0")]);

        // A yanked version beside one that fits is no obstacle.
        FrogResolution fine = await FrogPackRules.CheckMembersAsync("frogengine.kit",
            Version(["ffi"], ("frogengine.gpu", "^0.3.0"), ("frogengine.audio", ">=0.9.0")), index);
        Assert.Equal(["ffi"], FrogPackRules.Union(fine));
        Assert.Equal("1.0.0", fine.Packages.Single(package => package.Name == "frogengine.audio").Version);

        await Refused("asks 'frogengine.audio' for '^^1', which is not a version range", Version(null, ("frogengine.audio", "^^1")));
        FrogPackageException ghost = await Refused("brings 'frogengine.ghost', which this registry does not have", Version(null, ("frogengine.ghost", "^1.0.0")));
        Assert.Contains("frog search frogengine.ghost", ghost.Hint);
        await Refused("asks 'frogengine.old' for ^1.0.0, and no published version that is not yanked fits", Version(null, ("frogengine.old", "^1.0.0")));
        FrogPackageException moved = await Refused("brings 'paged_map', an old name of 'frogengine.paged_map'", Version(null, ("paged_map", "^1.0.0")));
        Assert.Contains("Write 'frogengine.paged_map'", moved.Hint);
        await Refused("no published version that is not yanked fits", Version(null, ("frogengine.audio", "^2.0.0")));
        FrogPackageException capabilities = await Refused("brings packages that use 'ffi', which its capabilities line does not declare: " +
            "frogengine.gpu 0.3.0 [ffi].", Version(null, ("frogengine.gpu", "^0.3.0"), ("frogengine.audio", "^1.0.0")));
        Assert.StartsWith("Write 'capabilities ffi' in the pack", capabilities.Hint);
        // The bound covers a member's own dependencies.
        FrogPackageException deep = await Refused("'fs'", Version(null, ("frogengine.sound", "^1.0.0")));
        Assert.Contains("frogengine.mixer 1.0.0", deep.Message);
        // Members that cannot be installed together say so, and who asks for what.
        FrogPackageException together = await Refused("The packages of the pack 'frogengine.kit' cannot be installed together.",
            Version(null, ("frogengine.left", "^1.0.0"), ("frogengine.right", "^1.0.0")));
        Assert.Contains("frogengine.geo", together.Message.Split("together.")[1]);
        return;

        async Task<FrogPackageException> Refused(string expected, FrogPublishedVersion pack)
        {
            FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
                FrogPackRules.CheckMembersAsync("frogengine.kit", pack, index));
            Assert.Contains(expected, refused.Message);
            return refused;
        }
    }

    [Theory]
    [InlineData("0.1.0", "0.1.1", "a = ^1.0.0", "a = ^1.0.0", null)]
    [InlineData("0.1.0", "0.1.1", "a = ^1.0.0", "a = ^1.0.0; b = ^1.0.0", null)] // before 1.0, a patch step is the compatible one
    [InlineData("0.1.0", "0.1.1", "a = ^1.0.0; b = ^1.0.0", "a = ^1.0.0", "0.2.0")]
    [InlineData("0.1.0", "0.2.0", "a = ^1.0.0; b = ^1.0.0", "a = ^1.0.0", null)]
    [InlineData("1.0.0", "1.0.1", "a = ^0.3.0", "a = ^0.4.0", "2.0.0")]
    [InlineData("1.0.0", "1.0.1", "a = ^0.3.0", "a = ^0.3.5", null)]
    [InlineData("1.0.0", "1.0.1", "a = ^1.0.0", "a = ^1.0.0; b = ^1.0.0", "1.1.0")]
    [InlineData("1.0.0", "1.1.0", "a = ^1.0.0", "a = ^1.0.0; b = ^1.0.0", null)]
    [InlineData("1.0.0", "1.1.0", "a = ^1.0.0", "a = ^2.0.0", "2.0.0")]
    [InlineData("1.0.0", "2.0.0", "a = ^1.0.0", "", null)]
    public void APacksVersionBumpIsCheckedAgainstItsChanges(string before, string after, string previous, string next, string? suggested)
    {
        string? warning = FrogPackRules.BumpWarning(VersionOf(before, previous), VersionOf(after, next));
        if (suggested is null)
        {
            Assert.Null(warning);
            return;
        }
        Assert.NotNull(warning);
        Assert.Contains($"{suggested} says so", warning);
        Assert.StartsWith($"{after} after {before}", warning);
    }

    [Theory]
    [InlineData("a = ^1.0.0; b = ^1.0.0; c = ^1.0.0", "a = ^1.0.0", FrogPackRules.Bump.Major, "b is no longer in the pack, so code that imports it stops compiling")]
    [InlineData("a = ^0.3.0; b = ^1.0.0", "a = ^0.4.0; b = ^2.0.0", FrogPackRules.Bump.Major, "a moves from ^0.3.0 to ^0.4.0, another line of versions whose API may differ")]
    [InlineData("a = ^1.0.0", "a = ^1.0.0; c = ^1.0.0; d = ^1.0.0", FrogPackRules.Bump.Minor, "c joins the pack")]
    [InlineData("a = *", "a = *", FrogPackRules.Bump.Patch, null)]
    [InlineData("a = ^0", "a = ^1", FrogPackRules.Bump.Major, "a moves from ^0 to ^1, another line of versions whose API may differ")]
    [InlineData("a = ^0.3.0", "a = ~0.3.2", FrogPackRules.Bump.Patch, null)]
    public void TheBumpAPackNeedsNamesItsFirstChange(string previous, string next, FrogPackRules.Bump bump, string? reason)
    {
        Assert.Equal((bump, reason), FrogPackRules.Needed(VersionOf("1.0.0", previous).Dependencies, VersionOf("1.0.0", next).Dependencies));
    }

    [Fact]
    public async Task UpdateInAPacksFolderListsPackagesPastTheirRange()
    {
        Index index = new Index()
            .Add("frogengine.gpu", "0.3.0").Add("frogengine.gpu", "0.4.0")
            .Add("frogengine.audio", "1.2.0").Add("frogengine.audio", "1.3.0")
            .Add("frogengine.net", "1.0.0").Add("frogengine.net", "2.0.0", yanked: true)
            .Add("frogengine.anim", "1.2.0").Add("frogengine.anim", "1.3.0");

        IReadOnlyList<FrogPackRules.Outdated> outdated = await FrogPackRules.OutsideRangesAsync(new Dictionary<string, string>
        {
            ["frogengine.gpu"] = "^0.3.0",
            ["frogengine.audio"] = "^1.0.0",
            ["frogengine.net"] = "^1.0.0",
            ["frogengine.ghost"] = "^1.0.0",
            ["frogengine.anim"] = "~1.2.0",
            ["frogengine.broken"] = "^^1"
        }, index);

        // In name order; a range on the same line of versions (~1.2 → ^1.3.0) is no breaking change.
        Assert.Equal([
            new FrogPackRules.Outdated("frogengine.anim", "~1.2.0", "1.3.0", FrogPackRules.Bump.Patch),
            new FrogPackRules.Outdated("frogengine.gpu", "^0.3.0", "0.4.0", FrogPackRules.Bump.Major)
        ], outdated);
    }

    // ───────────────────────────── the example ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task TheExamplePackInstallsAndRuns()
    {
        string example = Path.Combine(RepositoryRoot(), "Examples", "FrogPackages", "packs");
        string work = Path.Combine(_root, "example");
        CopyFolder(example, work);
        FrogFolderRegistry registry = Registry();
        foreach (string library in (string[])["words", "count", "letters", "banner"])
            await Publish(registry, Path.Combine(work, "libraries", library));
        FrogPublishedVersion pack = await Publish(registry, Path.Combine(work, "toolkit"));
        Assert.True(pack.IsPack);

        string app = Path.Combine(work, "app");
        FrogInstallReport report = await Install(app, registry);

        Assert.True(report.Lock.Find("demo.toolkit")!.IsPack);
        Assert.Equal(["demo.banner", "demo.count", "demo.letters", "demo.toolkit", "demo.words"],
            report.Lock.Packages.Select(package => package.Name));
        Assert.Equal("------------\ndemo.toolkit\n------------\n[1 pack] [3 packages]\n", Run(Path.Combine(app, "main.flet")));
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static string Integrity(string seed) => FletDependencyLock.FormatIntegrity(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));

    private static IReadOnlyList<FletProjectDependency> Roots(params (string Name, string Range)[] roots) =>
        FrogPackageResolverTests.Roots(roots);

    private static FrogPublishedVersion Version(IReadOnlyList<string>? capabilities, params (string Name, string Range)[] members) =>
        new("1.0.0", Integrity("pack"), members.ToDictionary(member => member.Name, member => member.Range),
            Capabilities: capabilities, Kind: FrogPublishedVersion.PackKind);

    /// <summary>A pack version whose members are written <c>a = ^1.0.0; b = ^2.0.0</c>.</summary>
    private static FrogPublishedVersion VersionOf(string version, string members) =>
        new(version, Integrity(version), members.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(member => member.Split('=', StringSplitOptions.TrimEntries))
            .ToDictionary(pair => pair[0], pair => pair[1]), Kind: FrogPublishedVersion.PackKind);

    private static string PackText(string name, string version, string? capabilities, params (string Name, string Range)[] members) =>
        $"pack {name} {{\n    version = \"{version}\"\n    froglet = \"0.1\"\n    license = \"MIT\"\n" +
        (capabilities is null ? "" : $"    capabilities {capabilities}\n") +
        "    packages {\n" + string.Concat(members.Select(member => $"        {member.Name} = \"{member.Range}\"\n")) + "    }\n}\n";

    private FrogFolderRegistry Registry() => new(Path.Combine(_root, "registry"));

    private string Folder(string name)
    {
        string directory = Path.Combine(_root, "projects", name);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private string Lib(string name, string version, string? capabilities, params (string Name, string Range)[] dependencies)
    {
        string directory = Folder($"{name}-{version}");
        File.WriteAllText(Path.Combine(directory, FletProjectManifest.LegacyFileName),
            $"name {name}\nversion {version}\nfroglet 0.1\nlicense MIT\ninclude std\n" +
            (capabilities is null ? "" : $"capabilities {capabilities}\n") +
            string.Concat(dependencies.Select(dependency => $"dependency {dependency.Name} {dependency.Range}\n")));
        File.WriteAllText(Path.Combine(directory, FletPackageNaming.ShortName(name) + ".flet"),
            $"export fun {FletPackageNaming.ShortName(name)}(word: String): String {{\n    return \"[\" + word + \"]\";\n}}\n");
        return directory;
    }

    private string Pack(string name, string version, string? capabilities, params (string Name, string Range)[] members)
    {
        string directory = Folder($"{name}-{version}");
        File.WriteAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName), PackText(name, version, capabilities, members));
        return directory;
    }

    private string App(string dependency, string main, string forbid = "")
    {
        string directory = Folder("app");
        File.WriteAllText(Path.Combine(directory, FletProjectManifest.LegacyFileName), $"include std\n{forbid}dependency {dependency} ^1.0.0\n");
        File.WriteAllText(Path.Combine(directory, "main.flet"), main);
        return directory;
    }

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(directory)).Archive, null);

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, IReadOnlyCollection<string>? allowed = null,
        Func<IReadOnlyList<FrogCapabilityRequest>, bool>? confirm = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            AllowedCapabilities = allowed ?? [],
            ConfirmCapabilities = confirm
        });

    private static FletCompilationResult Compile(string entry)
    {
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true).Build();
        return FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
    }

    private static string Run(string entry)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().Replace("\r\n", "\n");
    }

    /// <summary>A registry whose index says nothing of kinds, as an older or a dishonest one may.</summary>
    private sealed class KindHidingRegistry(IFrogRegistry inner) : DelegatingRegistry(inner)
    {
        public override async Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
        {
            FrogPackageIndex? index = await base.GetIndexAsync(name, cancellationToken);
            return index is null ? null : index with { Versions = index.Versions.Select(version => version with { Kind = null }).ToArray() };
        }
    }

    /// <summary>An index in memory, with what a registry records of each version: capabilities, kind, yanks and moves.</summary>
    private sealed class Index : IFrogIndexSource
    {
        private readonly Dictionary<string, List<FrogPublishedVersion>> _versions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _moved = new(StringComparer.Ordinal);

        public Index Add(string name, string version, IReadOnlyList<string>? capabilities = null, bool yanked = false,
            (string Name, string Range)[]? dependencies = null, string? kind = null)
        {
            if (!_versions.TryGetValue(name, out List<FrogPublishedVersion>? versions))
                _versions[name] = versions = [];
            versions.Add(new FrogPublishedVersion(version, Integrity(name + "@" + version),
                (dependencies ?? []).ToDictionary(dependency => dependency.Name, dependency => dependency.Range),
                Yanked: yanked, Capabilities: capabilities, Kind: kind));
            return this;
        }

        public Index Pack(string name, string version, params (string Name, string Range)[] members) =>
            Add(name, version, dependencies: members, kind: FrogPublishedVersion.PackKind);

        public Index Move(string name, string target)
        {
            _moved[name] = target;
            return this;
        }

        public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_versions.TryGetValue(name, out List<FrogPublishedVersion>? versions) || _moved.ContainsKey(name)
                ? new FrogPackageIndex(name, versions ?? [], MovedTo: _moved.GetValueOrDefault(name))
                : null);
    }
}
