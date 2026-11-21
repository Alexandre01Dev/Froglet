using Froglet.Syntax;

namespace Froglet.Parsing;

// `async` and `await` (A8). Both were reserved words that the lexer still reads as identifiers, and both stay
// contextual, as `match`, `record` and `extern` are, so a program that used either as a name keeps compiling
// wherever the new reading cannot apply.
internal sealed partial class Parser
{
    private const string AwaitWord = "await";
    private const string AsyncWord = "async";

    /// <summary>
    /// <c>await</c> is the operator when the token after it, on the same line, can only begin an operand: a name, a
    /// literal, <c>(</c>, <c>[</c>, <c>fun</c>, <c>if</c> or another <c>await</c>. Followed by anything else — an
    /// operator, <c>=</c>, <c>.</c>, <c>)</c>, a line break — it is still an ordinary name.
    /// </summary>
    private bool IsAwaitExpressionStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == AwaitWord && CanBeginAwaitOperand(Peek(1).Kind);

    private static bool CanBeginAwaitOperand(SyntaxKind kind) => kind is
        SyntaxKind.IdentifierToken or SyntaxKind.ThisKeyword or SyntaxKind.SuperKeyword or
        SyntaxKind.NumberToken or SyntaxKind.UnitNumberToken or SyntaxKind.StringToken or
        SyntaxKind.InterpolatedStringToken or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or
        SyntaxKind.NullKeyword or SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBracketToken or
        SyntaxKind.FunKeyword or SyntaxKind.IfKeyword;

    /// <summary>
    /// Parses <c>await operand</c>. The operand is a postfix expression stopped before a trailing <c>?</c>, which
    /// the caller then applies to the awaited value: <c>await load()?</c> is <c>(await load())?</c>, the only
    /// reading that type-checks, since a Future is not a Result.
    /// </summary>
    private AwaitExpressionSyntax ParseAwaitExpression()
    {
        SyntaxToken awaitKeyword = NextToken();
        ExpressionSyntax operand = IsAwaitExpressionStart()
            ? ParseAwaitExpression()
            : ParsePostfixExpression(stopBeforePropagation: true);
        return new AwaitExpressionSyntax(awaitKeyword, operand);
    }

    /// <summary><c>for await (</c>: the loop awaits each item of an asynchronous source.</summary>
    private bool IsForAwaitStart() =>
        Current.Kind == SyntaxKind.IdentifierToken && Current.Text == AwaitWord &&
        Peek(1).Kind == SyntaxKind.OpenParenthesisToken;

    /// <summary>Whether the token at <paramref name="offset"/> is the contextual word <c>async</c>.</summary>
    private bool IsAsyncModifier(int offset) =>
        Peek(offset).Kind == SyntaxKind.IdentifierToken && Peek(offset).Text == AsyncWord;

    /// <summary>
    /// <c>async</c> starts a function declaration when <c>fun name</c> follows it, possibly after the other
    /// modifiers (<c>async static fun</c>, <c>override async fun</c> is handled by the modifier loop itself).
    /// </summary>
    private bool IsAsyncFunctionDeclarationStart()
    {
        if (!IsAsyncModifier(0))
            return false;
        int offset = 1;
        while (Peek(offset).Kind is SyntaxKind.OverrideKeyword or SyntaxKind.AbstractKeyword or
               SyntaxKind.StaticKeyword)
        {
            offset++;
        }

        return Peek(offset).Kind == SyntaxKind.FunKeyword && Peek(offset + 1).Kind == SyntaxKind.IdentifierToken;
    }

    /// <summary><c>async fun(...)</c> in an expression: an anonymous function declared async.</summary>
    private bool IsAsyncLambdaStart() =>
        IsAsyncModifier(0) && Peek(1).Kind == SyntaxKind.FunKeyword &&
        Peek(2).Kind == SyntaxKind.OpenParenthesisToken;
}
