using System.Text;
using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>A coloured span: a declared token's type, or a comment.</summary>
public readonly record struct WorkbenchColour(TextSpan Span, string Type, bool IsDeclaration);

/// <summary>An outline entry (§3.7).</summary>
public sealed record WorkbenchSymbol(string Name, string Kind, string? Detail, TextSpan Span, TextSpan NameSpan, IReadOnlyList<WorkbenchSymbol> Children);

/// <summary>A completion the declaration offers: a literal token, or a name of a kind.</summary>
public sealed record WorkbenchCompletion(string Label, bool IsName, string? Detail);

/// <summary>
/// The editor features derived from a lowered document alone (§6), the parts that need no Froglet: colours, outline,
/// folding, completion of tokens and names, definitions, references, rename, hover on names. The language server
/// adds what Froglet says inside the holes.
/// </summary>
public static class WorkbenchEditor
{
    /// <summary>Colours: every token with a declared type, the comments, definitions marked as declarations.</summary>
    public static IReadOnlyList<WorkbenchColour> Colours(LoweredDocument document)
    {
        HashSet<int> declared = document.Definitions.Select(definition => definition.Span.Start).ToHashSet();
        return document.Tokens.Concat(document.Trivia)
            .Where(token => token.SemanticType is not null && token.Span.Length > 0)
            .OrderBy(token => token.Span.Start)
            .Select(token => new WorkbenchColour(token.Span, token.SemanticType!, declared.Contains(token.Span.Start)))
            .ToArray();
    }

    /// <summary>The outline: nodes with <c>@node(outline: …)</c>, nested as the tree.</summary>
    public static IReadOnlyList<WorkbenchSymbol> Symbols(LoweredDocument document)
    {
        if (document.Language.DataFormat is not null)
            return document.Tokens.Where(t => t.Kind == WorkbenchTokenKind.Declared)
                .Select(t => new WorkbenchSymbol(t.Text, "property", t.Name, t.Span, t.Span, [])).ToArray();
        if (document.Root is null)
            return [];
        return Collect(document.Root);

        IReadOnlyList<WorkbenchSymbol> Collect(CstNode node)
        {
            List<WorkbenchSymbol> result = [];
            foreach (CstElement child in node.Children)
            {
                if (child.Node is not { IsError: false } inner)
                    continue;
                IReadOnlyList<WorkbenchSymbol> nested = Collect(inner);
                NodeAnnotation? annotation = NodeOf(document, inner);
                if (annotation?.Outline is { } outline && WorkbenchBinder.FirstToken(inner, outline, document.Tokens) is { } name)
                {
                    string? detail = annotation.Detail is { } detailLabel
                        ? TextOf(document, inner.Labeled(detailLabel).FirstOrDefault())
                        : null;
                    result.Add(new WorkbenchSymbol(name.Text, annotation.Symbol ?? "object", detail, inner.Span, name.Span, nested));
                }
                else
                {
                    result.AddRange(nested);
                }
            }
            return result;
        }
    }

    /// <summary>Folding ranges, in zero-based lines: <c>@node(fold)</c> nodes over several lines, runs of comment lines.</summary>
    public static IReadOnlyList<(int StartLine, int EndLine)> Folding(LoweredDocument document)
    {
        List<(int, int)> ranges = [];
        SourceText text = document.Source;
        if (document.Root is not null)
        {
            foreach (CstNode node in document.Root.DescendantsAndSelf())
            {
                if (node.IsError || NodeOf(document, node) is not { Fold: true })
                    continue;
                int start = text.GetPosition(node.Span.Start).Line - 1;
                int end = text.GetPosition(Math.Max(node.Span.Start, LastNonNewline(document, node))).Line - 1;
                if (end > start)
                    ranges.Add((start, end));
            }
        }
        int runStart = -1;
        int runEnd = -1;
        foreach (WorkbenchToken comment in document.Trivia.Where(token => token.SemanticType == "comment").OrderBy(token => token.Span.Start))
        {
            int line = text.GetPosition(comment.Span.Start).Line - 1;
            if (runStart >= 0 && line == runEnd + 1)
            {
                runEnd = line;
                continue;
            }
            if (runStart >= 0 && runEnd > runStart)
                ranges.Add((runStart, runEnd));
            runStart = runEnd = line;
        }
        if (runStart >= 0 && runEnd > runStart)
            ranges.Add((runStart, runEnd));
        return ranges.OrderBy(range => range.Item1).ToArray();
    }

    /// <summary>The end of a node, before the line breaks it ends with.</summary>
    private static int LastNonNewline(LoweredDocument document, CstNode node)
    {
        int end = node.Span.End;
        string text = document.Source.ToString();
        while (end > node.Span.Start && text[end - 1] is '\n' or '\r')
            end--;
        return Math.Max(node.Span.Start, end - 1);
    }

    /// <summary>The token at an offset: the one it is inside or at the end of, else the next one.</summary>
    public static int TokenIndexAt(LoweredDocument document, int offset)
    {
        for (int index = 0; index < document.Tokens.Count; index++)
        {
            TextSpan span = document.Tokens[index].Span;
            if (offset > span.Start && offset <= span.End && span.Length > 0 && !IsLineBreak(document.Tokens[index]))
                return index;
            if (span.Start >= offset)
                return index;
        }
        return document.Tokens.Count - 1;
    }

    private static bool IsLineBreak(WorkbenchToken token) => token.Text.Length > 0 && token.Text.All(character => character is '\n' or '\r');

    /// <summary>
    /// Completion: the literal tokens the grammar accepts at the cursor, and, where a terminal is the label of a
    /// <c>@ref</c>, the names of that kind in scope. The tokens before the cursor are parsed again followed by one
    /// that matches nothing, so that every alternative is tried there (a parse that succeeded tried only the first
    /// that matched).
    /// </summary>
    public static IReadOnlyList<ExpectedTerminal> ExpectedAt(LoweredDocument document, int offset)
    {
        if (document.Language.DataFormat is not null)
            return [];
        int index = TokenIndexAt(document, offset);
        if (index < 0)
            return [];
        // A numeric literal can be immediately followed by a unit or punctuation, as in "20%".
        if (document.Tokens[index] is { SemanticType: "number" } number && number.Span.End == offset)
            index++;
        List<WorkbenchToken> prefix = [.. document.Tokens.Take(index)];
        prefix.Add(new WorkbenchToken(CursorToken, WorkbenchTokenKind.Declared, new TextSpan(offset, 0), CursorToken, null));
        prefix.Add(new WorkbenchToken("EOF", WorkbenchTokenKind.EndOfFile, new TextSpan(offset, 0), "", null));
        (_, IReadOnlyList<IReadOnlyList<ExpectedTerminal>> tried) = WorkbenchParser.Parse(document.Language, prefix, [], recover: false);
        return index < tried.Count ? tried[index] : [];
    }

    public static IReadOnlyList<WorkbenchCompletion> Complete(LoweredDocument document, int offset)
    {
        List<WorkbenchCompletion> result = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ExpectedTerminal terminal in ExpectedAt(document, offset))
        {
            string? spelling = terminal.IsLiteral ? terminal.Terminal
                : document.Language.TokensByName.GetValueOrDefault(terminal.Terminal)?.Literal;
            if (spelling is { Length: > 0 })
            {
                if (seen.Add("literal:" + spelling))
                    result.Add(new WorkbenchCompletion(spelling, false, null));
                continue;
            }
            if (terminal.Label is null || !document.Language.Rules.TryGetValue(terminal.Rule, out RuleDeclaration? rule))
                continue;
            foreach (RefAnnotation reference in rule.Annotations.OfType<RefAnnotation>().Where(annotation => annotation.Label == terminal.Label))
            {
                foreach (WorkbenchDefinition definition in VisibleAt(document, offset, reference.Kind))
                {
                    if (seen.Add("name:" + definition.Name))
                        result.Add(new WorkbenchCompletion(definition.Name, true, reference.Kind));
                }
            }
        }
        return result;
    }

    /// <summary>The name and text of the token completion puts at the cursor: no declared token has them.</summary>
    private const string CursorToken = "\0cursor";

    /// <summary>The definitions of a kind visible at an offset.</summary>
    public static IEnumerable<WorkbenchDefinition> VisibleAt(LoweredDocument document, int offset, string kind)
    {
        if (document.Root is null)
            return [];
        WorkbenchScope? scope = null;
        foreach (CstNode node in document.Root.DescendantsAndSelf())
        {
            if (node.Span.Start <= offset && offset <= node.Span.End && document.Scopes.TryGetValue(node, out WorkbenchScope? found))
                scope = found;
        }
        if (scope is null)
            return document.Definitions.Where(definition => definition.Kind == kind && definition.Scope.Parent is null);
        return scope.Visible(kind);
    }

    /// <summary>The definition a name at an offset stands for: the reference's target, or the definition itself.</summary>
    public static WorkbenchDefinition? DefinitionAt(LoweredDocument document, int offset)
    {
        WorkbenchReference? reference = document.References.FirstOrDefault(candidate => Contains(candidate.Span, offset));
        if (reference is not null)
            return reference.Target;
        return document.Definitions.FirstOrDefault(candidate => Contains(candidate.Span, offset));
    }

    /// <summary>Every use of the name at an offset, its definition first when asked for.</summary>
    public static IReadOnlyList<TextSpan> ReferencesAt(LoweredDocument document, int offset, bool includeDeclaration)
    {
        WorkbenchDefinition? definition = DefinitionAt(document, offset);
        if (definition is null)
            return [];
        List<TextSpan> spans = [];
        if (includeDeclaration)
            spans.Add(definition.Span);
        spans.AddRange(document.References.Where(reference => ReferenceEquals(reference.Target, definition)).Select(reference => reference.Span));
        return spans;
    }

    /// <summary>
    /// The spans a rename rewrites, or why it cannot: the new name must be read as the same token by the language,
    /// be a name Froglet can take, and not be defined already in the same scope.
    /// </summary>
    public static (IReadOnlyList<TextSpan> Edits, string? Problem) Rename(LoweredDocument document, int offset, string newName)
    {
        WorkbenchDefinition? definition = DefinitionAt(document, offset);
        if (definition is null)
            return ([], "there is no name here");
        WorkbenchToken token = document.Tokens.First(candidate => candidate.Span == definition.Span);
        if (document.Language.TokensByName.TryGetValue(token.Name, out TokenDeclaration? declaration))
        {
            // Read as the lexer reads it, in the modes that hold the token: a keyword that the pattern also matches
            // ("if" for an identifier) wins there, and the renamed text would no longer be a name.
            bool whole = newName.Length > 0 && document.Language.Modes.Values
                .Where(mode => mode.Tokens.Contains(declaration))
                .All(mode => WorkbenchLexer.Longest(mode, newName, 0) is var (winner, length) &&
                             winner == declaration && length == newName.Length);
            if (!whole)
                return ([], $"'{newName}' is not a {token.Name} of this language");
        }
        if (newName.StartsWith("__", StringComparison.Ordinal) || IsFrogletKeyword(newName))
            return ([], $"'{newName}' cannot be a name: Froglet reserves it");
        if (definition.Scope.Definitions.Any(other => other.Kind == definition.Kind && other.Name == newName))
            return ([], $"a {definition.Kind} is already named '{newName}'");
        return (ReferencesAt(document, offset, includeDeclaration: true), null);
    }

    /// <summary>Hover on a name: its kind and name, and the comment lines just above its definition.</summary>
    public static (TextSpan Span, string Markdown)? Hover(LoweredDocument document, int offset)
    {
        WorkbenchReference? reference = document.References.FirstOrDefault(candidate => Contains(candidate.Span, offset));
        WorkbenchDefinition? definition = reference?.Target ?? document.Definitions.FirstOrDefault(candidate => Contains(candidate.Span, offset));
        TextSpan span = reference?.Span ?? definition?.Span ?? default;
        if (definition is null)
        {
            return reference is null
                ? null
                : (reference.Span, $"**{reference.Kind}** `{reference.Name}`: not defined");
        }
        StringBuilder markdown = new($"**{definition.Kind}** `{definition.Name}`");
        string? comment = CommentAbove(document, definition.Node.Span.Start);
        if (comment is not null)
            markdown.Append("\n\n").Append(comment);
        int uses = document.References.Count(candidate => ReferenceEquals(candidate.Target, definition));
        markdown.Append($"\n\n{uses} reference{(uses == 1 ? "" : "s")}");
        return (span, markdown.ToString());
    }

    private static string? CommentAbove(LoweredDocument document, int start)
    {
        SourceText text = document.Source;
        int line = text.GetPosition(start).Line;
        List<string> lines = [];
        foreach (WorkbenchToken comment in document.Trivia.Where(token => token.SemanticType == "comment").OrderByDescending(token => token.Span.Start))
        {
            int commentLine = text.GetPosition(comment.Span.Start).Line;
            if (comment.Span.Start >= start)
                continue;
            if (commentLine != line - 1 - lines.Count)
                break;
            lines.Insert(0, comment.Text.TrimStart('#', '/', ' ').TrimEnd());
        }
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static NodeAnnotation? NodeOf(LoweredDocument document, CstNode node) =>
        document.Language.Rules.TryGetValue(node.Rule, out RuleDeclaration? rule)
            ? rule.Annotations.OfType<NodeAnnotation>().FirstOrDefault()
            : null;

    private static string? TextOf(LoweredDocument document, CstElement? element)
    {
        if (element is null)
            return null;
        TextSpan span = element.IsToken ? document.Tokens[element.TokenIndex].Span : element.Node!.Span;
        return document.Source.GetText(span).ReplaceLineEndings(" ").Trim();
    }

    private static bool Contains(TextSpan span, int offset) => offset >= span.Start && offset <= span.End;

    private static bool IsFrogletKeyword(string name)
    {
        Froglet.Syntax.SyntaxKind kind = new Froglet.Lexing.Lexer(SourceText.From(name)).Lex().Kind;
        return kind.ToString().EndsWith("Keyword", StringComparison.Ordinal);
    }
}
