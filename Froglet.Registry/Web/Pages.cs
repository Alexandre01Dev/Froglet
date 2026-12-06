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
public sealed partial class Pages(RegistryService registry, WebAuth auth, Limits limits)
{
    private Repository Store => registry.Repository;

    private bool Themed => registry.Options.ThemeDirectory is not null;

    private async Task<IResult> Show(HttpContext context, string title, Html body, string? query = null, int status = 200)
    {
        SessionInfo? session = await auth.CurrentAsync(context);
        string? csrf = session is null ? null : session.Csrf;
        RunPage? run = registry.Run is { } host && RunOrigins.For(context, registry.Options) is { } frames &&
                       body.ToString().Contains("data-froglet-run", StringComparison.Ordinal)
            ? new RunPage(host, frames + host.Base)
            : null;
        return Results.Content(Layout.Page(title, body, session, Themed, query, csrf, run).ToString(), "text/html; charset=utf-8",
            statusCode: status);
    }

    public Task<IResult> NotFound(HttpContext context, string what) =>
        Show(context, "Not found", Html.Of($"<div class=\"auth\">{Layout.Empty("Not found", what)}<p><a class=\"btn\" href=\"/\">Back to the registry</a></p></div>"), status: 404);

    public Task<IResult> Error(HttpContext context, int status, string message) =>
        Show(context, "Refused", Html.Of($"<div class=\"auth\"><h1>That did not work</h1>{Layout.Notice(message, error: true)}</div>"), status: status);

    private string Ip(HttpContext context) => WebAuth.ClientAddress(context, registry.Options.TrustedProxy);

    // ───────────────────────────── home and search ─────────────────────────────

    public async Task<IResult> Home(HttpContext context)
    {
        CancellationToken c = context.RequestAborted;
        List<PackageSummary> recent = await Store.RecentAsync(9, c);
        List<PackageSummary> popular = await Store.PopularAsync(9, c);
        long packages = await Store.PackageCountAsync(c);
        long versions = await Store.VersionCountAsync(c);
        long downloads = await Store.DownloadTotalAsync(c);
        Html body = Html.Of($"""
            <section class="hero">
              <h1>Packages for Froglet</h1>
              <p class="lead">Libraries signed by their publishers and checked by <code>frog</code> before anything is installed. Nothing runs at install time.</p>
              <form action="/search" method="get" role="search">{Icons.Search}<label class="sr-only" for="hero-search">Search packages</label><input id="hero-search" type="search" name="q" placeholder="Search packages by name, keyword or description" maxlength="200"></form>
              {Layout.Install("frog add <package>")}
              <dl class="stats">
                <div><dt>Packages</dt><dd>{Layout.Count(packages)}</dd></div>
                <div><dt>Versions</dt><dd>{Layout.Count(versions)}</dd></div>
                <div><dt>Downloads</dt><dd>{Layout.Count(downloads)}</dd></div>
              </dl>
            </section>
            <h2 class="section-title">Recently updated</h2>{Cards(recent)}
            <h2 class="section-title">Most downloaded</h2>{Cards(popular)}
            """);
        return await Show(context, "Froglet packages", body);
    }

    private static Html Cards(IReadOnlyList<PackageSummary> packages) => packages.Count == 0
        ? Layout.Empty("No package yet", "Publish the first one with frog publish.")
        : Html.Of($"<ul class=\"cards\">{Html.Join(packages.Select(package => Html.Of($"""
            <li><a class="card" href="{SafeUrl.Path("packages", package.Name)}">
              <div class="card-title"><span class="name">{package.Name}</span><span class="pill">{package.Latest ?? ""}</span></div>
              <p class="desc">{package.Description ?? "No description."}</p>
              <div class="meta"><span>{Icons.Download}{Layout.Count(package.Downloads)}</span><span>{Icons.Clock}{Layout.Ago(package.UpdatedAt)}</span></div>
            </a></li>
            """)))}</ul>");

    public async Task<IResult> Search(HttpContext context)
    {
        string query = context.Request.Query["q"].ToString();
        if (query.Length > 200)
            query = query[..200];
        List<PackageSummary> hits = await Store.SearchAsync(query, 50, context.RequestAborted);
        Html body = Html.Of($"""
            <h1>Results for “{query}”</h1>
            <p class="muted">{FrogFormat.Count(hits.Count, "package", "packages")}</p>
            {(hits.Count == 0 ? Layout.Empty("Nothing matches", "Try a shorter word, a keyword, or part of a description.") : Cards(hits))}
            """);
        return await Show(context, "Search " + query, body, query);
    }

    // ───────────────────────────── package page ─────────────────────────────

    private static readonly string[] Tabs = ["readme", "code", "versions", "dependencies", "dependents"];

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
        string tab = context.Request.Query["tab"].ToString() is var asked && Tabs.Contains(asked) ? asked : "readme";
        int position = versions.IndexOf(record);
        VersionRecord? previous = position > 0 ? versions[position - 1] : null;
        List<string> owners = await Store.OwnersAsync(name, c: c);
        List<Dependent> dependents = await Store.DependentsAsync(name, 50, c);
        SessionInfo? session = await auth.CurrentAsync(context);
        bool isOwner = session is not null && owners.Contains(session.User.Name, StringComparer.Ordinal);
        FrogPublishedVersion entry = record.Entry;
        Html meta = await MetaCard(record, package, owners, c);
        RunnableClosure closure = await registry.RunnableAsync(name, shown, c);
        MarkdownLinks readmeLinks = new(null, null, null, null)
        {
            Runnable = new RunnableExample(name, shown, closure.Runnable, closure.Reason),
        };
        string self = version is null ? SafeUrl.Path("packages", name) : SafeUrl.Path("packages", name, shown);

        // The version's files, read from its published archive (the bytes frog install checks).
        IReadOnlyList<(string Path, long Size)> files = await FilesAsync(entry, c);
        Html content = tab switch
        {
            "code" => await CodeAsync(self, entry, files, context.Request.Query["file"].ToString(), c),
            "versions" => Versions(name, versions, shown),
            "dependencies" => Dependencies(entry),
            "dependents" => Dependents(dependents),
            _ => Html.Of($"{Changes(record, previous)}<article class=\"prose\">{(record.Readme is null ? Layout.Empty("No README", "This version ships no README. Its API reference is in the docs.") : SafeMarkdown.Render(record.Readme, readmeLinks))}</article>"),
        };
        Html body = Html.Of($"""
            <div class="pkg-header">
              <h1>{name}</h1>
              <details class="menu"><summary class="btn btn-sm">{Icons.Tag}{shown}{Icons.Chevron}</summary>
                <ul>{Html.Join(versions.AsEnumerable().Reverse().Take(50).Select(v => Html.Of($"<li><a href=\"{SafeUrl.Path("packages", name, v.Version)}\"><span>{v.Version}</span>{(v.Yanked ? Html.Raw("<span class=\"pill pill-yanked\">yanked</span>") : Html.Empty)}</a></li>")))}</ul>
              </details>
              {Status(record, index)}
            </div>
            <p class="pkg-lead">{entry.Description ?? ""}</p>
            {Layout.Install("frog add " + name + (version is null ? "" : "@" + shown))}
            {(record.Yanked ? Html.Of($"<p class=\"notice notice-yanked\">{Icons.Alert}<span>{shown} is yanked: <code>frog add</code> and version ranges no longer pick it; projects whose lock holds it still install it.</span></p>") : Html.Empty)}
            <nav class="tabs" aria-label="Package">
              {TabLink(self, "readme", tab, Icons.Book, "Readme", null)}
              {TabLink(self, "code", tab, Icons.Package, "Code", files.Count)}
              {TabLink(self, "versions", tab, Icons.Tag, "Versions", versions.Count)}
              {TabLink(self, "dependencies", tab, Icons.Package, "Dependencies", entry.Dependencies.Count)}
              {TabLink(self, "dependents", tab, Icons.Link, "Dependents", dependents.Count)}
              <a href="{SafeUrl.Path("docs", name, shown)}/">{Icons.Book}Docs</a>
              {(isOwner ? Html.Of($"<a href=\"{SafeUrl.Path("packages", name, "settings")}\">Settings</a>") : Html.Empty)}
            </nav>
            <div class="pkg-layout"><div>{content}</div><aside>{meta}</aside></div>
            """);
        return await Show(context, $"{name} {shown}", body);
    }

    // ───────────────────────────── code tab ─────────────────────────────

    /// <summary>A file shown in the Code tab is cut past this size (a link to the archive says where the rest is).</summary>
    internal const int MaxShownFileBytes = 256 * 1024;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".flet", ".fleti", ".fletproj", FletProjectManifest.FileExtension, ".md", ".txt", ".json", ".toml", ".yml", ".yaml", ".lock", ".c", ".h", ".rs", ".cs", ".js", ".css", ".html", ".svg",
    };

    /// <summary>The files of a version's archive and their sizes, or none when the archive cannot be read.</summary>
    private async Task<IReadOnlyList<(string Path, long Size)>> FilesAsync(FrogPublishedVersion entry, CancellationToken c)
    {
        if (entry.Integrity is null || await registry.Blobs.GetAsync(RegistryService.ArchiveKey(entry.Integrity), c) is not { } archive)
            return [];
        try
        {
            using System.IO.Compression.ZipArchive zip = new(new MemoryStream(archive), System.IO.Compression.ZipArchiveMode.Read);
            HashSet<string> valid = new(FrogArchive.ListEntries(archive), StringComparer.Ordinal);
            return zip.Entries.Where(item => valid.Contains(item.FullName)).Select(item => (item.FullName, item.Length))
                .OrderBy(item => item.FullName.Count(ch => ch == '/')).ThenBy(item => item.FullName, StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is FrogPackageException or InvalidDataException)
        {
            return [];
        }
    }

    /// <summary>
    /// The Code tab: the version's files, and one of them shown (Froglet coloured by the compiler's lexer, the rest as
    /// text), with line numbers. The file asked for must be one of the archive's entries, by its exact name.
    /// </summary>
    private async Task<Html> CodeAsync(string self, FrogPublishedVersion entry, IReadOnlyList<(string Path, long Size)> files, string asked, CancellationToken c)
    {
        if (files.Count == 0)
            return Layout.Empty("No file to show", "The archive of this version could not be read.");
        string? chosen = files.Any(file => file.Path == asked) ? asked
            : files.Select(file => file.Path).FirstOrDefault(path => path.EndsWith(".flet", StringComparison.Ordinal) && !path.Contains('/'))
              ?? files[0].Path;
        Html list = Html.Of($"<ul class=\"code-files\">{Html.Join(files.Select(file => Html.Of(
            $"<li><a href=\"{self}?tab=code&amp;file={Uri.EscapeDataString(file.Path)}\"{(file.Path == chosen ? Html.Raw(" aria-current=\"page\"") : Html.Empty)}><span class=\"mono\">{file.Path}</span><span class=\"muted\">{Layout.Bytes(file.Size)}</span></a></li>")))}</ul>");
        Html shown;
        long size = files.First(file => file.Path == chosen).Size;
        if (!TextExtensions.Contains(Path.GetExtension(chosen)) && Path.GetFileName(chosen) is not ("LICENSE" or "README" or "NOTICE"))
        {
            shown = Layout.Empty("Not shown", "This file is not text; it is in the archive.");
        }
        else
        {
            byte[] archive = (await registry.Blobs.GetAsync(RegistryService.ArchiveKey(entry.Integrity!), c))!;
            IReadOnlyDictionary<string, string> text = FrogArchive.ReadTextEntries(archive, path => path == chosen,
                _ => Math.Max(size, 1), Math.Max(size, 1));
            string content = text.TryGetValue(chosen, out string? read) ? read : "";
            bool cut = content.Length > MaxShownFileBytes;
            if (cut)
                content = content[..MaxShownFileBytes];
            int lines = content.Split('\n').Length - (content.EndsWith('\n') ? 1 : 0);
            Html code = chosen.EndsWith(".flet", StringComparison.Ordinal) || chosen.EndsWith(".fleti", StringComparison.Ordinal)
                ? Html.Of($"<code class=\"language-froglet\">{FrogletHighlighter.Highlight(content)}</code>")
                : Html.Of($"<code>{content}</code>");
            // Digits and newlines only: written as they are (the encoder would turn each newline into &#xA;).
            string numbers = string.Join('\n', Enumerable.Range(1, Math.Max(1, lines)));
            shown = Html.Of($"""
                <div class="code-head"><span class="mono">{chosen}</span><span class="muted">{lines} lines · {Layout.Bytes(size)}</span></div>
                <div class="code-file"><pre class="code-gutter" aria-hidden="true">{Html.Raw(numbers)}</pre><pre class="code-text">{code}</pre></div>
                {(cut ? Html.Of($"<p class=\"muted\">Cut after {Layout.Bytes(MaxShownFileBytes)}: the whole file is in the archive.</p>") : Html.Empty)}
                """);
        }
        return Html.Of($"<div class=\"code-tab\"><nav aria-label=\"Files\">{list}</nav><div>{shown}</div></div>");
    }

    private static Html TabLink(string self, string tab, string current, Html icon, string label, int? count) =>
        Html.Of($"<a href=\"{self}{(tab == "readme" ? "" : "?tab=" + tab)}\"{(tab == current ? Html.Raw(" aria-current=\"page\"") : Html.Empty)}>{icon}{label}{(count is { } n ? Html.Of($" <span class=\"count\">{n}</span>") : Html.Empty)}</a>");

    private static Html Status(VersionRecord record, FrogPackageIndex index)
    {
        List<Html> badges = [];
        if (record.Entry.Signature is not null)
            badges.Add(Html.Of($"<span class=\"pill pill-signed\">{Icons.Shield}signed</span>"));
        if (record.Yanked)
            badges.Add(Html.Raw("<span class=\"pill pill-yanked\" title=\"Ranges no longer pick it; locks that hold it still install it\">yanked</span>"));
        if (record.Entry.PublishedAt is { } at && DateTimeOffset.UtcNow - at < FrogCooldown.Default)
        {
            DateTimeOffset until = at + FrogCooldown.Default;
            badges.Add(Html.Of($"<span class=\"pill pill-new\" title=\"frog takes it through a range from {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC, or now with --allow-new or its exact version\">{Icons.Clock}new: 24 h cooldown</span>"));
        }
        if (index.Latest?.Version == record.Version && !record.Yanked)
            badges.Add(Html.Raw("<span class=\"pill pill-latest\">latest</span>"));
        if (record.Version.Contains('-'))
            badges.Add(Html.Raw("<span class=\"pill pill-pre\">pre-release</span>"));
        return Html.Join(badges);
    }

    /// <summary>
    /// The commands a version adds to a shell (frog tool install, frog x) and how far its sandbox lets them reach;
    /// ffi makes a native tool, which asks before it runs; process keeps the commands from being installed at all.
    /// </summary>
    private static Html Commands(FrogPublishedVersion entry)
    {
        if (entry.Commands is not { Count: > 0 } commands)
            return Html.Empty;
        IEnumerable<Html> rows = commands.Select(command =>
            Html.Of($"<code>{command.Name}</code>{(command.Description is { } description ? Html.Of($" — {description}") : Html.Empty)}<br>"));
        List<Html> reach = [];
        foreach ((string key, IReadOnlyList<string> values) in entry.Sandbox ?? new Dictionary<string, IReadOnlyList<string>>())
            reach.Add(Html.Of($"<span class=\"pill\">{key}</span> {string.Join(", ", values)}<br>"));
        foreach (string outside in entry.DeclaredCapabilities.Where(capability => capability is FletCapabilities.Process or FletCapabilities.Ffi))
        {
            if (outside == FletCapabilities.Ffi)
                reach.Add(Html.Of($"<span class=\"pill pill-bad\" title=\"{FletCapabilities.Describe(outside)}\">native code</span> runs with your rights; frog asks before it runs<br>"));
            else
                reach.Add(Html.Of($"<span class=\"pill pill-bad\" title=\"{FletCapabilities.Describe(outside)}\">{outside}</span> no tool may start programs: frog tool install refuses it<br>"));
        }
        return Html.Of($"""
            <section><h3>Commands</h3><div class="value">{Html.Join(rows)}</div></section>
            <section><h3>Sandbox</h3><div class="value">{(reach.Count == 0 ? Html.Raw("nothing: the commands reach no network, file or variable") : Html.Join(reach))}</div></section>
            """);
    }

    /// <summary>What a reader must see before trusting a new version: capabilities gained, dependencies changed.</summary>
    private static Html Changes(VersionRecord record, VersionRecord? previous)
    {
        IReadOnlyList<string> now = record.Entry.DeclaredCapabilities;
        IReadOnlyList<string> before = previous?.Entry.DeclaredCapabilities ?? [];
        List<Html> lines = [];
        foreach (string gained in now.Except(before))
            lines.Add(Html.Of($"<li><span class=\"pill pill-warn\">capability</span> asks for <code>{gained}</code>: {FletCapabilities.Describe(gained)}</li>"));
        foreach (string dropped in before.Except(now))
            lines.Add(Html.Of($"<li><span class=\"pill\">capability</span> no longer asks for <code>{dropped}</code></li>"));
        IEnumerable<string> commandsNow = (record.Entry.Commands ?? []).Select(command => command.Name);
        IEnumerable<string> commandsBefore = (previous?.Entry.Commands ?? []).Select(command => command.Name);
        foreach (string added in commandsNow.Except(commandsBefore, StringComparer.Ordinal))
            lines.Add(Html.Of($"<li><span class=\"pill pill-warn\">command</span> adds the command <code>{added}</code></li>"));
        foreach (string removed in commandsBefore.Except(commandsNow, StringComparer.Ordinal))
            lines.Add(Html.Of($"<li><span class=\"pill\">command</span> no longer has the command <code>{removed}</code></li>"));
        foreach ((string key, IReadOnlyList<string> values) in record.Entry.Sandbox ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            IReadOnlyList<string> old = previous?.Entry.Sandbox?.GetValueOrDefault(key) ?? [];
            foreach (string value in values.Except(old, StringComparer.Ordinal))
                lines.Add(Html.Of($"<li><span class=\"pill pill-warn\">sandbox</span> its commands may reach <code>{key} {value}</code></li>"));
        }
        IReadOnlyDictionary<string, string> deps = record.Entry.Dependencies;
        IReadOnlyDictionary<string, string> oldDeps = previous?.Entry.Dependencies ?? new Dictionary<string, string>();
        foreach ((string dependency, string range) in deps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!oldDeps.TryGetValue(dependency, out string? oldRange))
                lines.Add(Html.Of($"<li><span class=\"pill\">dependency</span> new dependency <code>{dependency} {range}</code></li>"));
            else if (oldRange != range)
                lines.Add(Html.Of($"<li><span class=\"pill\">dependency</span> <code>{dependency}</code>: {oldRange} → {range}</li>"));
        }
        foreach (string removed in oldDeps.Keys.Except(deps.Keys).Order(StringComparer.Ordinal))
            lines.Add(Html.Of($"<li><span class=\"pill\">dependency</span> <code>{removed}</code> removed</li>"));
        if (previous is not null && previous.Publisher != record.Publisher && previous.Publisher is not null)
            lines.Add(Html.Of($"<li><span class=\"pill pill-warn\">publisher</span> published by {record.Publisher ?? "?"}, the previous version by {previous.Publisher}</li>"));
        if (previous?.Entry.Signature?.KeyId is { } oldKey && record.Entry.Signature?.KeyId != oldKey)
            lines.Add(Html.Of($"<li><span class=\"pill pill-warn\">signing key</span> {Truncate.Middle(oldKey)} → {(record.Entry.Signature?.KeyId is { } key ? Truncate.Middle(key) : "unsigned")}</li>"));
        string title = previous is null ? "First version" : $"Since {previous.Version}";
        return lines.Count == 0 && previous is not null
            ? Html.Empty
            : Html.Of($"<section class=\"panel\"><h2>{title}</h2>{(lines.Count == 0 ? Html.Raw("<p class=\"muted\">No capability and no dependency.</p>") : Html.Of($"<ul class=\"changes\">{Html.Join(lines)}</ul>"))}</section>");
    }

    private async Task<Html> MetaCard(VersionRecord record, PackageSummary package, IReadOnlyList<string> owners, CancellationToken c)
    {
        FrogPublishedVersion entry = record.Entry;
        Html signature = Html.Of($"<div class=\"signed-by unsigned\">{Icons.ShieldOff}<span>Unsigned <span class=\"pill pill-warn\">unsigned</span></span></div>");
        if (entry.Signature is { } signed)
        {
            bool valid = FrogSignatures.Verify(signed, record.Package, record.Version, entry.Integrity);
            SigningKey? key = await Store.KeyAsync(signed.KeyId, c);
            User? signer = key is null ? null : await Store.UserByIdAsync(key.UserId, c);
            signature = Html.Of($"""
                <div class="signed-by">{(valid ? Icons.Shield : Icons.ShieldOff)}<span>
                  {(signer is null ? Html.Raw("Signed by an unregistered key") : Html.Of($"Signed by <a href=\"{SafeUrl.Path("users", signer.Name)}\">{signer.Name}</a>"))}
                  <br>{Truncate.Hash(signed.KeyId, "Copy the key id")}
                  <br><span class="pill {(valid ? "pill-signed" : "pill-bad")}">{(valid ? "signature valid" : "signature INVALID")}</span>
                  {(key?.RevokedAt is null ? Html.Empty : Html.Raw(" <span class=\"pill pill-bad\">key revoked</span>"))}
                  {(key is null ? Html.Raw(" <span class=\"pill pill-bad\">key not registered</span>") : Html.Empty)}
                </span></div>
                """);
        }
        User? publisher = record.Publisher is null ? null : await Store.UserAsync(record.Publisher, c);
        IEnumerable<Html> upstreams = (entry.Upstream ?? []).Select(upstream => SafeUrl.External(upstream.Url) is { } url
            ? Html.Of($"<a href=\"{url}\" rel=\"nofollow noopener noreferrer\">{upstream.Url}</a> {upstream.Version}<br>")
            : Html.Of($"{upstream.Url} {upstream.Version}<br>"));
        return Html.Of($"""
            <div class="card meta-card">
              <section><h3>Install</h3>{Layout.Install("frog add " + record.Package)}{(entry.Commands is { Count: > 0 } ? Layout.Install("frog tool install " + record.Package) : Html.Empty)}</section>
              <section><h3>Signature</h3>{signature}</section>
              <section><h3>Published</h3><div class="value">{Layout.Day(record.PublishedAt)} by {(publisher is null ? Html.Encode(record.Publisher ?? "—") : Html.Of($"<a href=\"{SafeUrl.Path("users", publisher.Name)}\">{publisher.Name}</a>{(publisher.IsVerified ? Html.Of($" <span class=\"pill pill-verified\" title=\"Identity checked by the registry\">{Icons.Shield}verified</span>") : Html.Empty)}"))}</div></section>
              <section><h3>Downloads</h3><div class="value">{Layout.Count(package.Downloads)} in all · {Layout.Count(record.Downloads)} for {record.Version}</div></section>
              <section><h3>Licence</h3><div class="value">{entry.License ?? "—"}</div></section>
              <section><h3>Capabilities</h3><div class="value">{(entry.DeclaredCapabilities.Count == 0 ? Html.Raw("none: computation only") : Html.Join(entry.DeclaredCapabilities.Select(cap => Html.Of($"<span class=\"pill pill-warn\" title=\"{FletCapabilities.Describe(cap)}\">{cap}</span> "))))}</div></section>
              {Commands(entry)}
              {(entry.Upstream is { Count: > 0 } ? Html.Of($"<section><h3>Upstream</h3><div class=\"value\">{Html.Join(upstreams)}</div></section>") : Html.Empty)}
              <section><h3>Size</h3><div class="value">{FrogFormat.Bytes(entry.Size)} · Froglet {entry.Froglet ?? "any"}</div></section>
              <section><h3>SHA-256</h3>{Truncate.Hash(entry.Integrity, "Copy the SHA-256")}</section>
              <section><h3>Docs</h3><div class="value">{(record.DocStatus is "pending" ? Html.Raw("being built") : record.DocStatus is "failed" ? Html.Raw("failed to build") : Html.Of($"<a href=\"{SafeUrl.Path("docs", record.Package, record.Version)}/\">read</a> · <a href=\"{SafeUrl.Path("docs", record.Package, record.Version, "llms.txt")}\">llms.txt</a> · <a href=\"{SafeUrl.Path("docs", record.Package, record.Version, "api.json")}\">api.json</a>"))}</div></section>
              <section><h3>Owners</h3><div class="value">{Html.Join(owners.Select(owner => Html.Of($"<a href=\"{SafeUrl.Path("users", owner)}\">{owner}</a> ")))}</div></section>
              {(entry.Keywords is { Count: > 0 } keywords ? Html.Of($"<section><h3>Keywords</h3><div class=\"value\">{Html.Join(keywords.Select(k => Html.Of($"<a class=\"pill\" href=\"/search?q={Uri.EscapeDataString(k)}\">{k}</a> ")))}</div></section>") : Html.Empty)}
            </div>
            """);
    }

    private static Html Dependencies(FrogPublishedVersion entry) => entry.Dependencies.Count == 0
        ? Layout.Empty("No dependency", "This version needs nothing but Froglet itself.")
        : Html.Of($"<ul class=\"list\">{Html.Join(entry.Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Html.Of($"<li><a class=\"name\" href=\"{SafeUrl.Path("packages", pair.Key)}\">{pair.Key}</a><code>{pair.Value}</code></li>")))}</ul>");

    private static Html Dependents(IReadOnlyList<Dependent> dependents) => dependents.Count == 0
        ? Layout.Empty("No dependent yet", "No published package depends on this one.")
        : Html.Of($"<ul class=\"list\">{Html.Join(dependents.Select(d => Html.Of($"<li><a class=\"name\" href=\"{SafeUrl.Path("packages", d.Package, d.Version)}\">{d.Package}</a><span class=\"muted\">{d.Version} needs <code>{d.Range}</code></span></li>")))}</ul>");

    private static Html Versions(string name, IReadOnlyList<VersionRecord> versions, string shown) =>
        Html.Of($"<ul class=\"list\">{Html.Join(versions.AsEnumerable().Reverse().Take(200).Select(v => Html.Of($"""
            <li><span>{(v.Version == shown ? Html.Of($"<strong class=\"mono\">{v.Version}</strong>") : Html.Of($"<a class=\"name\" href=\"{SafeUrl.Path("packages", name, v.Version)}\">{v.Version}</a>"))} {(v.Yanked ? Html.Raw("<span class=\"pill pill-yanked\">yanked</span>") : Html.Empty)}{(v.Entry.Signature is null ? Html.Empty : Html.Of($" <span class=\"pill pill-signed\">{Icons.Shield}signed</span>"))}</span>
            <span class="muted">{Layout.Day(v.PublishedAt)} · {Layout.Count(v.Downloads)} downloads</span></li>
            """)))}</ul>");

    // ───────────────────────────── publisher page ─────────────────────────────

    public async Task<IResult> Publisher(HttpContext context, string name)
    {
        CancellationToken c = context.RequestAborted;
        if (!FrogRegistryTokens.IsValidOwner(name) || await Store.UserAsync(name, c) is not { Disabled: false } user)
            return await NotFound(context, $"There is no publisher '{name}'.");
        List<PackageSummary> packages = await Store.PackagesOfAsync(user.Id, c);
        List<SigningKey> keys = await Store.KeysAsync(user.Id, c);
        Html body = Html.Of($"""
            <div class="pkg-header"><h1>{user.Name}</h1>{(user.IsVerified ? Html.Of($"<span class=\"pill pill-verified\">{Icons.Shield}verified publisher</span>") : Html.Empty)}</div>
            <p class="muted">Publishing since {Layout.Day(user.CreatedAt)}{(user.IsVerified ? Html.Of($" · verified on {Layout.Day(user.VerifiedAt!.Value)}") : Html.Empty)}</p>
            <h2 class="section-title">Packages</h2>{Cards(packages)}
            <h2 class="section-title">Signing keys</h2>
            {(keys.Count == 0 ? Layout.Empty("No signing key", "This publisher's packages are unsigned.") : Html.Of($"<ul class=\"list\">{Html.Join(keys.Select(key => Html.Of($"<li><span>{Icons.Key} {Truncate.Hash(key.KeyId, "Copy the key id")} <span class=\"muted\">{key.Label ?? ""}</span></span><span>{Layout.Day(key.CreatedAt)} {(key.RevokedAt is null ? Html.Raw("<span class=\"pill pill-ok\">active</span>") : Html.Of($"<span class=\"pill pill-bad\">revoked {Layout.Day(key.RevokedAt.Value)}</span>"))}</span></li>")))}</ul>"))}
            """);
        return await Show(context, user.Name, body);
    }

    // ───────────────────────────── sign in, register, sign out ─────────────────────────────

    public async Task<IResult> LoginForm(HttpContext context, string? message = null, int status = 200)
    {
        string token = await auth.FormTokenAsync(context);
        Html body = Html.Of($"""
            <div class="auth"><div class="card">
              <h1>Sign in</h1>{Layout.Notice(message, error: message is not null)}
              <form class="form" method="post" action="/login">{Layout.Csrf(token)}
                <label class="field">Account <input name="name" autocomplete="username" required maxlength="64"></label>
                <label class="field">Password <input name="password" type="password" autocomplete="current-password" required maxlength="1024"></label>
                <button class="btn btn-primary" type="submit">Sign in</button>
              </form>
              <p class="muted">{(registry.Options.OpenRegistration ? Html.Raw("No account? <a href=\"/register\">Create one</a>.") : Html.Raw("Accounts are created by invitation for now."))}</p>
            </div></div>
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
            return await Show(context, "Register", Html.Of($"<div class=\"auth\">{Layout.Empty("By invitation", "Accounts are created by the registry's administrators for now.")}</div>"), status: 404);
        string token = await auth.FormTokenAsync(context);
        Html body = Html.Of($"""
            <div class="auth"><div class="card">
              <h1>Create an account</h1>{Layout.Notice(message, error: message is not null)}
              <form class="form" method="post" action="/register">{Layout.Csrf(token)}
                <label class="field">Account name <input name="name" required maxlength="64" pattern="[a-z][a-z0-9_.\-]*" autocomplete="username"><span class="hint">Lowercase letters, digits, '_', '-' and '.', starting with a letter.</span></label>
                <label class="field">Password <input name="password" type="password" required minlength="12" maxlength="1024" autocomplete="new-password"><span class="hint">12 characters or more.</span></label>
                <button class="btn btn-primary" type="submit">Create the account</button>
              </form>
            </div></div>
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
        // An account owns packages named after it: reserved owners and look-alikes of existing owners are refused.
        if (await registry.OwnerRefusalAsync(name, byAdmin: false, context.RequestAborted) is { } refusal)
            return await RegisterForm(context, refusal, 409);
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
        Html tokenTable = tokens.Count == 0
            ? Layout.Empty("No API token yet", "Create one below for frog publish, frog yank or frog key register.")
            : Html.Of($"""
                <div class="table-wrap"><table><thead><tr><th>Name</th><th>Scopes</th><th>Packages</th><th>Expires</th><th>Last used</th><th></th></tr></thead><tbody>
                {Html.Join(tokens.Select(token => Html.Of($"""
                  <tr><td>{token.Label}</td><td>{Html.Join(Secrets.FormatScopes(token.Scopes).Split(',').Select(scope => Html.Of($"<span class=\"pill\">{scope}</span> ")))}</td><td>{(token.Packages is null ? "all of yours" : string.Join(", ", token.Packages))}</td>
                  <td>{(token.ExpiresAt is { } e ? Layout.Day(e) : "never")}</td><td>{(token.LastUsedAt is { } u ? Layout.Ago(u) : "never")}</td>
                  <td>{(token.IsActive(now) ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"/account/tokens/revoke\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"id\" value=\"{token.Id}\"><button class=\"btn btn-sm btn-danger\">Revoke</button></form>") : Html.Raw("<span class=\"pill pill-bad\">inactive</span>"))}</td></tr>
                  """)))}
                </tbody></table></div>
                """);
        Html keyTable = keys.Count == 0
            ? Layout.Empty("No signing key yet", "Without one your packages are unsigned. Run frog key generate, then add its public key here or with frog key register.")
            : Html.Of($"""
                <ul class="list">{Html.Join(keys.Select(key => Html.Of($"""
                  <li><span>{Icons.Key} {Truncate.Hash(key.KeyId, "Copy the key id")} <span class="muted">{key.Label ?? ""}</span></span>
                  <span>{Layout.Day(key.CreatedAt)} {(key.RevokedAt is null ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"/account/keys/revoke\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"key\" value=\"{key.KeyId}\"><button class=\"btn btn-sm btn-danger\">Revoke</button></form>") : Html.Raw("<span class=\"pill pill-bad\">revoked</span>"))}</span></li>
                  """)))}</ul>
                """);
        Html body = Html.Of($"""
            <div class="pkg-header"><h1>Account</h1><span class="pill">{user.Name}</span></div>
            {Layout.Notice(message, error)}{extra ?? Html.Empty}
            <section class="panel"><h2>API tokens</h2>
              <p class="muted">For <code>frog publish</code>, <code>frog yank</code> and <code>frog key register</code>. A token is shown once; the registry keeps only its SHA-256.</p>
              {tokenTable}
              <form class="form" method="post" action="/account/tokens">{Layout.Csrf(session.Csrf)}
                <label class="field">Name <input name="label" required maxlength="80" placeholder="ci-publish"></label>
                <fieldset><legend>Scopes</legend>
                  <label><input type="checkbox" name="scope" value="publish" checked> publish</label>
                  <label><input type="checkbox" name="scope" value="yank"> yank</label>
                  <label><input type="checkbox" name="scope" value="keys"> keys</label>
                </fieldset>
                <label class="field">Only these packages <input name="packages" maxlength="2000"><span class="hint">Space-separated; empty for all of yours.</span></label>
                <label class="field">Lifetime <select name="days"><option value="30">30 days</option><option value="90" selected>90 days</option><option value="365">1 year</option></select></label>
                <div><button class="btn btn-primary" type="submit">Create a token</button></div>
              </form>
            </section>
            <section class="panel"><h2>Signing keys</h2>
              <p class="muted">Once you have a key, the registry refuses your unsigned publishes: a stolen token alone publishes nothing.</p>
              {keyTable}
              <form class="form" method="post" action="/account/keys">{Layout.Csrf(session.Csrf)}
                <label class="field">Public key <input name="key" required maxlength="100" placeholder="base64, from frog key show"></label>
                <label class="field">Label <input name="label" maxlength="80" placeholder="laptop"></label>
                <div><button class="btn btn-primary" type="submit">Add the key</button></div>
              </form>
            </section>
            <section class="panel"><h2>Password</h2>
              <form class="form" method="post" action="/account/password">{Layout.Csrf(session.Csrf)}
                <label class="field">Current password <input name="current" type="password" required autocomplete="current-password" maxlength="1024"></label>
                <label class="field">New password <input name="password" type="password" required minlength="12" autocomplete="new-password" maxlength="1024"><span class="hint">12 characters or more. Every session ends with the change.</span></label>
                <div><button class="btn" type="submit">Change it</button></div>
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
                extra: Html.Of($"<div class=\"panel\">{Layout.Install(token)}</div>"));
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
            <div class="pkg-header"><h1>{name}</h1><span class="pill">settings</span></div>
            <p><a href="{SafeUrl.Path("packages", name)}">← back to the package</a></p>
            {Layout.Notice(message, error)}
            <section class="panel"><h2>Owners</h2>
              <ul class="list">{Html.Join(owners.Select(owner => Html.Of($"""
                <li><a class="name" href="{SafeUrl.Path("users", owner)}">{owner}</a>{(owners.Count > 1 ? Html.Of($"<form class=\"inline\" method=\"post\" action=\"{SafeUrl.Path("packages", name, "settings", "owners", "remove")}\">{Layout.Csrf(session.Csrf)}<input type=\"hidden\" name=\"user\" value=\"{owner}\"><button class=\"btn btn-sm btn-danger\">Remove</button></form>") : Html.Raw("<span class=\"muted\">the last owner stays</span>"))}</li>
                """)))}</ul>
              <form class="form" method="post" action="{SafeUrl.Path("packages", name, "settings", "owners", "add")}">{Layout.Csrf(session.Csrf)}
                <label class="field">Add an owner <input name="user" required maxlength="64" placeholder="account name"></label><div><button class="btn btn-primary">Add</button></div></form>
            </section>
            <section class="panel"><h2>Yank</h2><p class="muted">A yanked version is no longer picked by a range; projects whose lock holds it still install it.</p>
              <ul class="list">{Html.Join(versions.AsEnumerable().Reverse().Select(v => Html.Of($"""
                <li><span class="name">{v.Version} {(v.Yanked ? Html.Raw("<span class=\"pill pill-yanked\">yanked</span>") : Html.Empty)}</span>
                <form class="inline" method="post" action="{SafeUrl.Path("packages", name, "settings", v.Yanked ? "unyank" : "yank")}">{Layout.Csrf(session.Csrf)}<input type="hidden" name="version" value="{v.Version}"><button class="btn btn-sm{(v.Yanked ? "" : " btn-danger")}">{(v.Yanked ? "Restore" : "Yank")}</button></form></li>
                """)))}</ul>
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

    /// <summary>
    /// A docs page of a version in three columns, as Starlight and docs.rs: the version's navigation, the content (at
    /// most 75 characters wide), and "On this page" built from the content's own headings and symbols.
    /// </summary>
    public async Task<IResult> DocsPage(HttpContext context, string name, string version, string title, Html navigation, Html body,
        string? current = null) =>
        await Show(context, $"{title} · {name} {version} docs", Html.Of($"""
            <div class="docs-layout">
              <aside class="doc-nav">{navigation}</aside>
              <article class="doc-content">
                <div class="doc-crumbs"><a href="{SafeUrl.Path("packages", name, version)}">{name}</a><span>/</span><span class="mono">{version}</span><span>/</span><a href="{SafeUrl.Path("docs", name, "versions.html")}">other versions</a></div>
                {body}
              </article>
              <aside class="toc" aria-label="On this page">{OnThisPage(body)}</aside>
            </div>
            """));

    [System.Text.RegularExpressions.GeneratedRegex("<h([23]) id=\"([A-Za-z0-9_.-]{1,120})\">(.*?)</h\\1>", System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex HeadingWithId();

    [System.Text.RegularExpressions.GeneratedRegex("<article class=\"symbol\" id=\"([A-Za-z0-9_.-]{1,200})\" data-toc=\"([^\"]*)\"")]
    private static partial System.Text.RegularExpressions.Regex TopSymbol();

    // Linear in the heading's length, whatever a package's documentation puts in it.
    private static readonly System.Text.RegularExpressions.Regex MarkupTag = new("<[^>]+>",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    /// <summary>
    /// "On this page": the h2 and h3 of the content that carry an id (Markdig's identifiers on pages) and the top-level
    /// symbols of an API page (DocSite marks them with data-toc). Both are the registry's own output; ids re-checked.
    /// </summary>
    internal static Html OnThisPage(Html body)
    {
        string html = body.ToString();
        List<(int Depth, string Id, string Text)> entries = [];
        foreach (System.Text.RegularExpressions.Match match in HeadingWithId().Matches(html))
        {
            string text = System.Net.WebUtility.HtmlDecode(MarkupTag.Replace(match.Groups[3].Value, "")).Trim();
            entries.Add((match.Groups[1].Value == "3" ? 3 : 2, match.Groups[2].Value, text));
        }
        foreach (System.Text.RegularExpressions.Match match in TopSymbol().Matches(html))
            entries.Add((2, match.Groups[1].Value, System.Net.WebUtility.HtmlDecode(match.Groups[2].Value)));
        if (entries.Count == 0)
            return Html.Empty;
        return Html.Of($"<h2>On this page</h2><ul>{Html.Join(entries.Take(80).Select(entry => Html.Of($"<li class=\"depth-{entry.Depth}\"><a href=\"#{entry.Id}\">{entry.Text}</a></li>")))}</ul>");
    }

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
