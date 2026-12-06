using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using static Froglet.Registry.Web.SiteModels;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// The site against a hostile publisher and a hostile visitor (class A): XSS through every field a publisher controls,
/// CSRF, authentication, sessions, path traversal, rate limits, response headers.
/// </summary>
public sealed partial class WebSecurityTests
{
    public static readonly string[] XssPayloads =
    [
        "<script>alert(1)</script>",
        "<img src=x onerror=alert(1)>",
        "<svg onload=alert(1)>",
        "<iframe src=javascript:alert(1)>",
        "\"><script>alert(1)</script>",
        "'><img src=x onerror=alert(1)>",
        "[click](javascript:alert(1))",
        "[click](JaVaScRiPt:alert(1))",
        "[click](  javascript:alert(1))",
        "[click](java\tscript:alert(1))",
        "[click](&#106;avascript:alert(1))",
        "[click](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)",
        "[click](vbscript:msgbox(1))",
        "[click](//evil.example/x)",
        "[click](\\\\evil.example\\x)",
        "[x](https://ok.example \"t\" onmouseover=\"alert(1))",
        "![a](javascript:alert(1))",
        "![a](https://tracker.example/pixel.png)",
        "<javascript:alert(1)>",
        "<a href=\"javascript:alert(1)\">x</a>",
        "<div style=\"background:url(javascript:alert(1))\">x</div>",
        "[ref]\n\n[ref]: javascript:alert(1)",
        "<details open ontoggle=alert(1)>",
        "<math><mtext><table><mglyph><style><img src=x onerror=alert(1)>",
        "```\n</code></pre><script>alert(1)</script>\n```",
        "<!--><script>alert(1)</script>-->",
        "<base href=\"https://evil.example/\">",
        "<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">",
        "<form action=https://evil.example><input name=password></form>",
        "&lt;script&gt;alert(1)&lt;/script&gt;",
    ];

    [GeneratedRegex(@"<(script|img|svg|iframe|object|embed|style|base|meta|form|math|details|link)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DangerousTag();

    /// <summary>The site's own icons (ui/parts.fletx's Icon, its classes taken out): only shapes with plain geometry.</summary>
    [GeneratedRegex("<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\" focusable=\"false\"(?: (?:fill|stroke|stroke-width|stroke-linecap|stroke-linejoin)=\"[a-zA-Z0-9]*\")*>(?:<(?:path|circle|rect)(?: (?:d|cx|cy|r|x|y|width|height|rx)=\"[-a-zA-Z0-9 .,]*\")+(?:/>|></(?:path|circle|rect)>))+</svg>")]
    private static partial Regex OwnIcon();

    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EventHandler();

    [GeneratedRegex("href=\"([^\"]*)\"")]
    private static partial Regex Href();

    /// <summary>
    /// Scripts from the site's own files only: never inline, never eval, never from elsewhere; requests (the search
    /// suggestions) to the site only.
    /// </summary>
    internal static void AssertStrictPolicy(string csp)
    {
        // A page may frame the run origin (runnable examples), and nothing else from elsewhere.
        Match frames = FrameSources().Match(csp);
        Assert.True(frames.Success, csp);
        Assert.Matches("^('none'|https?://run\\.[a-z0-9.-]+(:[0-9]+)?)$", frames.Groups[1].Value);
        csp = csp.Replace(frames.Value, "", StringComparison.Ordinal);
        System.Text.RegularExpressions.Match connect = System.Text.RegularExpressions.Regex.Match(csp, "connect-src ([^;]*);");
        Assert.True(connect.Success, csp);
        Assert.Equal("'self'", connect.Groups[1].Value);
        Assert.Contains("default-src 'none'", csp);
        Assert.Contains("script-src 'self';", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.DoesNotContain("http", csp);
        Assert.Contains("object-src 'none'", csp);
    }

    /// <summary>A whole page: its own frame is trusted, what is inside &lt;main&gt; must be inert, and every form posts to the site.</summary>
    internal static void AssertPageInert(string page)
    {
        int open = page.IndexOf("<main", StringComparison.Ordinal);
        int start = open < 0 ? -1 : page.IndexOf('>', open) + 1;
        int end = page.LastIndexOf("</main>", StringComparison.Ordinal);
        Assert.True(open >= 0 && end > start, "a page has one <main>");
        // What is checked is the markup: the classes MOSS gives the site's own elements are taken out first.
        string main = Markup.Bare(page[start..end]);
        // The site's own icons (constant markup of Icons: only shapes with plain geometry) are not the publisher's.
        main = OwnIcon().Replace(main, "");
        int menu = main.IndexOf("<details><summary>", StringComparison.Ordinal); // the version menu, the site's own
        if (menu >= 0)
            main = main.Remove(menu, "<details>".Length);
        // Every script of a page is one of the site's own files.
        foreach (Match script in ScriptTag().Matches(page))
            Assert.Matches("^<script src=\"/static/[a-z-]+\\.js\\?v=[0-9a-f]{12}\"( defer)?>$", script.Value);
        foreach (Match form in FormTag().Matches(main))
            Assert.Matches("action=\"/", form.Value);
        AssertInert(OwnFormTag().Replace(main, "<form>"), allowForms: true);
    }

    private static void AssertInert(string html, bool allowForms = false)
    {
        string checkedHtml = allowForms ? html.Replace("<form>", "", StringComparison.Ordinal) : html;
        Assert.DoesNotMatch(DangerousTag(), checkedHtml);
        // The attributes of tags only: a text may hold href="…" or onload=… as words (the page escapes its '<', and,
        // as the HTML standard writes text, not its quotes).
        MatchCollection tags = OpeningTag().Matches(html);
        foreach (Match tag in tags)
            Assert.DoesNotMatch(EventHandler(), Regex.Replace(tag.Value, "=\"[^\"]*\"", "=\"\""));
        foreach (Match href in tags.SelectMany(tag => Href().Matches(tag.Value)))
        {
            string url = System.Net.WebUtility.HtmlDecode(href.Groups[1].Value).Trim();
            Assert.True(url == "#" || url.StartsWith('/') || url.StartsWith("https://", StringComparison.Ordinal) ||
                        url.StartsWith("http://", StringComparison.Ordinal) || url.StartsWith("mailto:", StringComparison.Ordinal) ||
                        url.StartsWith('?') || !url.Contains(':'), $"unsafe href: {url}");
            Assert.False(url.StartsWith("//", StringComparison.Ordinal), $"protocol-relative href: {url}");
        }
    }

    [Fact]
    public void MarkdownFromPublishersCannotRunScript()
    {
        foreach (string payload in XssPayloads)
        {
            // As the docs page draws it, through the site's own components.
            string html = Markup.Markdown(payload);
            try
            {
                AssertInert(OwnIcon().Replace(html, "")); // a code block's copy button has the site's icons
            }
            catch (Exception exception)
            {
                Assert.Fail($"{payload}\n{html}\n{exception.Message}");
            }
            Assert.True(Markup.IsInert(html), $"{payload}: {html}");
            Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase); // images are never loaded
        }
        Assert.Contains("rel=\"nofollow noopener noreferrer ugc\"", Markup.Markdown("[a](https://ok.example)"));
        // Raw HTML is text, even the harmless tags the output would allow, and the Markdown around it still renders (M12).
        string mixed = Markup.Markdown("<em>raw</em> and **bold**");
        Assert.Contains("&lt;em&gt;raw&lt;/em&gt;", mixed);
        Assert.Contains("<strong>bold</strong>", mixed);
        Assert.Contains("<table>", Markup.Markdown("| a | b |\n|:--|--:|\n| 1 | 2 |")); // aligned tables survive
    }

    [Fact]
    public void ThePagesWriteEveryStringAsText()
    {
        // A string of a model is a text node or an attribute value, whatever it holds: no kind of node writes markup.
        const string Text = "<script>\"'&";
        string page = Markup.Doc(new Md("doc")
        {
            Children =
            [
                new Md("para") { Children = [new Md("text") { Text = Text }] },
                new Md("para") { Children = [new Md("link") { Href = "https://ok.example/?a=\"><script>", Title = Text, Children = [new Md("text") { Text = Text }] }] },
                new Md("code") { Tokens = [new Token("keyword", Text), new Token("", Text)] },
                new Md("html") { Text = Text }, // a kind the components do not know: never markup
            ],
        });
        Assert.DoesNotContain("<script", page);
        Assert.Contains("&lt;script&gt;", page);
        Assert.True(Markup.IsInert(Markup.Markdown("x")));
        Assert.Null(SafeUrl.External("javascript:alert(1)"));
        Assert.Null(SafeUrl.External("https://user:pass@evil.example/"));
        Assert.Null(SafeUrl.External("//evil.example"));
        Assert.Equal("https://ok.example/", SafeUrl.External("https://ok.example"));
    }

    [Fact]
    public async Task EveryFieldAPublisherControlsIsInertOnEveryPage()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("mallory"));
        string readme = string.Join("\n\n", XssPayloads);
        // The manifest fields go through the manifest parser; keep one payload per line that it accepts.
        string manifest = "keywords <script>alert(1)</script> \"onmouseover=alert(1)\n" +
                          "upstream https://ok.example/\"><script>alert(1)</script> 2.0";
        // A script URL as upstream is refused by the manifest rules before any page could show it.
        Assert.Equal(HttpStatusCode.BadRequest, (await registry.PublishAsync(token, registry.Archive("xss0",
            manifestExtra: "upstream javascript:alert(1) 1.0", docs: false))).StatusCode);
        byte[] archive = registry.Archive("xss", source: "/// <img src=x onerror=alert(1)> [x](javascript:alert(1))\n" +
                "export fun f(a: Int): Int { return a; }\n", manifestExtra: manifest,
            files: new Dictionary<string, string> { ["README.md"] = readme, ["LICENSE"] = "MIT" });
        HttpResponseMessage published = await registry.PublishAsync(token, archive);
        Assert.True(published.StatusCode == HttpStatusCode.Created, await published.Content.ReadAsStringAsync());
        await registry.RunJobsAsync();
        foreach (string path in new[] { "/", "/search?q=xss", "/search?q=%3Cscript%3E", "/packages/xss", "/packages/xss/1.0.0", "/users/mallory",
                     "/docs/xss/1.0.0/" })
        {
            HttpResponseMessage response = await registry.Http.GetAsync(path);
            string html = await response.Content.ReadAsStringAsync();
            AssertPageInert(html);
            string csp = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("default-src 'none'", csp);
            AssertStrictPolicy(csp);
        }
        // Text documents are served as text, never as HTML.
        Assert.Equal("text/markdown", (await registry.Http.GetAsync("/docs/xss/1.0.0/index.md")).Content.Headers.ContentType!.MediaType);
        Assert.Equal("text/plain", (await registry.Http.GetAsync("/docs/xss/llms.txt")).Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task ResponsesCarryTheSecurityHeaders()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        HttpResponseMessage response = await registry.Http.GetAsync("/");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.False(response.Headers.Contains("Server"));
    }

    // ───────────────────────────── authentication ─────────────────────────────

    [Fact]
    public async Task TokensAreCheckedForExistenceExpiryRevocationAndScope()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100);
        User alice = await registry.UserAsync("alice");
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync(null, registry.Archive("a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync("frogpkg_" + new string('A', 43), registry.Archive("a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync("not-even-a-token", registry.Archive("a"))).StatusCode);

        string yankOnly = await registry.TokenAsync(alice, TokenScopes.Yank);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(yankOnly, registry.Archive("a"))).StatusCode);

        string onlyB = await registry.TokenAsync(alice, TokenScopes.Publish, ["b"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await registry.PublishAsync(onlyB, registry.Archive("a"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await registry.PublishAsync(onlyB, registry.Archive("b"))).StatusCode);

        string publishOnly = await registry.TokenAsync(alice, TokenScopes.Publish);
        using FrogHttpRegistry client = registry.Client();
        Assert.Contains("yank", (await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            client.YankAsync("b", "1.0.0", false, publishOnly))).Message);
        Assert.Contains("keys", (await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            client.RegisterKeyAsync(Convert.ToBase64String(FrogSignatures.Generate().PublicKey), null, publishOnly))).Message);

        (string revoked, long id) = await registry.Registry.CreateTokenAsync(alice, "r", TokenScopes.All, null, TimeSpan.FromDays(1), null);
        await registry.Store.RevokeTokenAsync(alice.Id, id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync(revoked, registry.Archive("c"))).StatusCode);

        string expiring = await registry.TokenAsync(alice);
        await registry.Store.Db.WriteAsync(session => session.ExecuteAsync("UPDATE api_tokens SET expires_at = 1"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync(expiring, registry.Archive("d"))).StatusCode);

        string disabled = await registry.TokenAsync(await registry.UserAsync("eve"));
        await registry.Store.Db.WriteAsync(session => session.ExecuteAsync("UPDATE users SET disabled = 1 WHERE name = 'eve'"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync(disabled, registry.Archive("e"))).StatusCode);
    }

    [Fact]
    public async Task TokensAreStoredOnlyAsTheirHash()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        byte[] database = await File.ReadAllBytesAsync(Path.Combine(registry.Root, "registry.db"));
        string wal = Path.Combine(registry.Root, "registry.db-wal");
        byte[] log = File.Exists(wal) ? await File.ReadAllBytesAsync(wal) : [];
        string secret = token[Secrets.TokenPrefix.Length..];
        Assert.DoesNotContain(secret, Encoding.ASCII.GetString(database));
        Assert.DoesNotContain(secret, Encoding.ASCII.GetString(log));
        Assert.True(Secrets.ParseScopes("publish,yank") == (TokenScopes.Publish | TokenScopes.Yank));
        Assert.Throws<FormatException>(() => Secrets.ParseScopes("admin"));
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, "http://localhost:8080/", false)]
    [InlineData(true, null, true)]
    [InlineData(false, "https://frogpkg.example/", true)]
    [InlineData(false, "HTTPS://frogpkg.example/", true)]
    public void CookiesAreSecureWheneverBrowsersReachTheRegistryOverHttps(bool requestIsHttps, string? publicUrl, bool secure)
    {
        // Behind a TLS-terminating proxy the request itself is plain HTTP: the public URL tells.
        Microsoft.AspNetCore.Http.DefaultHttpContext context = new();
        context.Request.IsHttps = requestIsHttps;
        Assert.Equal(secure, Froglet.Registry.Web.WebAuth.IsServedOverHttps(context, publicUrl is null ? null : new Uri(publicUrl)));
    }

    [Fact]
    public async Task BehindATlsProxyTheFormCookieIsSecure()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublicUrl = new Uri("https://frogpkg.example/"));
        RegistryFixture.Browser browser = registry.NewBrowser();
        await browser.GetAsync("/login");
        string csrf = Assert.Single(browser.SetCookieHeaders, header => header.StartsWith("frogpkg_csrf=", StringComparison.Ordinal));
        Assert.Contains("; secure", csrf, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SignInSetsAStrictHttpOnlyCookieAndRefusesWrongPasswordsTheSameWay()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        await registry.UserAsync("alice");
        RegistryFixture.Browser browser = registry.NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("alice", "wrong password here"));
        string wrongPassword = (await browser.GetAsync("/login")).Body;
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("nobody", "wrong password here"));
        Assert.Equal(HttpStatusCode.Redirect, await browser.LoginAsync("alice"));
        string session = browser.SetCookieHeaders.Last(header => header.StartsWith("frogpkg_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", session, StringComparison.OrdinalIgnoreCase);
        // Host-only: with the run origin on a subdomain (run.<registry host>), a Domain cookie would reach the frames.
        Assert.All(browser.SetCookieHeaders, header => Assert.DoesNotContain("domain=", header, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("alice", (await browser.GetAsync("/account")).Body);
        Assert.Contains("Sign in", wrongPassword);
        List<AuditEntry> audit = await registry.Store.AuditLogAsync("alice", 10);
        Assert.Contains(audit, entry => entry.Action == "login-failed");
        Assert.Contains(audit, entry => entry.Action == "login");
    }

    [Fact]
    public async Task SignInAttemptsAreLimitedPerAccountAcrossAddresses()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options =>
        {
            options.LoginPerMinute = 1000;
            options.LoginPerAccountPerHour = 3;
        });
        await registry.UserAsync("alice");
        RegistryFixture.Browser browser = registry.NewBrowser();
        for (int attempt = 0; attempt < 3; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("alice", "guess number " + attempt));
        Assert.Equal((HttpStatusCode)429, await browser.LoginAsync("alice"));   // even the right password, for an hour
        Assert.Equal(HttpStatusCode.Unauthorized, await browser.LoginAsync("bob", "whatever it is"));
    }

    [Fact]
    public async Task SessionsEndWithSignOutAndWithAPasswordChange()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        await registry.UserAsync("alice");
        RegistryFixture.Browser first = registry.NewBrowser();
        RegistryFixture.Browser second = registry.NewBrowser();
        await first.LoginAsync("alice");
        await second.LoginAsync("alice");
        (HttpStatusCode status, _, _) = await first.PostAsync("/account/password",
            [new("current", "correct horse battery"), new("password", "a much better passphrase")]);
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal(HttpStatusCode.Redirect, (await second.GetAsync("/account")).Status); // to /login: its session is gone
        Assert.Equal(HttpStatusCode.Redirect, await second.LoginAsync("alice", "a much better passphrase"));
        await second.PostAsync("/logout", []);
        Assert.Equal(HttpStatusCode.Redirect, (await second.GetAsync("/account")).Status);
    }

    [Fact]
    public async Task ExpiredSessionsAndDisabledAccountsGetNothing()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        await registry.UserAsync("alice");
        await registry.UserAsync("eve");
        RegistryFixture.Browser browser = registry.NewBrowser();
        await browser.LoginAsync("alice");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/account")).Status);
        await registry.Store.Db.WriteAsync(session => session.ExecuteAsync("UPDATE sessions SET expires_at = 1"));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/account")).Status);

        await registry.Store.Db.WriteAsync(session => session.ExecuteAsync("UPDATE users SET disabled = 1 WHERE name = 'eve'"));
        Assert.Equal(HttpStatusCode.Unauthorized, await registry.NewBrowser().LoginAsync("eve"));
    }

    [Fact]
    public async Task WeakPasswordsAreRefused()
    {
        Assert.NotNull(Passwords.Weakness("short", "alice"));
        Assert.NotNull(Passwords.Weakness("alice-is-my-password", "alice"));
        Assert.NotNull(Passwords.Weakness("aaaaaaaaaaaaaaaa", "alice"));
        Assert.Null(Passwords.Weakness("correct horse battery", "alice"));
        Passwords.IterationsInUse = Passwords.Iterations;
        try
        {
            string hash = Passwords.Hash("correct horse battery");
            Assert.StartsWith("pbkdf2-sha256$600000$", hash);
            Assert.True(Passwords.Verify("correct horse battery", hash));
            Assert.False(Passwords.Verify("correct horse batterY", hash));
        }
        finally
        {
            Passwords.IterationsInUse = 1_000;
        }
        await Task.CompletedTask;
    }

    // ───────────────────────────── CSRF ─────────────────────────────

    [Fact]
    public async Task FormsWithoutTheRightTokenOrFromAnotherSiteAreRefused()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        await registry.UserAsync("alice");
        RegistryFixture.Browser browser = registry.NewBrowser();
        await browser.LoginAsync("alice");
        KeyValuePair<string, string>[] form = [new("label", "ci"), new("scope", "publish"), new("days", "30")];

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, csrf: null)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, csrf: "forged")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, origin: "https://evil.example")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, origin: "null")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, fetchSite: "cross-site")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, fetchSite: "same-site")).Status);
        Assert.Empty(await registry.Store.TokensAsync((await registry.Store.UserAsync("alice"))!.Id));

        (HttpStatusCode status, string body, _) = await browser.PostAsync("/account/tokens", form);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Matches("<code>frogpkg_[A-Za-z0-9_-]{43}</code>", Markup.Bare(body));

        // Another visitor's token does not work in this session.
        RegistryFixture.Browser other = registry.NewBrowser();
        await other.LoginAsync("alice");
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/tokens", form, csrf: other.Csrf)).Status);
        // Sign-out is a form too: a link on another site cannot sign anyone out.
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/logout", [], csrf: null)).Status);
        Assert.True((await registry.Http.GetAsync("/logout")).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task TheLoginFormHasADoubleSubmitToken()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        await registry.UserAsync("alice");
        RegistryFixture.Browser browser = registry.NewBrowser();
        await browser.GetAsync("/login");
        (HttpStatusCode status, _, _) = await browser.PostAsync("/login", [new("name", "alice"), new("password", "correct horse battery")], csrf: "x");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        RegistryFixture.Browser fresh = registry.NewBrowser(); // no cookie at all: a cross-site post
        Assert.Equal(HttpStatusCode.Forbidden, (await fresh.PostAsync("/login", [new("name", "alice"), new("password", "correct horse battery")],
            csrf: "anything")).Status);
    }

    [Fact]
    public async Task OwnersManagePackagesFromTheSiteAndNobodyElseDoes()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        User alice = await registry.UserAsync("alice");
        await registry.UserAsync("bob");
        await registry.PublishAsync(await registry.TokenAsync(alice), registry.Archive("greet"));
        RegistryFixture.Browser bob = registry.NewBrowser();
        await bob.LoginAsync("bob");
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/packages/greet/settings")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync("/packages/greet/settings/yank", [new("version", "1.0.0")])).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync("/packages/greet/settings/owners/add", [new("user", "bob")])).Status);
        Assert.False((await registry.Store.VersionAsync("greet", "1.0.0"))!.Yanked);

        RegistryFixture.Browser owner = registry.NewBrowser();
        await owner.LoginAsync("alice");
        await owner.GetAsync("/packages/greet/settings");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/packages/greet/settings/owners/add", [new("user", "bob")])).Status);
        Assert.Equal(["alice", "bob"], await registry.Store.OwnersAsync("greet"));
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/packages/greet/settings/yank", [new("version", "1.0.0")])).Status);
        Assert.True((await registry.Store.VersionAsync("greet", "1.0.0"))!.Yanked);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/packages/greet/settings/owners/remove", [new("user", "bob")])).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync("/packages/greet/settings/owners/remove", [new("user", "alice")])).Status);
        Assert.Equal(["alice"], await registry.Store.OwnersAsync("greet"));
    }

    [Fact]
    public async Task RegistrationIsClosedByDefaultAndChecksNamesWhenOpen()
    {
        await using (RegistryFixture closed = await RegistryFixture.StartAsync())
        {
            RegistryFixture.Browser browser = closed.NewBrowser();
            await browser.GetAsync("/login");
            Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync("/register", [new("name", "eve"), new("password", "correct horse battery")])).Status);
        }
        await using RegistryFixture open = await RegistryFixture.StartAsync(options => options.OpenRegistration = true);
        RegistryFixture.Browser visitor = open.NewBrowser();
        await visitor.GetAsync("/register");
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/register", [new("name", "Eve<script>"), new("password", "correct horse battery")])).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/register", [new("name", "admin"), new("password", "correct horse battery")])).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.PostAsync("/register", [new("name", "eve"), new("password", "short")])).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.PostAsync("/register", [new("name", "eve"), new("password", "correct horse battery")])).Status);
        Assert.NotNull(await open.Store.UserAsync("eve"));
    }

    // ───────────────────────────── paths, limits, binding ─────────────────────────────

    [Theory]
    [InlineData("/docs/greet/1.0.0/../../../registry.db")]
    [InlineData("/docs/greet/1.0.0/%2e%2e/%2e%2e/registry.db")]
    [InlineData("/docs/greet/1.0.0/..%2f..%2fregistry.db")]
    [InlineData("/docs/greet/1.0.0/..%5c..%5cregistry.db")]
    [InlineData("/docs/greet/1.0.0/_files.json")]
    [InlineData("/docs/greet/1.0.0/_body.html")]
    [InlineData("/docs/..%2f..%2fetc/1.0.0/passwd")]
    [InlineData("/docs/greet/..%2f1.0.0/index.md")]
    [InlineData("/static/..%2f..%2fregistry.db")]
    [InlineData("/static/%2e%2e%2fregistry.db")]
    [InlineData("/v1/packages/..%2f..%2fregistry.db")]
    [InlineData("/v1/packages/greet/..%2f..%2f1.0.0.zip")]
    public async Task PathsCannotLeaveWhatTheyServe(string path)
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        string token = await registry.TokenAsync(await registry.UserAsync("alice"));
        await registry.PublishAsync(token, registry.Archive("greet"));
        await registry.RunJobsAsync();
        HttpResponseMessage response = await registry.Http.GetAsync(path);
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Redirect,
            $"{path}: {response.StatusCode}");
        byte[] body = await response.Content.ReadAsByteArrayAsync();
        Assert.DoesNotContain("SQLite format", Encoding.ASCII.GetString(body));
        Assert.DoesNotContain("root:", Encoding.ASCII.GetString(body));
    }

    [Fact]
    public async Task BlobKeysNeverBecomePaths()
    {
        foreach (string key in new[] { "../x", "a/../b", "/abs", "a//b", "a\\b", "", ".", "a/./b", "a b", "a\0b", new string('a', 600) })
            Assert.False(BlobKeys.IsValid(key), key);
        Assert.True(BlobKeys.IsValid("v1/packages/json/1.0.0+build.zip"));
        string root = Path.Combine(Path.GetTempPath(), "blobs-" + Guid.NewGuid().ToString("N"));
        FileBlobStore store = new(root);
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync("../escape", [1], "x", BlobCache.Private));
        await store.PutAsync("docs/a/1.0.0/index.html", [1], "x", BlobCache.Private);
        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        Assert.Single(files);
        Assert.Matches("[0-9a-f]{64}\\.blob$", files[0]); // stored under the hash of its key, never under the key
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task PublishAttemptsAreLimitedBeforeTheTokenIsChecked()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 3);
        for (int attempt = 0; attempt < 3; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await registry.PublishAsync("frogpkg_guess" + attempt, [1])).StatusCode);
        HttpResponseMessage limited = await registry.PublishAsync("frogpkg_guess", [1]);
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.True(int.Parse(limited.Headers.GetValues("Retry-After").Single()) >= 1);
    }

    [Fact]
    public async Task OversizedFormsAndHeadersAreRefused()
    {
        await using RegistryFixture registry = await RegistryFixture.StartAsync();
        RegistryFixture.Browser browser = registry.NewBrowser();
        await browser.GetAsync("/login");
        (HttpStatusCode status, _, _) = await browser.PostAsync("/login", [new("name", new string('a', 200_000)), new("password", "x")]);
        Assert.True(status is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.BadRequest, status.ToString());
        using HttpRequestMessage request = new(HttpMethod.Get, "/");
        request.Headers.TryAddWithoutValidation("X-Big", new string('a', 40_000));
        Assert.True((await registry.Http.SendAsync(request)).StatusCode is HttpStatusCode.RequestHeaderFieldsTooLarge or HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ANodeListensOnLoopbackUnlessToldOtherwise()
    {
        Assert.Throws<InvalidOperationException>(() => RegistryApp.ListenAddress(new RegistryOptions { Host = "0.0.0.0" }));
        Assert.Throws<InvalidOperationException>(() => RegistryApp.ListenAddress(new RegistryOptions { Host = "192.168.1.10" }));
        Assert.Equal(IPAddress.Loopback, RegistryApp.ListenAddress(new RegistryOptions { Host = "localhost" }));
        Assert.Equal(IPAddress.Any, RegistryApp.ListenAddress(new RegistryOptions { Host = "0.0.0.0", AllowRemote = true }));
    }

    [Fact]
    public void ForwardedAddressesAreBelievedOnlyFromTheConfiguredProxy()
    {
        Microsoft.AspNetCore.Http.DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4, 5.6.7.8";
        Assert.Equal("10.0.0.5", Web.WebAuth.ClientAddress(context, null));
        Assert.Equal("10.0.0.5", Web.WebAuth.ClientAddress(context, "10.0.0.9"));
        Assert.Equal("5.6.7.8", Web.WebAuth.ClientAddress(context, "10.0.0.5"));
        context.Request.Headers["X-Forwarded-For"] = "not an address";
        Assert.Equal("10.0.0.5", Web.WebAuth.ClientAddress(context, "10.0.0.5"));
    }

    [GeneratedRegex("frame-src ([^;]*);")]
    private static partial Regex FrameSources();

    [GeneratedRegex("<script\\b[^>]*>")]
    private static partial Regex ScriptTag();

    [GeneratedRegex("<form\\b[^>]*>")]
    private static partial Regex FormTag();

    [GeneratedRegex("<form\\b[^>]*action=\"/[^\"]*\"[^>]*>")]
    private static partial Regex OwnFormTag();

    [GeneratedRegex("<[a-zA-Z](?:[^>\"]|\"[^\"]*\")*>")]
    private static partial Regex OpeningTag();
}
