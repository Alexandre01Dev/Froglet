using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Lexing;

internal sealed record InterpolatedStringTokenValue(IReadOnlyList<InterpolatedStringTokenPart> Parts);

internal abstract record InterpolatedStringTokenPart(TextSpan Span);

internal sealed record InterpolatedStringTextTokenPart(string Value, TextSpan Span)
    : InterpolatedStringTokenPart(Span);

internal sealed record InterpolatedStringExpressionTokenPart(
    IReadOnlyList<SyntaxToken> Tokens,
    TextSpan ExpressionSpan,
    TextSpan Span) : InterpolatedStringTokenPart(Span);
