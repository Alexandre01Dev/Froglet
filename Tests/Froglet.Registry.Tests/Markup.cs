using System.Text.RegularExpressions;
using Froglet.Registry.Security;
using Froglet.Registry.Web;
using static Froglet.Registry.Web.SiteModels;

namespace Froglet.Registry.Tests;

/// <summary>
/// The site's own components drawing what the tests give them: a publisher's Markdown as the docs page shows it, and
/// pages without their class names (MOSS hashes them), so that tests read the markup and not the style.
/// </summary>
internal static partial class Markup
{
    /// <summary>The HTML of a docs page whose content is <paramref name="doc"/>, as ui/docs.fletx draws it.</summary>
    public static string Doc(Md? doc) => Docs(new DocBody("page", "/docs/p/1.0.0/") { Doc = doc });

    /// <summary>The HTML of a docs page of <paramref name="body"/>, with its navigation if given, and its "On this page".</summary>
    public static string Docs(DocBody body, DocNav? navigation = null) =>
        SiteUi.Default.Body("DocsPage", new DocsModel(new Chrome("", null), "p", "1.0.0", "/packages/p", "/docs/p/versions.html",
            navigation?.Marking(body.Url), body, Pages.OnThisPage(body)));

    /// <summary>
    /// The article a publisher's <paramref name="markdown"/> becomes, without class names: the page's own frame
    /// (header, crumbs, footer) left out, so that what is checked is only what the publisher's text produced.
    /// </summary>
    public static string Markdown(string markdown, MarkdownLinks? links = null) => Article(Doc(SafeMarkdown.Model(markdown, links)));

    /// <summary>The content of a docs page, without its frame and without class names.</summary>
    public static string Article(string html)
    {
        string page = Bare(html);
        const string Start = "other versions</a></div>";
        int start = page.IndexOf(Start, StringComparison.Ordinal);
        int end = page.LastIndexOf("</article>", StringComparison.Ordinal);
        if (start < 0 || end < start)
            throw new InvalidOperationException("The docs page changed shape: " + page);
        return page[(start + Start.Length)..end];
    }

    /// <summary>The text around the first <paramref name="needle"/> of <paramref name="html"/>, for a test's message.</summary>
    public static string Around(string html, string needle, int width = 400)
    {
        int at = html.IndexOf(needle, StringComparison.Ordinal);
        if (at < 0)
            return $"no {needle} in {html[..Math.Min(html.Length, width * 4)]}";
        return html[Math.Max(0, at - width)..Math.Min(html.Length, at + width)];
    }

    /// <summary>The markup without its class attributes.</summary>
    public static string Bare(string html) => ClassAttribute().Replace(html, "");

    /// <summary>
    /// The markup without its class attributes but the colours of code, named as the editor names them
    /// (<c>tok-kw</c>, <c>tok-str</c>, <c>tok-num</c>, <c>tok-com</c>, <c>tok-type</c>, <c>tok-fn</c>, <c>tok-punct</c>, and for
    /// other languages <c>tok-const</c>, <c>tok-head</c>, <c>tok-strong</c>, <c>tok-em</c>, <c>tok-del</c>):
    /// what a test reads to check that code is coloured, and how.
    /// </summary>
    public static string Readable(string html) => ClassAttribute().Replace(html, match =>
        TokenClasses.Value.TryGetValue(match.Groups[1].Value, out string? name) ? $" class=\"{name}\"" : "");

    [GeneratedRegex(" class=\"([^\"]*)\"")]
    private static partial Regex ClassAttribute();

    /// <summary>The classes the components give each kind of token, found by drawing one token of each kind.</summary>
    private static readonly Lazy<Dictionary<string, string>> TokenClasses = new(() =>
    {
        string[] kinds = ["keyword", "string", "number", "comment", "type", "function", "punct", "constant", "heading", "strong", "emphasis", "deleted"];
        string page = Doc(new Md("doc") { Children = [new Md("code") { Tokens = kinds.Select((kind, index) => new Token(kind, "TOKEN" + index)).ToList() }] });
        Dictionary<string, string> classes = new(StringComparer.Ordinal);
        foreach (Match span in Regex.Matches(page, "<span class=\"([^\"]+)\">TOKEN([0-9]+)</span>"))
            classes[span.Groups[1].Value] = FrogletHighlighter.ClassOfKind(kinds[int.Parse(span.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)]);
        if (classes.Count != kinds.Length)
            throw new InvalidOperationException("The code's colours changed shape: " + page);
        return classes;
    });

    /// <summary>The tags a publisher's Markdown may produce in the page, the code blocks' copy buttons included.</summary>
    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "div", "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "em", "strong", "del", "ins", "sub", "sup", "mark", "code",
        "pre", "blockquote", "ul", "ol", "li", "a", "table", "thead", "tbody", "tr", "th", "td", "input", "span", "button",
        "svg", "path", "rect", "circle",
    };

    /// <summary>The attributes the Markdown components write; anything else (an event handler, a style) is refused.</summary>
    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.Ordinal)
    {
        "id", "href", "title", "rel", "type", "disabled", "checked", "aria-label", "aria-hidden", "focusable", "viewBox", "fill",
        "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "d", "x", "y", "width", "height", "rx", "cx", "cy", "r",
        "data-copy-code", "colspan", "align", "hidden", "data-froglet-run", "data-package", "data-version", "data-surface",
        "data-values", "data-run-bar", "data-run", "data-edit", "data-run-note", "alt",
        // Frogdoc Markdown's tabs (Docs/FROGDOC-MARKDOWN.md): marks app.js reads, and the tab list's roles.
        "data-tabs", "data-tab", "data-tab-label", "data-tab-list", "data-tab-button", "role",
    };

    /// <summary>
    /// Whether every tag of <paramref name="html"/> is one the Markdown components write, with only the attributes they
    /// write (no event handler, no style, no source) and no address a reader could not follow safely; an <c>img</c>
    /// only when its <c>src</c> starts with <paramref name="imagePrefix"/>, the registry's own path, and nothing else
    /// loads.
    /// </summary>
    public static bool IsInert(string html, string? imagePrefix = null)
    {
        foreach (Match tag in Tag().Matches(html))
        {
            string name = tag.Groups[1].Value;
            if (name != "img" && !AllowedTags.Contains(name))
                return false;
            if (name == "img" && imagePrefix is null)
                return false;
            foreach (Match attribute in Attribute().Matches(tag.Groups[2].Value))
            {
                string key = attribute.Groups[1].Value;
                string value = System.Net.WebUtility.HtmlDecode(attribute.Groups[2].Value).Trim();
                if (name == "img" && key == "src")
                {
                    if (!value.StartsWith(imagePrefix!, StringComparison.Ordinal))
                        return false;
                    continue;
                }
                if (!AllowedAttributes.Contains(key))
                    return false;
                if (key == "href" && !IsSafeAddress(value))
                    return false;
            }
        }
        // A '<' that is not a tag would be one the browser reads differently: the components escape every text.
        return !Tag().Replace(html, "").Contains('<');
    }

    /// <summary>An address of the web, a mail address, or a relative one: no other scheme, nothing protocol-relative.</summary>
    private static bool IsSafeAddress(string url)
    {
        if (url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\'))
            return false;
        if (url.StartsWith("https://", StringComparison.Ordinal) || url.StartsWith("http://", StringComparison.Ordinal) ||
            url.StartsWith("mailto:", StringComparison.Ordinal))
            return true;
        int colon = url.IndexOf(':');
        int end = url.IndexOfAny(['/', '?', '#']);
        return colon < 0 || (end >= 0 && end < colon); // a colon in a path, a query or a fragment is not a scheme
    }

    [GeneratedRegex("</?([A-Za-z][A-Za-z0-9-]*)((?:[^>\"]|\"[^\"]*\")*)/?>")]
    private static partial Regex Tag();

    [GeneratedRegex("([^\\s=/>]+)(?:=\"([^\"]*)\")?")]
    private static partial Regex Attribute();
}
