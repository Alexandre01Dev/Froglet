using Froglet.Packages;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Registry.Security;

/// <summary>
/// Markdown from publishers (README, doc comments) turned into HTML that cannot run script (DESIGN-FROGPKG.md F11).
/// Safe by construction rather than by a blacklist:
/// <list type="bullet">
/// <item>raw HTML is disabled in the parser, so <c>&lt;script&gt;</c>, <c>&lt;img onerror&gt;</c> and every other tag a
/// publisher writes come out as escaped text;</item>
/// <item>every link and image URL is checked in the syntax tree before rendering: only <c>http</c>, <c>https</c>,
/// <c>mailto</c> and plain relative paths survive, the rest becomes <c>#</c>;</item>
/// <item>images are not loaded from other hosts (the reader's address and the time they read stay theirs): an image
/// becomes a link to it;</item>
/// <item>links get <c>rel="nofollow noopener noreferrer ugc"</c>;</item>
/// <item>the input is bounded, and the output is checked once more against the tags Markdig is known to write
/// (<see cref="IsWithinAllowedTags(string)"/>): an unexpected tag fails closed to escaped text.</item>
/// </list>
/// The page's Content-Security-Policy forbids inline script as a last net.
/// </summary>
public static partial class SafeMarkdown
{
    public const int MaxInputChars = 512 * 1024;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseAutoLinks()
        .UseEmphasisExtras()
        .UseTaskLists()
        .UseAutoIdentifiers(Markdig.Extensions.AutoIdentifiers.AutoIdentifierOptions.GitHub)
        .Build();

    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "em", "strong", "del", "ins", "sub", "sup", "mark", "code",
        "pre", "blockquote", "ul", "ol", "li", "a", "table", "thead", "tbody", "tr", "th", "td", "input", "span"
    };

    /// <summary>Renders untrusted Markdown to HTML safe to place in a page.</summary>
    public static Html Render(string? markdown) => Render(markdown, null);

    /// <summary>
    /// Renders untrusted Markdown with the links of a documentation package resolved by <paramref name="links"/>:
    /// <c>sym:</c> links (and <c>[`name`]</c>) to symbols, relative links to other pages, and images the package ships.
    /// What the resolver does not recognise stays as it would without it (filtered, images as links).
    /// </summary>
    public static Html Render(string? markdown, MarkdownLinks? links)
    {
        if (string.IsNullOrEmpty(markdown))
            return Html.Empty;
        if (markdown.Length > MaxInputChars)
            markdown = markdown[..MaxInputChars];
        if (links?.Symbol is not null)
            markdown = SymbolShortcuts(markdown);
        MarkdownDocument document = Markdown.Parse(markdown, Pipeline);
        Neutralize(document, links);

        using StringWriter writer = new();
        HtmlRenderer renderer = new(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        writer.Flush();
        string html = HighlightFroglet(writer.ToString());
        if (!IsWithinAllowedTags(html, links?.ImagePrefix))
            return Html.Of($"<pre>{markdown}</pre>");
        // Checked: what follows only wraps the checked blocks in the registry's own markup.
        return Html.Raw(Examples(html, links?.Runnable));
    }

    [GeneratedRegex("<pre><code class=\"language-(?:froglet|flet)( runnable(?:-elsewhere)?(?: values-off)?)?\">(.*?)</code></pre>", RegexOptions.Singleline)]
    private static partial Regex FrogletBlock();

    [GeneratedRegex("<pre><code class=\"language-froglet runnable(-elsewhere)?( values-off)?\">(.*?)</code></pre>", RegexOptions.Singleline)]
    private static partial Regex RunnableBlock();

    [GeneratedRegex("<pre><code class=\"language-output\">(.*?)</code></pre>", RegexOptions.Singleline)]
    private static partial Regex OutputBlock();

    /// <summary>
    /// A <c>froglet run</c> block becomes a runnable example: the code, then a Run bar the page's script reveals (hidden
    /// without it: Run, and Edit, which opens the editor), or the reason the package cannot run in a browser. An example
    /// asking for an output surface this site does not have (<c>surface=…</c> other than <c>console</c>) says so. An
    /// <c>output</c> block is the recorded output (checked by frog publish), labelled. Without
    /// <paramref name="runnable"/> the block stays plain code.
    /// </summary>
    private static string Examples(string html, RunnableExample? runnable)
    {
        html = OutputBlock().Replace(html, match =>
            "<div class=\"expected-output\"><div class=\"label\">Expected output</div><pre><code>" + match.Groups[1].Value + "</code></pre></div>");
        return RunnableBlock().Replace(html, match =>
        {
            string code = "<pre><code class=\"language-froglet\">" + match.Groups[3].Value + "</code></pre>";
            // The author may keep a run's values off this example (values=off on the fence).
            string values = match.Groups[2].Success ? " data-values=\"off\"" : "";
            if (runnable is null)
                return code;
            if (match.Groups[1].Success)
                return Html.Of($"<div class=\"runnable\">{Html.Raw(code)}<p class=\"run-note\">This example needs an output this site cannot show yet.</p></div>").ToString();
            if (!runnable.Runnable)
                return Html.Of($"<div class=\"runnable\">{Html.Raw(code)}<p class=\"run-note\">Not runnable in the browser: {runnable.Reason ?? "unknown reason"}</p></div>").ToString();
            return Html.Of($"""
                <div class="runnable" data-froglet-run data-package="{runnable.Package}" data-version="{runnable.Version}" data-surface="console"{Html.Raw(values)}>{Html.Raw(code)}<div class="run-bar" hidden><button type="button" class="btn btn-primary btn-sm" data-run>Run</button><button type="button" class="btn btn-sm" data-edit>Edit</button><span class="muted">Runs in your browser, isolated from this site. Nothing is downloaded until you run or edit.</span></div></div>
                """).ToString();
        });
    }

    /// <summary>
    /// Fenced <c>froglet</c> blocks coloured by <see cref="Web.FrogletHighlighter"/>: their text (escaped by Markdig) is
    /// decoded, tokenised and encoded again piece by piece, so nothing but the highlighter's spans becomes markup.
    /// </summary>
    private static string HighlightFroglet(string html) => FrogletBlock().Replace(html, match =>
        "<pre><code class=\"language-froglet" + match.Groups[1].Value + "\">" +
        Web.FrogletHighlighter.Highlight(System.Net.WebUtility.HtmlDecode(match.Groups[2].Value)) + "</code></pre>");

    /// <summary><c>[`json.quote`]</c> → <c>[`json.quote`](sym:json.quote)</c>, outside fenced code blocks.</summary>
    internal static string SymbolShortcuts(string markdown)
    {
        StringBuilder result = new(markdown.Length);
        bool fenced = false;
        foreach (string line in markdown.Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal) || line.TrimStart().StartsWith("~~~", StringComparison.Ordinal))
                fenced = !fenced;
            result.Append(fenced ? line : Shortcut().Replace(line, match => $"[`{match.Groups[1].Value}`](sym:{match.Groups[1].Value})")).Append('\n');
        }
        return result.ToString(0, Math.Max(0, result.Length - 1));
    }

    [GeneratedRegex(@"\[`([A-Za-z_][A-Za-z0-9_.~:]{0,200})`\](?![\(\[:])")]
    private static partial Regex Shortcut();

    private static void Neutralize(MarkdownObject root, MarkdownLinks? links)
    {
        foreach (MarkdownObject node in root.Descendants().ToArray())
        {
            switch (node)
            {
                case LinkInline { IsImage: true } image:
                    if (links?.Image?.Invoke(image.Url ?? "") is { } local)
                    {
                        // An image the package ships, served by the registry itself: shown.
                        image.Url = local;
                        break;
                    }
                    // Anything else becomes a link to it, with its alt text as the label.
                    image.IsImage = false;
                    image.Url = links?.Relative?.Invoke(image.Url ?? "") ?? Allowed(image.Url);
                    if (image.FirstChild is null)
                        image.AppendChild(new LiteralInline("image"));
                    SetRel(image);
                    break;
                case LinkInline link when link.Url?.StartsWith("sym:", StringComparison.Ordinal) == true:
                    if (links?.Symbol?.Invoke(link.Url[4..]) is { } target)
                    {
                        link.Url = target;
                    }
                    else
                    {
                        // A link to a symbol that does not exist: its text, marked.
                        link.Url = "#";
                        link.GetAttributes().AddClass("broken");
                    }
                    break;
                case LinkInline link:
                    link.Url = links?.Relative?.Invoke(link.Url ?? "") ?? Allowed(link.Url);
                    SetRel(link);
                    break;
                case FencedCodeBlock fenced when fenced.Info is "froglet" or "flet" &&
                                                 (fenced.Arguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("run"):
                    // Marked here, in the tree; turned into a runnable example after the output is checked. The
                    // surface is a closed choice: only "console" exists, anything else is shown as not runnable here.
                    fenced.Info = "froglet";
                    fenced.GetAttributes().AddClass(FrogRunnableExamples.SurfaceOf(fenced.Arguments ?? "") == "console" ? "runnable" : "runnable-elsewhere");
                    if (!FrogRunnableExamples.ShowsValues(fenced.Arguments ?? ""))
                        fenced.GetAttributes().AddClass("values-off");
                    break;
                case AutolinkInline autolink:
                    if (Allowed(autolink.Url) == "#")
                    {
                        // An autolink to something unsafe is shown as its text.
                        LiteralInline text = new(autolink.Url);
                        autolink.ReplaceBy(text);
                    }
                    break;
            }
        }
    }

    private static void SetRel(LinkInline link)
    {
        HtmlAttributes attributes = link.GetAttributes();
        attributes.AddPropertyIfNotExist("rel", "nofollow noopener noreferrer ugc");
        link.SetAttributes(attributes);
        link.Title = link.Title is { Length: > 300 } title ? title[..300] : link.Title;
    }

    /// <summary>The URL if a reader may follow it, else <c>#</c>.</summary>
    internal static string Allowed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2048)
            return "#";
        string trimmed = url.Trim();
        if (trimmed.Any(char.IsControl))
            return "#";
        if (trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return trimmed.Length > 7 && trimmed.IndexOf(':', 7) < 0 ? trimmed : "#";
        if (SafeUrl.External(trimmed) is { } external)
            return external;
        // Relative: a fragment or a path, never a scheme of any kind (a colon before the first '/', '?' or '#'),
        // never protocol-relative ("//host"), never a backslash some browsers read as '/'.
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.Contains('\\'))
            return "#";
        int colon = trimmed.IndexOf(':');
        int end = trimmed.IndexOfAny(['/', '?', '#']);
        if (colon >= 0 && (end < 0 || colon < end))
            return "#";
        return trimmed;
    }

    /// <summary>Whether every tag in <paramref name="html"/> is one Markdig writes for the constructs allowed.</summary>
    internal static bool IsWithinAllowedTags(string html) => IsWithinAllowedTags(html, null);

    /// <summary>
    /// As above; with <paramref name="imagePrefix"/>, an <c>img</c> whose <c>src</c> starts with it (a path of the
    /// registry, written by the resolver, never by the publisher) is allowed too.
    /// </summary>
    internal static bool IsWithinAllowedTags(string html, string? imagePrefix)
    {
        int index = 0;
        while ((index = html.IndexOf('<', index)) >= 0)
        {
            int start = index + 1;
            if (start < html.Length && html[start] == '/')
                start++;
            int end = start;
            while (end < html.Length && char.IsAsciiLetterOrDigit(html[end]))
                end++;
            string tag = html[start..end];
            int close = html.IndexOf('>', end);
            if (close < 0)
                return false;
            string attributes = html[end..close];
            if (tag == "img" && imagePrefix is not null)
            {
                // Markdig writes <img src="…" alt="…" />: the src must be the registry's own, nothing else may appear.
                if (!attributes.StartsWith(" src=\"" + imagePrefix, StringComparison.Ordinal) ||
                    attributes.Contains(" on", StringComparison.OrdinalIgnoreCase) || attributes.Contains("style", StringComparison.OrdinalIgnoreCase) ||
                    attributes.Contains("srcset", StringComparison.OrdinalIgnoreCase) || attributes.Contains("javascript:", StringComparison.OrdinalIgnoreCase))
                    return false;
                index = close + 1;
                continue;
            }
            if (!AllowedTags.Contains(tag))
                return false;
            // The one style Markdig writes: a table cell's alignment.
            foreach (string alignment in (string[])["text-align: left;", "text-align: right;", "text-align: center;"])
                attributes = attributes.Replace(" style=\"" + alignment + "\"", "", StringComparison.Ordinal);
            // Markdig writes only these attributes; an event handler or a style could only come from a defect.
            if (attributes.Contains(" on", StringComparison.OrdinalIgnoreCase) ||
                attributes.Contains("style", StringComparison.OrdinalIgnoreCase) ||
                attributes.Contains("javascript:", StringComparison.OrdinalIgnoreCase) ||
                attributes.Contains("src=", StringComparison.OrdinalIgnoreCase))
                return false;
            index = close + 1;
        }
        return true;
    }
}

/// <summary>
/// How a documentation package's links resolve: <see cref="Symbol"/> maps a symbol id or qualified name to its URL,
/// <see cref="Relative"/> a relative link (another page) to its URL, <see cref="Image"/> a relative image the package
/// ships to the registry's URL for it. Each returns null when it does not apply. <see cref="ImagePrefix"/> is the path
/// every resolved image starts with (the version's docs folder), checked again on the output.
/// </summary>
public sealed record MarkdownLinks(
    Func<string, string?>? Symbol, Func<string, string?>? Relative, Func<string, string?>? Image, string? ImagePrefix)
{
    /// <summary>The package version a page's <c>froglet run</c> examples run against, and whether they can.</summary>
    public RunnableExample? Runnable { get; init; }
}

/// <summary>A package version whose examples may run in the reader's browser, or the reason they cannot.</summary>
public sealed record RunnableExample(string Package, string Version, bool Runnable, string? Reason);
