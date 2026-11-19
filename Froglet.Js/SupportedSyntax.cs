using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Js;

internal static class SupportedSyntax
{
    private const long MAX_SAFE_INTEGER = 9007199254740991L;

    public static Diagnostic? Check(SyntaxTree tree)
    {
        CompilationUnitSyntax root = tree.Root;
        if (root.EndOfFileToken.Position != tree.Text.Length)
        {
            // The Froglet lexer uses NUL as EOF. Do not silently drop a suffix.
            return Unsupported(tree, new TextSpan(root.EndOfFileToken.Position, 1), "An embedded NUL");
        }
        if (root.StrictDirective is { } strict)
        {
            return Unsupported(tree, strict.Span, "The strict edition");
        }

        HashSet<FunctionDeclarationSyntax> functions = root.Statements.OfType<FunctionDeclarationSyntax>().ToHashSet();
        HashSet<string> functionNames = functions.Select(function => function.Identifier.Text)
            .ToHashSet(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantsAndSelf())
        {
            switch (node)
            {
                case CompilationUnitSyntax or BlockStatementSyntax or IfStatementSyntax or ExpressionStatementSyntax
                    or ReturnStatementSyntax or ParenthesizedExpressionSyntax:
                case NameExpressionSyntax { IdentifierToken.Kind: SyntaxKind.IdentifierToken }:
                case VariableDeclarationSyntax
                {
                    Keyword.Kind: SyntaxKind.VarKeyword or SyntaxKind.ConstKeyword,
                    Type: null, Initializer: not null, IsReference: false, IsPrivate: false,
                    IsStatic: false, IsReadonly: false
                }:
                case ParameterSyntax { Type: null, IsReference: false, HasDefault: false }:
                case AssignmentExpressionSyntax { OperatorToken.Kind: SyntaxKind.EqualsToken }:
                case UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.MinusToken or SyntaxKind.BangToken }:
                case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.PlusToken or SyntaxKind.MinusToken
                    or SyntaxKind.StarToken or SyntaxKind.SlashToken or SyntaxKind.PercentToken
                    or SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken
                    or SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken
                    or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken
                    or SyntaxKind.AmpersandAmpersandToken or SyntaxKind.PipePipeToken }:
                case FunctionDeclarationSyntax
                    { HasBody: true, ReturnType: null, IsOverride: false, IsStatic: false, IsAbstract: false } function
                    when functions.Contains(function):
                    break;
                case CallExpressionSyntax { Target: NameExpressionSyntax name }
                    when name.IdentifierToken.Text != "Error" &&
                        (name.IdentifierToken.Text == "print" || functionNames.Contains(name.IdentifierToken.Text)):
                    break;
                case CallExpressionSyntax call
                    when call.Target is MemberAccessExpressionSyntax { IsSafe: false } or NameExpressionSyntax:
                    return FletJsCompiler.Error(tree, call.Target.Span, "FLETJS001",
                        "Only statically resolved user functions and standard print may be called.");
                case LiteralExpressionSyntax { Value: long value } literal
                    when value is < -MAX_SAFE_INTEGER or > MAX_SAFE_INTEGER:
                    return FletJsCompiler.Error(tree, literal.Span, "FLETJS003",
                        "Int literal is outside the JavaScript safe integer range (±9007199254740991).");
                case LiteralExpressionSyntax { Value: string text } literal when !IsWellFormedUtf16(text):
                    return Unsupported(tree, literal.Span, "A string containing an unpaired UTF-16 surrogate");
                case LiteralExpressionSyntax { Value: null or bool or long or string }:
                    break;
                case LiteralExpressionSyntax literal:
                    return Unsupported(tree, literal.Span, "A Float or unit literal");
                default:
                    return Unsupported(tree, node.Span, $"Syntax '{node.Kind}' in this form");
            }
        }
        return null;
    }

    public static Diagnostic Unsupported(SyntaxTree tree, TextSpan span, string feature) =>
        FletJsCompiler.Error(tree, span, "FLETJS002", $"{feature} is outside the JavaScript spike subset.");

    private static bool IsWellFormedUtf16(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i]))
            {
                continue;
            }
            if (!char.IsSurrogatePair(text, i))
            {
                return false;
            }
            i++;
        }
        return true;
    }
}
