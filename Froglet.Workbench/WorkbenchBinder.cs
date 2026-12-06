using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>A name a <c>@define</c> introduces.</summary>
public sealed record WorkbenchDefinition(string Kind, string Name, TextSpan Span, CstNode Node, WorkbenchScope Scope, bool Export);

/// <summary>A name a <c>@ref</c> uses, and what it resolved to (null when nothing).</summary>
public sealed record WorkbenchReference(string Kind, string Name, TextSpan Span, CstNode Node, WorkbenchScope Scope, WorkbenchDefinition? Target);

/// <summary>A scope a <c>@scope</c> node opens; the file's root scope has no node.</summary>
public sealed class WorkbenchScope(string name, CstNode? node, WorkbenchScope? parent)
{
    public string Name { get; } = name;

    public CstNode? Node { get; } = node;

    public WorkbenchScope? Parent { get; } = parent;

    public List<WorkbenchDefinition> Definitions { get; } = [];

    /// <summary>The definitions of <paramref name="kind"/> visible here: this scope's, then its parents'.</summary>
    public IEnumerable<WorkbenchDefinition> Visible(string kind)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (WorkbenchScope? scope = this; scope is not null; scope = scope.Parent)
        {
            foreach (WorkbenchDefinition definition in scope.Definitions)
            {
                if (definition.Kind == kind && seen.Add(definition.Name))
                    yield return definition;
            }
        }
    }
}

/// <summary>
/// Name binding from the declaration's annotations (§3.5): scopes along the tree, every definition first, then every
/// reference, so a reference may come before what it names; a <c>unique</c> name defined twice and a reference to
/// nothing are reported, the latter with the closest name in scope.
/// </summary>
public static class WorkbenchBinder
{
    public static (IReadOnlyList<WorkbenchDefinition> Definitions, IReadOnlyList<WorkbenchReference> References, IReadOnlyDictionary<CstNode, WorkbenchScope> Scopes)
        Bind(LanguageDeclaration language, CstNode root, IReadOnlyList<WorkbenchToken> tokens, List<WorkbenchDiagnostic> diagnostics)
    {
        WorkbenchScope file = new("file", null, null);
        Dictionary<CstNode, WorkbenchScope> scopes = new(ReferenceEqualityComparer.Instance);
        List<WorkbenchDefinition> definitions = [];
        List<(RefAnnotation Annotation, CstNode Node, WorkbenchScope Scope)> pending = [];

        void Visit(CstNode node, WorkbenchScope scope)
        {
            WorkbenchScope inner = scope;
            if (!node.IsError && language.Rules.TryGetValue(node.Rule, out RuleDeclaration? rule))
            {
                foreach (Annotation annotation in rule.Annotations)
                {
                    if (annotation is ScopeAnnotation scopeAnnotation)
                        inner = node.Parent is null && scope == file ? Rename(file, scopeAnnotation.Name) : new WorkbenchScope(scopeAnnotation.Name, node, scope);
                }
                scopes[node] = inner;
                foreach (Annotation annotation in rule.Annotations)
                {
                    switch (annotation)
                    {
                        case DefineAnnotation define:
                            WorkbenchToken? name = FirstToken(node, define.Label, tokens);
                            if (name is null)
                                break;
                            WorkbenchScope target = scope;
                            if (define.InScope is { } named)
                            {
                                for (WorkbenchScope? candidate = scope; candidate is not null; candidate = candidate.Parent)
                                {
                                    if (candidate.Name == named)
                                    {
                                        target = candidate;
                                        break;
                                    }
                                }
                            }
                            WorkbenchDefinition? earlier = target.Definitions.FirstOrDefault(
                                existing => existing.Kind == define.Kind && existing.Name == name.Text);
                            if (earlier is not null && define.Unique)
                            {
                                diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Duplicate,
                                    $"{define.Kind} '{name.Text}' is already defined (line {LineOf(tokens, earlier.Span)})", name.Span));
                                break;
                            }
                            WorkbenchDefinition definition = new(define.Kind, name.Text, name.Span, node, target, define.Export);
                            target.Definitions.Add(definition);
                            definitions.Add(definition);
                            break;
                        case RefAnnotation reference:
                            pending.Add((reference, node, inner));
                            break;
                    }
                }
            }
            foreach (CstElement child in node.Children)
            {
                if (child.Node is not null)
                    Visit(child.Node, inner);
            }
        }

        file = new WorkbenchScope("file", null, null);
        Visit(root, file);

        List<WorkbenchReference> references = [];
        foreach ((RefAnnotation annotation, CstNode node, WorkbenchScope scope) in pending)
        {
            foreach (CstElement element in node.Labeled(annotation.Label))
            {
                if (!element.IsToken)
                    continue;
                WorkbenchToken token = tokens[element.TokenIndex];
                WorkbenchDefinition? target = scope.Visible(annotation.Kind).FirstOrDefault(definition => definition.Name == token.Text);
                references.Add(new WorkbenchReference(annotation.Kind, token.Text, token.Span, node, scope, target));
                if (target is null)
                {
                    string? closest = Closest(token.Text, scope.Visible(annotation.Kind).Select(definition => definition.Name));
                    diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Unresolved,
                        $"no {annotation.Kind} is named '{token.Text}'" + (closest is null ? "" : $"; did you mean '{closest}'?"),
                        token.Span));
                }
            }
        }
        return (definitions, references, scopes);
    }

    private static WorkbenchScope Rename(WorkbenchScope file, string name) =>
        file.Name == name ? file : new WorkbenchScope(name, null, null);

    /// <summary>The first token matched under <paramref name="label"/>, looking into a labelled node's first token.</summary>
    internal static WorkbenchToken? FirstToken(CstNode node, string label, IReadOnlyList<WorkbenchToken> tokens)
    {
        foreach (CstElement element in node.Labeled(label))
        {
            if (element.IsToken)
                return tokens[element.TokenIndex];
            CstNode? inner = element.Node;
            while (inner is not null)
            {
                CstElement? first = inner.Children.FirstOrDefault();
                if (first is null)
                    break;
                if (first.IsToken)
                    return tokens[first.TokenIndex];
                inner = first.Node;
            }
        }
        return null;
    }

    private static int LineOf(IReadOnlyList<WorkbenchToken> tokens, TextSpan span)
    {
        int line = 1;
        foreach (WorkbenchToken token in tokens)
        {
            if (token.Span.Start >= span.Start)
                break;
            line += token.Text.Count(character => character == '\n');
        }
        return line;
    }

    /// <summary>The candidate closest to <paramref name="name"/> by edit distance, when it is close enough.</summary>
    public static string? Closest(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string candidate in candidates)
        {
            int distance = Distance(name, candidate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        return best is not null && bestDistance <= Math.Max(1, name.Length / 3) ? best : null;
    }

    private static int Distance(string a, string b)
    {
        int[] previous = Enumerable.Range(0, b.Length + 1).ToArray();
        int[] current = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
