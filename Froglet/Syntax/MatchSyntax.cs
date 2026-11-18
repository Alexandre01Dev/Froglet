using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>A literal, wildcard, or enum-variant arm of a match. Exactly one of Value and Body is present.</summary>
public sealed class MatchArmSyntax(
    ExpressionSyntax? pattern,
    SyntaxToken? wildcard,
    SyntaxToken arrow,
    ExpressionSyntax? value,
    BlockStatementSyntax? body,
    MatchPatternSyntax? variantPattern = null) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.MatchArm;
    public ExpressionSyntax? Pattern { get; } = pattern;
    public SyntaxToken? Wildcard { get; } = wildcard;
    public MatchPatternSyntax? VariantPattern { get; } = variantPattern;
    public SyntaxToken Arrow { get; } = arrow;
    public ExpressionSyntax? Value { get; } = value;
    public BlockStatementSyntax? Body { get; } = body;
    public override TextSpan Span => TextSpan.FromBounds(
        Pattern?.Span.Start ?? Wildcard?.Span.Start ?? VariantPattern!.Span.Start,
        Body?.Span.End ?? Value!.Span.End);
}

/// <summary>A match used as a statement, with expression or block arms.</summary>
public sealed class MatchStatementSyntax(
    SyntaxToken keyword, SyntaxToken openParenthesis, ExpressionSyntax subject, SyntaxToken closeParenthesis,
    SyntaxToken openBrace, IReadOnlyList<MatchArmSyntax> arms, SyntaxToken closeBrace) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MatchStatement;
    public SyntaxToken Keyword { get; } = keyword;
    public SyntaxToken OpenParenthesis { get; } = openParenthesis;
    public ExpressionSyntax Subject { get; } = subject;
    public SyntaxToken CloseParenthesis { get; } = closeParenthesis;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<MatchArmSyntax> Arms { get; } = arms;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(Keyword.Span.Start, CloseBrace.Span.End);
}

/// <summary>A match used as a value; every arm has an expression.</summary>
public sealed class MatchExpressionSyntax(
    SyntaxToken keyword, SyntaxToken openParenthesis, ExpressionSyntax subject, SyntaxToken closeParenthesis,
    SyntaxToken openBrace, IReadOnlyList<MatchArmSyntax> arms, SyntaxToken closeBrace) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MatchExpression;
    public SyntaxToken Keyword { get; } = keyword;
    public SyntaxToken OpenParenthesis { get; } = openParenthesis;
    public ExpressionSyntax Subject { get; } = subject;
    public SyntaxToken CloseParenthesis { get; } = closeParenthesis;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<MatchArmSyntax> Arms { get; } = arms;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(Keyword.Span.Start, CloseBrace.Span.End);
}
