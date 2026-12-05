using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>extern "sqlite3" { handle ...; const ...; fun ...; }</c>: declarations of one native library written once
/// (FROGLET_SPEC.md §14.6.1). At module scope the parser replaces the block by its members — each <c>fun</c> an
/// ordinary extern function, as if <c>extern "sqlite3"</c> were written before it — so this node reaches the
/// compiler only where an extern is refused anyway: inside a function or a block (FLET1854).
/// </summary>
public sealed class ExternBlockSyntax(
    SyntaxToken externKeyword,
    SyntaxToken library,
    SyntaxToken openBraceToken,
    IReadOnlyList<StatementSyntax> members,
    SyntaxToken closeBraceToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExternBlock;

    /// <summary>The contextual <c>extern</c> keyword.</summary>
    public SyntaxToken ExternKeyword { get; } = externKeyword;

    /// <summary>The string literal naming the native library every member binds.</summary>
    public SyntaxToken Library { get; } = library;

    public SyntaxToken OpenBraceToken { get; } = openBraceToken;

    /// <summary>
    /// The members: <see cref="FunctionDeclarationSyntax"/> (an extern whose <c>ExternLibrary</c> is
    /// <see cref="Library"/>), <see cref="ExternHandleDeclarationSyntax"/> and
    /// <see cref="ExternConstantDeclarationSyntax"/>, each possibly inside an <see cref="ExportDeclarationSyntax"/>.
    /// </summary>
    public IReadOnlyList<StatementSyntax> Members { get; } = members;

    public SyntaxToken CloseBraceToken { get; } = closeBraceToken;

    /// <summary>The decoded library name.</summary>
    public string? LibraryName => Library.Value as string;

    public override TextSpan Span => TextSpan.FromBounds(ExternKeyword.Span.Start, CloseBraceToken.Span.End);
}

/// <summary>
/// <c>handle Database close sqlite3_close_v2</c>, inside an extern block: an opaque handle type the compiler makes a
/// <c>Disposable</c> class, whose <c>dispose()</c> passes the pointer to the release function once and forgets it.
/// The handle is usable as an extern parameter, a <c>ref</c> out-parameter and a result of the same module's
/// extern blocks (FROGLET_SPEC.md §14.6.2, "Handles").
/// </summary>
public sealed class ExternHandleDeclarationSyntax(
    SyntaxToken handleKeyword,
    SyntaxToken identifier,
    SyntaxToken closeKeyword,
    SyntaxToken closeSymbol,
    SyntaxToken library) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExternHandleDeclaration;

    /// <summary>The contextual <c>handle</c> keyword.</summary>
    public SyntaxToken HandleKeyword { get; } = handleKeyword;

    /// <summary>The handle type's name.</summary>
    public SyntaxToken Identifier { get; } = identifier;

    /// <summary>The contextual <c>close</c> keyword.</summary>
    public SyntaxToken CloseKeyword { get; } = closeKeyword;

    /// <summary>The C symbol of the release function, <c>void release(T *)</c>.</summary>
    public SyntaxToken CloseSymbol { get; } = closeSymbol;

    /// <summary>The enclosing block's library literal; its span is the block's header.</summary>
    public SyntaxToken Library { get; } = library;

    /// <summary>The decoded library name.</summary>
    public string? LibraryName => Library.Value as string;

    public override TextSpan Span => TextSpan.FromBounds(HandleKeyword.Span.Start, CloseSymbol.Span.End);
}

/// <summary>
/// <c>const SQLITE_ROW: Int32 = 100</c> or <c>const SQLITE_TRANSIENT: Pointer = -1</c>, inside an extern block: a named
/// constant of the library, a literal the compiler writes at every use. A <c>Pointer</c> constant is the one way to
/// name a sentinel address (C's <c>((void *)-1)</c>): an integer literal other than 0, declared next to the functions
/// that take it, never computed.
/// </summary>
public sealed class ExternConstantDeclarationSyntax(
    SyntaxToken constKeyword,
    SyntaxToken identifier,
    SyntaxToken colonToken,
    TypeReferenceSyntax type,
    SyntaxToken equalsToken,
    ExpressionSyntax value,
    SyntaxToken library) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExternConstantDeclaration;

    public SyntaxToken ConstKeyword { get; } = constKeyword;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken ColonToken { get; } = colonToken;

    public TypeReferenceSyntax Type { get; } = type;

    public SyntaxToken EqualsToken { get; } = equalsToken;

    public ExpressionSyntax Value { get; } = value;

    /// <summary>The enclosing block's library literal; its span is the block's header.</summary>
    public SyntaxToken Library { get; } = library;

    public override TextSpan Span => TextSpan.FromBounds(ConstKeyword.Span.Start, Value.Span.End);
}
