using Froglet.Syntax;

namespace Froglet.Parsing;

// Module-level forms added for host module providers and editions (LillyFrame A10).
internal sealed partial class Parser
{
    /// <summary>
    /// Parses an optional <c>strict;</c> file header. It must be the first statement and is only stored on the
    /// compilation unit; the strict edition has no semantics yet.
    /// </summary>
    private SyntaxToken? TryParseStrictHeader()
    {
        if (Current.Kind != SyntaxKind.IdentifierToken ||
            !string.Equals(Current.Text, "strict", StringComparison.Ordinal) ||
            Peek(1).Kind != SyntaxKind.SemicolonToken)
        {
            return null;
        }

        SyntaxToken strictToken = NextToken();
        SkipSeparators();
        return strictToken;
    }

    /// <summary>Parses <c>include "relative/path.ext" [as alias]</c> after the keyword.</summary>
    private IncludeDeclarationSyntax ParsePathIncludeDeclaration(SyntaxToken includeKeyword)
    {
        SyntaxToken pathLiteral = MatchToken(SyntaxKind.StringToken);
        if (pathLiteral.Value is not string path || path.Length == 0)
        {
            Diagnostics.Report(
                "FLET1190",
                "An include path must be a non-empty relative file path.",
                _source,
                pathLiteral.Span);
        }

        SyntaxToken? asKeyword = null;
        SyntaxToken? alias = null;
        if (Current.Kind == SyntaxKind.AsKeyword)
        {
            asKeyword = NextToken();
            alias = MatchToken(SyntaxKind.IdentifierToken);
        }

        return new IncludeDeclarationSyntax(
            includeKeyword,
            Array.Empty<SyntaxToken>(),
            Array.Empty<SyntaxToken>(),
            asKeyword,
            alias,
            pathLiteral);
    }
}
