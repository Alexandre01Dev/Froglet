using Froglet.Syntax;

namespace Froglet.Parsing;

// Module-level forms added for host module providers and editions (LilyFrame A10).
internal sealed partial class Parser
{
    /// <summary>
    /// Parses an optional <c>strict;</c> file header. It must be the first statement and is stored on the
    /// compilation unit.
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

    /// <summary>
    /// The <c>target jvm</c> and <c>platform android, ios</c> lines that may open a file (FROGLET_SPEC.md 15.4.16): the
    /// word, then names separated by commas, on one line. Neither word is a keyword: a line is a header only when a
    /// name follows the word on the same line, which no statement allows.
    /// </summary>
    private List<FileSelectionHeader> ParseSelectionHeaders()
    {
        List<FileSelectionHeader> headers = [];
        while (Current.Kind == SyntaxKind.IdentifierToken && Current.Text is "target" or "platform" &&
               Peek(1).Kind == SyntaxKind.IdentifierToken)
        {
            SyntaxToken keyword = NextToken();
            List<SyntaxToken> names = [NextToken()];
            while (Current.Kind == SyntaxKind.CommaToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
            {
                NextToken();
                names.Add(NextToken());
            }
            if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or SyntaxKind.EndOfFileToken))
            {
                Diagnostics.Report("FLET1101",
                    $"A '{keyword.Text}' header lists names separated by commas, then ends its line.",
                    _source, Current.Span);
            }
            headers.Add(new FileSelectionHeader(keyword, names));
            SkipSeparators();
        }
        return headers;
    }

    /// <summary>Parses <c>include "relative/path.ext" [using interop.reader] [as alias]</c> after the keyword.</summary>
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

        SyntaxToken? usingKeyword = null;
        List<SyntaxToken> reader = [];
        if (Current.Kind == SyntaxKind.UsingKeyword)
        {
            usingKeyword = NextToken();
            reader.Add(MatchToken(SyntaxKind.IdentifierToken));
            while (Current.Kind == SyntaxKind.DotToken)
            {
                reader.Add(NextToken());
                reader.Add(MatchToken(SyntaxKind.IdentifierToken));
            }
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
            pathLiteral)
        {
            UsingKeyword = usingKeyword,
            ReaderTokens = reader
        };
    }
}
