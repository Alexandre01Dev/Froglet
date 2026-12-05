using System.Text;
using System.Text.Json;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class PackageResolutionTests
{
    private static readonly SourceText Source = SourceText.From("", "test.flet");
    private static readonly TextSpan Span = new(0, 0);

    [Theory]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11")]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    [InlineData("1.2.9", "1.10.0")]
    [InlineData("1.0.0-99999999999999999999", "1.0.0-100000000000000000000")]
    public void SemVerOrdersVersions(string lower, string higher)
    {
        Assert.True(FletSemanticVersion.TryParse(lower, out FletSemanticVersion a));
        Assert.True(FletSemanticVersion.TryParse(higher, out FletSemanticVersion b));
        Assert.True(a.CompareTo(b) < 0);
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3+build", true)]
    [InlineData("1.2.3", "1.2.4", false)]
    [InlineData("*", "2.0.0-rc.1", true)]
    [InlineData("1.*", "1.9.9", true)]
    [InlineData("1.2.x", "1.3.0", false)]
    [InlineData("^1.2.3", "2.0.0", false)]
    [InlineData("^1.2.3", "2.0.0-rc.1", true)]
    [InlineData("^0.2.3", "0.3.0-beta", true)]
    [InlineData("^0.2.3", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData(">=1.2.0 <2.0.0", "1.9.0", true)]
    [InlineData(">=1.2.0\t<2.0.0", "1.9.0", true)]
    [InlineData(">=1.2.0 <2.0.0", "2.0.0", false)]
    [InlineData("1.0.0-alpha.x", "1.0.0-alpha.x", true)]
    public void ConstraintsMatch(string range, string version, bool expected)
    {
        Assert.True(FletVersionConstraint.TryParse(range, out FletVersionConstraint constraint));
        Assert.True(FletSemanticVersion.TryParse(version, out FletSemanticVersion parsed));
        Assert.Equal(expected, constraint.Matches(parsed));
    }

    [Theory]
    [InlineData("1.02.0")]
    [InlineData("1.0.0-01")]
    [InlineData("1.2.3.4")]
    [InlineData("1.0.0+")]
    [InlineData("1.2.3\n")]
    [InlineData("1.2.3-beta\n")]
    [InlineData("1.2.3+build\n")]
    public void InvalidVersionsAreRejected(string value) => Assert.False(FletSemanticVersion.TryParse(value, out _));

    [Theory]
    [InlineData("1.*.2")]
    [InlineData("1.2.3 || 2.0.0")]
    [InlineData("~1.2.3")]
    [InlineData(">=")]
    public void InvalidConstraintsAreRejected(string value) => Assert.False(FletVersionConstraint.TryParse(value, out _));

    [Fact]
    public void ResolutionIsOrderIndependentAndBacktracksAcrossConstraints()
    {
        MemorySource first = new(Package("a.pkg", "1.0.0", [("b.pkg", "^1.0.0")]),
            Package("b.pkg", "1.2.0"), Package("b.pkg", "1.9.0"));
        MemorySource second = new(Package("a.pkg", "2.0.0", [("b.pkg", "^2.0.0")]),
            Package("b.pkg", "2.0.0"));
        FletPackageRequirement[] roots = [new("a.pkg", "*"), new("b.pkg", "<2.0.0")];
        DiagnosticBag a = new();
        DiagnosticBag b = new();
        FletPackageSet resolved = FletPackageSourceResolver.Resolve(roots, [first, second], a, Source, Span)!;
        FletPackageSet reversed = FletPackageSourceResolver.Resolve(roots.Reverse().ToArray(), [second, first], b, Source, Span)!;
        Assert.Empty(a);
        Assert.Empty(b);
        Assert.Equal("1.0.0", resolved.Packages.Single(p => p.Id == "a.pkg").SemanticVersion);
        Assert.Equal("1.9.0", resolved.Packages.Single(p => p.Id == "b.pkg").SemanticVersion);
        Assert.Equal(FletPackageLock.Create(roots, resolved).ToBytes(), FletPackageLock.Create(roots, reversed).ToBytes());
    }

    [Fact]
    public void SamePrecedenceUsesOrdinalLocatorAndCyclesBacktrack()
    {
        FletPackageCandidate cyclic = Package("a.pkg", "2.0.0", [("a.pkg", "*")]);
        FletPackageCandidate good = Package("a.pkg", "1.0.0");
        FletPackageCandidate duplicate = good with { Locator = "!aaa" };
        DiagnosticBag diagnostics = new();
        FletPackageSet result = FletPackageSourceResolver.Resolve([new("a.pkg", "*")],
            [new MemorySource(cyclic, good, duplicate)], diagnostics, Source, Span)!;
        Assert.Empty(diagnostics);
        Assert.Equal("!aaa", Assert.Single(result.Packages).SourcePath);
    }

    [Fact]
    public void ALocatorCannotIdentifyDifferentContent()
    {
        FletPackageCandidate one = Package("a.pkg", "1.0.0");
        FletPackageCandidate two = Package("a.pkg", "1.0.1") with { Locator = one.Locator };
        DiagnosticBag diagnostics = new();
        Assert.Null(FletPackageSourceResolver.Resolve([new("a.pkg", "*")],
            [new MemorySource(one), new MemorySource(two)], diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == "FLET1705");
    }

    [Fact]
    public void LockRoundTripsDeterministicallyAndDetectsTampering()
    {
        MemorySource source = new(Package("a.pkg", "1.0.0", [("b.pkg", "^1.0.0")]), Package("b.pkg", "1.1.0"));
        FletPackageRequirement[] roots = [new("a.pkg", "*")];
        DiagnosticBag diagnostics = new();
        FletPackageSet set = FletPackageSourceResolver.Resolve(roots, [source], diagnostics, Source, Span)!;
        byte[] bytes = FletPackageLock.Create(roots, set).ToBytes();
        Assert.DoesNotContain("\r", Encoding.UTF8.GetString(bytes));
        Assert.EndsWith("\n", Encoding.UTF8.GetString(bytes));
        FletPackageLock read = FletPackageLock.Read(bytes, diagnostics, Source, Span)!;
        Assert.Equal(bytes, read.ToBytes());
        Assert.NotNull(read.Load(roots, [source], diagnostics, Source, Span));
        Assert.Empty(diagnostics);
        source.Candidates[0] = source.Candidates[0] with
        {
            Content = source.Candidates[0].Content.Concat(Encoding.UTF8.GetBytes(" ")).ToArray()
        };
        Assert.Null(read.Load(roots, [source], diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == "FLET1720" && d.Message.Contains("SHA-256"));
    }

    [Fact]
    public void InvalidLockReports1719AndChangedGraphReports1720()
    {
        DiagnosticBag diagnostics = new();
        Assert.Null(FletPackageLock.Read(Encoding.UTF8.GetBytes("{\"formatVersion\":2}"), diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == "FLET1719");
        MemorySource source = new(Package("a.pkg", "1.0.0", [("b.pkg", "*")]), Package("b.pkg", "1.0.0"));
        FletPackageRequirement[] roots = [new("a.pkg", "*")];
        diagnostics = new();
        FletPackageSet set = FletPackageSourceResolver.Resolve(roots, [source], diagnostics, Source, Span)!;
        FletPackageLock original = FletPackageLock.Create(roots, set);
        FletLockedPackage first = original.Packages[0] with { Dependencies = [] };
        FletPackageLock altered = original with { Packages = [first, original.Packages[1]] };
        Assert.Null(altered.Load(roots, [source], diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == "FLET1720");
    }

    [Theory]
    [InlineData("missing", "FLET1703")]
    [InlineData("cycle", "FLET1704")]
    [InlineData("froglet", "FLET1702")]
    [InlineData("feature", "FLET1705")]
    [InlineData("duplicateRoot", "FLET1705")]
    [InlineData("constraint", "FLET1703")]
    public void InvalidGraphsReportSpecificDiagnostics(string kind, string code)
    {
        FletPackageCandidate a = kind switch
        {
            "missing" => Package("a.pkg", "1.0.0", [("b.pkg", "*")]),
            "cycle" => Package("a.pkg", "1.0.0", [("a.pkg", "*")]),
            "froglet" => Package("a.pkg", "1.0.0", minimumFroglet: "99.0"),
            "feature" => Package("a.pkg", "1.0.0", [("b.pkg", "*")], feature: "same.feature"),
            _ => Package("a.pkg", "1.0.0")
        };
        MemorySource source = new(a, Package("b.pkg", "1.0.0", feature: "same.feature"));
        FletPackageRequirement[] roots = kind == "duplicateRoot" ? [new("a.pkg", "*"), new("a.pkg", "*")] :
            [new("a.pkg", kind == "constraint" ? ">=2.0.0" : "*")];
        if (kind == "missing") source.Candidates.RemoveAt(1);
        DiagnosticBag diagnostics = new();
        Assert.Null(FletPackageSourceResolver.Resolve(roots, [source], diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == code);
    }

    [Fact]
    public void LegacyMinimumAndHostResolverRemainCompatible()
    {
        string json = """
            {"schemaVersion":1,"id":"a.pkg","version":"1.0","dependencies":[{"id":"b.pkg","minimumVersion":"1.0"}],"features":[{"name":"a.feature"}]}
            """;
        FletPackage a = FletPackageJsonReader.Read(json, "old.json").Package!;
        FletPackage b = FletPackageJsonReader.Read(Encoding.UTF8.GetString(Package("b.pkg", "1.1.0").Content), "b.json").Package!;
        Assert.Equal(new Version(1, 0), a.Version);
        DiagnosticBag diagnostics = new();
        Assert.Equal(2, FletPackageResolver.Resolve([a, b], diagnostics, Source, Span).Packages.Count);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void LegacyFourPartVersionsRemainAvailableToExplicitHosts()
    {
        string json = """
            {"schemaVersion":1,"id":"a.pkg","version":"1.0.0.4","dependencies":[{"id":"b.pkg","minimumVersion":"1.0.0.2"}],"features":[{"name":"a.feature"}]}
            """;
        FletPackage a = FletPackageJsonReader.Read(json, "old.json").Package!;
        FletPackage b = FletPackageJsonReader.Read(Encoding.UTF8.GetString(Package("b.pkg", "1.0.0.3").Content), "b.json").Package!;
        DiagnosticBag diagnostics = new();
        FletPackageResolver.Resolve([a, b], diagnostics, Source, Span);
        Assert.Empty(diagnostics);
        diagnostics = new();
        Assert.Null(FletPackageSourceResolver.Resolve([new("a.pkg", "*")],
            [new MemorySource(new FletPackageCandidate("old.json", Encoding.UTF8.GetBytes(json)))], diagnostics, Source, Span));
        Assert.Contains(diagnostics, d => d.Code == "FLET1701");
    }

    [Fact]
    public void DependencyConstraintsAreEnforcedForExplicitPackages()
    {
        FletPackage a = FletPackageJsonReader.Read(Encoding.UTF8.GetString(
            Package("a.pkg", "1.0.0", [("b.pkg", "^1.0.0")]).Content), "a").Package!;
        FletPackage b = FletPackageJsonReader.Read(Encoding.UTF8.GetString(Package("b.pkg", "2.0.0").Content), "b").Package!;
        DiagnosticBag diagnostics = new();
        FletPackageResolver.Resolve([a, b], diagnostics, Source, Span);
        Assert.Contains(diagnostics, d => d.Code == "FLET1703");
        FletPackageReadResult malformed = FletPackageJsonReader.Read(
            Encoding.UTF8.GetString(Package("a.pkg", "1.0.0", [("b.pkg", "~1")]).Content), "bad");
        Assert.False(malformed.IsSuccess);
    }

    [Fact]
    public void FrogletVersionNormalizesMissingComponentsAndLocksHashRawBom()
    {
        FletPackageCandidate candidate = Package("a.pkg", "1.0.0-rc.1", minimumFroglet: "0.1.0");
        candidate = candidate with { Content = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(candidate.Content).ToArray() };
        MemorySource source = new(candidate);
        FletPackageRequirement[] roots = [new("a.pkg", "*")];
        DiagnosticBag diagnostics = new();
        FletPackageSet set = FletPackageSourceResolver.Resolve(roots, [source], diagnostics, Source, Span)!;
        Assert.Empty(diagnostics);
        string expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(candidate.Content));
        Assert.Equal(expected, Assert.Single(set.Packages).ContentHash);
        Assert.NotNull(FletPackageLock.Create(roots, set).Load(roots, [source], diagnostics, Source, Span));
    }

    [Fact]
    public void LocalLockRechecksFileBytes()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "pkg-test-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "froglet-package.json");
            File.WriteAllBytes(file, Package("a.pkg", "1.0.0").Content);
            FletLocalPackageSource source = new(root, ["froglet-package.json"]);
            FletPackageRequirement[] roots = [new("a.pkg", "*")];
            DiagnosticBag diagnostics = new();
            FletPackageSet set = FletPackageSourceResolver.Resolve(roots, [source], diagnostics, Source, Span)!;
            FletPackageLock packageLock = FletPackageLock.Create(roots, set);
            Assert.NotNull(packageLock.Load(roots, [source], diagnostics, Source, Span));
            File.AppendAllText(file, " ");
            Assert.Null(packageLock.Load(roots, [source], diagnostics, Source, Span));
            Assert.Contains(diagnostics, d => d.Code == "FLET1720");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void LocalPathsRejectTraversalAndBothDirectoryAndFileSymlinks()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "pkg-test-" + Guid.NewGuid());
        string project = Path.Combine(root, "project");
        string outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(outside);
        try
        {
            File.WriteAllBytes(Path.Combine(outside, "froglet-package.json"), Package("a.pkg", "1.0.0").Content);
            Directory.CreateSymbolicLink(Path.Combine(project, "linked"), outside);
            File.CreateSymbolicLink(Path.Combine(project, "link.json"), Path.Combine(outside, "froglet-package.json"));
            DiagnosticBag diagnostics = new();
            Assert.Empty(FletPackageResolver.LoadProjectPackages(["../outside", "linked", "link.json"], project,
                diagnostics, Source, Span));
            Assert.Equal(3, diagnostics.Count(d => d.Code == "FLET1706"));
            diagnostics = new();
            Assert.Null(FletPackageSourceResolver.Resolve([new("a.pkg", "*")],
                [new FletLocalPackageSource(project, ["linked"])], diagnostics, Source, Span));
            Assert.Contains(diagnostics, d => d.Code == "FLET1706");
            Directory.CreateDirectory(Path.Combine(project, "pkg"));
            File.Copy(Path.Combine(outside, "froglet-package.json"), Path.Combine(project, "pkg", "froglet-package.json"));
            diagnostics = new();
            FletPackageSet set = FletPackageSourceResolver.Resolve([new("a.pkg", "*")],
                [new FletLocalPackageSource(project, ["pkg"])], diagnostics, Source, Span)!;
            Assert.Equal("pkg/froglet-package.json", Assert.Single(set.Packages).SourcePath);
            Assert.Empty(diagnostics);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static FletPackageCandidate Package(string id, string version,
        (string Id, string Constraint)[]? dependencies = null, string? feature = null, string minimumFroglet = "0.1")
    {
        string json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            id,
            version,
            froglet = new { minimumVersion = minimumFroglet },
            dependencies = (dependencies ?? []).Select(d => new { id = d.Id, version = d.Constraint }),
            features = new[] { new { name = feature ?? id + "_feature" } }
        });
        return new FletPackageCandidate(id + "-" + version, Encoding.UTF8.GetBytes(json));
    }

    private sealed class MemorySource(params FletPackageCandidate[] candidates) : IFletPackageSource
    {
        public List<FletPackageCandidate> Candidates { get; } = [.. candidates];
        public IReadOnlyList<FletPackageCandidate> GetCandidates(string packageId) => Candidates.Where(c =>
            FletPackageJsonReader.Read(Encoding.UTF8.GetString(c.Content).TrimStart('\uFEFF'), c.Locator).Package?.Id == packageId).ToArray();
    }
}
