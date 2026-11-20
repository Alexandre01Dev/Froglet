using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>Newtype declarations (Froglet 0.2, phase A7): <c>type UserId = Int</c>.</summary>
internal sealed partial class Parser
{
    /// <summary>
    /// <c>type</c> is contextual: it starts a newtype only when followed by a name and <c>=</c>, so it stays usable
    /// as an identifier (<c>var type = 1</c>, <c>type = 2</c>, <c>fun f(type: Int)</c>).
    /// </summary>
    private bool IsNewtypeDeclarationStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "type" &&
        Peek(1).Kind == SyntaxKind.IdentifierToken && Peek(2).Kind == SyntaxKind.EqualsToken;

    private NewtypeDeclarationSyntax ParseNewtypeDeclaration()
    {
        SyntaxToken sourceKeyword = NextToken();
        SyntaxToken keyword = new(SyntaxKind.TypeKeyword, sourceKeyword.Position, sourceKeyword.Text,
            sourceKeyword.Value);
        SyntaxToken identifier = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken equalsToken = MatchToken(SyntaxKind.EqualsToken);
        TypeReferenceSyntax underlyingType = ParseTypeReference();
        return new NewtypeDeclarationSyntax(keyword, identifier, equalsToken, underlyingType);
    }
}
