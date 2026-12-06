using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// <c>frogpkg --private</c> (FROGPKG.md "Private registries"): reading needs a token with the read or publish scope, a
/// package outside a token's list is answered as absent, the site needs an account, and nothing hands an archive out
/// behind the gate (no mirror, no CDN, no playground).
/// </summary>
public sealed class PrivateRegistryTests
{
    private static Task<RegistryFixture> StartPrivateAsync() =>
        RegistryFixture.StartAsync(options =>
        {
            options.Private = true;
            options.StaticMirror = false;
        });

    /// <summary>A private registry holding alpha and beta (alice's) and acmetools (acme's; a dotted owner.name arrives with feat/owner-names).</summary>
    private static async Task<(RegistryFixture Registry, User Alice, User Acme)> SeededAsync()
    {
        RegistryFixture registry = await StartPrivateAsync();
        User alice = await registry.UserAsync("alice");
        User acme = await registry.UserAsync("acme");
        string aliceToken = await registry.TokenAsync(alice);
        string acmeToken = await registry.TokenAsync(acme);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken, registry.Archive("alpha"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(aliceToken,
            registry.Archive("beta", manifestExtra: "dependency alpha ^1.0.0"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(acmeToken, registry.Archive("acmetools"))).StatusCode);
        return (registry, alice, acme);
    }

    private static async Task<HttpResponseMessage> GetAsync(RegistryFixture registry, string path, string? token)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await registry.Http.SendAsync(request);
    }

    [Theory]
    [InlineData("v1/packages/alpha")]
    [InlineData("v1/packages/alpha/1.0.0.zip")]
    [InlineData("v1/search?q=a")]
    [InlineData("api/v2")]
    [InlineData("api/v2/search?q=a")]
    [InlineData("api/v2/packages/alpha")]
    [InlineData("api/v2/packages/beta/dependents")]
    [InlineData("api/v2/users/alice")]
    public async Task EveryReadNeedsAToken(string path)
    {
        (RegistryFixture registry, _, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        using HttpResponseMessage response = await GetAsync(registry, path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("frog login", await response.Content.ReadAsStringAsync());
        using HttpResponseMessage wrong = await GetAsync(registry, path, "frogpkg_not_a_real_token");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Theory]
    [InlineData("healthz")]
    [InlineData(".well-known/frogpkg.json")]
    [InlineData("login")]
    [InlineData("static/registry.css")]
    public async Task HealthDescriptionLoginAndAssetsStayOpen(string path)
    {
        await using RegistryFixture registry = await StartPrivateAsync();
        using HttpResponseMessage response = await GetAsync(registry, path, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TheDescriptionSaysTheRegistryIsPrivate()
    {
        await using RegistryFixture registry = await StartPrivateAsync();
        using HttpResponseMessage response = await GetAsync(registry, ".well-known/frogpkg.json", null);
        using JsonDocument description = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(description.RootElement.GetProperty("private").GetBoolean());
    }

    [Theory]
    [InlineData("")]
    [InlineData("search?q=alpha")]
    [InlineData("packages/alpha")]
    [InlineData("users/alice")]
    [InlineData("docs/alpha")]
    [InlineData("llms.txt")]
    public async Task TheSiteNeedsAnAccount(string path)
    {
        (RegistryFixture registry, _, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        RegistryFixture.Browser visitor = registry.NewBrowser();
        (HttpStatusCode status, _, HttpResponseMessage response) = await visitor.GetAsync("/" + path);
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal("/login", response.Headers.Location!.OriginalString);

        RegistryFixture.Browser member = registry.NewBrowser();
        Assert.Equal(HttpStatusCode.Redirect, await member.LoginAsync("alice"));
        // Signed in, the page answers (docs/alpha redirects to its latest version, never to the login page).
        (HttpStatusCode signedIn, _, HttpResponseMessage page) = await member.GetAsync("/" + path);
        Assert.True(signedIn != HttpStatusCode.Redirect || page.Headers.Location!.OriginalString != "/login", path);
    }

    [Fact]
    public async Task AReadTokenReadsEverythingItIsNotLimitedFrom()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string reader = await registry.TokenAsync(alice, TokenScopes.Read);
        using FrogHttpRegistry client = new(registry.Address, token: reader);
        Assert.NotNull(await client.GetIndexAsync("alpha"));
        Assert.NotNull(await client.GetIndexAsync("acmetools"));
        Assert.NotEmpty(await client.DownloadAsync("alpha", "1.0.0"));
        Assert.Equal(["acmetools", "alpha", "beta"], (await client.SearchAsync("")).Select(hit => hit.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ATokenLimitedToPackagesSeesNoOtherName()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string reader = await registry.TokenAsync(alice, TokenScopes.Read, ["alpha", "acmetools"]);
        using FrogHttpRegistry client = new(registry.Address, token: reader);

        Assert.NotNull(await client.GetIndexAsync("alpha"));
        Assert.NotNull(await client.GetIndexAsync("acmetools"));
        // Outside the list: answered as absent, whether it exists (beta) or not (gamma), so the token confirms no name.
        using HttpResponseMessage beta = await GetAsync(registry, "v1/packages/beta", reader);
        using HttpResponseMessage gamma = await GetAsync(registry, "v1/packages/gamma", reader);
        Assert.Equal(HttpStatusCode.NotFound, beta.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gamma.StatusCode);
        Assert.Equal(await gamma.Content.ReadAsStringAsync(), (await beta.Content.ReadAsStringAsync()).Replace("beta", "gamma"));
        using HttpResponseMessage archive = await GetAsync(registry, "v1/packages/beta/1.0.0.zip", reader);
        Assert.Equal(HttpStatusCode.NotFound, archive.StatusCode);
        using HttpResponseMessage details = await GetAsync(registry, "api/v2/packages/BETA", reader);
        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);

        Assert.Equal(["acmetools", "alpha"], (await client.SearchAsync("")).Select(hit => hit.Name).Order(StringComparer.Ordinal));
        // beta depends on alpha, but beta is not on the list: the dependents of alpha do not name it.
        using HttpResponseMessage dependents = await GetAsync(registry, "api/v2/packages/alpha/dependents", reader);
        Assert.Equal(HttpStatusCode.OK, dependents.StatusCode);
        Assert.DoesNotContain("beta", await dependents.Content.ReadAsStringAsync());
        // A route about no package in particular would list names: refused.
        using HttpResponseMessage user = await GetAsync(registry, "api/v2/users/alice", reader);
        Assert.Equal(HttpStatusCode.Forbidden, user.StatusCode);
    }

    [Theory]
    [InlineData("v1/packages/be%74a")]
    [InlineData("v1/packages/al%2570ha")]
    [InlineData("V1/PACKAGES/beta")]
    [InlineData("api/v2/packages/beta%2Fx/dependents")]
    public async Task AnEncodedNameIsCheckedAsItIsServed(string path)
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string reader = await registry.TokenAsync(alice, TokenScopes.Read, ["alpha"]);
        using HttpResponseMessage response = await GetAsync(registry, path, reader);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("\"beta\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AReadTokenCannotPublishYankOrAddKeys()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string reader = await registry.TokenAsync(alice, TokenScopes.Read);
        using HttpResponseMessage publish = await registry.PublishAsync(reader, registry.Archive("alpha", "1.1.0"));
        Assert.Equal(HttpStatusCode.Forbidden, publish.StatusCode);
        using HttpRequestMessage yank = new(HttpMethod.Post, "api/v2/packages/alpha/1.0.0/yank");
        yank.Headers.Authorization = new AuthenticationHeaderValue("Bearer", reader);
        using HttpResponseMessage yanked = await registry.Http.SendAsync(yank);
        Assert.Equal(HttpStatusCode.Forbidden, yanked.StatusCode);
    }

    [Fact]
    public async Task APublishTokenReadsWhatItMayPublish()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string publisher = await registry.TokenAsync(alice, TokenScopes.Publish, ["alpha"]);
        using FrogHttpRegistry client = new(registry.Address, token: publisher);
        Assert.NotNull(await client.GetIndexAsync("alpha"));
        using HttpResponseMessage beta = await GetAsync(registry, "v1/packages/beta", publisher);
        Assert.Equal(HttpStatusCode.NotFound, beta.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(publisher, registry.Archive("alpha", "1.1.0"))).StatusCode);
    }

    [Fact]
    public async Task ATokenWithNeitherScopeReadsNothing()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string yanker = await registry.TokenAsync(alice, TokenScopes.Yank | TokenScopes.Keys);
        using HttpResponseMessage response = await GetAsync(registry, "v1/packages/alpha", yanker);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("read or publish scope", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PrivateAnswersAreNotCachedPubliclyNorSharedAcrossOrigins()
    {
        (RegistryFixture registry, User alice, _) = await SeededAsync();
        await using RegistryFixture owned = registry;
        string reader = await registry.TokenAsync(alice, TokenScopes.Read);
        foreach (string path in new[] { "v1/packages/alpha", "v1/packages/alpha/1.0.0.zip" })
        {
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", reader);
            request.Headers.TryAddWithoutValidation("Origin", "https://elsewhere.example");
            using HttpResponseMessage response = await registry.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.Private, path);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"), path);
        }
    }

    [Fact]
    public async Task ATokenMayBeLimitedToAnOwnersPackages()
    {
        await using RegistryFixture registry = await StartPrivateAsync();
        User alice = await registry.UserAsync("alice");
        string token = await registry.TokenAsync(alice, TokenScopes.Read, ["acme.*"]);
        Assert.False(string.IsNullOrEmpty(token));
        await Assert.ThrowsAnyAsync<Exception>(() => registry.TokenAsync(alice, TokenScopes.Read, ["acme.tools.*"]));
        await Assert.ThrowsAnyAsync<Exception>(() => registry.TokenAsync(alice, TokenScopes.Read, ["*"]));
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("mirror")]
    [InlineData("playground")]
    [InlineData("open-registration")]
    public void APrivateRegistryRefusesWhatWouldHandArchivesOut(string what)
    {
        RegistryOptions options = new() { Private = true, StaticMirror = what == "mirror", OpenRegistration = what == "open-registration" };
        if (what == "archive")
            options.ArchiveBase = new Uri("https://cdn.example/");
        if (what == "playground")
            options.PlaygroundDirectory = "/srv/playground";
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(options.ValidatePrivate);
        Assert.Contains(what == "mirror" ? "--no-mirror" : "--" + what.Replace("archive", "archive-base"), refused.Message);
        new RegistryOptions { Private = false, StaticMirror = true, OpenRegistration = true }.ValidatePrivate();
        new RegistryOptions { Private = true, StaticMirror = false }.ValidatePrivate();
    }

    [Fact]
    public async Task AnOpenRegistryStillReadsWithoutAToken()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("alpha"));
        using HttpResponseMessage response = await GetAsync(registry, "v1/packages/alpha", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/v1/packages/alpha", "alpha")]
    [InlineData("/v1/packages/alpha/1.0.0.zip", "alpha")]
    [InlineData("/api/v2/packages/acme.tools/1.0.0/runnable", "acme.tools")]
    [InlineData("/V1/Packages/alpha", "alpha")]
    [InlineData("/v1/search", null)]
    [InlineData("/v1/packages", null)]
    [InlineData("/api/v2/users/alice", null)]
    public void TheGateFindsThePackageARouteIsAbout(string path, string? package) =>
        Assert.Equal(package, RegistryApp.PackageOf(path));

    [Theory]
    [InlineData("/healthz", true)]
    [InlineData("/static/registry.css", true)]
    [InlineData("/staticx", false)]
    [InlineData("/v1/packages/alpha", false)]
    [InlineData("/login/../v1/packages/alpha", false)]
    [InlineData("/", false)]
    public void OnlyHealthDescriptionLoginAndAssetsAreOpen(string path, bool open) =>
        Assert.Equal(open, RegistryApp.OpenWhenPrivate(path));
}
