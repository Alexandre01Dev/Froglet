using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// One arm of <c>when platform</c> (FROGLET_SPEC.md §15.4.6): platform names separated by commas, or <c>_</c>, then
/// <c>=&gt;</c> and a block or an expression. Exactly one of <see cref="Value"/> and <see cref="Body"/> is present.
/// </summary>
public sealed class WhenPlatformArmSyntax(
    IReadOnlyList<SyntaxToken> names,
    SyntaxToken? wildcard,
    SyntaxToken arrow,
    ExpressionSyntax? value,
    BlockStatementSyntax? body) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.WhenPlatformArm;

    /// <summary>The platform names of the arm; empty for <c>_</c>.</summary>
    public IReadOnlyList<SyntaxToken> Names { get; } = names;

    /// <summary>The <c>_</c> of the arm that covers every platform no other arm names.</summary>
    public SyntaxToken? Wildcard { get; } = wildcard;

    public SyntaxToken Arrow { get; } = arrow;

    public ExpressionSyntax? Value { get; } = value;

    public BlockStatementSyntax? Body { get; } = body;

    /// <summary>What the arm runs or gives: its block, or its expression.</summary>
    public SyntaxNode Result => (SyntaxNode?)Body ?? Value!;

    public override TextSpan Span => TextSpan.FromBounds(
        Wildcard?.Span.Start ?? (Names.Count > 0 ? Names[0].Span.Start : Arrow.Span.Start),
        Result.Span.End);
}

/// <summary>
/// <c>when platform { ios =&gt; … }</c> (FROGLET_SPEC.md §15.4.6): resolved when compiling, by platform selection,
/// which replaces it with the arm covering the platform. No later pass sees it.
/// </summary>
/// <example>
/// <code>
/// var kernel = when platform {
///     apple => "XNU"             // macos, ios: apple is more precise than unix
///     linux, android => "Linux"
///     windows => "NT"
/// }
/// // compiled for android, the program holds only: var kernel = "Linux"
/// </code>
/// </example>
public interface IWhenPlatformSyntax
{
    SyntaxToken WhenToken { get; }

    /// <summary>The word after <c>when</c>: <c>platform</c>, or <c>target</c> (§15.4.16), whose arms name targets.</summary>
    SyntaxToken PlatformToken { get; }

    /// <summary>Whether the arms name targets (<c>when target</c>) rather than platforms.</summary>
    bool IsTarget => PlatformToken.Text == "target";

    SyntaxToken OpenBrace { get; }

    IReadOnlyList<WhenPlatformArmSyntax> Arms { get; }

    SyntaxToken CloseBrace { get; }

    /// <summary>Whether the construct is a value (its arms are expressions of one type) rather than a statement.</summary>
    bool IsValue { get; }

    TextSpan Span { get; }
}

/// <summary><c>when platform</c> at the start of a statement: its arms are blocks or expressions.</summary>
public sealed class WhenPlatformStatementSyntax(
    SyntaxToken whenToken,
    SyntaxToken platformToken,
    SyntaxToken openBrace,
    IReadOnlyList<WhenPlatformArmSyntax> arms,
    SyntaxToken closeBrace) : StatementSyntax, IWhenPlatformSyntax
{
    public override SyntaxKind Kind => SyntaxKind.WhenPlatformStatement;
    public SyntaxToken WhenToken { get; } = whenToken;
    public SyntaxToken PlatformToken { get; } = platformToken;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<WhenPlatformArmSyntax> Arms { get; } = arms;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public bool IsValue => false;
    public override TextSpan Span => TextSpan.FromBounds(WhenToken.Span.Start, CloseBrace.Span.End);
}

/// <summary><c>when platform</c> as a value: every arm is an expression, and the arms have one type.</summary>
public sealed class WhenPlatformExpressionSyntax(
    SyntaxToken whenToken,
    SyntaxToken platformToken,
    SyntaxToken openBrace,
    IReadOnlyList<WhenPlatformArmSyntax> arms,
    SyntaxToken closeBrace) : ExpressionSyntax, IWhenPlatformSyntax
{
    public override SyntaxKind Kind => SyntaxKind.WhenPlatformExpression;
    public SyntaxToken WhenToken { get; } = whenToken;
    public SyntaxToken PlatformToken { get; } = platformToken;
    public SyntaxToken OpenBrace { get; } = openBrace;
    public IReadOnlyList<WhenPlatformArmSyntax> Arms { get; } = arms;
    public SyntaxToken CloseBrace { get; } = closeBrace;
    public bool IsValue => true;
    public override TextSpan Span => TextSpan.FromBounds(WhenToken.Span.Start, CloseBrace.Span.End);
}
