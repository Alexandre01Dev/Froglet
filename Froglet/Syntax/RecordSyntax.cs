using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>One required, explicitly typed field in an immutable record declaration.</summary>
public sealed class RecordFieldSyntax(
    SyntaxToken identifier,
    SyntaxToken colonToken,
    TypeReferenceSyntax type) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.RecordField;
    public SyntaxToken Identifier { get; } = identifier;
    public SyntaxToken ColonToken { get; } = colonToken;
    public TypeReferenceSyntax Type { get; } = type;
    public override TextSpan Span => TextSpan.FromBounds(Identifier.Span.Start, Type.Span.End);
}

/// <summary>An immutable record declaration, optionally generic.</summary>
public sealed class RecordDeclarationSyntax(
    SyntaxToken recordKeyword,
    SyntaxToken identifier,
    SyntaxToken openBrace,
    IReadOnlyList<RecordFieldSyntax> fields,
    SyntaxToken closeBrace,
    TypeParameterListSyntax? typeParameters = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.RecordDeclaration;
    public SyntaxToken RecordKeyword { get; } = recordKeyword;
    public SyntaxToken Identifier { get; } = identifier;
    /// <summary>The <c>&lt;A, B&gt;</c> list of a generic record, or null.</summary>
    public TypeParameterListSyntax? TypeParameters { get; } = typeParameters;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<RecordFieldSyntax> Fields { get; } = fields;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(RecordKeyword.Span.Start, CloseBrace.Span.End);
}

/// <summary>Creates a fresh record value by replacing named fields on an existing record.</summary>
public sealed class RecordWithExpressionSyntax(
    ExpressionSyntax receiver,
    SyntaxToken withKeyword,
    SyntaxToken openBrace,
    IReadOnlyList<NamedArgumentSyntax> updates,
    SyntaxToken closeBrace) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.RecordWithExpression;
    public ExpressionSyntax Receiver { get; } = receiver;
    public SyntaxToken WithKeyword { get; } = withKeyword;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<NamedArgumentSyntax> Updates { get; } = updates;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(Receiver.Span.Start, CloseBrace.Span.End);
}
