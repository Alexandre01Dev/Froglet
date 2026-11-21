using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>type UserId = Int</c>: a nominal type distinct from its underlying type, built with <c>UserId(x)</c> and read
/// with <c>.value</c>.
/// </summary>
public sealed class NewtypeDeclarationSyntax(
    SyntaxToken typeKeyword,
    SyntaxToken identifier,
    SyntaxToken equalsToken,
    TypeReferenceSyntax underlyingType) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.NewtypeDeclaration;
    public SyntaxToken TypeKeyword { get; } = typeKeyword;
    public SyntaxToken Identifier { get; } = identifier;
    public SyntaxToken EqualsToken { get; } = equalsToken;
    public TypeReferenceSyntax UnderlyingType { get; } = underlyingType;
    public override TextSpan Span => TextSpan.FromBounds(TypeKeyword.Span.Start, UnderlyingType.Span.End);
}
