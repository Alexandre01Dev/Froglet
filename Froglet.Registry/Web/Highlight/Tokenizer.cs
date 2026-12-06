using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Froglet.Registry.Web.Highlight;

/// <summary>
/// Runs a TextMate grammar over a text, line by line, as vscode-textmate does: at each position the rule whose pattern
/// matches first wins (the open rule's end before the others unless applyEndPatternLast), begin rules open a rule until
/// their end, begin/while rules stay open while each line starts with their while pattern, and <c>\G</c> matches only
/// where the open rule's begin (or the last while) ended. Each character ends up with a <see cref="TokenKind"/>.
///
/// Publishers' files are untrusted: every match has a timeout (<see cref="Pattern.MatchTimeout"/>), the whole text a
/// time budget, a line past <see cref="MaxLineLength"/> is not coloured, a rule that makes no progress is stepped over
/// one character at a time, and captures scanned with patterns of their own stop at <see cref="MaxCaptureDepth"/>.
/// Past the budget, or on a timeout, the rest of the text is plain.
/// </summary>
public sealed class Tokenizer(Grammar grammar, Func<string, Grammar?> grammars, TimeSpan budget)
{
    /// <summary>Longer lines (minified files) are shown plain, as VS Code does past its own limit.</summary>
    public const int MaxLineLength = 4000;
    public const int MaxCaptureDepth = 3;

    private static readonly ConcurrentDictionary<(Rule, Grammar), Rule[]> Expanded = new();

    private sealed class Frame
    {
        public required Rule Rule { get; init; }
        public Pattern? End { get; init; }
        public Pattern? While { get; init; }
        public required TokenKind Kind { get; init; }
        public required TokenKind Content { get; init; }
        public required Rule[] Patterns { get; init; }
        public int Line { get; init; } = -1;
        public int Position { get; init; } = -1;
        /// <summary>The anchor (\G's place) before this rule opened, given back when it closes.</summary>
        public int SavedAnchor { get; init; } = -1;
        /// <summary>Its begin match took the end of the line: \G matches at the start of the next lines.</summary>
        public bool CapturedEndOfLine { get; init; }
    }

    private readonly Stopwatch clock = new();
    private bool stopped;

    /// <summary>When set, what the tokenizer did (rules opened, closed and matched, by scope and place): for tests.</summary>
    internal List<string>? Trace { get; set; }

    /// <summary>Whether the budget ran out or a match timed out (the rest was left plain).</summary>
    public bool Stopped => stopped;

    /// <summary>The kind of each character of <paramref name="text"/>.</summary>
    public TokenKind[] Run(string text)
    {
        clock.Restart();
        TokenKind[] kinds = new TokenKind[text.Length];
        List<Frame> stack = [new Frame { Rule = grammar.Root, Kind = TokenKind.Plain, Content = TokenKind.Plain, Patterns = Expand(grammar.Root) }];
        int start = 0;
        int lineNumber = 0;
        while (start <= text.Length && !stopped)
        {
            int newline = text.IndexOf('\n', start);
            int end = newline < 0 ? text.Length : newline;
            int length = end - start;
            if (length > 0 && text[end - 1] == '\r')
                length--;
            if (length <= MaxLineLength)
            {
                string line = text.Substring(start, length) + "\n";
                TokenKind[] lineKinds = new TokenKind[line.Length];
                try
                {
                    int anchor = stack[^1].CapturedEndOfLine ? 0 : -1;
                    int position = WhileConditions(line, lineKinds, stack, ref anchor);
                    Scan(line, position, lineKinds, stack, lineNumber, ref anchor, 0);
                }
                catch (RegexMatchTimeoutException)
                {
                    stopped = true;
                    break;
                }
                Array.Copy(lineKinds, 0, kinds, start, length);
                TokenKind tail = lineKinds[length];   // the end of line takes the open rule's kind
                for (int index = start + length; index < Math.Min(text.Length, end + 1); index++)
                    kinds[index] = tail;
            }
            if (newline < 0)
                break;
            start = newline + 1;
            lineNumber++;
        }
        return kinds;
    }

    private static Regex RegexAt(Pattern pattern, int position, int anchor) => !pattern.Anchored || position == anchor ? pattern.Regex : pattern.Unanchored;

    /// <summary>
    /// The open begin/while rules, outermost first, each kept only while its pattern matches this line; the rules
    /// opened inside one that no longer matches close with it. The position after the last while match.
    /// </summary>
    private int WhileConditions(string line, TokenKind[] kinds, List<Frame> stack, ref int anchor)
    {
        int position = 0;
        for (int index = 1; index < stack.Count; index++)
        {
            Frame frame = stack[index];
            if (frame.While is null)
                continue;
            Match match = RegexAt(frame.While, position, anchor).Match(line, position);
            if (!match.Success)
            {
                Trace?.Add($"while failed {frame.Rule.Name} {position}");
                stack.RemoveRange(index, stack.Count - index);
                return position;
            }
            Fill(kinds, match.Index, match.Index + match.Length, frame.Kind);
            Captures(frame.Rule.WhileCaptures, match, line, kinds, 0);
            anchor = match.Index + match.Length;
            if (anchor > position)
                position = anchor;
        }
        return position;
    }

    private void Scan(string line, int position, TokenKind[] kinds, List<Frame> stack, int lineNumber, ref int anchor, int depth)
    {
        Dictionary<Pattern, Match?> found = new(ReferenceEqualityComparer.Instance);
        int stuck = 0;
        while (position < line.Length)
        {
            if (clock.Elapsed > budget)
            {
                stopped = true;
                return;
            }
            Frame top = stack[^1];
            Match? best = null;
            Rule? bestRule = null;
            bool bestIsEnd = false;
            if (top.End is not null && !top.Rule.ApplyEndPatternLast)
                Consider(top.End, null, true, anchor);
            foreach (Rule rule in top.Patterns)
            {
                if (best is not null && best.Index == position)
                    break;
                Consider((rule.Match ?? rule.Begin)!, rule, false, anchor);
            }
            if (top.End is not null && top.Rule.ApplyEndPatternLast)
                Consider(top.End, null, true, anchor);
            if (best is null)
            {
                Fill(kinds, position, line.Length, top.Content);
                return;
            }
            Fill(kinds, position, best.Index, top.Content);
            int next = best.Index + best.Length;
            if (bestIsEnd)
            {
                Fill(kinds, best.Index, next, top.Kind);
                Trace?.Add($"end {top.Rule.Name} {best.Index}-{next}");
                Captures(top.Rule.EndCaptures, best, line, kinds, depth);
                if (stack.Count > 1)
                {
                    stack.RemoveAt(stack.Count - 1);
                    anchor = top.SavedAnchor;
                }
            }
            else if (bestRule!.Match is not null)
            {
                TokenKind kind = Scopes.KindOf(bestRule.Name, top.Content);
                Fill(kinds, best.Index, next, kind);
                Trace?.Add($"match {bestRule.Name} {best.Index}-{next}");
                Captures(bestRule.Captures, best, line, kinds, depth);
            }
            else
            {
                TokenKind kind = Scopes.KindOf(bestRule.Name, top.Content);
                Fill(kinds, best.Index, next, kind);
                Captures(bestRule.BeginCaptures, best, line, kinds, depth);
                Pattern? end = bestRule.End is null ? null : bestRule.EndPattern ?? Pattern.WithGroups(bestRule.End, best);
                Pattern? whilePattern = bestRule.While is null ? null : bestRule.WhilePattern ?? Pattern.WithGroups(bestRule.While, best);
                // The same rule opened empty where it was opened: nothing would ever move on.
                bool again = top.Rule == bestRule && top.Line == lineNumber && top.Position == best.Index && best.Length == 0;
                Trace?.Add($"begin {bestRule.Name} {best.Index}-{next}{(again ? " again" : "")}");
                if ((end is not null || whilePattern is not null) && !again)
                {
                    stack.Add(new Frame
                    {
                        Rule = bestRule, End = end, While = whilePattern, Kind = kind,
                        Content = Scopes.KindOf(bestRule.ContentName, kind), Patterns = Expand(bestRule),
                        Line = lineNumber, Position = best.Index, SavedAnchor = anchor, CapturedEndOfLine = next == line.Length,
                    });
                    anchor = next;
                }
            }
            // No progress: an empty match rule, or rules opening and closing empty at the same place. Step over one
            // character once it repeats.
            stuck = next == position ? stuck + 1 : 0;
            if (stuck > 8 || next == position && !bestIsEnd && bestRule?.Begin is null)
            {
                Fill(kinds, position, position + 1, stack[^1].Content);
                next = position + 1;
                stuck = 0;
            }
            position = next;
            continue;

            void Consider(Pattern pattern, Rule? rule, bool isEnd, int anchorAt)
            {
                Match? match;
                if (!pattern.Anchored && found.TryGetValue(pattern, out Match? earlier) && (earlier is null || earlier.Index >= position))
                    match = earlier;
                else
                {
                    Match attempt = RegexAt(pattern, position, anchorAt).Match(line, position);
                    match = attempt.Success ? attempt : null;
                    if (!pattern.Anchored)
                        found[pattern] = match;
                }
                if (match is null || best is not null && match.Index >= best.Index)
                    return;
                best = match;
                bestRule = rule;
                bestIsEnd = isEnd;
            }
        }
    }

    /// <summary>The scopes of a match's groups, outer groups first; a group with patterns of its own is scanned with them.</summary>
    private void Captures(Dictionary<int, Rule>? captures, Match match, string line, TokenKind[] kinds, int depth)
    {
        if (captures is null)
            return;
        foreach ((int number, Rule rule) in captures.OrderBy(entry => entry.Key))
        {
            if (number >= match.Groups.Count)
                continue;
            Group group = match.Groups[number];
            if (!group.Success || group.Length == 0)
                continue;
            TokenKind outer = group.Index < kinds.Length ? kinds[group.Index] : TokenKind.Plain;
            TokenKind kind = Scopes.KindOf(rule.Name, outer);
            Fill(kinds, group.Index, group.Index + group.Length, kind);
            Trace?.Add($"capture {number} {rule.Name} {group.Index}-{group.Index + group.Length}");
            if (rule.Patterns.Count == 0 || depth >= MaxCaptureDepth)
                continue;
            List<Frame> inner = [new Frame { Rule = rule, Kind = kind, Content = kind, Patterns = Expand(rule) }];
            int innerAnchor = -1;
            Scan(line[..(group.Index + group.Length)], group.Index, kinds, inner, -1, ref innerAnchor, depth + 1);
        }
    }

    private static void Fill(TokenKind[] kinds, int from, int to, TokenKind kind)
    {
        to = Math.Min(to, kinds.Length);
        for (int index = Math.Max(from, 0); index < to; index++)
            kinds[index] = kind;
    }

    /// <summary>The rules that can match inside <paramref name="container"/>, its includes followed.</summary>
    private Rule[] Expand(Rule container) => Expanded.GetOrAdd((container, grammar), key =>
    {
        List<Rule> output = [];
        HashSet<Rule> seen = new(ReferenceEqualityComparer.Instance);
        foreach (Rule child in key.Item1.Patterns)
            Add(child, output, seen, 0);
        return [.. output];
    });

    private void Add(Rule rule, List<Rule> output, HashSet<Rule> seen, int depth)
    {
        if (rule.Broken || depth > 32)
            return;
        if (rule.Include is { } include)
        {
            if (Resolve(include, rule) is { } target)
                Add(target, output, seen, depth + 1);
            return;
        }
        if (rule.Match is not null || rule.Begin is not null)
        {
            output.Add(rule);
            return;
        }
        if (!seen.Add(rule))
            return;
        foreach (Rule child in rule.Patterns)
            Add(child, output, seen, depth + 1);
    }

    private Rule? Resolve(string include, Rule from)
    {
        if (include == "$self")
            return from.Grammar.Root;
        if (include == "$base")
            return grammar.Root;
        if (include.StartsWith('#'))
            return InRepository(from, include[1..]);
        int hash = include.IndexOf('#');
        string scope = hash < 0 ? include : include[..hash];
        Grammar? other = scope == from.Grammar.ScopeName ? from.Grammar : grammars(scope);
        if (other is null)
            return null;
        return hash < 0 ? other.Root : InRepository(other.Root, include[(hash + 1)..]);
    }

    private static Rule? InRepository(Rule from, string name)
    {
        for (Rule? rule = from; rule is not null; rule = rule.Parent)
            if (rule.Repository is not null && rule.Repository.TryGetValue(name, out Rule? found))
                return found;
        return null;
    }
}
