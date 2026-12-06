using System.Security.Cryptography;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>Version ranges, resolution (diamonds, conflicts, backtracking, locks) and the lockfile format.</summary>
public sealed class FrogPackageResolverTests
{
    // ───────────────────────────── ranges ─────────────────────────────

    [Theory]
    [InlineData("^1.2.3", "1.2.3", true)]
    [InlineData("^1.2.3", "1.9.0", true)]
    [InlineData("^1.2.3", "2.0.0", false)]
    [InlineData("^1.2.3", "1.2.2", false)]
    [InlineData("^0.2.3", "0.2.9", true)]
    [InlineData("^0.2.3", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.3", true)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData("^1.2", "1.2.0", true)]
    [InlineData("^1", "1.99.0", true)]
    [InlineData("~1.2.3", "1.2.9", true)]
    [InlineData("~1.2.3", "1.3.0", false)]
    [InlineData("~1.2", "1.2.0", true)]
    [InlineData("~1", "1.5.0", true)]
    [InlineData("~1", "2.0.0", false)]
    [InlineData("1.2.x", "1.2.7", true)]
    [InlineData("1.2.*", "1.3.0", false)]
    [InlineData("1.x", "1.8.1", true)]
    [InlineData("*", "4.0.0", true)]
    [InlineData("1.2", "1.2.5", true)]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("=1.2.3", "1.2.4", false)]
    [InlineData(">=1.2.0 <1.5.0", "1.4.9", true)]
    [InlineData(">=1.2.0 <1.5.0", "1.5.0", false)]
    [InlineData(">= 1.2.0", "3.0.0", true)]
    [InlineData(">1.2", "1.2.9", false)]
    [InlineData(">1.2", "1.3.0", true)]
    [InlineData("<=1.2", "1.2.9", true)]
    [InlineData("<1.2", "1.1.9", true)]
    [InlineData("<1.2", "1.2.0", false)]
    [InlineData("1.2.0 - 1.4.0", "1.4.0", true)]
    [InlineData("1.2.0 - 1.4", "1.4.7", true)]
    [InlineData("1.2.0 - 1.4", "1.5.0", false)]
    [InlineData("^1.0.0 || ^3.0.0", "3.1.0", true)]
    [InlineData("^1.0.0 || ^3.0.0", "2.1.0", false)]
    // npm prerelease rule: only a range naming a prerelease of that exact release line allows one.
    [InlineData("^1.2.0", "1.3.0-beta.1", false)]
    [InlineData("^1.2.0", "2.0.0-rc.1", false)]
    [InlineData(">=1.3.0-beta.1 <2.0.0", "1.3.0-beta.2", true)]
    [InlineData(">=1.3.0-beta.1 <2.0.0", "1.4.0-beta.1", false)]
    [InlineData("^1.3.0-beta.1", "1.3.0", true)]
    [InlineData("1.2.3+build.5", "1.2.3", true)]
    // Only an upper bound past the largest number is refused: these need none.
    [InlineData("=2147483647.0.0", "2147483647.0.0", true)]
    [InlineData(">=2147483647", "2147483647.1.0", true)]
    [InlineData("<2147483647", "2147483646.9.9", true)]
    [InlineData("^1.2147483647.0", "1.2147483647.5", true)]
    [InlineData("1.2147483647.0", "1.2147483647.0", true)]
    [InlineData(">1.2147483647.0", "1.2147483647.1", true)]
    public void RangesFollowNpmSemantics(string range, string version, bool expected)
    {
        Assert.True(FletVersionRange.TryParse(range, out FletVersionRange? parsed, out string? error), error);
        Assert.Equal(expected, parsed!.IsSatisfiedBy(version));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("^")]
    [InlineData(">=")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.x.3")]
    [InlineData("^1.2-beta")]
    [InlineData("1.0.0 ||")]
    [InlineData("1.0.0 - ")]
    [InlineData("abc")]
    [InlineData("^2147483647")]
    [InlineData(">2147483647")]
    [InlineData("~1.2147483647")]
    [InlineData("^0.0.2147483647")]
    [InlineData("2147483647.x")]
    [InlineData("1.0.0 - 2147483647")]
    [InlineData("<=1.2147483647")]
    public void InvalidRangesAreRejectedWithAReason(string range)
    {
        Assert.False(FletVersionRange.TryParse(range, out _, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void MaxSatisfyingPicksTheHighestMatch()
    {
        FletSemanticVersion[] versions = new[] { "1.0.0", "1.4.2", "1.10.0", "2.0.0", "1.11.0-beta" }.Select(Semantic).ToArray();
        Assert.Equal("1.10.0", FletVersionRange.Parse("^1.0.0").MaxSatisfying(versions)!.ToString());
        Assert.Null(FletVersionRange.Parse("^3").MaxSatisfying(versions));
    }

    // ───────────────────────────── resolution ─────────────────────────────

    [Fact]
    public async Task ResolvesTheNewestVersionAllowedByEachRange()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("json", "1.0.0").Add("json", "1.4.2").Add("json", "2.0.0")
            .Add("text", "0.3.0").Add("text", "0.3.7").Add("text", "0.4.0");

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("json", "^1.0.0"), ("text", "~0.3.1")), registry);

        Assert.Equal(["json 1.4.2", "text 0.3.7"], Describe(resolution));
    }

    [Fact]
    public async Task DiamondDependenciesShareOneVersionSatisfyingEveryRequirer()
    {
        // app → a, b; a → c ^1.0; b → c ^1.2 ; c 1.4.0 satisfies both, c 2.0.0 neither.
        MemoryRegistry registry = new MemoryRegistry()
            .Add("a", "1.0.0", ("c", "^1.0.0"))
            .Add("b", "1.0.0", ("c", "^1.2.0"))
            .Add("c", "1.0.0").Add("c", "1.3.0").Add("c", "1.4.0").Add("c", "2.0.0");

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("a", "^1"), ("b", "^1")), registry);

        Assert.Equal(["a 1.0.0", "b 1.0.0", "c 1.4.0"], Describe(resolution));
        Assert.Equal("1.4.0", resolution.Packages.Single(p => p.Name == "a").Dependencies["c"]);
        Assert.Equal("1.4.0", resolution.Packages.Single(p => p.Name == "b").Dependencies["c"]);
    }

    [Fact]
    public async Task ConflictingDiamondNamesEveryClashingRequirement()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("a", "1.0.0", ("c", "^1.0.0"))
            .Add("b", "1.0.0", ("c", "^2.0.0"))
            .Add("c", "1.5.0").Add("c", "2.1.0");

        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("a", "^1"), ("b", "^1")), registry));

        FrogConflict conflict = Assert.IsType<FrogConflict>(failure.Conflict);
        Assert.Equal(FrogConflictKind.NoMatchingVersion, conflict.Kind);
        Assert.Equal("c", conflict.Package);
        Assert.Contains(conflict.Requirements, r => r.Range == "^1.0.0" && r.RequiredBy == "a 1.0.0");
        Assert.Contains(conflict.Requirements, r => r.Range == "^2.0.0" && r.RequiredBy == "b 1.0.0");
        Assert.Equal(["1.5.0", "2.1.0"], conflict.Available);
        Assert.Contains("required by a 1.0.0", failure.Message);
        Assert.Contains("required by b 1.0.0", failure.Message);
        Assert.NotNull(failure.Hint);
    }

    [Fact]
    public async Task RootConflictWithATransitiveRequirementIsExplained()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("http", "0.3.1", ("json", "^1.0.0"))
            .Add("json", "1.2.0").Add("json", "2.0.0");

        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("http", "^0.3"), ("json", "^2.0.0")), registry));

        FrogConflict conflict = failure.Conflict!;
        Assert.Equal("json", conflict.Package);
        Assert.Contains(conflict.Requirements, r => r.RequiredBy == "your project" && r.Range == "^2.0.0");
        Assert.Contains(conflict.Requirements, r => r.RequiredBy == "http 0.3.1" && r.Range == "^1.0.0");
    }

    [Fact]
    public async Task BacktracksToAnOlderVersionWhoseDependenciesFit()
    {
        // a 1.1.0 needs b ^2, which does not exist; a 1.0.0 needs b ^1, which does.
        MemoryRegistry registry = new MemoryRegistry()
            .Add("a", "1.0.0", ("b", "^1.0.0"))
            .Add("a", "1.1.0", ("b", "^2.0.0"))
            .Add("b", "1.3.0");

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("a", "^1.0.0")), registry);

        Assert.Equal(["a 1.0.0", "b 1.3.0"], Describe(resolution));
    }

    [Fact]
    public async Task UnknownPackageIsReportedAsNotFound()
    {
        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("ghost", "^1")), new MemoryRegistry()));
        Assert.Equal(FrogConflictKind.NotFound, failure.Conflict!.Kind);
        Assert.Contains("frog search ghost", failure.Hint);
    }

    [Fact]
    public async Task VersionsNeedingANewerFrogletAreSkippedAndExplained()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("modern", "1.0.0", froglet: "0.1")
            .Add("modern", "2.0.0", froglet: "9.0");

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("modern", "*")), registry);
        Assert.Equal(["modern 1.0.0"], Describe(resolution));

        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("modern", "^2")), registry));
        Assert.Equal(FrogConflictKind.LanguageTooOld, failure.Conflict!.Kind);
        Assert.Equal("9.0", failure.Conflict.RequiredFroglet);
    }

    [Fact]
    public async Task PreferredLockedVersionsWinWhileTheyStillFit()
    {
        MemoryRegistry registry = new MemoryRegistry().Add("json", "1.0.0").Add("json", "1.1.0").Add("json", "2.0.0");

        FrogResolution fresh = await FrogResolver.ResolveAsync(Roots(("json", "^1")), registry);
        FrogResolution locked = await FrogResolver.ResolveAsync(Roots(("json", "^1")), registry,
            new FrogResolveOptions { Preferred = new Dictionary<string, string> { ["json"] = "1.0.0" } });
        FrogResolution outgrown = await FrogResolver.ResolveAsync(Roots(("json", "^2")), registry,
            new FrogResolveOptions { Preferred = new Dictionary<string, string> { ["json"] = "1.0.0" } });

        Assert.Equal(["json 1.1.0"], Describe(fresh));
        Assert.Equal(["json 1.0.0"], Describe(locked));
        Assert.Equal(["json 2.0.0"], Describe(outgrown));
    }

    [Fact]
    public async Task YankedAndPrereleaseVersionsAreNotPickedByDefault()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("json", "1.0.0").Add("json", "1.1.0", yanked: true).Add("json", "1.2.0-beta.1");

        Assert.Equal(["json 1.0.0"], Describe(await FrogResolver.ResolveAsync(Roots(("json", "^1")), registry)));
        Assert.Equal(["json 1.1.0"], Describe(await FrogResolver.ResolveAsync(Roots(("json", "^1")), registry,
            new FrogResolveOptions { Preferred = new Dictionary<string, string> { ["json"] = "1.1.0" } })));
        Assert.Equal(["json 1.2.0-beta.1"],
            Describe(await FrogResolver.ResolveAsync(Roots(("json", ">=1.2.0-beta.1")), registry)));
    }

    /// <summary>
    /// Regression: when every version that fits is yanked, the failure said "No version is published", which sent the
    /// reader looking for a publish that had happened.
    /// </summary>
    [Fact]
    public async Task WhenOnlyYankedVersionsFit_TheFailureNamesThem()
    {
        MemoryRegistry registry = new MemoryRegistry().Add("json", "1.0.0", yanked: true);
        FrogResolutionException failure = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("json", "^1")), registry));
        Assert.Equal(FrogConflictKind.NoMatchingVersion, failure.Conflict!.Kind);
        Assert.Equal(["1.0.0"], failure.Conflict.Yanked);
        string explained = failure.Conflict.Explain();
        Assert.Contains("Every published version is yanked.", explained);
        Assert.Contains("Yanked (a range never picks them; a frog.lock that holds one still installs it): 1.0.0", explained);
        Assert.DoesNotContain("No version is published", explained);

        registry.Add("json", "0.9.0");
        string partly = (await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("json", "^1")), registry))).Conflict!.Explain();
        Assert.Contains("Published versions: 0.9.0", partly);
        Assert.Contains("Yanked (a range never picks them; a frog.lock that holds one still installs it): 1.0.0", partly);

        string none = (await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("json", "^2")), new MemoryRegistry().Add("json", "1.0.0")))).Conflict!.Explain();
        Assert.DoesNotContain("Yanked", none);
        Assert.Contains("Published versions: 1.0.0", none);
    }

    /// <summary>
    /// The same when the clash shows up on a package already picked: packages are picked in name order, so b ^1 takes
    /// b 1.0.0 first, then z asks for b ^2, whose only version is yanked.
    /// </summary>
    [Fact]
    public async Task APickedPackageThatAnotherRangeRefuses_NamesItsYankedVersions()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("z", "1.0.0", ("b", "^2.0.0"))
            .Add("b", "1.0.0")
            .Add("b", "2.0.0", yanked: true);
        FrogConflict conflict = (await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("b", "^1"), ("z", "^1")), registry))).Conflict!;
        Assert.Contains(conflict.Requirements, requirement => requirement.RequiredBy == "z 1.0.0");
        Assert.Equal("b", conflict.Package);
        Assert.Equal(["2.0.0"], conflict.Yanked);
        Assert.Contains("Published versions: 1.0.0", conflict.Explain());
        Assert.Contains("still installs it): 2.0.0", conflict.Explain());
    }

    [Fact]
    public async Task DependencyCyclesResolveToOneVersionEach()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("egg", "1.0.0", ("chicken", "^1"))
            .Add("chicken", "1.0.0", ("egg", "^1"));

        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("egg", "^1")), registry);

        Assert.Equal(["chicken 1.0.0", "egg 1.0.0"], Describe(resolution));
    }

    // ───────────────────────────── lockfile ─────────────────────────────

    [Fact]
    public async Task LockBytesAreIndependentOfDeclarationAndRegistryOrder()
    {
        MemoryRegistry forward = new MemoryRegistry()
            .Add("a", "1.0.0", ("c", "^1"), ("b", "^1")).Add("b", "1.0.0", ("c", "^1.1"))
            .Add("c", "1.0.0").Add("c", "1.1.0");
        MemoryRegistry backward = new MemoryRegistry()
            .Add("c", "1.1.0").Add("c", "1.0.0").Add("b", "1.0.0", ("c", "^1.1"))
            .Add("a", "1.0.0", ("b", "^1"), ("c", "^1"));

        byte[] first = (await FrogResolver.ResolveAsync(Roots(("a", "^1"), ("c", "*")), forward)).ToLock().ToBytes();
        byte[] second = (await FrogResolver.ResolveAsync(Roots(("c", "*"), ("a", "^1")), backward)).ToLock().ToBytes();
        byte[] again = (await FrogResolver.ResolveAsync(Roots(("a", "^1"), ("c", "*")), forward)).ToLock().ToBytes();

        Assert.Equal(first, second);
        Assert.Equal(first, again);
        string text = Encoding.UTF8.GetString(first);
        Assert.DoesNotContain("\r", text);
        Assert.EndsWith("}\n", text);
        Assert.True(text.IndexOf("\"a\": {", StringComparison.Ordinal) < text.IndexOf("\"b\": {", StringComparison.Ordinal));
        Assert.True(text.IndexOf("\"b\": {", StringComparison.Ordinal) < text.IndexOf("\"c\": {", StringComparison.Ordinal));
    }

    [Fact]
    public void AnIntegrityIsSha256AndSixtyFourLowercaseHexDigits()
    {
        string hex = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        Assert.True(FletDependencyLock.IsIntegrity("sha256:" + hex));
        Assert.False(FletDependencyLock.IsIntegrity("sha256:" + hex.ToUpperInvariant()));
        Assert.False(FletDependencyLock.IsIntegrity("sha256:" + hex[..^1] + "g"));
        Assert.False(FletDependencyLock.IsIntegrity("sha256:" + hex[1..]));
        Assert.False(FletDependencyLock.IsIntegrity("sha512:" + hex));
    }

    [Fact]
    public async Task LockRoundTripsByteForByte()
    {
        MemoryRegistry registry = new MemoryRegistry().Add("a", "1.0.0", ("b", "^2")).Add("b", "2.3.4+meta", froglet: "0.1");
        FletDependencyLock original = (await FrogResolver.ResolveAsync(Roots(("a", "1.0.0"), ("b", ">=2.3.4")), registry)).ToLock();

        FletDependencyLock? read = FletDependencyLock.Read(original.ToBytes(), out string? error);

        Assert.NotNull(read);
        Assert.Null(error);
        Assert.Equal(original.ToBytes(), read!.ToBytes());
        Assert.Equal("2.3.4+meta", read.Find("a")!.Dependencies["b"]);
        Assert.Equal("0.1", read.Find("b")!.Froglet);
        Assert.True(read.MatchesManifest(Roots(("b", ">=2.3.4"), ("a", "1.0.0"))));
        Assert.False(read.MatchesManifest(Roots(("a", "1.0.0"))));
        Assert.False(read.MatchesManifest(Roots(("a", "^1.0.0"), ("b", ">=2.3.4"))));
    }

    [Theory]
    [InlineData("""{"formatVersion": 3, "packages": {}}""")]
    [InlineData("""{"formatVersion": 1, "packages": {"a": {"version": "1.0.0", "integrity": "sha256:0000000000000000000000000000000000000000000000000000000000000000", "aiSkills": {"usage": "sha256:0000000000000000000000000000000000000000000000000000000000000000"}}}}""")]
    [InlineData("""{"packages": {}}""")]
    [InlineData("""{"formatVersion": 1, "packages": {"a": {"version": "1.0.0", "integrity": "md5:abc"}}}""")]
    [InlineData("""{"formatVersion": 1, "packages": {"a": {"version": "1.0", "integrity": "sha256:0000000000000000000000000000000000000000000000000000000000000000"}}}""")]
    [InlineData("""{"formatVersion": 1, "packages": {"a": {"version": "1.0.0", "integrity": "sha256:0000000000000000000000000000000000000000000000000000000000000000", "dependencies": {"b": "1.0.0"}}}}""")]
    [InlineData("""{"formatVersion": 1, "requires": {"b": "^1"}, "packages": {}}""")]
    [InlineData("""{"formatVersion": 1, "packages": {"Bad-Name": {"version": "1.0.0", "integrity": "sha256:0000000000000000000000000000000000000000000000000000000000000000"}}}""")]
    [InlineData("not json")]
    public void MalformedLocksAreRejected(string json)
    {
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(json), out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    // ───────────────────────────── manifest ─────────────────────────────

    [Fact]
    public void ManifestDeclaresIdentityDependenciesAndNativeLibraries()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            # A library.
            name        weather
            version     1.2.0-beta.1
            froglet     0.1
            description Weather forecasts for your games
            license     MIT
            author      Ada
            author      Grace
            repository  https://example.org/weather
            keywords    weather game weather
            registry    http://localhost:4873

            include std
            dependency json ^1.2.0
            dependency http >=0.3.0 <0.5.0   # with a comment
            native sqlite3 osx-arm64 native/osx-arm64/libsqlite3.dylib
            native sqlite3 linux-x64 native/linux-x64/libsqlite3.so
            """, "/tmp/" + FletProjectManifest.DefaultFileName);

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        FletPackageMetadata package = result.Manifest!.Package;
        Assert.Equal("weather", package.Name);
        Assert.Equal("1.2.0-beta.1", package.Version!.ToString());
        Assert.Equal(new Version(0, 1), package.FrogletVersion);
        Assert.Equal("Weather forecasts for your games", package.Description);
        Assert.Equal(["Ada", "Grace"], package.Authors);
        Assert.Equal(["weather", "game"], package.Keywords);
        Assert.Equal("http://localhost:4873", package.Registry);
        Assert.Equal(["json", "http"], result.Manifest.Dependencies.Select(d => d.Name));
        Assert.Equal(">=0.3.0 <0.5.0", result.Manifest.Dependencies[1].Range.Text);
        Assert.Equal(2, package.NativeLibraries.Count);
        Assert.Equal("native/linux-x64/libsqlite3.so", Assert.Single(package.NativeLibrariesFor("linux-x64")).Path);
        Assert.Equal(["sqlite3"], result.Manifest.NativeLibraries);
        Assert.True(package.IsPublishable);
        Assert.Equal(["std"], result.Manifest.AutoIncludes);
    }

    [Theory]
    [InlineData("name Json", "FLET1513")]
    [InlineData("name 9lives", "FLET1513")]
    [InlineData("name while", "FLET1513")]
    [InlineData("version 1.2", "FLET1514")]
    [InlineData("froglet 99.0", "FLET1515")]
    [InlineData("froglet latest", "FLET1515")]
    [InlineData("dependency json", "FLET1516")]
    [InlineData("dependency json ~~1", "FLET1516")]
    [InlineData("dependency json ^1\ndependency json ^2", "FLET1516")]
    [InlineData("name json\ndependency json ^1", "FLET1516")]
    [InlineData("native sqlite3 amiga-68k lib.so", "FLET1512")]
    [InlineData("native sqlite3 linux-x64 ../escape.so", "FLET1512")]
    [InlineData("native sqlite3 linux-x64 /abs/lib.so", "FLET1512")]
    [InlineData("native sqlite3 linux-x64", "FLET1512")]
    [InlineData("license MIT\nlicense GPL", "FLET1517")]
    [InlineData("registry a b c", "FLET1518")]
    [InlineData("registry Work https://work.example", "FLET1518")]
    [InlineData("registry work https://work.example\nregistry work https://other.example", "FLET1518")]
    [InlineData("registry work https://work.example\nregistry other https://WORK.example/", "FLET1518")]
    [InlineData("registry work https://user:secret@work.example", "FLET1518")]
    [InlineData("registry https://user:secret@work.example", "FLET1518")]
    [InlineData("dependency json ^1 registry work", "FLET1516")]
    [InlineData("dependency json path", "FLET1516")]
    public void InvalidPackageLinesAreDiagnosed(string manifest, string code)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(manifest);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void NativeLinesAuthorizeLibrariesForExternWithOrWithoutPlatformFiles()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("""
            native m
            native "lib/custom.so"
            native sqlite3 osx-arm64 native/libsqlite3.dylib
            native sqlite3
            """);

        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(["m", "lib/custom.so", "sqlite3"], result.Manifest!.NativeLibraries);
        Assert.Equal("osx-arm64", Assert.Single(result.Manifest.Package.NativeLibraries).Platform);
        Assert.Contains(FletProjectManifest.Parse("native m\nnative m").Diagnostics, d => d.Code == "FLET1512");
        Assert.Contains(FletProjectManifest.Parse("native").Diagnostics, d => d.Code == "FLET1517" || d.Code == "FLET1512");
    }

    [Fact]
    public void DependencyManifestsSkipHostDirectivesTheConsumerDoesNotKnow()
    {
        const string text = "name lib\nversion 1.0.0\nweb port 8080\ninclude std\n";
        Assert.False(FletProjectManifest.Parse(text).IsSuccess);
        FletProjectManifestResult tolerant = FletProjectManifest.ParsePackageManifest(text);
        Assert.True(tolerant.IsSuccess);
        Assert.Equal("lib", tolerant.Manifest!.Package.Name);
    }

    // ───────────────────────────── manifest editing ─────────────────────────────

    [Fact]
    public void ManifestEditorAddsReplacesAndRemovesDependencyLinesInPlace()
    {
        const string original = "name app\r\nversion 0.1.0\r\n\r\ninclude std  # natives\r\ndependency json ^1.0.0  # parser\r\n";

        string added = FrogManifestEditor.SetDependency(original, "text", "^0.3.1");
        Assert.Equal("name app\r\nversion 0.1.0\r\n\r\ninclude std  # natives\r\ndependency json ^1.0.0  # parser\r\n" +
                     "dependency text ^0.3.1\r\n", added);

        string replaced = FrogManifestEditor.SetDependency(added, "json", "^2.0.0");
        Assert.Contains("dependency json ^2.0.0  # parser\r\n", replaced);
        Assert.DoesNotContain("^1.0.0", replaced);

        string removed = FrogManifestEditor.RemoveDependency(replaced, "json", out bool found);
        Assert.True(found);
        Assert.Equal("name app\r\nversion 0.1.0\r\n\r\ninclude std  # natives\r\ndependency text ^0.3.1\r\n", removed);
        FrogManifestEditor.RemoveDependency(removed, "absent", out bool missing);
        Assert.False(missing);
    }

    [Fact]
    public void FirstDependencyGoesUnderAClosingCommentOrAfterABlankLine()
    {
        Assert.Equal("name app\n\ndependency json ^1\n", FrogManifestEditor.SetDependency("name app\n", "json", "^1"));
        Assert.Equal("include std\n# Dependencies:\ndependency json ^1\n",
            FrogManifestEditor.SetDependency("include std\n# Dependencies:\n\n", "json", "^1"));
    }

    [Theory]
    [InlineData("Météo", "meteo")]
    [InlineData("ÇA ÉCLAIRE À L'ŒIL", "ca eclaire a l'oeil")]
    [InlineData("bibliothèque", "bibliotheque")]
    public void SearchFoldingIgnoresCaseAndAccentsWithoutIcu(string text, string folded) =>
        Assert.Equal(folded, FrogText.Fold(text));

    // ───────────────────────────── helpers ─────────────────────────────

    private static FletSemanticVersion Semantic(string text)
    {
        Assert.True(FletSemanticVersion.TryParse(text, out FletSemanticVersion version));
        return version;
    }

    internal static IReadOnlyList<FletProjectDependency> Roots(params (string Name, string Range)[] roots) =>
        roots.Select((root, index) => new FletProjectDependency(root.Name, FletVersionRange.Parse(root.Range), index + 1)).ToArray();

    private static string[] Describe(FrogResolution resolution) =>
        resolution.Packages.Select(package => $"{package.Name} {package.Version}").ToArray();

    /// <summary>An in-memory index source: versions in insertion order, fake but well-formed hashes.</summary>
    internal sealed class MemoryRegistry : IFrogIndexSource
    {
        private readonly Dictionary<string, List<FrogPublishedVersion>> _packages = new(StringComparer.Ordinal);

        public MemoryRegistry Add(string name, string version, params (string Name, string Range)[] dependencies) =>
            Add(name, version, null, false, dependencies);

        public MemoryRegistry Add(string name, string version, string? froglet = null, bool yanked = false,
            params (string Name, string Range)[] dependencies)
        {
            if (!_packages.TryGetValue(name, out List<FrogPublishedVersion>? versions))
                _packages[name] = versions = [];
            versions.Add(new FrogPublishedVersion(
                version,
                FletDependencyLock.FormatIntegrity(SHA256.HashData(Encoding.UTF8.GetBytes(name + "@" + version))),
                dependencies.ToDictionary(d => d.Name, d => d.Range),
                froglet,
                Yanked: yanked));
            return this;
        }

        private readonly Dictionary<string, string> _moved = new(StringComparer.Ordinal);

        /// <summary>Marks <paramref name="name"/> as moved to <paramref name="target"/>, as a registry alias does.</summary>
        public MemoryRegistry Move(string name, string target)
        {
            _moved[name] = target;
            return this;
        }

        public Task<FrogPackageIndex?> GetIndexAsync(string name, CancellationToken cancellationToken = default)
        {
            bool known = _packages.TryGetValue(name, out List<FrogPublishedVersion>? versions);
            string? moved = _moved.GetValueOrDefault(name);
            return Task.FromResult(known || moved is not null
                ? new FrogPackageIndex(name, versions ?? [], MovedTo: moved)
                : null);
        }
    }
}
