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

        (Dictionary<string, (byte[] Bytes, string Type)> files, byte[] listing) = Render(package, site, registry.Options.PublicUrl);
        foreach ((string path, (byte[] bytes, string type)) in files)
            await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, path), bytes, type, BlobCache.Immutable, cancellation).ConfigureAwait(false);
        await registry.Blobs.PutAsync(BlobKeys.Doc(name, version, "_files.json"), listing,
            "application/json; charset=utf-8", BlobCache.Immutable, cancellation).ConfigureAwait(false);
        await registry.Repository.SetDocStatusAsync(name, version, "built", cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Every file of a version's docs (the AI mode's Markdown and JSON, the site's models) and its <c>_files.json</c>:
    /// what <see cref="BuildAsync"/> stores, and what <see cref="BundledDocs"/> keeps in memory for the packages that
    /// ship with Froglet.
    /// </summary>
    public static (Dictionary<string, (byte[] Bytes, string Type)> Files, byte[] Listing) Render(
        FrogDocPackage package, DocSite site, Uri? publicUrl)
    {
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
        files["llms.txt"] = (Encoding.UTF8.GetBytes(LlmsTxt.ForVersion(package, publicUrl, site.UseLine)), "text/plain; charset=utf-8");

        // The registry's own models of the pages (Web/SiteModels), drawn in the site's frame when served (ui/docs.fletx).
        void Model(string key, SiteModels.DocBody body) =>
            files[key] = (JsonSerializer.SerializeToUtf8Bytes(body, ModelJson), "application/json; charset=utf-8");
        foreach (FrogDocPage page in package.Pages)
            Model("_page/" + page.Path + ".json", site.Page(page));
        Model("_api/index.json", site.ApiIndex());
        foreach (FrogDocApiModule module in package.Modules)
            Model("_api/" + module.Name + ".json", site.Module(module));
        if (package.Examples.Count > 0)
            Model("_examples.json", site.Examples());
        files["_nav.json"] = (JsonSerializer.SerializeToUtf8Bytes(site.Navigation(), ModelJson), "application/json; charset=utf-8");
        files["_search.json"] = (site.SearchIndex(), "application/json; charset=utf-8");

        byte[] listing = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = DocListing.CurrentFormat,
            files = files.Keys.Where(path => !IsReserved(path)).Order(StringComparer.Ordinal).ToArray(),
            first = package.Pages.FirstOrDefault()?.Path,
            modules = package.Modules.Select(module => module.Name).ToArray(),
        });
        return (files, listing);
    }

    /// <summary>How the models are written: as the site's pages read them (camelCase), nulls left out.</summary>
    public static readonly JsonSerializerOptions ModelJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = Web.SiteUi.JsonDepth,
    };

    internal static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// What <c>_files.json</c> says about a version's docs. <see cref="Format"/> is how its pages are stored: 0, HTML (a
/// registry before the .fletx site), or <see cref="CurrentFormat"/>, the site's models as JSON; docs of an older
/// format are built again before they are shown.
/// </summary>
public sealed record DocListing(string[] Files, string? First, string[] Modules, int Format = 0)
{
    public const int CurrentFormat = 1;

    public static DocListing Read(byte[] json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        return new DocListing(
            root.GetProperty("files").EnumerateArray().Select(value => value.GetString()!).ToArray(),
            root.TryGetProperty("first", out JsonElement first) && first.ValueKind == JsonValueKind.String ? first.GetString() : null,
            root.GetProperty("modules").EnumerateArray().Select(value => value.GetString()!).ToArray(),
            root.TryGetProperty("format", out JsonElement format) && format.ValueKind == JsonValueKind.Number ? format.GetInt32() : 0);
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

    /// <summary>What the AI pages say instead of the install line (a package that ships with Froglet), or null.</summary>
    public string? UseLine { get; init; }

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

    private static SiteModels.Md Doc(SiteModels.Md? doc) => doc ?? new SiteModels.Md("doc") { Children = [] };

    public SiteModels.DocBody Page(FrogDocPage page) =>
        new("page", PageUrl(page.Path)) { Doc = Doc(SafeMarkdown.Model(page.Markdown, LinksFor(page.Path))) };

    /// <summary>The version's navigation; <see cref="SiteModels.DocNav.Marking"/> marks the page being read.</summary>
    public SiteModels.DocNav Navigation() => new(
        _base + "search",
        _package.Pages.Select(page => new SiteModels.NavItem(page.Title, PageUrl(page.Path), false, false)).ToList(),
        [
            new SiteModels.NavItem("Overview", _base + "api/", false, false),
            .. _package.Modules.Select(module => new SiteModels.NavItem(module.Name, $"{_base}api/{Uri.EscapeDataString(module.Name)}", false, true)),
        ],
        _package.Examples.Count == 0 ? [] : [new SiteModels.NavItem("Examples", _base + "examples", false, false)],
        [new SiteModels.Link("llms.txt", _base + "llms.txt"), new SiteModels.Link("api.md", _base + "api.md"), new SiteModels.Link("api.json", _base + "api.json")]);

    /// <summary>A page's URL: its path without <c>.md</c>, each segment escaped.</summary>
    public string PageUrl(string path) => _base + string.Join('/', path[..^3].Split('/').Select(Uri.EscapeDataString));

    public SiteModels.DocBody ApiIndex() => new("api", _base + "api/")
    {
        Name = _package.Name,
        Version = _package.Version,
        Modules = _package.Modules.Select(module =>
            new SiteModels.ModuleRow(module.Name, $"{_base}api/{Uri.EscapeDataString(module.Name)}", FirstLine(module.Doc))).ToList(),
    };

    public SiteModels.DocBody Module(FrogDocApiModule module) => new("module", $"{_base}api/{Uri.EscapeDataString(module.Name)}")
    {
        Name = module.Name,
        Doc = Doc(SafeMarkdown.Model(module.Doc, _links)),
        Symbols = module.Items.Select(id => _package.Symbols.GetValueOrDefault(id)).OfType<FrogDocSymbol>().Select(symbol => Symbol(symbol, 2)).ToList(),
    };

    private static IReadOnlyList<SiteModels.Token> Code(string? code) => code is null ? [] : FrogletHighlighter.Tokens(code);

    private SiteModels.DocSymbol Symbol(FrogDocSymbol symbol, int level)
    {
        // The summary and the documentation as one article, as they read.
        List<SiteModels.Md> blocks =
        [
            .. SafeMarkdown.Model(symbol.Summary, _links)?.Children ?? [],
            .. SafeMarkdown.Model(symbol.Doc, _links)?.Children ?? [],
        ];
        return new SiteModels.DocSymbol(
            Anchor(symbol), symbol.Kind, symbol.Name, symbol.QualifiedName, Math.Min(level, 6),
            symbol.Signature is not null, Code(symbol.Signature),
            new SiteModels.Md("doc") { Children = blocks },
            symbol.Params.Select(parameter => new SiteModels.DocParam(parameter.Name, parameter.Type is not null, Code(parameter.Type),
                SafeMarkdown.Model(parameter.Doc, _links))).ToList(),
            symbol.Returns is not null, Code(symbol.Returns),
            symbol.SourcePath is null ? "" : symbol.SourcePath + (symbol.Line is { } line ? ":" + line : ""),
            level < 5
                ? symbol.Children.Select(child => _package.Symbols.GetValueOrDefault(child)).OfType<FrogDocSymbol>()
                    .Select(member => Symbol(member, level + 1)).ToList()
                : []);
    }

    public SiteModels.DocBody Examples() => new("examples", _base + "examples")
    {
        Examples = _package.Examples.Select(example => new SiteModels.DocExample(ExampleId(example.Path), example.Title, _base + example.Path,
            example.Path, example.Path.EndsWith(".flet", StringComparison.Ordinal)
                ? FrogletHighlighter.Tokens(example.Text)
                : [new SiteModels.Token("", example.Text)])).ToList(),
    };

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
        if (UseLine is not null)
            text.Append(UseLine).Append("\n\n");
        else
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

    /// <summary>The results page of <paramref name="query"/>. Every URL in the index was written by DocSite (the
    /// version's own paths); still, only local paths are linked.</summary>
    public static SiteModels.DocBody Model(IReadOnlyList<SearchEntry> entries, string query)
    {
        IReadOnlyList<SearchEntry> hits = Find(entries, query);
        return new SiteModels.DocBody("search", "")
        {
            Query = query,
            Count = FrogFormat.Count(hits.Count, "result", "results"),
            Hits = hits.Where(hit => hit.Url.StartsWith("/docs/", StringComparison.Ordinal))
                .Select(hit => new SiteModels.SearchHit(hit.Kind, hit.Title, hit.Url, hit.Text)).ToList(),
        };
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

    public static string ForVersion(FrogDocPackage package, Uri? publicUrl, string? use = null)
    {
        string root = $"/docs/{package.Name}/{package.Version}/";
        StringBuilder text = new();
        text.Append("# ").Append(package.Name).Append(' ').Append(package.Version).Append('\n');
        text.Append('\n').Append(use ?? $"A Froglet library. Install it with `frog add {package.Name}`.").Append("\n\n## Docs\n\n");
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
