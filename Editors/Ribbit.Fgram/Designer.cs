using Froglet.Text;
using Froglet.Workbench;

internal static class Designer
{
    // Keep parenthesized expressions intact. A group can be moved without flattening its internal choices.
    public static object Describe(LanguageDeclaration language, FgramSourceIndex index, string grammar)
    {
        object Block(Expression expression)
        {
            var span = index.Elements[expression];
            string text = grammar.Substring(span.Start, span.Length);
            string label = "", repeat = "";
            if (expression is LabeledExpression capture)
            {
                label = capture.Label;
                expression = capture.Item;
            }
            if (expression is RepeatExpression many)
            {
                repeat = many.Unbounded ? many.Minimum == 0 ? "*" : "+" : "?";
                expression = many.Item;
            }
            string kind = expression switch
            {
                _ when text.Contains('(') && expression is not LiteralExpression => "group",
                LiteralExpression => "literal",
                ReferenceExpression r when language.Rules.ContainsKey(r.Name) => "rule",
                ReferenceExpression => "token",
                _ => "group"
            };
            string value = kind == "group" ? text : expression is LiteralExpression word
                ? word.Text : ((ReferenceExpression)expression).Name;
            return new { span.Start, span.End, label, repeat, kind, value };
        }

        IEnumerable<Expression> Branches(Expression body) =>
            body is ChoiceExpression choice && !index.Elements.ContainsKey(body) ? choice.Alternatives : [body];

        IEnumerable<Expression> Items(Expression body) =>
            body is SequenceExpression sequence && !index.Elements.ContainsKey(body) ? sequence.Items : [body];

        var rules = language.Rules.Values.Select(r => new
        {
            r.Name, r.Line,
            branches = Branches(r.Body).Select(branch => Items(branch).Select(Block)),
            template = index.Templates.TryGetValue(r.Name, out var span) ? (TextSpan?)span : null
        });
        var tokens = language.Modes[LanguageDeclaration.DefaultMode].Tokens.Select(t => new
        {
            t.Name, t.Literal, t.IsKeyword, t.Skip, t.SemanticType,
            pattern = index.Patterns.TryGetValue(t.Name, out var range) && !t.IsKeyword ? (TextSpan?)range : null
        });
        return new { rules, tokens, index.TokensEnd, index.RulesEnd };
    }
}
