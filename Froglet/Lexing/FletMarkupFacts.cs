using System.Text;

namespace Froglet.Lexing;

/// <summary>
/// What <c>.fletx</c> markup knows of HTML and SVG (the names are the HTML Standard's and SVG 2's): which elements and
/// attributes exist, which elements a component may not hold, and how text is trimmed and escaped.
/// </summary>
public static class FletMarkupFacts
{
    private static readonly HashSet<string> HtmlElements = new(StringComparer.Ordinal)
    {
        "a", "abbr", "address", "area", "article", "aside", "audio", "b", "bdi", "bdo", "blockquote", "br", "button",
        "canvas", "caption", "cite", "code", "col", "colgroup", "data", "datalist", "dd", "del", "details", "dfn",
        "dialog", "div", "dl", "dt", "em", "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4",
        "h5", "h6", "header", "hgroup", "hr", "i", "img", "input", "ins", "kbd", "label", "legend", "li", "main", "map",
        "mark", "menu", "meter", "nav", "ol", "optgroup", "option", "output", "p", "picture", "pre", "progress", "q",
        "rp", "rt", "ruby", "s", "samp", "search", "section", "select", "slot", "small", "source", "span", "strong",
        "sub", "summary", "sup", "svg", "table", "tbody", "td", "textarea", "tfoot", "th", "thead", "time", "tr",
        "track", "u", "ul", "var", "video", "wbr"
    };

    /// <summary>Elements a component cannot hold: scripts, style sheets, frames, plugins and the document's own parts.</summary>
    private static readonly HashSet<string> RefusedElements = new(StringComparer.Ordinal)
    {
        "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "base", "meta", "link", "html",
        "head", "body", "title", "noscript", "template", "portal", "fencedframe",
        // SVG's own: what animates an attribute (an address, to a script), and what holds HTML again. The host
        // refuses to make these too (froglet-lib.js, lilyframe-host).
        "set", "animate", "animatemotion", "animatetransform", "discard", "handler", "listener", "mpath", "foreignobject"
    };

    private static readonly HashSet<string> VoidElements = new(StringComparer.Ordinal)
    {
        "area", "br", "col", "hr", "img", "input", "source", "track", "wbr"
    };

    private static readonly HashSet<string> SvgElements = new(StringComparer.Ordinal)
    {
        "svg", "g", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "text", "tspan", "textPath",
        "defs", "use", "symbol", "clipPath", "mask", "pattern", "linearGradient", "radialGradient", "stop", "marker",
        "title", "desc", "image", "filter", "feBlend", "feColorMatrix", "feComposite", "feFlood", "feGaussianBlur",
        "feMerge", "feMergeNode", "feOffset", "feDropShadow", "switch", "a", "view"
    };

    private static readonly HashSet<string> GlobalAttributes = new(StringComparer.Ordinal)
    {
        "accesskey", "autocapitalize", "autofocus", "class", "contenteditable", "dir", "draggable", "enterkeyhint",
        "hidden", "id", "inert", "inputmode", "is", "itemid", "itemprop", "itemref", "itemscope", "itemtype", "lang",
        "part", "popover", "role", "slot", "spellcheck", "style", "tabindex", "title", "translate"
    };

    private static readonly Dictionary<string, string[]> ElementAttributes = new(StringComparer.Ordinal)
    {
        ["a"] = ["href", "target", "rel", "download", "hreflang", "type", "referrerpolicy", "ping"],
        ["area"] = ["alt", "coords", "shape", "href", "target", "rel", "download", "referrerpolicy", "ping"],
        ["audio"] = ["src", "controls", "autoplay", "loop", "muted", "preload", "crossorigin"],
        ["blockquote"] = ["cite"],
        ["button"] = ["type", "disabled", "name", "value", "form", "formaction", "formenctype", "formmethod",
            "formnovalidate", "formtarget", "popovertarget", "popovertargetaction"],
        ["canvas"] = ["width", "height"],
        ["col"] = ["span"],
        ["colgroup"] = ["span"],
        ["data"] = ["value"],
        ["del"] = ["cite", "datetime"],
        ["details"] = ["open", "name"],
        ["dialog"] = ["open"],
        ["fieldset"] = ["disabled", "form", "name"],
        ["form"] = ["action", "method", "enctype", "name", "novalidate", "target", "autocomplete", "accept-charset", "rel"],
        ["img"] = ["src", "alt", "width", "height", "loading", "decoding", "srcset", "sizes", "crossorigin", "usemap",
            "ismap", "referrerpolicy", "fetchpriority"],
        ["input"] = ["type", "name", "value", "placeholder", "checked", "disabled", "readonly", "required", "min", "max",
            "step", "minlength", "maxlength", "pattern", "autocomplete", "list", "multiple", "accept", "size", "form",
            "src", "alt", "width", "height", "dirname", "formaction", "formenctype", "formmethod", "formnovalidate",
            "formtarget", "capture", "popovertarget", "popovertargetaction"],
        ["ins"] = ["cite", "datetime"],
        ["label"] = ["for"],
        ["li"] = ["value"],
        ["map"] = ["name"],
        ["meter"] = ["value", "min", "max", "low", "high", "optimum"],
        ["ol"] = ["reversed", "start", "type"],
        ["optgroup"] = ["disabled", "label"],
        ["option"] = ["disabled", "label", "selected", "value"],
        ["output"] = ["for", "form", "name"],
        ["progress"] = ["value", "max"],
        ["q"] = ["cite"],
        ["select"] = ["autocomplete", "disabled", "form", "multiple", "name", "required", "size"],
        ["slot"] = ["name"],
        ["source"] = ["src", "type", "srcset", "sizes", "media", "width", "height"],
        ["table"] = [],
        ["td"] = ["colspan", "rowspan", "headers"],
        ["textarea"] = ["autocomplete", "cols", "dirname", "disabled", "form", "maxlength", "minlength", "name",
            "placeholder", "readonly", "required", "rows", "wrap", "value"],
        ["th"] = ["colspan", "rowspan", "headers", "scope", "abbr"],
        ["time"] = ["datetime"],
        ["track"] = ["default", "kind", "label", "src", "srclang"],
        ["video"] = ["src", "controls", "autoplay", "loop", "muted", "preload", "poster", "width", "height",
            "playsinline", "crossorigin"]
    };

    private static readonly HashSet<string> UrlAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href", "src", "action", "formaction", "poster", "cite", "ping", "xlink:href", "srcset", "imagesrcset", "data",
        "background", "codebase", "manifest", "longdesc", "lowsrc", "dynsrc", "archive", "classid", "icon", "profile",
        "usemap"
    };

    /// <summary>
    /// True when a literal <c>style</c> attribute holds what can load or run something: <c>url(</c>,
    /// <c>expression(</c>, <c>@import</c>, a script address, or an escape that could hide one.
    /// </summary>
    public static bool IsUnsafeStyle(string value)
    {
        string text = value.ToLowerInvariant();
        return text.Contains("url(", StringComparison.Ordinal) || text.Contains("expression(", StringComparison.Ordinal) ||
            text.Contains("@import", StringComparison.Ordinal) || text.Contains("javascript:", StringComparison.Ordinal) ||
            text.Contains('\\') || text.Contains("image-set(", StringComparison.Ordinal);
    }

    /// <summary>True for an element of the HTML Standard a component may hold (lower-case name).</summary>
    public static bool IsHtmlElement(string name) => HtmlElements.Contains(name);

    /// <summary>True for an SVG element (its name as SVG writes it: <c>clipPath</c>, <c>linearGradient</c>).</summary>
    public static bool IsSvgElement(string name) => SvgElements.Contains(name);

    /// <summary>True for an element markup refuses (<c>script</c>, <c>style</c>, <c>iframe</c>…).</summary>
    public static bool IsRefusedElement(string lowerName) => RefusedElements.Contains(lowerName);

    /// <summary>True for an element that has no content and no closing tag (<c>br</c>, <c>img</c>, <c>input</c>…).</summary>
    public static bool IsVoidElement(string lowerName) => VoidElements.Contains(lowerName);

    /// <summary>
    /// True when <paramref name="element"/> takes <paramref name="attribute"/>: a global attribute, <c>data-*</c>,
    /// <c>aria-*</c>, or one of the element's own. Inside SVG every attribute written with letters, digits,
    /// <c>-</c> and <c>:</c> is taken (SVG's presentation attributes are many), except the event ones.
    /// </summary>
    public static bool IsKnownAttribute(string element, string attribute, bool inSvg)
    {
        if (attribute.StartsWith("data-", StringComparison.Ordinal) || attribute.StartsWith("aria-", StringComparison.Ordinal))
            return attribute.Length > 5;
        if (inSvg)
            return !attribute.StartsWith("on", StringComparison.OrdinalIgnoreCase);
        return GlobalAttributes.Contains(attribute) ||
            ElementAttributes.TryGetValue(element, out string[]? own) && Array.IndexOf(own, attribute) >= 0;
    }

    /// <summary>True for an attribute whose value is an address.</summary>
    public static bool IsUrlAttribute(string attribute) => UrlAttributes.Contains(attribute);

    /// <summary>
    /// True when <paramref name="value"/> is a <c>javascript:</c>, <c>vbscript:</c> or <c>data:text/html</c> address,
    /// read as the URL parser reads it: leading control characters and spaces dropped, tabs and line breaks removed,
    /// letters in any case.
    /// </summary>
    public static bool IsScriptUrl(string value)
    {
        StringBuilder scheme = new();
        bool started = false;
        foreach (char character in value)
        {
            if (character is '\t' or '\n' or '\r')
                continue;
            if (!started && character <= ' ')
                continue;
            started = true;
            scheme.Append(char.ToLowerInvariant(character));
            if (scheme.Length >= 16)
                break;
        }
        string text = scheme.ToString();
        return text.StartsWith("javascript:", StringComparison.Ordinal) ||
            text.StartsWith("vbscript:", StringComparison.Ordinal) ||
            text.StartsWith("data:text/html", StringComparison.Ordinal);
    }

    /// <summary>
    /// Text between tags, as JSX trims it: a line's leading and trailing blanks go when the line is not the first or
    /// the last, lines left empty go, and the lines kept are joined by one space. Text on one line is kept whole.
    /// </summary>
    public static string TrimText(string text)
    {
        if (text.Length == 0)
            return text;
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (lines.Length == 1)
            return text;
        StringBuilder kept = new();
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Replace('\t', ' ');
            if (index > 0)
                line = line.TrimStart(' ');
            if (index < lines.Length - 1)
                line = line.TrimEnd(' ');
            if (line.Length == 0)
                continue;
            if (kept.Length > 0)
                kept.Append(' ');
            kept.Append(line);
        }
        return kept.ToString();
    }

    /// <summary>Text as an HTML text node's source.</summary>
    public static string EscapeText(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>Text as a double-quoted HTML attribute's value.</summary>
    public static string EscapeAttribute(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>Text as a Froglet string literal.</summary>
    public static string QuoteFroglet(string text)
    {
        StringBuilder quoted = new("\"", text.Length + 2);
        foreach (char character in text)
        {
            switch (character)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case '$': quoted.Append("\\$"); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                default: quoted.Append(character); break;
            }
        }
        return quoted.Append('"').ToString();
    }
}
