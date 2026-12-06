using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Froglet.Packages;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// What <c>frog setup</c> and <c>frog update --self</c> trust from a release: which release is the newest, which files
/// its manifest names, how its archives unpack, and the user's <c>~/.frog/config</c>.
/// </summary>
public sealed class FrogToolchainTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-toolchain-" + Guid.NewGuid().ToString("N"));

    public FrogToolchainTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void LatestTagTakesTheHighestFrogReleaseAndSkipsDraftsPrereleasesAndOtherTags()
    {
        const string releases = """
            [
              {"tag_name": "frog-v0.9.0", "draft": false, "prerelease": false},
              {"tag_name": "frog-v0.10.0", "draft": false, "prerelease": false},
              {"tag_name": "frog-v0.11.0", "draft": true, "prerelease": false},
              {"tag_name": "frog-v0.12.0", "draft": false, "prerelease": true},
              {"tag_name": "engine-v9.0.0", "draft": false, "prerelease": false},
              {"tag_name": "frog-vnext", "draft": false, "prerelease": false}
            ]
            """;
        Assert.Equal("frog-v0.10.0", FrogToolchain.LatestTag(releases));
        Assert.Null(FrogToolchain.LatestTag("[]"));
        Assert.Null(FrogToolchain.LatestTag("""{"message": "token required"}"""));
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.1.0", "0.2.0", false)]
    [InlineData("1.0.0", "1.0.0-rc.1", true)]
    [InlineData("garbage", "0.1.0", false)]
    public void IsNewerComparesSemanticVersions(string candidate, string current, bool expected) =>
        Assert.Equal(expected, FrogToolchain.IsNewer(candidate, current));

    [Fact]
    public void ManifestKeepsOnlyPlainNamesWithRealHashes()
    {
        string hash = new('a', 64);
        string json =
            "{\"version\": \"0.3.0\", \"tag\": \"frog-v0.3.0\", \"commit\": \"abc\", \"files\": {" +
            $"\"frog-win-x64.zip\": \"{hash}\", \"../evil.zip\": \"{hash}\", \".hidden\": \"{hash}\", " +
            $"\"sub/evil.zip\": \"{hash}\", \"sub\\\\evil.zip\": \"{hash}\", \"c:evil.zip\": \"{hash}\", " +
            $"\"short.zip\": \"abc\", \"froglet-language-0.9.1.vsix\": \"{hash.ToUpperInvariant()}\"" + "}}";
        FrogRelease release = FrogRelease.Parse(json, "somewhere");
        Assert.Equal("0.3.0", release.Version);
        Assert.Equal(["frog-win-x64.zip", "froglet-language-0.9.1.vsix"], release.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(hash, release.Files["froglet-language-0.9.1.vsix"]);
        Assert.Equal(("froglet-language-0.9.1.vsix", "0.9.1"), release.Extension);
        Assert.Throws<FrogPackageException>(() => FrogRelease.Parse("""{"files": {}}""", "x"));
    }

    [Theory]
    [InlineData("http://192.168.0.81:8790", true)]
    [InlineData("http://10.1.2.3/", true)]
    [InlineData("http://172.16.0.1/", true)]
    [InlineData("http://172.31.255.1/", true)]
    [InlineData("http://172.32.0.1/", false)]
    [InlineData("http://169.254.1.1/", true)]
    [InlineData("http://[fd00::1]/", true)]
    [InlineData("http://[fe80::1]/", true)]
    [InlineData("http://nas/", true)]
    [InlineData("http://registry.home/", true)]
    [InlineData("http://frogpkg.local:8790/", true)]
    [InlineData("http://127.0.0.1:8790/", false)]
    [InlineData("http://localhost:8790/", false)]
    [InlineData("https://packages.example.com/", false)]
    [InlineData("http://8.8.8.8/", false)]
    public void IsLocalNetworkHostRecognisesPrivateAddressesAndNames(string url, bool expected) =>
        Assert.Equal(expected, FrogToolchain.IsLocalNetworkHost(new Uri(url)));

    [Theory]
    [InlineData("Engine.dll", true)]
    [InlineData("libwinpthread-1.dll", true)]
    [InlineData("ENGINE.DLL", true)]
    [InlineData("Engine.dylib", true)]
    [InlineData("libEngine.so", true)]
    [InlineData("libharfbuzz.so.0", true)]
    [InlineData("frog.exe", false)]
    [InlineData("frog", false)]
    [InlineData("froglet-lsp", false)]
    [InlineData("readme.txt", false)]
    [InlineData("sub/Engine.dll", false)]
    [InlineData("..\\Engine.dll", false)]
    [InlineData("Engine.dll.exe", false)]
    public void CompanionLibrariesAreLibrariesWithPlainNames(string name, bool expected) =>
        Assert.Equal(expected, FrogToolchain.IsCompanionLibrary(name));

    [Fact]
    public void ArchiveNamesFollowThePlatform()
    {
        Assert.Equal("frog-win-x64.zip", FrogToolchain.ArchiveName("frog", "win-x64"));
        Assert.Equal("froglet-lsp-osx-arm64.tar.gz", FrogToolchain.ArchiveName("froglet-lsp", "osx-arm64"));
    }

    [Fact]
    public void ExtractRefusesAnEntryOutsideTheFolder()
    {
        string zip = Path.Combine(_root, "evil.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using StreamWriter writer = new(archive.CreateEntry("../outside.txt").Open());
            writer.Write("no");
        }
        Assert.Throws<FrogPackageException>(() => FrogToolchain.Extract(zip, Path.Combine(_root, "out")));
        Assert.False(File.Exists(Path.Combine(_root, "outside.txt")));
    }

    [Fact]
    public void ExtractUnpacksZipsAndTarballs()
    {
        string zip = Path.Combine(_root, "frog-win-x64.zip");
        using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using StreamWriter writer = new(archive.CreateEntry("frog.exe").Open());
            writer.Write("zip");
        }
        FrogToolchain.Extract(zip, Path.Combine(_root, "z"));
        Assert.Equal("zip", File.ReadAllText(Path.Combine(_root, "z", "frog.exe")));

        string tarball = Path.Combine(_root, "frog-linux-x64.tar.gz");
        using (FileStream file = File.Create(tarball))
        using (GZipStream gzip = new(file, CompressionLevel.Fastest))
        using (TarWriter tar = new(gzip))
        {
            PaxTarEntry entry = new(TarEntryType.RegularFile, "frog")
            {
                DataStream = new MemoryStream(Encoding.UTF8.GetBytes("tar")),
                Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            };
            tar.WriteEntry(entry);
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "/etc/passwd" });
        }
        FrogToolchain.Extract(tarball, Path.Combine(_root, "t"));
        string frog = Path.Combine(_root, "t", "frog");
        Assert.Equal("tar", File.ReadAllText(frog));
        Assert.False(File.Exists(Path.Combine(_root, "t", "link")));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(frog).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void ConfigSetReplacesItsLineAndKeepsTheOthers()
    {
        string path = Path.Combine(_root, "config");
        File.WriteAllText(path, "# mine\r\nregistry = http://old\r\nother = 1\r\n");
        FrogUserConfig config = FrogUserConfig.Load(path);
        Assert.Equal("http://old", config.Registry);
        config.Set("registry", "http://new");
        Assert.Equal("# mine\nregistry = http://new\nother = 1\n", File.ReadAllText(path));
        Assert.Equal("1", FrogUserConfig.Load(path).Get("other"));

        string fresh = Path.Combine(_root, "sub", "config");
        Assert.Null(FrogUserConfig.Load(fresh).Registry);
        FrogUserConfig.Load(fresh).Set("registry", "http://x");
        Assert.Equal("http://x", FrogUserConfig.Load(fresh).Registry);
        Assert.Throws<ArgumentException>(() => FrogUserConfig.Load(fresh).Set("registry", "a\nb"));
    }

    [Fact]
    public void ReplaceTakesThePlaceOfAnExistingFile()
    {
        string target = Path.Combine(_root, "bin", "tool");
        string source = Path.Combine(_root, "new-tool");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "old");
        File.WriteAllText(source, "new");
        FrogToolchain.Replace(source, target);
        Assert.Equal("new", File.ReadAllText(target));
        Assert.False(File.Exists(target + ".new"));
        FrogToolchain.CleanReplaced(Path.GetDirectoryName(target)!);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.old"));
    }
}
