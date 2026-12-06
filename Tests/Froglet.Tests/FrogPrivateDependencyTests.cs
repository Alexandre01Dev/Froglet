using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Private libraries (Docs/PACKAGES.md "Private libraries"): tokens to read a registry, bound to addresses the user
/// chose and never to one a project chose; several registries, each package from its own only (no dependency
/// confusion); folders read in place; Git over ssh. Every registry here is a folder or a loopback listener, every
/// HTTP exchange past loopback a recorded fake: nothing reaches the network.
/// </summary>
public sealed class FrogPrivateDependencyTests : IDisposable
{
    private const string Work = "https://work.example";
    private const string Token = "frog_secret_token_0123456789";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-private-" + Guid.NewGuid().ToString("N"));

    public FrogPrivateDependencyTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── addresses ─────────────────────────────

    [Theory]
    [InlineData("https://Work.Example/", "https://work.example")]
    [InlineData("https://work.example:443/frog/", "https://work.example/frog")]
    [InlineData("http://192.168.0.78:8080", "http://192.168.0.78:8080")]
    [InlineData("HTTPS://work.example/a/b", "https://work.example/a/b")]
    // IDN: the Unicode spelling, in any case, and the punycode one are one host.
    [InlineData("https://BÜCHER.example/", "https://xn--bcher-kva.example")]
    [InlineData("https://bücher.example", "https://xn--bcher-kva.example")]
    [InlineData("https://XN--BCHER-KVA.example", "https://xn--bcher-kva.example")]
    // IPv6: brackets kept, zeros compressed, lowercase, default port dropped.
    [InlineData("http://[0:0:0:0:0:0:0:1]:8790/", "http://[::1]:8790")]
    [InlineData("https://[FD00::AB]:443/frog", "https://[fd00::ab]/frog")]
    // A path keeps its case: /Team and /team are two registries on many servers.
    [InlineData("https://work.example/Team/", "https://work.example/Team")]
    // A trailing dot is another spelling to DNS, but kept apart here: a token stored for one is not sent to the
    // other (the safe side; frog login again if you use both).
    [InlineData("https://work.example./", "https://work.example.")]
    public void AnAddressHasOneNormalForm(string text, string normal) =>
        Assert.Equal(normal, FrogRegistryAddress.Normalize(text, out _));

    [Theory]
    [InlineData("https://work.example/Team", "https://work.example/team")]
    [InlineData("https://work.example.", "https://work.example")]
    [InlineData("https://work.example:8443", "https://work.example")]
    [InlineData("http://[fd00::1]", "http://[fd00::2]")]
    public void TwoSpellingsThatMayBeTwoRegistriesShareNoToken(string stored, string asked)
    {
        string path = Path.Combine(_root, "spellings-" + Guid.NewGuid().ToString("N"), FrogCredentials.FileName);
        FrogCredentials.Load(path).Set(stored, Token);
        Assert.Null(FrogCredentials.Load(path).TokenFor(asked));
    }

    [Theory]
    [InlineData("frog_" + "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789")]
    [InlineData("ghp_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789")]
    [InlineData("not-an-address")]
    public void LoginNeverEchoesAnArgumentThatMayBeAToken(string argument)
    {
        FrogPackageException error = Assert.Throws<FrogPackageException>(() => FrogCredentials.LoginAddress(argument));
        Assert.DoesNotContain(argument, error.Message);
        Assert.DoesNotContain(argument, error.Hint ?? "");
        if (FrogCredentials.LooksLikeToken(argument))
            Assert.Contains("looks like a token", error.Message);
    }

    [Theory]
    [InlineData("frog_secretsecret://x")]
    [InlineData("frog_secretsecretsecret")]
    [InlineData("https://")]
    public void AnInvalidAddressNeverEchoesWhatMayBeAToken(string text)
    {
        Assert.Null(FrogRegistryAddress.Normalize(text, out string? error));
        Assert.DoesNotContain("secret", error);
        FrogPackageException thrown = Assert.Throws<FrogPackageException>(() => FrogRegistryAddress.NormalizeOrThrow(text));
        Assert.DoesNotContain("secret", thrown.Message);
    }

    [Fact]
    public void LoginStillNamesAFolderRegistry()
    {
        string folder = Path.Combine(_root, "a-folder-registry");
        Directory.CreateDirectory(folder);
        FrogPackageException error = Assert.Throws<FrogPackageException>(() => FrogCredentials.LoginAddress(folder));
        Assert.Contains("folder registry", error.Message);
        Assert.Equal("https://work.example/team", FrogCredentials.LoginAddress("https://WORK.example/team/"));
    }

    [Fact]
    public void ASecretFileIsPrivateFromItsCreation()
    {
        string folder = Path.Combine(_root, "fresh-home-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, FrogCredentials.FileName);
        FrogPrivateFile.WriteAtomically(path, "first"u8.ToArray());
        FrogPrivateFile.WriteAtomically(path, "second"u8.ToArray());
        Assert.Equal("second", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(folder));
        if (OperatingSystem.IsWindows())
        {
            System.Security.AccessControl.FileSecurity security = new FileInfo(path).GetAccessControl();
            Assert.True(security.AreAccessRulesProtected);
            System.Security.Principal.SecurityIdentifier user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            Assert.All(security.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
                    .Cast<System.Security.AccessControl.FileSystemAccessRule>(),
                rule => Assert.Equal(user, rule.IdentityReference));
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
    }

    [Theory]
    [InlineData("https://user:secret@work.example")]
    [InlineData("https://work.example@evil.example")]
    [InlineData("https://work.example/?token=x")]
    [InlineData("https://work.example/#x")]
    [InlineData("ftp://work.example")]
    [InlineData("https://work example")]
    [InlineData("")]
    public void AnAddressThatCouldCarryOrMisdirectATokenIsRefused(string text) =>
        Assert.Null(FrogRegistryAddress.Normalize(text, out _));

    // ───────────────────────────── credentials.json ─────────────────────────────

    [Fact]
    public void CredentialsAreStoredByNormalisedAddressAndOwnerOnly()
    {
        string path = Path.Combine(_root, "home", FrogCredentials.FileName);
        FrogCredentials.Load(path).Set("https://WORK.example/", Token);
        FrogCredentials read = FrogCredentials.Load(path);
        Assert.Equal(Token, read.TokenFor(Work));
        Assert.Equal(Token, read.TokenFor("https://work.example/"));
        Assert.Null(read.TokenFor("https://work.example/other"));
        Assert.Null(read.TokenFor("https://work.example.evil.example"));
        Assert.Null(read.TokenFor("http://work.example"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.True(read.Remove(Work));
        Assert.Null(FrogCredentials.Load(path).TokenFor(Work));
    }

    [Fact]
    public void CredentialsOthersMayReadAreNotUsed()
    {
        if (OperatingSystem.IsWindows())
            return;
        string path = Path.Combine(_root, FrogCredentials.FileName);
        FrogCredentials.Load(path).Set(Work, Token);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        FrogPackageException error = Assert.Throws<FrogPackageException>(() => FrogCredentials.Load(path));
        Assert.Contains("other users", error.Message);
        Assert.DoesNotContain(Token, error.Message);
    }

    [Theory]
    [InlineData("""{"registries": {"https://Work.example": {"token": "abc"}}}""")]
    [InlineData("""{"registries": {"https://work.example": {"token": "a b"}}}""")]
    [InlineData("""{"registries": {"https://work.example": {"token": ""}}}""")]
    [InlineData("""{"registries": {"https://work.example": "abc"}}""")]
    [InlineData("""{"registries": {"https://user:pw@work.example": {"token": "abc"}}}""")]
    [InlineData("""{"registries": []}""")]
    [InlineData("""[]""")]
    [InlineData("""{"registries": {"https://work.example": {"token": "frog_secret_token_0123456789"}""")]
    public void AMalformedCredentialsFileIsAnErrorThatQuotesNoToken(string json)
    {
        FrogPackageException error = Assert.Throws<FrogPackageException>(() => FrogCredentials.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.DoesNotContain(Token, error.Message);
        Assert.DoesNotContain("abc", error.Message);
    }

    // ───────────────────────────── which token goes where ─────────────────────────────

    private FrogCredentials Stored(params (string Address, string Token)[] entries)
    {
        string path = Path.Combine(_root, "credentials-" + Guid.NewGuid().ToString("N") + ".json");
        FrogCredentials credentials = FrogCredentials.Load(path);
        foreach ((string address, string token) in entries)
            credentials.Set(address, token);
        return FrogCredentials.Load(path);
    }

    [Fact]
    public void FrogTokenGoesOnlyToTheRegistryTheUserNamed()
    {
        // FROG_REGISTRY=https://work.example FROG_TOKEN=…: a project that names another address gets nothing.
        FrogTokenSource tokens = new(Work, null, Token, () => Stored());
        Assert.Equal(Token, tokens.TokenFor(Work));
        Assert.Equal(Token, tokens.TokenFor("https://WORK.example/"));
        Assert.Null(tokens.TokenFor("https://attacker.example"));
        Assert.Null(tokens.TokenFor("https://work.example.attacker.example"));
        Assert.Null(tokens.TokenFor("https://work.example/elsewhere"));
        Assert.Null(tokens.TokenFor("http://work.example"));
    }

    [Fact]
    public void FrogTokenGoesNowhereWhenTheUserNamedNoRegistry()
    {
        // FROG_TOKEN alone: the registries come from project.pad, which a cloned project chooses.
        FrogTokenSource tokens = new(null, null, Token, () => Stored());
        Assert.Null(tokens.TokenFor(Work));
        Assert.Null(tokens.TokenFor("https://attacker.example"));
    }

    [Fact]
    public void ARegistryNameIsNotTheUserNamingAnAddress()
    {
        // frog publish --registry work --token T, where project.pad says work = "https://attacker.example": the name
        // came from the project, so T goes nowhere, and the command refuses before sending anything.
        FrogTokenSource tokens = new("work", Token, null, () => Stored());
        Assert.Null(tokens.TokenFor("https://attacker.example"));
        FrogPackageException error = Assert.Throws<FrogPackageException>(() => tokens.CheckExplicitTarget("https://attacker.example"));
        Assert.Contains("--token goes only to a registry you name", error.Message);
    }

    [Fact]
    public void AnExplicitTokenToAnotherAddressThanTheNamedOneIsRefused()
    {
        FrogTokenSource tokens = new(Work, Token, null, () => Stored());
        tokens.CheckExplicitTarget(Work);
        tokens.CheckExplicitTarget("https://work.example/");
        Assert.Throws<FrogPackageException>(() => tokens.CheckExplicitTarget("https://attacker.example"));
        // A folder registry is sent nothing at all.
        tokens.CheckExplicitTarget(Path.Combine(_root, "folder-registry"));
    }

    [Fact]
    public void ARegistryTheProjectNamesGetsOnlyTheTokenStoredForItsExactAddress()
    {
        FrogTokenSource tokens = new(null, null, null, () => Stored((Work, Token), ("https://other.example", "other_token")));
        Assert.Equal(Token, tokens.TokenFor(Work));
        Assert.Equal("other_token", tokens.TokenFor("https://other.example"));
        Assert.Null(tokens.TokenFor("https://attacker.example"));
        Assert.Null(tokens.TokenFor("https://work.example:8443"));
    }

    [Fact]
    public void AManifestRegistryOpenedForAnInstallPresentsNoEnvironmentToken()
    {
        // The whole path an install takes: FrogRegistries.Open with the CLI's token source, for a manifest's address.
        using CapturingServer server = new();
        FrogTokenSource tokens = new(null, null, Token, () => Stored());
        IFrogRegistry registry = FrogRegistries.Open(server.Address, _root, tokens);
        _ = registry.GetIndexAsync("json").GetAwaiter().GetResult();
        Assert.Equal([null], server.Authorizations);

        FrogTokenSource named = new(server.Address, null, Token, () => Stored());
        IFrogRegistry chosen = FrogRegistries.Open(server.Address, _root, named);
        _ = chosen.GetIndexAsync("json").GetAwaiter().GetResult();
        Assert.Equal([null, "Bearer " + Token], server.Authorizations);
    }

    // ───────────────────────────── transport and redirects ─────────────────────────────

    private static HttpResponseMessage Index(string name) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(FrogJson.Serialize(new FrogPackageIndex(name,
            [new FrogPublishedVersion("1.0.0", "sha256:" + new string('a', 64), new Dictionary<string, string>())])))
    };

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };

    [Fact]
    public async Task ATokenIsNeverForwardedAcrossARedirectToAnotherOrigin()
    {
        RecordingHandler handler = new(request => request.RequestUri!.Host == "work.example"
            ? Redirect("https://cdn.example/v1/packages/json")
            : Index("json"));
        using FrogHttpRegistry registry = new(new Uri(Work), handler, Token);
        Assert.NotNull(await registry.GetIndexAsync("json"));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("Bearer " + Token, handler.Requests[0].Authorization);
        Assert.Null(handler.Requests[1].Authorization);
    }

    [Fact]
    public async Task ARedirectOnTheSameOriginKeepsTheToken()
    {
        RecordingHandler handler = new(request => request.RequestUri!.AbsolutePath.StartsWith("/v1/", StringComparison.Ordinal)
            ? Redirect("https://WORK.example:443/mirror/json")
            : Index("json"));
        using FrogHttpRegistry registry = new(new Uri(Work), handler, Token);
        Assert.NotNull(await registry.GetIndexAsync("json"));
        Assert.All(handler.Requests, request => Assert.Equal("Bearer " + Token, request.Authorization));
    }

    [Fact]
    public async Task ARedirectFromHttpsToHttpIsNotFollowed()
    {
        RecordingHandler handler = new(_ => Redirect("http://work.example/v1/packages/json"));
        using FrogHttpRegistry registry = new(new Uri(Work), handler, Token);
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains("plain HTTP", error.Message);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(Work, "ftp://work.example/json")]
    [InlineData(Work, "file:///etc/passwd")]
    // From plain http, the https-to-http guard does not apply: the scheme check alone must stop these.
    [InlineData("http://127.0.0.1:8790", "ftp://127.0.0.1/json")]
    [InlineData("http://127.0.0.1:8790", "file:///etc/passwd")]
    public async Task ARedirectToAnotherSchemeIsNotFollowed(string address, string location)
    {
        RecordingHandler handler = new(_ => Redirect(location));
        using FrogHttpRegistry registry = new(new Uri(address), handler, Token);
        await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task RedirectsEndAfterFive()
    {
        int count = 0;
        // Past 20 hops the handler gives up itself, so that a client that never stops fails instead of hanging.
        RecordingHandler handler = new(_ => ++count > 20 ? throw new InvalidOperationException("followed without end")
            : Redirect($"https://work.example/hop/{count}"));
        using FrogHttpRegistry registry = new(new Uri(Work), handler, Token);
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains("redirects without end", error.Message);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public async Task APublishFollowsNoRedirect()
    {
        RecordingHandler handler = new(_ => Redirect("https://cdn.example/v1/packages"));
        using FrogHttpRegistry registry = new(new Uri(Work), handler, Token);
        await Assert.ThrowsAnyAsync<Exception>(() => registry.PublishAsync([1, 2, 3], Token));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ATokenIsNotSentOverPlainHttpToTheInternet()
    {
        RecordingHandler handler = new(_ => Index("json"));
        using FrogHttpRegistry registry = new(new Uri("http://registry.example"), handler, Token);
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains("plain HTTP", error.Message);
        Assert.Empty(handler.Requests);

        // Without a token there is nothing to protect: the read goes through.
        using FrogHttpRegistry anonymous = new(new Uri("http://registry.example"), handler);
        Assert.NotNull(await anonymous.GetIndexAsync("json"));
    }

    [Fact]
    public async Task ATokenOverPlainHttpOnALocalNetworkWarnsOnce()
    {
        // A host of its own, so that no other test has warned about it already (the warning is once per run).
        string address = $"http://192.168.{Random.Shared.Next(1, 250)}.{Random.Shared.Next(1, 250)}:{Random.Shared.Next(1025, 65000)}";
        List<string> warnings = [];
        RecordingHandler handler = new(_ => Index("json"));
        using FrogHttpRegistry registry = new(new Uri(address), handler, Token, warnings.Add);
        await registry.GetIndexAsync("json");
        await registry.GetIndexAsync("json");
        Assert.Single(warnings);
        Assert.Contains("plain HTTP", warnings[0]);
        Assert.DoesNotContain(Token, warnings[0]);
        Assert.All(handler.Requests, request => Assert.Equal("Bearer " + Token, request.Authorization));
    }

    [Fact]
    public async Task ATokenOverLoopbackIsSilent()
    {
        List<string> warnings = [];
        RecordingHandler handler = new(_ => Index("json"));
        using FrogHttpRegistry registry = new(new Uri("http://127.0.0.1:8790"), handler, Token, warnings.Add);
        await registry.GetIndexAsync("json");
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("https://work.example/teamA", "https://work.example/teamB/v1/packages/json", false)]
    [InlineData("https://work.example/teamA", "https://work.example/teamAB/v1/packages/json", false)]
    [InlineData("https://work.example/teamA", "https://work.example/teamA/../teamB/v1/packages/json", false)]
    [InlineData("https://work.example/teamA", "https://work.example/TEAMA/v1/packages/json", false)]
    [InlineData("https://work.example/teamA", "https://work.example/teamA/mirror/json", true)]
    public async Task ARedirectKeepsTheTokenOnlyUnderTheRegistrysOwnPath(string address, string location, bool kept)
    {
        RecordingHandler handler = new(request => request.RequestUri!.AbsolutePath.StartsWith("/teamA/v1/", StringComparison.Ordinal)
            ? Redirect(location)
            : Index("json"));
        using FrogHttpRegistry registry = new(new Uri(address), handler, Token);
        Assert.NotNull(await registry.GetIndexAsync("json"));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("Bearer " + Token, handler.Requests[0].Authorization);
        Assert.Equal(kept ? "Bearer " + Token : null, handler.Requests[1].Authorization);
    }

    private static Func<string, IPAddress[]> Resolving(string addresses) => host =>
        addresses.Length == 0
            ? throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)
            : [.. addresses.Split(',').Select(IPAddress.Parse)];

    [Theory]
    [InlineData("http://registry.lan", "203.0.113.5", FrogTokenTransport.Refused)]
    [InlineData("http://registry.lan", "192.168.1.5", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://registry", "8.8.8.8", FrogTokenTransport.Refused)]
    [InlineData("http://registry.internal", "192.168.1.5,203.0.113.5", FrogTokenTransport.Refused)]
    [InlineData("http://public.example", "10.1.2.3", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://public.example", "172.20.0.4", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://public.example", "172.32.0.4", FrogTokenTransport.Refused)]
    [InlineData("http://vpn", "100.100.1.2", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://vpn", "100.128.1.2", FrogTokenTransport.Refused)]
    [InlineData("http://box.local", "169.254.3.4", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://me", "127.0.0.1,::1", FrogTokenTransport.Loopback)]
    [InlineData("http://me", "127.0.0.1,192.168.1.5", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://v6.lan", "fd00::1", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://v6.lan", "fe80::1", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://v6.lan", "2001:db8::1", FrogTokenTransport.Refused)]
    [InlineData("http://v6.lan", "::ffff:192.168.1.5", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://nothing.lan", "", FrogTokenTransport.Refused)]
    [InlineData("http://203.0.113.5", "", FrogTokenTransport.Refused)]
    [InlineData("http://192.168.1.5", "", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://[fd00::1]:8790", "", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://127.0.0.1:8790", "", FrogTokenTransport.Loopback)]
    [InlineData("https://registry.lan", "203.0.113.5", FrogTokenTransport.Secure)]
    public void PlainHttpIsJudgedOnTheAddressesTheHostResolvesTo(string address, string resolved, FrogTokenTransport expected) =>
        Assert.Equal(expected, FrogRegistryAddress.TransportFor(new Uri(address), Resolving(resolved), allowed: ""));

    [Theory]
    [InlineData("http://registry.example.com", "http://registry.example.com/team", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://REGISTRY.example.com/team/", "http://registry.example.com/team", FrogTokenTransport.LocalNetwork)]
    [InlineData("http://registry.example.com/teamX", "http://registry.example.com/team", FrogTokenTransport.Refused)]
    [InlineData("http://registry.example.com/te", "http://registry.example.com/team", FrogTokenTransport.Refused)]
    [InlineData("http://other.example, http://registry.example.com:8080", "http://registry.example.com/team", FrogTokenTransport.Refused)]
    [InlineData("frog_not-an-address", "http://registry.example.com/team", FrogTokenTransport.Refused)]
    public void APublicPlainHttpRegistryGetsATokenOnlyWhenTheUserListsIt(string allowed, string address, FrogTokenTransport expected) =>
        Assert.Equal(expected, FrogRegistryAddress.TransportFor(new Uri(address), Resolving("203.0.113.5"), allowed));

    [Fact]
    public async Task ALanNameResolvingToAPublicAddressGetsNoToken()
    {
        RecordingHandler handler = new(_ => Index("json"));
        using FrogHttpRegistry registry = new(new Uri("http://registry.lan"), handler, Token, resolve: Resolving("203.0.113.5"));
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains("plain HTTP", error.Message);
        Assert.Contains(FrogRegistryAddress.AllowHttpTokenVariable, error.Hint);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TheDefaultHandlerFollowsNoRedirectByItself()
    {
        // The real handler, not a test one: had it followed redirects itself, the server would see dozens of requests
        // and frog's own checks (origin, path, scheme, count) would never run.
        int hops = 0;
        using CapturingServer server = new(context =>
        {
            context.Response.StatusCode = 302;
            context.Response.RedirectLocation = $"/hop/{Interlocked.Increment(ref hops)}";
        });
        using FrogHttpRegistry registry = new(new Uri(server.Address), token: Token);
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains("redirects without end", error.Message);
        lock (server.Authorizations)
            Assert.Equal(6, server.Authorizations.Count);
    }

    [Fact]
    public async Task TheDefaultHandlerDropsTheTokenAtAnotherOrigin()
    {
        using CapturingServer elsewhere = new();
        using CapturingServer bound = new(context =>
        {
            context.Response.StatusCode = 302;
            context.Response.RedirectLocation = elsewhere.Address + "/v1/packages/json";
        });
        using FrogHttpRegistry registry = new(new Uri(bound.Address), token: Token);
        Assert.Null(await registry.GetIndexAsync("json"));
        lock (bound.Authorizations)
            Assert.Equal(new string?[] { "Bearer " + Token }, bound.Authorizations);
        lock (elsewhere.Authorizations)
            Assert.Equal(new string?[] { null }, elsewhere.Authorizations);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, false, "needs a token to read")]
    [InlineData(HttpStatusCode.Unauthorized, true, "refused the token")]
    [InlineData(HttpStatusCode.Forbidden, true, "may not read")]
    public async Task AReadRefusalSaysWhatToDo(HttpStatusCode status, bool withToken, string expected)
    {
        RecordingHandler handler = new(_ => new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(FrogJson.Serialize(new FrogRegistryError("no")))
        });
        using FrogHttpRegistry registry = new(new Uri(Work), handler, withToken ? Token : null);
        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() => registry.GetIndexAsync("json"));
        Assert.Contains(expected, error.Message + " " + error.Hint);
        Assert.DoesNotContain(Token, error.Message + " " + error.Hint);
    }

    // ───────────────────────────── frog registry serve: reading with a token ─────────────────────────────

    private (FrogFolderRegistry Storage, FrogRegistryTokens Tokens) PrivateStorage()
    {
        FrogFolderRegistry storage = new(Path.Combine(_root, "served"));
        Publish(storage, Library("alpha", "1.0.0"));
        Publish(storage, Library("beta", "1.0.0"));
        return (storage, FrogRegistryTokens.Load(storage.Root));
    }

    [Fact]
    public async Task APrivateServerAnswersReadsOnlyWithAToken()
    {
        (FrogFolderRegistry storage, FrogRegistryTokens tokens) = PrivateStorage();
        string reader = tokens.Add("reader", FrogTokenScopes.Read);
        await using FrogRegistryServer server = new(storage, options: new FrogRegistryServerOptions { Private = true });
        server.Start("127.0.0.1");

        using FrogHttpRegistry anonymous = new(server.Address!);
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() => anonymous.GetIndexAsync("alpha"));
        Assert.Contains("needs a token to read", refused.Message + " " + refused.Hint);
        await Assert.ThrowsAsync<FrogPackageException>(() => anonymous.SearchAsync("a"));
        await Assert.ThrowsAsync<FrogPackageException>(() => anonymous.DownloadAsync("alpha", "1.0.0"));

        using FrogHttpRegistry wrong = new(server.Address!, token: "not_a_token_of_this_registry");
        await Assert.ThrowsAsync<FrogPackageException>(() => wrong.GetIndexAsync("alpha"));

        using FrogHttpRegistry granted = new(server.Address!, token: reader);
        Assert.NotNull(await granted.GetIndexAsync("alpha"));
        Assert.NotEmpty(await granted.DownloadAsync("alpha", "1.0.0"));
        Assert.Equal(["alpha", "beta"], (await granted.SearchAsync("")).Select(hit => hit.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AReadTokenWithAPackageListSeesNothingElse()
    {
        (FrogFolderRegistry storage, FrogRegistryTokens tokens) = PrivateStorage();
        string reader = tokens.Add("reader", FrogTokenScopes.Read, ["alpha"]);
        await using FrogRegistryServer server = new(storage, options: new FrogRegistryServerOptions { Private = true });
        server.Start("127.0.0.1");

        using FrogHttpRegistry client = new(server.Address!, token: reader);
        Assert.NotNull(await client.GetIndexAsync("alpha"));
        // Outside the list: as if the package did not exist, so the token does not even confirm the name.
        Assert.Null(await client.GetIndexAsync("beta"));
        await Assert.ThrowsAsync<FrogPackageException>(() => client.DownloadAsync("beta", "1.0.0"));
        Assert.Equal(["alpha"], (await client.SearchAsync("")).Select(hit => hit.Name));
    }

    [Fact]
    public async Task AReadTokenCannotPublishAndAPublishTokenReadsWhatItCovers()
    {
        (FrogFolderRegistry storage, FrogRegistryTokens tokens) = PrivateStorage();
        string reader = tokens.Add("reader", FrogTokenScopes.Read);
        string publisher = tokens.Add("publisher", FrogTokenScopes.Publish, ["gamma"]);
        await using FrogRegistryServer server = new(storage, options: new FrogRegistryServerOptions { Private = true });
        server.Start("127.0.0.1");

        using FrogHttpRegistry readOnly = new(server.Address!, token: reader);
        FrogPackageException refused = await Assert.ThrowsAnyAsync<FrogPackageException>(() =>
            readOnly.PublishAsync(Pack(Library("gamma", "1.0.0")), reader));
        Assert.Null(await readOnly.GetIndexAsync("gamma"));

        using FrogHttpRegistry writer = new(server.Address!, token: publisher);
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => writer.PublishAsync(Pack(Library("delta", "1.0.0")), publisher));
        await writer.PublishAsync(Pack(Library("gamma", "1.0.0")), publisher);
        Assert.NotNull(await writer.GetIndexAsync("gamma"));
        Assert.Null(await writer.GetIndexAsync("alpha"));
        _ = refused;
    }

    [Fact]
    public async Task ASharedReadTokenMakesReadsPrivate()
    {
        (FrogFolderRegistry storage, _) = PrivateStorage();
        await using FrogRegistryServer server = new(storage, readToken: "shared_read_token");
        server.Start("127.0.0.1");
        Assert.True(server.ReadsArePrivate);
        using FrogHttpRegistry anonymous = new(server.Address!);
        await Assert.ThrowsAsync<FrogPackageException>(() => anonymous.GetIndexAsync("alpha"));
        using FrogHttpRegistry reader = new(server.Address!, token: "shared_read_token");
        Assert.NotNull(await reader.GetIndexAsync("alpha"));
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => reader.PublishAsync(Pack(Library("gamma", "1.0.0")), "shared_read_token"));
    }

    [Theory]
    [InlineData("""[{"owner": "a", "sha256": "00", "scopes": ["write"]}]""")]
    [InlineData("""[{"owner": "a", "sha256": "00", "scopes": []}]""")]
    [InlineData("""[{"owner": "a", "sha256": "00", "packages": []}]""")]
    [InlineData("""[{"owner": "a", "sha256": "00", "packages": ["Bad"]}]""")]
    [InlineData("""[{"owner": "a", "sha256": "00", "packages": ["a", "a"]}]""")]
    [InlineData("""[{"owner": "a", "sha256": "00", "packages": ["a.b.*"]}]""")]
    public void AMalformedTokenEntryIsRefused(string json) =>
        Assert.ThrowsAny<Exception>(() => FrogRegistryTokens.Parse(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("acme.*", "acme.tools", true)]
    [InlineData("acme.*", "acme", false)]
    [InlineData("acme.*", "acmex.tools", false)]
    [InlineData("json", "json", true)]
    [InlineData("json", "json2", false)]
    public void APackagePatternCoversItsOwnersPackagesOnly(string pattern, string package, bool covered) =>
        Assert.Equal(covered, FrogRegistryTokens.Covers([pattern], package));

    // ───────────────────────────── project.pad ─────────────────────────────

    [Fact]
    public void RegistriesAndDependencyBlocksAreRead()
    {
        FletProjectManifest manifest = Parse("""
            project app {
                registries { work = "https://work.example", local = "../local-registry" }
                dependencies {
                    secret { version = "^1.0", registry = work }
                    mylib { path = "../mylib" }
                    json = "^1.2"
                }
            }
            """);
        Assert.Equal("https://work.example", manifest.Package.Registries["work"]);
        Assert.Equal("../local-registry", manifest.Package.Registries["local"]);
        FletProjectDependency secret = manifest.Dependencies.Single(dependency => dependency.Name == "secret");
        Assert.Equal("work", secret.Registry);
        Assert.Equal("work:^1.0", secret.Requirement);
        FletProjectDependency mylib = manifest.Dependencies.Single(dependency => dependency.Name == "mylib");
        Assert.Equal("../mylib", mylib.Path);
        Assert.Equal("path:../mylib", mylib.Requirement);
        Assert.Null(manifest.Dependencies.Single(dependency => dependency.Name == "json").Registry);
    }

    [Theory]
    [InlineData("dependencies { secret { version = \"^1.0\", registry = work } }", "FLET1516")]
    [InlineData("dependencies { secret { path = \"../a\", version = \"^1.0\" } }", "FLET1524")]
    [InlineData("dependencies { secret { path = \"../a\", registry = work } }", "FLET1524")]
    [InlineData("dependencies { secret { registry = work } }", "FLET1524")]
    [InlineData("dependencies { secret { version = \"^1.0\", color = \"red\" } }", "FLET1524")]
    [InlineData("dependencies { secret { path = \"git+https://example.org/a@v1\" } }", "FLET1516")]
    [InlineData("registries { Work = \"https://work.example\" }", "FLET1518")]
    [InlineData("registries { path = \"https://work.example\" }", "FLET1518")]
    [InlineData("registries { work = \"https://user:pw@work.example\" }", "FLET1518")]
    [InlineData("registries { work = \"https://work.example/?t=1\" }", "FLET1518")]
    [InlineData("registries { work = \"ftp://work.example\" }", "FLET1518")]
    [InlineData("registries { a = \"https://work.example\", b = \"https://WORK.example/\" }", "FLET1518")]
    public void AMalformedRegistryOrDependencyBlockIsDiagnosed(string body, string code)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse($"project app {{\n    {body}\n}}\n");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void FrogAddWritesTheBlockForms()
    {
        string text = "project app {\n    dependencies { json = \"^1.2\" }\n}\n";
        text = FrogManifestEditor.SetDependency(text, "secret", "^1.0.0", "work", null);
        text = FrogManifestEditor.SetDependency(text, "mylib", null, null, "../mylib");
        Assert.Contains("secret { version = \"^1.0.0\", registry = work }", text);
        Assert.Contains("mylib { path = \"../mylib\" }", text);
        // Replacing a folder dependency by a registry one rewrites the entry.
        text = FrogManifestEditor.SetDependency(text, "mylib", "^2.0.0", null, null);
        Assert.Contains("mylib = \"^2.0.0\"", text);
        Assert.DoesNotContain("../mylib", text);

        string lines = FrogManifestEditor.SetDependency("name app\n", "mylib", null, null, "../mylib");
        Assert.Contains("dependency mylib path ../mylib", lines);
        Assert.Throws<FrogPackageException>(() => FrogManifestEditor.SetDependency("name app\n", "mylib", null, null, "../my lib"));
    }

    [Fact]
    public void FrogMigrateWritesRegistriesAndDependencyBlocksAndProvesThem()
    {
        const string old = "name app\nversion 1.0.0\nregistry https://frogpkg.example.org\nregistry work https://pkg.example.com\n" +
                           "dependency json ^1.2.0\ndependency secret ^1.0.0 registry work\ndependency mylib path ../mylib\n";
        FletManifestMigrationResult result = FletManifestMigration.Migrate(old);
        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("""
            project app {
                version  = "1.0.0"
                registry = "https://frogpkg.example.org"
                registries { work = "https://pkg.example.com" }
                dependencies {
                    json = "^1.2.0"
                    secret { version = "^1.0.0", registry = work }
                    mylib { path = "../mylib" }
                }
            }

            """.ReplaceLineEndings("\n"), result.Text!.ReplaceLineEndings("\n"));
        FletProjectManifest migrated = Parse(result.Text!);
        Assert.Equal("work", migrated.Dependencies.Single(dependency => dependency.Name == "secret").Registry);
        Assert.Equal("../mylib", migrated.Dependencies.Single(dependency => dependency.Name == "mylib").Path);

        // The proof compares what the registries and the dependencies' sources say.
        string Fingerprint(string text) => FletManifestMigration.Fingerprint(Parse(text));
        Assert.NotEqual(Fingerprint("project app {\n    registries { work = \"https://pkg.example.com\" }\n}\n"),
            Fingerprint("project app {\n    registries { work = \"https://other.example.com\" }\n}\n"));
        Assert.NotEqual(Fingerprint("project app {\n    dependencies { mylib { path = \"../a\" } }\n}\n"),
            Fingerprint("project app {\n    dependencies { mylib { path = \"../b\" } }\n}\n"));
    }

    // ───────────────────────────── frog.lock format 2 ─────────────────────────────

    private static FletDependencyLock SourcesLock() => new(
        new Dictionary<string, string> { ["secret"] = "work:^1.0.0", ["mylib"] = "path:../mylib", ["json"] = "^1.2.0" },
        [
            new FletLockedLibrary("secret", "1.0.0", "sha256:" + new string('b', 64), null, new Dictionary<string, string>()) { Registry = "work" },
            new FletLockedLibrary("mylib", "0.1.0", "", null, new Dictionary<string, string> { ["json"] = "1.2.0" }) { Path = "../mylib" },
            new FletLockedLibrary("json", "1.2.0", "sha256:" + new string('c', 64), null, new Dictionary<string, string>())
        ],
        new Dictionary<string, string> { ["work"] = Work });

    [Fact]
    public void ALockWithSourcesIsFormatTwoAndReadsBackToTheSameBytes()
    {
        FletDependencyLock written = SourcesLock();
        byte[] bytes = written.ToBytes();
        string text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"formatVersion\": 2", text);
        Assert.Contains("\"registry\": \"work\"", text);
        Assert.Contains("\"path\": \"../mylib\"", text);
        Assert.DoesNotContain("\"integrity\": \"\"", text);
        FletDependencyLock read = FletDependencyLock.Read(bytes, out string? error) ?? throw new Xunit.Sdk.XunitException(error);
        Assert.Equal(bytes, read.ToBytes());
        Assert.Equal(Work, read.Registries["work"]);
        Assert.Equal("../mylib", read.Find("mylib")!.Path);
    }

    [Fact]
    public void ALockWithoutSourcesKeepsFormatOne()
    {
        FletDependencyLock plain = new(new Dictionary<string, string> { ["json"] = "^1.2.0" },
            [new FletLockedLibrary("json", "1.2.0", "sha256:" + new string('c', 64), null, new Dictionary<string, string>())]);
        string text = Encoding.UTF8.GetString(plain.ToBytes());
        Assert.Contains("\"formatVersion\": 1", text);
        Assert.DoesNotContain("registries", text);
    }

    private static string PlainLockText() => Encoding.UTF8.GetString(new FletDependencyLock(
        new Dictionary<string, string> { ["json"] = "^1.2.0" },
        [new FletLockedLibrary("json", "1.2.0", "sha256:" + new string('c', 64), null, new Dictionary<string, string>())]).ToBytes());

    [Fact]
    public void AFormatTwoLockWithoutAnySourceReadsAndIsWrittenBackInFormatOne()
    {
        // Format 2 is shared with a project's tools and a package's AI skills: a lock may be in format 2 because of
        // fields this frog does not know, or none at all. Without any, it is written back exactly as format 1.
        string plain = PlainLockText();
        string two = plain.Replace("\"formatVersion\": 1", "\"formatVersion\": 2", StringComparison.Ordinal);
        FletDependencyLock read = FletDependencyLock.Read(Encoding.UTF8.GetBytes(two), out string? error)
                                  ?? throw new Xunit.Sdk.XunitException(error);
        Assert.False(FletDependencyLock.WrittenByNewerFrog(Encoding.UTF8.GetBytes(two)));
        Assert.Empty(read.Registries);
        Assert.Equal(FletDependencyLock.FormatVersion, read.Format);
        Assert.Equal(plain, Encoding.UTF8.GetString(read.ToBytes()));
    }

    [Fact]
    public void AFormatTwoLockWithAnotherFeaturesFieldsStillReads()
    {
        string two = PlainLockText()
            .Replace("\"formatVersion\": 1", "\"formatVersion\": 2, \"tools\": { \"fmt\": \"fmt@1.0.0\" }", StringComparison.Ordinal)
            .Replace("\"version\": \"1.2.0\"", "\"version\": \"1.2.0\", \"aiSkills\": { \"review\": \"sha256:" + new string('e', 64) + "\" }",
                StringComparison.Ordinal);
        Assert.NotNull(FletDependencyLock.Read(Encoding.UTF8.GetBytes(two), out string? error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(17)]
    [InlineData(4294967296L)]
    public void ALockFromANewerFrogAsksToUpdateFrog(long format)
    {
        string newer = PlainLockText().Replace("\"formatVersion\": 1", $"\"formatVersion\": {format}", StringComparison.Ordinal);
        byte[] bytes = Encoding.UTF8.GetBytes(newer);
        Assert.Null(FletDependencyLock.Read(bytes, out string? error));
        Assert.Contains("newer frog", error);
        Assert.Contains("update frog", error);
        Assert.True(FletDependencyLock.WrittenByNewerFrog(bytes));

        string app = Path.Combine(_root, "newer-" + format);
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, FletProjectManifest.DefaultFileName), "project app {\n    dependencies { json = \"^1.2.0\" }\n}\n");
        File.WriteAllBytes(Path.Combine(app, FletPackageLayout.LockFileName), bytes);
        FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogProject.Load(app).ReadLock());
        Assert.Equal(FletDependencyLock.UpdateFrogHint, refused.Hint);
        Assert.DoesNotContain("Delete", refused.Hint);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("1.5")]
    [InlineData("\"2\"")]
    public void ALockWithAnImpossibleFormatIsRefusedWithoutBlamingFrog(string format)
    {
        string bad = PlainLockText().Replace("\"formatVersion\": 1", $"\"formatVersion\": {format}", StringComparison.Ordinal);
        byte[] bytes = Encoding.UTF8.GetBytes(bad);
        Assert.Null(FletDependencyLock.Read(bytes, out string? error));
        Assert.NotNull(error);
        Assert.DoesNotContain("newer frog", error);
        Assert.False(FletDependencyLock.WrittenByNewerFrog(bytes));
    }

    [Theory]
    [InlineData("\"formatVersion\": 2", "\"formatVersion\": 1")]
    [InlineData("\"path\": \"../mylib\"", "\"path\": \"../mylib\", \"integrity\": \"sha256:" + "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd\"")]
    [InlineData("\"registry\": \"work\"", "\"registry\": \"elsewhere\"")]
    [InlineData("\"work\": \"https://work.example\"", "\"work\": \"https://WORK.example/\"")]
    [InlineData("\"work\": \"https://work.example\"", "\"work\": \"https://user:pw@work.example\"")]
    [InlineData("\"secret\": \"work:^1.0.0\"", "\"secret\": \"elsewhere:^1.0.0\"")]
    [InlineData("\"path\": \"../mylib\"", "\"path\": \"git+https://example.org/a@v1\"")]
    public void AMalformedSourcesLockIsRefused(string find, string replace)
    {
        string text = Encoding.UTF8.GetString(SourcesLock().ToBytes());
        Assert.Contains(find, text);
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(text.Replace(find, replace, StringComparison.Ordinal)), out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ARegistryMovedInTheManifestOutdatesTheLock()
    {
        FletDependencyLock written = SourcesLock();
        FletPackageMetadata same = Parse("""
            project app {
                registries { work = "https://WORK.example/" }
                dependencies { secret { version = "^1.0.0", registry = work }, mylib { path = "../mylib" }, json = "^1.2.0" }
            }
            """).Package;
        Assert.True(written.MatchesManifest(same));
        FletPackageMetadata moved = Parse("""
            project app {
                registries { work = "https://attacker.example" }
                dependencies { secret { version = "^1.0.0", registry = work }, mylib { path = "../mylib" }, json = "^1.2.0" }
            }
            """).Package;
        Assert.False(written.MatchesManifest(moved));
    }

    // ───────────────────────────── one source per name ─────────────────────────────

    /// <summary>The project's registry, holding the "public" packages (and an attacker's copies of private names).</summary>
    private FrogFolderRegistry PublicRegistry() => new(Path.Combine(_root, "public"));

    /// <summary>The company registry, opened for https://work.example.</summary>
    private FrogFolderRegistry WorkRegistry() => new(Path.Combine(_root, "work"));

    private async Task<FrogResolution> ResolveApp(string manifest, FrogFolderRegistry publicRegistry, FrogFolderRegistry work,
        string? otherAddress = null, FrogFolderRegistry? other = null)
    {
        string app = Path.Combine(_root, "app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, FletProjectManifest.DefaultFileName), manifest);
        FrogProject project = FrogProject.Load(app);
        FrogSourceRouter router = new(publicRegistry, app, project.Package.Registries, address =>
            FrogRegistryAddress.Same(address, Work) ? work
            : otherAddress is not null && FrogRegistryAddress.Same(address, otherAddress) ? other!
            : throw new InvalidOperationException("opened " + address));
        router.PreparePaths(project.Manifest.Dependencies);
        return await FrogResolver.ResolveAsync(project.Manifest.Dependencies, router);
    }

    private const string AppHeader = "name app\nversion 1.0.0\nregistry work https://work.example\n";

    [Fact]
    public async Task ANamedDependencyNeverComesFromTheDefaultRegistry()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(work, Library("secret", "1.0.0"));
        Publish(publicRegistry, Library("secret", "9.9.9")); // the attacker's copy, newer and in range
        FrogResolution resolution = await ResolveApp(AppHeader + "dependency secret >=1.0.0 registry work\n", publicRegistry, work);
        FrogResolvedPackage secret = Assert.Single(resolution.Packages);
        Assert.Equal("1.0.0", secret.Version);
        Assert.Equal(FrogPackageOrigin.Registry("work", Work), secret.Origin);
        FletDependencyLock lockfile = resolution.ToLock();
        Assert.Equal("work", lockfile.Find("secret")!.Registry);
        Assert.Equal(Work, lockfile.Registries["work"]);
    }

    [Fact]
    public async Task ANamedRegistryWithoutThePackageIsNotFoundThereAndNothingElseIsTried()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(publicRegistry, Library("secret", "1.0.0"));
        FrogResolutionException error = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            ResolveApp(AppHeader + "dependency secret >=1.0.0 registry work\n", publicRegistry, work));
        Assert.Equal(FrogConflictKind.NotFound, error.Conflict!.Kind);
        Assert.Contains("the registry 'work'", error.Message);
    }

    [Fact]
    public async Task APackagesDependenciesComeFromItsOwnRegistry()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(work, Library("secret", "1.0.0"));
        Publish(work, Library("tool", "1.0.0", "dependency secret >=1.0.0\n"));
        Publish(publicRegistry, Library("secret", "9.9.9"));
        FrogResolution resolution = await ResolveApp(AppHeader + "dependency tool ^1.0.0 registry work\n", publicRegistry, work);
        FrogResolvedPackage secret = resolution.Packages.Single(package => package.Name == "secret");
        Assert.Equal("1.0.0", secret.Version);
        Assert.Equal(FrogOriginKind.Registry, secret.Origin.Kind);
    }

    [Fact]
    public async Task TwoSourcesForOneNameAreAConflictNotAChoice()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(work, Library("secret", "1.0.0"));
        Publish(publicRegistry, Library("secret", "1.0.0"));
        Publish(publicRegistry, Library("pub", "1.0.0", "dependency secret ^1.0.0\n"));
        FrogResolutionException error = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            ResolveApp(AppHeader + "dependency secret ^1.0.0 registry work\ndependency pub ^1.0.0\n", publicRegistry, work));
        Assert.Equal(FrogConflictKind.SourceConflict, error.Conflict!.Kind);
        Assert.Contains("the registry 'work'", error.Message);
        Assert.Contains("the default registry", error.Message);
    }

    [Fact]
    public async Task ARegistryAPackageNamesIsMappedByAddressToTheProjectsName()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(work, Library("secret", "1.0.0"));
        Publish(publicRegistry, Library("secret", "9.9.9"));
        // pub, in the public registry, says its 'secret' comes from https://work.example (its own name for it: corp).
        Publish(publicRegistry, Library("pub", "1.0.0", "registry corp https://WORK.example/\ndependency secret >=1.0.0 registry corp\n"));
        FrogPackageIndex index = (await publicRegistry.GetIndexAsync("pub"))!;
        Assert.Equal(Work, index.Versions[0].Registries!["secret"]);

        FrogResolution resolution = await ResolveApp(AppHeader + "dependency pub ^1.0.0\n", publicRegistry, work);
        FrogResolvedPackage secret = resolution.Packages.Single(package => package.Name == "secret");
        Assert.Equal("1.0.0", secret.Version);
        Assert.Equal(FrogPackageOrigin.Registry("work", Work), secret.Origin);
    }

    [Fact]
    public async Task ARegistryTheProjectDoesNotNameIsRefusedNotSearched()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry(), work = WorkRegistry();
        Publish(publicRegistry, Library("pub", "1.0.0", "registry evil https://evil.example\ndependency secret >=1.0.0 registry evil\n"));
        FrogPackageException error = await Assert.ThrowsAnyAsync<FrogPackageException>(() =>
            ResolveApp(AppHeader + "dependency pub ^1.0.0\n", publicRegistry, work));
        Assert.Contains("does not name", error.Message);
        Assert.Contains("https://evil.example", error.Message);
    }

    [Fact]
    public async Task AResolutionOverOneRegistryRefusesAnotherOnesDependency()
    {
        FrogFolderRegistry publicRegistry = PublicRegistry();
        Publish(publicRegistry, Library("pub", "1.0.0", "registry corp https://work.example\ndependency secret >=1.0.0 registry corp\n"));
        FletProjectDependency root = new("pub", FletVersionRange.Parse("^1.0.0"), 1);
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => FrogResolver.ResolveAsync([root], publicRegistry));
        FletProjectDependency named = new("secret", FletVersionRange.Parse("^1.0.0"), 1) { Registry = "work" };
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => FrogResolver.ResolveAsync([named], publicRegistry));
    }

    [Theory]
    [InlineData("dependency secret ^1.0.0 registry work\n", "an http(s) registry")]
    [InlineData("dependency mylib path ../mylib\n", "exists only on this machine")]
    public void PublishRefusesWhatOnlyThisMachineCanReach(string dependency, string expected)
    {
        string folder = Library("lib", "1.0.0", "registry work ../local-registry\n" + dependency);
        FrogFolderRegistry registry = PublicRegistry();
        Exception error = Assert.ThrowsAny<Exception>(() => Publish(registry, folder));
        Assert.Contains(expected, error.Message);
    }

    [Theory]
    [InlineData("path:../evil")]
    [InlineData("git+https://example.org/evil@v1")]
    [InlineData("work:^1.0")]
    public void AnIndexWhoseDependencyIsNotARangeIsRefused(string requirement)
    {
        FrogPackageIndex index = new("pub", [new FrogPublishedVersion("1.0.0", "sha256:" + new string('a', 64),
            new Dictionary<string, string> { ["evil"] = requirement })]);
        Assert.Throws<FrogPackageException>(() => FrogJson.ReadIndex(FrogJson.Serialize(index)));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("https://work.example/")]
    [InlineData("https://user:pw@work.example")]
    public void AnIndexNamingAnAbnormalRegistryIsRefused(string address)
    {
        FrogPackageIndex index = new("pub", [new FrogPublishedVersion("1.0.0", "sha256:" + new string('a', 64),
            new Dictionary<string, string> { ["secret"] = "^1.0.0" }, Registries: new Dictionary<string, string> { ["secret"] = address })]);
        Assert.Throws<FrogPackageException>(() => FrogJson.ReadIndex(FrogJson.Serialize(index)));
    }

    // ───────────────────────────── path dependencies ─────────────────────────────

    [Fact]
    public async Task AFolderDependencyIsReadInPlaceAndLockedWithoutAHash()
    {
        Library("mylib", "0.1.0", folderName: "mylib");
        string app = App("dependency mylib path ../mylib\n");
        FrogInstallReport report = await Install(app);
        FletLockedLibrary locked = report.Lock.Find("mylib")!;
        Assert.Equal("../mylib", locked.Path);
        Assert.Equal("", locked.Integrity);
        Assert.Equal(2, report.Lock.Format);
        Assert.False(Directory.Exists(Path.Combine(app, ".frog", "packages", "mylib")));

        DiagnosticBag diagnostics = new();
        FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(FrogProject.Load(app).Manifest, diagnostics);
        Assert.Empty(diagnostics);
        Assert.True(installed!.TryGet("mylib", out FletInstalledPackage? package));
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "mylib")), package!.RootDirectory);
    }

    [Fact]
    public async Task AFolderHoldingAnotherPackageIsRefused()
    {
        Library("other", "0.1.0", folderName: "mylib");
        string app = App("dependency mylib path ../mylib\n");
        FrogPackageException error = await Assert.ThrowsAnyAsync<FrogPackageException>(() => Install(app));
        Assert.Contains("holds the package 'other'", error.Message);
    }

    [Fact]
    public async Task AFolderWithoutAManifestIsRefused()
    {
        Directory.CreateDirectory(Path.Combine(_root, "empty"));
        string app = App("dependency mylib path ../empty\n");
        FrogPackageException error = await Assert.ThrowsAnyAsync<FrogPackageException>(() => Install(app));
        Assert.Contains($"has no {FletProjectManifest.DefaultFileName}", error.Message);
    }

    [Fact]
    public async Task AFolderPackageRenamedAfterTheInstallIsCaughtByTheCompiler()
    {
        string folder = Library("mylib", "0.1.0", folderName: "mylib");
        string app = App("dependency mylib path ../mylib\n");
        await Install(app);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "name intruder\nversion 0.1.0\nlicense MIT\n");
        DiagnosticBag diagnostics = new();
        Assert.Null(FletInstalledPackageSet.Load(FrogProject.Load(app).Manifest, diagnostics));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1733");
    }

    [Fact]
    public async Task AFolderPackagesOwnFolderDependencyIsResolvedFromItsFolder()
    {
        Library("base", "0.2.0", folderName: Path.Combine("libs", "base"));
        Library("mylib", "0.1.0", "dependency base path ../base\n", folderName: Path.Combine("libs", "mylib"));
        string app = App("dependency mylib path ../libs/mylib\n");
        FrogInstallReport report = await Install(app);
        Assert.Equal("../libs/base", report.Lock.Find("base")!.Path);
    }

    [Theory]
    [InlineData("json", "../evil")]       // a registry package switched to a folder holding a package of its name
    [InlineData("mylib", "../evil")]      // a declared folder package moved to another folder
    [InlineData("json", "../mylib")]      // a registry package taken from the folder of another package
    public async Task ALockCannotTakeAPackageFromAFolderTheManifestsDoNotName(string package, string folder)
    {
        Publish(PublicRegistry(), Library("json", "1.0.0"));
        Library("mylib", "0.1.0", "dependency json ^1.0.0\n", folderName: "mylib");
        Library(package, package == "json" ? "1.0.0" : "0.1.0", package == "json" ? "" : "dependency json ^1.0.0\n", folderName: "evil");
        string app = App("dependency mylib path ../mylib\n");
        await Install(app);

        string lockPath = Path.Combine(app, FletPackageLayout.LockFileName);
        System.Text.Json.Nodes.JsonObject edited = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(lockPath))!.AsObject();
        System.Text.Json.Nodes.JsonObject entry = edited["packages"]![package]!.AsObject();
        entry.Remove("integrity");
        entry["path"] = folder;
        File.WriteAllText(lockPath, edited.ToJsonString());
        // The lock alone is well formed: only the manifests can say the folder is not one of theirs.
        Assert.NotNull(FletDependencyLock.Read(File.ReadAllBytes(lockPath), out string? error));
        Assert.Null(error);

        DiagnosticBag diagnostics = new();
        Assert.Null(FletInstalledPackageSet.Load(FrogProject.Load(app).Manifest, diagnostics));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1732" && diagnostic.Message.Contains(folder));

        // --frozen trusts the lock as it stands: here it is out of date with the manifests, so it is refused.
        FrogPackageException frozen = await Assert.ThrowsAsync<FrogPackageException>(() => FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(app),
            Registry = PublicRegistry(),
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            Frozen = true
        }));
        Assert.Contains("--frozen", frozen.Message);

        FrogInstallReport repaired = await Install(app);
        Assert.Null(repaired.Lock.Find("json")!.Path);
        Assert.Equal("../mylib", repaired.Lock.Find("mylib")!.Path);
        DiagnosticBag after = new();
        Assert.NotNull(FletInstalledPackageSet.Load(FrogProject.Load(app).Manifest, after));
        Assert.Empty(after);
    }

    [Fact]
    public async Task AnInstallChecksTheFolderNamesEvenWhenTheLockIsUpToDate()
    {
        string folder = Library("mylib", "0.1.0", folderName: "mylib");
        string app = App("dependency mylib path ../mylib\n");
        await Install(app);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "name intruder\nversion 0.1.0\nlicense MIT\n");
        FrogPackageException error = await Assert.ThrowsAnyAsync<FrogPackageException>(() => Install(app));
        Assert.Contains("holds the package 'intruder'", error.Message);
    }

    // ───────────────────────────── git+ssh ─────────────────────────────

    [Fact]
    public async Task AFetchTakesNoSshCommandFromARepositoryAboveTheCheckout()
    {
        // Before `git init`, the checkout is no repository: a git that looked upward would take a foreign .git's
        // core.sshCommand (a shared /tmp/.git, say) and run it.
        if (OperatingSystem.IsWindows() || FrogNativeTools.ResolveExecutable("git") is not { } git)
            return;
        string outer = Path.Combine(_root, "outer");
        Directory.CreateDirectory(outer);
        string marker = Path.Combine(outer, "ran");
        Assert.Equal(0, (await FrogProcess.RunAsync(git, ["init", "-q", outer], outer, TimeSpan.FromSeconds(30), null, default)).ExitCode);
        Assert.Equal(0, (await FrogProcess.RunAsync(git, ["-C", outer, "config", "core.sshCommand", $"touch '{marker}' #"], outer,
            TimeSpan.FromSeconds(30), null, default)).ExitCode);

        Assert.True(FletGitSource.TryParse("git+ssh://git@127.0.0.1:9/team/lib.git@" + new string('a', 40), out FletGitSource? source, out _));
        using FrogGitFetcher fetcher = new(git, TimeSpan.FromSeconds(30), Path.Combine(outer, "checkouts"));
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => fetcher.CheckoutAsync(source!, null, default));
        Assert.False(File.Exists(marker), "a git run for the fetch took core.sshCommand from a repository above the checkout");
    }

    [Fact]
    public void EveryGitRunStopsLookingForARepositoryAtTheCheckout()
    {
        string checkout = Path.Combine(_root, "frog-git-x", "000");
        Assert.Equal(Path.Combine(_root, "frog-git-x"), FrogGitFetcher.CeilingOf(checkout));
        Assert.Equal(Path.Combine(_root, "frog-git-x"), FrogGitFetcher.CeilingOf(checkout + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("git+ssh://git@forge.example/team/lib.git@v1.2.0", "ssh://git@forge.example/team/lib.git")]
    [InlineData("git+ssh://forge.example:2222/team/lib@v1.2.0", "ssh://forge.example:2222/team/lib")]
    [InlineData("git+ssh://git@192.168.0.78/alexandre/froglet.git@0123456789abcdef0123456789abcdef01234567", "ssh://git@192.168.0.78/alexandre/froglet.git")]
    public void AnSshSourceParses(string text, string url)
    {
        Assert.True(FletGitSource.TryParse(text, out FletGitSource? source, out string? error), error);
        Assert.Equal(url, source!.Url);
        Assert.Equal("ssh", FrogGitFetcher.Scheme(source));
    }

    [Theory]
    [InlineData("git+ssh://-oProxyCommand=evil/lib@v1", "starting with '-'")]
    [InlineData("git+ssh://git@-oProxyCommand=evil/lib@v1", "starting with '-'")]
    [InlineData("git+ssh://-git@forge.example/lib@v1", "starting with '-'")]
    [InlineData("git+ssh://forge.example/-upload-pack=evil@v1", "starting with '-'")]
    [InlineData("git+ssh://forge.example/team/-x@v1", "starting with '-'")]
    [InlineData("git+ssh://git:password@forge.example/lib@v1", "password")]
    [InlineData("git+ssh://forge.example/te%2dam/lib@v1", "percent")]
    [InlineData("git+ssh://forge.example/team lib@v1", "spaces")]
    [InlineData("git+ssh://forge.example/team/../lib@v1", "ssh://")]
    [InlineData("git+ssh://forge.example:99999/lib@v1", "ssh://")]
    [InlineData("git+ssh://forge.example:22x/lib@v1", "ssh://")]
    [InlineData("git+ssh://forge.example/lib;rm@v1", "ssh://")]
    [InlineData("git+ssh://forge.example/$(evil)@v1", "ssh://")]
    [InlineData("git+ssh://forge.example@v1", "names no repository path")]
    [InlineData("git+ssh://git@forge.example/lib", "names no repository path")]
    [InlineData("git+ext::sh -c evil@v1", "not a repository frog can fetch")]
    [InlineData("git+fd::3@v1", "not a repository frog can fetch")]
    public void AnSshSourceThatCouldReachACommandLineIsRefused(string text, string expected)
    {
        Assert.False(FletGitSource.TryParse(text, out _, out string? error));
        Assert.Contains(expected, error);
    }

    [Theory]
    [InlineData("ssh", "ssh -o BatchMode=yes")]
    [InlineData("C:/Windows/System32/OpenSSH/ssh.exe ", "C:/Windows/System32/OpenSSH/ssh.exe -o BatchMode=yes")]
    [InlineData("ssh -i ~/.ssh/deploy", "ssh -i ~/.ssh/deploy -o BatchMode=yes")]
    public void TheSshCommandGainsBatchModeAndNothingElse(string command, string expected)
    {
        string result = FrogGitFetcher.WithBatchMode(command);
        Assert.Equal(expected, result);
        Assert.DoesNotContain("StrictHostKeyChecking", result);
    }

    [Theory]
    [InlineData("ssh")]
    [InlineData("https")]
    [InlineData("file")]
    public void AFetchRunsGitWithoutSubmodulesHooksOrOtherTransports(string scheme)
    {
        string[] options = FrogGitFetcher.Options(scheme, "/frog/.no-hooks");
        List<string> settings = [.. options.Where((_, index) => index % 2 == 1)];
        Assert.All(options.Where((_, index) => index % 2 == 0), flag => Assert.Equal("-c", flag));
        Assert.Contains("protocol.allow=never", settings);
        Assert.Contains($"protocol.{scheme}.allow=always", settings);
        Assert.Contains("fetch.recurseSubmodules=false", settings);
        Assert.Contains("submodule.recurse=false", settings);
        Assert.Contains("core.hooksPath=/frog/.no-hooks", settings);
        Assert.Equal(settings.IndexOf("protocol.allow=never") + 1, settings.IndexOf($"protocol.{scheme}.allow=always"));
        Assert.DoesNotContain(settings, setting => setting.Contains("StrictHostKeyChecking", StringComparison.Ordinal));

        Dictionary<string, string> environment = FrogGitFetcher.FetchEnvironment(scheme);
        Assert.Equal(scheme, environment["GIT_ALLOW_PROTOCOL"]);
        Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("1", environment["GIT_LFS_SKIP_SMUDGE"]);
        Assert.False(environment.ContainsKey("GIT_SSH_COMMAND"));
    }

    [Theory]
    [InlineData("git+https://example.org/a@v1", "https")]
    [InlineData("git+file:///srv/git/a.git@v1", "file")]
    [InlineData("git+http://127.0.0.1:9/a@v1", "http")]
    public void AFetchMayUseItsSourcesTransportOnly(string text, string scheme)
    {
        Assert.True(FletGitSource.TryParse(text, out FletGitSource? source, out _));
        Assert.Equal(scheme, FrogGitFetcher.Scheme(source!));
    }

    // ───────────────────────────── fuzzing ─────────────────────────────

    /// <summary>Iterations of each fuzz test; FROGLET_FUZZ_ITERATIONS raises it for a longer run.</summary>
    private static int FuzzIterations =>
        int.TryParse(Environment.GetEnvironmentVariable("FROGLET_FUZZ_ITERATIONS"), out int count) && count > 0 ? count : 3000;

    /// <summary>A copy of <paramref name="seed"/> with a few bytes flipped, inserted, deleted or replaced by JSON's own.</summary>
    private static byte[] Mutate(Random random, byte[] seed)
    {
        List<byte> bytes = [.. seed];
        byte[] interesting = "{}[]\":,\\0-9eE.+ \nÿ@%/"u8.ToArray();
        for (int edits = random.Next(1, 6); edits > 0 && bytes.Count > 0; edits--)
        {
            int at = random.Next(bytes.Count);
            switch (random.Next(4))
            {
                case 0: bytes[at] ^= (byte)(1 << random.Next(8)); break;
                case 1: bytes.Insert(at, interesting[random.Next(interesting.Length)]); break;
                case 2: bytes.RemoveAt(at); break;
                default: bytes[at] = interesting[random.Next(interesting.Length)]; break;
            }
        }
        return [.. bytes];
    }

    [Fact]
    public void TheCredentialsReaderOnlyEverAcceptsOrRefuses()
    {
        byte[] seed = Encoding.UTF8.GetBytes("""{"registries": {"https://work.example": {"token": """ + "\"" + Token + "\"" +
                                             """}, "http://192.168.0.81:8790": {"token": "abc"}}}""");
        Random random = new(20261206);
        for (int i = 0; i < FuzzIterations; i++)
        {
            byte[] input = Mutate(random, seed);
            try
            {
                // Whatever it accepted is keyed by normal addresses only, each with a token frog would send.
                foreach ((string address, string token) in FrogCredentials.Parse(input))
                {
                    Assert.Equal(address, FrogRegistryAddress.Normalize(address, out _));
                    Assert.True(FrogCredentials.IsValidToken(token));
                }
            }
            catch (FrogPackageException error)
            {
                Assert.DoesNotContain(Token, error.Message);
            }
        }
    }

    [Fact]
    public void TheLockReaderOnlyEverAcceptsOrRefusesASourcesLock()
    {
        byte[] seed = SourcesLock().ToBytes();
        Random random = new(4242);
        for (int i = 0; i < FuzzIterations; i++)
        {
            FletDependencyLock? read = FletDependencyLock.Read(Mutate(random, seed), out string? error);
            if (read is null)
            {
                Assert.NotNull(error);
                continue;
            }
            // Accepted: it writes itself back the same, and every package's registry is one it records.
            Assert.Equal(read.ToBytes(), FletDependencyLock.Read(read.ToBytes(), out _)!.ToBytes());
            Assert.All(read.Packages, package => Assert.True(package.Registry is null || read.Registries.ContainsKey(package.Registry)));
            Assert.All(read.Packages, package => Assert.True(package.Path is null || package.Integrity.Length == 0));
        }
    }

    [Fact]
    public void TheIndexReaderOnlyEverAcceptsOrRefusesRegistriesItNames()
    {
        byte[] seed = FrogJson.Serialize(new FrogPackageIndex("pub", [new FrogPublishedVersion("1.0.0", "sha256:" + new string('a', 64),
            new Dictionary<string, string> { ["secret"] = "^1.0.0" }, Registries: new Dictionary<string, string> { ["secret"] = Work })]));
        Random random = new(777);
        for (int i = 0; i < FuzzIterations; i++)
        {
            try
            {
                FrogPackageIndex index = FrogJson.ReadIndex(Mutate(random, seed));
                foreach (FrogPublishedVersion version in index.Versions)
                {
                    Assert.All(version.Dependencies.Values, range => Assert.True(FletVersionRange.TryParse(range, out _)));
                    Assert.All(version.Registries ?? new Dictionary<string, string>(), pair =>
                        Assert.Equal(pair.Value, FrogRegistryAddress.Normalize(pair.Value, out _)));
                }
            }
            catch (Exception exception) when (exception is FrogPackageException or System.Text.Json.JsonException)
            {
            }
        }
    }

    [Fact]
    public void NoSshSourceThatParsesCanPutAnOptionOnACommandLine()
    {
        byte[] seed = "git+ssh://git@forge.example:2222/team/lib.git@v1.2.0"u8.ToArray();
        Random random = new(1117);
        for (int i = 0; i < FuzzIterations * 3; i++)
        {
            string text = Encoding.UTF8.GetString(Mutate(random, seed));
            if (!FletGitSource.TryParse(text, out FletGitSource? source, out _) || !source!.Url.StartsWith("ssh://", StringComparison.Ordinal))
                continue;
            string rest = source.Url["ssh://".Length..];
            Assert.All(rest.Split('/', '@', ':'), part => Assert.False(part.StartsWith('-'), text));
            Assert.DoesNotContain(source.Url, character => char.IsWhiteSpace(character) || char.IsControl(character) ||
                character is '%' or '\\' or '"' or '\'' or '`' or '$' or ';' or '&' or '|');
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static FletProjectManifest Parse(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics.Select(diagnostic => diagnostic.Code + " " + diagnostic.Message)));
        return result.Manifest!;
    }

    /// <summary>A library folder (its manifest and one module), published nowhere yet.</summary>
    private string Library(string name, string version, string extra = "", string? folderName = null)
    {
        string folder = Path.Combine(_root, folderName ?? "src-" + name + "-" + version + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName),
            $"name {name}\nversion {version}\nlicense MIT\ndescription A test library\n{extra}");
        File.WriteAllText(Path.Combine(folder, name + ".flet"), "export fun hello(): String {\n    return \"hi\";\n}\n");
        return folder;
    }

    private string App(string dependencies)
    {
        string folder = Path.Combine(_root, "app");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "name app\nversion 1.0.0\n" + dependencies);
        File.WriteAllText(Path.Combine(folder, "main.flet"), "print(\"hi\");\n");
        return folder;
    }

    private Task<FrogInstallReport> Install(string app) => FrogInstaller.InstallAsync(new FrogInstallRequest
    {
        Project = FrogProject.Load(app),
        Registry = PublicRegistry(),
        Cache = new FrogCache(Path.Combine(_root, "cache"))
    });

    private static byte[] Pack(string folder) => FrogArchive.Pack(folder);

    private static void Publish(FrogFolderRegistry registry, string folder) =>
        registry.PublishAsync(Pack(folder), null).GetAwaiter().GetResult();

    /// <summary>Answers every request from a function, and remembers each one's address and Authorization header.</summary>
    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(Uri Uri, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
                Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString()));
            return Task.FromResult(answer(request));
        }
    }

    /// <summary>A loopback HTTP listener that answers 404 to everything and remembers each Authorization header.</summary>
    private sealed class CapturingServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly Task _loop;

        public CapturingServer(Action<HttpListenerContext>? respond = null)
        {
            for (int attempt = 0; ; attempt++)
            {
                int port = Random.Shared.Next(20000, 60000);
                Address = $"http://127.0.0.1:{port}";
                // A listener that failed to start is closed: each attempt gets its own.
                _listener = new HttpListener();
                _listener.Prefixes.Add(Address + "/");
                try
                {
                    _listener.Start();
                    break;
                }
                catch (HttpListenerException) when (attempt < 20)
                {
                }
            }
            _loop = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                    {
                        return;
                    }
                    lock (Authorizations)
                        Authorizations.Add(context.Request.Headers["Authorization"]);
                    if (respond is null)
                        context.Response.StatusCode = 404;
                    else
                        respond(context);
                    context.Response.Close();
                }
            });
        }

        public string Address { get; private set; } = "";

        public List<string?> Authorizations { get; } = [];

        public void Dispose()
        {
            _listener.Stop();
            _listener.Close();
        }
    }
}
