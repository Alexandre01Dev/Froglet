using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>An element of a syntax node: a node or a token, with the label it was matched under.</summary>
public sealed record CstElement(string? Label, CstNode? Node, int TokenIndex)
{
    public bool IsToken => Node is null;
}

/// <summary>A node of the concrete syntax tree: a rule that matched, or an error the parser skipped.</summary>
public sealed class CstNode
{
    internal CstNode(string rule, TextSpan span, IReadOnlyList<CstElement> children, bool isError)
    {
        Rule = rule;
        Span = span;
        Children = children;
        IsError = isError;
    }

    /// <summary>The rule, or <c>error</c>.</summary>
    public string Rule { get; }

    public TextSpan Span { get; }

    public IReadOnlyList<CstElement> Children { get; }

    public bool IsError { get; }

    public CstNode? Parent { get; internal set; }

    /// <summary>The elements matched under <paramref name="label"/>, in order.</summary>
    public IEnumerable<CstElement> Labeled(string label) => Children.Where(child => child.Label == label);

    /// <summary>Every node below this one, depth first, itself first.</summary>
    public IEnumerable<CstNode> DescendantsAndSelf()
    {
        yield return this;
        foreach (CstElement child in Children)
        {
            if (child.Node is null)
                continue;
            foreach (CstNode node in child.Node.DescendantsAndSelf())
                yield return node;
        }
    }

    public override string ToString() => $"{Rule} {Span}";
}

/// <summary>A terminal the parser tried at a token, in which rule and under which label: what completion offers.</summary>
public sealed record ExpectedTerminal(string Terminal, bool IsLiteral, string Rule, string? Label);

/// <summary>
/// The packrat PEG parser of a declaration (§3.4): ordered choice, memoised rules, labels, the farthest failure's
/// expected tokens as the error, declared recovery inside repetitions.
/// </summary>
public sealed class WorkbenchParser
{
    public const int MaximumDepth = 512;

    /// <summary>Expressions being matched at once, across rules: a bound on the parser's stack whatever the grammar.</summary>
    public const int MaximumFrames = 2048;

    private readonly LanguageDeclaration _language;
    private readonly IReadOnlyList<WorkbenchToken> _tokens;
    private readonly List<WorkbenchDiagnostic> _diagnostics;
    private readonly Dictionary<(string Rule, int Position), (int End, CstNode? Node)> _memo = new();
    private readonly List<ExpectedTerminal>?[] _tried;
    private int _farthest = -1;
    private HashSet<string> _farthestExpected = new(StringComparer.Ordinal);
    private int _depth;
    private int _frames;
    private bool _tooDeep;
    // A recovery's diagnostic is kept with its error node and reported only if the node is in the final tree: a
    // recovery inside an alternative that fails later is speculative and says nothing about the file.
    private readonly Dictionary<CstNode, WorkbenchDiagnostic> _recovered = new(ReferenceEqualityComparer.Instance);
    private readonly bool _recover;

    private WorkbenchParser(LanguageDeclaration language, IReadOnlyList<WorkbenchToken> tokens, List<WorkbenchDiagnostic> diagnostics, bool recover)
    {
        _language = language;
        _tokens = tokens;
        _diagnostics = diagnostics;
        _recover = recover;
        _tried = new List<ExpectedTerminal>?[tokens.Count];
    }

    /// <summary>The terminals tried at each token index.</summary>
    public IReadOnlyList<IReadOnlyList<ExpectedTerminal>> Tried =>
        _tried.Select(list => (IReadOnlyList<ExpectedTerminal>)(list ?? [])).ToArray();

    /// <summary>
    /// Parses the tokens from the start rule; the root is null when the text does not match. Without
    /// <paramref name="recover"/> a failed repetition ends there, as completion wants: recovery looks for what follows
    /// at every token it skips, so it would try the repetition's follower at the cursor too.
    /// </summary>
    public static (CstNode? Root, IReadOnlyList<IReadOnlyList<ExpectedTerminal>> Tried) Parse(
        LanguageDeclaration language, IReadOnlyList<WorkbenchToken> tokens, List<WorkbenchDiagnostic> diagnostics,
        bool recover = true)
    {
        WorkbenchParser parser = new(language, tokens, diagnostics, recover);
        (int end, CstNode? root) = parser.ParseRule(language.Start, 0, null);
        if (parser._tooDeep)
        {
            diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Syntax,
                $"the text nests deeper than the parser allows ({MaximumDepth} rules, {MaximumFrames} expressions)", tokens[^1].Span));
            return (null, parser.Tried);
        }
        if (end < 0 || end < tokens.Count - 1)
        {
            parser.ReportFarthest(end < 0 ? 0 : end);
            root = null;
        }
        if (root is not null)
        {
            SetParents(root);
            parser.ReportRecoveries(root, new HashSet<CstNode>(ReferenceEqualityComparer.Instance));
        }
        return (root, parser.Tried);
    }

    private static void SetParents(CstNode node)
    {
        foreach (CstElement child in node.Children)
        {
            if (child.Node is null)
                continue;
            child.Node.Parent = node;
            SetParents(child.Node);
        }
    }

    private void ReportRecoveries(CstNode node, HashSet<CstNode> seen)
    {
        if (!seen.Add(node))
            return;
        if (_recovered.TryGetValue(node, out WorkbenchDiagnostic? diagnostic))
            _diagnostics.Add(diagnostic);
        foreach (CstElement child in node.Children)
        {
            if (child.Node is not null)
                ReportRecoveries(child.Node, seen);
        }
    }

    private void ReportFarthest(int fallback)
    {
        int at = Math.Clamp(_farthest >= 0 ? _farthest : fallback, 0, _tokens.Count - 1);
        WorkbenchToken token = _tokens[at];
        string found = token.Kind == WorkbenchTokenKind.EndOfFile ? "the end of the file" : $"'{token.Text.ReplaceLineEndings("\\n")}'";
        string expected = _farthestExpected.Count == 0
            ? ""
            : "; expected " + string.Join(", ", _farthestExpected.Order(StringComparer.Ordinal));
        _diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Syntax, $"unexpected {found}{expected}",
            token.Span.Length == 0 && token.Span.Start > 0 ? new TextSpan(token.Span.Start - 1, 1) : token.Span));
    }

    private (int End, CstNode? Node) ParseRule(string name, int position, string? label)
    {
        if (_memo.TryGetValue((name, position), out (int End, CstNode? Node) known))
            return known;
        if (++_depth > MaximumDepth)
        {
            _tooDeep = true;
            _depth--;
            return (-1, null);
        }
        RuleDeclaration rule = _language.Rules[name];
        List<CstElement> children = [];
        int end = Evaluate(rule.Body, position, children, rule.Name, null);
        _depth--;
        (int, CstNode?) result;
        if (end < 0)
        {
            result = (-1, null);
        }
        else
        {
            TextSpan span = SpanOf(position, end);
            result = (end, new CstNode(name, span, children, isError: false));
        }
        _memo[(name, position)] = result;
        return result;
    }

    private TextSpan SpanOf(int startToken, int endToken)
    {
        if (endToken <= startToken)
            return new TextSpan(_tokens[Math.Min(startToken, _tokens.Count - 1)].Span.Start, 0);
        return TextSpan.FromBounds(_tokens[startToken].Span.Start, _tokens[endToken - 1].Span.End);
    }

    /// <summary>Matches <paramref name="expression"/> at token <paramref name="position"/>; the next position, or -1.</summary>
    private int Evaluate(Expression expression, int position, List<CstElement> output, string rule, string? label)
    {
        if (_tooDeep)
            return -1;
        if (++_frames > MaximumFrames)
        {
            _tooDeep = true;
            _frames--;
            return -1;
        }
        try
        {
            return EvaluateCore(expression, position, output, rule, label);
        }
        finally
        {
            _frames--;
        }
    }

    private int EvaluateCore(Expression expression, int position, List<CstElement> output, string rule, string? label)
    {
        switch (expression)
        {
            case SequenceExpression sequence:
            {
                int mark = output.Count;
                int current = position;
                for (int index = 0; index < sequence.Items.Count; index++)
                {
                    Expression item = sequence.Items[index];
                    Expression? follow = index + 1 < sequence.Items.Count ? sequence.Items[index + 1] : null;
                    // A repetition knows what follows it, to recover; a labelled one (items:Line*) as well.
                    current = item switch
                    {
                        RepeatExpression repeat => Repeat(repeat, current, output, rule, label, follow),
                        LabeledExpression { Item: RepeatExpression repeat } labeled =>
                            Repeat(repeat, current, output, rule, labeled.Label, follow),
                        _ => Evaluate(item, current, output, rule, label),
                    };
                    if (current < 0)
                    {
                        output.RemoveRange(mark, output.Count - mark);
                        return -1;
                    }
                }
                return current;
            }
            case ChoiceExpression choice:
                foreach (Expression alternative in choice.Alternatives)
                {
                    int mark = output.Count;
                    int end = Evaluate(alternative, position, output, rule, label);
                    if (end >= 0)
                        return end;
                    output.RemoveRange(mark, output.Count - mark);
                }
                return -1;
            case RepeatExpression repeat:
                return Repeat(repeat, position, output, rule, label, follow: null);
            case LookaheadExpression lookahead:
            {
                int end = Evaluate(lookahead.Item, position, [], rule, label);
                return (end >= 0) == lookahead.Positive ? position : -1;
            }
            case LabeledExpression labeled:
                return Evaluate(labeled.Item, position, output, rule, labeled.Label);
            case LiteralExpression literal:
                return Terminal(position, literal.Text, isLiteral: true, output, rule, label);
            case ReferenceExpression reference when _language.Rules.ContainsKey(reference.Name):
            {
                (int end, CstNode? node) = ParseRule(reference.Name, position, label);
                if (end < 0)
                    return -1;
                output.Add(new CstElement(label, node, -1));
                return end;
            }
            case ReferenceExpression reference:
                return Terminal(position, reference.Name, isLiteral: false, output, rule, label);
            default:
                throw new InvalidOperationException($"Unknown expression {expression.GetType().Name}.");
        }
    }

    private int Terminal(int position, string terminal, bool isLiteral, List<CstElement> output, string rule, string? label)
    {
        if (position >= _tokens.Count)
            return -1;
        (_tried[position] ??= []).Add(new ExpectedTerminal(terminal, isLiteral, rule, label));
        WorkbenchToken token = _tokens[position];
        bool matches = isLiteral
            ? token.Kind == WorkbenchTokenKind.Declared && token.Text == terminal
            : terminal == "EOF" ? token.Kind == WorkbenchTokenKind.EndOfFile : token.Name == terminal;
        if (!matches)
        {
            string description = isLiteral ? $"'{terminal}'" : terminal;
            if (position > _farthest)
            {
                _farthest = position;
                _farthestExpected = new HashSet<string>(StringComparer.Ordinal) { description };
            }
            else if (position == _farthest)
            {
                _farthestExpected.Add(description);
            }
            return -1;
        }
        if (token.Kind != WorkbenchTokenKind.EndOfFile)
            output.Add(new CstElement(label, null, position));
        return token.Kind == WorkbenchTokenKind.EndOfFile ? position : position + 1;
    }

    /// <summary>
    /// A repetition. When its body fails and what follows it does not match either, a body that may hold a rule with
    /// <c>recover Rule until TOKEN</c> skips to that token (included), as an error node, and the repetition goes on.
    /// </summary>
    private int Repeat(RepeatExpression repeat, int position, List<CstElement> output, string rule, string? label, Expression? follow)
    {
        int count = 0;
        int current = position;
        while (repeat.Unbounded || count < 1)
        {
            int mark = output.Count;
            int savedFarthest = _farthest;
            HashSet<string> savedExpected = _farthestExpected;
            _farthest = -1;
            _farthestExpected = new HashSet<string>(StringComparer.Ordinal);
            int end = Evaluate(repeat.Item, current, output, rule, label);
            int localFarthest = _farthest;
            HashSet<string> localExpected = _farthestExpected;
            MergeFarthest(savedFarthest, savedExpected);

            if (end >= 0 && end > current)
            {
                current = end;
                count++;
                continue;
            }
            output.RemoveRange(mark, output.Count - mark);
            if (end >= 0)
                break;

            string? until = RecoveryFor(repeat.Item);
            if (!_recover || until is null || follow is null || _tokens[current].Kind == WorkbenchTokenKind.EndOfFile ||
                Evaluate(follow, current, [], rule, label) >= 0)
            {
                break;
            }

            // Recover: report where the body got farthest, skip to the closing token.
            int at = Math.Clamp(localFarthest >= current ? localFarthest : current, 0, _tokens.Count - 1);
            WorkbenchToken bad = _tokens[at];
            string found = bad.Kind == WorkbenchTokenKind.EndOfFile ? "the end of the file" : $"'{bad.Text.ReplaceLineEndings("\\n")}'";
            string expected = localExpected.Count == 0 ? "" : "; expected " + string.Join(", ", localExpected.Order(StringComparer.Ordinal));
            WorkbenchDiagnostic recovered = new(WorkbenchCodes.Syntax, $"unexpected {found}{expected}",
                bad.Span.Length == 0 && bad.Span.Start > 0 ? new TextSpan(bad.Span.Start - 1, 1) : bad.Span);

            int skip = current;
            List<CstElement> skipped = [];
            while (skip < _tokens.Count - 1)
            {
                if (skip > current && Evaluate(follow, skip, [], rule, label) >= 0)
                    break;
                WorkbenchToken token = _tokens[skip];
                skipped.Add(new CstElement(null, null, skip));
                skip++;
                if (token.Name == until || (token.Kind == WorkbenchTokenKind.Declared && token.Text == until))
                    break;
            }
            if (skip == current)
                break;
            CstNode error = new("error", SpanOf(current, skip), skipped, isError: true);
            _recovered[error] = recovered;
            output.Add(new CstElement(null, error, -1));
            current = skip;
            count++;
        }
        return count >= repeat.Minimum ? current : -1;
    }

    private void MergeFarthest(int savedFarthest, HashSet<string> savedExpected)
    {
        if (savedFarthest > _farthest)
        {
            _farthest = savedFarthest;
            _farthestExpected = savedExpected;
        }
        else if (savedFarthest == _farthest && savedFarthest >= 0)
        {
            _farthestExpected.UnionWith(savedExpected);
        }
    }

    /// <summary>The closing token of the first recoverable rule a repetition's body may start with.</summary>
    private string? RecoveryFor(Expression body)
    {
        foreach (string rule in RulesIn(body))
        {
            if (_language.Recovers.TryGetValue(rule, out string? until))
                return until;
        }
        return null;
    }

    private static IEnumerable<string> RulesIn(Expression expression) => expression switch
    {
        ReferenceExpression reference => [reference.Name],
        LabeledExpression labeled => RulesIn(labeled.Item),
        ChoiceExpression choice => choice.Alternatives.SelectMany(RulesIn),
        SequenceExpression sequence when sequence.Items.Count > 0 => RulesIn(sequence.Items[0]),
        _ => [],
    };
}
