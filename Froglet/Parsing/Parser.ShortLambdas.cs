using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>
/// The short lambda (FROGLET_SPEC.md §10): <c>x =&gt; e</c>, <c>(a, b) =&gt; e</c>, <c>() =&gt; e</c> and
/// <c>(x: Int) =&gt; e</c>. It is the anonymous function <c>fun(x) =&gt; e</c> written without <c>fun</c>, and parses
/// into the same node, with a <c>fun</c> keyword and parentheses of no width where the source has none. An expression
/// never starts with a name or a parenthesised list followed by <c>=&gt;</c> otherwise: match and <c>when platform</c>
/// arms read their patterns without parsing an expression, so their <c>=&gt;</c> is never seen here, and an activated
/// package syntax that starts with a name is tried first.
/// </summary>
internal sealed partial class Parser
{
    /// <summary>Whether the tokens from the current one on are a short lambda's parameters and its <c>=&gt;</c>.</summary>
    private bool IsShortLambdaStart()
    {
        if (Current.Kind == SyntaxKind.IdentifierToken)
            return Peek(1).Kind == SyntaxKind.ArrowToken;
        if (Current.Kind == SyntaxKind.RefKeyword)
            return Peek(1).Kind == SyntaxKind.IdentifierToken && Peek(2).Kind == SyntaxKind.ArrowToken;
        if (Current.Kind != SyntaxKind.OpenParenthesisToken)
            return false;
        int offset = 1;
        if (Peek(offset).Kind == SyntaxKind.CloseParenthesisToken)
            return Peek(offset + 1).Kind == SyntaxKind.ArrowToken;
        while (true)
        {
            if (Peek(offset).Kind == SyntaxKind.RefKeyword)
                offset++;
            if (Peek(offset).Kind != SyntaxKind.IdentifierToken)
                return false;
            offset++;
            if (Peek(offset).Kind == SyntaxKind.ColonToken)
            {
                int typeLength = GetTypeReferenceTokenLength(offset + 1);
                if (typeLength == 0)
                    return false;
                offset += 1 + typeLength;
            }
            if (Peek(offset).Kind == SyntaxKind.CommaToken)
            {
                offset++;
                continue;
            }
            return Peek(offset).Kind == SyntaxKind.CloseParenthesisToken &&
                Peek(offset + 1).Kind == SyntaxKind.ArrowToken;
        }
    }

    private AnonymousFunctionExpressionSyntax ParseShortLambda()
    {
        int start = Current.Position;
        SyntaxToken keyword = new(SyntaxKind.FunKeyword, start, string.Empty);
        SyntaxToken open;
        List<ParameterSyntax> parameters;
        SyntaxToken close;
        if (Current.Kind is SyntaxKind.IdentifierToken or SyntaxKind.RefKeyword)
        {
            open = new SyntaxToken(SyntaxKind.OpenParenthesisToken, start, string.Empty);
            SyntaxToken? refKeyword = Current.Kind == SyntaxKind.RefKeyword ? NextToken() : null;
            SyntaxToken name = NextToken();
            parameters = [new ParameterSyntax(name, refKeyword: refKeyword)];
            close = new SyntaxToken(SyntaxKind.CloseParenthesisToken, name.Span.End, string.Empty);
        }
        else
        {
            open = MatchToken(SyntaxKind.OpenParenthesisToken);
            parameters = ParseParameterList();
            close = MatchToken(SyntaxKind.CloseParenthesisToken);
        }
        SyntaxToken arrow = MatchToken(SyntaxKind.ArrowToken);
        if (IsThinArrowBlock(arrow))
            return new AnonymousFunctionExpressionSyntax(keyword, open, parameters, close, null, null,
                ParseLambdaBlockBody(), arrow, null);
        return new AnonymousFunctionExpressionSyntax(keyword, open, parameters, close, null, null, null, arrow,
            ParseExpression());
    }

    /// <summary>
    /// Whether a lambda's body after <paramref name="arrow"/> is a block: <c>-&gt; {</c> opens one, as a statement's
    /// <c>{</c> does, so a Map literal there is parenthesised. The <c>=&gt;</c> alias keeps its old reading, an
    /// expression, so <c>fun() =&gt; {"a": 1}</c> written before <c>-&gt;</c> existed still returns a Map.
    /// </summary>
    private bool IsThinArrowBlock(SyntaxToken arrow) =>
        arrow.Text == "->" && Current.Kind == SyntaxKind.OpenBraceToken;

    /// <summary>
    /// A lambda's block body, <c>-&gt; { ... }</c>: when its last statement is an expression, that expression is the
    /// lambda's value, read as <c>return</c> of it. An explicit <c>return</c> works as in any function.
    /// </summary>
    private BlockStatementSyntax ParseLambdaBlockBody()
    {
        BlockStatementSyntax block = ParseBlockStatement();
        if (block.Statements.Count == 0 || block.Statements[^1] is not ExpressionStatementSyntax last)
            return block;
        List<StatementSyntax> statements = [.. block.Statements];
        SyntaxToken returnKeyword = new(SyntaxKind.ReturnKeyword, last.Span.Start, string.Empty);
        statements[^1] = new ReturnStatementSyntax(returnKeyword, last.Expression);
        return new BlockStatementSyntax(block.OpenBraceToken, statements, block.CloseBraceToken);
    }
}
