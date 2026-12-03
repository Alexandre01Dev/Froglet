using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Registry.Security;
using Froglet.Registry.Store;
using Froglet.Registry.Web;

namespace Froglet.Registry.Docs;

/// <summary>
/// The documentation of one published version (docs.rs's role), from the version's documentation package
/// (<see cref="FrogDocPackage"/>: <c>docs/</c> in the archive, the user's decision of 02/12): frogpkg validates it at
/// publish time and shows it with its own pages — the guide pages, the API reference by module with links between
/// symbols, a search, the examples. A job renders it once into blobs; the site wraps them in its frame. The AI mode
/// comes from the package as is: each page's Markdown, <c>api.json</c>, and an <c>llms.txt</c> per version, per package
/// and for the registry. A package published by a frog older than documentation packages gets the same, built from its
/// sources (<see cref="FrogDocModel"/>).
/// </summary>
public sealed class DocBuilder(RegistryService registry)
{
    /// <summary>The files a version's docs hold that the registry writes itself and readers never fetch directly.</summary>
    public static bool IsReserved(string path) => path.StartsWith('_');

    /// <summary>The content type a raw docs file is served with, or null when it is not served raw.</summary>
    public static string? ContentTypeOf(string path)
    {
        string extension = Path.GetExtension(path);
        return extension switch
        {
            ".md" => "text/markdown; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".txt" => "text/plain; charset=utf-8",
            ".flet" => "text/plain; charset=utf-8",
            _ => FrogDocPackage.ImageTypes.GetValueOrDefault(extension)
        };
    }

    /// <summary>The package of an archive: its own <c>docs/</c>, or one built from its sources when it has none.</summary>
    public static FrogDocPackage PackageOf(byte[] archive)
    {
        if (FrogDocPackage.FromArchive(archive) is { } shipped)
            return shipped;
        FrogDocModel model = FrogDocModel.FromArchive(archive);
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal) { ["api.json"] = model.ToJson() };
        List<object> pages = [];
        if (model.Readme is not null)
        {
            files["index.md"] = Encoding.UTF8.GetBytes(model.Readme);
            pages.Add(new { path = "index.md", title = FrogDocPackage.TitleOf(model.Readme, model.Name) });
        }
        files[FrogDocPackage.ManifestName] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = FrogDocPackage.FormatName,
            package = new { name = model.Name, version = model.Version },
            pages,
            api = "api.json",
        });
        return FrogDocPackage.Parse(files);
    }

    /// <summary>Renders and stores the docs of <paramref name="name"/> <paramref name="version"/>.</summary>
    public async Task BuildAsync(string name, string version, CancellationToken cancellation = default)
    {
        VersionRecord record = await registry.Repository.VersionAsync(name, version, cancellation).ConfigureAwait(false) ??
            throw new InvalidOperationException($"{name} {version} is not in the store.");
        byte[] archive = await registry.Blobs.GetAsync(RegistryService.ArchiveKey(record.Entry.Integrity), cancellation).ConfigureAwait(false) ??
            throw new InvalidOperationException($"The archive of {name} {version} is missing from the blob store.");
        FrogDocPackage package = PackageOf(archive);
        RunnableClosure closure = await registry.RunnableAsync(name, version, cancellation).ConfigureAwait(false);
        DocSite site = new(package, $"/docs/{name}/{version}/", new RunnableExample(name, version, closure.Runnable, closure.Reason));

        Dictionary<string, (byte[] Bytes, string Type)> files = new(StringComparer.Ordinal);
        // The AI mode, from the package as is.
        foreach (FrogDocPage page in package.Pages)
            files[page.Path] = (Encoding.UTF8.GetBytes(page.Markdown), "text/markdown; charset=utf-8");
        foreach (FrogDocExample example in package.Examples)
            files[example.Path] = (Encoding.UTF8.GetBytes(example.Text), "text/plain; charset=utf-8");
        foreach ((string path, byte[] bytes) in package.Images)
            files[path] = (bytes, FrogDocPackage.ImageTypes[Path.GetExtension(path)]);
        if (package.ApiJson is not null)
            files["api.json"] = (package.ApiJson, "application/json; charset=utf-8");
        files["api.md"] = (Encoding.UTF8.GetBytes(site.ApiMarkdown()), "text/markdown; charset=utf-8");
        files["llms.txt"] = (Encoding.UTF8.GetBytes(LlmsTxt.ForVersion(package, registry.Options.PublicUrl)), "text/plain; charset=utf-8");

        // The registry's own rendering, wrapped in the site's frame when served; each page with its own navigation,
        // so the page being read is marked in it.
        void Rendered(string key, Html body, string url)
        {
            files[key] = (Encoding.UTF8.GetBytes(body.ToString()), "text/html; charset=utf-8");
            files["_nav/" + key[1..]] = (Encoding.UTF8.GetBytes(site.Navigation(url).ToString()), "text/html; charset=utf-8");
        }
        foreach (FrogDocPage page in package.Pages)
            Rendered("_page/" + page.Path + ".html", site.Page(page), site.PageUrl(page.Path));
        Rendered("_api/index.html", site.ApiIndex(), $"/docs/{name}/{version}/api/");
        foreach (FrogDocApiModule module in package.Modules)
            Rendered("_api/" + module.Name + ".html", site.Module(module), $"/docs/{name}/{version}/api/{Uri.EscapeDataString(module.Name)}");
        if (package.Examples.Count > 0)
            Rendered("_examples.html", site.Examples(), $"/docs/{name}/{version}/examples");
        files["_nav.html"] = (Encoding.UTF8.GetBytes(site.Navigation(null).ToString()), "text/html; charset=utf-8");
        files["_search.json"] = (site.SearchIndex(), "application/json; charset=utf-8");

        foreach ((string path, (byte[] bytes, string type)) in files)
            await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, path), bytes, type, BlobCache.Immutable, cancellation).ConfigureAwait(false);
        string listing = JsonSerializer.Serialize(new
        {
            files = files.Keys.Where(path => !IsReserved(path)).Order(StringComparer.Ordinal).ToArray(),
            first = package.Pages.FirstOrDefault()?.Path,
            modules = package.Modules.Select(module => module.Name).ToArray(),
        });
        await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, "_files.json"), Encoding.UTF8.GetBytes(listing),
            "application/json; charset=utf-8", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        await registry.Repository.SetDocStatusAsync(name, version, "built", cancellation).ConfigureAwait(false);
    }

    internal static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>What <c>_files.json</c> says about a version's docs.</summary>
public sealed record DocListing(string[] Files, string? First, string[] Modules)
{
    public static DocListing Read(byte[] json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        return new DocListing(
            root.GetProperty("files").EnumerateArray().Select(value => value.GetString()!).ToArray(),
            root.TryGetProperty("first", out JsonElement first) && first.ValueKind == JsonValueKind.String ? first.GetString() : null,
            root.GetProperty("modules").EnumerateArray().Select(value => value.GetString()!).ToArray());
    }
}

/// <summary>The rendering of one version's documentation package: pages, API reference, examples, search index.</summary>
public sealed class DocSite
{
    private readonly FrogDocPackage _package;
    private readonly string _base;
    private readonly Dictionary<string, FrogDocSymbol> _byName = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pages;
    private readonly MarkdownLinks _links;

    public DocSite(FrogDocPackage package, string basePath, RunnableExample? runnable = null)
    {
        _package = package;
        _base = basePath;
        foreach (FrogDocSymbol symbol in package.Symbols.Values)
            _byName.TryAdd(symbol.QualifiedName, symbol);
        _pages = package.Pages.Select(page => page.Path).ToHashSet(StringComparer.Ordinal);
        _links = new MarkdownLinks(SymbolUrl, null, null, _base) { Runnable = runnable };
    }

    /// <summary>A symbol's URL by id or qualified name, or null when the package has no such symbol.</summary>
    public string? SymbolUrl(string target)
    {
        FrogDocSymbol? symbol = _package.Symbols.GetValueOrDefault(target) ?? _byName.GetValueOrDefault(target);
        return symbol?.Module is null ? null : $"{_base}api/{Uri.EscapeDataString(symbol.Module)}#{Anchor(symbol)}";
    }

    public static string Anchor(FrogDocSymbol symbol) =>
        "sym-" + new string(symbol.QualifiedName.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-').ToArray()) +
        (symbol.Id.Contains('~') ? "-" + new string(symbol.Id[(symbol.Id.LastIndexOf('~') + 1)..].Where(char.IsAsciiLetterOrDigit).ToArray()) : "");

    /// <summary>The links of a page at <paramref name="pagePath"/>: other pages and the package's images, relative to it.</summary>
    private MarkdownLinks LinksFor(string pagePath)
    {
        string folder = pagePath.Contains('/') ? pagePath[..(pagePath.LastIndexOf('/') + 1)] : "";
        return _links with
        {
            Relative = url => RelativeUrl(folder, url),
            Image = url => Resolve(folder, url) is { } target && !target.Contains('#') && _package.Images.ContainsKey(target)
                ? _base + target
                : null,
        };
    }

    /// <summary>
    /// Where a link of a page goes: another page, an example or an image of the package, a fragment of this page; an
    /// absolute http(s) or mailto link is left to the Markdown filter (null); anything else relative goes nowhere
    /// (<c>#</c>), so no link of a page leaves the package. A README links to <c>docs/x.md</c>: that is the page <c>x.md</c>.
    /// </summary>
    private string? RelativeUrl(string folder, string url)
    {
        if (url.StartsWith('#'))
            return url.Length <= 100 && url.All(c => char.IsAsciiLetterOrDigit(c) || c is '#' or '-' or '_' or '.') ? url : "#";
        if (SafeUrl.External(url) is not null || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return null;
        string? target = Resolve(folder, url) ?? (url.StartsWith("docs/", StringComparison.Ordinal) ? Resolve(folder, url[5..]) : null);
        if (target is not null)
        {
            (string path, string fragment) = SplitFragment(target);
            if (_pages.Contains(path))
                return PageUrl(path) + fragment;
            if (_package.Images.ContainsKey(path) || _package.Examples.Any(example => example.Path == path))
                return _base + path;
        }
        return "#";
    }

    private static (string Path, string Fragment) SplitFragment(string target)
    {
        int hash = target.IndexOf('#');
        if (hash < 0)
            return (target, "");
        string fragment = target[hash..];
        return (target[..hash], fragment.All(c => char.IsAsciiLetterOrDigit(c) || c is '#' or '-' or '_' or '.') ? fragment : "");
    }

    /// <summary>A relative link of a page resolved against its folder, or null when it is not a plain relative path inside docs/.</summary>
    internal static string? Resolve(string folder, string url)
    {
        if (url.Length == 0 || url.Length > 300 || url.Contains(':') || url.StartsWith('/') || url.Contains('\\') || url.StartsWith('#') ||
            url.Any(char.IsControl) || url.Contains('?'))
            return null;
        string fragment = "";
        int hash = url.IndexOf('#');
        if (hash >= 0)
        {
            fragment = url[hash..];
            url = url[..hash];
        }
        List<string> segments = [.. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        foreach (string segment in url.Split('/'))
        {
            if (segment is "" or ".")
                continue;
            if (segment == "..")
            {
                if (segments.Count == 0)
                    return null; // above docs/: not the package's
                segments.RemoveAt(segments.Count - 1);
                continue;
            }
            segments.Add(segment);
        }
        string path = string.Join('/', segments);
        return FrogDocPackage.IsValidPath(path) ? path + fragment : null;
    }

    public Html Page(FrogDocPage page) => Html.Of($"<div class=\"prose\">{SafeMarkdown.Render(page.Markdown, LinksFor(page.Path))}</div>");

    /// <summary>The version's navigation, with <paramref name="current"/> (a URL of this version) marked.</summary>
    public Html Navigation(string? current)
    {
        Html Item(string url, Html label) =>
            Html.Of($"<li><a href=\"{url}\"{(url == current ? Html.Raw(" aria-current=\"page\"") : Html.Empty)}>{label}</a></li>");
        return Html.Of($"""
            <nav aria-label="Documentation">
              <form action="{_base}search" method="get" role="search"><label class="sr-only" for="doc-search">Search the docs</label><input id="doc-search" type="search" name="q" placeholder="Search the docs" maxlength="100"></form>
              {(_package.Pages.Count == 0 ? Html.Empty : Html.Of($"<h2>Guide</h2><ul>{Html.Join(_package.Pages.Select(page => Item(PageUrl(page.Path), Html.Encode(page.Title))))}</ul>"))}
              <h2>API</h2><ul>{Item(_base + "api/", Html.Raw("Overview"))}{Html.Join(_package.Modules.Select(module => Item($"{_base}api/{Uri.EscapeDataString(module.Name)}", Html.Of($"<code>{module.Name}</code>"))))}</ul>
              {(_package.Examples.Count == 0 ? Html.Empty : Html.Of($"<h2>More</h2><ul>{Item(_base + "examples", Html.Raw("Examples"))}</ul>"))}
              <h2>For AI agents</h2><ul><li><a href="{_base}llms.txt">llms.txt</a></li><li><a href="{_base}api.md">api.md</a></li><li><a href="{_base}api.json">api.json</a></li></ul>
            </nav>
            """);
    }

    /// <summary>A page's URL: its path without <c>.md</c>, each segment escaped.</summary>
    public string PageUrl(string path) => _base + string.Join('/', path[..^3].Split('/').Select(Uri.EscapeDataString));

    public Html ApiIndex() => Html.Of($"""
        <h1>API of <span class="mono">{_package.Name}</span> <span class="pill">{_package.Version}</span></h1>
        {(_package.Modules.Count == 0 ? Layout.Empty("No symbol", "This package documents no module.") : Html.Of($"<ul class=\"list\">{Html.Join(_package.Modules.Select(module => Html.Of($"<li><span><span class=\"kind kind-module\">module</span> <a class=\"name\" href=\"{_base}api/{Uri.EscapeDataString(module.Name)}\">{module.Name}</a></span><span class=\"muted\">{FirstLine(module.Doc)}</span></li>")))}</ul>"))}
        """);

    public Html Module(FrogDocApiModule module) => Html.Of($"""
        <h1><span class="kind kind-module">module</span> <span class="mono">{module.Name}</span></h1>
        <div class="prose">{SafeMarkdown.Render(module.Doc, _links)}</div>
        {(module.Items.Count == 0 ? Layout.Empty("Nothing exported", "This module exports no symbol.") : Html.Empty)}
        {Html.Join(module.Items.Select(id => _package.Symbols.TryGetValue(id, out FrogDocSymbol? symbol) ? Symbol(symbol, 2) : Html.Empty))}
        """);

    /// <summary>The kind as a CSS class suffix: one of frog-docs' kinds, else plain.</summary>
    private static string KindClass(string kind) =>
        kind.All(char.IsAsciiLetterLower) && kind.Length <= 20 ? "kind kind-" + kind : "kind";

    private Html Symbol(FrogDocSymbol symbol, int level)
    {
        Html heading = Html.Raw("h" + Math.Min(level, 6));
        string anchor = Anchor(symbol);
        Html parameters = symbol.Params.Count == 0 ? Html.Empty : Html.Of($"""
            <div class="table-wrap"><table class="params"><thead><tr><th>Parameter</th><th>Type</th><th>Description</th></tr></thead><tbody>
            {Html.Join(symbol.Params.Select(parameter => Html.Of($"<tr><td>{parameter.Name}</td><td>{(parameter.Type is null ? Html.Empty : Html.Of($"<code>{FrogletHighlighter.Highlight(parameter.Type)}</code>"))}</td><td>{SafeMarkdown.Render(parameter.Doc, _links)}</td></tr>")))}
            </tbody></table></div>
            """);
        return Html.Of($"""
            <article class="symbol" id="{anchor}"{(level == 2 ? Html.Of($" data-toc=\"{symbol.Name}\"") : Html.Empty)}>
              <div class="symbol-head"><span class="{KindClass(symbol.Kind)}">{symbol.Kind}</span><{heading}>{symbol.Name}</{heading}><a class="anchor" href="#{anchor}" aria-label="Link to {symbol.QualifiedName}">{Icons.Link}</a></div>
              {(symbol.Signature is null ? Html.Empty : Html.Of($"<pre class=\"signature\"><code>{FrogletHighlighter.Highlight(symbol.Signature)}</code></pre>"))}
              <div class="prose">{SafeMarkdown.Render(symbol.Summary, _links)}{SafeMarkdown.Render(symbol.Doc, _links)}</div>
              {parameters}
              {(symbol.Returns is null ? Html.Empty : Html.Of($"<p><strong>Returns</strong> <code>{FrogletHighlighter.Highlight(symbol.Returns)}</code></p>"))}
              {(symbol.SourcePath is null ? Html.Empty : Html.Of($"<p class=\"source\">{symbol.SourcePath}{(symbol.Line is { } line ? ":" + line : "")}</p>"))}
              {Html.Join(symbol.Children.Select(child => _package.Symbols.TryGetValue(child, out FrogDocSymbol? member) && level < 5 ? Symbol(member, level + 1) : Html.Empty))}
            </article>
            """);
    }

    public Html Examples() => Html.Of($"""
        <h1>Examples</h1>
        {Html.Join(_package.Examples.Select(example => Html.Of($"<section class=\"prose\"><h2 id=\"{ExampleId(example.Path)}\">{example.Title}</h2><p class=\"source\"><a href=\"{_base}{example.Path}\">{example.Path}</a></p><pre><code>{(example.Path.EndsWith(".flet", StringComparison.Ordinal) ? FrogletHighlighter.Highlight(example.Text) : Html.Encode(example.Text))}</code></pre></section>")))}
        """);

    private static string ExampleId(string path) =>
        "example-" + new string(path.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());

    /// <summary>The search index: every page and symbol, with a short text, bounded.</summary>
    public byte[] SearchIndex()
    {
        List<SearchEntry> entries = [];
        foreach (FrogDocPage page in _package.Pages)
            entries.Add(new SearchEntry("page", page.Title, PageUrl(page.Path), Clip(page.Markdown, 400)));
        foreach (FrogDocSymbol symbol in _package.Symbols.Values.Where(symbol => symbol.Module is not null))
            entries.Add(new SearchEntry(symbol.Kind, symbol.QualifiedName, SymbolUrl(symbol.Id)!, Clip((symbol.Signature ?? "") + " " + (symbol.Summary ?? ""), 300)));
        return JsonSerializer.SerializeToUtf8Bytes(entries);
    }

    /// <summary>The API reference as one Markdown page, for AI agents.</summary>
    public string ApiMarkdown()
    {
        StringBuilder text = new();
        text.Append("# API of ").Append(_package.Name).Append(' ').Append(_package.Version).Append("\n\n");
        text.Append("Install: `frog add ").Append(_package.Name).Append('@').Append(_package.Version).Append("`\n\n");
        foreach (FrogDocApiModule module in _package.Modules)
        {
            text.Append("## Module `").Append(module.Name).Append("`\n\n");
            if (module.Doc is not null)
                text.Append(module.Doc).Append("\n\n");
            foreach (string id in module.Items)
            {
                if (_package.Symbols.TryGetValue(id, out FrogDocSymbol? symbol))
                    AppendSymbol(text, symbol, "###", 0);
            }
        }
        return text.ToString();
    }

    private void AppendSymbol(StringBuilder text, FrogDocSymbol symbol, string heading, int depth)
    {
        text.Append(heading).Append(' ').Append(symbol.Kind).Append(" `").Append(symbol.QualifiedName).Append("`\n\n");
        if (symbol.Signature is not null)
            text.Append("```froglet\n").Append(symbol.Signature).Append("\n```\n\n");
        if (symbol.Summary is not null)
            text.Append(symbol.Summary).Append("\n\n");
        if (symbol.Doc is not null)
            text.Append(symbol.Doc).Append("\n\n");
        foreach (string child in symbol.Children)
        {
            if (depth < 4 && _package.Symbols.TryGetValue(child, out FrogDocSymbol? member))
                AppendSymbol(text, member, heading + "#", depth + 1);
        }
    }

    private static string FirstLine(string? text) => text is null ? "" : Clip(text.Split('\n')[0], 160);

    private static string Clip(string text, int length)
    {
        string line = DocBuilder.OneLine(text);
        return line.Length > length ? line[..length] + "…" : line;
    }
}

/// <summary>One entry of a version's search index.</summary>
public sealed record SearchEntry(string Kind, string Title, string Url, string Text);

/// <summary>The docs search, on the server (the site runs no script): titles first, then text, case- and accent-insensitive.</summary>
public static class DocSearch
{
    public const int MaxResults = 50;

    public static IReadOnlyList<SearchEntry> Find(IReadOnlyList<SearchEntry> entries, string query)
    {
        string needle = FrogText.Fold(query.Trim());
        if (needle.Length == 0)
            return [];
        return entries
            .Select(entry => (entry, score: FrogText.Fold(entry.Title) == needle ? 3
                : FrogText.Fold(entry.Title).Contains(needle, StringComparison.Ordinal) ? 2
                : FrogText.Fold(entry.Text).Contains(needle, StringComparison.Ordinal) ? 1 : 0))
            .Where(pair => pair.score > 0)
            .OrderByDescending(pair => pair.score).ThenBy(pair => pair.entry.Title, StringComparer.Ordinal)
            .Take(MaxResults).Select(pair => pair.entry).ToList();
    }

    public static Html Render(IReadOnlyList<SearchEntry> entries, string query)
    {
        IReadOnlyList<SearchEntry> hits = Find(entries, query);
        // Every URL in the index was written by DocSite (the version's own paths); still, only local paths are linked.
        return Html.Of($"""
            <h1>Results for “{query}”</h1>
            <p class="muted">{FrogFormat.Count(hits.Count, "result", "results")}</p>
            {(hits.Count == 0 ? Layout.Empty("Nothing matches", "Try a symbol's name or a word of a page.") : Html.Empty)}
            <ul class="search-results">{Html.Join(hits.Where(hit => hit.Url.StartsWith("/docs/", StringComparison.Ordinal)).Select(hit =>
                Html.Of($"<li><span class=\"kind{(hit.Kind == "page" ? "" : " kind-" + (hit.Kind.All(char.IsAsciiLetterLower) ? hit.Kind : "x"))}\">{hit.Kind}</span> <a class=\"mono\" href=\"{hit.Url}\">{hit.Title}</a><span class=\"snippet\">{hit.Text}</span></li>")))}</ul>
            """);
    }
}

/// <summary>
/// <c>llms.txt</c> (llmstxt.org): a short Markdown index an AI reads first. One per version, one per package, one for
/// the registry, each bounded so it stays small at any scale.
/// </summary>
public static class LlmsTxt
{
    public const int MaxPackagesListed = 1000;

    private static string Url(Uri? publicUrl, string path) => publicUrl is null ? path : new Uri(publicUrl, path).AbsoluteUri;

    public static string ForVersion(FrogDocPackage package, Uri? publicUrl)
    {
        string root = $"/docs/{package.Name}/{package.Version}/";
        StringBuilder text = new();
        text.Append("# ").Append(package.Name).Append(' ').Append(package.Version).Append('\n');
        text.Append("\nA Froglet library. Install it with `frog add ").Append(package.Name).Append("`.\n\n## Docs\n\n");
        foreach (FrogDocPage page in package.Pages.Take(200))
            text.Append("- [").Append(DocBuilder.OneLine(page.Title)).Append("](").Append(Url(publicUrl, root + page.Path)).Append(")\n");
        text.Append("- [API reference](").Append(Url(publicUrl, root + "api.md")).Append("): every module and symbol, with signatures\n");
        if (package.ApiJson is not null)
            text.Append("- [API model (JSON)](").Append(Url(publicUrl, root + "api.json")).Append("): frog-docs-model/1\n");
        if (package.Examples.Count > 0)
        {
            text.Append("\n## Examples\n\n");
            foreach (FrogDocExample example in package.Examples.Take(50))
                text.Append("- [").Append(DocBuilder.OneLine(example.Title)).Append("](").Append(Url(publicUrl, root + example.Path)).Append(")\n");
        }
        return text.ToString();
    }

    public static string ForPackage(string name, string? description, IReadOnlyList<VersionRecord> versions, Uri? publicUrl)
    {
        StringBuilder text = new();
        text.Append("# ").Append(name).Append('\n');
        if (description is not null)
            text.Append("\n> ").Append(DocBuilder.OneLine(description)).Append('\n');
        text.Append("\nA Froglet library on frogpkg. Install it with `frog add ").Append(name).Append("`.\n\n## Versions\n\n");
        foreach (VersionRecord version in versions.AsEnumerable().Reverse().Take(50))
        {
            text.Append("- [").Append(version.Version).Append("](").Append(Url(publicUrl, $"/docs/{name}/{version.Version}/llms.txt")).Append(')');
            if (version.Yanked)
                text.Append(": yanked, do not use");
            text.Append('\n');
        }
        return text.ToString();
    }

    public static string ForRegistry(IReadOnlyList<PackageSummary> popular, long total, Uri? publicUrl)
    {
        StringBuilder text = new();
        text.Append("# frogpkg\n\n> The package registry of Froglet: libraries installed with `frog add <name>`.\n\n");
        text.Append("## How to use it\n\n");
        text.Append("- [Search API](").Append(Url(publicUrl, "/api/v2/search?q=")).Append("): JSON, by name, keyword or description\n");
        text.Append("- Each package has `/docs/<name>/llms.txt`, and each version `/docs/<name>/<version>/llms.txt`, its pages in Markdown and `api.json`\n\n");
        text.Append("## Most used packages (").Append(Math.Min(popular.Count, MaxPackagesListed)).Append(" of ").Append(total).Append(")\n\n");
        foreach (PackageSummary package in popular.Take(MaxPackagesListed))
        {
            text.Append("- [").Append(package.Name).Append("](").Append(Url(publicUrl, $"/docs/{package.Name}/llms.txt")).Append(')');
            if (package.Description is not null)
                text.Append(": ").Append(DocBuilder.OneLine(package.Description));
            text.Append('\n');
        }
        return text.ToString();
    }
}
