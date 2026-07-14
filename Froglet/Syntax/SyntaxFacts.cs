namespace Froglet.Syntax;

public static class SyntaxFacts
{
    public static SyntaxKind GetKeywordKind(string text) => text switch
    {
        "var" => SyntaxKind.VarKeyword,
        "const" => SyntaxKind.ConstKeyword,
        "ref" => SyntaxKind.RefKeyword,
        "if" => SyntaxKind.IfKeyword,
        "else" => SyntaxKind.ElseKeyword,
        "while" => SyntaxKind.WhileKeyword,
        "for" => SyntaxKind.ForKeyword,
        "in" => SyntaxKind.InKeyword,
        "break" => SyntaxKind.BreakKeyword,
        "continue" => SyntaxKind.ContinueKeyword,
        "fun" => SyntaxKind.FunKeyword,
        "return" => SyntaxKind.ReturnKeyword,
        "on" => SyntaxKind.OnKeyword,
        "import" => SyntaxKind.ImportKeyword,
        "exclude" => SyntaxKind.ExcludeKeyword,
        "export" => SyntaxKind.ExportKeyword,
        "abstract" => SyntaxKind.AbstractKeyword,
        "override" => SyntaxKind.OverrideKeyword,
        "class" => SyntaxKind.ClassKeyword,
        "interface" => SyntaxKind.InterfaceKeyword,
        "extends" => SyntaxKind.ExtendsKeyword,
        "init" => SyntaxKind.InitKeyword,
        "private" => SyntaxKind.PrivateKeyword,
        "readonly" => SyntaxKind.ReadonlyKeyword,
        "this" => SyntaxKind.ThisKeyword,
        "super" => SyntaxKind.SuperKeyword,
        "true" => SyntaxKind.TrueKeyword,
        "false" => SyntaxKind.FalseKeyword,
        "null" => SyntaxKind.NullKeyword,
        _ => SyntaxKind.IdentifierToken
    };

    public static int GetUnaryOperatorPrecedence(SyntaxKind kind) => kind switch
    {
        SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.BangToken => 7,
        _ => 0
    };

    public static int GetBinaryOperatorPrecedence(SyntaxKind kind) => kind switch
    {
        SyntaxKind.StarToken or SyntaxKind.SlashToken or SyntaxKind.PercentToken => 6,
        SyntaxKind.PlusToken or SyntaxKind.MinusToken => 5,
        SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or
            SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken => 4,
        SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken => 3,
        SyntaxKind.AmpersandAmpersandToken => 2,
        SyntaxKind.PipePipeToken => 1,
        _ => 0
    };
}
