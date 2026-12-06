using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Gpu.Kernel;

/// <summary>A rejection by the GPU subset: the code, the message, and the exact location of the rejected construct.</summary>
internal sealed record KernelDiagnostic(string Code, string Message, TextSpan Span);

/// <summary>
/// Translates a function annotated `@gpu` into a <see cref="KernelIr"/>, or says precisely what falls outside the GPU
/// subset.
///
/// The shape: local declarations (the prologue), then a `for (i in a..b)` loop: the parallel loop, one iteration per
/// index. Nothing after it.
///
/// Codes (FLET1940 to FLET1951):
/// 1940 function shape; 1941 parameter type; 1942 returned value; 1943 string; 1944 allocation;
/// 1945 call to another function, or recursion; 1946 closure; 1947 statement outside the subset;
/// 1948 input/output; 1949 write to a variable declared outside the parallel loop (a race);
/// 1950 rejected name, type or operator; 1951 invalid @gpu argument.
/// </summary>
/// <example>
/// Accepted: a prologue, then the parallel loop.
/// <code>
/// @gpu
/// fun lengths(points: List&lt;Float32&gt;, out: List&lt;Float32&gt;) {
///     var count = points.length / 2;                 // prologue: computed once
///     for (i in 0..count) {                          // parallel: one iteration per index
///         out[i] = sqrt(points[2 * i] * points[2 * i] + points[2 * i + 1] * points[2 * i + 1]);
///     }
/// }
/// </code>
/// Refused, at the line of the construct:
/// <code>
/// for (i in 0..xs.length) { print(xs[i]); }  // FLET1948 `print` performs input/output, which does not exist in a
///                                            // GPU kernel: write the result into a list, and print it after the call.
/// var total = 0.0;
/// for (i in 0..xs.length) { total += xs[i]; } // FLET1949 'total' is declared outside the parallel loop: … (a race)
/// </code>
/// </example>
internal sealed class KernelTranslator
{
    private readonly List<KernelDiagnostic> _diagnostics = [];
    private readonly List<KParam> _params = [];
    private readonly List<KLocal> _locals = [];
    private readonly List<Dictionary<string, KLocal>> _scopes = [];
    private readonly string _functionName;
    private int _loopDepth; // sequential loops open inside the iteration (break/continue allowed)
    private int _parallelScopeDepth = -1; // locals of scopes below this depth are "outside the parallel loop"

    private KernelTranslator(string functionName) => _functionName = functionName;

    public IReadOnlyList<KernelDiagnostic> Diagnostics => _diagnostics;

    /// <summary>Translates the function; returns null and diagnostics if it falls outside the subset.</summary>
    public static KernelIr? Translate(FunctionDeclarationSyntax function, out IReadOnlyList<KernelDiagnostic> diagnostics)
    {
        KernelTranslator t = new(function.Identifier.Text);
        KernelIr? ir = t.TranslateFunction(function);
        diagnostics = t._diagnostics;
        return t._diagnostics.Count == 0 ? ir : null;
    }

    /// <summary>Re-parses a kernel's source (the function text, as the handler passed it).</summary>
    public static KernelIr Parse(string functionSource)
    {
        SyntaxTree tree = SyntaxTree.Parse(functionSource, "<frog.gpu>");
        FunctionDeclarationSyntax? function = tree.Root.Statements.OfType<FunctionDeclarationSyntax>().FirstOrDefault();
        if (function is null || tree.Diagnostics.Count > 0)
            throw new InvalidOperationException("frog.gpu: the kernel source cannot be re-parsed.");
        KernelIr? ir = Translate(function, out IReadOnlyList<KernelDiagnostic> diagnostics);
        if (ir is null)
            throw new InvalidOperationException($"frog.gpu: {diagnostics[0].Code} {diagnostics[0].Message}");
        return ir;
    }

    private void Report(string code, string message, TextSpan span) =>
        _diagnostics.Add(new KernelDiagnostic(code, message, span));

    private KernelIr? TranslateFunction(FunctionDeclarationSyntax function)
    {
        if (function.TypeParameters is not null)
            Report("FLET1940", "A @gpu function cannot be generic.", function.Identifier.Span);
        if (function.IsAsync)
            Report("FLET1947", "A @gpu function cannot be async.", function.Identifier.Span);
        if (function.ReturnType is { } returnType && returnType.Name != "Void")
            Report("FLET1942",
                $"A @gpu function does not return a value (type '{returnType.Name}'): it writes its results into " +
                "its lists.", returnType.Span);

        foreach (ParameterSyntax parameter in function.Parameters)
        {
            KType? type = ParameterType(parameter);
            if (type is { } t)
                _params.Add(new KParam(parameter.Identifier.Text, t, _params.Count));
        }

        if (function.Body is null)
        {
            Report("FLET1940", "A @gpu function must have a body.", function.Identifier.Span);
            return null;
        }

        _scopes.Add([]);
        List<KStmt> prologue = [];
        ForStatementSyntax? parallel = null;
        foreach (StatementSyntax statement in function.Body.Statements)
        {
            if (parallel is not null)
            {
                Report("FLET1940",
                    "Nothing follows the parallel loop of a @gpu function: every iteration is independent, and the " +
                    "end of the computation is not ordered.", statement.Span);
                continue;
            }
            switch (statement)
            {
                case VariableDeclarationSyntax declaration:
                    if (TranslateDeclaration(declaration) is { } d)
                        prologue.Add(d);
                    break;
                case ForStatementSyntax loop when loop.Collection is RangeExpressionSyntax:
                    parallel = loop;
                    break;
                default:
                    Report("FLET1940",
                        "The body of a @gpu function is made of local declarations followed by a " +
                        "`for (i in a..b)` loop, the parallel loop; this statement does not belong there.",
                        statement.Span);
                    break;
            }
        }
        if (parallel is null)
        {
            Report("FLET1940",
                "A @gpu function must contain a `for (i in a..b)` loop: it is the loop that runs in parallel.",
                function.Identifier.Span);
            return null;
        }

        RangeExpressionSyntax range = (RangeExpressionSyntax)parallel.Collection;
        if (range.Step is not null)
            Report("FLET1940", "The parallel loop has no `step`: every index of a..b is one iteration.",
                range.Step.Span);
        KExpr start = Coerce(TranslateExpression(range.Start), KType.Int, range.Start.Span);
        KExpr end = Coerce(TranslateExpression(range.End), KType.Int, range.End.Span);

        _parallelScopeDepth = _scopes.Count;
        _scopes.Add([]);
        KLocal index = Declare(parallel.Identifier.Text, KType.Int, parallel.Identifier.Span);
        List<KStmt> body = TranslateBlock(parallel.Body.Statements);
        _scopes.RemoveAt(_scopes.Count - 1);
        return new KernelIr(_functionName, _params, prologue, index, start, end, body, _locals);
    }

    private KType? ParameterType(ParameterSyntax parameter)
    {
        if (parameter.IsReference)
        {
            Report("FLET1941", "A `ref` parameter does not exist on the GPU.", parameter.Span);
            return null;
        }
        if (parameter.Type is not { } type)
        {
            Report("FLET1941", $"Parameter '{parameter.Identifier.Text}' of a @gpu function must have an explicit type.",
                parameter.Span);
            return null;
        }
        if (type.IsNullable)
        {
            Report("FLET1941", "A parameter of a @gpu function cannot be nullable.", type.Span);
            return null;
        }
        if (type.BaseName == "GpuArray" && type.TypeArguments.Count == 0)
            return new KType(KScalar.Float32, IsList: true, IsGpuArray: true);
        if (type.BaseName is "List" or "ReadList" && type.TypeArguments.Count == 1)
        {
            TypeReferenceSyntax element = type.TypeArguments[0];
            if (element.BaseName is "Float" or "Float64" or "Number")
            {
                Report("FLET1941",
                    $"`List<{element.Name}>` cannot enter a kernel: the GPU computes in 32 bits. Write " +
                    "`List<Float32>`.", element.Span);
                return null;
            }
            if (ScalarOf(element.BaseName) is { } scalar && scalar != KScalar.Bool && element.TypeArguments.Count == 0)
                return new KType(scalar, IsList: true);
            Report("FLET1941",
                $"`List<{element.Name}>` cannot enter a kernel: only lists of Int, Int32, UInt32 and " +
                "Float32 can.", element.Span);
            return null;
        }
        if (type.TypeArguments.Count == 0 && ScalarOf(type.BaseName) is { } s)
            return new KType(s);
        string what = type.BaseName switch
        {
            "String" => "a string",
            "Map" or "Set" or "Deque" => "a collection other than a list of numbers",
            _ => $"the type '{type.Name}'"
        };
        Report(type.BaseName == "String" ? "FLET1943" : "FLET1941",
            $"Parameter '{parameter.Identifier.Text}' is {what}, which does not exist on the GPU. Allowed: Int, " +
            "Int32, UInt32, Float32, Float, Bool, List of Int, Int32, UInt32 or Float32, and GpuArray.", type.Span);
        return null;
    }

    private static KScalar? ScalarOf(string name) => name switch
    {
        "Int" or "Int64" => KScalar.Int,
        "Int32" or "Int16" or "Int8" => KScalar.Int32,
        "UInt32" or "UInt16" or "UInt8" or "Byte" => KScalar.UInt32,
        "Float32" or "Float" or "Float64" => KScalar.Float32,
        "Bool" => KScalar.Bool,
        _ => null
    };

    // ---- Scopes --------------------------------------------------------------------------------------------------

    private KLocal Declare(string name, KType type, TextSpan span)
    {
        if (_scopes[^1].ContainsKey(name))
            Report("FLET1950", $"'{name}' is already declared in this block.", span);
        KLocal local = new(name, type, _locals.Count);
        _locals.Add(local);
        _scopes[^1][name] = local;
        return local;
    }

    private (KLocal Local, int Depth)? Lookup(string name)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out KLocal? local))
                return (local, i);
        return null;
    }

    // ---- Statements ----------------------------------------------------------------------------------------------

    private List<KStmt> TranslateBlock(IEnumerable<StatementSyntax> statements)
    {
        _scopes.Add([]);
        List<KStmt> result = [];
        foreach (StatementSyntax statement in statements)
            if (TranslateStatement(statement) is { } s)
                result.Add(s);
        _scopes.RemoveAt(_scopes.Count - 1);
        return result;
    }

    private KDeclare? TranslateDeclaration(VariableDeclarationSyntax declaration)
    {
        if (declaration.IsReference || declaration.IsStatic)
        {
            Report("FLET1947", "A `ref` or `static` declaration does not exist in a kernel.", declaration.Span);
            return null;
        }
        if (declaration.Initializer is null)
        {
            Report("FLET1950", $"'{declaration.Identifier.Text}' must be initialized where it is declared in a kernel.",
                declaration.Span);
            return null;
        }
        KExpr value = TranslateExpression(declaration.Initializer);
        KType type = value.Type;
        if (declaration.Type is { } written)
        {
            if (written.TypeArguments.Count > 0 || ScalarOf(written.BaseName) is not { } scalar)
            {
                Report("FLET1944",
                    $"A local of type '{written.Name}' does not exist in a kernel: only numbers and Bool.",
                    written.Span);
                return null;
            }
            type = new KType(scalar);
            value = Coerce(value, type, declaration.Initializer.Span);
        }
        if (type.IsList)
        {
            Report("FLET1944", "A local cannot hold a list in a kernel: use the parameter.",
                declaration.Span);
            return null;
        }
        KLocal local = Declare(declaration.Identifier.Text, type, declaration.Identifier.Span);
        return new KDeclare(local, value);
    }

    private KStmt? TranslateStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case VariableDeclarationSyntax declaration:
                return TranslateDeclaration(declaration);
            case BlockStatementSyntax block:
                return new KIf(new KConst(KType.Bool, 1), TranslateBlock(block.Statements), []);
            case ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax assignment }:
                return TranslateAssignment(assignment);
            case ExpressionStatementSyntax { Expression: IndexAssignmentExpressionSyntax store }:
                return TranslateStore(store);
            case ExpressionStatementSyntax { Expression: CallExpressionSyntax call }:
                ReportCall(call);
                return null;
            case IfStatementSyntax ifStatement:
            {
                KExpr condition = Coerce(TranslateExpression(ifStatement.Condition), KType.Bool,
                    ifStatement.Condition.Span);
                List<KStmt> then = TranslateBlock(ifStatement.ThenStatement.Statements);
                List<KStmt> otherwise = ifStatement.ElseStatement switch
                {
                    null => [],
                    BlockStatementSyntax block => TranslateBlock(block.Statements),
                    StatementSyntax other => TranslateBlock([other])
                };
                return new KIf(condition, then, otherwise);
            }
            case WhileStatementSyntax loop:
            {
                KExpr condition = Coerce(TranslateExpression(loop.Condition), KType.Bool, loop.Condition.Span);
                _loopDepth++;
                List<KStmt> body = TranslateBlock(loop.Body.Statements);
                _loopDepth--;
                return new KWhile(condition, body);
            }
            case ForStatementSyntax { Collection: RangeExpressionSyntax range } loop:
            {
                if (loop.AwaitKeyword is not null)
                {
                    Report("FLET1947", "`for await` does not exist in a kernel.", loop.Span);
                    return null;
                }
                KExpr start = Coerce(TranslateExpression(range.Start), KType.Int, range.Start.Span);
                KExpr end = Coerce(TranslateExpression(range.End), KType.Int, range.End.Span);
                KExpr? step = range.Step is null
                    ? null
                    : Coerce(TranslateExpression(range.Step), KType.Int, range.Step.Span);
                if (step is not null && step is not KConst)
                    Report("FLET1950", "The step of a loop in a kernel must be an integer constant.", range.Step!.Span);
                if (step is KConst { Value: 0 })
                    Report("FLET1950", "The step of a loop cannot be 0.", range.Step!.Span);
                _scopes.Add([]);
                KLocal variable = Declare(loop.Identifier.Text, KType.Int, loop.Identifier.Span);
                _loopDepth++;
                List<KStmt> body = TranslateBlock(loop.Body.Statements);
                _loopDepth--;
                _scopes.RemoveAt(_scopes.Count - 1);
                return new KFor(variable, start, end, step, body);
            }
            case ForStatementSyntax loop:
                Report("FLET1947",
                    "In a kernel, a `for` loop iterates over a range `a..b`; for a list, " +
                    "`for (k in 0..list.length)`.", loop.Collection.Span);
                return null;
            case BreakStatementSyntax brk:
                if (_loopDepth == 0)
                {
                    Report("FLET1940",
                        "`break` cannot stop the parallel loop: its iterations run at the same time.",
                        brk.Span);
                    return null;
                }
                return new KBreak();
            case ContinueStatementSyntax cont:
                return new KContinue(); // at the parallel level: finish this iteration
            case ReturnStatementSyntax ret:
                Report(ret.Expression is null ? "FLET1940" : "FLET1942",
                    ret.Expression is null
                        ? "`return` would stop all the following iterations, which has no meaning in parallel: " +
                          "use `continue` to finish an iteration."
                        : "A @gpu function does not return a value.",
                    ret.Span);
                return null;
            case FunctionDeclarationSyntax nested:
                Report("FLET1946", "A local function (a closure) does not exist in a kernel.", nested.Span);
                return null;
            default:
                Report("FLET1947",
                    $"The statement '{Describe(statement.Kind)}' does not exist in a GPU kernel.", statement.Span);
                return null;
        }
    }

    private static string Describe(SyntaxKind kind) => kind switch
    {
        SyntaxKind.TryStatement => "try",
        SyntaxKind.ThrowStatement => "throw",
        SyntaxKind.DeferStatement => "defer",
        SyntaxKind.UsingStatement => "using",
        SyntaxKind.EmitStatement => "emit",
        _ => kind.ToString().Replace("Statement", "", StringComparison.Ordinal)
    };

    private KAssign? TranslateAssignment(AssignmentExpressionSyntax assignment)
    {
        string name = assignment.IdentifierToken.Text;
        if (Lookup(name) is not { } found)
        {
            if (_params.Any(p => p.Name == name))
                Report("FLET1949",
                    $"Parameter '{name}' is shared by all iterations: writing it would be a race.",
                    assignment.IdentifierToken.Span);
            else
                Report("FLET1950", $"'{name}' is not declared.", assignment.IdentifierToken.Span);
            return null;
        }
        if (found.Depth < _parallelScopeDepth)
        {
            Report("FLET1949",
                $"'{name}' is declared outside the parallel loop: all iterations would write it at the same " +
                "time (a race). Declare it inside the loop, or write the result into a list at the iteration's " +
                "index.", assignment.IdentifierToken.Span);
            return null;
        }
        KExpr value = TranslateExpression(assignment.Expression);
        value = CompoundValue(assignment.OperatorToken, new KLocalRef(found.Local.Type, found.Local), value,
            assignment.Span);
        return new KAssign(found.Local, Coerce(value, found.Local.Type, assignment.Expression.Span));
    }

    private KExpr CompoundValue(SyntaxToken op, KExpr current, KExpr value, TextSpan span) => op.Kind switch
    {
        SyntaxKind.EqualsToken => value,
        SyntaxKind.PlusEqualsToken => Arithmetic(KBinaryOp.Add, current, value, span),
        SyntaxKind.MinusEqualsToken => Arithmetic(KBinaryOp.Sub, current, value, span),
        SyntaxKind.StarEqualsToken => Arithmetic(KBinaryOp.Mul, current, value, span),
        SyntaxKind.SlashEqualsToken => Arithmetic(KBinaryOp.Div, current, value, span),
        SyntaxKind.PercentEqualsToken => Arithmetic(KBinaryOp.Rem, current, value, span),
        _ => Refuse($"The assignment '{op.Text}' does not exist in a kernel.", span)
    };

    private KStore? TranslateStore(IndexAssignmentExpressionSyntax store)
    {
        if (ListParam(store.Target.Receiver) is not { } list)
            return null;
        list.Written = true;
        KExpr index = Coerce(TranslateExpression(store.Target.Index), KType.Int, store.Target.Index.Span);
        KExpr value = TranslateExpression(store.Expression);
        value = CompoundValue(store.OperatorToken, new KIndex(list.Type.Element, list, index), value, store.Span);
        return new KStore(list, index, Coerce(value, list.Type.Element, store.Expression.Span));
    }

    private KParam? ListParam(ExpressionSyntax receiver)
    {
        if (receiver is NameExpressionSyntax name &&
            _params.FirstOrDefault(p => p.Name == name.IdentifierToken.Text) is { Type.IsList: true } list &&
            Lookup(name.IdentifierToken.Text) is null)
            return list;
        Report("FLET1950", "In a kernel, only a list received as a parameter can be indexed, directly.", receiver.Span);
        return null;
    }

    // ---- Expressions ---------------------------------------------------------------------------------------------

    private KExpr Refuse(string message, TextSpan span, string code = "FLET1950")
    {
        Report(code, message, span);
        return new KConst(KType.Int, 0);
    }

    private KExpr TranslateExpression(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return TranslateExpression(parenthesized.Expression);
            case LiteralExpressionSyntax literal:
                return literal.Value switch
                {
                    long integer => new KConst(KType.Int, integer),
                    double real => new KConst(KType.Float32, real),
                    bool flag => new KConst(KType.Bool, flag ? 1 : 0),
                    string => Refuse("A string does not exist on the GPU.", literal.Span, "FLET1943"),
                    null => Refuse("`null` does not exist in a kernel.", literal.Span),
                    _ => Refuse($"The literal '{literal.LiteralToken.Text}' does not exist in a kernel.", literal.Span)
                };
            case InterpolatedStringExpressionSyntax interpolated:
                return Refuse("A string does not exist on the GPU.", interpolated.Span, "FLET1943");
            case NameExpressionSyntax name:
            {
                string text = name.IdentifierToken.Text;
                if (Lookup(text) is { } found)
                    return new KLocalRef(found.Local.Type, found.Local);
                if (_params.FirstOrDefault(p => p.Name == text) is { } parameter)
                {
                    if (parameter.Type.IsList)
                        return Refuse($"The list '{text}' is used indexed (`{text}[i]`) or through `{text}.length`.",
                            name.Span);
                    return new KParamRef(parameter.Type, parameter);
                }
                return Refuse(
                    $"'{text}' is neither a parameter nor a local of the function: a kernel does not read globals.",
                    name.Span);
            }
            case IndexExpressionSyntax index:
            {
                if (ListParam(index.Receiver) is not { } list)
                    return new KConst(KType.Int, 0);
                KExpr at = Coerce(TranslateExpression(index.Index), KType.Int, index.Index.Span);
                return new KIndex(list.Type.Element, list, at);
            }
            case MemberAccessExpressionSyntax member:
            {
                string memberName = member.NameToken.Text;
                if (memberName is "length" or "count" && ListParam(member.Receiver) is { } list)
                    return new KLength(list);
                if (memberName is not ("length" or "count"))
                    Report("FLET1950", $"The member '{memberName}' does not exist in a kernel (only `list.length`).",
                        member.NameToken.Span);
                return new KConst(KType.Int, 0);
            }
            case UnaryExpressionSyntax unary:
            {
                KExpr operand = TranslateExpression(unary.Operand);
                switch (unary.OperatorToken.Kind)
                {
                    case SyntaxKind.MinusToken when operand.Type.IsNumeric:
                        if (operand is KConst c)
                            return c with { Value = -c.Value };
                        return new KUnary(operand.Type.Scalar == KScalar.UInt32 ? KType.Int : operand.Type,
                            KUnaryOp.Negate, operand.Type.Scalar == KScalar.UInt32 ? new KConvert(KType.Int, operand) : operand);
                    case SyntaxKind.PlusToken when operand.Type.IsNumeric:
                        return operand;
                    case SyntaxKind.BangToken:
                        return new KUnary(KType.Bool, KUnaryOp.Not, Coerce(operand, KType.Bool, unary.Operand.Span));
                    default:
                        return Refuse($"The operator '{unary.OperatorToken.Text}' does not apply to {operand.Type}.",
                            unary.Span);
                }
            }
            case BinaryExpressionSyntax binary:
                return TranslateBinary(binary);
            case CallExpressionSyntax call:
                return TranslateCall(call);
            case AnonymousFunctionExpressionSyntax lambda:
                return Refuse("An anonymous function (a closure) does not exist in a kernel.", lambda.Span, "FLET1946");
            case ListExpressionSyntax or MapExpressionSyntax or GenericConstructionExpressionSyntax:
                return Refuse("A kernel does not allocate: no list, map or object is created during the computation.",
                    expression.Span, "FLET1944");
            case RangeExpressionSyntax:
                return Refuse("A range `a..b` exists only in the header of a `for` loop.", expression.Span,
                    "FLET1944");
            case AssignmentExpressionSyntax or IndexAssignmentExpressionSyntax or MemberAssignmentExpressionSyntax:
                return Refuse("In a kernel, an assignment is a statement, not an expression.",
                    expression.Span);
            default:
                return Refuse($"The construct '{expression.Kind}' does not exist in a GPU kernel.", expression.Span);
        }
    }

    private KExpr TranslateBinary(BinaryExpressionSyntax binary)
    {
        KExpr left = TranslateExpression(binary.Left);
        KExpr right = TranslateExpression(binary.Right);
        TextSpan span = binary.Span;
        switch (binary.OperatorToken.Kind)
        {
            case SyntaxKind.PlusToken: return Arithmetic(KBinaryOp.Add, left, right, span);
            case SyntaxKind.MinusToken: return Arithmetic(KBinaryOp.Sub, left, right, span);
            case SyntaxKind.StarToken: return Arithmetic(KBinaryOp.Mul, left, right, span);
            case SyntaxKind.SlashToken: return Arithmetic(KBinaryOp.Div, left, right, span);
            case SyntaxKind.PercentToken: return Arithmetic(KBinaryOp.Rem, left, right, span);
            case SyntaxKind.EqualsEqualsToken: return Comparison(KBinaryOp.Eq, left, right, span);
            case SyntaxKind.BangEqualsToken: return Comparison(KBinaryOp.Ne, left, right, span);
            case SyntaxKind.LessToken: return Comparison(KBinaryOp.Lt, left, right, span);
            case SyntaxKind.LessOrEqualsToken: return Comparison(KBinaryOp.Le, left, right, span);
            case SyntaxKind.GreaterToken: return Comparison(KBinaryOp.Gt, left, right, span);
            case SyntaxKind.GreaterOrEqualsToken: return Comparison(KBinaryOp.Ge, left, right, span);
            case SyntaxKind.AmpersandAmpersandToken:
            case SyntaxKind.PipePipeToken:
                return new KBinary(KType.Bool,
                    binary.OperatorToken.Kind == SyntaxKind.AmpersandAmpersandToken ? KBinaryOp.And : KBinaryOp.Or,
                    Coerce(left, KType.Bool, binary.Left.Span), Coerce(right, KType.Bool, binary.Right.Span));
            default:
                return Refuse($"The operator '{binary.OperatorToken.Text}' does not exist in a kernel.",
                    binary.OperatorToken.Span);
        }
    }

    /// <summary>The common type of two numbers: float if either is one, otherwise Int (Int32 and UInt32 stay only when both match).</summary>
    private static KType? Promote(KType a, KType b)
    {
        if (!a.IsNumeric || !b.IsNumeric)
            return null;
        if (a.IsFloat || b.IsFloat)
            return KType.Float32;
        if (a.Scalar == b.Scalar)
            return a;
        return KType.Int;
    }

    private KExpr Arithmetic(KBinaryOp op, KExpr left, KExpr right, TextSpan span)
    {
        if (Promote(left.Type, right.Type) is not { } type)
            return Refuse($"'{op}' does not apply to {left.Type} and {right.Type} in a kernel.", span);
        return new KBinary(type, op, Coerce(left, type, span), Coerce(right, type, span));
    }

    private KExpr Comparison(KBinaryOp op, KExpr left, KExpr right, TextSpan span)
    {
        if (left.Type == KType.Bool && right.Type == KType.Bool && op is KBinaryOp.Eq or KBinaryOp.Ne)
            return new KBinary(KType.Bool, op, left, right);
        if (Promote(left.Type, right.Type) is not { } type)
            return Refuse($"{left.Type} and {right.Type} cannot be compared in a kernel.", span);
        return new KBinary(KType.Bool, op, Coerce(left, type, span), Coerce(right, type, span));
    }

    /// <summary>Implicit conversion allowed by Froglet: integer → integer, integer → float. Never float → integer.</summary>
    private KExpr Coerce(KExpr value, KType target, TextSpan span)
    {
        if (value.Type == target)
            return value;
        if (target == KType.Bool || value.Type == KType.Bool)
            return Refuse($"A {value.Type} value is not a {target}: write the comparison.", span);
        if (value.Type.IsList)
            return Refuse("A list is not a number.", span);
        if (value.Type.IsFloat && target.IsInteger)
            return Refuse($"A float does not implicitly become a {target}: write `Int(…)`.", span);
        if (value is KConst c)
            return new KConst(target, target.IsInteger ? Math.Truncate(c.Value) : c.Value);
        return new KConvert(target, value);
    }

    private KExpr TranslateCall(CallExpressionSyntax call)
    {
        string? name = call.Target is NameExpressionSyntax n ? n.IdentifierToken.Text : null;
        if (name is null || !(KBuiltins.Unary.Contains(name) || KBuiltins.Binary.Contains(name) ||
                              KBuiltins.IsConversion(name) || name == "clamp"))
        {
            ReportCall(call);
            return new KConst(KType.Int, 0);
        }
        if (call.Arguments.Any(argument => argument is NamedArgumentSyntax))
            return Refuse("The built-in functions of a kernel take positional arguments.", call.Span);
        List<KExpr> arguments = call.Arguments.Select(TranslateExpression).ToList();
        int expected = KBuiltins.Unary.Contains(name) || KBuiltins.IsConversion(name) ? 1 : name == "clamp" ? 3 : 2;
        if (arguments.Count != expected)
            return Refuse($"`{name}` takes {expected} argument(s).", call.Span);
        if (arguments.Any(a => !a.Type.IsNumeric))
            return Refuse($"`{name}` takes numbers.", call.Span);

        if (KBuiltins.IsConversion(name))
        {
            KType target = new(ScalarOf(name)!.Value);
            return arguments[0].Type == target ? arguments[0] : new KConvert(target, arguments[0]);
        }
        if (name is "min" or "max" or "clamp" or "abs")
        {
            KType type = arguments.Select(a => a.Type).Aggregate((a, b) => Promote(a, b) ?? KType.Float32);
            return new KCall(type, name, arguments.Select(a => Coerce(a, type, call.Span)).ToList());
        }
        if (name is "floor" or "ceil" && arguments[0].Type.IsInteger)
            return arguments[0];
        return new KCall(KType.Float32, name, arguments.Select(a => Coerce(a, KType.Float32, call.Span)).ToList());
    }

    private void ReportCall(CallExpressionSyntax call)
    {
        string? name = call.Target switch
        {
            NameExpressionSyntax n => n.IdentifierToken.Text,
            MemberAccessExpressionSyntax m => m.NameToken.Text,
            _ => null
        };
        if (name == _functionName)
            Report("FLET1945", $"`{name}` calls itself: recursion does not exist on the GPU.", call.Span);
        else if (name is "print" or "println" or "readLine" or "log" or "trace" or "sleep" or "now")
            Report("FLET1948",
                $"`{name}` performs input/output, which does not exist in a GPU kernel: write the result into a " +
                "list, and print it after the call.", call.Span);
        else if (name is "spawn" or "send" or "ask" or "join" or "joinBlocking")
            Report("FLET1947", $"`{name}` (actors, workers, futures) does not exist in a kernel.", call.Span);
        else if (name is not null && char.IsUpper(name[0]))
            Report("FLET1944", $"`{name}(…)` constructs an object: a kernel does not allocate.", call.Span);
        else
            Report("FLET1945",
                $"A kernel calls only the built-in math functions (sqrt, sin, cos, tan, exp, log, pow, " +
                $"abs, floor, ceil, min, max, clamp) and the conversions; `{name ?? "this call"}` is neither.",
                call.Span);
    }
}
