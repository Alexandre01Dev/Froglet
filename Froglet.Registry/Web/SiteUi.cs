using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.StandardLibrary.Dom.Server;

namespace Froglet.Registry.Web;

/// <summary>
/// The site's pages: <c>ui/site.fletx</c> and the files it includes (components in .fletx, the look in site.moss),
/// compiled once when the registry starts and rendered on the server for each request (Froglet's
/// <see cref="FletServerPage"/>). Each page function takes its model as JSON (<c>ui/model.flet</c>; the C# shapes are
/// <see cref="SiteModels"/>) and answers the page's body; this class writes the head around it and serves
/// <c>site.css</c>, the style sheet MOSS compiles. Rendering on the server keeps what the site promised (DESIGN-FROGPKG
/// F2): every page is HTML from its first byte, works without script, and the page's CSP forbids inline script.
/// </summary>
public sealed class SiteUi
{
    /// <summary>
    /// How deep a model's JSON may nest: a Markdown model at its deepest (<see cref="Security.SafeMarkdown.MaxModelDepth"/>
    /// levels of lists, each a list, an item and their two arrays) inside a page's model. The default, 64, would refuse a
    /// README nested a dozen lists deep.
    /// </summary>
    public const int JsonDepth = 4 * Security.SafeMarkdown.MaxModelDepth + 64;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = JsonDepth };

    private readonly FletServerPage _page;

    private SiteUi(FletServerPage page)
    {
        _page = page;
        Css = page.StyleSheets.TryGetValue("site.css", out string? css)
            ? css
            : throw new InvalidOperationException("The site's pages include no site.moss.");
        CssBytes = Encoding.UTF8.GetBytes(Css);
        CssVersion = Convert.ToHexString(SHA256.HashData(CssBytes))[..12].ToLowerInvariant();
    }

    /// <summary>The style sheet of the pages (MOSS's CSS for site.moss).</summary>
    public string Css { get; }

    /// <summary>The style sheet as UTF-8.</summary>
    public byte[] CssBytes { get; }

    /// <summary>The first twelve hex digits of the style sheet's SHA-256: its URL's version.</summary>
    public string CssVersion { get; }

    /// <summary>The folder the pages' sources are read from: <c>ui</c> beside frogpkg.dll.</summary>
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "ui");

    private static readonly Lazy<SiteUi> Shared = new(() => Load(DefaultFolder));

    /// <summary>The pages compiled from <see cref="DefaultFolder"/>, once per process.</summary>
    public static SiteUi Default => Shared.Value;

    /// <summary>Compiles the pages of <paramref name="folder"/> (its site.fletx); throws when they do not compile.</summary>
    public static SiteUi Load(string folder) =>
        new(FletServerPage.Compile(Path.Combine(folder, "site.fletx"), [new Froglet.Moss.MossSourceModuleProvider()]));

    /// <summary>The model as the JSON a page function reads (camelCase members, as model.flet names them).</summary>
    public static string ToJson<T>(T model) => JsonSerializer.Serialize(model, Json);

    /// <summary>The body of the page <paramref name="function"/> draws for <paramref name="model"/>.</summary>
    public string Body<T>(string function, T model) => _page.Render(function, ToJson(model)).InnerHtml;

    /// <summary>
    /// A whole page: the head (title, the style sheet, the two scripts that enrich pages, the playground's meta when a
    /// page has runnable examples) and the body <paramref name="function"/> draws.
    /// </summary>
    public string Document<T>(string title, string function, T model, RunPage? run = null)
    {
        List<FletServerHeadElement> head =
        [
            FletServerHeadElement.Of("meta", ("name", "viewport"), ("content", "width=device-width, initial-scale=1")),
            FletServerHeadElement.Of("meta", ("name", "color-scheme"), ("content", "light dark")),
            FletServerHeadElement.Title(title + " · frogpkg"),
            FletServerHeadElement.Of("link", ("rel", "stylesheet"), ("href", "/static/site.css?v=" + CssVersion)),
            FletServerHeadElement.Of("link", ("rel", "alternate"), ("type", "text/plain"), ("title", "llms.txt"), ("href", "/llms.txt")),
            FletServerHeadElement.Of("script", ("src", Assets.Url("/static/theme-init.js", "theme-init.js"))),
            FletServerHeadElement.Of("script", ("src", Assets.Url("/static/app.js", "app.js")), ("defer", "")),
        ];
        if (run is not null)
        {
            head.Add(FletServerHeadElement.Of("meta", ("name", "froglet-run"), ("content", run.Host.Base), ("data-frames", run.Frames),
                ("data-size", run.Host.Size)));
        }
        return FletServerPage.Document(new FletServerHead("en", head), Body(function, model));
    }
}
