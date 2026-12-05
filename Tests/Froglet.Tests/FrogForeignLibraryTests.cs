using System.Text;
using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Foreign libraries through <c>frog</c>: a prebuilt file downloaded for this platform only and checked against its
/// SHA-256, a small C library and a header-only C++ library built from the sources a package carries, and a Rust
/// wrapper crate built with cargo. Every library that gets installed is then called through <c>extern</c> on the VM,
/// the IL tier and a native binary (ASan/UBSan), and the three answers must agree with the one computed here.
/// Downloads go to a loopback HTTPS server; nothing reaches the internet unless <c>FROG_TEST_NETWORK=1</c>.
/// </summary>
public sealed class FrogForeignLibraryTests : IDisposable
{
    private const int Timeout = 180_000;

    /// <summary>FNV-1a over the eight little-endian bytes of each value; FNV_ORIGIN tells builds apart.</summary>
    private const string FnvC = """
        #include <stddef.h>
        #include <stdint.h>
        #if defined(_WIN32)
        #define FNV_EXPORT __declspec(dllexport)
        #else
        #define FNV_EXPORT __attribute__((visibility("default")))
        #endif
        #ifndef FNV_ORIGIN
        #define FNV_ORIGIN 1
        #endif

        FNV_EXPORT int64_t fnv1a64(const int64_t *values, size_t count) {
            uint64_t hash = 14695981039346656037ull;
            for (size_t index = 0; index < count; index++) {
                uint64_t value = (uint64_t)values[index];
                for (int shift = 0; shift < 64; shift += 8) {
                    hash ^= (value >> shift) & 0xffu;
                    hash *= 1099511628211ull;
                }
            }
            return (int64_t)hash;
        }

        FNV_EXPORT int64_t fnv_origin(void) { return FNV_ORIGIN; }
        """;

    private const string FnvFlet = """
        extern "fnv" fun fnv1a64(values: List<Int>): Int
        extern "fnv" fun fnv_origin(): Int

        export fun hash(values: List<Int>): Int {
            return fnv1a64(values);
        }

        export fun origin(): Int {
            return fnv_origin();
        }
        """;

    private const string FnvApp = """
        import fnv.{hash, origin};

        fun kernel(count: Int): Int {
            List<Int> values = [];
            Int index = 0;
            while (index < count) {
                values.add(index * 7919 + 13);
                index += 1;
            }
            return hash(values);
        }

        fun which(unused: Int): Int {
            return origin();
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-foreign-" + Guid.NewGuid().ToString("N"));

    public FrogForeignLibraryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A library still loaded by this process (Windows) keeps its folder; not a failure.
        }
    }

    // ───────────────────────────── manifest and lock ─────────────────────────────

    [Fact]
    public void EveryNativeFormParsesAndAuthorizesItsLibrary()
    {
        string hash = new('a', 64);
        FletPackageMetadata package = Metadata($"""
            name pkg
            version 1.0.0
            native shipped osx-arm64 lib/libshipped.dylib
            native fetched linux-x64 https://example.org/v1/libfetched.so sha256:{hash.ToUpperInvariant()}
            native fetched osx-arm64 https://example.org/download?id=7 sha256:{hash}
            native csrc source csrc a.c b/b.cpp -DWIDE -DLEVEL=3
            native everything source all
            native rust cargo crate
            """);

        Assert.Equal(["shipped", "fetched", "csrc", "everything", "rust"], package.NativeLibraryNames);
        Assert.Equal(2, package.NativeDownloads.Count);
        Assert.Equal(hash, package.NativeDownloads[0].Sha256);
        Assert.Equal("libfetched.so", package.NativeDownloads[0].FileName);
        // A URL whose last segment is not a file name gets the platform's conventional name.
        Assert.Equal("libfetched.dylib", package.NativeDownloads[1].FileName);
        FletNativeSource csrc = package.NativeSources[0];
        Assert.Equal(FletNativeSourceKind.C, csrc.Kind);
        Assert.Equal(["a.c", "b/b.cpp"], csrc.Files);
        Assert.Equal(["WIDE", "LEVEL=3"], csrc.Defines);
        Assert.Empty(package.NativeSources[1].Files);
        Assert.Equal(FletNativeSourceKind.Cargo, package.NativeSources[2].Kind);
        Assert.True(package.HasNativeCode);
    }

    [Theory]
    [InlineData("native fnv osx-arm64 https://example.org/libfnv.dylib", "needs its hash")]
    [InlineData("native fnv osx-arm64 http://example.org/libfnv.dylib sha256:0000000000000000000000000000000000000000000000000000000000000000", "https only")]
    [InlineData("native fnv osx-arm64 https://user:secret@example.org/libfnv.dylib sha256:0000000000000000000000000000000000000000000000000000000000000000", "https only")]
    [InlineData("native fnv osx-arm64 https://example.org/libfnv.dylib sha256:1234", "64 hexadecimal digits")]
    [InlineData("native fnv osx-arm64 https://example.org/libfnv.dylib md5:0000", "64 hexadecimal digits")]
    [InlineData("native fnv source ../outside", "stay inside it")]
    [InlineData("native fnv source csrc -O3", "frog chooses the compiler flags")]
    [InlineData("native fnv source csrc -lfoo", "frog chooses the compiler flags")]
    [InlineData("native fnv source csrc -DBAD;rm", "Invalid definition")]
    [InlineData("native fnv source csrc -D1BAD", "Invalid definition")]
    [InlineData("native fnv source csrc notes.txt", "not a C or C++ file")]
    [InlineData("native fnv source csrc ../a.c", "not a C or C++ file")]
    [InlineData("native fnv cargo crate extra", "Cargo.toml says everything else")]
    [InlineData("native fnv solaris-sparc lib/libfnv.so", "Unknown platform")]
    public void AMalformedNativeLineIsRefused(string line, string expected)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest("name pkg\nversion 1.0.0\n" + line + "\n");
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET1512", diagnostic.Code);
        Assert.Contains(expected, diagnostic.Message);
    }

    [Theory]
    [InlineData("native fnv osx-arm64 lib/a.dylib\nnative fnv osx-arm64 https://example.org/a.dylib sha256:0000000000000000000000000000000000000000000000000000000000000000", "already declared for osx-arm64")]
    [InlineData("native fnv source a\nnative fnv cargo b", "one build per library")]
    public void ADuplicateNativeDeclarationIsRefused(string lines, string expected)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest("name pkg\nversion 1.0.0\n" + lines + "\n");
        Assert.Contains(expected, Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void TheLockKeepsDownloadedFilesAndTheCargoGrantByteForByte()
    {
        string hash = new('b', 64);
        FletDependencyLock original = new(new Dictionary<string, string> { ["fnv"] = "^1.0.0" },
        [
            new FletLockedLibrary("fnv", "1.0.0", "sha256:" + new string('c', 64), "0.1", new Dictionary<string, string>(), ["ffi"])
            {
                NativeFiles =
                [
                    new FletLockedNativeFile("fnv", "osx-arm64", "https://example.org/libfnv.dylib", hash),
                    new FletLockedNativeFile("fnv", "linux-x64", "https://example.org/libfnv.so", hash)
                ],
                CargoAllowed = true
            }
        ]);
        byte[] bytes = original.ToBytes();
        string text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"natives\"", text);
        Assert.Contains("\"cargoAllowed\": true", text);
        // Ordered by library then platform, whatever order they were given in.
        Assert.True(text.IndexOf("linux-x64", StringComparison.Ordinal) < text.IndexOf("osx-arm64", StringComparison.Ordinal));

        FletDependencyLock? read = FletDependencyLock.Read(bytes, out string? error);
        Assert.Null(error);
        Assert.Equal(bytes, read!.ToBytes());
        FletLockedLibrary package = read.Packages[0];
        Assert.True(package.CargoAllowed);
        Assert.Equal(2, package.NativeFiles.Count);

        // A lock without native files keeps exactly its earlier shape.
        FletDependencyLock plain = new(new Dictionary<string, string>(),
            [new FletLockedLibrary("text", "0.1.0", "sha256:" + new string('d', 64), null, new Dictionary<string, string>())]);
        Assert.DoesNotContain("natives", Encoding.UTF8.GetString(plain.ToBytes()));
    }

    [Theory]
    [InlineData("\"natives\": [{\"library\": \"fnv\", \"platform\": \"osx-arm64\", \"sha256\": \"zz\", \"url\": \"https://e.org/a\"}]", "invalid sha256")]
    [InlineData("\"natives\": [{\"library\": \"fnv\", \"platform\": \"osx-arm64\", \"sha256\": \"" + "0000000000000000000000000000000000000000000000000000000000000000" + "\", \"url\": \"http://e.org/a\"}]", "not https")]
    [InlineData("\"natives\": [{\"library\": \"fnv\", \"platform\": \"amiga\", \"sha256\": \"" + "0000000000000000000000000000000000000000000000000000000000000000" + "\", \"url\": \"https://e.org/a\"}]", "unknown platform")]
    [InlineData("\"natives\": {}", "must be an array")]
    [InlineData("\"cargoAllowed\": \"yes\"", "must be true or false")]
    public void AMalformedNativeEntryMakesTheLockInvalid(string member, string expected)
    {
        string json = "{\"formatVersion\": 1, \"requires\": {\"fnv\": \"^1\"}, \"packages\": {\"fnv\": {\"version\": \"1.0.0\", " +
                      "\"integrity\": \"sha256:" + new string('c', 64) + "\", \"dependencies\": {}, " + member + "}}}";
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(json), out string? error));
        Assert.Contains(expected, error);
    }

    [Fact]
    public void CargoLockCratesFromARegistryOrGitAreRemotePathCratesAreNot()
    {
        const string cargoLock = """
            version = 4

            [[package]]
            name = "adler2"
            version = "2.0.0"
            source = "registry+https://github.com/rust-lang/crates.io-index"
            checksum = "512761e0bb2578dd7380c6baaa0f4ce03e84f95e960231d1dec8bf4d7d6e2627"

            [[package]]
            name = "inner"
            version = "0.1.0"

            [[package]]
            name = "forked"
            version = "1.0.0"
            source = "git+https://example.org/forked#0123456789abcdef"
            """;
        Assert.Equal(["adler2 2.0.0", "forked 1.0.0"], FrogNativeInstaller.RemoteCrates(cargoLock));
        Assert.Empty(FrogNativeInstaller.RemoteCrates(null));
    }

    // ───────────────────────────── downloaded prebuilt files ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task OnlyThisPlatformsFileIsDownloadedVerifiedAndCalledOnEveryTier()
    {
        if (BuildPrebuilt(origin: 1) is not { } prebuilt)
            return;
        await using LocalHttpsServer server = new();
        server.Serve("/v1/" + Platform + "/libfnv", prebuilt);
        server.Serve("/v1/other", [1, 2, 3]);
        string other = Platform == "linux-x64" ? "win-x64" : "linux-x64";
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0",
            $"native fnv {Platform} {server.Url("/v1/" + Platform + "/libfnv")} sha256:{Sha(prebuilt)}\n" +
            $"native fnv {other} {server.Url("/v1/other")} sha256:{Sha([1, 2, 3])}\n"));
        string app = App("fnv");

        FrogInstallReport report = await Install(app, registry, server, adding: ["fnv"]);

        Assert.Equal(["/v1/" + Platform + "/libfnv"], server.Paths);
        FrogNativeOutcome outcome = Assert.Single(report.Natives);
        Assert.Equal(FrogNativeOrigin.Downloaded, outcome.Origin);
        Assert.Equal(Path.Combine(app, ".frog", "native", "fnv", "fnv", FletNativeFiles.ConventionalFileName("fnv", Platform)),
            outcome.Path);
        Assert.Equal(prebuilt, File.ReadAllBytes(outcome.Path));
        // The lock records every platform's file, so it is the same on every machine.
        FletLockedLibrary locked = report.Lock.Find("fnv")!;
        Assert.Equal(2, locked.NativeFiles.Count);
        Assert.Contains(locked.NativeFiles, file => file.Platform == other);
        Assert.Equal(["ffi"], locked.GrantedCapabilities);

        Assert.Equal($"ok {Fnv(40)}", RunApp(app, "kernel", 40));
        Assert.Equal("ok 1", RunApp(app, "which", 0));
    }

    [Fact(Timeout = Timeout)]
    public async Task AFileWhoseHashDiffersIsRefusedBeforeAnythingIsUnpacked()
    {
        if (BuildPrebuilt(origin: 1) is not { } prebuilt)
            return;
        await using LocalHttpsServer server = new();
        byte[] tampered = [.. prebuilt, 0];
        server.Serve("/libfnv", tampered);
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0", $"native fnv {Platform} {server.Url("/libfnv")} sha256:{Sha(prebuilt)}\n"));
        string app = App("fnv");

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, server, adding: ["fnv"]));

        Assert.Contains("does not match its hash", refused.Message);
        Assert.Contains("Nothing was installed", refused.Message);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "fnv")));
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
        Assert.False(File.Exists(Path.Combine(_root, "cache", "native-files", Sha(prebuilt))));
        Assert.False(File.Exists(Path.Combine(_root, "cache", "native-files", Sha(tampered))));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "cache", "native-files")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ASecondProjectTakesTheFileFromTheCacheAndFrozenDownloadsOnlyWhatTheLockLists()
    {
        if (BuildPrebuilt(origin: 1) is not { } prebuilt)
            return;
        FrogFolderRegistry registry = Registry();
        string first = App("fnv", name: "first");
        string second = App("fnv", name: "second");
        await using (LocalHttpsServer server = new())
        {
            server.Serve("/libfnv", prebuilt);
            await Publish(registry, FnvPackage("1.0.0", $"native fnv {Platform} {server.Url("/libfnv")} sha256:{Sha(prebuilt)}\n"));
            await Install(first, registry, server, adding: ["fnv"]);
            Assert.Equal(1, server.Requests);

            FrogInstallReport cached = await Install(second, registry, server, adding: ["fnv"]);
            Assert.Equal(1, server.Requests);
            Assert.Equal(FrogNativeOrigin.Cached, Assert.Single(cached.Natives).Origin);
        }
        Assert.Equal($"ok {Fnv(12)}", RunApp(second, "kernel", 12));

        // With the server gone, a frozen install of a fresh checkout works from the cache alone.
        Directory.Delete(Path.Combine(second, ".frog"), recursive: true);
        await using LocalHttpsServer silent = new();
        FrogInstallReport frozen = await Install(second, registry, silent, frozen: true);
        Assert.Equal(0, silent.Requests);
        Assert.Equal(FrogNativeOrigin.Cached, Assert.Single(frozen.Natives).Origin);

        // A lock that does not list the file: --frozen refuses before any request.
        string lockPath = Path.Combine(second, "frog.lock");
        string text = File.ReadAllText(lockPath);
        int start = text.IndexOf(",\n      \"natives\"", StringComparison.Ordinal);
        int end = text.IndexOf(']', start) + 1;
        File.WriteAllText(lockPath, text[..start] + text[end..]);
        Directory.Delete(Path.Combine(second, ".frog"), recursive: true);
        Directory.Delete(Path.Combine(_root, "cache", "native-files"), recursive: true);
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(second, registry, silent, frozen: true));
        Assert.Contains("does not record the native file 'fnv'", refused.Message);
        Assert.Equal(0, silent.Requests);
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageWithoutAFileForThisPlatformDownloadsNothingAndSaysSo()
    {
        await using LocalHttpsServer server = new();
        server.Serve("/a", [1]);
        string[] others = FletNativeLibrary.KnownPlatforms.Where(platform => platform != Platform).Take(2).ToArray();
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0", string.Concat(others.Select(platform =>
            $"native fnv {platform} {server.Url("/a")} sha256:{Sha([1])}\n"))));
        string app = App("fnv");

        FrogInstallReport report = await Install(app, registry, server, adding: ["fnv"]);

        Assert.Equal(0, server.Requests);
        Assert.Empty(report.Natives);
        string warning = Assert.Single(report.Warnings);
        Assert.Contains($"no native library 'fnv' for {Platform}", warning);
        Assert.Contains(others[0], warning);
    }

    [Fact(Timeout = Timeout)]
    public async Task RedirectsAreFollowedReportedWhenTheyChangeHostAndBounded()
    {
        if (BuildPrebuilt(origin: 1) is not { } prebuilt)
            return;
        await using LocalHttpsServer server = new();
        server.Redirect("/start", "/same-host");
        server.Redirect("/same-host", server.Url("/file", host: "127.0.0.1"));
        server.Serve("/file", prebuilt);
        for (int hop = 0; hop < 8; hop++)
            server.Redirect($"/loop{hop}", $"/loop{hop + 1}");
        string cache = Path.Combine(_root, "fetch-cache");
        using FrogNativeFetcher fetcher = new(cache, handler: server.CreateHandler());

        FrogFetchedNativeFile fetched = await fetcher.FetchAsync(
            new FletNativeDownload("fnv", Platform, server.Url("/start"), Sha(prebuilt), 1), "fnv 1.0.0");

        Assert.Equal(["/start", "/same-host", "/file"], server.Paths);
        string notice = Assert.Single(fetched.Notices);
        Assert.Contains("redirected to another host, 127.0.0.1", notice);
        Assert.Equal(prebuilt, File.ReadAllBytes(fetched.CachePath));

        FrogPackageException loop = await Assert.ThrowsAsync<FrogPackageException>(() => fetcher.FetchAsync(
            new FletNativeDownload("fnv", Platform, server.Url("/loop0"), new string('e', 64), 1), "fnv 1.0.0"));
        Assert.Contains($"redirected more than {FrogNativeFetcher.MaxRedirects} times", loop.Message);

        // A redirect from https to plain http is refused, wherever it points.
        server.Redirect("/downgrade", $"http://localhost:{server.Port}/file");
        FrogPackageException downgrade = await Assert.ThrowsAsync<FrogPackageException>(() => fetcher.FetchAsync(
            new FletNativeDownload("fnv", Platform, server.Url("/downgrade"), new string('f', 64), 1), "fnv 1.0.0"));
        Assert.Contains("never follows https to plain http", downgrade.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task AFileOverTheSizeLimitIsRefusedWithOrWithoutAContentLength()
    {
        await using LocalHttpsServer server = new();
        byte[] large = new byte[64 * 1024];
        Random.Shared.NextBytes(large);
        server.Serve("/declared", large);
        server.Serve("/chunked", large, chunked: true);
        string cache = Path.Combine(_root, "fetch-cache");
        using FrogNativeFetcher fetcher = new(cache, maxBytes: 16 * 1024, handler: server.CreateHandler());

        foreach (string path in (string[])["/declared", "/chunked"])
        {
            FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => fetcher.FetchAsync(
                new FletNativeDownload("big", Platform, server.Url(path), Sha(large), 1), "big 1.0.0"));
            Assert.Contains("over the 16 KiB limit", refused.Message);
        }
        Assert.Empty(Directory.EnumerateFiles(cache));
    }

    [Fact(Timeout = Timeout)]
    public async Task ADamagedCacheEntryIsDownloadedAgain()
    {
        await using LocalHttpsServer server = new();
        byte[] content = Encoding.UTF8.GetBytes("a library, honestly");
        server.Serve("/lib", content);
        string cache = Path.Combine(_root, "fetch-cache");
        using FrogNativeFetcher fetcher = new(cache, handler: server.CreateHandler());
        FletNativeDownload download = new("lib", Platform, server.Url("/lib"), Sha(content), 1);

        FrogFetchedNativeFile first = await fetcher.FetchAsync(download, "lib 1.0.0");
        File.WriteAllText(first.CachePath, "tampered with in the cache");
        FrogFetchedNativeFile second = await fetcher.FetchAsync(download, "lib 1.0.0");

        Assert.True(second.Downloaded);
        Assert.Equal(2, server.Requests);
        Assert.Equal(content, File.ReadAllBytes(second.CachePath));
    }

    // ───────────────────────────── C and C++ from source ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task ACLibraryIsBuiltFromSourceCachedByItsStampAndCalledOnEveryTier()
    {
        if (ThreeTiers.FindCompiler() is null)
            return;
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0", "native fnv source csrc fnv1a.c -DFNV_ORIGIN=2\n", withSources: true));
        string app = App("fnv");

        FrogInstallReport report = await Install(app, registry, adding: ["fnv"]);

        FrogNativeOutcome outcome = Assert.Single(report.Natives);
        Assert.Equal(FrogNativeOrigin.BuiltFromSource, outcome.Origin);
        Assert.Contains("built from 1 C file", outcome.Detail);
        Assert.Equal($"ok {Fnv(33)}", RunApp(app, "kernel", 33));
        Assert.Equal("ok 2", RunApp(app, "which", 0));

        // Unchanged inputs: nothing is rebuilt; a fresh checkout takes the library from the build cache.
        Assert.Equal(FrogNativeOrigin.UpToDate, Assert.Single((await Install(app, registry)).Natives).Origin);
        Directory.Delete(Path.Combine(app, ".frog", "native"), recursive: true);
        Assert.Equal(FrogNativeOrigin.FromBuildCache, Assert.Single((await Install(app, registry)).Natives).Origin);
        Assert.Equal($"ok {Fnv(5)}", RunApp(app, "kernel", 5));
    }

    [Fact(Timeout = Timeout)]
    public async Task FromSourceBuildsEvenWhenAPrebuiltFileExistsUntilPrebuiltIsAskedFor()
    {
        if (BuildPrebuilt(origin: 1) is not { } prebuilt)
            return;
        FrogFolderRegistry registry = Registry();
        string package = FnvPackage("1.0.0",
            $"native fnv {Platform} prebuilt/{FletNativeFiles.ConventionalFileName("fnv", Platform)}\n" +
            "native fnv source csrc fnv1a.c -DFNV_ORIGIN=2\n", withSources: true);
        Directory.CreateDirectory(Path.Combine(package, "prebuilt"));
        File.WriteAllBytes(Path.Combine(package, "prebuilt", FletNativeFiles.ConventionalFileName("fnv", Platform)), prebuilt);
        await Publish(registry, package);
        string app = App("fnv");

        Assert.Equal(FrogNativeOrigin.Shipped, Assert.Single((await Install(app, registry, adding: ["fnv"])).Natives).Origin);
        Assert.Equal("ok 1", RunApp(app, "which", 0));

        Assert.Equal(FrogNativeOrigin.BuiltFromSource, Assert.Single((await Install(app, registry, fromSource: true)).Natives).Origin);
        Assert.Equal("ok 2", RunApp(app, "which", 0));

        // Remembered: a plain install (frog run does one) keeps the source build.
        Assert.Equal(FrogNativeOrigin.UpToDate, Assert.Single((await Install(app, registry)).Natives).Origin);
        Assert.Equal("ok 2", RunApp(app, "which", 0));

        Assert.Equal(FrogNativeOrigin.Shipped, Assert.Single((await Install(app, registry, prebuilt: true)).Natives).Origin);
        Assert.Equal("ok 1", RunApp(app, "which", 0));
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "native", "fnv", "fnv")));
    }

    [Fact(Timeout = Timeout)]
    public async Task CompilerWarningsAreShownAndErrorsStopTheInstallWithTheCompilersOutput()
    {
        if (ThreeTiers.FindCompiler() is null)
            return;
        FrogFolderRegistry registry = Registry();
        string warned = FnvPackage("1.0.0", "native fnv source csrc\n", withSources: true);
        File.WriteAllText(Path.Combine(warned, "csrc", "noise.c"), "int fnv_noise(void) { int unused_variable; return 0; }\n");
        await Publish(registry, warned);
        string app = App("fnv");

        FrogInstallReport report = await Install(app, registry, adding: ["fnv"]);
        Assert.Contains(report.Warnings, warning => warning.Contains("unused_variable", StringComparison.Ordinal));
        Assert.Contains("built from 2 C files", Assert.Single(report.Natives).Detail);

        string broken = FnvPackage("1.0.1", "native fnv source csrc\n", withSources: true);
        File.WriteAllText(Path.Combine(broken, "csrc", "broken.c"), "int fnv_broken(void) { return missing_symbol_here; }\n");
        await Publish(registry, broken);
        FrogPackageException failed = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, update: []));
        Assert.Contains("could not build the native library 'fnv'", failed.Message);
        Assert.Contains("missing_symbol_here", failed.Message);
        // The lock still describes what is installed.
        Assert.Equal("1.0.0", FrogProject.Load(app).ReadLock()!.Find("fnv")!.Version);
    }

    [Fact(Timeout = Timeout)]
    public async Task AMissingCompilerIsAnErrorThatNamesIt()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0", "native fnv source csrc fnv1a.c\n", withSources: true));
        string app = App("fnv");
        string missing = Path.Combine(_root, "no-such-compiler", "cc");

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(app, registry, adding: ["fnv"], builder: new FrogNativeBuilder(new FrogNativeBuildOptions { CCompiler = missing })));

        Assert.Contains($"'{missing}' named by --cc was not found", refused.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task WithoutABuilderTheInstallerRunsNoCompilerAndSaysWhy()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, FnvPackage("1.0.0", "native fnv source csrc fnv1a.c\n", withSources: true));
        string app = App("fnv");

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogInstaller.InstallAsync(new FrogInstallRequest
            {
                Project = FrogProject.Load(app),
                Registry = registry,
                Cache = new FrogCache(Path.Combine(_root, "cache")),
                Adding = ["fnv"]
            }));

        Assert.Contains("does not build native code", refused.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task AHeaderOnlyCppLibraryBehindAShimNeverLetsAnExceptionCrossIntoFroglet()
    {
        if (ThreeTiers.FindCompiler() is null || !ThreeTiers.HasTool("clang++") && !ThreeTiers.HasTool("g++"))
            return;
        FrogFolderRegistry registry = Registry();
        string package = Project("stats-1.0.0", """
            name stats
            version 1.0.0
            froglet 0.1
            license MIT
            upstream https://example.org/ministats 1.0.0
            capabilities ffi
            include std
            native stats source shim shim.cpp
            """,
            ("LICENSE", "MIT License\n"),
            ("stats.flet", """
                extern "stats" fun stats_median(values: List<Int>): Int
                extern "stats" fun stats_at(values: List<Int>, index: Int): Int
                extern "stats" fun stats_take_error(): Int

                fun check(result: Int): Int {
                    Int code = stats_take_error();
                    if (code == 2) { throw Error("STATS_INVALID", "the C++ library refused its argument"); }
                    if (code == 3) { throw Error("STATS_RANGE", "an index outside the list"); }
                    if (code != 0) { throw Error("STATS_FAILED", "the C++ library failed"); }
                    return result;
                }

                export fun median(values: List<Int>): Int {
                    return check(stats_median(values));
                }

                export fun at(values: List<Int>, index: Int): Int {
                    return check(stats_at(values, index));
                }
                """),
            ("shim/ministats.hpp", """
                // A header-only C++ library, as most are: templates, the standard library, exceptions.
                #pragma once
                #include <algorithm>
                #include <cstddef>
                #include <stdexcept>
                #include <vector>

                namespace ministats {
                template <class T>
                T median(std::vector<T> values) {
                    if (values.empty())
                        throw std::invalid_argument("the median of nothing");
                    std::sort(values.begin(), values.end());
                    std::size_t middle = values.size() / 2;
                    return values.size() % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
                }

                template <class T>
                T at(const std::vector<T>& values, std::size_t index) {
                    return values.at(index);
                }
                }
                """),
            ("shim/shim.cpp", """
                // The package's extern "C" boundary over the header-only library.
                #include <cstddef>
                #include <cstdint>
                #include <vector>
                #include <froglet_boundary.hpp>
                #include "ministats.hpp"

                FROGLET_ERRORS(stats)

                FROGLET_EXPORT std::int64_t stats_median(const std::int64_t* values, std::size_t count) noexcept {
                    return froglet::guard([&] {
                        return ministats::median(std::vector<std::int64_t>(values, values + count));
                    }, std::int64_t{0});
                }

                FROGLET_EXPORT std::int64_t stats_at(const std::int64_t* values, std::size_t count, std::int64_t index) noexcept {
                    return froglet::guard([&] {
                        return ministats::at(std::vector<std::int64_t>(values, values + count), static_cast<std::size_t>(index));
                    }, std::int64_t{0});
                }
                """));
        await Publish(registry, package);
        string app = Project("app", "include std\ndependency stats ^1.0.0\n", ("main.flet", """
            import stats.{median, at};

            fun kernel(count: Int): Int {
                List<Int> values = [];
                Int index = 0;
                while (index < count) {
                    values.add((index * 37) % 101);
                    index += 1;
                }
                return median(values);
            }

            fun pick(index: Int): Int {
                List<Int> values = [10, 20, 30];
                return at(values, index);
            }
            """));

        FrogInstallReport report = await Install(app, registry, adding: ["stats"]);
        Assert.Contains("built from 1 C++ file", Assert.Single(report.Natives).Detail);

        List<long> values = Enumerable.Range(0, 9).Select(index => (long)(index * 37 % 101)).Order().ToList();
        Assert.Equal($"ok {values[4]}", RunApp(app, "kernel", 9));
        Assert.Equal("ok 20", RunApp(app, "pick", 1));
        // The C++ exceptions stay on the C++ side; Froglet sees its own errors, the same on every tier.
        Assert.Equal("error STATS_INVALID", RunApp(app, "kernel", 0));
        Assert.Equal("error STATS_RANGE", RunApp(app, "pick", 7));
        // And the error does not linger: the next call on the same thread succeeds.
        Assert.Equal("ok 30", RunApp(app, "pick", 2));
    }

    // ───────────────────────────── Rust crates ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task ARustWrapperCrateWithAPathDependencyIsBuiltOfflineOnlyForAPackageAddedByName()
    {
        if (!ThreeTiers.HasTool("cargo"))
            return;
        FrogFolderRegistry registry = Registry();
        await Publish(registry, RustPackage("1.0.0", cargoLock: null));
        string app = Project("app", "include std\ndependency rfnv ^1.0.0\n", ("main.flet", """
            import rfnv.{hash};

            fun kernel(count: Int): Int {
                List<Int> values = [];
                Int index = 0;
                while (index < count) {
                    values.add(index * 7919 + 13);
                    index += 1;
                }
                return hash(values);
            }
            """));

        // Not added by name (a hand-written dependency line): cargo does not run.
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, allowed: ["ffi"]));
        Assert.Contains("runs the crate's build.rs", refused.Message);
        Assert.Contains("frog add rfnv", refused.Hint);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "native")));

        FrogInstallReport report = await Install(app, registry, adding: ["rfnv"]);
        Assert.Equal(["rfnv"], report.CargoGranted);
        Assert.True(report.Lock.Find("rfnv")!.CargoAllowed);
        FrogNativeOutcome outcome = Assert.Single(report.Natives);
        Assert.Equal(FrogNativeOrigin.BuiltWithCargo, outcome.Origin);
        Assert.Contains("offline", outcome.Detail);
        Assert.Equal($"ok {Fnv(21)}", RunApp(app, "kernel", 21));

        // The grant is in the lock: a later install (a fresh checkout) builds without asking again.
        Directory.Delete(Path.Combine(app, ".frog"), recursive: true);
        FrogInstallReport again = await Install(app, registry);
        Assert.Empty(again.CargoGranted);
        Assert.Equal($"ok {Fnv(3)}", RunApp(app, "kernel", 3));
    }

    [Fact(Timeout = Timeout)]
    public async Task ACrateBroughtInByAnotherPackageIsNeverBuiltWithCargo()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, RustPackage("1.0.0", cargoLock: null));
        await Publish(registry, Project("game-1.0.0",
            "name game\nversion 1.0.0\nfroglet 0.1\nlicense MIT\ninclude std\ndependency rfnv ^1.0.0\n",
            ("game.flet", "import rfnv.{hash};\nexport fun score(values: List<Int>): Int { return hash(values); }\n")));
        string app = Project("app", "include std\ndependency game ^1.0.0\n", ("main.flet", "import game.{score};\n"));

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => Install(app, registry, adding: ["game"]));

        Assert.Contains("comes in through game", refused.Message);
        Assert.Contains("frog add rfnv", refused.Hint);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ACrateThatDownloadsCratesNeedsTheNetworkAllowedBeforeAnythingIsUnpacked()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, RustPackage("1.0.0", cargoLock: """
            version = 4

            [[package]]
            name = "adler2"
            version = "2.0.0"
            source = "registry+https://github.com/rust-lang/crates.io-index"
            checksum = "512761e0bb2578dd7380c6baaa0f4ce03e84f95e960231d1dec8bf4d7d6e2627"
            """));
        string app = App("rfnv", import: "hash");
        List<FrogNetworkBuildRequest> asked = [];

        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            Install(app, registry, adding: ["rfnv"], confirmNetwork: request =>
            {
                asked.Add(request);
                return false;
            }));

        FrogNetworkBuildRequest question = Assert.Single(asked);
        Assert.Equal(["adler2 2.0.0"], question.Crates);
        Assert.Contains("run their build.rs scripts", question.Describe());
        Assert.Contains("--allow-network-build", refused.Hint);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages")));
        Assert.False(File.Exists(Path.Combine(app, "frog.lock")));
    }

    /// <summary>The one test that reaches crates.io, run only when <c>FROG_TEST_NETWORK=1</c>.</summary>
    [Fact(Timeout = Timeout)]
    public async Task OptIn_ARealCrateFromCratesIoIsBuiltAsItsCargoLockPins()
    {
        if (Environment.GetEnvironmentVariable("FROG_TEST_NETWORK") != "1" || !ThreeTiers.HasTool("cargo"))
            return;
        string package = Project("radler-1.0.0", """
            name radler
            version 1.0.0
            froglet 0.1
            license MIT
            upstream https://github.com/oyvindln/adler2 2.0.0
            capabilities ffi
            include std
            native radler cargo crate
            """,
            ("LICENSE", "MIT License\n"),
            ("radler.flet", """
                extern "radler" fun radler_adler32(bytes: List<UInt8>): Int
                export fun checksum(bytes: List<UInt8>): Int { return radler_adler32(bytes); }
                """),
            ("crate/Cargo.toml", """
                [package]
                name = "radler"
                version = "0.1.0"
                edition = "2021"

                [lib]
                path = "src/lib.rs"

                [dependencies]
                adler2 = "=2.0.0"
                """),
            ("crate/src/lib.rs", """
                #[no_mangle]
                pub unsafe extern "C" fn radler_adler32(bytes: *const u8, count: usize) -> i64 {
                    let slice = if count == 0 { &[][..] } else { std::slice::from_raw_parts(bytes, count) };
                    adler2::adler32_slice(slice) as i64
                }
                """));
        (int exit, _, string error) = ThreeTiers.Execute("cargo", ["generate-lockfile", "--manifest-path",
            Path.Combine(package, "crate", "Cargo.toml")], package);
        Assert.True(exit == 0, error);
        FrogFolderRegistry registry = Registry();
        await Publish(registry, package);
        string app = Project("app", "include std\ndependency radler ^1.0.0\n", ("main.flet", """
            import radler.{checksum};
            fun kernel(count: Int): Int {
                List<UInt8> bytes = [];
                Int index = 0;
                while (index < count) { bytes.add(index % 251); index += 1; }
                return checksum(bytes);
            }
            """));

        FrogInstallReport report = await Install(app, registry, adding: ["radler"], allowNetwork: true);

        Assert.Contains(report.Notices, notice => notice.Contains("adler2 2.0.0", StringComparison.Ordinal));
        uint a = 1, b = 0;
        for (int index = 0; index < 1000; index++)
        {
            a = (a + (uint)(index % 251)) % 65521;
            b = (b + a) % 65521;
        }
        Assert.Equal($"ok {(b << 16) | a}", RunApp(app, "kernel", 1000));
    }

    // ───────────────────────────── the project's own libraries, publishing ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task APackagesAuthorRunsItsOwnSourcesBeforePublishing()
    {
        if (ThreeTiers.FindCompiler() is null)
            return;
        string package = FnvPackage("1.0.0", "native fnv source csrc fnv1a.c -DFNV_ORIGIN=3\n", withSources: true);
        File.WriteAllText(Path.Combine(package, "check.flet"), "import fnv.{origin};\nfun which(unused: Int): Int { return origin(); }\n");
        FrogProject project = FrogProject.Load(package);
        Assert.True(FrogNativeInstaller.NeedsInstall(project));

        FrogInstallReport report = await Install(package, Registry());

        FrogNativeOutcome outcome = Assert.Single(report.Natives);
        Assert.Equal(FrogNativeInstaller.ProjectOwner, outcome.Owner);
        Assert.False(FrogNativeInstaller.NeedsInstall(FrogProject.Load(package)));
        Assert.Equal("ok 3", RunApp(package, "which", 0, entry: "check.flet"));

        // Editing a source is noticed without running any tool: the next frog run installs again.
        File.AppendAllText(Path.Combine(package, "csrc", "fnv1a.c"), "\n/* edited */\n");
        Assert.True(FrogNativeInstaller.NeedsInstall(FrogProject.Load(package)));
    }

    [Fact]
    public void PublishingANativePackageNeedsFfiHttpsAndEverySourceItDeclares()
    {
        string withoutFfi = FnvPackage("1.0.0", "native fnv source csrc fnv1a.c\n", withSources: true, capabilities: null);
        Assert.Contains("does not declare the 'ffi' capability",
            Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(withoutFfi))).Message);

        string loopback = FnvPackage("1.0.1",
            $"native fnv {Platform} http://localhost:1/libfnv.dylib sha256:{new string('0', 64)}\n");
        Assert.Contains("only this machine can reach",
            Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(loopback))).Message);

        string missing = FnvPackage("1.0.2", "native fnv source csrc fnv1a.c gone.c\n", withSources: true);
        Assert.Contains("'csrc/gone.c'",
            Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(missing))).Message);

        string noUpstream = FnvPackage("1.0.3", "native fnv source csrc fnv1a.c\n", withSources: true, upstream: false);
        Assert.Contains("does not say where it comes from",
            Assert.Throws<FrogPackageException>(() => FrogPublisher.Pack(FrogProject.Load(noUpstream))).Message);

        // cargo's build output next to a crate never travels.
        string rust = RustPackage("1.0.0", cargoLock: null);
        Directory.CreateDirectory(Path.Combine(rust, "crate", "target", "release"));
        File.WriteAllText(Path.Combine(rust, "crate", "target", "release", "librfnv.dylib"), "build output");
        IReadOnlyList<string> files = FrogPublisher.Pack(FrogProject.Load(rust)).Files;
        Assert.Contains("crate/Cargo.toml", files);
        Assert.DoesNotContain(files, file => file.Contains("/target/", StringComparison.Ordinal));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static string Platform => FletNativeLibrary.CurrentPlatform;

    private static long Fnv(int count)
    {
        ulong hash = 14695981039346656037;
        for (int index = 0; index < count; index++)
        {
            ulong value = (ulong)(index * 7919L + 13);
            for (int shift = 0; shift < 64; shift += 8)
            {
                hash ^= (value >> shift) & 0xff;
                hash *= 1099511628211;
            }
        }
        return (long)hash;
    }

    private static string Sha(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>The FNV library compiled here, as a package author's CI would: an <c>@rpath</c> install name on macOS.</summary>
    private byte[]? BuildPrebuilt(int origin)
    {
        if (ThreeTiers.FindCompiler() is not { } compiler)
            return null;
        string work = Path.Combine(_root, "prebuilt-" + origin);
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "fnv1a.c"), FnvC);
        string output = Path.Combine(work, FletNativeFiles.ConventionalFileName("fnv", Platform));
        List<string> arguments = ["-std=c11", "-O2", "-fPIC", $"-DFNV_ORIGIN={origin}", Path.Combine(work, "fnv1a.c"), "-o", output];
        arguments.AddRange(OperatingSystem.IsMacOS()
            ? ["-dynamiclib", "-install_name", "@rpath/" + Path.GetFileName(output)]
            : ["-shared"]);
        (int exit, _, string error) = ThreeTiers.Execute(compiler, arguments, work);
        Assert.True(exit == 0, error);
        return File.ReadAllBytes(output);
    }

    private string FnvPackage(string version, string natives, bool withSources = false, string? capabilities = "ffi",
        bool upstream = true)
    {
        List<(string, string)> files = [("LICENSE", "MIT License\n"), ("fnv.flet", FnvFlet)];
        if (withSources)
            files.Add(("csrc/fnv1a.c", FnvC));
        return Project($"fnv-{version}",
            $"name fnv\nversion {version}\nfroglet 0.1\nlicense MIT\n" +
            (upstream ? "upstream https://example.org/fnv 1.0.0\n" : "") +
            (capabilities is null ? "" : $"capabilities {capabilities}\n") +
            "include std\n" + natives,
            files.ToArray());
    }

    private string RustPackage(string version, string? cargoLock)
    {
        List<(string, string)> files =
        [
            ("LICENSE", "MIT License\n"),
            ("rfnv.flet", """
                extern "rfnv" fun rfnv1a64(values: List<Int>): Int
                export fun hash(values: List<Int>): Int { return rfnv1a64(values); }
                """),
            ("crate/Cargo.toml", """
                [package]
                name = "rfnv"
                version = "0.1.0"
                edition = "2021"

                [lib]
                path = "src/lib.rs"

                [dependencies]
                fnvcore = { path = "../fnvcore" }
                """),
            ("crate/src/lib.rs", """
                #[no_mangle]
                pub unsafe extern "C" fn rfnv1a64(values: *const i64, count: usize) -> i64 {
                    let slice = if count == 0 { &[][..] } else { std::slice::from_raw_parts(values, count) };
                    fnvcore::fnv1a64(slice)
                }
                """),
            ("fnvcore/Cargo.toml", """
                [package]
                name = "fnvcore"
                version = "0.1.0"
                edition = "2021"
                """),
            ("fnvcore/src/lib.rs", """
                pub fn fnv1a64(values: &[i64]) -> i64 {
                    let mut hash: u64 = 14695981039346656037;
                    for value in values {
                        let value = *value as u64;
                        for shift in (0..64).step_by(8) {
                            hash ^= (value >> shift) & 0xff;
                            hash = hash.wrapping_mul(1099511628211);
                        }
                    }
                    hash as i64
                }
                """)
        ];
        if (cargoLock is not null)
            files.Add(("crate/Cargo.lock", cargoLock));
        return Project($"rfnv-{version}",
            $"name rfnv\nversion {version}\nfroglet 0.1\nlicense MIT\nupstream https://example.org/rfnv 1.0.0\n" +
            "capabilities ffi\ninclude std\nnative rfnv cargo crate\n",
            files.ToArray());
    }

    private string App(string dependency, string name = "app", string import = "hash, origin") =>
        Project(name, $"include std\ndependency {dependency} ^1.0.0\n",
            ("main.flet", dependency == "fnv" && import == "hash, origin" ? FnvApp : $"import {dependency}.{{{import}}};\n"));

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

    private static FletPackageMetadata Metadata(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return result.Manifest!.Package;
    }

    private FrogFolderRegistry Registry() => new(Path.Combine(_root, "registry"));

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(directory)).Archive, null);

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry, LocalHttpsServer? server = null,
        IReadOnlyCollection<string>? adding = null, IReadOnlyCollection<string>? update = null, bool frozen = false,
        IReadOnlyCollection<string>? allowed = null,
        bool fromSource = false, bool prebuilt = false, IFrogNativeBuilder? builder = null, bool allowNetwork = false,
        Func<FrogNetworkBuildRequest, bool>? confirmNetwork = null) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Adding = adding ?? [],
            AllowedCapabilities = allowed ?? [],
            Update = update,
            Frozen = frozen,
            Native = new FrogNativeOptions
            {
                Builder = builder ?? new FrogNativeBuilder(),
                FromSource = fromSource,
                Prebuilt = prebuilt,
                HttpHandler = server?.CreateHandler(),
                AllowNetworkBuild = allowNetwork,
                ConfirmNetworkBuild = confirmNetwork
            }
        });

    /// <summary>Compiles the project's entry with the libraries the install mapped, and runs it on the three tiers.</summary>
    private static string RunApp(string project, string function, long argument, string entry = "main.flet")
    {
        FrogProject loaded = FrogProject.Load(project);
        FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(loaded.Manifest, new DiagnosticBag());
        FletHost host = ThreeTiers.Host(FrogNativeInstaller.LoadableLibraries(loaded, installed)
            .Select(library => (library.Name, library.Path)));
        BytecodeModule module = ThreeTiers.Compile(Path.Combine(project, entry), host);
        return ThreeTiers.Agree(module, host, function, argument);
    }
}
