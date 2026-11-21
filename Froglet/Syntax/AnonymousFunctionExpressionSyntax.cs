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
    ExpressionSyntax? expressionBody,
    SyntaxToken? asyncKeyword = null) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.AnonymousFunctionExpression;
    /// <summary>The contextual <c>async</c> of <c>async fun(...)</c>; a lambda that awaits is async without it.</summary>
    public SyntaxToken? AsyncKeyword { get; } = asyncKeyword;
    public bool IsAsync => AsyncKeyword is not null;
    public SyntaxToken FunKeyword { get; } = funKeyword;
    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;
    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;
    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;
    public SyntaxToken? ReturnTypeColonToken { get; } = returnTypeColonToken;
    public TypeReferenceSyntax? ReturnType { get; } = returnType;
    public BlockStatementSyntax? Body { get; } = body;
    public SyntaxToken? ArrowToken { get; } = arrowToken;
    public ExpressionSyntax? ExpressionBody { get; } = expressionBody;
    public override TextSpan Span => TextSpan.FromBounds(AsyncKeyword?.Span.Start ?? FunKeyword.Span.Start,
        Body?.Span.End ?? ExpressionBody?.Span.End ?? CloseParenthesisToken.Span.End);
}
