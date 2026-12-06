using Froglet.Packages;
using Froglet.Registry.Web;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Md = Froglet.Registry.Web.SiteModels.Md;

namespace Froglet.Registry.Security;

public static partial class SafeMarkdown
{
    /// <summary>The most nodes one document's model holds; the rest of a longer document is left out.</summary>
    public const int MaxModelNodes = 50_000;

    /// <summary>
    /// The deepest a document's model nests its lists, quotes, tables, emphasis and links: deeper, a node is left out
    /// (shown as "…"), so that neither the model nor the components that draw it recurse without bound.
    /// </summary>
    public const int MaxModelDepth = 32;

    /// <summary>
    /// Untrusted Markdown as the tree the pages draw (ui/markdown.fletx), never as HTML: parsed without raw HTML,
    /// neutralised in the syntax tree (checked addresses, images only from the package's own docs), then each node
    /// mapped to one of a closed list of kinds. Text stays text: nothing a publisher writes can reach the page as markup, since the tree has no kind for it
    /// and the page writes every string as a text node. A node of a kind this does not know is shown as its text.
    /// Returns null for no Markdown.
    /// </summary>
    public static Md? Model(string? markdown, MarkdownLinks? links)
    {
        if (string.IsNullOrEmpty(markdown))
            return null;
        if (markdown.Length > MaxInputChars)
            markdown = markdown[..MaxInputChars];
        if (links?.Symbol is not null)
            markdown = SymbolShortcuts(markdown);
        MarkdownDocument document;
        try
        {
            document = Markdown.Parse(markdown, Pipeline);
        }
        catch (ArgumentException)
        {
            // Markdig refuses Markdown nested past its own depth limit: the text as it was written, as code.
            return new Md("doc") { Children = [new Md("code") { Tokens = [new SiteModels.Token("", markdown)] }] };
        }
        Neutralize(document, links);
        ModelBuilder builder = new(links);
        return new Md("doc") { Children = builder.Blocks(document, tight: false) };
    }

    private sealed class ModelBuilder(MarkdownLinks? links)
    {
        private int _nodes;
        private int _depth;

        private Md Node(string kind)
        {
            _nodes++;
            return new Md(kind);
        }

        private bool Full => _nodes > MaxModelNodes;

        /// <summary>A node that holds others, one level deeper; past <see cref="MaxModelDepth"/>, "…" in its place.</summary>
        private Md Nested(Func<Md> node)
        {
            if (_depth >= MaxModelDepth)
                return Text("…");
            _depth++;
            try
            {
                return node();
            }
            finally
            {
                _depth--;
            }
        }

        public List<Md> Blocks(ContainerBlock container, bool tight)
        {
            List<Md> blocks = [];
            foreach (Block block in container)
            {
                if (Full)
                    break;
                // A tight list item's paragraphs are their inlines, without <p> (as Markdig writes them).
                if (tight && block is ParagraphBlock paragraph)
                    blocks.AddRange(Inlines(paragraph.Inline));
                else if (block is ContainerBlock other and not (ListBlock or QuoteBlock or Table))
                {
                    // A container of a kind the tree has not (Markdig's own groupings): its blocks in its place.
                    if (_depth >= MaxModelDepth)
                        continue;
                    _depth++;
                    try
                    {
                        blocks.AddRange(Blocks(other, tight));
                    }
                    finally
                    {
                        _depth--;
                    }
                }
                else if (Block(block) is { } node)
                    blocks.Add(node);
            }
            return blocks;
        }

        private Md? Block(Block block)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    return Node("heading") with
                    {
                        Level = Math.Clamp(heading.Level, 1, 6),
                        Id = heading.TryGetAttributes()?.Id,
                        Children = Inlines(heading.Inline),
                    };
                case ParagraphBlock paragraph:
                    return Node("para") with { Children = Inlines(paragraph.Inline) };
                case ListBlock list:
                    return Nested(() => ListOf(list));
                case QuoteBlock quote:
                    return Nested(() => Node("quote") with { Children = Blocks(quote, tight: false) });
                case ThematicBreakBlock:
                    return Node("rule");
                case Table table:
                    return Nested(() => TableOf(table));
                case CodeBlock code:
                    return Code(code);
                case LinkReferenceDefinitionGroup or LinkReferenceDefinition or BlankLineBlock:
                    return null;
                case LeafBlock leaf when leaf.Inline is not null:
                    return Node("para") with { Children = Inlines(leaf.Inline) };
                case LeafBlock leaf:
                    return Node("para") with { Children = [Text(Lines(leaf))] };
                default:
                    return null;
            }
        }

        private Md ListOf(ListBlock list)
        {
            bool tight = !list.IsLoose;
            List<Md> items = [];
            foreach (Block child in list)
            {
                if (Full)
                    break;
                if (child is ListItemBlock item)
                    items.Add(Node("item") with { Children = Blocks(item, tight) });
            }
            int start = list.IsOrdered && int.TryParse(list.OrderedStart, out int number) ? number : 1;
            return Node("list") with { Ordered = list.IsOrdered, Start = list.IsOrdered ? start : null, Children = items };
        }

        private static string Lines(LeafBlock leaf)
        {
            if (leaf.Lines.Count == 0)
                return "";
            System.Text.StringBuilder text = new();
            foreach (Markdig.Helpers.StringLine line in leaf.Lines.Lines.Take(leaf.Lines.Count))
                text.Append(line.Slice.ToString()).Append('\n');
            return text.ToString();
        }

        private Md Code(CodeBlock code)
        {
            string text = Lines(code);
            string info = code is FencedCodeBlock fenced ? fenced.Info ?? "" : "";
            string[] classes = code.TryGetAttributes()?.Classes?.ToArray() ?? [];
            bool froglet = info is "froglet" or "flet";
            // Any language the site knows is coloured (Froglet by the compiler's lexer, the others by TextMate grammars).
            IReadOnlyList<SiteModels.Token> tokens = froglet ? FrogletHighlighter.Tokens(text)
                : Web.Highlight.CodeHighlighter.Tokens(Web.Highlight.CodeHighlighter.ForFence(info), text);
            if (info == "output")
                return Node("output") with { Tokens = tokens };
            bool runnable = classes.Contains("runnable");
            bool elsewhere = classes.Contains("runnable-elsewhere");
            if (froglet && (runnable || elsewhere) && links?.Runnable is { } example)
            {
                SiteModels.Runnable run = elsewhere
                    ? new("note", "", "", false, "This example needs an output this site cannot show yet.")
                    : !example.Runnable
                        ? new("note", "", "", false, "Not runnable in the browser: " + (example.Reason ?? "unknown reason"))
                        : new("runnable", example.Package, example.Version, classes.Contains("values-off"), "");
                return Node("runnable") with { Tokens = tokens, Runnable = run, Lang = "froglet" };
            }
            return Node("code") with { Tokens = tokens, Lang = info.Length == 0 ? null : info };
        }

        private Md TableOf(Table table)
        {
            List<Md> rows = [];
            foreach (Block child in table)
            {
                if (child is not TableRow row)
                    continue;
                List<Md> cells = [];
                int column = 0;
                foreach (Block cellBlock in row)
                {
                    if (cellBlock is not TableCell cell)
                        continue;
                    int index = cell.ColumnIndex < 0 ? column : cell.ColumnIndex;
                    string? align = index < table.ColumnDefinitions.Count
                        ? table.ColumnDefinitions[index].Alignment switch
                        {
                            TableColumnAlign.Left => "left",
                            TableColumnAlign.Right => "right",
                            TableColumnAlign.Center => "center",
                            _ => null,
                        }
                        : null;
                    cells.Add(Node("cell") with { Header = row.IsHeader, Align = align, Children = Blocks(cell, tight: true) });
                    column++;
                }
                rows.Add(Node("row") with { Header = row.IsHeader, Children = cells });
            }
            return Node("table") with { Children = rows };
        }

        public List<Md> Inlines(ContainerInline? container)
        {
            List<Md> inlines = [];
            if (container is null)
                return inlines;
            foreach (Inline inline in container)
            {
                if (Full)
                    break;
                if (inline is ContainerInline group and not (EmphasisInline or LinkInline))
                {
                    // A grouping Markdig keeps for itself (a delimiter left unmatched): its contents in its place.
                    if (_depth >= MaxModelDepth)
                    {
                        Append(inlines, Text("…"));
                        continue;
                    }
                    _depth++;
                    try
                    {
                        foreach (Md child in Inlines(group))
                            Append(inlines, child);
                    }
                    finally
                    {
                        _depth--;
                    }
                }
                else if (Inline(inline) is { } node)
                {
                    Append(inlines, node);
                }
            }
            return inlines;
        }

        /// <summary>Adjacent texts as one text node, as the browser would have them.</summary>
        private static void Append(List<Md> inlines, Md node)
        {
            if (node.K == "text" && inlines.Count > 0 && inlines[^1].K == "text")
                inlines[^1] = inlines[^1] with { Text = inlines[^1].Text + node.Text };
            else
                inlines.Add(node);
        }

        private Md Text(string text) => Node("text") with { Text = text };

        private Md? Inline(Inline inline)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    return Text(literal.Content.ToString());
                case CodeInline code:
                    return Node("code-inline") with { Text = code.Content };
                case LineBreakInline lineBreak:
                    return lineBreak.IsHard ? Node("br") : Text("\n");
                case HtmlEntityInline entity:
                    return Text(entity.Transcoded.ToString());
                case HtmlInline html:
                    return Text(html.Tag);
                case TaskList task:
                    return Node("task") with { Checked = task.Checked };
                case EmphasisInline emphasis:
                    {
                        string kind = (emphasis.DelimiterChar, emphasis.DelimiterCount) switch
                        {
                            ('*' or '_', 1) => "em",
                            ('*' or '_', _) => "strong",
                            ('~', 1) => "sub",
                            ('~', _) => "del",
                            ('^', _) => "sup",
                            ('+', _) => "ins",
                            ('=', _) => "mark",
                            _ => "em",
                        };
                        return Nested(() => Node(kind) with { Children = Inlines(emphasis) });
                    }
                case LinkInline { IsImage: true } image:
                    {
                        // Only an image the resolver turned into the registry's own path survives as an image.
                        string url = image.Url ?? "";
                        if (links?.ImagePrefix is { } prefix && url.StartsWith(prefix, StringComparison.Ordinal))
                            return Nested(() => Node("image") with { Href = url, Children = Inlines(image) });
                        return Nested(() => Node("link") with { Href = Allowed(url), Rel = "nofollow noopener noreferrer ugc", Children = Inlines(image) });
                    }
                case LinkInline link:
                    {
                        HtmlAttributes? attributes = link.TryGetAttributes();
                        bool broken = attributes?.Classes?.Contains("broken") == true;
                        string? rel = attributes?.Properties?.FirstOrDefault(property => property.Key == "rel").Value;
                        return Nested(() => Node("link") with
                        {
                            Href = link.Url ?? "",
                            Title = string.IsNullOrEmpty(link.Title) ? null : link.Title,
                            Rel = rel,
                            Broken = broken ? true : null,
                            Children = Inlines(link),
                        });
                    }
                case AutolinkInline autolink:
                    {
                        string url = autolink.IsEmail ? "mailto:" + autolink.Url : autolink.Url;
                        return Node("link") with { Href = Allowed(url), Children = [Text(autolink.Url)] };
                    }
                default:
                    return null;
            }
        }
    }
}
