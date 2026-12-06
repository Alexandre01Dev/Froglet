using System.Net;
using System.Text;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The store and the blob stores. The same suite runs on SQLite always and on Postgres when FROGPKG_TEST_POSTGRES
/// holds a connection URL (a disposable database: the tables are created in it). S3 runs against a stand-in here and
/// against a real bucket when FROGPKG_TEST_S3 is set (VERIF-WINDOWS.md).
/// </summary>
public sealed class StoreTests
{
    public static TheoryData<string> Databases()
    {
        TheoryData<string> data = ["sqlite"];
        if (Environment.GetEnvironmentVariable("FROGPKG_TEST_POSTGRES") is { Length: > 0 })
            data.Add("postgres");
        return data;
    }

    private static async Task<(RegistryDb Db, Repository Store, string? Folder)> OpenAsync(string kind)
    {
        if (kind == "postgres")
        {
            RegistryDb postgres = RegistryDb.Open(Environment.GetEnvironmentVariable("FROGPKG_TEST_POSTGRES")!);
            await postgres.MigrateAsync();
            await postgres.WriteAsync(session => session.ExecuteAsync(
                "TRUNCATE users, sessions, api_tokens, signing_keys, packages, package_owners, versions, dependencies, reserved_names, " +
                "audit_log, jobs, rate_counters, downloads_daily RESTART IDENTITY CASCADE"));
            return (postgres, new Repository(postgres), null);
        }
        string folder = Path.Combine(Path.GetTempPath(), "store-" + Guid.NewGuid().ToString("N"));
        RegistryDb db = RegistryDb.Open("sqlite:" + Path.Combine(folder, "r.db"));
        await db.MigrateAsync();
        return (db, new Repository(db), folder);
    }

    private static async Task CloseAsync(RegistryDb db, string? folder)
    {
        await db.DisposeAsync();
        if (folder is not null)
            Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task MigrationsAreIdempotentAndConcurrent(string kind)
    {
        (RegistryDb db, _, string? folder) = await OpenAsync(kind);
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => db.MigrateAsync()));
            Assert.Equal(4, await db.SchemaVersionAsync()); // 1: the first schema; 2: owners, organisations, domains, aliases; 3: commands; 4: AI skills
        }
        finally
        {
            await CloseAsync(db, folder);
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task AJobIsClaimedOnceAndTakenOverWhenItsLeaseRunsOut(string kind)
    {
        (RegistryDb db, Repository store, string? folder) = await OpenAsync(kind);
        try
        {
            await store.EnqueueAsync("docs", "a@1.0.0");
            Job?[] claims = await Task.WhenAll(Enumerable.Range(0, 6).Select(index => store.ClaimJobAsync("node" + index, TimeSpan.FromMinutes(5))));
            Assert.Single(claims, claim => claim is not null);
            Assert.Null(await store.ClaimJobAsync("late", TimeSpan.FromMinutes(5)));
            Job? taken = await store.ClaimJobAsync("rescuer", TimeSpan.Zero - TimeSpan.FromMilliseconds(1)); // its node "died"
            Assert.NotNull(taken);
            Assert.Equal(2, taken!.Attempts);
            await store.FailJobAsync(taken.Id, 5, "boom");
            Assert.Null(await store.ClaimJobAsync("again", TimeSpan.FromMinutes(5)));   // failed for good after 5 attempts
            Assert.Equal(0, await store.PendingJobsAsync());
        }
        finally
        {
            await CloseAsync(db, folder);
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task SharedRateCountersCountAcrossCallers(string kind)
    {
        (RegistryDb db, Repository store, string? folder) = await OpenAsync(kind);
        try
        {
            bool[] results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.CountAttemptAsync("login:x", 4, TimeSpan.FromHours(1))));
            Assert.Equal(4, results.Count(ok => ok));
            Assert.True(await store.CountAttemptAsync("login:y", 4, TimeSpan.FromHours(1)));
        }
        finally
        {
            await CloseAsync(db, folder);
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task SearchMatchesLiterallyAndRanksNamesFirst(string kind)
    {
        (RegistryDb db, Repository store, string? folder) = await OpenAsync(kind);
        try
        {
            await db.WriteAsync(async session =>
            {
                foreach ((string name, string description) in new[] { ("json", "JSON"), ("json_ext", "more"), ("text", "json helpers"), ("a_b", "x") })
                {
                    await session.ExecuteAsync("INSERT INTO packages (name, kind, created_at, updated_at, latest, description) VALUES (@n, 'froglet-library', 0, 0, '1.0.0', @d)",
                        "@n", name, "@d", description);
                }
            });
            Assert.Equal(["json", "json_ext", "text"], (await store.SearchAsync("json", 10)).Select(p => p.Name));
            Assert.Equal(["a_b", "json_ext"], (await store.SearchAsync("_", 10)).Select(p => p.Name)); // '_' found as itself
            Assert.Empty(await store.SearchAsync("j_on", 10));                                        // and never a wildcard
            Assert.Empty(await store.SearchAsync("%", 10));
            Assert.Empty(await store.SearchAsync("'; DROP TABLE packages; --", 10));
            Assert.Equal(4, await store.PackageCountAsync());
        }
        finally
        {
            await CloseAsync(db, folder);
        }
    }

    [Fact]
    public async Task ASqliteStoreIsBackedUpWhileItServes()
    {
        (RegistryDb db, Repository store, string? folder) = await OpenAsync("sqlite");
        try
        {
            await store.CreateUserAsync("alice", null, false);
            string copy = Path.Combine(folder!, "backup.db");
            await db.BackupToAsync(copy);
            RegistryDb restored = RegistryDb.Open("sqlite:" + copy);
            Assert.NotNull(await new Repository(restored).UserAsync("alice"));
            await restored.DisposeAsync();
        }
        finally
        {
            await CloseAsync(db, folder);
        }
    }

    [Fact]
    public void PostgresUrlsBecomeConnectionStrings()
    {
        string connection = RegistryDb.ToNpgsql("postgres://frog%40x:p%3Ass@db.example:6543/frogpkg?sslmode=require");
        Assert.Contains("Host=db.example", connection);
        Assert.Contains("Port=6543", connection);
        Assert.Contains("Database=frogpkg", connection);
        Assert.Contains("Username=frog@x", connection);
        Assert.Contains("Password=p:ss", connection);
        Assert.Contains("SSL Mode=Require", connection);
    }

    // ───────────────────────────── S3 ─────────────────────────────

    [Fact]
    public void SigV4MatchesAwsPublishedTestVector()
    {
        // aws-sig-v4-test-suite, get-vanilla: GET / with host and x-amz-date, empty payload.
        SortedDictionary<string, string> headers = new(StringComparer.Ordinal)
        {
            ["host"] = "example.amazonaws.com",
            ["x-amz-date"] = "20150830T123600Z",
        };
        string authorization = SigV4.Authorization("GET", "/", "", headers,
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "us-east-1", "service",
            "AKIDEXAMPLE", "wJalrXUtnFEMI/K7MDENG+bPxRfiCYEXAMPLEKEY", new DateTime(2015, 8, 30, 12, 36, 0, DateTimeKind.Utc));
        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20150830/us-east-1/service/aws4_request, SignedHeaders=host;x-amz-date, " +
                     "Signature=5fa00fa31553b73ebf1942676e86291e8372ff2a2260956d9b8aae1d763fbf31", authorization);
    }

    [Fact]
    public async Task TheS3StoreSignsEveryRequestAndMapsKeysPathStyle()
    {
        FakeBucket bucket = new();
        S3Options options = new(new Uri("https://account.r2.cloudflarestorage.com"), "frogpkg", "auto", "AKID", "SECRET");
        using S3BlobStore store = new(options, bucket) { Clock = () => new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc) };
        await store.PutAsync("v1/packages/json/1.0.0+b.zip", [1, 2, 3], "application/zip", BlobCache.Immutable);
        Assert.Equal([1, 2, 3], await store.GetAsync("v1/packages/json/1.0.0+b.zip"));
        Assert.True(await store.ExistsAsync("v1/packages/json/1.0.0+b.zip"));
        Assert.Null(await store.GetAsync("absent"));
        await store.DeleteAsync("v1/packages/json/1.0.0+b.zip");
        Assert.False(await store.ExistsAsync("v1/packages/json/1.0.0+b.zip"));
        HttpRequestMessage put = bucket.Requests[0];
        Assert.Equal("/frogpkg/v1/packages/json/1.0.0%2Bb.zip", put.RequestUri!.AbsolutePath);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKID/20261202/auto/s3/aws4_request, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature=",
            put.Headers.GetValues("Authorization").Single());
        Assert.Equal("public, max-age=31536000, immutable", bucket.CacheControl[0]);
        Assert.DoesNotContain("SECRET", string.Join("\n", bucket.Requests.SelectMany(request => request.Headers.Select(h => string.Join(",", h.Value)))));
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync("../x", [1], "x", BlobCache.Private));
    }

    [Fact]
    public void S3LocationsNeedHttpsAndCredentialsFromTheEnvironment()
    {
        Dictionary<string, string?> environment = new() { ["FROGPKG_S3_ACCESS_KEY_ID"] = "id", ["FROGPKG_S3_SECRET_ACCESS_KEY"] = "secret" };
        S3Options options = S3Options.Parse("s3://bucket?endpoint=https://acc.r2.cloudflarestorage.com&region=auto", name => environment.GetValueOrDefault(name));
        Assert.Equal("bucket", options.Bucket);
        Assert.Equal("auto", options.Region);
        Assert.Throws<ArgumentException>(() => S3Options.Parse("s3://bucket?endpoint=http://evil.example", name => environment.GetValueOrDefault(name)));
        Assert.NotNull(S3Options.Parse("s3://bucket?endpoint=http://127.0.0.1:9000", name => environment.GetValueOrDefault(name)));
        Assert.NotNull(S3Options.Parse("s3://bucket?endpoint=http://minio:9000&allowHttp=true", name => environment.GetValueOrDefault(name)));
        Assert.Throws<ArgumentException>(() => S3Options.Parse("s3://bucket?endpoint=https://x.example", _ => null));
    }

    [Fact]
    public async Task ARealS3BucketWorksWhenOneIsGiven()
    {
        if (Environment.GetEnvironmentVariable("FROGPKG_TEST_S3") is not { Length: > 0 } location)
            return; // set FROGPKG_TEST_S3=s3://bucket?endpoint=…&region=… and the FROGPKG_S3_* keys (VERIF-WINDOWS.md)
        using S3BlobStore store = new(S3Options.Parse(location));
        string key = "test/" + Guid.NewGuid().ToString("N") + ".txt";
        Assert.True(await store.PingAsync());
        await store.PutAsync(key, Encoding.UTF8.GetBytes("frogpkg"), "text/plain", BlobCache.Private);
        Assert.Equal("frogpkg", Encoding.UTF8.GetString((await store.GetAsync(key))!));
        await store.DeleteAsync(key);
        Assert.Null(await store.GetAsync(key));
    }

    private sealed class FakeBucket : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _objects = new(StringComparer.Ordinal);
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> CacheControl { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Assert.StartsWith("AWS4-HMAC-SHA256 ", request.Headers.GetValues("Authorization").Single());
            string path = request.RequestUri!.AbsolutePath;
            switch (request.Method.Method)
            {
                case "PUT":
                    byte[] body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                    Assert.Equal(SigV4.Hex(System.Security.Cryptography.SHA256.HashData(body)), request.Headers.GetValues("x-amz-content-sha256").Single());
                    CacheControl.Add(request.Headers.CacheControl!.ToString());
                    Assert.Equal("application/zip", request.Content.Headers.ContentType!.MediaType);
                    _objects[path] = body;
                    return new HttpResponseMessage(HttpStatusCode.OK);
                case "GET":
                    return _objects.TryGetValue(path, out byte[]? data)
                        ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }
                        : new HttpResponseMessage(HttpStatusCode.NotFound);
                case "HEAD":
                    return new HttpResponseMessage(_objects.ContainsKey(path) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                case "DELETE":
                    _objects.Remove(path);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                default:
                    return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
            }
        }
    }
}
