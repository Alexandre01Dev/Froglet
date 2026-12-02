using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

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
/// (<see cref="IsWithinAllowedTags"/>): an unexpected tag fails closed to escaped text.</item>
/// </list>
/// The page's Content-Security-Policy forbids inline script as a last net.
/// </summary>
public static class SafeMarkdown
{
    public const int MaxInputChars = 512 * 1024;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseAutoLinks()
        .UseEmphasisExtras()
        .UseTaskLists()
        .Build();

    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "p", "br", "hr", "h1", "h2", "h3", "h4", "h5", "h6", "em", "strong", "del", "ins", "sub", "sup", "mark", "code",
        "pre", "blockquote", "ul", "ol", "li", "a", "table", "thead", "tbody", "tr", "th", "td", "input", "span"
    };

    /// <summary>Renders untrusted Markdown to HTML safe to place in a page.</summary>
    public static Html Render(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
            return Html.Empty;
        if (markdown.Length > MaxInputChars)
            markdown = markdown[..MaxInputChars];
        MarkdownDocument document = Markdown.Parse(markdown, Pipeline);
        Neutralize(document);

        using StringWriter writer = new();
        HtmlRenderer renderer = new(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        writer.Flush();
        string html = writer.ToString();
        return IsWithinAllowedTags(html) ? Html.Raw(html) : Html.Of($"<pre>{markdown}</pre>");
    }

    private static void Neutralize(MarkdownObject root)
    {
        foreach (MarkdownObject node in root.Descendants().ToArray())
        {
            switch (node)
            {
                case LinkInline { IsImage: true } image:
                    // An image becomes a link to it, with its alt text as the label.
                    image.IsImage = false;
                    image.Url = Allowed(image.Url);
                    if (image.FirstChild is null)
                        image.AppendChild(new LiteralInline("image"));
                    SetRel(image);
                    break;
                case LinkInline link:
                    link.Url = Allowed(link.Url);
                    SetRel(link);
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
    internal static bool IsWithinAllowedTags(string html)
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
            if (!AllowedTags.Contains(tag))
                return false;
            int close = html.IndexOf('>', end);
            if (close < 0)
                return false;
            string attributes = html[end..close];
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
