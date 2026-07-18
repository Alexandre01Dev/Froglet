using Froglet.Extensions;
using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>A captured class body inside an extension pattern: brace tokens plus member statements.</summary>
public sealed record ExtensionClassBodyCapture(
    SyntaxToken OpenBraceToken,
    IReadOnlyList<StatementSyntax> Members,
    SyntaxToken CloseBraceToken)
{
    public TextSpan Span => TextSpan.FromBounds(OpenBraceToken.Span.Start, CloseBraceToken.Span.End);
}

/// <summary>One typed capture produced while parsing a JSON-declared syntax extension.</summary>
public sealed record FletSyntaxCapture(
    string Name,
    FletPatternElementKind Kind,
    object? Value,
    TextSpan Span);

/// <summary>
/// The intermediate node produced when an activated JSON-declared syntax extension is parsed.
/// It records the owning feature, the syntax id, the pattern's typed captures, and the complete
/// source span. These nodes exist only between parsing and the extension lowering pass; they must
/// never reach the type checker, the bytecode compiler, the VM, the IL backend, or the AOT backend.
/// </summary>
public sealed class ExtensionDeclarationSyntax(
    FletSyntaxExtension definition,
    string featureName,
    SyntaxToken keywordToken,
    IReadOnlyList<FletSyntaxCapture> captures,
    TextSpan fullSpan) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExtensionDeclaration;

    /// <summary>The JSON syntax definition that parsed this node, including its lowering.</summary>
    public FletSyntaxExtension Definition { get; } = definition;

    /// <summary>The qualified name of the manifest feature that owns the syntax.</summary>
    public string FeatureName { get; } = featureName;

    public SyntaxToken KeywordToken { get; } = keywordToken;

    public IReadOnlyList<FletSyntaxCapture> Captures { get; } = captures;

    public override TextSpan Span { get; } = fullSpan;

    public FletSyntaxCapture? FindCapture(string name) =>
        Captures.FirstOrDefault(capture => string.Equals(capture.Name, name, StringComparison.Ordinal));
}

/// <summary>
/// The intermediate expression node produced by an expression-head syntax extension. Like its
/// declaration counterpart it never survives the extension lowering pass.
/// </summary>
public sealed class ExtensionExpressionSyntax(
    FletSyntaxExtension definition,
    string featureName,
    SyntaxToken keywordToken,
    IReadOnlyList<FletSyntaxCapture> captures,
    TextSpan fullSpan) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExtensionDeclaration;

    public FletSyntaxExtension Definition { get; } = definition;

    public string FeatureName { get; } = featureName;

    public SyntaxToken KeywordToken { get; } = keywordToken;

    public IReadOnlyList<FletSyntaxCapture> Captures { get; } = captures;

    public override TextSpan Span { get; } = fullSpan;

    public FletSyntaxCapture? FindCapture(string name) =>
        Captures.FirstOrDefault(capture => string.Equals(capture.Name, name, StringComparison.Ordinal));
}

/// <summary>One named annotation argument such as <c>Lazy = true</c>.</summary>
public sealed record AnnotationArgumentSyntax(
    SyntaxToken NameToken,
    SyntaxToken EqualsToken,
    ExpressionSyntax Value)
{
    public TextSpan Span => TextSpan.FromBounds(NameToken.Span.Start, Value.Span.End);
}

/// <summary>
/// A generic <c>@Name(arguments)</c> annotation statement. The base grammar owns the shape; the
/// annotation's meaning, targets, arguments, and behavior come exclusively from active JSON
/// manifests. The extension lowering pass binds each annotation to the following declaration,
/// validates it, records normalized metadata, and removes the node from the tree.
/// </summary>
public sealed class AnnotationStatementSyntax(
    SyntaxToken atToken,
    IReadOnlyList<SyntaxToken> pathSegments,
    SyntaxToken? openParenthesisToken,
    IReadOnlyList<AnnotationArgumentSyntax> arguments,
    SyntaxToken? closeParenthesisToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.AnnotationStatement;

    public SyntaxToken AtToken { get; } = atToken;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public SyntaxToken? OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<AnnotationArgumentSyntax> Arguments { get; } = arguments;

    public SyntaxToken? CloseParenthesisToken { get; } = closeParenthesisToken;

    public string QualifiedName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public override TextSpan Span => TextSpan.FromBounds(
        AtToken.Span.Start,
        CloseParenthesisToken?.Span.End ??
        (PathSegments.Count == 0 ? AtToken.Span.End : PathSegments[^1].Span.End));
}
