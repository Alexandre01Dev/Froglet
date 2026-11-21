using Froglet.Text;

namespace Froglet.Syntax;

/// <summary>
/// <c>await operand</c>: suspends the enclosing async function until the <c>Future&lt;T&gt;</c> operand completes,
/// then yields its <c>T</c> or throws its error. A postfix <c>?</c> written after the operand applies to the awaited
/// value, so <c>await load()?</c> reads as <c>(await load())?</c>.
/// </summary>
public sealed class AwaitExpressionSyntax(SyntaxToken awaitKeyword, ExpressionSyntax operand) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.AwaitExpression;

    /// <summary>The contextual <c>await</c> keyword.</summary>
    public SyntaxToken AwaitKeyword { get; } = awaitKeyword;

    /// <summary>The Future being awaited.</summary>
    public ExpressionSyntax Operand { get; } = operand;

    public override TextSpan Span => TextSpan.FromBounds(AwaitKeyword.Span.Start, Operand.Span.End);
}

/// <summary>
/// Marks a compiler-built node whose compilation creates a closure, so the enclosing function reserves fresh
/// captured cells the way it does for a lambda written in source.
/// </summary>
internal interface IFletClosureCreatingSyntax;

/// <summary>
/// Completes the Future held by <see cref="Future"/> with <see cref="Result"/>: the body of the completer that
/// <c>Future.from</c> hands its executor. Built by the compiler, never parsed.
/// </summary>
internal sealed class FutureCompletionStatementSyntax(SyntaxToken future, ExpressionSyntax result, TextSpan span)
    : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;

    public SyntaxToken Future { get; } = future;

    public ExpressionSyntax Result { get; } = result;

    public override TextSpan Span { get; } = span;
}
