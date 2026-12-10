using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    // `match` remains an identifier. Only a brace beginning with a pattern/arrow changes the
    // interpretation of an existing call plus child block, preserving ordinary match(...) calls.
    private bool IsMatchStart()
    {
        if (Current.Kind != SyntaxKind.IdentifierToken || Current.Text != "match" ||
            Peek(1).Kind != SyntaxKind.OpenParenthesisToken ||
            _extensions.TryGetSyntaxes("match", out _) || _extensions.TryGetInactiveKeywordFeature("match", out _))
        {
            return false;
        }
        int offset = 1;
        int depth = 0;
        do
        {
            SyntaxKind kind = Peek(offset++).Kind;
            if (kind == SyntaxKind.EndOfFileToken)
                return false;
            if (kind == SyntaxKind.OpenParenthesisToken)
                depth++;
            else if (kind == SyntaxKind.CloseParenthesisToken)
                depth--;
        } while (depth > 0);
        while (Peek(offset).Kind == SyntaxKind.NewLineToken)
            offset++;
        if (Peek(offset++).Kind != SyntaxKind.OpenBraceToken)
            return false;
        while (Peek(offset).Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken)
            offset++;
        SyntaxToken pattern = Peek(offset);
        if (pattern.Kind == SyntaxKind.IdentifierToken && pattern.Text == "_" &&
            (_extensions.TryGetSyntaxes("_", out _) || _extensions.TryGetInactiveKeywordFeature("_", out _)))
        {
            return false;
        }
        return IsPatternFollowedByArrow(offset);
    }

    private bool IsPatternFollowedByArrow(int offset)
    {
        int typePatternLength = GetTypePatternTokenLength(offset);
        if (typePatternLength > 0 && Peek(offset + typePatternLength).Kind == SyntaxKind.ArrowToken)
            return true;
        int recordPatternLength = GetRecordPatternTokenLength(offset);
        if (recordPatternLength > 0)
            return Peek(offset + recordPatternLength).Kind == SyntaxKind.ArrowToken;
        if (Peek(offset).Kind == SyntaxKind.DotToken)
        {
            offset += 2;
        }
        else if (Peek(offset).Kind is SyntaxKind.IdentifierToken or SyntaxKind.OnKeyword)
        {
            offset++;
            if (Peek(offset).Kind == SyntaxKind.DotToken)
                offset += 2;
        }
        else if (Peek(offset).Kind is SyntaxKind.MinusToken or SyntaxKind.PlusToken)
        {
            offset += 2;
        }
        else if (Peek(offset).Kind is SyntaxKind.NumberToken or SyntaxKind.StringToken or
                 SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword)
        {
            offset++;
        }
        else
        {
            return false;
        }

        if (Peek(offset).Kind == SyntaxKind.OpenParenthesisToken)
        {
            int depth = 0;
            do
            {
                SyntaxKind kind = Peek(offset++).Kind;
                if (kind == SyntaxKind.EndOfFileToken)
                    return false;
                if (kind == SyntaxKind.OpenParenthesisToken)
                    depth++;
                else if (kind == SyntaxKind.CloseParenthesisToken)
                    depth--;
            } while (depth > 0);
        }
        return Peek(offset).Kind == SyntaxKind.ArrowToken;
    }

    private MatchStatementSyntax ParseMatchStatement()
    {
        var parts = ParseMatchParts(allowBlocks: true);
        return new MatchStatementSyntax(parts.Keyword, parts.Open, parts.Subject, parts.Close,
            parts.OpenBrace, parts.Arms, parts.CloseBrace);
    }

    private MatchExpressionSyntax ParseMatchExpression()
    {
        var parts = ParseMatchParts(allowBlocks: false);
        return new MatchExpressionSyntax(parts.Keyword, parts.Open, parts.Subject, parts.Close,
            parts.OpenBrace, parts.Arms, parts.CloseBrace);
    }

    private (SyntaxToken Keyword, SyntaxToken Open, ExpressionSyntax Subject, SyntaxToken Close,
        SyntaxToken OpenBrace, IReadOnlyList<MatchArmSyntax> Arms, SyntaxToken CloseBrace) ParseMatchParts(bool allowBlocks)
    {
        SyntaxToken keyword = NextToken();
        SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
        SkipLineBreaks();
        ExpressionSyntax subject = ParseHeaderExpression();
        SkipLineBreaks();
        SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
        SkipLineBreaks();
        SyntaxToken openBrace = MatchToken(SyntaxKind.OpenBraceToken);
        List<MatchArmSyntax> arms = [];
        SkipSeparators();
        while (Current.Kind is not (SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
        {
            int start = _position;
            ExpressionSyntax? pattern = null;
            SyntaxToken? wildcard = null;
            MatchPatternSyntax? variantPattern = null;
            if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "_" &&
                !_extensions.TryGetSyntaxes("_", out _) && !_extensions.TryGetInactiveKeywordFeature("_", out _))
                wildcard = NextToken();
            else if (GetTypePatternTokenLength(0) is > 0 and var typePatternLength &&
                     Peek(typePatternLength).Kind == SyntaxKind.ArrowToken)
                variantPattern = ParseTypePattern();
            else if (IsRecordPatternStart())
                variantPattern = ParseRecordPattern();
            else if (Current.Kind == SyntaxKind.DotToken ||
                     Current.Kind is SyntaxKind.IdentifierToken or SyntaxKind.OnKeyword &&
                     (Peek(1).Kind is SyntaxKind.DotToken or SyntaxKind.OpenParenthesisToken or SyntaxKind.ArrowToken))
                variantPattern = ParseEnumVariantPattern(topLevel: true);
            else if (Current.Kind is SyntaxKind.NumberToken or SyntaxKind.StringToken or
                     SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword)
                pattern = new LiteralExpressionSyntax(NextToken());
            else if (Current.Kind is SyntaxKind.PlusToken or SyntaxKind.MinusToken &&
                     Peek(1).Kind == SyntaxKind.NumberToken)
                pattern = new UnaryExpressionSyntax(NextToken(), new LiteralExpressionSyntax(NextToken()));
            else
            {
                Diagnostics.Report("FLET1111",
                    "A match pattern must be a literal, enum variant, record pattern, type pattern, or '_'.",
                    _source, Current.Span);
                pattern = new LiteralExpressionSyntax(NextToken());
            }
            SyntaxToken arrow = MatchToken(SyntaxKind.ArrowToken);
            SkipLineBreaks();
            BlockStatementSyntax? body = allowBlocks && Current.Kind == SyntaxKind.OpenBraceToken
                ? ParseBlockStatement() : null;
            ExpressionSyntax? value = body is null ? ParseExpression() : null;
            arms.Add(new MatchArmSyntax(pattern, wildcard, arrow, value, body, variantPattern));
            if (Current.Kind == SyntaxKind.CommaToken)
                NextToken();
            else if (Current.Kind is not (SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                      SyntaxKind.CloseBraceToken or SyntaxKind.EndOfFileToken))
                Diagnostics.Report("FLET1101", "Expected a comma, ';', or a line break between match arms.",
                    _source, Current.Span);
            SkipSeparators();
            if (_position == start)
                NextToken();
        }
        SyntaxToken closeBrace = MatchToken(SyntaxKind.CloseBraceToken);
        return (keyword, open, subject, close, openBrace, arms, closeBrace);
    }

    private EnumVariantPatternSyntax ParseEnumVariantPattern(bool topLevel)
    {
        SyntaxToken? enumName = null;
        SyntaxToken? unqualifiedVariantName = null;
        if (Current.Kind == SyntaxKind.DotToken)
        {
            NextToken();
        }
        else
        {
            SyntaxToken firstName = MatchNameToken();
            if (Current.Kind == SyntaxKind.DotToken)
            {
                enumName = firstName;
                NextToken();
            }
            else if (!topLevel && Current.Kind != SyntaxKind.OpenParenthesisToken)
            {
                return new EnumVariantPatternSyntax(null, firstName, [], firstName.Span);
            }
            else
            {
                // A top-level unqualified name is a variant; a nested bare name is a binding.
                unqualifiedVariantName = firstName;
            }
        }

        SyntaxToken variantName = unqualifiedVariantName ?? MatchNameToken();
        List<MatchPatternSyntax> payload = [];
        int end = variantName.Span.End;
        if (Current.Kind == SyntaxKind.OpenParenthesisToken)
        {
            NextToken();
            SkipLineBreaks();
            while (Current.Kind is not (SyntaxKind.CloseParenthesisToken or SyntaxKind.EndOfFileToken))
            {
                payload.Add(ParseNestedMatchPattern());
                SkipLineBreaks();
                if (Current.Kind != SyntaxKind.CommaToken)
                    break;
                NextToken();
                SkipLineBreaks();
            }
            SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
            end = close.Span.End;
        }
        return new EnumVariantPatternSyntax(enumName, variantName, payload,
            TextSpan.FromBounds(enumName?.Span.Start ?? variantName.Span.Start, end));
    }

    private MatchPatternSyntax ParseNestedMatchPattern()
    {
        if (Current.Kind == SyntaxKind.IdentifierToken && Current.Text == "_")
            return new MatchWildcardPatternSyntax(NextToken());
        if (IsRecordPatternStart())
            return ParseRecordPattern();
        if (GetTypePatternTokenLength(0) > 0)
            return ParseTypePattern();
        if (Current.Kind == SyntaxKind.DotToken ||
            Current.Kind == SyntaxKind.IdentifierToken &&
            (Peek(1).Kind is SyntaxKind.DotToken or SyntaxKind.OpenParenthesisToken))
            return ParseEnumVariantPattern(topLevel: false);
        if (Current.Kind is SyntaxKind.NumberToken or SyntaxKind.StringToken or
            SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword)
            return new MatchLiteralPatternSyntax(new LiteralExpressionSyntax(NextToken()));
        if (Current.Kind is SyntaxKind.PlusToken or SyntaxKind.MinusToken && Peek(1).Kind == SyntaxKind.NumberToken)
            return new MatchLiteralPatternSyntax(new UnaryExpressionSyntax(NextToken(),
                new LiteralExpressionSyntax(NextToken())));
        if (Current.Kind == SyntaxKind.IdentifierToken)
            return new MatchBindingPatternSyntax(NextToken());
        Diagnostics.Report("FLET1111",
            "Expected a binding, literal, nested variant pattern, record pattern, or type pattern.", _source,
            Current.Span);
        return new MatchWildcardPatternSyntax(NextToken());
    }

    /// <summary>
    /// The token length of a type pattern (<c>Enemy e</c>, <c>models.Enemy _</c>) at <paramref name="offset"/>: a
    /// type followed by a name. Zero when there is none.
    /// </summary>
    private int GetTypePatternTokenLength(int offset)
    {
        int typeLength = GetTypeReferenceTokenLength(offset);
        return typeLength > 0 && Peek(offset + typeLength).Kind == SyntaxKind.IdentifierToken ? typeLength + 1 : 0;
    }

    private TypePatternSyntax ParseTypePattern()
    {
        TypeReferenceSyntax type = ParseTypeReference();
        if (type.QuestionToken is { } question)
        {
            Diagnostics.Report("FLET1111",
                "A type pattern names a type without '?': match null with a 'null' arm of its own.",
                _source, question.Span);
        }
        return new TypePatternSyntax(type, MatchToken(SyntaxKind.IdentifierToken));
    }
}
