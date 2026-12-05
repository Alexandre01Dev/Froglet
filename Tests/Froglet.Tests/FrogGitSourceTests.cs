using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Froglet packages taken straight from Git ("Git-first"): a tag or a commit of a repository, checked out, packed as
/// <c>frog publish</c> would, recorded in <c>frog.lock</c> with its commit and SHA-256, and re-verified by later
/// installs. Every repository here is a local bare repository; nothing reaches the network.
/// </summary>
public sealed class FrogGitSourceTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-git-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FrogGitFetcher _fetcher = new();

    public FrogGitSourceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _fetcher.Dispose();
        if (Directory.Exists(_root))
        {
            foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
    }

    // ───────────────────────────── parsing ─────────────────────────────

    [Theory]
    [InlineData("git+https://example.org/frogs/gitlib@v1.2.0", "https://example.org/frogs/gitlib", "v1.2.0")]
    [InlineData("github:frogs/gitlib@v1.2.0", "https://github.com/frogs/gitlib", "v1.2.0")]
    [InlineData("git+file:///srv/git/gitlib.git@release/2", "file:///srv/git/gitlib.git", "release/2")]
    [InlineData("git+https://example.org/gitlib@0123456789abcdef0123456789abcdef01234567", "https://example.org/gitlib", "0123456789abcdef0123456789abcdef01234567")]
    public void AGitSourceParsesToARepositoryAndATagOrCommit(string text, string url, string reference)
    {
        Assert.True(FletGitSource.TryParse(text, out FletGitSource? source, out string? error), error);
        Assert.Equal(url, source!.Url);
        Assert.Equal(reference, source.Ref);
        Assert.Equal(reference.Length == 40, source.IsCommit);
        Assert.StartsWith("git+", source.Spec);
    }

    [Theory]
    [InlineData("git+https://example.org/gitlib@^1.2", "never a range")]
    [InlineData("git+https://example.org/gitlib@>=1.0", "never a range")]
    [InlineData("git+https://example.org/gitlib@*", "never a range")]
    [InlineData("git+https://example.org/gitlib", "Name a tag or a commit")]
    [InlineData("git+https://example.org/gitlib@", "Name a tag or a commit")]
    [InlineData("git+ftp://example.org/gitlib@v1", "not a repository frog can fetch")]
    [InlineData("git+http://example.org/gitlib@v1", "not a repository frog can fetch")]
    [InlineData("git+https://user:token@example.org/gitlib@v1", "not a repository frog can fetch")]
    [InlineData("git+https://example.org/gitlib?x=1@v1", "not a repository frog can fetch")]
    [InlineData("github:frogs@v1", "not 'github:<user>/<repository>'")]
    [InlineData("git+https://example.org/gitlib@-x", "not a tag or commit name")]
    [InlineData("git+https://example.org/gitlib@a..b", "not a tag or commit name")]
    public void AGitSourceThatCouldFloatOrLeakIsRefused(string text, string expected)
    {
        Assert.False(FletGitSource.TryParse(text, out _, out string? error));
        Assert.Contains(expected, error);
    }

    [Fact]
    public void AGitDependencyLineIsAManifestErrorWhenItNamesARange()
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(
            "name app\nversion 1.0.0\ndependency gitlib git+https://example.org/gitlib@~1.2\n");
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1516", diagnostic.Code);
        Assert.Contains("never a range", diagnostic.Message);

        FletProjectDependency dependency = Assert.Single(FletProjectManifest.ParsePackageManifest(
            "dependency gitlib github:frogs/gitlib@v1.2.0\n").Manifest!.Dependencies);
        Assert.Equal("git+https://github.com/frogs/gitlib@v1.2.0", dependency.Requirement);
    }

    [Fact]
    public void TheLockKeepsAGitPackagesSourceAndCommit()
    {
        string spec = "git+https://example.org/gitlib@v1.2.0";
        string commit = new('a', 40);
        FletDependencyLock original = new(new Dictionary<string, string> { ["gitlib"] = spec },
            [new FletLockedLibrary("gitlib", "1.2.0", "sha256:" + new string('c', 64), null, new Dictionary<string, string>())
                { Source = spec, Commit = commit }]);
        byte[] bytes = original.ToBytes();
        FletDependencyLock? read = FletDependencyLock.Read(bytes, out string? error);
        Assert.Null(error);
        Assert.Equal(bytes, read!.ToBytes());
        Assert.Equal(commit, read.Packages[0].Commit);
        Assert.True(read.MatchesManifest(FletProjectManifest.ParsePackageManifest($"dependency gitlib {spec}\n").Manifest!.Dependencies));
        Assert.False(read.MatchesManifest(FletProjectManifest.ParsePackageManifest(
            "dependency gitlib git+https://example.org/gitlib@v1.3.0\n").Manifest!.Dependencies));

        string tampered = Encoding.UTF8.GetString(bytes).Replace(commit, "not-a-commit");
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(tampered), out string? reason));
        Assert.Contains("invalid commit", reason);
    }

    // ───────────────────────────── installing ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task AGitTagInstallsLikeARegistryPackagePinnedByItsCommitAndHash()
    {
        if (!ThreeTiers.HasTool("git"))
            return;
        (string url, Dictionary<string, string> commits) = Repository("gitlib", ("v1.2.0", GitLib("1.2.0", "hello")));
        string spec = $"git+{url}@v1.2.0";
        string app = App($"dependency gitlib {spec}\n");

        FrogInstallReport report = await Install(app);

        Assert.Equal([new FrogInstallChange("gitlib", null, "1.2.0")], report.Changes);
        FletLockedLibrary locked = report.Lock.Find("gitlib")!;
        Assert.Equal(spec, locked.Source);
        Assert.Equal(commits["v1.2.0"], locked.Commit);
        Assert.Equal(spec, report.Lock.Requires["gitlib"]);
        // The integrity is the hash of the tree packed as frog publish packs a folder: the same on every machine.
        FrogGitCheckout checkout = await _fetcher.CheckoutAsync(new FletGitSource(url, "v1.2.0"), null, CancellationToken.None);
        Assert.Equal(FrogArchive.Integrity(FrogArchive.Pack(checkout.Directory)), locked.Integrity);
        Assert.Equal("hello frog\n", Run(app));

        // A second install changes nothing and reads nothing from the repository.
        FrogInstallReport again = await Install(app, fetcher: new ThrowingFetcher());
        Assert.Empty(again.Changes);
        Assert.False(again.LockWritten);
    }

    [Fact(Timeout = Timeout)]
    public async Task FrozenReverifiesTheLockedCommitAndAMovedTagChangesNothing()
    {
        if (!ThreeTiers.HasTool("git"))
            return;
        (string url, _) = Repository("gitlib", ("v1.2.0", GitLib("1.2.0", "hello")));
        string app = App($"dependency gitlib git+{url}@v1.2.0\n");
        await Install(app);
        string integrity = FrogProject.Load(app).ReadLock()!.Find("gitlib")!.Integrity;

        // The tag is moved to other content, then the project is checked out afresh with an empty cache.
        MoveTag("gitlib", "v1.2.0", GitLib("1.2.0", "moved"));
        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);
        Directory.Delete(Path.Combine(_root, "cache"), recursive: true);
        using (FrogGitFetcher fresh = new())
        {
            FrogInstallReport frozen = await Install(app, frozen: true, fetcher: fresh);
            Assert.Equal(integrity, frozen.Lock.Find("gitlib")!.Integrity);
        }
        Assert.Equal("hello frog\n", Run(app));

        // A lock whose hash the locked commit does not pack to is refused, and nothing is unpacked.
        string lockPath = Path.Combine(app, "frog.lock");
        File.WriteAllText(lockPath, File.ReadAllText(lockPath).Replace(integrity, "sha256:" + new string('0', 64)));
        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);
        Directory.Delete(Path.Combine(_root, "cache"), recursive: true);
        using FrogGitFetcher another = new();
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, frozen: true, fetcher: another));
        Assert.Contains("but frog.lock pins", refused.Message);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "gitlib")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ABranchIsNotATagAndAWrongNameIsCaught()
    {
        if (!ThreeTiers.HasTool("git"))
            return;
        (string url, Dictionary<string, string> commits) = Repository("gitlib", ("v1.2.0", GitLib("1.2.0", "hello")));

        FrogPackageException branch = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(App($"dependency gitlib git+{url}@main\n", "on-branch")));
        Assert.Contains("'main' is not a tag", branch.Message);

        FrogPackageException misnamed = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(App($"dependency other git+{url}@v1.2.0\n", "misnamed")));
        Assert.Contains("holds the package 'gitlib'", misnamed.Message);
        Assert.Contains("dependencies { gitlib = ", misnamed.Hint);

        // A full commit hash works as well as a tag.
        string byCommit = App($"dependency gitlib git+{url}@{commits["v1.2.0"]}\n", "by-commit");
        FrogInstallReport report = await Install(byCommit);
        Assert.Equal(commits["v1.2.0"], report.Lock.Find("gitlib")!.Commit);
        Assert.Equal("hello frog\n", Run(byCommit));
    }

    [Fact(Timeout = Timeout)]
    public async Task AGitPackageBringsItsOwnGitAndRegistryDependencies()
    {
        if (!ThreeTiers.HasTool("git"))
            return;
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        string text = Folder("text-0.1.0", "name text\nversion 0.1.0\nfroglet 0.1\nlicense MIT\ninclude std\n",
            ("text.flet", "export fun bracket(value: String): String { return \"[\" + value + \"]\"; }\n"));
        await registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(text)).Archive, null);
        (string baseUrl, _) = Repository("gitbase", ("v0.1.0", new Dictionary<string, string>
        {
            [$"{FletProjectManifest.DefaultFileName}"] = "name gitbase\nversion 0.1.0\nfroglet 0.1\nlicense MIT\ninclude std\n",
            ["gitbase.flet"] = "export fun suffix(): String { return \" frog\"; }\n"
        }));
        (string url, _) = Repository("gitlib", ("v2.0.0", new Dictionary<string, string>
        {
            [$"{FletProjectManifest.DefaultFileName}"] = "name gitlib\nversion 2.0.0\nfroglet 0.1\nlicense MIT\ninclude std\n" +
                                   $"dependency gitbase git+{baseUrl}@v0.1.0\ndependency text ^0.1.0\n",
            ["gitlib.flet"] = "import gitbase.{suffix};\nimport text.{bracket};\n" +
                              "export fun greet(): String { return bracket(\"hello\") + suffix(); }\n"
        }));
        string app = App($"dependency gitlib git+{url}@v2.0.0\n");

        FrogInstallReport report = await Install(app, registry);

        Assert.Equal(["gitbase", "gitlib", "text"], report.Lock.Packages.Select(package => package.Name));
        Assert.NotNull(report.Lock.Find("gitbase")!.Source);
        Assert.Null(report.Lock.Find("text")!.Source);
        Assert.Equal("0.1.0", report.Lock.Find("gitlib")!.Dependencies["gitbase"]);
        Assert.Equal("[hello] frog\n", Run(app));
    }

    [Fact(Timeout = Timeout)]
    public async Task WithoutAFetcherTheInstallerRunsNoGitAndSaysWhy()
    {
        string app = App("dependency gitlib git+https://example.org/gitlib@v1.2.0\n");
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => FrogInstaller.InstallAsync(
            new FrogInstallRequest
            {
                Project = FrogProject.Load(app),
                Registry = new FrogFolderRegistry(Path.Combine(_root, "registry")),
                Cache = new FrogCache(Path.Combine(_root, "cache"))
            }));
        Assert.Contains("does not fetch Git sources", refused.Message);
    }

    [Fact]
    public void ARegistryPackageCannotDependOnAGitSource()
    {
        string package = Folder("uses-git-1.0.0",
            "name uses_git\nversion 1.0.0\nfroglet 0.1\nlicense MIT\ninclude std\ndependency gitlib git+https://example.org/gitlib@v1\n",
            ("uses_git.flet", "export fun nothing(): Int { return 0; }\n"));
        FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(package)));
        Assert.Contains("depends only on registry packages", refused.Message);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static Dictionary<string, string> GitLib(string version, string word) => new()
    {
        [$"{FletProjectManifest.DefaultFileName}"] = $"name gitlib\nversion {version}\nfroglet 0.1\nlicense MIT\ninclude std\n",
        ["gitlib.flet"] = $"export fun greet(): String {{ return \"{word} frog\"; }}\n"
    };

    /// <summary>A bare repository with one commit and tag per release (the first tag annotated, the others light), as a file URL.</summary>
    private (string Url, Dictionary<string, string> Commits) Repository(string name,
        params (string Tag, Dictionary<string, string> Files)[] releases)
    {
        string work = Path.Combine(_root, "work", name);
        Directory.CreateDirectory(work);
        Git(work, "init", "-q", "-b", "main");
        Dictionary<string, string> commits = new(StringComparer.Ordinal);
        bool annotated = true;
        foreach ((string tag, Dictionary<string, string> files) in releases)
        {
            foreach ((string path, string content) in files)
                File.WriteAllText(Path.Combine(work, path), content);
            Git(work, "add", "-A");
            Git(work, "commit", "-q", "-m", "release " + tag);
            if (annotated)
                Git(work, "tag", "-a", tag, "-m", "release " + tag);
            else
                Git(work, "tag", tag);
            annotated = false;
            commits[tag] = Git(work, "rev-parse", "HEAD").Trim();
        }
        string bare = Path.Combine(_root, "repos", name + ".git");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        Git(_root, "clone", "-q", "--bare", work, bare);
        return (new Uri(bare).AbsoluteUri, commits);
    }

    /// <summary>Rewrites a tag of the bare repository to a new commit with other content (a "moved" release).</summary>
    private void MoveTag(string name, string tag, Dictionary<string, string> files)
    {
        string work = Path.Combine(_root, "work", name);
        foreach ((string path, string content) in files)
            File.WriteAllText(Path.Combine(work, path), content);
        Git(work, "commit", "-q", "-am", "moved " + tag);
        Git(work, "tag", "-f", tag);
        Git(work, "push", "-q", "-f", Path.Combine(_root, "repos", name + ".git"), $"refs/tags/{tag}");
    }

    private static string Git(string directory, params string[] arguments)
    {
        (int exit, string output, string error) = ThreeTiers.Execute("git",
            ["-c", "user.name=Frog Tests", "-c", "user.email=frog@example.org", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", .. arguments],
            directory);
        Assert.True(exit == 0, $"git {string.Join(' ', arguments)} failed: {error}");
        return output;
    }

    private string App(string dependencies, string name = "app") =>
        Folder(name, "include std\n" + dependencies, ("main.flet", "import gitlib.{greet};\nprint(greet());\n"));

    private string Folder(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{FletProjectManifest.DefaultFileName}"), manifest);
        foreach ((string path, string content) in files)
            File.WriteAllText(Path.Combine(directory, path), content);
        return directory;
    }

    private Task<FrogInstallReport> Install(string project, IFrogRegistry? registry = null, bool frozen = false,
        IFrogGitFetcher? fetcher = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry ?? new FrogFolderRegistry(Path.Combine(_root, "registry")),
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Frozen = frozen,
            Git = fetcher ?? _fetcher
        });

    private static string Run(string project)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        string entry = Path.Combine(project, "main.flet");
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult result = machine.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().Replace("\r\n", "\n");
    }

    /// <summary>A fetcher that fails the test if it is used: proves an install read nothing from Git.</summary>
    private sealed class ThrowingFetcher : IFrogGitFetcher
    {
        public Task<FrogGitCheckout> CheckoutAsync(FletGitSource source, string? commit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"No Git fetch was expected, yet {source.Spec} was fetched.");
    }
}
