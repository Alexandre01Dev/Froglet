using System.Text;
using Froglet.Syntax;
using Froglet.Text;
using FrogletLexer = Froglet.Lexing.Lexer;

namespace Froglet.Workbench;

/// <summary>
/// Lowers a syntax tree to Froglet with the declaration's templates (§3.6), writing the source map as it goes: the
/// text of a template is glue mapped to its node, a Froglet hole or a token spliced as written is verbatim.
/// </summary>
internal sealed class WorkbenchLowerer
{
    private readonly LanguageDeclaration _language;
    private readonly IReadOnlyList<WorkbenchToken> _tokens;
    private readonly List<WorkbenchDiagnostic> _diagnostics;
    private readonly Extensions.FletFreshNames _names;
    private readonly string _fileName;
    private readonly string? _runtimeInclude;
    private readonly SortedSet<string> _checkedTypes = new(StringComparer.Ordinal);
    private readonly HashSet<int> _checkedNames = [];

    private StringBuilder _output = new();
    private List<FletSourceMapSegment> _segments = [];

    public WorkbenchLowerer(LanguageDeclaration language, IReadOnlyList<WorkbenchToken> tokens,
        List<WorkbenchDiagnostic> diagnostics, string fileName, string? runtimeInclude, int outputCap, Extensions.FletFreshNames names)
    {
        _names = names;
        _language = language;
        _tokens = tokens;
        _diagnostics = diagnostics;
        _fileName = fileName;
        _runtimeInclude = runtimeInclude;
        _outputLeft = outputCap;
        _outputCap = outputCap;
        _stepsLeft = Math.Max(MinimumSteps, StepsPerToken * tokens.Count);
    }

    /// <summary>The prefix of the functions a typed splice calls (<c>{text: String}</c>).</summary>
    public const string CheckPrefix = "__wb_";

    /// <summary>
    /// Elements lowered at most, per token of the file (and at least <see cref="MinimumSteps"/>): a template that
    /// splices a recursive child twice doubles its work at each level, with or without output.
    /// </summary>
    public const int StepsPerToken = 64;

    public const int MinimumSteps = 1 << 16;

    private readonly HashSet<CstNode> _lowering = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _selfSplices = new(StringComparer.Ordinal);
    private string? _rendering;
    private readonly int _outputCap;
    private int _outputLeft;
    private int _stepsLeft;

    /// <summary>Thrown when the lowering exceeds its output or its steps; the diagnostic is already reported.</summary>
    private sealed class Stopped : Exception;

    /// <summary>The generated text and its segments, or null when the lowering ran away (FLW1201 is reported).</summary>
    public (string Text, List<FletSourceMapSegment> Segments)? Lower(CstNode root)
    {
        try
        {
            LowerNode(root);
            if (_checkedTypes.Count > 0)
            {
                // A typed splice is a call to an identity function of that type: a value of another type is a type
                // error at the spliced child, which the source map puts where the user wrote it.
                Glue("\n", root.Span);
                foreach (string type in _checkedTypes)
                    Glue($"fun {CheckPrefix}{type}(value: {type}): {type} {{ return value; }}\n", root.Span);
            }
        }
        catch (Stopped)
        {
            return null;
        }
        return (_output.ToString(), _segments);
    }

    private void LowerElement(CstElement element, CstNode context)
    {
        if (--_stepsLeft < 0)
        {
            _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Output,
                $"the lowering does more than {Math.Max(MinimumSteps, StepsPerToken * _tokens.Count)} steps: a template " +
                "splices the same part of the file too many times", new TextSpan(0, 0)));
            throw new Stopped();
        }
        if (element.Node is { } node)
            LowerNode(node);
        else
            LowerToken(element.TokenIndex, context);
    }

    private void LowerNode(CstNode node)
    {
        if (node.IsError)
            return;
        // A template that splices a node it is inside of ({Script} in Scene's template) would lower it forever.
        if (!_lowering.Add(node))
        {
            string owner = _rendering ?? node.Rule;
            if (_selfSplices.Add(owner + " " + node.Rule))
            {
                _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Output,
                    $"the lowering of '{owner}' splices '{node.Rule}', which it is inside of: a template may splice " +
                    "what its node holds, not a node it is part of", node.Span));
            }
            return;
        }
        try
        {
            if (_language.Lowerings.TryGetValue(node.Rule, out Template? template))
            {
                Render(template, node, token: null);
                return;
            }
            foreach (CstElement child in node.Children)
                LowerElement(child, node);
        }
        finally
        {
            _lowering.Remove(node);
        }
    }

    private void LowerToken(int index, CstNode context)
    {
        WorkbenchToken token = _tokens[index];
        if (token.Kind == WorkbenchTokenKind.Froglet)
        {
            Verbatim(token.Text, token.Span.Start);
            // A hole whose last line holds a // comment would comment out the glue after it: end that line. A newline
            // is only whitespace to Froglet, so one written for a "//" inside a string does no harm.
            int lastLine = token.Text.LastIndexOf('\n') + 1;
            if (token.Text.IndexOf("//", lastLine, StringComparison.Ordinal) >= 0)
                Glue("\n", token.Span);
            return;
        }
        if (_language.Lowerings.TryGetValue(token.Name, out Template? template))
        {
            Render(template, context, token);
            return;
        }
        CheckName(token);
        Verbatim(token.Text, token.Span.Start);
    }

    private void Render(Template template, CstNode node, WorkbenchToken? token)
    {
        TextSpan anchor = token?.Span ?? node.Span;
        string? outer = _rendering;
        _rendering = template.Owner;
        try
        {
            foreach (TemplatePart part in template.Parts)
            {
                switch (part)
                {
                    case TextPart text:
                        Glue(text.Text, anchor);
                        break;
                    case SplicePart splice:
                        RenderSplice(splice, node, token, anchor);
                        break;
                    case EachPart each:
                        RenderEach(each, node);
                        break;
                }
            }
        }
        finally
        {
            _rendering = outer;
        }
    }

    private void RenderSplice(SplicePart splice, CstNode node, WorkbenchToken? token, TextSpan anchor)
    {
        IReadOnlyList<string> path = splice.Path;
        if (path is ["local", var key])
        {
            Glue(_names.Local(node, key), anchor);
            return;
        }
        if (path is ["runtime"])
        {
            Glue(_runtimeInclude ?? "", anchor);
            return;
        }
        if (path is ["file", "name"])
        {
            Glue(_fileName, anchor);
            return;
        }
        if (path is ["text"] && token is not null)
        {
            if (splice.Transforms.Count == 0)
                Verbatim(token.Text, token.Span.Start);
            else
                Glue(Transform(token.Text, splice.Transforms), token.Span);
            return;
        }

        CstElement? element = Resolve(path, node).FirstOrDefault();
        if (element is null)
            return;
        if (splice.Transforms.Count > 0)
        {
            WorkbenchToken? first = element.IsToken ? _tokens[element.TokenIndex] : FirstToken(element.Node!);
            if (first is not null)
                Glue(Transform(first.Text, splice.Transforms), first.Span);
            return;
        }
        if (splice.Type is { } type)
        {
            _checkedTypes.Add(type);
            TextSpan childSpan = element.IsToken ? _tokens[element.TokenIndex].Span : element.Node!.Span;
            Glue($"{CheckPrefix}{type}(", childSpan);
            LowerElement(element, node);
            Glue(")", childSpan);
            return;
        }
        LowerElement(element, node);
    }

    private void RenderEach(EachPart each, CstNode node)
    {
        bool any = false;
        foreach (CstElement element in Resolve(each.Path, node))
        {
            (string text, List<FletSourceMapSegment> segments) = Capture(() => LowerElement(element, node));
            if (text.Length == 0)
                continue;
            if (any && each.Separator.Length > 0)
                Glue(each.Separator, element.IsToken ? _tokens[element.TokenIndex].Span : element.Node!.Span);
            Append(text, segments);
            any = true;
        }
        if (!any && each.Empty is { } empty)
            Glue(empty, node.Span);
    }

    /// <summary>
    /// The elements a path names: a label of the node, then labels below; a path that starts with a rule name starts
    /// from the nearest ancestor of that rule (the node itself included).
    /// </summary>
    private static IEnumerable<CstElement> Resolve(IReadOnlyList<string> path, CstNode node)
    {
        IEnumerable<CstElement> current;
        int start;
        if (node.Labeled(path[0]).Any() || !char.IsAsciiLetterUpper(path[0][0]))
        {
            current = node.Labeled(path[0]);
            start = 1;
        }
        else
        {
            CstNode? ancestor = node;
            while (ancestor is not null && ancestor.Rule != path[0])
                ancestor = ancestor.Parent;
            if (ancestor is null)
                return [];
            current = [new CstElement(null, ancestor, -1)];
            start = 1;
        }
        for (int index = start; index < path.Count; index++)
        {
            string label = path[index];
            current = current.Where(element => element.Node is not null).SelectMany(element => element.Node!.Labeled(label));
        }
        return current.ToArray();
    }

    private WorkbenchToken? FirstToken(CstNode node)
    {
        foreach (CstElement child in node.Children)
        {
            if (child.IsToken)
                return _tokens[child.TokenIndex];
            if (child.Node is not null && FirstToken(child.Node) is { } inner)
                return inner;
        }
        return null;
    }

    /// <summary>A name Froglet reads as a keyword cannot be spliced where the lowering writes an identifier.</summary>
    private void CheckName(WorkbenchToken token)
    {
        if (token.Text.Length == 0 || !(char.IsAsciiLetter(token.Text[0]) || token.Text[0] == '_'))
            return;
        if (!token.Text.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            return;
        // A token spliced twice (a scene's name in the enum and in its scene) is reported once.
        if (!_checkedNames.Add(token.Span.Start))
            return;
        SyntaxKind kind = new FrogletLexer(SourceText.From(token.Text)).Lex().Kind;
        if (kind.ToString().EndsWith("Keyword", StringComparison.Ordinal))
        {
            _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.BadName,
                $"'{token.Text}' cannot be used as a name here: it is a Froglet keyword", token.Span));
        }
        else if (token.Text.StartsWith("__", StringComparison.Ordinal))
        {
            _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.BadName,
                $"'{token.Text}' cannot be used as a name here: names starting with __ belong to the lowering", token.Span));
        }
    }

    private static string Transform(string text, IReadOnlyList<string> transforms)
    {
        foreach (string transform in transforms)
        {
            text = transform switch
            {
                "pascal" => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..],
                "camel" => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..],
                "escape" => Escape(text),
                "unescape" => Unescape(text),
                _ => text,
            };
        }
        return text;
    }

    /// <summary>Text as the inside of a Froglet string literal: it can never become code or interpolation.</summary>
    internal static string Escape(string text)
    {
        StringBuilder escaped = new(text.Length + 8);
        foreach (char character in text)
        {
            escaped.Append(character switch
            {
                '\\' => "\\\\",
                '"' => "\\\"",
                '$' => "\\$",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ => character.ToString(),
            });
        }
        return escaped.ToString();
    }

    /// <summary>Backslash escapes decoded: <c>\n</c>, <c>\t</c>, and any other character taken as itself.</summary>
    internal static string Unescape(string text)
    {
        StringBuilder decoded = new(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '\\' && index + 1 < text.Length)
            {
                char next = text[++index];
                decoded.Append(next switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    _ => next,
                });
                continue;
            }
            decoded.Append(character);
        }
        return decoded.ToString();
    }

    // ───────────────────────────── output ─────────────────────────────

    /// <summary>Counts what is written (captured text once, when it is first written) against the output cap.</summary>
    private void Spend(int length)
    {
        _outputLeft -= length;
        if (_outputLeft >= 0)
            return;
        _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Output,
            $"the lowering writes more than {_outputCap} characters", new TextSpan(0, 0)));
        throw new Stopped();
    }

    private void Glue(string text, TextSpan anchor)
    {
        if (text.Length == 0)
            return;
        Spend(text.Length);
        _segments.Add(new FletSourceMapSegment(new TextSpan(_output.Length, text.Length), anchor, Verbatim: false));
        _output.Append(text);
    }

    private void Verbatim(string text, int sourceStart)
    {
        Spend(text.Length);
        _segments.Add(new FletSourceMapSegment(new TextSpan(_output.Length, text.Length), new TextSpan(sourceStart, text.Length), Verbatim: true));
        _output.Append(text);
    }

    private (string Text, List<FletSourceMapSegment> Segments) Capture(Action write)
    {
        StringBuilder savedOutput = _output;
        List<FletSourceMapSegment> savedSegments = _segments;
        _output = new StringBuilder();
        _segments = [];
        try
        {
            write();
            return (_output.ToString(), _segments);
        }
        finally
        {
            _output = savedOutput;
            _segments = savedSegments;
        }
    }

    private void Append(string text, List<FletSourceMapSegment> segments)
    {
        int offset = _output.Length;
        foreach (FletSourceMapSegment segment in segments)
        {
            _segments.Add(segment with { Generated = new TextSpan(segment.Generated.Start + offset, segment.Generated.Length) });
        }
        _output.Append(text);
    }
}
