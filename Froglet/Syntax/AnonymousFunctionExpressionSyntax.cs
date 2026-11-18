using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>An anonymous function with a block or expression body.</summary>
public sealed class AnonymousFunctionExpressionSyntax(
    SyntaxToken funKeyword,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ParameterSyntax> parameters,
    SyntaxToken closeParenthesisToken,
    SyntaxToken? returnTypeColonToken,
    TypeReferenceSyntax? returnType,
    BlockStatementSyntax? body,
    SyntaxToken? arrowToken,
    ExpressionSyntax? expressionBody) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.AnonymousFunctionExpression;
    public SyntaxToken FunKeyword { get; } = funKeyword;
    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;
    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;
    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;
    public SyntaxToken? ReturnTypeColonToken { get; } = returnTypeColonToken;
    public TypeReferenceSyntax? ReturnType { get; } = returnType;
    public BlockStatementSyntax? Body { get; } = body;
    public SyntaxToken? ArrowToken { get; } = arrowToken;
    public ExpressionSyntax? ExpressionBody { get; } = expressionBody;
    public override TextSpan Span => TextSpan.FromBounds(FunKeyword.Span.Start,
        Body?.Span.End ?? ExpressionBody?.Span.End ?? CloseParenthesisToken.Span.End);
}
