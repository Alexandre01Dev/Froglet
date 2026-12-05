using System.Globalization;
using System.Text;

namespace Froglet.StandardLibrary.Dom.Server;

/// <summary>What a node of a server document is.</summary>
public enum FletServerNodeKind
{
    /// <summary>An element: a tag, attributes, children.</summary>
    Element,

    /// <summary>A text node.</summary>
    Text,

    /// <summary>A fragment: children without a parent element (a template's content).</summary>
    Fragment,

    /// <summary>
    /// Markup the host already rendered and vouches for (a sanitised README, say), written into the output as it is.
    /// Froglet code never makes one: only the host, through <see cref="FletServerDom.Trusted"/>.
    /// </summary>
    Trusted
}

/// <summary>
/// A node of a document built in memory while a <c>.fletx</c> page renders on a server (<see cref="FletServerDom"/>):
/// the few parts of the DOM std.ui and std.dom need, and HTML out.
/// </summary>
public sealed class FletServerNode
{
    private static readonly HashSet<string> VoidElements = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"
    };

    internal FletServerNode(FletServerNodeKind kind, string name = "", bool svg = false)
    {
        Kind = kind;
        Name = name;
        IsSvg = svg;
    }

    /// <summary>What the node is.</summary>
    public FletServerNodeKind Kind { get; }

    /// <summary>An element's tag (HTML's in lower case, SVG's as SVG writes it); empty for other nodes.</summary>
    public string Name { get; }

    /// <summary>Whether the element is SVG (inside an <c>svg</c> element): no void elements there.</summary>
    public bool IsSvg { get; }

    /// <summary>A text node's text, or a trusted node's markup.</summary>
    public string Data { get; set; } = "";

    /// <summary>An element's attributes, in the order they were set.</summary>
    public List<KeyValuePair<string, string>> Attributes { get; } = [];

    /// <summary>The children of an element or a fragment.</summary>
    public List<FletServerNode> Children { get; } = [];

    /// <summary>The element or fragment holding this node, or null.</summary>
    public FletServerNode? Parent { get; internal set; }

    /// <summary>A <c>template</c> element's content (a fragment), or null.</summary>
    public FletServerNode? Content { get; internal set; }

    internal long Handle { get; set; }

    internal static FletServerNode Element(string name, bool svg = false) => new(FletServerNodeKind.Element, name, svg);

    internal static FletServerNode Text(string data) => new(FletServerNodeKind.Text) { Data = data };

    internal static FletServerNode Fragment() => new(FletServerNodeKind.Fragment);

    /// <summary>The value of an attribute, or null.</summary>
    public string? GetAttribute(string name)
    {
        foreach (KeyValuePair<string, string> attribute in Attributes)
        {
            if (attribute.Key == name)
                return attribute.Value;
        }
        return null;
    }

    /// <summary>Sets an attribute, in place when it is there, at the end otherwise.</summary>
    public void SetAttribute(string name, string value)
    {
        for (int index = 0; index < Attributes.Count; index++)
        {
            if (Attributes[index].Key == name)
            {
                Attributes[index] = new(name, value);
                return;
            }
        }
        Attributes.Add(new(name, value));
    }

    /// <summary>Removes an attribute; answers whether it was there.</summary>
    public bool RemoveAttribute(string name) => Attributes.RemoveAll(attribute => attribute.Key == name) > 0;

    /// <summary>The element's classes, from its class attribute.</summary>
    public IEnumerable<string> Classes =>
        (GetAttribute("class") ?? "").Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Takes the node out of its parent.</summary>
    public void Remove()
    {
        Parent?.Children.Remove(this);
        Parent = null;
    }

    /// <summary>Puts <paramref name="node"/> at <paramref name="index"/> among the children (a fragment: its children).</summary>
    public void Insert(int index, FletServerNode node)
    {
        if (node.Kind == FletServerNodeKind.Fragment)
        {
            FletServerNode[] moved = node.Children.ToArray();
            foreach (FletServerNode child in moved)
                child.Remove();
            foreach (FletServerNode child in moved)
                Insert(index++, child);
            return;
        }
        for (FletServerNode? ancestor = this; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ReferenceEquals(ancestor, node))
                throw new InvalidOperationException("A node cannot be put inside itself.");
        }
        if (node.Parent is { } parent)
        {
            int at = parent.Children.IndexOf(node);
            parent.Children.RemoveAt(at);
            if (ReferenceEquals(parent, this) && at < index)
                index--;
        }
        node.Parent = this;
        Children.Insert(Math.Clamp(index, 0, Children.Count), node);
    }

    /// <summary>Puts <paramref name="node"/> at the end of the children.</summary>
    public void Append(FletServerNode node) => Insert(Children.Count, node);

    /// <summary>A copy, with its descendants when <paramref name="deep"/>.</summary>
    public FletServerNode Clone(bool deep)
    {
        FletServerNode copy = new(Kind, Name, IsSvg) { Data = Data };
        copy.Attributes.AddRange(Attributes);
        if (Content is not null)
            copy.Content = deep ? Content.Clone(true) : Fragment();
        if (deep)
        {
            foreach (FletServerNode child in Children)
            {
                FletServerNode childCopy = child.Clone(true);
                childCopy.Parent = copy;
                copy.Children.Add(childCopy);
            }
        }
        return copy;
    }

    /// <summary>The descendants, in document order (a template's content excluded, as the DOM's are).</summary>
    public IEnumerable<FletServerNode> Descendants()
    {
        Stack<(FletServerNode Node, int Next)> stack = new();
        stack.Push((this, 0));
        while (stack.Count > 0)
        {
            (FletServerNode node, int next) = stack.Pop();
            if (next >= node.Children.Count)
                continue;
            stack.Push((node, next + 1));
            FletServerNode child = node.Children[next];
            yield return child;
            stack.Push((child, 0));
        }
    }

    /// <summary>The text of the node and its descendants.</summary>
    public string TextContent
    {
        get
        {
            if (Kind == FletServerNodeKind.Text)
                return Data;
            StringBuilder text = new();
            foreach (FletServerNode node in Descendants())
            {
                if (node.Kind == FletServerNodeKind.Text)
                    text.Append(node.Data);
            }
            return text.ToString();
        }
    }

    /// <summary>The node as HTML: an element with its children, a fragment's children, a text escaped.</summary>
    public string ToHtml(bool keepMarks = false)
    {
        StringBuilder html = new();
        WriteHtml(html, keepMarks);
        return html.ToString();
    }

    /// <summary>
    /// The node's children as HTML, without the node itself: what a page puts in <c>&lt;body&gt;</c> when a
    /// component's root element stands for the body (markup has no fragment).
    /// </summary>
    public string InnerHtml(bool keepMarks = false)
    {
        StringBuilder html = new();
        foreach (FletServerNode child in Children)
            child.WriteHtml(html, keepMarks);
        return html.ToString();
    }

    /// <summary>
    /// Writes the node as HTML, as the HTML standard serialises a tree: text and attribute values escaped, no end
    /// tag for a void element, a template's content inside it, the line break a <c>pre</c> would lose kept. std.ui's
    /// marks (<c>data-fx</c>) are left out unless <paramref name="keepMarks"/>: they only matter to a browser's script.
    /// </summary>
    public void WriteHtml(StringBuilder html, bool keepMarks = false)
    {
        switch (Kind)
        {
            case FletServerNodeKind.Text:
                EscapeText(html, Data);
                return;
            case FletServerNodeKind.Trusted:
                html.Append(Data);
                return;
            case FletServerNodeKind.Fragment:
                foreach (FletServerNode child in Children)
                    child.WriteHtml(html, keepMarks);
                return;
        }
        html.Append('<').Append(Name);
        foreach (KeyValuePair<string, string> attribute in Attributes)
        {
            if (!keepMarks && attribute.Key == "data-fx")
                continue;
            html.Append(' ').Append(attribute.Key);
            html.Append("=\"");
            EscapeAttribute(html, attribute.Value);
            html.Append('"');
        }
        html.Append('>');
        if (!IsSvg && VoidElements.Contains(Name))
            return;
        if (!IsSvg && Name is "pre" or "textarea" or "listing" && Children.Count > 0 &&
            Children[0] is { Kind: FletServerNodeKind.Text } first && first.Data.StartsWith('\n'))
        {
            html.Append('\n');
        }
        if (Content is not null)
        {
            foreach (FletServerNode child in Content.Children)
                child.WriteHtml(html, keepMarks);
        }
        foreach (FletServerNode child in Children)
            child.WriteHtml(html, keepMarks);
        html.Append("</").Append(Name).Append('>');
    }

    internal static void EscapeText(StringBuilder html, string text)
    {
        foreach (char character in text)
        {
            switch (character)
            {
                case '&': html.Append("&amp;"); break;
                case '<': html.Append("&lt;"); break;
                case '>': html.Append("&gt;"); break;
                case ' ': html.Append("&nbsp;"); break;
                default: html.Append(character); break;
            }
        }
    }

    internal static void EscapeAttribute(StringBuilder html, string text)
    {
        foreach (char character in text)
        {
            switch (character)
            {
                case '&': html.Append("&amp;"); break;
                case '"': html.Append("&quot;"); break;
                case '<': html.Append("&lt;"); break;
                case '>': html.Append("&gt;"); break;
                case ' ': html.Append("&nbsp;"); break;
                default: html.Append(character); break;
            }
        }
    }

    /// <summary>
    /// Reads the HTML of a template the compiler wrote (<see cref="Froglet.Compilation.FletPage.TemplatesOf(Froglet.Bytecode.BytecodeModule)"/>)
    /// into a fragment. That HTML is the lexer's own (FletMarkupFacts escapes it, every element is closed), so this
    /// reads exactly that shape and refuses anything else.
    /// </summary>
    public static FletServerNode ParseTemplate(string html)
    {
        FletServerNode root = Fragment();
        Stack<FletServerNode> open = new();
        open.Push(root);
        int position = 0;
        StringBuilder text = new();

        void FlushText()
        {
            if (text.Length == 0)
                return;
            open.Peek().Append(Text(text.ToString()));
            text.Clear();
        }

        FletServerNode Container()
        {
            FletServerNode top = open.Peek();
            return top.Content ?? top;
        }

        while (position < html.Length)
        {
            char character = html[position];
            if (character == '&')
            {
                int end = html.IndexOf(';', position);
                if (end < 0)
                    throw new FormatException("A character reference is not closed.");
                text.Append(Decode(html[(position + 1)..end]));
                position = end + 1;
                continue;
            }
            if (character != '<')
            {
                text.Append(character);
                position++;
                continue;
            }
            if (text.Length > 0)
            {
                Container().Append(Text(text.ToString()));
                text.Clear();
            }
            if (position + 1 < html.Length && html[position + 1] == '/')
            {
                int close = html.IndexOf('>', position);
                if (close < 0)
                    throw new FormatException("An end tag is not closed.");
                string name = html[(position + 2)..close];
                if (open.Count <= 1 || open.Peek().Name != name)
                    throw new FormatException($"</{name}> closes no open element.");
                open.Pop();
                position = close + 1;
                continue;
            }
            position++;
            int nameStart = position;
            while (position < html.Length && (char.IsAsciiLetterOrDigit(html[position]) || html[position] is '-' or ':' or '_'))
                position++;
            string tag = html[nameStart..position];
            if (tag.Length == 0)
                throw new FormatException("A '<' starts no tag.");
            bool svg = open.Peek().IsSvg || tag == "svg";
            FletServerNode element = Element(tag, svg);
            while (true)
            {
                while (position < html.Length && html[position] == ' ')
                    position++;
                if (position >= html.Length)
                    throw new FormatException($"<{tag}> is not closed.");
                if (html[position] == '>')
                {
                    position++;
                    break;
                }
                if (html[position] == '/' && position + 1 < html.Length && html[position + 1] == '>')
                {
                    position += 2;
                    break;
                }
                int attributeStart = position;
                while (position < html.Length && html[position] is not ('=' or ' ' or '>' or '/'))
                    position++;
                string attribute = html[attributeStart..position];
                string value = "";
                if (position < html.Length && html[position] == '=')
                {
                    if (position + 1 >= html.Length || html[position + 1] != '"')
                        throw new FormatException($"The value of {attribute} is not quoted.");
                    int valueEnd = html.IndexOf('"', position + 2);
                    if (valueEnd < 0)
                        throw new FormatException($"The value of {attribute} is not closed.");
                    value = DecodeAll(html[(position + 2)..valueEnd]);
                    position = valueEnd + 1;
                }
                element.Attributes.Add(new(attribute, value));
            }
            if (tag == "template" && !svg)
                element.Content = Fragment();
            Container().Append(element);
            bool selfClosing = html[position - 2] == '/' && html[position - 1] == '>';
            if (!selfClosing && !(!svg && VoidElements.Contains(tag)))
                open.Push(element);
        }
        if (open.Count != 1)
            throw new FormatException($"<{open.Peek().Name}> is not closed.");
        FlushText();
        return root;
    }

    private static string DecodeAll(string text)
    {
        if (!text.Contains('&'))
            return text;
        StringBuilder decoded = new();
        int position = 0;
        while (position < text.Length)
        {
            if (text[position] == '&' && text.IndexOf(';', position) is var end and > 0)
            {
                decoded.Append(Decode(text[(position + 1)..end]));
                position = end + 1;
            }
            else
            {
                decoded.Append(text[position++]);
            }
        }
        return decoded.ToString();
    }

    private static string Decode(string reference) => reference switch
    {
        "amp" => "&",
        "lt" => "<",
        "gt" => ">",
        "quot" => "\"",
        "apos" => "'",
        "nbsp" => " ",
        _ when reference.StartsWith("#x", StringComparison.OrdinalIgnoreCase) =>
            char.ConvertFromUtf32(int.Parse(reference[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)),
        _ when reference.StartsWith('#') => char.ConvertFromUtf32(int.Parse(reference[1..], CultureInfo.InvariantCulture)),
        _ => throw new FormatException($"&{reference}; is not a reference the lexer writes.")
    };
}
