using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>move name</c>: gives up the value a local variable holds, handing it to another worker without a copy
/// (FROGLET_SPEC.md §10.6). Written only where a value crosses to a worker — an argument of <c>Worker.spawn</c>, the
/// value of a <c>WorkerChannel</c>'s <c>send</c> or <c>sendBlocking</c> — and the variable is dead after it until it is
/// assigned again. <c>move</c> is contextual: it is the operator only when a name follows it, so it stays an ordinary
/// identifier everywhere else (<c>fun move(dx)</c>, <c>player.move(1, 2)</c>, <c>for (move in moves)</c>).
/// </summary>
public sealed class MoveExpressionSyntax(SyntaxToken moveKeyword, ExpressionSyntax target) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MoveExpression;

    /// <summary>The contextual <c>move</c> keyword.</summary>
    public SyntaxToken MoveKeyword { get; } = moveKeyword;

    /// <summary>What is given up: a local variable's name, when the program is valid.</summary>
    public ExpressionSyntax Target { get; } = target;

    public override TextSpan Span => TextSpan.FromBounds(MoveKeyword.Span.Start, Target.Span.End);
}
