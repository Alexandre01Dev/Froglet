using Froglet.Syntax;

namespace Froglet.Parsing;

// `move name` (FROGLET_SPEC.md §10.6). `move` is a contextual word, as `await` is: the operator only when a name (or
// `this`, to report it) follows, so `fun move(dx)`, `player.move(1, 2)` and `for (move in moves)` keep their meaning.
internal sealed partial class Parser
{
    private const string MoveWord = "move";

    private bool IsMoveExpressionStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == MoveWord &&
        Peek(1).Kind is SyntaxKind.IdentifierToken or SyntaxKind.ThisKeyword;

    /// <summary>Parses <c>move operand</c>; the checker requires the operand to be a local variable.</summary>
    private MoveExpressionSyntax ParseMoveExpression()
    {
        SyntaxToken moveKeyword = NextToken();
        return new MoveExpressionSyntax(moveKeyword, ParsePostfixExpression());
    }
}
