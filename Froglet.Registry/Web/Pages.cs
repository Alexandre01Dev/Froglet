using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Microsoft.AspNetCore.Http;

namespace Froglet.Registry.Web;

/// <summary>
/// The site, rendered on the server with no script (DESIGN-FROGPKG.md F2): every hole of every page is encoded by
/// <see cref="Html.Of"/>, publisher Markdown goes through <see cref="SafeMarkdown"/>, and every form is checked by
/// <see cref="WebAuth.CheckFormAsync"/> before it is read.
/// </summary>
public sealed class Pages(RegistryService registry, WebAuth auth, Limits limits)
{
    private Repository Store => registry.Repository;

    private bool Themed => registry.Options.ThemeDirectory is not null;

    private async Task<IResult> Show(HttpContext context, string title, Html body, string? query = null, int status = 200)
    {
        SessionInfo? session = await auth.CurrentAsync(context);
        string? csrf = session is null ? null : session.Csrf;
        return Results.Content(Layout.Page(title, body, session, Themed, query, csrf).ToString(), "text/html; charset=utf-8",
            statusCode: status);
    }

    public Task<IResult> NotFound(HttpContext context, string what) =>
        Show(context, "Not found", Html.Of($"<h1>Not found</h1><p>{what}</p>"), status: 404);

    public Task<IResult> Error(HttpContext context, int status, string message) =>
        Show(context, "Refused", Html.Of($"<h1>That did not work</h1>{Layout.Notice(message, error: true)}"), status: status);

    private string Ip(HttpContext context) => WebAuth.ClientAddress(context, registry.Options.TrustedProxy);

    // ───────────────────────────── home and search ─────────────────────────────

    public async Task<IResult> Home(HttpContext context)
    {
        CancellationToken c = context.RequestAborted;
        List<PackageSummary> recent = await Store.RecentAsync(12, c);
        List<PackageSummary> popular = await Store.PopularAsync(12, c);
        long count = await Store.PackageCountAsync(c);
        Html body = Html.Of($"""
            <section class="hero">
              <h1>The Froglet package registry</h1>
              <p class="lead">{FrogFormat.Count((int)Math.Min(count, int.MaxValue), "package", "packages")}, signed by their publishers,
              checked by <code>frog</code> before anything is installed. Nothing runs at install time.</p>
              <form action="/search" method="get" role="search"><input type="search" name="q" placeholder="Search packages" maxlength="200" aria-label="Search packages"> <button>Search</button></form>
            </section>
            <h2>Recently updated</h2>{Cards(recent)}
            <h2>Most downloaded</h2>{Cards(popular)}
            """);
        return await Show(context, "Froglet packages", body);
    }

    private static Html Cards(IReadOnlyList<PackageSummary> packages) => packages.Count == 0
        ? Html.Raw("<p class=\"muted\">No package yet.</p>")
        : Html.Of($"<ul class=\"cards\">{Html.Join(packages.Select(package => Html.Of($"""
            <li><a href="{SafeUrl.Path("packages", package.Name)}"><strong>{package.Name}</strong></a> <span class="muted">{package.Latest ?? ""}</span>
            <br>{package.Description ?? ""}<br><span class="muted">{package.Downloads} downloads · {Layout.Ago(package.UpdatedAt)}</span></li>
            """)))}</ul>");

    public async Task<IResult> Search(HttpContext context)
    {
        string query = context.Request.Query["q"].ToString();
        if (query.Length > 200)
            query = query[..200];
        List<PackageSummary> hits = await Store.SearchAsync(query, 50, context.RequestAborted);
        Html body = Html.Of($"<h1>Search: {query}</h1><p class=\"muted\">{FrogFormat.Count(hits.Count, "result", "results")}</p>{Cards(hits)}");
        return await Show(context, "Search " + query, body, query);
    }

    // ───────────────────────────── package page ─────────────────────────────

    public async Task<IResult> Package(HttpContext context, string name, string? version)
    {
        CancellationToken c = context.RequestAborted;
        if (!FletPackageMetadata.IsValidName(name) || (version is not null && !FletPackageMetadata.TryParseVersion(version, out _)))
            return await NotFound(context, "No such package.");
        PackageSummary? package = await Store.PackageAsync(name, c);
        List<VersionRecord> versions = await Store.VersionsAsync(name, c: c);
        if (package is null || versions.Count == 0)
            return await NotFound(context, $"There is no package '{name}'.");
        FrogPackageIndex index = new(name, versions.Select(v => v.Entry).ToArray());
        string shown = version ?? index.Latest!.Version;
        VersionRecord? record = versions.FirstOrDefault(v => v.Version == shown);
        if (record is null)
            return await NotFound(context, $"{name} has no version {version}.");
        int position = versions.IndexOf(record);
        VersionRecord? previous = position > 0 ? versions[position - 1] : null;
        List<string> owners = await Store.OwnersAsync(name, c: c);
        List<Dependent> dependents = await Store.DependentsAsync(name, 50, c);
        SessionInfo? session = await auth.CurrentAsync(context);
        bool isOwner = session is not null && owners.Contains(session.User.Name, StringComparer.Ordinal);
        FrogPublishedVersion entry = record.Entry;
        Html facts = await Facts(record, owners, c);

        Html body = Html.Of($"""
            <h1>{name} <span class="muted">{shown}</span>{Status(record, index)}</h1>
            <p class="lead">{entry.Description ?? ""}</p>
            <pre><code>frog add {name}{(version is null ? "" : "@" + shown)}</code></pre>
            <div class="grid">
              <article>
                {Changes(record, previous)}
                <section class="readme">{(record.Readme is null ? Html.Raw("<p class=\"muted\">No README.</p>") : SafeMarkdown.Render(record.Readme))}</section>
              </article>
              <aside>
                {facts}
                {Dependencies(entry)}
                {Dependents(dependents)}
                {Versions(name, versions, shown)}
                {(isOwner ? Html.Of($"<p><a href=\"{SafeUrl.Path("packages", name, "settings")}\">Owners and yanking</a></p>") : Html.Empty)}
              </aside>
            </div>
            """);
        return await Show(context, $"{name} {shown}", body);
    }

    private static Html Status(VersionRecord record, FrogPackageIndex index)
    {
        List<Html> badges = [];
        if (record.Yanked)
            badges.Add(Html.Raw("<span class=\"badge bad\" title=\"Ranges no longer pick it; locks that hold it still install it\">yanked</span>"));
        if (record.Entry.PublishedAt is { } at && DateTimeOffset.UtcNow - at < FrogCooldown.Default)
        {
            DateTimeOffset until = at + FrogCooldown.Default;
            badges.Add(Html.Of($"<span class=\"badge warn\" title=\"frog takes it through a range from {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC, or now with --allow-new or its exact version\">new: 24 h cooldown</span>"));
        }
        if (index.Latest?.Version == record.Version && !record.Yanked)
            badges.Add(Html.Raw("<span class=\"badge ok\">latest</span>"));
        if (record.Version.Contains('-'))
            badges.Add(Html.Raw("<span class=\"badge\">pre-release</span>"));
        return Html.Join(badges);
    }

    /// <summary>What a reader must see before trusting a new version: capabilities gained, dependencies changed.</summary>
    private static Html Changes(VersionRecord record, VersionRecord? previous)
    {
        IReadOnlyList<string> now = record.Entry.DeclaredCapabilities;
        IReadOnlyList<string> before = previous?.Entry.DeclaredCapabilities ?? [];
        List<Html> lines = [];
        foreach (string gained in now.Except(before))
            lines.Add(Html.Of($"<li class=\"diff-add\">asks for <code>{gained}</code>: {FletCapabilities.Describe(gained)}</li>"));
        foreach (string dropped in before.Except(now))
            lines.Add(Html.Of($"<li class=\"diff-del\">no longer asks for <code>{dropped}</code></li>"));
        IReadOnlyDictionary<string, string> deps = record.Entry.Dependencies;
        IReadOnlyDictionary<string, string> oldDeps = previous?.Entry.Dependencies ?? new Dictionary<string, string>();
        foreach ((string dependency, string range) in deps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oldDeps.TryGetValue(dependency, out string? oldRange))
                lines.Add(Html.Of($"<li>new dependency <code>{dependency} {range}</code></li>"));
            else if (oldRange != range)
                lines.Add(Html.Of($"<li>dependency <code>{dependency}</code>: {oldRange} → {range}</li>"));
        }
        foreach (string removed in oldDeps.Keys.Except(deps.Keys).Order(StringComparer.Ordinal))
            lines.Add(Html.Of($"<li class=\"diff-del\">dependency <code>{removed}</code> removed</li>"));
        if (previous is not null && previous.Publisher != record.Publisher && previous.Publisher is not null)
            lines.Add(Html.Of($"<li class=\"diff-add\">published by {record.Publisher ?? "?"}, the previous version by {previous.Publisher}</li>"));
        if (previous?.Entry.Signature?.KeyId is { } oldKey && record.Entry.Signature?.KeyId != oldKey)
            lines.Add(Html.Of($"<li class=\"diff-add\">signing key changed: {oldKey} → {record.Entry.Signature?.KeyId ?? "unsigned"}</li>"));
        string title = previous is null ? "First version" : $"Since {previous.Version}";
        return lines.Count == 0
            ? Html.Of($"<section class=\"panel\"><h2>{title}</h2><p class=\"muted\">No change in capabilities or dependencies.</p></section>")
            : Html.Of($"<section class=\"panel\"><h2>{title}</h2><ul>{Html.Join(lines)}</ul></section>");
    }

    private async Task<Html> Facts(VersionRecord record, IReadOnlyList<string> owners, CancellationToken c)
    {
        FrogPublishedVersion entry = record.Entry;
        Html signature = Html.Raw("<span class=\"badge warn\">unsigned</span>");
        if (entry.Signature is { } signed)
        {
            bool valid = FrogSignatures.Verify(signed, record.Package, record.Version, entry.Integrity);
            SigningKey? key = await Store.KeyAsync(signed.KeyId, c);
            User? signer = key is null ? null : await Store.UserByIdAsync(key.UserId, c);
            signature = Html.Of($"""
                <span class="badge {(valid ? "ok" : "bad")}">{(valid ? "signature valid" : "signature INVALID")}</span>
                <br><code>{signed.KeyId}</code>
                {(signer is null ? Html.Raw("<br><span class=\"badge bad\">key not registered</span>") : Html.Of($"<br>key of <a href=\"{SafeUrl.Path("users", signer.Name)}\">{signer.Name}</a>{(key!.RevokedAt is null ? Html.Empty : Html.Raw(" <span class=\"badge bad\">revoked</span>"))}"))}
                """);
        }
        User? publisher = record.Publisher is null ? null : await Store.UserAsync(record.Publisher, c);
        IEnumerable<Html> upstreams = (entry.Upstream ?? []).Select(upstream => SafeUrl.External(upstream.Url) is { } url
            ? Html.Of($"<a href=\"{url}\" rel=\"nofollow noopener noreferrer\">{upstream.Url}</a> {upstream.Version}<br>")
            : Html.Of($"{upstream.Url} {upstream.Version}<br>"));
        return Html.Of($"""
            <dl class="facts">
              <dt>Publisher</dt><dd>{(publisher is null ? Html.Encode(record.Publisher ?? "—") : Html.Of($"<a href=\"{SafeUrl.Path("users", publisher.Name)}\">{publisher.Name}</a>{(publisher.IsVerified ? Html.Raw(" <span class=\"badge ok\" title=\"Identity checked by the registry\">verified</span>") : Html.Empty)}"))}</dd>
              <dt>Published</dt><dd>{Layout.Date(record.PublishedAt)}</dd>
              <dt>Owners</dt><dd>{Html.Join(owners.Select(owner => Html.Of($"<a href=\"{SafeUrl.Path("users", owner)}\">{owner}</a> ")))}</dd>
              <dt>Licence</dt><dd>{entry.License ?? "—"}</dd>
              <dt>Upstream</dt><dd>{(entry.Upstream is { Count: > 0 } ? Html.Join(upstreams) : Html.Raw("—"))}</dd>
              <dt>Capabilities</dt><dd>{(entry.DeclaredCapabilities.Count == 0 ? Html.Raw("none: computation only") : Html.Join(entry.DeclaredCapabilities.Select(cap => Html.Of($"<code title=\"{FletCapabilities.Describe(cap)}\">{cap}</code> "))))}</dd>
              <dt>Froglet</dt><dd>{entry.Froglet ?? "any"}</dd>
              <dt>Size</dt><dd>{FrogFormat.Bytes(entry.Size)}</dd>
              <dt>SHA-256</dt><dd><code>{entry.Integrity}</code></dd>
              <dt>Signature</dt><dd>{signature}</dd>
              <dt>Docs</dt><dd>{(record.DocStatus is "pending" ? Html.Raw("being built") : record.DocStatus is "failed" ? Html.Raw("failed to build") : Html.Of($"<a href=\"{SafeUrl.Path("docs", record.Package, record.Version)}/\">read</a> · <a href=\"{SafeUrl.Path("docs", record.Package, record.Version, "index.md")}\">.md</a> · <a href=\"{SafeUrl.Path("docs", record.Package, "llms.txt")}\">llms.txt</a>"))}</dd>
              <dt>Keywords</dt><dd>{string.Join(", ", entry.Keywords ?? [])}</dd>
              <dt>Downloads</dt><dd>{record.Downloads}</dd>
            </dl>
            """);
    }

    private static Html Dependencies(FrogPublishedVersion entry) =>
        Html.Of($"<h2>Dependencies</h2>{(entry.Dependencies.Count == 0 ? Html.Raw("<p class=\"muted\">None.</p>") : Html.Of($"<ul>{Html.Join(entry.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Html.Of($"<li><a href=\"{SafeUrl.Path("packages", pair.Key)}\">{pair.Key}</a> <code>{pair.Value}</code></li>")))}</ul>"))}");

    private static Html Dependents(IReadOnlyList<Dependent> dependents) =>
        Html.Of($"<h2>Dependents</h2>{(dependents.Count == 0 ? Html.Raw("<p class=\"muted\">None yet.</p>") : Html.Of($"<ul>{Html.Join(dependents.Select(d => Html.Of($"<li><a href=\"{SafeUrl.Path("packages", d.Package, d.Version)}\">{d.Package}</a> <span class=\"muted\">{d.Version} needs {d.Range}</span></li>")))}</ul>"))}");

    private static Html Versions(string name, IReadOnlyList<VersionRecord> versions, string shown) =>
        Html.Of($"<h2>Versions</h2><table><tbody>{Html.Join(versions.AsEnumerable().Reverse().Take(100).Select(v => Html.Of($"""
            <tr><td>{(v.Version == shown ? Html.Of($"<strong>{v.Version}</strong>") : Html.Of($"<a href=\"{SafeUrl.Path("packages", name, v.Version)}\">{v.Version}</a>"))}{(v.Yanked ? Html.Raw(" <span class=\"badge bad\">yanked</span>") : Html.Empty)}</td><td class="muted">{Layout.Date(v.PublishedAt)}</td></tr>
            """)))}</tbody></table>");

    // ───────────────────────────── publisher page ─────────────────────────────

    public async Task<IResult> Publisher(HttpContext context, string name)
    {
        CancellationToken c = context.RequestAborted;
        if (!FrogRegistryTokens.IsValidOwner(name) || await Store.UserAsync(name, c) is not { Disabled: false } user)
            return await NotFound(context, $"There is no publisher '{name}'.");
        List<PackageSummary> packages = await Store.PackagesOfAsync(user.Id, c);
        List<SigningKey> keys = await Store.KeysAsync(user.Id, c);
        Html body = Html.Of($"""
            <h1>{user.Name}{(user.IsVerified ? Html.Raw(" <span class=\"badge ok\">verified publisher</span>") : Html.Empty)}</h1>
            <p class="muted">Publishing since {Layout.Date(user.CreatedAt)}{(user.IsVerified ? Html.Of($" · verified on {Layout.Date(user.VerifiedAt!.Value)}") : Html.Empty)}</p>
            <h2>Signing keys</h2>
            {(keys.Count == 0 ? Html.Raw("<p class=\"muted\">No key: this publisher's packages are unsigned.</p>") : Html.Of($"<table><thead><tr><th>Key</th><th>Label</th><th>Since</th><th></th></tr></thead><tbody>{Html.Join(keys.Select(key => Html.Of($"<tr><td><code>{key.KeyId}</code></td><td>{key.Label ?? ""}</td><td>{Layout.Date(key.CreatedAt)}</td><td>{(key.RevokedAt is null ? Html.Raw("<span class=\"badge ok\">active</span>") : Html.Of($"<span class=\"badge bad\">revoked {Layout.Date(key.RevokedAt.Value)}</span>"))}</td></tr>")))}</tbody></table>"))}
            <h2>Packages</h2>{Cards(packages)}
            """);
        return await Show(context, user.Name, body);
    }

    // ───────────────────────────── sign in, register, sign out ─────────────────────────────

    public async Task<IResult> LoginForm(HttpContext context, string? message = null, int status = 200)
    {
        string token = await auth.FormTokenAsync(context);
        Html body = Html.Of($"""
            <h1>Sign in</h1>{Layout.Notice(message, error: message is not null)}
            <form class="stack" method="post" action="/login">{Layout.Csrf(token)}
              <label>Account <input name="name" autocomplete="username" required maxlength="64"></label>
              <label>Password <input name="password" type="password" autocomplete="current-password" required maxlength="1024"></label>
              <button type="submit">Sign in</button>
            </form>
            <p class="muted">{(registry.Options.OpenRegistration ? Html.Raw("No account? <a href=\"/register\">Create one</a>.") : Html.Raw("Accounts are created by invitation for now."))}</p>
            """);
        return await Show(context, "Sign in", body, status: status);
    }

    public async Task<IResult> Login(HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site. Reload the page and try again.");
        string ip = Ip(context);
        string name = form["name"].ToString().Trim().ToLowerInvariant();
        string password = form["password"].ToString();
        if (!limits.Login.TryAcquire(ip, out _) ||
            !await Store.CountAttemptAsync("login:" + name, registry.Options.LoginPerAccountPerHour, TimeSpan.FromHours(1), context.RequestAborted))
        {
            await Store.AuditAsync(null, "login-throttled", name, null, ip, context.RequestAborted);
            return await LoginForm(context, "Too many attempts. Wait a while before trying again.", 429);
        }
        User? user = FrogRegistryTokens.IsValidOwner(name) ? await Store.UserAsync(name, context.RequestAborted) : null;
        // The same work whether the account exists or not, so timing says nothing about which names exist.
        bool valid = Passwords.Verify(password, user?.PasswordHash ?? Passwords.Decoy.Value) && user is { Disabled: false };
        if (!valid)
        {
            await Store.AuditAsync(null, "login-failed", name, null, ip, context.RequestAborted);
            return await LoginForm(context, "Wrong account or password.", 401);
        }
        await auth.SignInAsync(context, user!);
        await Store.AuditAsync(user!.Name, "login", user.Name, null, ip, context.RequestAborted);
        return Results.Redirect("/account", permanent: false);
    }

    public async Task<IResult> Logout(HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site.");
        await auth.SignOutAsync(context);
        return Results.Redirect("/", permanent: false);
    }

    public async Task<IResult> RegisterForm(HttpContext context, string? message = null, int status = 200)
    {
        if (!registry.Options.OpenRegistration)
            return await Show(context, "Register", Html.Raw("<h1>By invitation</h1><p>Accounts are created by the registry's administrators for now.</p>"), status: 404);
        string token = await auth.FormTokenAsync(context);
        Html body = Html.Of($"""
            <h1>Create an account</h1>{Layout.Notice(message, error: message is not null)}
            <form class="stack" method="post" action="/register">{Layout.Csrf(token)}
              <label>Account name <input name="name" required maxlength="64" pattern="[a-z][a-z0-9_.\-]*" autocomplete="username"></label>
              <label>Password (12 characters or more) <input name="password" type="password" required minlength="12" maxlength="1024" autocomplete="new-password"></label>
              <button type="submit">Create</button>
            </form>
            """);
        return await Show(context, "Register", body, status: status);
    }

    public async Task<IResult> Register(HttpContext context)
    {
        if (!registry.Options.OpenRegistration)
            return await NotFound(context, "Registration is closed.");
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return await Error(context, 403, "This form expired or came from another site.");
        if (!limits.AccountWrites.TryAcquire(Ip(context), out _))
            return await RegisterForm(context, "Too many attempts. Wait a minute.", 429);
        string name = form["name"].ToString().Trim();
        string password = form["password"].ToString();
        if (!FrogRegistryTokens.IsValidOwner(name) || registry.Options.ReservedNames.Contains(name, StringComparer.Ordinal))
            return await RegisterForm(context, "Use lowercase letters, digits, '_', '-' and '.', starting with a letter (not a reserved name).", 400);
        if (Passwords.Weakness(password, name) is { } weakness)
            return await RegisterForm(context, weakness, 400);
        if (await Store.UserAsync(name, context.RequestAborted) is not null)
            return await RegisterForm(context, "That name is taken.", 409);
        long id = await Store.CreateUserAsync(name, Passwords.Hash(password), isAdmin: false, context.RequestAborted);
        await Store.AuditAsync(name, "register", name, null, Ip(context), context.RequestAborted);
        await auth.SignInAsync(context, (await Store.UserByIdAsync(id, context.RequestAborted))!);
        return Results.Redirect("/account", permanent: false);
    }

    // ───────────────────────────── account ─────────────────────────────

    private async Task<SessionInfo?> RequireSession(HttpContext context) => await auth.CurrentAsync(context);

    public async Task<IResult> Account(HttpContext context, string? message = null, bool error = false, Html? extra = null, int status = 200)
    {
        if (await RequireSession(context) is not { } session)
            return Results.Redirect("/login", permanent: false);
        CancellationToken c = context.RequestAborted;
        User user = session.User;
        List<ApiToken> tokens = await Store.TokensAsync(user.Id, c);
        List<SigningKey> keys = await Store.KeysAsync(user.Id, c);
        long now = RegistryDb.Now();
        Html body = Html.Of($"""
            <h1>Account <span class="muted">{user.Name}</span></h1>
            {Layout.Notice(message, error)}{extra ?? Html.Empty}
            <section class="panel"><h2>API tokens</h2>
              <p class="muted">For <code>frog publish</code>, <code>frog yank</code> and <code>frog key register</code>. A token is shown once; the registry keeps only its SHA-256.</p>
              <table><thead><tr><th>Name</th><th>Scopes</th><th>Packages</th><th>Expires</th><th>Last used</th><th></th></tr></thead><tbody>
              {Html.Join(tokens.Select(token => Html.Of($"""
                <tr><td>{token.Label}</td><td>{Secrets.FormatScopes(token.Scopes)}</td><td>{(token.Packages is null ? "all of yours" : string.Join(", ", token.Packages))}</td>
                <td>{(token.ExpiresAt is { } e ? Layout.Date(e) : "never")}</td><td>{(token.LastUsedAt is { } u ? Layout.Ago(u) : "never")}</td>
                <td>{(token.IsActive(now) ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"/account/tokens/revoke\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"id\" value=\"{token.Id}\"><button>Revoke</button></form>") : Html.Raw("<span class=\"badge bad\">inactive</span>"))}</td></tr>
                """)))}
              </tbody></table>
              <form class="stack" method="post" action="/account/tokens">{Layout.Csrf(session.Csrf)}
                <label>Name <input name="label" required maxlength="80" placeholder="ci-publish"></label>
                <fieldset><legend>Scopes</legend>
                  <label><input type="checkbox" name="scope" value="publish" checked> publish</label>
                  <label><input type="checkbox" name="scope" value="yank"> yank</label>
                  <label><input type="checkbox" name="scope" value="keys"> keys</label>
                </fieldset>
                <label>Only these packages (space-separated, empty for all of yours) <input name="packages" maxlength="2000"></label>
                <label>Lifetime <select name="days"><option value="30">30 days</option><option value="90" selected>90 days</option><option value="365">1 year</option></select></label>
                <button type="submit">Create a token</button>
              </form>
            </section>
            <section class="panel"><h2>Signing keys</h2>
              <p class="muted">Once you have a key, the registry refuses your unsigned publishes: a stolen token alone publishes nothing. <code>frog key generate</code> makes one; paste its public key here, or run <code>frog key register</code>.</p>
              <table><tbody>{Html.Join(keys.Select(key => Html.Of($"""
                <tr><td><code>{key.KeyId}</code></td><td>{key.Label ?? ""}</td><td>{Layout.Date(key.CreatedAt)}</td>
                <td>{(key.RevokedAt is null ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"/account/keys/revoke\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"key\" value=\"{key.KeyId}\"><button>Revoke</button></form>") : Html.Raw("<span class=\"badge bad\">revoked</span>"))}</td></tr>
                """)))}</tbody></table>
              <form class="stack" method="post" action="/account/keys">{Layout.Csrf(session.Csrf)}
                <label>Public key (base64) <input name="key" required maxlength="100"></label>
                <label>Label <input name="label" maxlength="80" placeholder="laptop"></label>
                <button type="submit">Add the key</button>
              </form>
            </section>
            <section class="panel"><h2>Password</h2>
              <form class="stack" method="post" action="/account/password">{Layout.Csrf(session.Csrf)}
                <label>Current password <input name="current" type="password" required autocomplete="current-password" maxlength="1024"></label>
                <label>New password <input name="password" type="password" required minlength="12" autocomplete="new-password" maxlength="1024"></label>
                <button type="submit">Change it</button>
              </form>
            </section>
            """);
        return await Show(context, "Account", body, status: status);
    }

    /// <summary>Reads a signed-in form, or says why not: the shared preamble of every account action.</summary>
    private async Task<(SessionInfo? Session, IFormCollection? Form, IResult? Refusal)> AccountForm(HttpContext context)
    {
        if (await RequireSession(context) is not { } session)
            return (null, null, Results.Redirect("/login", permanent: false));
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (!await auth.CheckFormAsync(context, form["_csrf"]))
            return (session, null, await Error(context, 403, "This form expired or came from another site. Reload the page and try again."));
        if (!limits.AccountWrites.TryAcquire(session.User.Name, out _))
            return (session, null, await Error(context, 429, "Too many changes in a minute. Wait a little."));
        return (session, form, null);
    }

    public async Task<IResult> CreateToken(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        TokenScopes scopes;
        try
        {
            scopes = Secrets.ParseScopes(string.Join(',', form!["scope"].ToArray()));
        }
        catch (FormatException exception)
        {
            return await Account(context, exception.Message, error: true, status: 400);
        }
        string[] packages = form["packages"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int days = int.TryParse(form["days"], out int parsed) ? parsed : 90;
        try
        {
            (string token, _) = await registry.CreateTokenAsync(session!.User, form["label"].ToString(), scopes,
                packages.Length == 0 ? null : packages, TimeSpan.FromDays(days), Ip(context), context.RequestAborted);
            return await Account(context, "Token created. Copy it now: it will not be shown again.",
                extra: Html.Of($"<pre class=\"panel\"><code>{token}</code></pre>"));
        }
        catch (RegistryException exception)
        {
            return await Account(context, exception.Message, error: true, status: exception.Status);
        }
    }

    public async Task<IResult> RevokeToken(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        if (!long.TryParse(form!["id"], out long id) || await Store.RevokeTokenAsync(session!.User.Id, id, context.RequestAborted) == 0)
            return await Account(context, "No such active token.", error: true, status: 404);
        await Store.AuditAsync(session.User.Name, "token-revoke", session.User.Name, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Ip(context), context.RequestAborted);
        return await Account(context, "Token revoked.");
    }

    public async Task<IResult> AddKey(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        try
        {
            string keyId = await registry.AddKeyAsync(session!.User, form!["key"].ToString(), NullIfEmpty(form["label"].ToString()), Ip(context),
                context.RequestAborted);
            return await Account(context, $"Key {keyId} added. Your publishes must now be signed.");
        }
        catch (RegistryException exception)
        {
            return await Account(context, exception.Message, error: true, status: exception.Status);
        }
    }

    public async Task<IResult> RevokeKey(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        string keyId = form!["key"].ToString();
        if (await Store.RevokeKeyAsync(session!.User.Id, keyId, context.RequestAborted) == 0)
            return await Account(context, "No such active key.", error: true, status: 404);
        await Store.AuditAsync(session.User.Name, "key-revoke", session.User.Name, keyId, Ip(context), context.RequestAborted);
        return await Account(context, $"Key {keyId} revoked.");
    }

    public async Task<IResult> ChangePassword(HttpContext context)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        User user = session!.User;
        if (!Passwords.Verify(form!["current"].ToString(), user.PasswordHash))
            return await Account(context, "The current password is wrong.", error: true, status: 403);
        if (Passwords.Weakness(form["password"].ToString(), user.Name) is { } weakness)
            return await Account(context, weakness, error: true, status: 400);
        await Store.SetPasswordAsync(user.Id, Passwords.Hash(form["password"].ToString()), context.RequestAborted);
        await Store.AuditAsync(user.Name, "password", user.Name, null, Ip(context), context.RequestAborted);
        // Every session ended with the change, this one included: sign in again.
        await auth.SignOutAsync(context);
        return Results.Redirect("/login", permanent: false);
    }

    // ───────────────────────────── package settings ─────────────────────────────

    public async Task<IResult> Settings(HttpContext context, string name, string? message = null, bool error = false, int status = 200)
    {
        if (await RequireSession(context) is not { } session)
            return Results.Redirect("/login", permanent: false);
        CancellationToken c = context.RequestAborted;
        if (!FletPackageMetadata.IsValidName(name))
            return await NotFound(context, "No such package.");
        List<string> owners = await Store.OwnersAsync(name, primary: true, c);
        if (!owners.Contains(session.User.Name, StringComparer.Ordinal))
            return await Error(context, 403, $"Only the owners of '{name}' manage it.");
        List<VersionRecord> versions = await Store.VersionsAsync(name, primary: true, c);
        Html body = Html.Of($"""
            <h1>{name} <span class="muted">settings</span></h1>{Layout.Notice(message, error)}
            <section class="panel"><h2>Owners</h2><ul>{Html.Join(owners.Select(owner => Html.Of($"""
              <li>{owner} {(owners.Count > 1 ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"{SafeUrl.Path("packages", name, "settings", "owners", "remove")}\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"user\" value=\"{owner}\"><button>Remove</button></form>") : Html.Empty)}</li>
              """)))}</ul>
              <form class="stack" method="post" action="{SafeUrl.Path("packages", name, "settings", "owners", "add")}">{Layout.Csrf(session.Csrf)}
                <label>Add an owner (account name) <input name="user" required maxlength="64"></label><button>Add</button></form>
            </section>
            <section class="panel"><h2>Yank</h2><p class="muted">A yanked version is no longer picked by a range; projects whose lock holds it still install it.</p>
              <table><tbody>{Html.Join(versions.AsEnumerable().Reverse().Select(v => Html.Of($"""
                <tr><td>{v.Version}</td><td>{(v.Yanked ? Html.Raw("<span class=\"badge bad\">yanked</span>") : Html.Empty)}</td><td>
                <form class="inline" method="post" action="{SafeUrl.Path("packages", name, "settings", v.Yanked ? "unyank" : "yank")}">{Layout.Csrf(session.Csrf)}<input type="hidden" name="version" value="{v.Version}"><button>{(v.Yanked ? "Restore" : "Yank")}</button></form></td></tr>
                """)))}</tbody></table>
            </section>
            """);
        return await Show(context, name + " settings", body, status: status);
    }

    public async Task<IResult> SettingsAction(HttpContext context, string name, string action)
    {
        (SessionInfo? session, IFormCollection? form, IResult? refusal) = await AccountForm(context);
        if (refusal is not null)
            return refusal;
        CancellationToken c = context.RequestAborted;
        Caller caller = new(session!.User, null);
        try
        {
            switch (action)
            {
                case "yank" or "unyank":
                    string version = form!["version"].ToString();
                    await registry.YankAsync(caller, name, version, action == "yank", Ip(context), c);
                    return await Settings(context, name, $"{name} {version} {(action == "yank" ? "yanked" : "restored")}.");
                case "owners/add":
                    await registry.RequireOwnerAsync(session.User, name, c);
                    if (await Store.UserAsync(form!["user"].ToString().Trim(), c) is not { } added)
                        return await Settings(context, name, "No such account.", error: true, status: 404);
                    await Store.AddOwnerAsync(name, added.Id, session.User.Id, Ip(context), c);
                    return await Settings(context, name, $"{added.Name} now owns {name}.");
                case "owners/remove":
                    await registry.RequireOwnerAsync(session.User, name, c);
                    if (await Store.UserAsync(form!["user"].ToString(), c) is not { } removed ||
                        !await Store.RemoveOwnerAsync(name, removed.Id, session.User.Id, Ip(context), c))
                        return await Settings(context, name, "That owner cannot be removed (a package keeps at least one).", error: true, status: 400);
                    return await Settings(context, name, $"{removed.Name} no longer owns {name}.");
                default:
                    return await NotFound(context, "No such action.");
            }
        }
        catch (RegistryException exception)
        {
            return await Error(context, exception.Status, exception.Message);
        }
    }

    // ───────────────────────────── docs ─────────────────────────────

    /// <summary>A docs page of a version, inside the site's frame, with the version's navigation beside it.</summary>
    public async Task<IResult> DocsPage(HttpContext context, string name, string version, string title, Html navigation, Html body) =>
        await Show(context, $"{title} · {name} {version} docs", Html.Of($"""
            <p class="muted"><a href="{SafeUrl.Path("packages", name, version)}">← {name} {version}</a> · <a href="{SafeUrl.Path("docs", name, "versions.html")}">other versions</a></p>
            <div class="docs"><aside>{navigation}</aside><article class="doc">{body}</article></div>
            """));

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
