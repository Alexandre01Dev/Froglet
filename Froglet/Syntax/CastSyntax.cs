using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>value as Type</c>, a checked cast that fails at run time (FLET2012) when the value is not a <c>Type</c>, and
/// <c>value as? Type</c>, which gives <c>null</c> instead and is typed <c>Type?</c>.
/// </summary>
public sealed class CastExpressionSyntax(
    ExpressionSyntax expression,
    SyntaxToken asKeyword,
    SyntaxToken? questionToken,
    TypeReferenceSyntax type) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.CastExpression;

    public ExpressionSyntax Expression { get; } = expression;

    public SyntaxToken AsKeyword { get; } = asKeyword;

    /// <summary>The <c>?</c> of <c>as?</c>, or null for a checked cast.</summary>
    public SyntaxToken? QuestionToken { get; } = questionToken;

    public TypeReferenceSyntax Type { get; } = type;

    /// <summary>True for <c>as?</c>: the value or null, never a failure.</summary>
    public bool IsSafe => QuestionToken is not null;

    public override TextSpan Span => TextSpan.FromBounds(Expression.Span.Start, Type.Span.End);
}

/// <summary>
/// <c>Enemy e</c> in a match arm: matches a value that is an <c>Enemy</c> at run time and binds it, narrowed, to
/// <c>e</c> for the arm. <c>Enemy _</c> tests without binding.
/// </summary>
public sealed class TypePatternSyntax(TypeReferenceSyntax type, SyntaxToken identifier) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.TypePattern;

    public TypeReferenceSyntax Type { get; } = type;

    /// <summary>The binding, or <c>_</c> for a test that binds nothing.</summary>
    public SyntaxToken Identifier { get; } = identifier;

    public bool Discards => Identifier.Text == "_";

    public override TextSpan Span => TextSpan.FromBounds(Type.Span.Start, Identifier.Span.End);
}
