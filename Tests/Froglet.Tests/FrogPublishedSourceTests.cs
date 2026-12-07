using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The commit and tag a version is published from (<see cref="FrogSources"/>): the <c>Frog-Source</c> header's form,
/// what <c>frog publish</c> reads in a Git work tree (<see cref="FrogGitSourceProbe"/>), and the folder registry
/// keeping it in the index.
/// </summary>
public sealed class FrogPublishedSourceTests : IDisposable
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-source-tests-" + Guid.NewGuid().ToString("N"));

    public FrogPublishedSourceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("commit=" + Commit + ", tag=v1.2.0", Commit, "v1.2.0")]
    [InlineData("tag=release/1.2.0", null, "release/1.2.0")]
    [InlineData(" commit = " + Commit + " ", Commit, null)]
    [InlineData("commit=" + Commit + "012345678901234567890123", Commit + "012345678901234567890123", null)]   // SHA-256
    public void AWellFormedHeaderIsRead(string header, string? commit, string? tag) =>
        Assert.Equal(new FrogPublishedSource(commit, tag), FrogSources.FromHeader(header));

    [Theory]
    [InlineData("")]
    [InlineData("commit=0123")]                                        // not a full hash
    [InlineData("commit=0123456789ABCDEF0123456789ABCDEF01234567")]    // not as git writes it
    [InlineData("tag=v1 2")]
    [InlineData("tag=../v1")]
    [InlineData("tag=-v1")]
    [InlineData("tag=v1.lock")]
    [InlineData("tag=a//b")]
    [InlineData("tag=<script>")]
    [InlineData("tag=v1, tag=v2")]
    [InlineData("branch=main")]
    [InlineData("tag")]
    public void AMalformedHeaderIsNothing(string header) => Assert.Null(FrogSources.FromHeader(header));

    [Fact]
    public void ATagLongerThanTheLimitIsRefused()
    {
        Assert.NotNull(FrogSources.FromHeader("tag=" + new string('v', FrogSources.MaxTag)));
        Assert.Null(FrogSources.FromHeader("tag=" + new string('v', FrogSources.MaxTag + 1)));
    }

    [Fact]
    public void TheHeaderReadsBackWhatItWrites()
    {
        FrogPublishedSource source = new(Commit, "v1.2.0");
        Assert.Equal("commit=" + Commit + ", tag=v1.2.0", FrogSources.ToHeader(source));
        Assert.Equal(source, FrogSources.FromHeader(FrogSources.ToHeader(source)));
        Assert.Equal(new FrogPublishedSource(null, "v1"), FrogSources.FromHeader(FrogSources.ToHeader(new FrogPublishedSource(null, "v1"))));
    }

    [Fact]
    public void TheTagThatNamesTheVersionIsChosen()
    {
        Assert.Equal("v1.2.0", FrogGitSourceProbe.TagFor(["latest", "1.2.0", "v1.2.0"], "1.2.0"));
        Assert.Equal("1.2.0", FrogGitSourceProbe.TagFor(["latest", "1.2.0"], "1.2.0"));
        Assert.Equal("tidy-1.2.0", FrogGitSourceProbe.TagFor(["latest", "tidy-1.2.0"], "1.2.0"));
        Assert.Equal("beta", FrogGitSourceProbe.TagFor(["latest", "beta", "bad tag"], "1.2.0"));
        Assert.Null(FrogGitSourceProbe.TagFor(["bad tag"], "1.2.0"));
        Assert.Null(FrogGitSourceProbe.TagFor([], "1.2.0"));
    }

    private static string Git(string directory, params string[] arguments)
    {
        (int exit, string output, string error) = ThreeTiers.Execute("git",
            ["-c", "user.name=Frog Tests", "-c", "user.email=frog@example.org", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", .. arguments],
            directory);
        Assert.True(exit == 0, $"git {string.Join(' ', arguments)} failed: {error}");
        return output;
    }

    [Fact]
    public async Task AWorkTreeGivesItsCommitAndTagOnlyWhenClean()
    {
        string work = Path.Combine(_root, "work");
        Directory.CreateDirectory(work);
        Assert.Equal(new FrogGitSourceProbeResult(null, null), await FrogGitSourceProbe.ReadAsync(work, "1.0.0"));

        Git(work, "init", "-q");
        File.WriteAllText(Path.Combine(work, "lib.flet"), "export fun one(): Int { return 1; }\n");
        Git(work, "add", ".");
        Git(work, "commit", "-q", "-m", "first");
        string head = Git(work, "rev-parse", "HEAD").Trim();

        FrogGitSourceProbeResult untagged = await FrogGitSourceProbe.ReadAsync(work, "1.0.0");
        Assert.Equal(new FrogPublishedSource(head, null), untagged.Source);

        Git(work, "tag", "v1.0.0");
        Assert.Equal(new FrogPublishedSource(head, "v1.0.0"), (await FrogGitSourceProbe.ReadAsync(work, "1.0.0")).Source);

        // A change git sees, tracked or not: the archive would not be that commit's tree.
        File.WriteAllText(Path.Combine(work, "new.flet"), "export fun two(): Int { return 2; }\n");
        FrogGitSourceProbeResult dirty = await FrogGitSourceProbe.ReadAsync(work, "1.0.0");
        Assert.Null(dirty.Source);
        Assert.NotNull(dirty.Note);
        File.Delete(Path.Combine(work, "new.flet"));
        File.AppendAllText(Path.Combine(work, "lib.flet"), "\n");
        Assert.Null((await FrogGitSourceProbe.ReadAsync(work, "1.0.0")).Source);
    }

    [Fact]
    public async Task TheFolderRegistryKeepsTheSourceInTheIndex()
    {
        string folder = Path.Combine(_root, "pkg");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "name sourced\nversion 1.0.0\nlicense MIT\ndescription A package\n");
        File.WriteAllText(Path.Combine(folder, "sourced.flet"), "/// One.\nexport fun one(): Int { return 1; }\n");
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        IFrogRegistry asRegistry = registry;
        FrogPublishedVersion published = await asRegistry.PublishAsync(FrogArchive.Pack(folder), null, null, new FrogPublishedSource(Commit, "v1.0.0"));
        Assert.Equal(new FrogPublishedSource(Commit, "v1.0.0"), published.Source);
        FrogPackageIndex index = (await registry.GetIndexAsync("sourced"))!;
        Assert.Equal(new FrogPublishedSource(Commit, "v1.0.0"), index.Find("1.0.0")!.Source);
    }
}
