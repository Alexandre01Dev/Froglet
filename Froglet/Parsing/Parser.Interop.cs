using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    /// <summary>
    /// <c>interop python</c> as a statement of the file: the word <c>interop</c>, a language, then the end of the line.
    /// <c>interop</c> stays an ordinary name everywhere else; where the header may stand is the module graph's rule.
    /// </summary>
    private bool IsInteropDirectiveStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "interop" &&
        Peek(1).Kind == SyntaxKind.IdentifierToken &&
        Peek(2).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or SyntaxKind.EndOfFileToken;

    private InteropDirectiveSyntax ParseInteropDirective()
    {
        SyntaxToken word = NextToken();
        SyntaxToken language = MatchToken(SyntaxKind.IdentifierToken);
        return new InteropDirectiveSyntax(word, language);
    }

    /// <summary><c>import python "numpy.linalg" [as linalg]</c>.</summary>
    private ForeignImportDeclarationSyntax ParseForeignImport()
    {
        SyntaxToken importKeyword = MatchToken(SyntaxKind.ImportKeyword);
        SyntaxToken language = MatchToken(SyntaxKind.IdentifierToken);
        SyntaxToken module = MatchToken(SyntaxKind.StringToken);
        SyntaxToken? asKeyword = null;
        SyntaxToken? alias = null;
        if (Current.Kind == SyntaxKind.AsKeyword)
        {
            asKeyword = NextToken();
            alias = MatchToken(SyntaxKind.IdentifierToken);
        }
        return new ForeignImportDeclarationSyntax(importKeyword, language, module, asKeyword, alias);
    }
}
