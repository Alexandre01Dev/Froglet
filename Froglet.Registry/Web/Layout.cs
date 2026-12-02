using System.Globalization;
using Froglet.Packages;
using Froglet.Registry.Security;

namespace Froglet.Registry.Web;

/// <summary>The page frame of the site, and small pieces every page uses.</summary>
public static class Layout
{
    /// <summary>
    /// A whole page. <paramref name="themed"/> links frog-docs' theme (served from its own folder, never copied here)
    /// after the registry's structural sheet, so the theme decides colours and type.
    /// </summary>
    public static Html Page(string title, Html body, SessionInfo? session, bool themed, string? query = null, string? csrf = null) =>
        Html.Of($"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{title} · frogpkg</title>
        <link rel="stylesheet" href="/static/registry.css">
        {(themed ? Html.Raw("<link rel=\"stylesheet\" href=\"/static/theme/theme.css\">") : Html.Empty)}
        <link rel="alternate" type="text/plain" title="llms.txt" href="/llms.txt">
        </head>
        <body>
        <header class="top">
          <a class="brand" href="/">🐸 frogpkg</a>
          <form class="search" action="/search" method="get" role="search">
            <input type="search" name="q" value="{query ?? ""}" placeholder="Search packages" aria-label="Search packages" maxlength="200">
          </form>
          <nav>{Account(session, csrf)}</nav>
        </header>
        <main>{body}</main>
        <footer class="bottom">
          <a href="/llms.txt">llms.txt</a> · <a href="/api/v2">API</a> · <a href="/.well-known/frogpkg.json">protocol</a>
        </footer>
        </body>
        </html>
        """);

    private static Html Account(SessionInfo? session, string? csrf) => session is null
        ? Html.Raw("<a href=\"/login\">Sign in</a>")
        : Html.Of($"""
            <a href="{SafeUrl.Path("users", session.User.Name)}">{session.User.Name}</a>
            <a href="/account">Account</a>
            <form class="inline" method="post" action="/logout"><input type="hidden" name="_csrf" value="{csrf ?? session.Csrf}"><button type="submit">Sign out</button></form>
            """);

    public static Html Csrf(string token) => Html.Of($"<input type=\"hidden\" name=\"_csrf\" value=\"{token}\">");

    public static string Date(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Ago(long milliseconds)
    {
        TimeSpan age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        return FrogFormat.Age(age) + " ago";
    }

    public static Html Notice(string? text, bool error = false) =>
        text is null ? Html.Empty : Html.Of($"<p class=\"{(error ? "notice error" : "notice")}\" role=\"status\">{text}</p>");

    /// <summary>The site's structural stylesheet: layout only; frog-docs' theme brings the look.</summary>
    public const string Css = """
        :root { color-scheme: light dark; --fg: #1d2a1f; --bg: #fbfdf9; --muted: #5d6b60; --line: #d5e2d4; --accent: #2f7d32; --warn: #a15c00; --bad: #b3261e; }
        @media (prefers-color-scheme: dark) { :root { --fg: #e3ece2; --bg: #141a15; --muted: #9aab9c; --line: #2c3a2e; --accent: #7ccf7f; --warn: #f0b45c; --bad: #ff8a80; } }
        * { box-sizing: border-box; }
        body { margin: 0; font: 16px/1.5 system-ui, sans-serif; color: var(--fg); background: var(--bg); }
        a { color: var(--accent); }
        header.top { display: flex; gap: 1rem; align-items: center; padding: .75rem 1rem; border-bottom: 1px solid var(--line); flex-wrap: wrap; }
        header.top .brand { font-weight: 700; text-decoration: none; font-size: 1.2rem; }
        header.top .search { flex: 1; min-width: 12rem; }
        header.top .search input { width: 100%; padding: .4rem .6rem; font: inherit; }
        header.top nav { display: flex; gap: .75rem; align-items: center; }
        main { max-width: 72rem; margin: 0 auto; padding: 1rem; }
        footer.bottom { text-align: center; color: var(--muted); padding: 2rem 1rem; border-top: 1px solid var(--line); }
        .muted { color: var(--muted); font-weight: normal; }
        .lead { font-size: 1.15rem; }
        .grid { display: grid; grid-template-columns: minmax(0, 1fr) 20rem; gap: 2rem; }
        @media (max-width: 52rem) { .grid { grid-template-columns: 1fr; } }
        .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(16rem, 1fr)); gap: 1rem; padding: 0; list-style: none; }
        .cards li, .panel { border: 1px solid var(--line); border-radius: .5rem; padding: .75rem 1rem; }
        .badge { display: inline-block; border: 1px solid currentColor; border-radius: 1rem; padding: 0 .5rem; font-size: .8rem; margin-left: .25rem; }
        .badge.ok { color: var(--accent); } .badge.warn { color: var(--warn); } .badge.bad { color: var(--bad); }
        .notice { border-left: 4px solid var(--accent); padding: .5rem .75rem; } .notice.error { border-color: var(--bad); }
        dl.facts { display: grid; grid-template-columns: auto 1fr; gap: .25rem .75rem; } dl.facts dt { color: var(--muted); }
        dl.facts dd { margin: 0; overflow-wrap: anywhere; }
        pre, code { font-family: ui-monospace, monospace; font-size: .92em; } pre { overflow-x: auto; padding: .75rem; border: 1px solid var(--line); border-radius: .4rem; }
        table { border-collapse: collapse; width: 100%; } th, td { text-align: left; padding: .3rem .5rem; border-bottom: 1px solid var(--line); }
        form.inline { display: inline; } button, input, select { font: inherit; }
        form.stack { display: grid; gap: .5rem; max-width: 28rem; } form.stack label { display: grid; gap: .2rem; }
        .readme img { max-width: 100%; }
        .item { border-top: 1px solid var(--line); padding-top: .5rem; } .item .kind { color: var(--muted); font-size: .85rem; margin-right: .4rem; }
        .docs { display: grid; grid-template-columns: 16rem minmax(0, 1fr); gap: 2rem; } @media (max-width: 52rem) { .docs { grid-template-columns: 1fr; } }
        .docnav h2 { font-size: 1rem; margin: 1rem 0 .25rem; } .docnav ul { list-style: none; padding: 0; margin: 0; } .docnav input { width: 100%; }
        .doc img { max-width: 100%; } a.broken { color: var(--bad); text-decoration: line-through; }
        .params dt { font-weight: 600; } .params dd { margin: 0 0 .5rem 1rem; }
        .diff-add { color: var(--warn); } .diff-del { color: var(--muted); text-decoration: line-through; }
        """;
}
