using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// The <c>&lt;T, U&gt;</c> list that follows the name of a generic function, record or enum declaration.
/// </summary>
/// <remarks>
/// Type parameters carry no constraints: Froglet 0.2 generics are checked statically and erased at runtime, so a
/// parameter is only a name the declaration's own types may mention.
/// </remarks>
public sealed class TypeParameterListSyntax(
    SyntaxToken lessToken,
    IReadOnlyList<SyntaxToken> parameters,
    IReadOnlyList<SyntaxToken> commaTokens,
    SyntaxToken greaterToken) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.TypeParameterList;
    public SyntaxToken LessToken { get; } = lessToken;
    public IReadOnlyList<SyntaxToken> Parameters { get; } = parameters;
    public IReadOnlyList<SyntaxToken> CommaTokens { get; } = commaTokens;
    public SyntaxToken GreaterToken { get; } = greaterToken;
    public IReadOnlyList<string> Names => Parameters.Select(parameter => parameter.Text).ToArray();
    public override TextSpan Span => TextSpan.FromBounds(LessToken.Span.Start, GreaterToken.Span.End);
}
