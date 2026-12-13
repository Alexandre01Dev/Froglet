using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    /// <summary>
    /// Parses one argument of a call, a generic construction or an <c>emit</c>: either a positional expression or a
    /// named argument <c>name: expression</c>.
    /// </summary>
    /// <remarks>
    /// <c>Identifier ':'</c> never starts a valid positional argument (Froglet has no conditional <c>?:</c> operator
    /// and map keys only appear inside braces), so the two-token lookahead is unambiguous. Ordering rules —
    /// positional after named, duplicates, unknown names — are semantic and reported by the compiler.
    /// </remarks>
    private ExpressionSyntax ParseCallArgument()
    {
        if (Current.Kind is SyntaxKind.IdentifierToken or SyntaxKind.OnKeyword && Peek(1).Kind == SyntaxKind.ColonToken)
        {
            SyntaxToken nameToken = MatchNameToken();
            SyntaxToken colonToken = NextToken();
            return new NamedArgumentSyntax(nameToken, colonToken, ParseExpression());
        }

        return ParseExpression();
    }
}
