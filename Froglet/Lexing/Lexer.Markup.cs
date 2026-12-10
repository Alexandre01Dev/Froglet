using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Lexing;

/// <summary>
/// Markup in a <c>.fletx</c> file (LILYFRAME_FLETX_MOSS_PLAN.md §2.1, §2.2): an expression that starts with a tag is
/// read here, checked, and handed to the parser as ordinary Froglet tokens that call std.ui.
/// </summary>
/// <remarks>
/// <para>
/// The fixed part of each root element becomes a <c>&lt;template&gt;</c> (<see cref="FletMarkupInfo.Templates"/>,
/// named after its content). The tokens clone it and fill its holes:
/// <c>__ui.fx_root(__ui.fx_c(__ui.fx_a(__ui.fx_open("fx-…"), 0, "title", expr), 1, true, expr))</c>. An element that
/// has a hole carries <c>data-fx</c> in the template; a hole among other children is a <c>&lt;template data-fx&gt;</c>
/// placeholder. Their order in the document is the order of the indices, since std.ui finds them with one
/// <c>querySelectorAll("[data-fx]")</c>.
/// </para>
/// <para>
/// A tag whose name starts with an upper-case letter (or holds a dot) is a component: a call with named arguments,
/// <c>&lt;Item it={x}/&gt;</c> being <c>Item(it: x)</c>, its children passed as <c>children</c>.
/// </para>
/// <para>
/// The glue tokens sit at the start of their element, so a diagnostic about them points at the element. The tokens
/// of every <c>{expression}</c> are the source's own, at their own places.
/// </para>
/// </remarks>
public sealed partial class Lexer
{
    private const string UiAlias = "__ui";

    private readonly Queue<SyntaxToken> _pending = new();
    private bool _markup;
    private bool _isRoot = true;
    private bool _uiIncludeWritten;
    private SyntaxKind _previousKind = SyntaxKind.BadToken;
    private SyntaxKind _previousRawKind = SyntaxKind.BadToken;
    private int _drainedDiagnostics;

    /// <summary>What the file's markup declared: its templates and its elements. Null for a plain <c>.flet</c> file.</summary>
    public FletMarkupInfo? Markup { get; private set; }

    /// <summary>True when <paramref name="filePath"/> names a file whose expressions may be markup.</summary>
    public static bool IsMarkupFile(string? filePath) =>
        filePath is not null && filePath.EndsWith(".fletx", StringComparison.OrdinalIgnoreCase);

    private void EnableMarkup(FletMarkupInfo? shared)
    {
        _markup = true;
        Markup = shared ?? new FletMarkupInfo();
    }

    private Lexer SubLexer(int start, int limit)
    {
        // The interpolation depth carries on, so that markup between two interpolations does not start it again.
        Lexer lexer = new(_source, start, limit, _interpolationDepth) { _isRoot = false };
        lexer.EnableMarkup(Markup);
        return lexer;
    }

    /// <summary>A tag starts here: <c>&lt;</c> then a letter, where an expression may start.</summary>
    private bool IsMarkupStart()
    {
        if (!_markup || Current != '<')
            return false;
        char next = Peek(1);
        if (!(char.IsAsciiLetter(next) || next == '>'))
            return false;
        // After a value, '<' compares (a < b) or opens type arguments (List<Node>).
        return _previousKind is not (SyntaxKind.IdentifierToken or SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken
            or SyntaxKind.StringToken or SyntaxKind.InterpolatedStringToken or SyntaxKind.CloseParenthesisToken
            or SyntaxKind.CloseBracketToken or SyntaxKind.CloseBraceToken or SyntaxKind.TrueKeyword
            or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword or SyntaxKind.ThisKeyword or SyntaxKind.SuperKeyword
            or SyntaxKind.GreaterToken or SyntaxKind.QuestionToken);
    }

    /// <summary>Reads the element at the cursor and queues the tokens it lowers to.</summary>
    private void LexMarkup()
    {
        int start = _position;
        Markup!.UsesUi = true;
        List<SyntaxToken> tokens = [];
        if (Peek(1) == '>')
        {
            ReportMarkup("FLET1910", "A fragment (<>…</>) is not supported: give the markup one root element.", start, 2);
            _position += 2;
            Glue(tokens, start, "null");
        }
        else
        {
            ScanElement(null, tokens, depth: 0);
        }
        EnqueueInOrder(tokens);
    }

    /// <summary>
    /// Queues lowered tokens with positions that never go back: a glued token sits at its element's start, which may
    /// come before a source token already given (a component's name), and a syntax node's span runs from its first
    /// token to its last.
    /// </summary>
    private void EnqueueInOrder(List<SyntaxToken> tokens)
    {
        int last = 0;
        foreach (SyntaxToken token in tokens)
        {
            if (token.Position < last)
            {
                _pending.Enqueue(new SyntaxToken(token.Kind, last, token.Text, token.Value));
                continue;
            }
            last = token.Position;
            _pending.Enqueue(token);
        }
    }

    /// <summary>At the end of a file that used std.ui: <c>include std.ui as __ui;</c>.</summary>
    private bool TryQueueUiInclude()
    {
        if (!_markup || !_isRoot || _uiIncludeWritten || Markup is not { UsesUi: true })
            return false;
        _uiIncludeWritten = true;
        List<SyntaxToken> tokens = [];
        tokens.Add(new SyntaxToken(SyntaxKind.NewLineToken, _position, string.Empty));
        Glue(tokens, _position, "include std.ui as " + UiAlias + ";");
        tokens.Add(new SyntaxToken(SyntaxKind.NewLineToken, _position, string.Empty));
        foreach (SyntaxToken token in tokens)
            _pending.Enqueue(token);
        return true;
    }

    // ───────────────────────────── elements ─────────────────────────────

    private const int MaxMarkupDepth = 128;

    /// <summary>The holes an element fills as one nested expression; past it, as statements.</summary>
    private const int MaxNestedOperations = 32;

    /// <summary>One template being written: its HTML and the operations that fill its holes, in order.</summary>
    private sealed class TemplateBuilder
    {
        public StringBuilder Html { get; } = new();
        public int Holes { get; set; }
        public List<(string Function, List<SyntaxToken> Arguments)> Operations { get; } = [];
        public bool InSvg { get; set; }
    }

    /// <summary>
    /// Reads one element. With no <paramref name="template"/> it is a root: <paramref name="output"/> receives the
    /// whole expression. Inside a template an HTML element is written into it, and a component becomes a child hole.
    /// </summary>
    private void ScanElement(TemplateBuilder? template, List<SyntaxToken> output, int depth)
    {
        int start = _position;
        _position++; // <
        int nameStart = _position;
        while (IsTagNameCharacter(Current))
            _position++;
        string name = _source.GetText(TextSpan.FromBounds(nameStart, _position));
        TextSpan nameSpan = TextSpan.FromBounds(nameStart, _position);
        // One count for the whole file's nesting (elements, holes, components' functions): the scanner calls itself.
        if (Markup!.Depth >= MaxMarkupDepth)
        {
            ReportMarkup("FLET1911", $"Markup is nested more than {MaxMarkupDepth} levels deep.", start, 1);
            _position = _limit;
            Glue(output, start, "null");
            return;
        }
        Markup.Depth++;
        try
        {
            ScanElementCore(template, output, depth, start, name, nameSpan);
        }
        finally
        {
            Markup.Depth--;
        }
    }

    private void ScanElementCore(TemplateBuilder? template, List<SyntaxToken> output, int depth, int start, string name,
        TextSpan nameSpan)
    {
        bool isComponent = char.IsAsciiLetterUpper(name[0]) || name.Contains('.');
        Markup!.Elements.Add(new FletMarkupElement(name, nameSpan, isComponent));
        // <DIV>: an HTML element written in capitals, not a component (a component's name is not all capitals).
        if (isComponent && name.Length > 1 && !name.Contains('.') && name.All(c => !char.IsAsciiLetterLower(c)) &&
            FletMarkupFacts.IsHtmlElement(name.ToLowerInvariant()))
        {
            ReportMarkup("FLET1913", $"Write <{name.ToLowerInvariant()}>: an HTML element's name is lower-case.",
                nameSpan.Start, nameSpan.Length);
        }
        if (isComponent)
        {
            List<SyntaxToken> call = [];
            ScanComponent(name, nameSpan, start, call, depth);
            if (template is null)
            {
                output.AddRange(call);
            }
            else
            {
                // A component among an element's children: a placeholder the call's node takes the place of.
                int hole = template.Holes++;
                template.Html.Append("<template data-fx></template>");
                List<SyntaxToken> arguments = [];
                Glue(arguments, start, $", {hole}, false, ");
                arguments.AddRange(call);
                Glue(arguments, start, ")");
                template.Operations.Add(("fx_c", arguments));
            }
            return;
        }

        bool isRoot = template is null;
        template ??= new TemplateBuilder();
        // A root only SVG has (<g>, <path>, <text>…: a component an <svg> elsewhere shows) is SVG's: its template is
        // written inside an <svg>, which an HTML parser needs to make SVG elements, and which fx_open leaves out. A name
        // both have (<a>, <title>, <style>) stays HTML's at a root.
        bool svgRoot = isRoot && FletMarkupFacts.IsSvgElement(name) && !FletMarkupFacts.IsHtmlElement(name.ToLowerInvariant());
        if (svgRoot)
            template.InSvg = true;
        ScanHtmlElement(template, name, nameSpan, start, depth);
        if (!isRoot)
            return;

        string html = svgRoot ? "<svg data-fx-svg>" + template.Html + "</svg>" : template.Html.ToString();
        string id = "fx-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html)), 0, 6).ToLowerInvariant();
        Markup.Templates[id] = html;
        if (template.Operations.Count > MaxNestedOperations)
        {
            // Many holes: one statement each in a function std.ui calls at once (fx_build), so that no expression is
            // nested as deep as the element has holes. The root is put in the list it is given: what a function value
            // returns has no type the C backend could take an element from.
            string holes = "__fx_h" + start.ToString(CultureInfo.InvariantCulture);
            string built = "__fx_b" + start.ToString(CultureInfo.InvariantCulture);
            Glue(output, start, UiAlias + ".fx_build(fun(" + built + ": List<Element>): Void {\nconst " + holes + " = " +
                UiAlias + ".fx_open(\"" + id + "\");\n");
            foreach ((string function, List<SyntaxToken> arguments) in template.Operations)
            {
                Glue(output, start, UiAlias + "." + function + "(" + holes);
                output.AddRange(arguments);
                Glue(output, start, ";\n");
            }
            Glue(output, start, built + ".add(" + UiAlias + ".fx_root(" + holes + "));\n})");
            return;
        }
        Glue(output, start, UiAlias + ".fx_root(");
        for (int index = template.Operations.Count - 1; index >= 0; index--)
            Glue(output, start, UiAlias + "." + template.Operations[index].Function + "(");
        Glue(output, start, UiAlias + ".fx_open(\"" + id + "\")");
        foreach ((string _, List<SyntaxToken> arguments) in template.Operations)
            output.AddRange(arguments);
        Glue(output, start, ")");
    }

    private void ScanHtmlElement(TemplateBuilder template, string name, TextSpan nameSpan, int start, int depth)
    {
        string lower = name.ToLowerInvariant();
        bool wasInSvg = template.InSvg;
        if (lower == "svg")
            template.InSvg = true;
        bool known = template.InSvg ? FletMarkupFacts.IsSvgElement(name) : FletMarkupFacts.IsHtmlElement(lower);
        if (FletMarkupFacts.IsRefusedElement(lower) && !(template.InSvg && known && lower is "title"))
        {
            ReportMarkup("FLET1912",
                $"<{name}> is refused in markup: a component holds no script, style sheet, frame or document part.",
                nameSpan.Start, nameSpan.Length);
        }
        else if (!known)
        {
            ReportMarkup("FLET1913",
                $"<{name}> is not an HTML{(template.InSvg ? " or SVG" : "")} element. A component's name starts with an upper-case letter.",
                nameSpan.Start, nameSpan.Length);
        }
        else if (!template.InSvg && name != lower)
        {
            ReportMarkup("FLET1913", $"Write <{lower}>: an HTML element's name is lower-case.", nameSpan.Start, nameSpan.Length);
        }

        string tag = template.InSvg ? name : lower;
        template.Html.Append('<').Append(tag);
        int hole = -1;
        int markAt = -1;
        HashSet<string> seen = new(StringComparer.Ordinal);

        int Hole()
        {
            if (hole < 0)
            {
                hole = template.Holes++;
                template.Html.Insert(markAt, " data-fx");
            }
            return hole;
        }

        // Attributes. The mark goes right after the tag's name, so that later insertions never move it.
        markAt = template.Html.Length;
        bool selfClosed = false;
        bool closedTag = false;
        while (true)
        {
            SkipMarkupWhitespace();
            if (Current == '\0')
                break;
            if (Current == '/' && Peek(1) == '>')
            {
                _position += 2;
                selfClosed = true;
                closedTag = true;
                break;
            }
            if (Current == '>')
            {
                _position++;
                closedTag = true;
                break;
            }
            if (!ScanAttribute(template, tag, start, seen, Hole))
                break;
        }
        if (!closedTag)
        {
            ReportMarkup("FLET1914", $"<{name}> is not closed: expected '>' or '/>'.", nameSpan.Start, nameSpan.Length);
            template.Html.Append('>');
            template.InSvg = wasInSvg;
            return;
        }
        template.Html.Append('>');
        bool isVoid = !template.InSvg && FletMarkupFacts.IsVoidElement(lower);
        if (selfClosed)
        {
            if (!isVoid)
                template.Html.Append("</").Append(tag).Append('>');
            template.InSvg = wasInSvg;
            return;
        }
        if (isVoid)
        {
            ReportMarkup("FLET1914", $"<{lower}> has no content: write <{lower}/>.", nameSpan.Start, nameSpan.Length);
        }

        ScanChildren(name, nameSpan, depth,
            text => template.Html.Append(FletMarkupFacts.EscapeText(text)),
            () => ScanElement(template, [], depth + 1),
            (holeStart, value, sole, isFor) =>
            {
                List<SyntaxToken> arguments = [];
                int index;
                if (sole)
                {
                    index = Hole();
                }
                else
                {
                    index = template.Holes++;
                    template.Html.Append("<template data-fx></template>");
                }
                Glue(arguments, holeStart, $", {index}, {(sole ? "true" : "false")}, ");
                arguments.AddRange(value);
                Glue(arguments, holeStart, ")");
                template.Operations.Add((isFor ? "fx_each" : "fx_c", arguments));
            });
        template.Html.Append("</").Append(tag).Append('>');
        template.InSvg = wasInSvg;
    }

    /// <summary>
    /// The children of the element <paramref name="name"/>, up to and including its closing tag: text (as JSX trims
    /// it), elements and holes. <paramref name="onHole"/> is told whether the hole is its parent's only child.
    /// </summary>
    private void ScanChildren(
        string name,
        TextSpan nameSpan,
        int depth,
        Action<string> onText,
        Action onElement,
        Action<int, List<SyntaxToken>, bool, bool> onHole)
    {
        int children = 0;
        StringBuilder text = new();
        int textStart = _position;
        while (true)
        {
            char current = Current;
            if (current == '\0')
            {
                ReportMarkup("FLET1914", $"<{name}> is not closed: expected </{name}>.", nameSpan.Start, nameSpan.Length);
                return;
            }
            if (current == '<' || current == '{')
            {
                string trimmed = FletMarkupFacts.TrimText(text.ToString());
                text.Clear();
                if (trimmed.Length > 0)
                {
                    onText(DecodeEntities(trimmed, textStart));
                    children++;
                }
                if (current == '<' && Peek(1) == '/')
                {
                    int closeStart = _position;
                    _position += 2;
                    int closeNameStart = _position;
                    while (IsTagNameCharacter(Current))
                        _position++;
                    string closing = _source.GetText(TextSpan.FromBounds(closeNameStart, _position));
                    SkipMarkupWhitespace();
                    if (Current == '>')
                        _position++;
                    else
                        ReportMarkup("FLET1914", $"Expected '>' to end </{closing}>.", closeStart, _position - closeStart);
                    if (!string.Equals(closing, name, StringComparison.Ordinal))
                    {
                        ReportMarkup("FLET1914", $"</{closing}> closes <{name}>: the names differ.", closeStart,
                            Math.Max(1, _position - closeStart));
                    }
                    return;
                }
                if (current == '<')
                {
                    if (!(char.IsAsciiLetter(Peek(1))))
                    {
                        ReportMarkup("FLET1915", "A '<' in text is written {\"<\"}.", _position, 1);
                        _position++;
                        continue;
                    }
                    onElement();
                    children++;
                }
                else
                {
                    int holeStart = _position;
                    List<SyntaxToken> value = [];
                    if (ScanHole(value, holeStart, out bool isFor))
                    {
                        onHole(holeStart, value, children == 0 && ClosingTagFollows(), isFor);
                        children++;
                    }
                    else if (_position == holeStart)
                    {
                        // The hole could not be read (reported): step over its brace and read on.
                        _position++;
                    }
                }
                textStart = _position;
                continue;
            }
            if (current == '}')
            {
                ReportMarkup("FLET1915", "A '}' in text is written {\"}\"}.", _position, 1);
                _position++;
                continue;
            }
            text.Append(current);
            _position++;
        }
    }

    /// <summary>After a hole's closing brace: true when the parent's closing tag comes next.</summary>
    private bool ClosingTagFollows()
    {
        int index = _position;
        bool sawBreak = false;
        bool sawSpace = false;
        while (index < _limit && char.IsWhiteSpace(_source[index]))
        {
            sawSpace = true;
            sawBreak |= _source[index] is '\n' or '\r';
            index++;
        }
        // Spaces on one line before the closing tag are text ("{x} </b>"); a line break is layout.
        return index + 1 < _limit && _source[index] == '<' && _source[index + 1] == '/' && (!sawSpace || sawBreak);
    }

    // ───────────────────────────── attributes ─────────────────────────────

    /// <summary>Reads one attribute of an HTML element; false when the tag cannot be read further.</summary>
    private bool ScanAttribute(TemplateBuilder template, string tag, int elementStart, HashSet<string> seen, Func<int> hole)
    {
        int start = _position;
        if (!IsAttributeNameStart(Current))
        {
            ReportMarkup("FLET1917", $"Unexpected '{Current}' in a tag.", _position, 1);
            _position++;
            return true;
        }
        while (IsAttributeNameCharacter(Current))
            _position++;
        string name = _source.GetText(TextSpan.FromBounds(start, _position));
        TextSpan nameSpan = TextSpan.FromBounds(start, _position);

        // onEvent("name", listener): an event whose name is not written onName.
        if (name == "onEvent" && Current == '(')
        {
            _position++;
            Lexer arguments = SubLexer(_position, _limit);
            List<SyntaxToken> tokens = ReadBalanced(arguments, SyntaxKind.CloseParenthesisToken, out bool closed);
            _position = arguments._position;
            if (!closed)
            {
                ReportMarkup("FLET1914", "onEvent(\"name\", listener) is not closed.", start, name.Length);
                return false;
            }
            if (tokens.Count < 3 || tokens[0].Kind != SyntaxKind.StringToken || tokens[1].Kind != SyntaxKind.CommaToken)
            {
                ReportMarkup("FLET1918", "onEvent takes the event's name as a string, then its listener: onEvent(\"my-event\", listener).",
                    start, _position - start);
                return true;
            }
            List<SyntaxToken> eventArguments = [];
            Glue(eventArguments, start, $", {hole()}, ");
            eventArguments.AddRange(tokens);
            Glue(eventArguments, start, ")");
            template.Operations.Add(("fx_on", eventArguments));
            return true;
        }

        if (!seen.Add(name))
            ReportMarkup("FLET1917", $"The attribute '{name}' is written twice.", nameSpan.Start, nameSpan.Length);

        bool isEvent = name.Length > 2 && name.StartsWith("on", StringComparison.Ordinal) && char.IsAsciiLetterUpper(name[2]);
        string attribute = template.InSvg ? name : name.ToLowerInvariant();
        if (!isEvent)
        {
            if (attribute.StartsWith("on", StringComparison.Ordinal))
            {
                ReportMarkup("FLET1919",
                    $"'{name}' is an event: write it on{char.ToUpperInvariant(attribute[2..].FirstOrDefault('x'))}{(attribute.Length > 3 ? attribute[3..] : "")}={{listener}}, with a function.",
                    nameSpan.Start, nameSpan.Length);
            }
            else if (name == "className")
            {
                ReportMarkup("FLET1920", "Write class, not className.", nameSpan.Start, nameSpan.Length);
            }
            else if (!FletMarkupFacts.IsKnownAttribute(tag, attribute, template.InSvg))
            {
                ReportMarkup("FLET1920", $"<{tag}> has no attribute '{name}'.", nameSpan.Start, nameSpan.Length);
            }
            else if (!template.InSvg && name != attribute)
            {
                ReportMarkup("FLET1920", $"Write {attribute}: an attribute's name is lower-case.", nameSpan.Start, nameSpan.Length);
            }
        }

        SkipMarkupWhitespace();
        if (Current != '=')
        {
            if (isEvent)
                ReportMarkup("FLET1919", $"{name} takes a function: {name}={{listener}}.", nameSpan.Start, nameSpan.Length);
            else
                template.Html.Append(' ').Append(attribute);
            return true;
        }
        _position++;
        SkipMarkupWhitespace();

        if (Current is '"' or '\'')
        {
            int valueStart = _position;
            string? value = ScanQuoted();
            if (value is null)
                return false;
            if (isEvent)
            {
                ReportMarkup("FLET1919", $"{name} takes a function, not a string: {name}={{listener}}.",
                    valueStart, _position - valueStart);
                return true;
            }
            if (FletMarkupFacts.IsUrlAttribute(attribute) && FletMarkupFacts.IsScriptUrl(value))
            {
                ReportMarkup("FLET1921", $"A {attribute} cannot be a javascript: address.", valueStart, _position - valueStart);
                return true;
            }
            if (attribute == "style" && FletMarkupFacts.IsUnsafeStyle(value))
            {
                ReportMarkup("FLET1921", "A style written in markup holds no url(), no @import and no escape: put the picture in the page's style sheet.",
                    valueStart, _position - valueStart);
                return true;
            }
            template.Html.Append(' ').Append(attribute).Append("=\"").Append(FletMarkupFacts.EscapeAttribute(value)).Append('"');
            return true;
        }

        if (Current != '{')
        {
            ReportMarkup("FLET1917", $"An attribute's value is a string or an {{expression}}: {name}=\"…\" or {name}={{…}}.",
                _position, 1);
            return true;
        }

        int braceStart = _position;
        _position++;
        Lexer expression = SubLexer(_position, _limit);
        List<SyntaxToken> valueTokens = ReadBalanced(expression, SyntaxKind.CloseBraceToken, out bool closedValue);
        _position = expression._position;
        if (!closedValue)
        {
            ReportMarkup("FLET1914", $"The value of '{name}' is not closed: expected '}}'.", braceStart, 1);
            return false;
        }
        if (valueTokens.Count == 0)
        {
            ReportMarkup("FLET1916", $"'{name}' needs a value between its braces.", braceStart, _position - braceStart);
            return true;
        }

        List<SyntaxToken> operation = [];
        if (isEvent)
        {
            Glue(operation, start, $", {hole()}, \"{name[2..].ToLowerInvariant()}\", ");
            operation.AddRange(valueTokens);
            Glue(operation, start, ")");
            template.Operations.Add(("fx_on", operation));
            return true;
        }
        string function = attribute switch
        {
            "style" => "fx_style",
            "value" when !template.InSvg => "fx_value",
            _ => "fx_a"
        };
        Glue(operation, start, function == "fx_a" ? $", {hole()}, \"{attribute}\", " : $", {hole()}, ");
        operation.AddRange(valueTokens);
        Glue(operation, start, ")");
        template.Operations.Add((function, operation));
        return true;
    }

    /// <summary>A component: <c>Name(attribute: value, …, children: …)</c>.</summary>
    private void ScanComponent(string name, TextSpan nameSpan, int start, List<SyntaxToken> output, int depth)
    {
        // The name's own tokens, at their place: an undefined component is reported on its tag.
        Lexer nameLexer = new(_source, nameSpan.Start, nameSpan.End) { _isRoot = false };
        foreach (SyntaxToken token in nameLexer.LexAll())
        {
            if (token.Kind != SyntaxKind.EndOfFileToken)
                output.Add(token);
        }
        if (name.Contains('-') || name.Contains(':'))
            ReportMarkup("FLET1913", $"'{name}' is not a component's name.", nameSpan.Start, nameSpan.Length);
        Glue(output, start, "(");
        bool first = true;
        HashSet<string> seen = new(StringComparer.Ordinal);
        bool selfClosed = false;
        bool closedTag = false;
        while (true)
        {
            SkipMarkupWhitespace();
            if (Current == '\0')
                break;
            if (Current == '/' && Peek(1) == '>')
            {
                _position += 2;
                selfClosed = true;
                closedTag = true;
                break;
            }
            if (Current == '>')
            {
                _position++;
                closedTag = true;
                break;
            }
            int attributeStart = _position;
            if (!(char.IsAsciiLetter(Current) || Current == '_'))
            {
                ReportMarkup("FLET1917", $"Unexpected '{Current}' in a tag.", _position, 1);
                _position++;
                continue;
            }
            while (char.IsAsciiLetterOrDigit(Current) || Current == '_')
                _position++;
            string attribute = _source.GetText(TextSpan.FromBounds(attributeStart, _position));
            if (!seen.Add(attribute))
                ReportMarkup("FLET1917", $"The argument '{attribute}' is given twice.", attributeStart, attribute.Length);
            if (!first)
                Glue(output, attributeStart, ",");
            first = false;
            output.Add(new SyntaxToken(SyntaxKind.IdentifierToken, attributeStart, attribute));
            Glue(output, attributeStart, ":");
            SkipMarkupWhitespace();
            if (Current != '=')
            {
                Glue(output, attributeStart, "true");
                continue;
            }
            _position++;
            SkipMarkupWhitespace();
            if (Current is '"' or '\'')
            {
                int valueStart = _position;
                string? value = ScanQuoted();
                if (value is null)
                    break;
                output.Add(new SyntaxToken(SyntaxKind.StringToken, valueStart,
                    _source.GetText(TextSpan.FromBounds(valueStart, _position)), value));
                continue;
            }
            if (Current != '{')
            {
                ReportMarkup("FLET1917", $"An argument's value is a string or an {{expression}}.", _position, 1);
                Glue(output, attributeStart, "null");
                continue;
            }
            int braceStart = _position;
            _position++;
            Lexer expression = SubLexer(_position, _limit);
            List<SyntaxToken> valueTokens = ReadBalanced(expression, SyntaxKind.CloseBraceToken, out bool closedValue);
            _position = expression._position;
            if (!closedValue)
            {
                ReportMarkup("FLET1914", $"The value of '{attribute}' is not closed: expected '}}'.", braceStart, 1);
                Glue(output, attributeStart, "null");
                break;
            }
            if (valueTokens.Count == 0)
            {
                ReportMarkup("FLET1916", $"'{attribute}' needs a value between its braces.", braceStart, _position - braceStart);
                Glue(output, attributeStart, "null");
                continue;
            }
            output.AddRange(valueTokens);
        }
        if (!closedTag)
        {
            ReportMarkup("FLET1914", $"<{name}> is not closed: expected '>' or '/>'.", nameSpan.Start, nameSpan.Length);
            Glue(output, start, ")");
            return;
        }
        if (selfClosed)
        {
            Glue(output, start, ")");
            return;
        }

        // Children: a list of nodes, built in order.
        List<(string Function, List<SyntaxToken> Arguments)> kids = [];
        ScanChildren(name, nameSpan, depth,
            text =>
            {
                List<SyntaxToken> arguments = [];
                Glue(arguments, start, ", " + FletMarkupFacts.QuoteFroglet(text) + ")");
                kids.Add(("fx_k", arguments));
            },
            () =>
            {
                int childStart = _position;
                List<SyntaxToken> arguments = [];
                Glue(arguments, childStart, ", ");
                ScanElement(null, arguments, depth + 1);
                Glue(arguments, childStart, ")");
                kids.Add(("fx_k", arguments));
            },
            (holeStart, value, _, isFor) =>
            {
                List<SyntaxToken> arguments = [];
                // (Among a component's children a for's items are listed into the list the component receives; a hole
                // that reads a state, a for among them, is shown again by std.ui's fx_q, BytecodeCompiler.Ui.)
                Glue(arguments, holeStart, isFor ? ", " + UiAlias + ".fx_list(" : ", ");
                arguments.AddRange(value);
                Glue(arguments, holeStart, isFor ? "))" : ")");
                kids.Add(("fx_k", arguments));
            });
        if (kids.Count > 0)
        {
            if (seen.Contains("children"))
                ReportMarkup("FLET1917", "The argument 'children' is given twice: as an attribute and as content.", nameSpan.Start, nameSpan.Length);
            if (!first)
                Glue(output, start, ",");
            Glue(output, start, "children:");
            for (int index = kids.Count - 1; index >= 0; index--)
                Glue(output, start, UiAlias + "." + kids[index].Function + "(");
            Glue(output, start, UiAlias + ".fx_kids()");
            foreach ((string _, List<SyntaxToken> arguments) in kids)
                output.AddRange(arguments);
        }
        Glue(output, start, ")");
    }

    // ───────────────────────────── holes ─────────────────────────────

    /// <summary>
    /// Reads <c>{expression}</c>, <c>{if (c) a [else b]}</c> or <c>{for (x in xs) [key(k)] a}</c> from its '{' and
    /// writes the expression it is. False (the cursor past the hole) when the hole is empty or a comment.
    /// </summary>
    private bool ScanHole(List<SyntaxToken> output, int holeStart, out bool isFor)
    {
        isFor = false;
        _position = holeStart + 1;
        Lexer lexer = SubLexer(_position, _limit);
        SyntaxToken first = lexer.Lex();
        while (first.Kind == SyntaxKind.NewLineToken)
            first = lexer.Lex();

        if (first.Kind == SyntaxKind.CloseBraceToken)
        {
            // {} or {/* a comment */}: nothing.
            _position = lexer._position;
            return false;
        }

        if (first.Kind == SyntaxKind.IfKeyword)
        {
            if (lexer.Lex().Kind != SyntaxKind.OpenParenthesisToken)
                return HoleError(lexer, holeStart, "Expected '(' after if: {if (condition) …}.");
            List<SyntaxToken> condition = ReadBalanced(lexer, SyntaxKind.CloseParenthesisToken, out bool closed);
            if (!closed || condition.Count == 0)
                return HoleError(lexer, holeStart, "Expected a condition: {if (condition) …}.");
            lexer._previousKind = SyntaxKind.BadToken;
            List<SyntaxToken> then = ReadBody(lexer, stopAtElse: true, out SyntaxKind thenEnd);
            if (then.Count == 0 || thenEnd == SyntaxKind.EndOfFileToken)
                return HoleError(lexer, holeStart, "Expected what the if shows: {if (condition) <b>…</b>}.");
            List<SyntaxToken>? otherwise = null;
            if (thenEnd == SyntaxKind.ElseKeyword)
            {
                lexer._previousKind = SyntaxKind.BadToken;
                otherwise = ReadBody(lexer, stopAtElse: false, out SyntaxKind elseEnd);
                if (otherwise.Count == 0 || elseEnd != SyntaxKind.CloseBraceToken)
                    return HoleError(lexer, holeStart, "Expected what the else shows: {if (condition) … else …}.");
            }
            _position = lexer._position;
            // if (c) opt(a) else nil(a): both arms have the optional type of a; nil does not evaluate it.
            Glue(output, holeStart, "if (");
            output.AddRange(condition);
            Glue(output, holeStart, ") " + UiAlias + ".fx_opt(");
            output.AddRange(then);
            if (otherwise is null)
            {
                Glue(output, holeStart, ") else " + UiAlias + ".fx_nil(");
                output.AddRange(then);
            }
            else
            {
                Glue(output, holeStart, ") else " + UiAlias + ".fx_opt(");
                output.AddRange(otherwise);
            }
            Glue(output, holeStart, ")");
            return true;
        }

        if (first.Kind == SyntaxKind.ForKeyword)
        {
            if (lexer.Lex().Kind != SyntaxKind.OpenParenthesisToken)
                return HoleError(lexer, holeStart, "Expected '(' after for: {for (item in items) …}.");
            SyntaxToken variable = lexer.Lex();
            if (variable.Kind != SyntaxKind.IdentifierToken || lexer.Lex().Kind != SyntaxKind.InKeyword)
                return HoleError(lexer, holeStart, "Expected a name and in: {for (item in items) …}.");
            List<SyntaxToken> items = ReadBalanced(lexer, SyntaxKind.CloseParenthesisToken, out bool closed);
            if (!closed || items.Count == 0)
                return HoleError(lexer, holeStart, "Expected the items: {for (item in items) …}.");
            List<SyntaxToken>? key = null;
            int probe = lexer._position;
            while (probe < _limit && char.IsWhiteSpace(_source[probe]))
                probe++;
            int afterKey = probe + 3;
            if (afterKey < _limit && _source.GetText(TextSpan.FromBounds(probe, afterKey)) == "key")
            {
                while (afterKey < _limit && _source[afterKey] is ' ' or '\t')
                    afterKey++;
                if (afterKey < _limit && _source[afterKey] == '(')
                {
                    lexer._position = afterKey + 1;
                    key = ReadBalanced(lexer, SyntaxKind.CloseParenthesisToken, out bool keyClosed);
                    if (!keyClosed || key.Count == 0)
                        return HoleError(lexer, holeStart, "Expected the key: {for (item in items) key(item.id) …}.");
                }
            }
            lexer._previousKind = SyntaxKind.BadToken;
            List<SyntaxToken> body = ReadBody(lexer, stopAtElse: false, out SyntaxKind bodyEnd);
            if (body.Count == 0 || bodyEnd != SyntaxKind.CloseBraceToken)
                return HoleError(lexer, holeStart, "Expected what each item shows: {for (item in items) <li>…</li>}.");
            _position = lexer._position;
            // A function that lists the items into what std.ui gives it (fx_each): the for statement gives the item
            // its type, and each item is its key, what it is (str: a change renders it again) and the function that
            // renders it, kept by std.ui under the list's id.
            string list = "__fx_l" + holeStart.ToString(CultureInfo.InvariantCulture);
            string keys = "__fx_k" + holeStart.ToString(CultureInfo.InvariantCulture);
            string marks = "__fx_m" + holeStart.ToString(CultureInfo.InvariantCulture);
            Glue(output, holeStart, "fun(" + list + ": Int, " + keys + ": List<String>, " + marks +
                ": Map<String, String>): Void {\nfor (");
            output.Add(variable);
            Glue(output, holeStart, " in ");
            output.AddRange(items);
            Glue(output, holeStart, ") {\n" + UiAlias + ".fx_item(" + list + ", " + keys + ", " + marks + ", str(");
            if (key is null)
                Glue(output, holeStart, keys + ".length");
            else
                output.AddRange(key);
            Glue(output, holeStart, "), str(");
            output.Add(new SyntaxToken(variable.Kind, variable.Position, variable.Text, variable.Value));
            Glue(output, holeStart, "), fun(): Node { return " + UiAlias + ".fx_node(");
            output.AddRange(body);
            Glue(output, holeStart, "); });\n}\n}");
            isFor = true;
            return true;
        }

        // A plain expression: the first token, then the rest up to the closing brace.
        List<SyntaxToken> expression = [first];
        int depth = first.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken ? 1 : 0;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
                return HoleError(lexer, holeStart, "This hole is not closed: expected '}'.");
            if (token.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
                depth++;
            else if (token.Kind is SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBracketToken)
                depth--;
            else if (token.Kind == SyntaxKind.CloseBraceToken && depth-- == 0)
                break;
            expression.Add(token);
        }
        _position = lexer._position;
        Drain(lexer);
        output.AddRange(expression);
        return true;
    }

    private bool HoleError(Lexer lexer, int holeStart, string message)
    {
        Drain(lexer);
        ReportMarkup("FLET1916", message, holeStart, 1);
        // Leave the cursor on the brace: the caller steps over it and reads on as text. A hole the file ends in is
        // not read again as text: what follows its brace was read once already, and reading it again at each level
        // of a deep nesting would read the file once per level.
        _position = lexer._position >= _limit ? _limit : holeStart;
        return false;
    }

    /// <summary>
    /// The tokens up to the closing token of a group whose opening token was just read (nested groups included);
    /// <paramref name="closed"/> is false at the end of the file.
    /// </summary>
    private List<SyntaxToken> ReadBalanced(Lexer lexer, SyntaxKind close, out bool closed)
    {
        List<SyntaxToken> tokens = [];
        int depth = 0;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
            {
                closed = false;
                Drain(lexer);
                return tokens;
            }
            if (token.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
            {
                depth++;
            }
            else if (token.Kind is SyntaxKind.CloseBraceToken or SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBracketToken)
            {
                if (depth == 0 && token.Kind == close)
                    break;
                depth--;
            }
            tokens.Add(token);
        }
        closed = true;
        Drain(lexer);
        return tokens;
    }

    /// <summary>What an if or a for shows: tokens up to the hole's closing brace, or to an <c>else</c> of this if.</summary>
    private List<SyntaxToken> ReadBody(Lexer lexer, bool stopAtElse, out SyntaxKind end)
    {
        List<SyntaxToken> tokens = [];
        int depth = 0;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
            {
                end = SyntaxKind.EndOfFileToken;
                break;
            }
            if (token.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
            {
                depth++;
            }
            else if (token.Kind is SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBracketToken)
            {
                depth--;
            }
            else if (token.Kind == SyntaxKind.CloseBraceToken && depth-- == 0)
            {
                end = SyntaxKind.CloseBraceToken;
                break;
            }
            else if (stopAtElse && depth == 0 && token.Kind == SyntaxKind.ElseKeyword)
            {
                end = SyntaxKind.ElseKeyword;
                break;
            }
            if (token.Kind == SyntaxKind.NewLineToken && depth == 0)
                continue;
            tokens.Add(token);
        }
        Drain(lexer);
        return tokens;
    }

    /// <summary>Takes the diagnostics <paramref name="lexer"/> reported since the last call.</summary>
    private void Drain(Lexer lexer)
    {
        Diagnostics.AddRange(lexer.Diagnostics.Skip(lexer._drainedDiagnostics).ToArray());
        lexer._drainedDiagnostics = lexer.Diagnostics.Count;
    }

    // ───────────────────────────── state, derived, effect, store, components ─────────────────────────────

    /// <summary>
    /// At the start of a statement: <c>state name = value</c>, <c>derived name = expression</c>,
    /// <c>effect { … }</c>, <c>store { name: Type = value … }</c>, and a component's function
    /// (<c>fun Name(…): Node { … }</c>), each written as the Froglet over std.ui's signals that it is (§2.3).
    /// </summary>
    private bool TryLexUiStatement()
    {
        if (!char.IsAsciiLetter(Current))
            return false;
        bool afterExport = _previousRawKind == SyntaxKind.ExportKeyword;
        if (!afterExport && _previousRawKind is not (SyntaxKind.BadToken or SyntaxKind.NewLineToken
                or SyntaxKind.SemicolonToken or SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken))
        {
            return false;
        }
        int start = _position;
        int end = start;
        while (end < _limit && (char.IsAsciiLetterOrDigit(_source[end]) || _source[end] == '_'))
            end++;
        string word = _source.GetText(TextSpan.FromBounds(start, end));
        int next = end;
        while (next < _limit && _source[next] is ' ' or '\t')
            next++;
        if (next == end && word != "effect" && word != "store")
            return false;
        if (word is not ("fun" or "state" or "derived" or "effect" or "store") || Markup!.Depth >= MaxMarkupDepth)
            return false;
        // After a function, an effect or a store whose block the file never closes, all that follows is inside it:
        // reading each later one to the file's end again would read the file once per line.
        if (word is "fun" or "effect" or "store" && start > Markup.UnclosedFrom)
            return false;
        List<SyntaxToken> tokens = [];
        Markup.Depth++;
        bool written;
        try
        {
            written = LexUiStatement(word, start, next, afterExport, tokens);
        }
        finally
        {
            Markup.Depth--;
        }
        if (!written || tokens.Count == 0)
        {
            _position = start;
            return false;
        }
        Markup.UsesUi = true;
        EnqueueInOrder(tokens);
        return true;
    }

    private bool LexUiStatement(string word, int start, int next, bool afterExport, List<SyntaxToken> tokens)
    {
        return word switch
        {
            "fun" => LexComponent(start, tokens),
            "state" when !afterExport => LexState(start, next, FletStateMarker.State, tokens),
            "derived" when !afterExport => LexState(start, next, FletStateMarker.Derived, tokens),
            "effect" when !afterExport && next < _limit && _source[next] == '{' => LexEffect(start, next, tokens),
            "store" when !afterExport && next < _limit && _source[next] == '{' => LexStore(start, next, tokens),
            _ => false
        };
    }

    /// <summary><c>state name [: Type] = value</c> and <c>derived name [: Type] = expression</c>.</summary>
    private bool LexState(int start, int nameStart, FletStateMarker marker, List<SyntaxToken> output)
    {
        int nameEnd = nameStart;
        while (nameEnd < _limit && (char.IsAsciiLetterOrDigit(_source[nameEnd]) || _source[nameEnd] == '_'))
            nameEnd++;
        if (nameEnd == nameStart || char.IsAsciiDigit(_source[nameStart]))
            return false;
        int after = nameEnd;
        while (after < _limit && _source[after] is ' ' or '\t')
            after++;
        bool assigned = after < _limit && _source[after] == '=' && !(after + 1 < _limit && _source[after + 1] == '=');
        if (!assigned && !(after < _limit && _source[after] == ':'))
            return false;
        string name = _source.GetText(TextSpan.FromBounds(nameStart, nameEnd));
        string id = name + FletStateMarkers.IdSuffix;

        // The declaration's own tokens, up to the end of its statement.
        Lexer lexer = SubLexer(nameStart, _limit);
        List<SyntaxToken> declaration = [];
        int depth = 0;
        int stop = _limit;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
                break;
            if (token.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
            {
                depth++;
            }
            else if (token.Kind is SyntaxKind.CloseBraceToken or SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBracketToken)
            {
                if (depth == 0)
                {
                    stop = token.Position;
                    break;
                }
                depth--;
            }
            else if (depth == 0 && token.Kind is SyntaxKind.SemicolonToken or SyntaxKind.NewLineToken)
            {
                stop = token.Position;
                break;
            }
            declaration.Add(token);
        }
        Drain(lexer);
        int equals = declaration.FindIndex(token => token.Kind == SyntaxKind.EqualsToken);
        if (equals < 0 || equals == declaration.Count - 1)
        {
            ReportMarkup("FLET1934", $"A {(marker == FletStateMarker.State ? "state" : "derived value")} is given its value where it is declared: {(marker == FletStateMarker.State ? "state" : "derived")} {name} = …;",
                start, nameEnd - start);
            _position = stop;
            Glue(output, start, "var " + name + " = null");
            return true;
        }

        Glue(output, start, "const " + id + " = " + UiAlias + ".sg_new();");
        output.Add(new SyntaxToken(SyntaxKind.VarKeyword, start, "var", marker));
        output.AddRange(declaration);
        if (marker == FletStateMarker.Derived)
        {
            // Computed again by this function, which assigns the variable itself (the name left as it is).
            Glue(output, start, ";" + UiAlias + ".sg_derive(" + id + ", fun(): Void {");
            output.Add(new SyntaxToken(SyntaxKind.IdentifierToken, nameStart, name, FletStateMarker.Raw));
            Glue(output, start, "=");
            output.AddRange(declaration.Skip(equals + 1));
            Glue(output, start, ";})");
        }
        _position = stop;
        return true;
    }

    /// <summary><c>effect { … }</c>: <c>__ui.sg_effect(fun() { … })</c>.</summary>
    private bool LexEffect(int start, int brace, List<SyntaxToken> output)
    {
        Lexer lexer = SubLexer(brace, _limit);
        SyntaxToken open = lexer.Lex();
        List<SyntaxToken> body = ReadBalanced(lexer, SyntaxKind.CloseBraceToken, out bool closed);
        if (!closed)
        {
            ReportMarkup("FLET1934", "This effect is not closed: expected '}'.", start, 6);
            Markup!.NoteUnclosed(start);
            return false;
        }
        Glue(output, start, UiAlias + ".sg_effect(fun(): Void");
        output.Add(open);
        output.AddRange(body);
        Glue(output, Math.Max(start, lexer._position - 1), "})");
        _position = lexer._position;
        return true;
    }

    /// <summary>
    /// <c>store { name: Type = value … }</c>: the file's shared states. Each field is a variable of the module, read
    /// with <c>name()</c> (a read the observer that runs depends on), written with <c>setName(value)</c>, and said
    /// changed with <c>touchName()</c> after it was changed in place (a list added to).
    /// </summary>
    private bool LexStore(int start, int brace, List<SyntaxToken> output)
    {
        Lexer lexer = SubLexer(brace + 1, _limit);
        int fields = 0;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or SyntaxKind.CommaToken)
                continue;
            if (token.Kind == SyntaxKind.CloseBraceToken)
                break;
            if (token.Kind != SyntaxKind.IdentifierToken || lexer.Lex().Kind != SyntaxKind.ColonToken)
            {
                Drain(lexer);
                ReportMarkup("FLET1934", "A store holds fields: name: Type = value, one per line.",
                    token.Kind == SyntaxKind.EndOfFileToken ? start : token.Position,
                    token.Kind == SyntaxKind.EndOfFileToken ? 5 : Math.Max(1, token.Text.Length));
                if (token.Kind == SyntaxKind.EndOfFileToken)
                {
                    Markup!.NoteUnclosed(start);
                    return false;
                }
                continue;
            }
            List<SyntaxToken> type = [];
            List<SyntaxToken> value = [];
            bool inValue = false;
            int depth = 0;
            bool closedStore = false;
            while (true)
            {
                SyntaxToken part = lexer.Lex();
                if (part.Kind == SyntaxKind.EndOfFileToken)
                    break;
                if (part.Kind is SyntaxKind.OpenBraceToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or SyntaxKind.QuestionOpenBracketToken)
                {
                    depth++;
                }
                else if (part.Kind is SyntaxKind.CloseBraceToken or SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBracketToken)
                {
                    if (depth == 0)
                    {
                        closedStore = part.Kind == SyntaxKind.CloseBraceToken;
                        break;
                    }
                    depth--;
                }
                else if (depth == 0 && part.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
                {
                    break;
                }
                else if (depth == 0 && part.Kind == SyntaxKind.CommaToken && inValue)
                {
                    break;
                }
                else if (depth == 0 && !inValue && part.Kind == SyntaxKind.EqualsToken)
                {
                    inValue = true;
                    continue;
                }
                (inValue ? value : type).Add(part);
            }
            if (type.Count == 0 || value.Count == 0)
            {
                ReportMarkup("FLET1934", $"The store's field '{token.Text}' needs its type and its first value: {token.Text}: Type = value.",
                    token.Position, token.Text.Length);
            }
            else
            {
                fields++;
                string name = token.Text;
                string variable = "__st_" + name;
                string id = variable + FletStateMarkers.IdSuffix;
                string capital = char.ToUpperInvariant(name[0]) + name[1..];
                Glue(output, token.Position, "\nvar " + variable + ":");
                output.AddRange(type);
                Glue(output, token.Position, "=");
                output.AddRange(value);
                Glue(output, token.Position, ";\nconst " + id + " = " + UiAlias + ".sg_new();\nexport fun " + name + "():");
                output.AddRange(type);
                Glue(output, token.Position, "{\n" + UiAlias + ".sg_t(" + id + ");\nreturn " + variable + ";\n}\nexport fun set" + capital + "(value:");
                output.AddRange(type);
                Glue(output, token.Position, ") {\nif (" + variable + " == value) {\nreturn;\n}\n" + variable + " = value;\n" + UiAlias + ".sg_w(" + id + ");\n}\nexport fun touch" + capital +
                    "() {\n" + UiAlias + ".sg_w(" + id + ");\n}\n");
            }
            if (closedStore)
                break;
        }
        Drain(lexer);
        _position = lexer._position;
        if (fields == 0)
            Glue(output, start, "\n");
        return true;
    }

    /// <summary>
    /// A component, <c>fun Name(…): Node { … }</c> (or <c>: Element</c>): its body runs with no observer, so that
    /// what it reads outside its markup makes nothing depend on it (the hole that shows the component is not run
    /// again, and the component made again, each time a state it only looked at changes).
    /// </summary>
    private bool LexComponent(int start, List<SyntaxToken> output)
    {
        Lexer lexer = SubLexer(start, _limit);
        // (Not the start of a statement for this lexer: it reads the function itself, not this rule again.)
        lexer._previousRawKind = SyntaxKind.DotToken;
        SyntaxToken fun = lexer.Lex();
        SyntaxToken name = lexer.Lex();
        if (fun.Kind != SyntaxKind.FunKeyword || name.Kind != SyntaxKind.IdentifierToken || !char.IsAsciiLetterUpper(name.Text[0]))
            return false;
        SyntaxToken open = lexer.Lex();
        if (open.Kind != SyntaxKind.OpenParenthesisToken)
            return false;
        List<SyntaxToken> parameters = ReadBalanced(lexer, SyntaxKind.CloseParenthesisToken, out bool closed);
        if (!closed)
            return false;
        int closeAt = lexer._position - 1;
        SyntaxToken colon = lexer.Lex();
        SyntaxToken type = lexer.Lex();
        SyntaxToken brace = lexer.Lex();
        if (colon.Kind != SyntaxKind.ColonToken || type.Kind != SyntaxKind.IdentifierToken ||
            type.Text is not ("Node" or "Element") || brace.Kind != SyntaxKind.OpenBraceToken)
        {
            return false;
        }
        List<SyntaxToken> body = ReadBalanced(lexer, SyntaxKind.CloseBraceToken, out bool bodyClosed);
        if (!bodyClosed)
        {
            Markup!.NoteUnclosed(start);
            return false;
        }
        int end = Math.Max(start, lexer._position - 1);
        output.Add(fun);
        output.Add(name);
        output.Add(open);
        output.AddRange(parameters);
        output.Add(new SyntaxToken(SyntaxKind.CloseParenthesisToken, closeAt, ")"));
        output.Add(colon);
        output.Add(type);
        output.Add(brace);
        Glue(output, brace.Position, "\nconst __fx_obs = " + UiAlias + ".sg_off();\nconst __fx_res: " + type.Text + " = (fun(): " + type.Text + " {");
        output.AddRange(body);
        Glue(output, end, "\n})();\nreturn " + UiAlias + ".sg_on(__fx_obs, __fx_res);\n}");
        _position = lexer._position;
        return true;
    }

    // ───────────────────────────── characters ─────────────────────────────

    private static bool IsTagNameCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':';

    private static bool IsAttributeNameStart(char character) =>
        char.IsAsciiLetter(character) || character is '_' or ':';

    private static bool IsAttributeNameCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':';

    private void SkipMarkupWhitespace()
    {
        while (char.IsWhiteSpace(Current))
            _position++;
    }

    /// <summary>After an error the scanner cannot recover from: to the end of the line.</summary>
    private void SkipToEndOfMarkup()
    {
        while (Current != '\0' && Current is not '\r' and not '\n')
            _position++;
    }

    /// <summary>A quoted attribute value (either quote), its character references decoded; null when unterminated.</summary>
    private string? ScanQuoted()
    {
        char quote = Current;
        int start = _position++;
        int textStart = _position;
        while (Current != '\0' && Current != quote)
            _position++;
        if (Current == '\0')
        {
            ReportMarkup("FLET1914", "This attribute value is not closed.", start, 1);
            return null;
        }
        string raw = _source.GetText(TextSpan.FromBounds(textStart, _position));
        _position++;
        return DecodeEntities(raw, textStart);
    }

    /// <summary>Decodes &amp;amp; &amp;lt; &amp;gt; &amp;quot; &amp;apos; &amp;nbsp; and numeric references; any other is an error.</summary>
    private string DecodeEntities(string text, int at)
    {
        if (!text.Contains('&'))
            return text;
        StringBuilder decoded = new(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            char current = text[index];
            int end = current == '&' ? text.IndexOf(';', index) : -1;
            if (current != '&' || end < 0 || end - index > 10)
            {
                decoded.Append(current);
                continue;
            }
            string name = text[(index + 1)..end];
            string? value = name switch
            {
                "amp" => "&",
                "lt" => "<",
                "gt" => ">",
                "quot" => "\"",
                "apos" => "'",
                "nbsp" => " ",
                _ => null
            };
            if (value is null && name.Length > 1 && name[0] == '#')
            {
                bool hex = name[1] is 'x' or 'X';
                if (int.TryParse(hex ? name[2..] : name[1..], hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                        CultureInfo.InvariantCulture, out int code) &&
                    code is > 0 and <= 0x10FFFF && code is < 0xD800 or > 0xDFFF)
                {
                    value = char.ConvertFromUtf32(code);
                }
            }
            if (value is null)
            {
                bool looksLikeReference = name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '#');
                if (looksLikeReference)
                {
                    ReportMarkup("FLET1915",
                        $"'&{name};' is not a character reference markup knows (amp, lt, gt, quot, apos, nbsp, #number): write the character itself.",
                        Math.Min(at, Math.Max(0, _limit - 1)), 1);
                }
                decoded.Append(current);
                continue;
            }
            decoded.Append(value);
            index = end;
        }
        return decoded.ToString();
    }

    /// <summary>Lexes <paramref name="code"/> and adds its tokens, all placed at <paramref name="anchor"/>.</summary>
    private void Glue(List<SyntaxToken> output, int anchor, string code)
    {
        Lexer lexer = new(SourceText.From(code, "<markup>"));
        foreach (SyntaxToken token in lexer.LexAll())
        {
            if (token.Kind == SyntaxKind.EndOfFileToken)
                continue;
            // Kept inside the file, whatever the token's length: a diagnostic about it points at the element.
            int position = Math.Max(0, Math.Min(anchor, _source.Length - token.Text.Length));
            output.Add(new SyntaxToken(token.Kind, position, token.Text, token.Value));
        }
    }

    private void ReportMarkup(string code, string message, int start, int length)
    {
        int clampedStart = Math.Clamp(start, 0, _source.Length);
        int clampedLength = Math.Clamp(length, 0, _source.Length - clampedStart);
        Diagnostics.Report(code, message, _source, new TextSpan(clampedStart, clampedLength));
    }
}

/// <summary>What a <c>.fletx</c> file's markup declares.</summary>
public sealed class FletMarkupInfo
{
    /// <summary>The templates the file's root elements clone: id (<c>fx-…</c>, from the content) to HTML.</summary>
    public SortedDictionary<string, string> Templates { get; } = new(StringComparer.Ordinal);

    /// <summary>Every tag read, in order, for tools.</summary>
    public List<FletMarkupElement> Elements { get; } = [];

    /// <summary>True when the file needs std.ui.</summary>
    public bool UsesUi { get; set; }

    /// <summary>How deep the scanner is in what it reads (it calls itself for what is nested); bounded.</summary>
    internal int Depth { get; set; }

    /// <summary>Where the first block the file never closes starts (a component, an effect, a store), or int.MaxValue.</summary>
    internal int UnclosedFrom { get; private set; } = int.MaxValue;

    internal void NoteUnclosed(int start) => UnclosedFrom = Math.Min(UnclosedFrom, start);

    /// <summary>The templates of <paramref name="text"/> when it is a <c>.fletx</c> file, else none.</summary>
    public static IReadOnlyDictionary<string, string> TemplatesOf(SourceText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Lexer.IsMarkupFile(text.FilePath))
            return new Dictionary<string, string>();
        Lexer lexer = new(text);
        lexer.LexAll();
        return lexer.Markup?.Templates ?? new SortedDictionary<string, string>();
    }
}

/// <summary>One tag of a <c>.fletx</c> file.</summary>
/// <param name="Name">The tag's name as written.</param>
/// <param name="NameSpan">Where the name is in the opening tag.</param>
/// <param name="IsComponent">True for a component (a function call), false for an HTML or SVG element.</param>
public sealed record FletMarkupElement(string Name, TextSpan NameSpan, bool IsComponent);
