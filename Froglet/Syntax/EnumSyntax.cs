using Froglet.Text;

namespace Froglet.Syntax;

public sealed class EnumVariantSyntax(
    SyntaxToken identifier,
    IReadOnlyList<TypeReferenceSyntax> payloadTypes,
    TextSpan span) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.EnumVariant;
    public SyntaxToken Identifier { get; } = identifier;
    public IReadOnlyList<TypeReferenceSyntax> PayloadTypes { get; } = payloadTypes;
    public override TextSpan Span { get; } = span;
}

public sealed class EnumDeclarationSyntax(
    SyntaxToken enumKeyword,
    SyntaxToken identifier,
    SyntaxToken openBrace,
    IReadOnlyList<EnumVariantSyntax> variants,
    SyntaxToken closeBrace,
    TypeParameterListSyntax? typeParameters = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.EnumDeclaration;
    public SyntaxToken EnumKeyword { get; } = enumKeyword;
    public SyntaxToken Identifier { get; } = identifier;
    /// <summary>The <c>&lt;T&gt;</c> list of a generic enum, or null.</summary>
    public TypeParameterListSyntax? TypeParameters { get; } = typeParameters;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<EnumVariantSyntax> Variants { get; } = variants;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(EnumKeyword.Span.Start, CloseBrace.Span.End);
}

public abstract class MatchPatternSyntax : SyntaxNode
{
}

public sealed class MatchBindingPatternSyntax(SyntaxToken identifier) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MatchBindingPattern;
    public SyntaxToken Identifier { get; } = identifier;
    public override TextSpan Span => Identifier.Span;
}

public sealed class MatchWildcardPatternSyntax(SyntaxToken wildcard) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MatchWildcardPattern;
    public SyntaxToken Wildcard { get; } = wildcard;
    public override TextSpan Span => Wildcard.Span;
}

public sealed class MatchLiteralPatternSyntax(ExpressionSyntax expression) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MatchLiteralPattern;
    public ExpressionSyntax Expression { get; } = expression;
    public override TextSpan Span => Expression.Span;
}

public sealed class EnumVariantPatternSyntax(
    SyntaxToken? enumName,
    SyntaxToken variantName,
    IReadOnlyList<MatchPatternSyntax> payloadPatterns,
    TextSpan span) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.EnumVariant;
    public SyntaxToken? EnumName { get; } = enumName;
    public SyntaxToken VariantName { get; } = variantName;
    public IReadOnlyList<MatchPatternSyntax> PayloadPatterns { get; } = payloadPatterns;
    public override TextSpan Span { get; } = span;
}

public sealed class ContextualMemberAccessExpressionSyntax(SyntaxToken dotToken, SyntaxToken memberName) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ContextualMemberAccessExpression;
    public SyntaxToken DotToken { get; } = dotToken;
    public SyntaxToken MemberName { get; } = memberName;
    public override TextSpan Span => TextSpan.FromBounds(DotToken.Span.Start, MemberName.Span.End);
}
