using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>Postfix propagation of the error branch of a Result value.</summary>
public sealed class ResultPropagationExpressionSyntax(ExpressionSyntax expression, SyntaxToken questionToken)
    : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ResultPropagationExpression;
    public ExpressionSyntax Expression { get; } = expression;
    public SyntaxToken QuestionToken { get; } = questionToken;
    public override TextSpan Span => TextSpan.FromBounds(Expression.Span.Start, QuestionToken.Span.End);
}
