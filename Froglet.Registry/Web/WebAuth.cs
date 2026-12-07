using System.Net;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Microsoft.AspNetCore.Http;

namespace Froglet.Registry.Web;

/// <summary>A signed-in browser: the account, the session's CSRF token, the stored hash of its id.</summary>
public sealed record SessionInfo(User User, string Csrf, string IdHash);

/// <summary>
/// Browser sessions and CSRF (DESIGN-FROGPKG.md F9). The session cookie holds 256 random bits; the store holds only
/// their SHA-256, so a leaked database opens no session. Cookies are HttpOnly and SameSite=Strict, Secure and
/// <c>__Host-</c>-prefixed over HTTPS. Every state-changing form carries a token: the session's own when signed in,
/// a double-submit cookie before (the login form). On top, an unsafe request whose Origin or Sec-Fetch-Site says it
/// comes from another site is refused before any form is read.
/// </summary>
public sealed class WebAuth(RegistryService registry)
{
    private const string ItemKey = "frogpkg.session";

    public static string SessionCookie(HttpContext context) => context.Request.IsHttps ? "__Host-frogpkg_session" : "frogpkg_session";

    public static string CsrfCookie(HttpContext context) => context.Request.IsHttps ? "__Host-frogpkg_csrf" : "frogpkg_csrf";

    /// <summary>
    /// Whether browsers reach the registry over HTTPS: this request came over TLS, or the public URL is HTTPS and TLS
    /// ends at the reverse proxy in front (which reaches this process over plain HTTP). Only a local registry served
    /// over plain HTTP sets its cookies without the Secure flag, which a browser would not send back to it.
    /// </summary>
    internal static bool IsServedOverHttps(HttpContext context, Uri? publicUrl) =>
        context.Request.IsHttps || string.Equals(publicUrl?.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private CookieOptions Cookie(HttpContext context, TimeSpan? lifetime) => new() // NOSONAR: Secure is set below whenever browsers reach the registry over HTTPS; a plain-HTTP LAN registry must omit it
    {
        HttpOnly = true,
        Secure = IsServedOverHttps(context, registry.Options.PublicUrl), // NOSONAR: Secure whenever browsers reach the registry over HTTPS; a plain-HTTP LAN registry must omit it or its session cookie is never sent back
        SameSite = SameSiteMode.Strict,
        Path = "/",
        // No Domain, ever: host-only cookies never reach the run origin (RunOrigins), even on a subdomain.
        MaxAge = lifetime,
        IsEssential = true,
    };

    /// <summary>The signed-in account of this request, or null.</summary>
    public async Task<SessionInfo?> CurrentAsync(HttpContext context)
    {
        if (context.Items.TryGetValue(ItemKey, out object? cached))
            return cached as SessionInfo;
        SessionInfo? session = null;
        if (context.Request.Cookies.TryGetValue(SessionCookie(context), out string? id) && id is { Length: > 20 and < 100 })
        {
            string hash = Secrets.HashHex(id);
            if (await registry.Repository.SessionAsync(hash, context.RequestAborted).ConfigureAwait(false) is { } found &&
                found.ExpiresAt > RegistryDb.Now() && !found.User.Disabled)
                session = new SessionInfo(found.User, found.Csrf, hash);
        }
        context.Items[ItemKey] = session;
        return session;
    }

    public async Task SignInAsync(HttpContext context, User user)
    {
        string id = Secrets.NewRandom();
        string csrf = Secrets.NewRandom();
        TimeSpan lifetime = registry.Options.SessionLifetime;
        await registry.Repository.CreateSessionAsync(Secrets.HashHex(id), user.Id, csrf,
            DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeMilliseconds(), context.RequestAborted).ConfigureAwait(false);
        context.Response.Cookies.Append(SessionCookie(context), id, Cookie(context, lifetime));
        context.Items[ItemKey] = new SessionInfo(user, csrf, Secrets.HashHex(id));
    }

    public async Task SignOutAsync(HttpContext context)
    {
        if (await CurrentAsync(context).ConfigureAwait(false) is { } session)
            await registry.Repository.DeleteSessionAsync(session.IdHash, context.RequestAborted).ConfigureAwait(false);
        context.Response.Cookies.Delete(SessionCookie(context), Cookie(context, null));
        context.Items[ItemKey] = null;
    }

    /// <summary>The CSRF token a form of this page carries: the session's, or a double-submit cookie's before sign-in.</summary>
    public async Task<string> FormTokenAsync(HttpContext context)
    {
        if (await CurrentAsync(context).ConfigureAwait(false) is { } session)
            return session.Csrf;
        if (context.Request.Cookies.TryGetValue(CsrfCookie(context), out string? existing) && existing is { Length: 43 })
            return existing;
        string token = Secrets.NewRandom();
        context.Response.Cookies.Append(CsrfCookie(context), token, Cookie(context, TimeSpan.FromHours(2)));
        return token;
    }

    /// <summary>
    /// Whether an unsafe request may go on: it comes from this site (Origin, Sec-Fetch-Site), and its form's token
    /// matches the session's — or, without a session, the double-submit cookie.
    /// </summary>
    public async Task<bool> CheckFormAsync(HttpContext context, string? formToken)
    {
        if (!IsSameSite(context, registry.Options.PublicUrl))
            return false;
        if (await CurrentAsync(context).ConfigureAwait(false) is { } session)
            return Secrets.FixedTimeEquals(formToken, session.Csrf);
        return context.Request.Cookies.TryGetValue(CsrfCookie(context), out string? cookie) && cookie is { Length: 43 } &&
               Secrets.FixedTimeEquals(formToken, cookie);
    }

    /// <summary>
    /// False when the browser says the request comes from elsewhere. Browsers send Sec-Fetch-Site and Origin on
    /// every form post; a request without them is not a browser's (and needs a token anyway).
    /// </summary>
    public static bool IsSameSite(HttpContext context, Uri? publicUrl)
    {
        string? fetchSite = context.Request.Headers["Sec-Fetch-Site"];
        if (fetchSite is not null && fetchSite is not ("same-origin" or "none"))
            return false;
        string? origin = context.Request.Headers.Origin;
        if (origin is null)
            return true;
        if (origin == "null")
            return false;
        string expected = publicUrl?.GetLeftPart(UriPartial.Authority) ?? $"{context.Request.Scheme}://{context.Request.Host}";
        return string.Equals(origin.TrimEnd('/'), expected.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The client's address: the connection's, or — only when the connection comes from the configured proxy — the
    /// last address that proxy appended to X-Forwarded-For. Anything else a client writes there is ignored.
    /// </summary>
    public static string ClientAddress(HttpContext context, string? trustedProxy)
    {
        IPAddress? remote = context.Connection.RemoteIpAddress;
        string direct = remote?.ToString() ?? "?";
        if (trustedProxy is null || remote is null || !IPAddress.TryParse(trustedProxy, out IPAddress? proxy) ||
            !remote.MapToIPv6().Equals(proxy.MapToIPv6()))
            return direct;
        string? forwarded = context.Request.Headers["X-Forwarded-For"];
        string? last = forwarded?.Split(',').Select(part => part.Trim()).LastOrDefault(part => part.Length > 0);
        return last is not null && IPAddress.TryParse(last, out IPAddress? client) ? client.ToString() : direct;
    }
}

/// <summary>The per-node rate limits; the ones an attacker would spread over nodes are also counted in the store.</summary>
public sealed class Limits(RegistryOptions options)
{
    public FrogRateLimiter Publish { get; } = new(options.PublishPerMinute, TimeSpan.FromMinutes(1));
    public FrogRateLimiter Login { get; } = new(options.LoginPerMinute, TimeSpan.FromMinutes(1));
    public FrogRateLimiter AccountWrites { get; } = new(30, TimeSpan.FromMinutes(1));
    public FrogRateLimiter ApiWrites { get; } = new(60, TimeSpan.FromMinutes(1));
}

/// <summary>Response headers every answer carries (F11).</summary>
public static class SecurityHeaders
{
    /// <summary>
    /// The policy of every page: scripts, styles and images from the site's own files only — never inline, never from
    /// elsewhere. The two scripts (theme-init.js, app.js) only enrich pages: copy buttons, the theme toggle, a shortcut,
    /// the search boxes' suggestions, which app.js asks the site itself for (connect-src 'self', nowhere else).
    /// </summary>
    public const string PagePolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; form-action 'self'; " +
        "frame-src 'none'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";

    /// <summary>
    /// The policy of third-party content served as is (an AI skill's raw text, an image of a package's README): nothing
    /// loads, nothing runs, and a browser that rendered it anyway would show it in a sandbox. A route asks for it with
    /// <see cref="UseInertPolicy"/>; such an answer says its own caching (<see cref="Apply"/> leaves it).
    /// </summary>
    public const string InertPolicy = "default-src 'none'; sandbox";

    private const string InertKey = "frogpkg.inert-policy";

    /// <summary>Marks the answer as third-party text: <see cref="Apply"/> gives it <see cref="InertPolicy"/>.</summary>
    public static void UseInertPolicy(HttpContext context) => context.Items[InertKey] = true;

    /// <summary>A page's policy, framing only the run origin (runnable examples' frames), if there is one.</summary>
    public static string PagePolicyFor(string? runOrigin) =>
        runOrigin is null ? PagePolicy : PagePolicy.Replace("frame-src 'none'", $"frame-src {runOrigin}", StringComparison.Ordinal);

    /// <summary>
    /// The policy of the run host (RunOrigins): its own origin, so the frames can start their worker and use the HTTP
    /// cache; a sandbox still (no top navigation, popups, forms or dialogs); scripts, WebAssembly and requests to itself
    /// only (and to the archives' CDN when there is one); framed by the registry's pages only.
    /// </summary>
    public static string RunHostPolicy(string ancestors, string? archiveOrigin) =>
        "sandbox allow-scripts allow-same-origin; default-src 'none'; script-src 'self' 'wasm-unsafe-eval' blob:; " +
        $"worker-src 'self' blob:; connect-src 'self'{(archiveOrigin is null ? "" : " " + archiveOrigin)}; " +
        "style-src 'none'; font-src 'none'; img-src 'none'; " +
        $"frame-ancestors {ancestors}; base-uri 'none'; form-action 'none'; object-src 'none'";

    /// <summary>
    /// The policy of a runnable example's frame (/run/): a sandbox without <c>allow-same-origin</c>, so the frame has an
    /// opaque origin — no cookie, no storage, no access to the registry's pages, every request it makes cross-origin
    /// and anonymous. It may run the .NET runtime (wasm), and has no style of its own to load; it may fetch the
    /// registry's public files and nothing else, and only the registry may frame it.
    /// </summary>
    public const string RunFramePolicy =
        "sandbox allow-scripts; default-src 'none'; script-src 'self' 'wasm-unsafe-eval' blob:; worker-src 'self' blob:; " +
        "connect-src 'self'; style-src 'none'; font-src 'none'; img-src 'none'; " +
        "frame-ancestors 'self'; base-uri 'none'; form-action 'none'; object-src 'none'";

    public static void Apply(HttpContext context, RegistryOptions options)
    {
        IHeaderDictionary headers = context.Response.Headers;
        string path = context.Request.Path.Value ?? "";
        bool runHost = RunOrigins.IsRunHost(context, options);
        bool runFrame = runHost || path.StartsWith("/run/", StringComparison.Ordinal);
        headers.ContentSecurityPolicy = runHost
            ? RunHostPolicy(RunOrigins.Ancestors(context, options), options.ArchiveBase is { } cdn ? RunOrigins.Origin(cdn) : null)
            : runFrame ? RunFramePolicy
            : context.Items.ContainsKey(InertKey) ? InertPolicy : PagePolicyFor(RunOrigins.For(context, options));
        headers.XContentTypeOptions = "nosniff";
        if (!runHost)
            headers.XFrameOptions = runFrame ? "SAMEORIGIN" : "DENY";   // the run host is framed cross-origin: frame-ancestors says by whom
        if (runFrame)
        {
            // Fetched from the frame's opaque origin: public, anonymous (no credentials with '*').
            headers.AccessControlAllowOrigin = "*";
            headers["Cross-Origin-Resource-Policy"] = "cross-origin";
        }
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        if (context.Request.IsHttps)
            headers.StrictTransportSecurity = "max-age=63072000; includeSubDomains";
        if (!runFrame && !path.StartsWith("/v1/", StringComparison.Ordinal) && !path.StartsWith("/static/", StringComparison.Ordinal) &&
            !path.StartsWith("/docs/", StringComparison.Ordinal) && !path.StartsWith("/api/", StringComparison.Ordinal) &&
            !context.Items.ContainsKey(InertKey))
            headers.CacheControl = "no-store";   // an inert answer (a package's image, a skill's text) says its own caching
    }
}
