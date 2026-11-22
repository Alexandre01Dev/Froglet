using System.Globalization;
using System.Text;
using System.Text.Json;

using Froglet.Bytecode;
using Froglet.Syntax;

namespace Froglet.Js;

internal sealed class SyntaxEmitter(BoundCalls calls)
{
    private readonly StringBuilder _output = new();
    private readonly Dictionary<string, string> _functions = new(StringComparer.Ordinal);

    /// <summary>The bytecode name of each declared function, which overloads make different from its source name.</summary>
    private readonly Dictionary<FunctionDeclarationSyntax, string> _declarations = [];
    private int _bindingId;
    private int _indent;

    public string Emit(CompilationUnitSyntax root)
    {
        Scope globals = new();
        FunctionDeclarationSyntax[] functions = root.Statements.OfType<FunctionDeclarationSyntax>().ToArray();
        foreach (FunctionDeclarationSyntax function in functions)
        {
            // Keyed by the bytecode name a call is bound to. A name declared once keeps it; an overload set
            // (only by arity here, every parameter being untyped) is named by its parameter types, as in the
            // compiler, and its JavaScript binding carries the same readable suffix: area(Any) is area_any.
            string name = function.Identifier.Text;
            bool overloaded = functions.Count(other => other.Identifier.Text == name) > 1;
            string bytecodeName = overloaded
                ? $"{name}({string.Join(",", function.Parameters.Select(_ => "Any"))})"
                : name;
            _functions.Add(bytecodeName, NewBinding(FletOverloadNames.ReadableIdentifier(bytecodeName)));
            _declarations.Add(function, bytecodeName);
        }

        Line("export function run(write) {");
        _indent++;
        Line("const $rt = createRuntime(write);");

        // The VM allocates null global slots before executing the entry script. A forward-called
        // function may see one before its initializer, even for Froglet const. The VM compiler
        // already enforces const write rules; do not introduce a JS temporal dead zone here.
        foreach (VariableDeclarationSyntax variable in root.Statements.OfType<VariableDeclarationSyntax>())
        {
            string binding = NewBinding(variable.Identifier.Text);
            globals.Add(variable.Identifier.Text, binding);
            Line($"let {binding} = null;");
        }

        foreach (FunctionDeclarationSyntax function in functions)
        {
            EmitFunction(function, globals);
        }

        // Unlike function bodies, the entry script's name resolution is declaration-ordered.
        Scope entry = new();
        foreach (StatementSyntax statement in root.Statements)
        {
            if (statement is VariableDeclarationSyntax variable)
            {
                string name = variable.Identifier.Text;
                string binding = globals.Resolve(name);
                Line($"{binding} = {Expression(variable.Initializer!, entry)};");
                entry.Add(name, binding);
            }
            else if (statement is not FunctionDeclarationSyntax)
            {
                EmitStatement(statement, entry);
            }
        }
        _indent--;
        Line("}");
        return _output.ToString();
    }

    private void EmitFunction(FunctionDeclarationSyntax function, Scope globals)
    {
        Scope parameters = new(globals);
        string[] names = function.Parameters.Select(parameter => Declare(parameter.Identifier, parameters)).ToArray();
        string binding = _functions[_declarations[function]];
        Line($"function {binding}({string.Join(", ", names)}) {{");
        _indent++;
        EmitBlockContents(function.Body!, parameters);
        if (function.Body!.Statements.LastOrDefault() is not ReturnStatementSyntax)
        {
            Line("return null;");
        }
        _indent--;
        Line("}");
    }

    private void EmitBlockContents(BlockStatementSyntax block, Scope parent)
    {
        Scope scope = new(parent);
        foreach (StatementSyntax statement in block.Statements)
        {
            EmitStatement(statement, scope);
        }
    }

    private void EmitStatement(StatementSyntax statement, Scope scope)
    {
        switch (statement)
        {
            case VariableDeclarationSyntax variable:
                string initializer = Expression(variable.Initializer!, scope);
                string binding = Declare(variable.Identifier, scope);
                string keyword = variable.Keyword!.Kind == SyntaxKind.ConstKeyword ? "const" : "let";
                Line($"{keyword} {binding} = {initializer};");
                break;
            case ExpressionStatementSyntax expression:
                Line($"{Expression(expression.Expression, scope)};");
                break;
            case ReturnStatementSyntax { Expression: null }:
                Line("return null;");
                break;
            case ReturnStatementSyntax returnStatement:
                Line($"return {Expression(returnStatement.Expression!, scope)};");
                break;
            case BlockStatementSyntax block:
                Line("{");
                _indent++;
                EmitBlockContents(block, scope);
                _indent--;
                Line("}");
                break;
            case IfStatementSyntax conditional:
                EmitIf(conditional, scope);
                break;
            default:
                throw new InvalidOperationException($"Unexpected statement after subset validation: {statement.Kind}.");
        }
    }

    private void EmitIf(IfStatementSyntax conditional, Scope scope, string prefix = "")
    {
        Line($"{prefix}if ($rt.truthy({Expression(conditional.Condition, scope)})) {{");
        _indent++;
        EmitBlockContents(conditional.ThenStatement, scope);
        _indent--;
        switch (conditional.ElseStatement)
        {
            case IfStatementSyntax next:
                EmitIf(next, scope, "} else ");
                break;
            case BlockStatementSyntax otherwise:
                Line("} else {");
                _indent++;
                EmitBlockContents(otherwise, scope);
                _indent--;
                Line("}");
                break;
            case null:
                Line("}");
                break;
            default:
                throw new InvalidOperationException("Unexpected else branch after subset validation.");
        }
    }

    private string Expression(ExpressionSyntax expression, Scope scope) => expression switch
    {
        LiteralExpressionSyntax { Value: long value } => value.ToString(CultureInfo.InvariantCulture),
        LiteralExpressionSyntax { Value: string text } => JsonSerializer.Serialize(text),
        LiteralExpressionSyntax { Value: bool value } => value ? "true" : "false",
        LiteralExpressionSyntax { Value: null } => "null",
        NameExpressionSyntax name => scope.Resolve(name.IdentifierToken.Text),
        ParenthesizedExpressionSyntax grouped => $"({Expression(grouped.Expression, scope)})",
        AssignmentExpressionSyntax assignment =>
            $"({scope.Resolve(assignment.IdentifierToken.Text)} = {Expression(assignment.Expression, scope)})",
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangToken } not =>
            $"!$rt.truthy({Expression(not.Operand, scope)})",
        UnaryExpressionSyntax negate => $"$rt.negate({Expression(negate.Operand, scope)})",
        BinaryExpressionSyntax binary => Binary(binary, scope),
        CallExpressionSyntax call => Call(call, scope),
        _ => throw new InvalidOperationException($"Unexpected expression after subset validation: {expression.Kind}.")
    };

    private string Binary(BinaryExpressionSyntax binary, Scope scope)
    {
        string left = Expression(binary.Left, scope);
        string right = Expression(binary.Right, scope);
        return binary.OperatorToken.Kind switch
        {
            SyntaxKind.EqualsEqualsToken => $"({left} === {right})",
            SyntaxKind.BangEqualsToken => $"({left} !== {right})",
            SyntaxKind.AmpersandAmpersandToken => $"($rt.truthy({left}) && $rt.truthy({right}))",
            SyntaxKind.PipePipeToken => $"($rt.truthy({left}) || $rt.truthy({right}))",
            // These token kinds come only from the lexer's fixed punctuation table.
            SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.StarToken or SyntaxKind.SlashToken
                or SyntaxKind.PercentToken or SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken
                or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken =>
                $"$rt.binary(\"{binary.OperatorToken.Text}\", {left}, {right})",
            _ => throw new InvalidOperationException("Unexpected binary operator after subset validation.")
        };
    }

    private string Call(CallExpressionSyntax call, Scope scope)
    {
        string args = string.Join(", ", call.Arguments.Select(argument => Expression(argument, scope)));
        FletFunction? function = calls.GetFunction(call);
        if (function is null)
        {
            return $"$rt.print([{args}])";
        }

        string invocation = $"{_functions[function.Name]}({args})";
        // The VM checks inferred contracts even for declarations without annotations, including
        // implicit null returns on fall-through. Check the returned value once, before the caller can use it.
        return function.ReturnTypeName is { } type
            ? $"$rt.returnValue({JsonSerializer.Serialize(function.Name)}, \"{type}\", {invocation})"
            : invocation;
    }

    private string Declare(SyntaxToken identifier, Scope scope)
    {
        string binding = NewBinding(identifier.Text);
        scope.Add(identifier.Text, binding);
        return binding;
    }

    private string NewBinding(string name)
    {
        string prefix = "$b" + (_bindingId++).ToString(CultureInfo.InvariantCulture);
        // A numeric identity makes every binding unique. Only safe ASCII is ever printed as a suffix.
        return name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_')
            ? $"{prefix}_{name}"
            : prefix;
    }

    private void Line(string text) => _output.Append(' ', _indent * 4).Append(text).Append('\n');

    private sealed class Scope(Scope? parent = null)
    {
        private readonly Dictionary<string, string> _bindings = new(StringComparer.Ordinal);

        public void Add(string name, string binding) => _bindings.Add(name, binding);

        public string Resolve(string name) => _bindings.TryGetValue(name, out string? binding)
            ? binding
            : parent?.Resolve(name) ?? throw new InvalidOperationException("Missing validated variable binding.");
    }
}
