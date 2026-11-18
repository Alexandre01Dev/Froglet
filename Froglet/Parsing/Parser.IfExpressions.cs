using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    private bool _allowIfExpressionContinuation;

    private bool IsIfStatementStart()
    {
        // At statement start, a brace after the balanced header introduces the existing statement block.
        int offset = 1;
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
        {
            offset++;
        }
        if (Peek(offset).Kind != SyntaxKind.OpenParenthesisToken)
        {
            return true; // Keep the existing statement recovery for an invalid header.
        }

        int depth = 1;
        while (depth > 0)
        {
            switch (Peek(++offset).Kind)
            {
                case SyntaxKind.OpenParenthesisToken:
                    depth++;
                    break;
                case SyntaxKind.CloseParenthesisToken:
                    depth--;
                    break;
                case SyntaxKind.EndOfFileToken:
                case SyntaxKind.SemicolonToken:
                    return true;
            }
        }

        offset++;
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
        {
            offset++;
        }
        return Peek(offset).Kind is SyntaxKind.OpenBraceToken or SyntaxKind.SemicolonToken;
    }

    private IfExpressionSyntax ParseIfExpression()
    {
        SyntaxToken keyword = NextToken();
        SkipLineBreaks();
        SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
        ExpressionSyntax condition = ParseIfExpressionPart("a condition");
        SkipLineBreaks();
        SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
        ExpressionSyntax thenExpression = ParseIfExpressionPart("a value after the condition");

        int elseOffset = 0;
        while (Peek(elseOffset).Kind == SyntaxKind.NewLineToken)
        {
            elseOffset++;
        }
        if (Peek(elseOffset).Kind != SyntaxKind.ElseKeyword)
        {
            Diagnostics.Report("FLET1110", "An if expression requires an 'else' branch.", _source, Current.Span);
            SyntaxToken missingElse = new(SyntaxKind.ElseKeyword, Current.Position, string.Empty);
            return new IfExpressionSyntax(keyword, open, condition, close, thenExpression, missingElse,
                MissingIfExpressionValue());
        }

        SkipLineBreaks();
        SyntaxToken elseKeyword = NextToken();
        ExpressionSyntax elseExpression = ParseIfExpressionPart("a value after 'else'");
        return new IfExpressionSyntax(keyword, open, condition, close, thenExpression, elseKeyword, elseExpression);
    }

    private ExpressionSyntax ParseIfExpressionPart(string expected)
    {
        SkipLineBreaks();
        if (Current.Kind is SyntaxKind.ElseKeyword or SyntaxKind.CloseParenthesisToken or
            SyntaxKind.CloseBracketToken or SyntaxKind.CloseBraceToken or SyntaxKind.CommaToken or
            SyntaxKind.SemicolonToken or SyntaxKind.EndOfFileToken)
        {
            Diagnostics.Report("FLET1102", $"Expected {expected} in the if expression.", _source, Current.Span);
            return MissingIfExpressionValue();
        }

        bool previous = _allowIfExpressionContinuation;
        _allowIfExpressionContinuation = true;
        try
        {
            return ParseExpression();
        }
        finally
        {
            _allowIfExpressionContinuation = previous;
        }
    }

    private LiteralExpressionSyntax MissingIfExpressionValue() =>
        new(new SyntaxToken(SyntaxKind.NullKeyword, Current.Position, string.Empty));

    private void SkipIfExpressionContinuation()
    {
        if (_allowIfExpressionContinuation)
        {
            SkipLineBreaks();
        }
    }
}
