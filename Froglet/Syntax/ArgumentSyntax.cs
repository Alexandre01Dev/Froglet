using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>A named call argument: <c>name: expression</c> in <c>move(player, 10, dy: -5)</c>.</summary>
/// <remarks>
/// <para>
/// Named arguments are represented as an expression node inside the existing
/// <see cref="CallExpressionSyntax.Arguments"/>, <see cref="GenericConstructionExpressionSyntax.Arguments"/> and
/// <see cref="EmitStatementSyntax.Arguments"/> lists rather than by changing those lists to a new argument type.
/// Every existing consumer (compiler, extension lowering, language server) keeps working unchanged on positional
/// calls, and a positional argument is still a plain <see cref="ExpressionSyntax"/>.
/// </para>
/// <para>
/// A named argument is only meaningful directly in an argument list. The compiler binds it to a parameter at compile
/// time (positional arguments first, then named ones), so no named argument reaches the bytecode.
/// </para>
/// </remarks>
public sealed class NamedArgumentSyntax(
    SyntaxToken nameToken,
    SyntaxToken colonToken,
    ExpressionSyntax expression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.NamedArgument;

    public SyntaxToken NameToken { get; } = nameToken;

    public SyntaxToken ColonToken { get; } = colonToken;

    public ExpressionSyntax Expression { get; } = expression;

    public string Name => Expression is ChildBlockSyntax ? "children" : NameToken.Text;

    public override TextSpan Span => TextSpan.FromBounds(NameToken.Span.Start, Expression.Span.End);
}
