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
        "is" => SyntaxKind.IsKeyword,
        "break" => SyntaxKind.BreakKeyword,
        "continue" => SyntaxKind.ContinueKeyword,
        "defer" => SyntaxKind.DeferKeyword,
        "using" => SyntaxKind.UsingKeyword,
        "try" => SyntaxKind.TryKeyword,
        "catch" => SyntaxKind.CatchKeyword,
        "finally" => SyntaxKind.FinallyKeyword,
        "throw" => SyntaxKind.ThrowKeyword,
        "fun" => SyntaxKind.FunKeyword,
        "return" => SyntaxKind.ReturnKeyword,
        "on" => SyntaxKind.OnKeyword,
        "event" => SyntaxKind.EventKeyword,
        "emit" => SyntaxKind.EmitKeyword,
        "import" => SyntaxKind.ImportKeyword,
        "include" => SyntaxKind.IncludeKeyword,
        "use" => SyntaxKind.UseKeyword,
        "as" => SyntaxKind.AsKeyword,
        "exclude" => SyntaxKind.ExcludeKeyword,
        "export" => SyntaxKind.ExportKeyword,
        "abstract" => SyntaxKind.AbstractKeyword,
        "static" => SyntaxKind.StaticKeyword,
        "override" => SyntaxKind.OverrideKeyword,
        "class" => SyntaxKind.ClassKeyword,
        "struct" => SyntaxKind.StructKeyword,
        "interface" => SyntaxKind.InterfaceKeyword,
        "enum" => SyntaxKind.EnumKeyword,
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

    /// <summary>
    /// The precedence of <c>as</c> and <c>as?</c>: above every binary operator, at the level of a prefix operator,
    /// so a prefix operator's operand stops before <c>as</c> and the cast applies to the whole prefix expression.
    /// </summary>
    public const int CastPrecedence = 7;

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
        SyntaxKind.QuestionQuestionToken => 1,
        _ => 0
    };
}
