using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>Protocol v1 is what frog already speaks: frog's own client must work against frogpkg unchanged.</summary>
public sealed class ProtocolTests
{
    [Fact]
    public async Task FrogsHttpClientPublishesReadsDownloadsAndSearches()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice);
        using FrogHttpRegistry client = registry.Client();

        byte[] archive = registry.Archive("greet");
        FrogPublishedVersion published = await client.PublishAsync(archive, token);
        Assert.Equal("1.0.0", published.Version);
        Assert.Equal("alice", published.Publisher);
        Assert.Equal(FrogArchive.Integrity(archive), published.Integrity);

        FrogPackageIndex? index = await client.GetIndexAsync("greet");
        Assert.NotNull(index);
        Assert.Equal(["alice"], index!.Owners);
        Assert.Equal(published.Integrity, index.Versions.Single().Integrity);
        Assert.NotNull(index.Versions.Single().PublishedAt);

        byte[] downloaded = await client.DownloadAsync("greet", "1.0.0");
        Assert.Equal(archive, downloaded);

        IReadOnlyList<FrogSearchHit> hits = await client.SearchAsync("gre");
        Assert.Equal("greet", hits.Single().Name);
        Assert.Null(await client.GetIndexAsync("absent"));
    }

    [Fact]
    public async Task ThePublishedIndexIsTheSameJsonAFolderRegistryWrites()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", "1.0.0"));
        await registry.PublishAsync(token, registry.Archive("greet", "1.1.0"));
        HttpResponseMessage response = await registry.Http.GetAsync("v1/packages/greet");
        byte[] served = await response.Content.ReadAsByteArrayAsync();
        FrogPackageIndex index = FrogJson.ReadIndex(served);
        Assert.Equal(served, FrogJson.Serialize(index)); // the bytes frog's own writer makes
        Assert.Equal(["1.0.0", "1.1.0"], index.Versions.Select(version => version.Version));
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType!.ToString());
    }

    [Fact]
    public async Task IndexAnswersNotModifiedToItsETag()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        HttpResponseMessage first = await registry.Http.GetAsync("v1/packages/greet");
        string etag = first.Headers.ETag!.Tag;
        using HttpRequestMessage again = new(HttpMethod.Get, "v1/packages/greet");
        again.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        Assert.Equal(HttpStatusCode.NotModified, (await registry.Http.SendAsync(again)).StatusCode);
        Assert.Contains("max-age=60", first.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task APublishedVersionNeverChanges()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(token, registry.Archive("greet"))).StatusCode);
        HttpResponseMessage again = await registry.PublishAsync(token, registry.Archive("greet", source: "export fun other(): Int { return 1; }"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        using FrogHttpRegistry client = registry.Client();
        Assert.Contains("never changes", (await Assert.ThrowsAsync<FrogPublishConflictException>(() =>
            client.PublishAsync(registry.Archive("greet"), token))).Message);
    }

    [Fact]
    public async Task ConcurrentPublishesOfOneVersionLeaveOneWinnerAndConsistentBytes()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", "0.1.0"));
        byte[][] archives = Enumerable.Range(0, 8)
            .Select(index => registry.Archive("greet", "1.0.0", source: $"export fun n(): Int {{ return {index}; }}")).ToArray();
        HttpResponseMessage[] responses = await Task.WhenAll(archives.Select(archive => registry.PublishAsync(token, archive)));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        using FrogHttpRegistry client = registry.Client();
        FrogPublishedVersion recorded = (await client.GetIndexAsync("greet"))!.Find("1.0.0")!;
        Assert.Equal(recorded.Integrity, FrogArchive.Integrity(await client.DownloadAsync("greet", "1.0.0")));
    }

    [Fact]
    public async Task TwoPublishersRacingForANewNameLeaveItToOneOfThem()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        string[] tokens = [await registry.TokenAsync(await registry.UserAsync("alice")), await registry.TokenAsync(await registry.UserAsync("bob"))];
        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(index =>
            registry.PublishAsync(tokens[index % 2], registry.Archive("fresh", $"1.0.{index}"))));
        Assert.DoesNotContain(responses, response => (int)response.StatusCode >= 500);
        List<string> owners = await registry.Store.OwnersAsync("fresh");
        Assert.Single(owners);
        List<VersionRecord> versions = await registry.Store.VersionsAsync("fresh");
        Assert.All(versions, version => Assert.Equal(owners[0], version.Publisher));
    }

    [Fact]
    public async Task DiscoveryDescribesBothProtocols()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        using JsonDocument document = JsonDocument.Parse(await registry.Http.GetStringAsync(".well-known/frogpkg.json"));
        Assert.Equal(["v1", "v2"], document.RootElement.GetProperty("protocols").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(FrogSignatures.Header, document.RootElement.GetProperty("signatureHeader").GetString());
        Assert.Equal("ok", await registry.Http.GetStringAsync("healthz"));
        Assert.StartsWith("ok schema", await registry.Http.GetStringAsync("readyz"));
    }

    [Fact]
    public async Task UnknownApiRoutesAnswerJsonErrors()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        HttpResponseMessage response = await registry.Http.GetAsync("v1/nothing/here");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotNull(FrogJson.ReadError(await response.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task YankThroughV2KeepsTheVersionDownloadableButOutOfRanges()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet", "1.0.0"));
        await registry.PublishAsync(token, registry.Archive("greet", "1.1.0"));
        using FrogHttpRegistry client = registry.Client();
        await client.YankAsync("greet", "1.1.0", undo: false, token);
        FrogPackageIndex index = (await client.GetIndexAsync("greet"))!;
        Assert.True(index.Find("1.1.0")!.Yanked);
        Assert.Equal("1.0.0", index.Latest!.Version);
        Assert.NotEmpty(await client.DownloadAsync("greet", "1.1.0"));
        Assert.Equal("1.0.0", (await registry.Store.PackageAsync("greet"))!.Latest);

        await client.YankAsync("greet", "1.1.0", undo: true, token);
        Assert.False((await client.GetIndexAsync("greet"))!.Find("1.1.0")!.Yanked);
        List<AuditEntry> audit = await registry.Store.AuditLogAsync("greet@1.1.0", 10);
        Assert.Equal(["unyank", "yank", "publish"], audit.Select(entry => entry.Action));
    }

    [Fact]
    public async Task DownloadsAreCountedInBatches()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        for (int index = 0; index < 3; index++)
            await registry.Http.GetByteArrayAsync("v1/packages/greet/1.0.0.zip");
        Assert.Equal(0, (await registry.Store.PackageAsync("greet"))!.Downloads);
        await registry.Registry.FlushDownloadsAsync();
        Assert.Equal(3, (await registry.Store.PackageAsync("greet"))!.Downloads);
        Assert.Equal(3, (await registry.Store.VersionAsync("greet", "1.0.0"))!.Downloads);
    }

    [Fact]
    public async Task ArchiveDownloadsRedirectToTheCdnWhenOneIsConfigured()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.ArchiveBase = new Uri("https://cdn.example/"));
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        HttpResponseMessage response = await registry.Http.GetAsync("v1/packages/greet/1.0.0.zip");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://cdn.example/v1/packages/greet/1.0.0.zip", response.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task TheStaticMirrorServesFrogWithEveryNodeDown()
    {
        RegistryFixture registry = await RegistryFixture.StartAsync();
        string blobs = Path.Combine(registry.Root, "blobs");
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] archive = registry.Archive("greet");
        await registry.PublishAsync(token, archive);
        await registry.RunJobsAsync();
        string served = await registry.Http.GetStringAsync("v1/packages/greet");
        await registry.App.StopAsync();

        // The bucket alone, behind any static file server (a CDN): frog reads the index and downloads the archive.
        FileBlobStore store = new(blobs);
        using FrogHttpRegistry client = new(new Uri("https://cdn.example/"), new StaticBucket(store));
        FrogPackageIndex index = (await client.GetIndexAsync("greet"))!;
        Assert.Equal(served, Encoding.UTF8.GetString(FrogJson.Serialize(index)));
        Assert.Equal(archive, await client.DownloadAsync("greet", "1.0.0"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        await registry.DisposeAsync();
    }

    /// <summary>A CDN in front of the bucket: GET path → the blob of that key.</summary>
    private sealed class StaticBucket(IBlobStore store) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string key = request.RequestUri!.AbsolutePath.TrimStart('/');
            byte[]? blob = BlobKeys.IsValid(key) ? await store.GetAsync(key, cancellationToken) : null;
            return blob is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(blob) };
        }
    }
}
