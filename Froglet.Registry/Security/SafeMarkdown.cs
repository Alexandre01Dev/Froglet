using Froglet.Packages;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Registry.Security;

/// <summary>
/// Markdown from publishers (README, doc comments) turned into a tree the pages draw (<see cref="Model"/>), which cannot
/// run script (DESIGN-FROGPKG.md F11). Safe by construction rather than by a blacklist:
/// <list type="bullet">
/// <item>raw HTML is disabled in the parser, so <c>&lt;script&gt;</c>, <c>&lt;img onerror&gt;</c> and every other tag a
/// publisher writes come out as text;</item>
/// <item>the tree has a closed list of kinds, and the page writes every string in it as a text node or an attribute
/// value: nothing a publisher writes can become markup;</item>
/// <item>every link and image URL is checked in the syntax tree: only <c>http</c>, <c>https</c>, <c>mailto</c> and plain
/// relative paths survive, the rest becomes <c>#</c>;</item>
/// <item>images are not loaded from other hosts (the reader's address and the time they read stay theirs): an image
/// becomes a link to it, unless the documentation resolver made it a path of the registry's own;</item>
/// <item>links get <c>rel="nofollow noopener noreferrer ugc"</c>;</item>
/// <item>the input and the tree are bounded (<see cref="MaxInputChars"/>, <see cref="MaxModelNodes"/>).</item>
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
        // Frogdoc Markdown (Docs/FROGDOC-MARKDOWN.md): GitHub's alerts as admonitions, ::: containers for tabs.
        .UseAlertBlocks()
        .UseCustomContainers()
        .Build();

    /// <summary>The most images a document shows; past them, an image is a link to it.</summary>
    public const int MaxImages = 32;

    /// <summary>The address of a badge (Docs/FROGDOC-MARKDOWN.md, « Badges »): drawn by the page, nothing fetched.</summary>
    internal const string BadgeScheme = "badge:";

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
        int images = 0;
        foreach (MarkdownObject node in root.Descendants().ToArray())
        {
            switch (node)
            {
                case LinkInline { IsImage: true } badge when badge.Url?.StartsWith(BadgeScheme, StringComparison.Ordinal) == true:
                    // Drawn by the page from its text (ModelBuilder): no address is ever followed or fetched.
                    break;
                case LinkInline { IsImage: true } image:
                    if (images < MaxImages && links?.Image?.Invoke(image.Url ?? "") is { } local)
                    {
                        // An image the package ships, served by the registry itself: shown.
                        image.Url = local;
                        images++;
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
                    // surface is a closed choice: only "console" exists, anything else is shown as not runnable here. A frog
                    // command run on the block (frog=…) is code with its output, never run by the page.
                    fenced.Info = "froglet";
                    if (FrogRunnableExamples.IsCommand(fenced.Arguments ?? ""))
                        break;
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
}

/// <summary>
/// How a documentation package's links resolve: <see cref="Symbol"/> maps a symbol id or qualified name to its URL,
/// <see cref="Relative"/> a relative link (another page) to its URL, <see cref="Image"/> a relative image the package
/// ships to the registry's URL for it. Each returns null when it does not apply. <see cref="ImagePrefix"/> is the path
/// every resolved image starts with (the version's docs folder): an image elsewhere stays a link.
/// </summary>
public sealed record MarkdownLinks(
    Func<string, string?>? Symbol, Func<string, string?>? Relative, Func<string, string?>? Image, string? ImagePrefix)
{
    /// <summary>The package version a page's <c>froglet run</c> examples run against, and whether they can.</summary>
    public RunnableExample? Runnable { get; init; }

    /// <summary>
    /// What the page knows of the version, for badges without text (<c>![](badge:version)</c>): <c>version</c>,
    /// <c>license</c>, <c>downloads</c>. A badge naming anything else shows nothing.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Facts { get; init; }
}

/// <summary>A package version whose examples may run in the reader's browser, or the reason they cannot.</summary>
public sealed record RunnableExample(string Package, string Version, bool Runnable, string? Reason);
