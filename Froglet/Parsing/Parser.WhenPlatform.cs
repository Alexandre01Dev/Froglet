using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    /// <summary>
    /// <c>when</c> is contextual (FROGLET_SPEC.md §15.4.6, §15.4.16): it starts <c>when platform { … }</c> or
    /// <c>when target { … }</c> only when <c>platform</c> or <c>target</c> and a brace follow, so <c>on … when …</c>
    /// and every name <c>when</c> keep their meaning.
    /// </summary>
    private bool IsWhenPlatformStart()
    {
        if (Current.Kind != SyntaxKind.IdentifierToken || Current.Text != "when" ||
            Peek(1).Kind != SyntaxKind.IdentifierToken || Peek(1).Text is not ("platform" or "target") ||
            _extensions.TryGetSyntaxes("when", out _) || _extensions.TryGetInactiveKeywordFeature("when", out _))
        {
            return false;
        }
        int offset = 2;
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
            offset++;
        return Peek(offset).Kind == SyntaxKind.OpenBraceToken;
    }

    private WhenPlatformStatementSyntax ParseWhenPlatformStatement()
    {
        var parts = ParseWhenPlatformParts(allowBlocks: true);
        return new WhenPlatformStatementSyntax(parts.When, parts.Platform, parts.Open, parts.Arms, parts.Close);
    }

    private WhenPlatformExpressionSyntax ParseWhenPlatformExpression()
    {
        var parts = ParseWhenPlatformParts(allowBlocks: false);
        return new WhenPlatformExpressionSyntax(parts.When, parts.Platform, parts.Open, parts.Arms, parts.Close);
    }

    private (SyntaxToken When, SyntaxToken Platform, SyntaxToken Open, IReadOnlyList<WhenPlatformArmSyntax> Arms,
        SyntaxToken Close) ParseWhenPlatformParts(bool allowBlocks)
    {
        SyntaxToken whenToken = NextToken();
        SyntaxToken platformToken = NextToken();
        SkipLineBreaks();
        SyntaxToken open = MatchToken(SyntaxKind.OpenBraceToken);
        List<WhenPlatformArmSyntax> arms = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            int start = _position;
            List<SyntaxToken> names = [];
            SyntaxToken? wildcard = null;
            if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "_")
            {
                wildcard = NextToken();
            }
            else
            {
                while (true)
                {
                    names.Add(MatchToken(SyntaxKind.IdentifierToken));
                    if (Current.Kind != SyntaxKind.CommaToken)
                        break;
                    NextToken();
                }
            }

            SyntaxToken arrow = MatchToken(SyntaxKind.ArrowToken);
            SkipLineBreaks();
            BlockStatementSyntax? body = allowBlocks && Current.Kind == SyntaxKind.OpenBraceToken
                ? ParseBlockStatement()
                : null;
            ExpressionSyntax? value = body is null ? ParseExpression() : null;
            arms.Add(new WhenPlatformArmSyntax(names, wildcard, arrow, value, body));
            if (Current.Kind == SyntaxKind.CommaToken)
                NextToken();
            else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                     SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                Diagnostics.Report("FLET1101", "Expected a comma, ';', or a line break between 'when platform' arms.",
                    _source, Current.Span);
            SkipSeparators();
            if (_position == start)
                NextToken();
        }
        SyntaxToken close = MatchToken(SyntaxKind.CloseBraceToken);
        return (whenToken, platformToken, open, arms, close);
    }
}
