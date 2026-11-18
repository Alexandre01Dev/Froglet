using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    private bool _allowChildBlocks = true;

    // Statement headers own their following braces, never a call in the header.
    private ExpressionSyntax ParseHeaderExpression()
    {
        bool previous = _allowChildBlocks;
        _allowChildBlocks = false;
        try
        {
            return ParseExpression();
        }
        finally
        {
            _allowChildBlocks = previous;
        }
    }

    private VariableDeclarationSyntax ParseHeaderVariableDeclaration()
    {
        bool previous = _allowChildBlocks;
        _allowChildBlocks = false;
        try
        {
            return ParseVariableDeclaration();
        }
        finally
        {
            _allowChildBlocks = previous;
        }
    }

    private CallExpressionSyntax ParseTrailingChildBlock(CallExpressionSyntax call)
    {
        if (!_allowChildBlocks || Current.Kind != SyntaxKind.OpenBraceToken ||
            call.CloseParenthesisToken.Text.Length == 0 ||
            _source.GetPosition(call.CloseParenthesisToken.Position).Line != _source.GetPosition(Current.Position).Line)
        {
            return call;
        }

        BlockStatementSyntax body = ParseBlockStatement();
        ValidateChildBlock(body);
        // The implicit name is synthetic; the brace supplies a real source span for diagnostics.
        SyntaxToken name = new(SyntaxKind.IdentifierToken, body.OpenBraceToken.Position, body.OpenBraceToken.Text);
        SyntaxToken colon = new(SyntaxKind.ColonToken, body.OpenBraceToken.Position, string.Empty);
        List<ExpressionSyntax> arguments =
            [.. call.Arguments, new NamedArgumentSyntax(name, colon, new ChildBlockSyntax(body))];
        return new CallExpressionSyntax(call.Target, call.OpenParenthesisToken, arguments, call.CloseParenthesisToken);
    }

    private void ValidateChildBlock(BlockStatementSyntax body)
    {
        foreach (StatementSyntax statement in body.Statements)
            ValidateChildStatement(statement);
    }

    private void ValidateChildStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case ExpressionStatementSyntax:
                return;
            case VariableDeclarationSyntax
                {
                    IsReference: false,
                    HasInitializer: true,
                    Keyword.Kind: SyntaxKind.VarKeyword or SyntaxKind.ConstKeyword
                }:
                return;
            case IfStatementSyntax conditional:
                ValidateChildBlock(conditional.ThenStatement);
                if (conditional.ElseStatement is BlockStatementSyntax otherwise)
                    ValidateChildBlock(otherwise);
                else if (conditional.ElseStatement is IfStatementSyntax elseIf)
                    ValidateChildStatement(elseIf);
                return;
            case ForStatementSyntax loop:
                ValidateChildBlock(loop.Body);
                return;
            default:
                Diagnostics.Report(
                    "FLET1110",
                    "A child block permits only expressions, initialized local var/const, if, and for statements.",
                    _source,
                    statement.Span);
                return;
        }
    }
}
