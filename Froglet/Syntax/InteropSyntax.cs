using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>interop python</c>: the file's header saying it reaches another language (Docs/froglet/interop.md). Only such a
/// file may <c>import python "…"</c>, and only when the project embeds that language's runtime (<c>interop python</c>
/// in project.pad). Written before any other statement of the file; <c>interop</c> is a word only there.
/// </summary>
public sealed class InteropDirectiveSyntax(SyntaxToken interopWord, SyntaxToken language) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.InteropDirective;

    public SyntaxToken InteropWord { get; } = interopWord;

    public SyntaxToken Language { get; } = language;

    public override TextSpan Span => TextSpan.FromBounds(InteropWord.Span.Start, Language.Span.End);
}

/// <summary>
/// <c>import python "numpy.linalg" as linalg</c>: a module of another language, bound to a name of the file like an
/// aliased <c>include</c>. Without <c>as</c>, the name is the module's last segment (<c>linalg</c>).
/// </summary>
public sealed class ForeignImportDeclarationSyntax(
    SyntaxToken importKeyword,
    SyntaxToken language,
    SyntaxToken moduleLiteral,
    SyntaxToken? asKeyword,
    SyntaxToken? alias) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ForeignImportDeclaration;

    public SyntaxToken ImportKeyword { get; } = importKeyword;

    /// <summary>The language: <c>python</c>.</summary>
    public SyntaxToken Language { get; } = language;

    /// <summary>The string literal naming the module in its own language.</summary>
    public SyntaxToken ModuleLiteral { get; } = moduleLiteral;

    public SyntaxToken? AsKeyword { get; } = asKeyword;

    public SyntaxToken? Alias { get; } = alias;

    /// <summary>The module's name in its own language (<c>numpy.linalg</c>).</summary>
    public string ModuleName => ModuleLiteral.Value as string ?? string.Empty;

    /// <summary>The name the file uses: the alias, or the module's last segment.</summary>
    public string LocalName => Alias?.Text ?? ModuleName[(ModuleName.LastIndexOf('.') + 1)..];

    public override TextSpan Span => TextSpan.FromBounds(ImportKeyword.Span.Start, (Alias ?? ModuleLiteral).Span.End);
}
