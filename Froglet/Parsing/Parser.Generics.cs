using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>
/// Type parameter lists on generic declarations (Froglet 0.2, phase A7): <c>fun first&lt;T&gt;(…)</c>,
/// <c>record Pair&lt;A, B&gt; { … }</c> and <c>enum Tree&lt;T&gt; { … }</c>.
/// </summary>
internal sealed partial class Parser
{
    /// <summary>Parses a <c>&lt;T, U&gt;</c> list when the current token opens one, and returns null otherwise.</summary>
    private TypeParameterListSyntax? ParseOptionalTypeParameterList()
    {
        if (Current.Kind != SyntaxKind.LessToken)
            return null;

        SyntaxToken lessToken = NextToken();
        List<SyntaxToken> parameters = [];
        List<SyntaxToken> commaTokens = [];
        while (Current.Kind is not (SyntaxKind.GreaterToken or SyntaxKind.EndOfFileToken))
        {
            parameters.Add(MatchToken(SyntaxKind.IdentifierToken));
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            commaTokens.Add(NextToken());
        }
        if (parameters.Count == 0)
        {
            Diagnostics.Report("FLET1101", "A type parameter list requires at least one name.", _source,
                Current.Span);
        }
        SyntaxToken greaterToken = MatchToken(SyntaxKind.GreaterToken);
        return new TypeParameterListSyntax(lessToken, parameters, commaTokens, greaterToken);
    }

    /// <summary>
    /// Measures a <c>&lt;A, B&gt;</c> list starting at <paramref name="offset"/> without consuming it, so the
    /// contextual <c>record</c> keyword can look past it to the opening brace.
    /// </summary>
    private int GetTypeParameterListTokenLength(int offset)
    {
        if (Peek(offset).Kind != SyntaxKind.LessToken)
            return 0;
        int length = 1;
        while (Peek(offset + length).Kind == SyntaxKind.IdentifierToken)
        {
            length++;
            if (Peek(offset + length).Kind != SyntaxKind.CommaToken)
                break;
            length++;
        }
        return Peek(offset + length).Kind == SyntaxKind.GreaterToken ? length + 1 : 0;
    }
}
