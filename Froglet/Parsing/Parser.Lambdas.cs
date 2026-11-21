using Froglet.Syntax;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    private int GetFunctionTypeTokenLength(int offset)
    {
        if (Peek(offset + 1).Kind != SyntaxKind.OpenParenthesisToken)
            return 0;
        int length = 2;
        if (Peek(offset + length).Kind != SyntaxKind.CloseParenthesisToken)
        {
            while (true)
            {
                int argumentLength = GetTypeReferenceTokenLength(offset + length);
                if (argumentLength == 0)
                    return 0;
                length += argumentLength;
                if (Peek(offset + length).Kind != SyntaxKind.CommaToken)
                    break;
                length++;
            }
        }
        if (Peek(offset + length).Kind != SyntaxKind.CloseParenthesisToken ||
            Peek(offset + length + 1).Kind != SyntaxKind.ColonToken)
            return 0;
        length += 2;
        int resultLength = GetTypeReferenceTokenLength(offset + length);
        return resultLength == 0 ? 0 : length + resultLength;
    }

    private TypeReferenceSyntax ParseFunctionTypeReference()
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.FunKeyword);
        SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<TypeReferenceSyntax> parameters = [];
        List<SyntaxToken> commas = [];
        while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
        {
            parameters.Add(ParseTypeReference());
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            commas.Add(NextToken());
        }
        SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
        SyntaxToken colon = MatchToken(SyntaxKind.ColonToken);
        TypeReferenceSyntax returnType = ParseTypeReference();
        return new TypeReferenceSyntax(keyword, typeArguments: parameters, commaTokens: commas,
            functionOpenToken: open, functionCloseToken: close, functionColonToken: colon,
            functionReturnType: returnType);
    }

    private AnonymousFunctionExpressionSyntax ParseAnonymousFunction(SyntaxToken? asyncKeyword = null)
    {
        SyntaxToken keyword = MatchToken(SyntaxKind.FunKeyword);
        SyntaxToken open = MatchToken(SyntaxKind.OpenParenthesisToken);
        List<ParameterSyntax> parameters = [];
        while (Current.Kind is not SyntaxKind.CloseParenthesisToken and not SyntaxKind.EndOfFileToken)
        {
            parameters.Add(ParseParameter());
            if (Current.Kind != SyntaxKind.CommaToken)
                break;
            NextToken();
        }
        SyntaxToken close = MatchToken(SyntaxKind.CloseParenthesisToken);
        SyntaxToken? colon = null;
        TypeReferenceSyntax? returnType = null;
        if (Current.Kind == SyntaxKind.ColonToken)
        {
            colon = NextToken();
            returnType = ParseTypeReference();
        }
        if (Current.Kind == SyntaxKind.ArrowToken)
        {
            SyntaxToken arrow = NextToken();
            return new AnonymousFunctionExpressionSyntax(keyword, open, parameters, close, colon, returnType,
                null, arrow, ParseExpression(), asyncKeyword);
        }
        BlockStatementSyntax body = ParseBlockStatement();
        return new AnonymousFunctionExpressionSyntax(keyword, open, parameters, close, colon, returnType,
            body, null, null, asyncKeyword);
    }
}
