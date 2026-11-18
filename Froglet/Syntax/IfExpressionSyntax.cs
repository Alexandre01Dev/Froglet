using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>A conditional with two value-producing branches and a required <c>else</c>.</summary>
public sealed class IfExpressionSyntax(
    SyntaxToken ifKeyword,
    SyntaxToken openParenthesisToken,
    ExpressionSyntax condition,
    SyntaxToken closeParenthesisToken,
    ExpressionSyntax thenExpression,
    SyntaxToken elseKeyword,
    ExpressionSyntax elseExpression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IfExpression;

    public SyntaxToken IfKeyword { get; } = ifKeyword;
    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;
    public ExpressionSyntax Condition { get; } = condition;
    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;
    public ExpressionSyntax ThenExpression { get; } = thenExpression;
    public SyntaxToken ElseKeyword { get; } = elseKeyword;
    public ExpressionSyntax ElseExpression { get; } = elseExpression;

    public override TextSpan Span => TextSpan.FromBounds(IfKeyword.Span.Start, ElseExpression.Span.End);
}
