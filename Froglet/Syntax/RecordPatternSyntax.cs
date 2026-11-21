using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// One field of a record pattern: <c>name</c> binds the field to a variable of the same name, and
/// <c>name: pattern</c> matches the field's value against a nested pattern.
/// </summary>
public sealed class RecordFieldPatternSyntax(
    SyntaxToken fieldName,
    SyntaxToken? colonToken,
    MatchPatternSyntax? pattern) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.RecordFieldPattern;
    public SyntaxToken FieldName { get; } = fieldName;
    public SyntaxToken? ColonToken { get; } = colonToken;

    /// <summary>The nested pattern, or null for the <c>name</c> shorthand that binds the field.</summary>
    public MatchPatternSyntax? Pattern { get; } = pattern;

    public override TextSpan Span => TextSpan.FromBounds(FieldName.Span.Start, Pattern?.Span.End ?? FieldName.Span.End);
}

/// <summary>
/// <c>Person { name, age: 37 }</c>: matches a value of the record type whose listed fields match; fields that are
/// not listed are not tested.
/// </summary>
public sealed class RecordPatternSyntax(
    IReadOnlyList<SyntaxToken> typePath,
    SyntaxToken openBrace,
    IReadOnlyList<RecordFieldPatternSyntax> fields,
    SyntaxToken closeBrace) : MatchPatternSyntax
{
    public override SyntaxKind Kind => SyntaxKind.RecordPattern;
    public IReadOnlyList<SyntaxToken> TypePath { get; } = typePath;
    public string TypeName => string.Join('.', TypePath.Select(segment => segment.Text));
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<RecordFieldPatternSyntax> Fields { get; } = fields;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public override TextSpan Span => TextSpan.FromBounds(TypePath[0].Span.Start, CloseBrace.Span.End);
}
