using Froglet.LanguageServer.Language;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Common CSS declarations and the MOSS shorthand properties, limited to simple literal values.</summary>
internal static class StyleCompletions
{
    private static readonly Dictionary<string, string[]> Properties = Build();

    private static Dictionary<string, string[]> Build()
    {
        Dictionary<string, string[]> properties = new(StringComparer.OrdinalIgnoreCase);
        void Add(string keys, string values)
        {
            string[] choices = values.Split(' ');
            foreach (string key in keys.Split(' '))
                properties.Add(key, choices);
        }
        Add("display", "flex inline-flex grid inline-grid block inline inline-block none contents");
        Add("position", "relative absolute fixed sticky static");
        Add("flex-direction direction", "row column row-reverse column-reverse");
        Add("flex-wrap", "wrap nowrap wrap-reverse");
        Add("flex", "none auto 1 0");
        Add("flex-grow flex-shrink order z-index", "0 1 2");
        Add("align-items align-self justify-items justify-self", "start end center stretch flex-start flex-end baseline");
        Add("justify-content align-content", "start end center flex-start flex-end space-between space-around space-evenly");
        Add("gap row-gap column-gap padding padding-left padding-right padding-top padding-bottom margin margin-left margin-right margin-top margin-bottom radius border-radius border-width outline-width", "0 4px 8px 12px 16px 24px 1rem");
        Add("top right bottom left inset width height min-width min-height max-width max-height flex-basis", "auto 0 100% 50% 100px fit-content max-content min-content");
        Add("grid-template-columns grid-template-rows", "auto 1fr 2fr");
        Add("color background background-color border-color outline-color", "transparent currentColor white black red blue green #fff #000");
        Add("border-style outline-style", "none solid dashed dotted double");
        Add("border outline", "none 1px");
        Add("box-sizing", "border-box content-box");
        Add("overflow overflow-x overflow-y", "auto hidden visible scroll clip");
        Add("opacity", "0 0.5 1");
        Add("visibility", "visible hidden collapse");
        Add("cursor", "auto pointer default text move grab grabbing not-allowed");
        Add("pointer-events", "auto none");
        Add("user-select", "auto none text all");
        Add("font-family", "sans-serif serif monospace system-ui");
        Add("font-size", "12px 14px 16px 18px 24px 1rem");
        Add("font-weight", "normal bold lighter bolder 100 200 300 400 500 600 700 800 900");
        Add("font-style", "normal italic oblique");
        Add("text-align", "left right center justify start end");
        Add("text-decoration", "none underline overline line-through");
        Add("white-space", "normal nowrap pre pre-wrap pre-line");
        Add("line-height", "normal 1 1.2 1.5");
        Add("object-fit", "cover contain fill none scale-down");
        return properties;
    }

    internal static IEnumerable<LanguageCompletion> ForPrefix(string prefix)
    {
        int colon = prefix.IndexOf(':');
        if (colon < 0)
            return Properties.Keys.Select(key => new LanguageCompletion(key, CompletionEntryKind.Property, "CSS property"));
        string property = prefix[..colon].Trim();
        if (!Properties.TryGetValue(property, out var values))
            return [];
        return values.Concat(["inherit", "initial", "unset"]).Select(value =>
            new LanguageCompletion(value, CompletionEntryKind.Constant, property + ": " + value));
    }
}
