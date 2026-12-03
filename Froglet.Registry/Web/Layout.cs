using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Froglet.Packages;
using Froglet.Registry.Security;

namespace Froglet.Registry.Web;

/// <summary>The site's static files: the theme, the scripts that enrich pages, embedded in the binary.</summary>
public static class Assets
{
    private static readonly Dictionary<string, (byte[] Bytes, string Type, string Version)> Files = Load();

    private static Dictionary<string, (byte[], string, string)> Load()
    {
        Dictionary<string, (byte[], string, string)> files = new(StringComparer.Ordinal);
        Assembly assembly = typeof(Assets).Assembly;
        foreach ((string name, string type) in new[]
                 {
                     ("theme.css", "text/css; charset=utf-8"), ("app.js", "text/javascript; charset=utf-8"),
                     ("theme-init.js", "text/javascript; charset=utf-8"),
                 })
        {
            using Stream stream = assembly.GetManifestResourceStream("frogpkg.assets." + name) ??
                throw new InvalidOperationException($"The embedded asset {name} is missing.");
            using MemoryStream copy = new();
            stream.CopyTo(copy);
            byte[] bytes = copy.ToArray();
            files[name] = (bytes, type, Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant());
        }
        return files;
    }

    public static (byte[] Bytes, string Type)? Get(string name) =>
        Files.TryGetValue(name, out var file) ? (file.Bytes, file.Type) : null;

    /// <summary>The URL of an asset with its content hash, so it can be cached for a year and still change.</summary>
    public static string Url(string path, string name) => $"{path}?v={Files[name].Version}";
}

/// <summary>The page frame of the site, and small pieces every page uses.</summary>
public static class Layout
{
    /// <summary>
    /// A whole page: a sticky header (the mark, a search reached with "/" or Ctrl+K, the account, the theme toggle),
    /// the content, a footer. The theme is <c>/static/theme/theme.css</c> (frog-docs' when configured); the only scripts
    /// are two files of the site, which enrich pages and are never needed. A page with runnable examples names the
    /// playground in a meta tag (<paramref name="run"/>): app.js loads it on the reader's first Run or Edit, so a page
    /// view costs no request more. The component comes from the registry's /run/; its frames from the run origin.
    /// </summary>
    public static Html Page(string title, Html body, SessionInfo? session, bool themed, string? query = null, string? csrf = null,
        RunPage? run = null) =>
        Html.Of($"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="color-scheme" content="light dark">
        <title>{title} · frogpkg</title>
        <link rel="stylesheet" href="{(themed ? "/static/theme/theme.css" : Assets.Url("/static/theme/theme.css", "theme.css"))}">
        <link rel="alternate" type="text/plain" title="llms.txt" href="/llms.txt">
        <script src="{Assets.Url("/static/theme-init.js", "theme-init.js")}"></script>
        <script src="{Assets.Url("/static/app.js", "app.js")}" defer></script>
        {(run is null ? Html.Empty : Html.Of($"<meta name=\"froglet-run\" content=\"{run.Host.Base}\" data-frames=\"{run.Frames}\" data-size=\"{run.Host.Size}\">"))}
        </head>
        <body>
        <a class="sr-only" href="#content">Skip to content</a>
        <header class="site-header"><div class="container">
          <a class="brand" href="/" aria-label="frogpkg home">{Icons.Logo}<span>frogpkg</span></a>
          <form class="site-search" action="/search" method="get" role="search">
            {Icons.Search}<label class="sr-only" for="site-search">Search packages</label>
            <input id="site-search" type="search" name="q" value="{query ?? ""}" placeholder="Search packages" maxlength="200" autocomplete="off">
            <kbd title="Press / or Ctrl+K">/</kbd>
          </form>
          <nav class="site-nav" aria-label="Account">{Account(session, csrf)}
            <button type="button" class="btn btn-icon" data-theme-toggle aria-label="Switch between light and dark" title="Light or dark">{Icons.Moon}</button>
          </nav>
        </div></header>
        <main id="content"><div class="container">{body}</div></main>
        <footer class="site-footer"><div class="container">
          <span>frogpkg — the Froglet package registry</span>
          <nav aria-label="Resources"><a href="/llms.txt">llms.txt</a><a href="/api/v2">API</a><a href="/.well-known/frogpkg.json">Protocol</a></nav>
        </div></footer>
        <template id="icon-copy-template">{Icons.Copy}{Icons.Done}</template>
        </body>
        </html>
        """);

    private static Html Account(SessionInfo? session, string? csrf) => session is null
        ? Html.Raw("<a class=\"btn btn-ghost\" href=\"/login\">Sign in</a>")
        : Html.Of($"""
            <a class="btn btn-ghost" href="{SafeUrl.Path("users", session.User.Name)}">{Icons.User}<span>{session.User.Name}</span></a>
            <a class="btn btn-ghost" href="/account">Account</a>
            <form class="inline" method="post" action="/logout"><input type="hidden" name="_csrf" value="{csrf ?? session.Csrf}"><button class="btn btn-ghost" type="submit">Sign out</button></form>
            """);

    public static Html Csrf(string token) => Html.Of($"<input type=\"hidden\" name=\"_csrf\" value=\"{token}\">");

    public static string Date(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Day(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Ago(long milliseconds)
    {
        TimeSpan age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        return FrogFormat.Age(age) + " ago";
    }

    /// <summary>A count for people: 1,234 · 12.3k · 4.5M.</summary>
    /// <summary>"812 B", "4.2 KB", "1.3 MB": a file's size.</summary>
    public static string Bytes(long value) => value switch
    {
        < 1024 => value.ToString(CultureInfo.InvariantCulture) + " B",
        < 1024 * 1024 => (value / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        _ => (value / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
    };

    public static string Count(long value) => value switch
    {
        < 10_000 => value.ToString("N0", CultureInfo.InvariantCulture),
        < 1_000_000 => (value / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => (value / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M",
    };

    public static Html Notice(string? text, bool error = false) =>
        text is null ? Html.Empty : Html.Of($"<p class=\"{(error ? "notice error" : "notice")}\" role=\"status\">{(error ? Icons.Alert : Icons.Done)}<span>{text}</span></p>");

    /// <summary>An empty state: what is missing and what to do about it.</summary>
    public static Html Empty(string title, string text) => Html.Of($"<div class=\"empty\"><strong>{title}</strong>{text}</div>");

    /// <summary>A command to copy: <c>$ frog add json</c> and a copy button.</summary>
    public static Html Install(string command) =>
        Html.Of($"<div class=\"install\"><span class=\"prompt\">$</span><code>{command}</code>{Icons.CopyButton(command, "Copy the command")}</div>");
}
