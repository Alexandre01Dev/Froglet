using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class LexerTests
{
    [Fact]
    public void LexAll_RecognizesTheInitialLanguageSubset()
    {
        SourceText source = SourceText.From("var result = 2 + 3.5 * value;\nprint(result);");
        Lexer lexer = new(source);

        SyntaxKind[] kinds = lexer.LexAll().Select(token => token.Kind).ToArray();

        Assert.Equal(
        [
            SyntaxKind.VarKeyword,
            SyntaxKind.IdentifierToken,
            SyntaxKind.EqualsToken,
            SyntaxKind.NumberToken,
            SyntaxKind.PlusToken,
            SyntaxKind.NumberToken,
            SyntaxKind.StarToken,
            SyntaxKind.IdentifierToken,
            SyntaxKind.SemicolonToken,
            SyntaxKind.NewLineToken,
            SyntaxKind.IdentifierToken,
            SyntaxKind.OpenParenthesisToken,
            SyntaxKind.IdentifierToken,
            SyntaxKind.CloseParenthesisToken,
            SyntaxKind.SemicolonToken,
            SyntaxKind.EndOfFileToken
        ], kinds);
        Assert.Empty(lexer.Diagnostics);
    }

    [Fact]
    public void LexAll_SkipsCommentsAndPreservesLineBreaks()
    {
        SourceText source = SourceText.From("var x = 1; // first\n/* second */ print(x);");
        Lexer lexer = new(source);

        IReadOnlyList<SyntaxToken> tokens = lexer.LexAll();

        Assert.Contains(tokens, token => token.Kind == SyntaxKind.NewLineToken);
        Assert.DoesNotContain(tokens, token => token.Kind == SyntaxKind.BadToken);
        Assert.Empty(lexer.Diagnostics);
    }

    [Fact]
    public void LexAll_ReportsUnexpectedCharactersWithEnglishDiagnostics()
    {
        SourceText source = SourceText.From("var x = @;", "invalid.flet");
        Lexer lexer = new(source);

        lexer.LexAll();

        var diagnostic = Assert.Single(lexer.Diagnostics);
        Assert.Equal("FLET1001", diagnostic.Code);
        Assert.Equal("Unexpected character '@'.", diagnostic.Message);
        Assert.Equal("invalid.flet", diagnostic.FilePath);
        Assert.Equal(1, diagnostic.Position.Line);
        Assert.Equal(9, diagnostic.Position.Column);
    }

    [Fact]
    public void LexAll_RecognizesControlFlowAndLogicalOperators()
    {
        SourceText source = SourceText.From("if (true && value <= 3 || false) { value != 0; }");
        Lexer lexer = new(source);

        SyntaxKind[] kinds = lexer.LexAll().Select(token => token.Kind).ToArray();

        Assert.Contains(SyntaxKind.IfKeyword, kinds);
        Assert.Contains(SyntaxKind.TrueKeyword, kinds);
        Assert.Contains(SyntaxKind.AmpersandAmpersandToken, kinds);
        Assert.Contains(SyntaxKind.LessOrEqualsToken, kinds);
        Assert.Contains(SyntaxKind.PipePipeToken, kinds);
        Assert.Contains(SyntaxKind.FalseKeyword, kinds);
        Assert.Contains(SyntaxKind.OpenBraceToken, kinds);
        Assert.Contains(SyntaxKind.BangEqualsToken, kinds);
        Assert.Contains(SyntaxKind.CloseBraceToken, kinds);
        Assert.Empty(lexer.Diagnostics);
    }

    [Fact]
    public void LexAll_RecognizesRefAndCompoundAssignmentOperators()
    {
        SourceText source = SourceText.From("ref value += 1; value -= 1; value *= 2; value /= 2; value %= 2;");
        Lexer lexer = new(source);

        SyntaxKind[] kinds = lexer.LexAll().Select(token => token.Kind).ToArray();

        Assert.Contains(SyntaxKind.RefKeyword, kinds);
        Assert.Contains(SyntaxKind.PlusEqualsToken, kinds);
        Assert.Contains(SyntaxKind.MinusEqualsToken, kinds);
        Assert.Contains(SyntaxKind.StarEqualsToken, kinds);
        Assert.Contains(SyntaxKind.SlashEqualsToken, kinds);
        Assert.Contains(SyntaxKind.PercentEqualsToken, kinds);
        Assert.Empty(lexer.Diagnostics);
    }
}
