using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>
/// Builds standard Froglet syntax nodes for lowering templates and handlers. Every fabricated
/// token is anchored at one origin position, so diagnostics raised against generated code point
/// back to the external syntax that produced it. The factory can only build ordinary Froglet
/// nodes: handlers cannot emit bytecode, IL, or parser rules through it.
/// </summary>
public sealed class FletSyntaxFactory(int originPosition)
{
    public int OriginPosition { get; } = originPosition;

    public SyntaxToken Token(SyntaxKind kind, string text, object? value = null) =>
        new(kind, OriginPosition, text, value);

    public SyntaxToken Identifier(string text) => Token(SyntaxKind.IdentifierToken, text);

    public SyntaxToken Keyword(SyntaxKind kind, string text) => Token(kind, text);

    public TypeReferenceSyntax Type(string name, bool nullable = false) => new(
        Identifier(name),
        questionToken: nullable ? Token(SyntaxKind.QuestionToken, "?") : null);

    public NameExpressionSyntax Name(string text) => new(Identifier(text));

    public LiteralExpressionSyntax IntLiteral(long value) =>
        new(Token(SyntaxKind.NumberToken, value.ToString(), value));

    public LiteralExpressionSyntax StringLiteral(string value) =>
        new(Token(SyntaxKind.StringToken, $"\"{value}\"", value));

    public MemberAccessExpressionSyntax Member(ExpressionSyntax receiver, string memberName) =>
        new(receiver, Token(SyntaxKind.DotToken, "."), Identifier(memberName));

    public CallExpressionSyntax Call(ExpressionSyntax target, params ExpressionSyntax[] arguments) => new(
        target,
        Token(SyntaxKind.OpenParenthesisToken, "("),
        arguments,
        Token(SyntaxKind.CloseParenthesisToken, ")"));

    public BinaryExpressionSyntax Binary(ExpressionSyntax left, SyntaxKind operatorKind, ExpressionSyntax right) =>
        new(left, Token(operatorKind, OperatorText(operatorKind)), right);

    public IsExpressionSyntax Is(ExpressionSyntax expression, string typeName, string? binding = null) => new(
        expression,
        Keyword(SyntaxKind.IsKeyword, "is"),
        Type(typeName),
        binding is null ? null : Identifier(binding));

    public BlockStatementSyntax Block(params StatementSyntax[] statements) => new(
        Token(SyntaxKind.OpenBraceToken, "{"),
        statements,
        Token(SyntaxKind.CloseBraceToken, "}"));

    public ReturnStatementSyntax Return(ExpressionSyntax? expression) =>
        new(Keyword(SyntaxKind.ReturnKeyword, "return"), expression);

    public VariableDeclarationSyntax Field(
        string typeName,
        string name,
        bool nullable = false,
        bool isStatic = false,
        bool isPrivate = false,
        ExpressionSyntax? initializer = null) => new(
        keyword: null,
        Identifier(name),
        colonToken: null,
        Type(typeName, nullable),
        initializer is null ? null : Token(SyntaxKind.EqualsToken, "="),
        initializer,
        privateKeyword: isPrivate ? Keyword(SyntaxKind.PrivateKeyword, "private") : null,
        staticKeyword: isStatic ? Keyword(SyntaxKind.StaticKeyword, "static") : null);

    public VariableDeclarationSyntax Local(string typeName, string name, ExpressionSyntax initializer,
        bool nullable = false) => new(
        keyword: null,
        Identifier(name),
        colonToken: null,
        Type(typeName, nullable),
        Token(SyntaxKind.EqualsToken, "="),
        initializer);

    public FunctionDeclarationSyntax Method(
        string name,
        IReadOnlyList<ParameterSyntax> parameters,
        string? returnTypeName,
        BlockStatementSyntax body,
        bool isStatic = false) => new(
        overrideKeyword: null,
        abstractKeyword: null,
        isStatic ? Keyword(SyntaxKind.StaticKeyword, "static") : null,
        Keyword(SyntaxKind.FunKeyword, "fun"),
        Identifier(name),
        Token(SyntaxKind.OpenParenthesisToken, "("),
        parameters,
        Token(SyntaxKind.CloseParenthesisToken, ")"),
        returnTypeName is null ? null : Token(SyntaxKind.ColonToken, ":"),
        returnTypeName is null ? null : Type(returnTypeName),
        body);

    public ParameterSyntax Parameter(string name, string typeName) => new(
        Identifier(name),
        Token(SyntaxKind.ColonToken, ":"),
        Type(typeName));

    public IfStatementSyntax If(ExpressionSyntax condition, BlockStatementSyntax then) =>
        new(Keyword(SyntaxKind.IfKeyword, "if"), condition, then, null, null);

    public ExpressionStatementSyntax Statement(ExpressionSyntax expression) => new(expression);

    public MemberAssignmentExpressionSyntax AssignMember(
        ExpressionSyntax receiver,
        string memberName,
        ExpressionSyntax value) => new(
        Member(receiver, memberName),
        Token(SyntaxKind.EqualsToken, "="),
        value);

    private static string OperatorText(SyntaxKind kind) => kind switch
    {
        SyntaxKind.PlusToken => "+",
        SyntaxKind.MinusToken => "-",
        SyntaxKind.StarToken => "*",
        SyntaxKind.SlashToken => "/",
        SyntaxKind.PercentToken => "%",
        SyntaxKind.EqualsEqualsToken => "==",
        SyntaxKind.BangEqualsToken => "!=",
        SyntaxKind.LessToken => "<",
        SyntaxKind.LessOrEqualsToken => "<=",
        SyntaxKind.GreaterToken => ">",
        SyntaxKind.GreaterOrEqualsToken => ">=",
        SyntaxKind.AmpersandAmpersandToken => "&&",
        SyntaxKind.PipePipeToken => "||",
        SyntaxKind.QuestionQuestionToken => "??",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported operator token.")
    };
}
