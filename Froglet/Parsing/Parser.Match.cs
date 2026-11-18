using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    // `match` remains an identifier. Only a brace beginning with a pattern/arrow changes the
    // interpretation of an existing call plus child block, preserving ordinary match(...) calls.
    private bool IsMatchStart()
    {
        if (Current.Kind != SyntaxKind.IdentifierToken || Current.Text != "match" ||
            Peek(1).Kind != SyntaxKind.OpenParenthesisToken ||
            _extensions.TryGetSyntaxes("match", out _) || _extensions.TryGetInactiveKeywordFeature("match", out _))
        {
            return false;
        }
        int offset = 1;
        int depth = 0;
        do
        {
            SyntaxKind kind = Peek(offset++).Kind;
            if (kind == SyntaxKind.EndOfFileToken)
                return false;
            if (kind == SyntaxKind.OpenParenthesisToken)
                depth++;
            else if (kind == SyntaxKind.CloseParenthesisToken)
                depth--;
        } while (depth > 0);
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
            offset++;
        if (Peek(offset++).Kind != SyntaxKind.OpenBraceToken)
            return false;
        while (Peek(offset).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            offset++;
        if (Peek(offset).Kind is SyntaxKind.MinusToken or SyntaxKind.PlusToken)
            offset++;
        SyntaxToken pattern = Peek(offset);
        if (pattern.Kind == SyntaxKind.IdentifierToken)
        {
            // A package can give `_ => ...` an existing meaning in a child block.
            if (pattern.Text != "_" || _extensions.TryGetSyntaxes("_", out _) ||
                _extensions.TryGetInactiveKeywordFeature("_", out _))
                return false;
        }
        else if (pattern.Kind is not (SyntaxKind.NumberToken or SyntaxKind.StringToken or
                     SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword))
            return false;
        return Peek(offset + 1).Kind == SyntaxKind.ArrowToken;
    }

    private MatchStatementSyntax ParseMatchStatement()
    {
        var parts = ParseMatchParts(allowBlocks: true);
        return new MatchStatementSyntax(parts.Keyword, parts.Open, parts.Subject, parts.Close,
            parts.OpenBrace, parts.Arms, parts.CloseBrace);
    }

    private MatchExpressionSyntax ParseMatchExpression()
    {
        var parts = ParseMatchParts(allowBlocks: false);
        return new MatchExpressionSyntax(parts.Keyword, parts.Open, parts.Subject, parts.Close,
            parts.OpenBrace, parts.Arms, parts.CloseBrace);
    }

    private (SyntaxToken Keyword, SyntaxToken Open, ExpressionSyntax Subject, SyntaxToken Close,
        SyntaxToken OpenBrace, IReadOnlyList<MatchArmSyntax> Arms, SyntaxToken CloseBrace) ParseMatchParts(bool allowBlocks)
    {
        SyntaxToken keyword = NextToken();
        SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
        SkipLineBreaks();
        ExpressionSyntax subject = ParseHeaderExpression();
        SkipLineBreaks();
        SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipLineBreaks();
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<MatchArmSyntax> arms = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            int start = _position;
            ExpressionSyntax? pattern = null;
            SyntaxToken? wildcard = null;
            if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "_")
                wildcard = NextToken();
            else if (Current.Kind is SyntaxKind.NumberToken or SyntaxKind.StringToken or
                     SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword)
                pattern = new LiteralExpressionSyntax(NextToken());
            else if (Current.Kind is SyntaxKind.PlusToken or SyntaxKind.MinusToken &&
                     Peek(1).Kind == SyntaxKind.NumberToken)
                pattern = new UnaryExpressionSyntax(NextToken(), new LiteralExpressionSyntax(NextToken()));
            else
            {
                Diagnostics.Report("FLET1111", "A match pattern must be a literal or '_'.", _source, Current.Span);
                pattern = new LiteralExpressionSyntax(NextToken());
            }
            SyntaxToken arrow = MatchToken(SyntaxKind.ArrowToken);
            SkipLineBreaks();
            BlockStatementSyntax? body = allowBlocks && Current.Kind == SyntaxKind.OpenBraceToken
                ? ParseBlockStatement() : null;
            ExpressionSyntax? value = body is null ? ParseExpression() : null;
            arms.Add(new MatchArmSyntax(pattern, wildcard, arrow, value, body));
            if (Current.Kind == SyntaxKind.CommaToken)
                NextToken();
            else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                     SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                Diagnostics.Report("FLET1101", "Expected a comma, ';', or a line break between match arms.",
                    _source, Current.Span);
            SkipSeparators();
            if (_position == start)
                NextToken();
        }
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return (keyword, open, subject, close, openBrace, arms, closeBrace);
    }
}
