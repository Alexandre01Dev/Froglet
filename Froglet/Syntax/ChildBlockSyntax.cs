using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>A trailing call block whose expression statements contribute children.</summary>
public sealed class ChildBlockSyntax(BlockStatementSyntax body) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ChildBlock;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => Body.Span;
}
