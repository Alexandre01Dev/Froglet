using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Gpu.Kernel;

/// <summary>Un refus du sous-ensemble GPU : le code, le message, et l'endroit exact de la construction refusée.</summary>
internal sealed record KernelDiagnostic(string Code, string Message, TextSpan Span);

/// <summary>
/// Traduit une fonction annotée `@gpu` en <see cref="KernelIr"/>, ou dit précisément ce qui sort du sous-ensemble GPU.
///
/// La forme : des déclarations locales (le prologue), puis une boucle `for (i in a..b)` : la boucle parallèle, une
/// itération par indice. Rien après elle.
///
/// Codes (FLET1920 à FLET1931) :
/// 1920 forme de la fonction ; 1921 type de paramètre ; 1922 valeur rendue ; 1923 chaîne ; 1924 allocation ;
/// 1925 appel d'une autre fonction ou récursion ; 1926 closure ; 1927 instruction hors du sous-ensemble ;
/// 1928 entrée-sortie ; 1929 écriture d'une variable déclarée hors de la boucle parallèle (une course) ;
/// 1930 nom, type ou opérateur refusé ; 1931 argument de @gpu invalide.
/// </summary>
internal sealed class KernelTranslator
{
    private readonly List<KernelDiagnostic> _diagnostics = [];
    private readonly List<KParam> _params = [];
    private readonly List<KLocal> _locals = [];
    private readonly List<Dictionary<string, KLocal>> _scopes = [];
    private readonly string _functionName;
    private int _loopDepth; // boucles séquentielles ouvertes dans l'itération (break/continue permis)
    private int _parallelScopeDepth = -1; // les locales des portées < ce rang sont « hors de la boucle parallèle »

    private KernelTranslator(string functionName) => _functionName = functionName;

    public IReadOnlyList<KernelDiagnostic> Diagnostics => _diagnostics;

    /// <summary>Traduit la fonction ; renvoie null et des diagnostics si elle sort du sous-ensemble.</summary>
    public static KernelIr? Translate(FunctionDeclarationSyntax function, out IReadOnlyList<KernelDiagnostic> diagnostics)
    {
        KernelTranslator t = new(function.Identifier.Text);
        KernelIr? ir = t.TranslateFunction(function);
        diagnostics = t._diagnostics;
        return t._diagnostics.Count == 0 ? ir : null;
    }

    /// <summary>Relit la source d'un noyau (le texte de la fonction, tel que le gestionnaire l'a passé).</summary>
    public static KernelIr Parse(string functionSource)
    {
        SyntaxTree tree = SyntaxTree.Parse(functionSource, "<frog.gpu>");
        FunctionDeclarationSyntax? function = tree.Root.Statements.OfType<FunctionDeclarationSyntax>().FirstOrDefault();
        if (function is null || tree.Diagnostics.Count > 0)
            throw new InvalidOperationException("frog.gpu : la source du noyau ne se relit pas.");
        KernelIr? ir = Translate(function, out IReadOnlyList<KernelDiagnostic> diagnostics);
        if (ir is null)
            throw new InvalidOperationException($"frog.gpu : {diagnostics[0].Code} {diagnostics[0].Message}");
        return ir;
    }

    private void Report(string code, string message, TextSpan span) =>
        _diagnostics.Add(new KernelDiagnostic(code, message, span));

    private KernelIr? TranslateFunction(FunctionDeclarationSyntax function)
    {
        if (function.TypeParameters is not null)
            Report("FLET1920", "Une fonction @gpu ne peut pas être générique.", function.Identifier.Span);
        if (function.IsAsync)
            Report("FLET1927", "Une fonction @gpu ne peut pas être async.", function.Identifier.Span);
        if (function.ReturnType is { } returnType && returnType.Name is not ("Unit" or "Void"))
            Report("FLET1922",
                $"Une fonction @gpu ne rend pas de valeur (type '{returnType.Name}') : elle écrit ses résultats dans " +
                "ses listes.", returnType.Span);

        foreach (ParameterSyntax parameter in function.Parameters)
        {
            KType? type = ParameterType(parameter);
            if (type is { } t)
                _params.Add(new KParam(parameter.Identifier.Text, t, _params.Count));
        }

        if (function.Body is null)
        {
            Report("FLET1920", "Une fonction @gpu a un corps.", function.Identifier.Span);
            return null;
        }

        _scopes.Add([]);
        List<KStmt> prologue = [];
        ForStatementSyntax? parallel = null;
        foreach (StatementSyntax statement in function.Body.Statements)
        {
            if (parallel is not null)
            {
                Report("FLET1920",
                    "Rien ne suit la boucle parallèle d'une fonction @gpu : chaque itération est indépendante, et la " +
                    "fin du calcul n'est pas ordonnée.", statement.Span);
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
                    Report("FLET1920",
                        "Le corps d'une fonction @gpu est fait de déclarations locales puis d'une boucle " +
                        "`for (i in a..b)`, la boucle parallèle ; cette instruction n'y a pas sa place.",
                        statement.Span);
                    break;
            }
        }
        if (parallel is null)
        {
            Report("FLET1920",
                "Une fonction @gpu contient une boucle `for (i in a..b)` : c'est elle qui tourne en parallèle.",
                function.Identifier.Span);
            return null;
        }

        RangeExpressionSyntax range = (RangeExpressionSyntax)parallel.Collection;
        if (range.Step is not null)
            Report("FLET1920", "La boucle parallèle n'a pas de pas (`step`) : chaque indice de a..b est une itération.",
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
            Report("FLET1921", "Un paramètre `ref` n'existe pas sur le GPU.", parameter.Span);
            return null;
        }
        if (parameter.Type is not { } type)
        {
            Report("FLET1921", $"Le paramètre '{parameter.Identifier.Text}' d'une fonction @gpu a un type écrit.",
                parameter.Span);
            return null;
        }
        if (type.IsNullable)
        {
            Report("FLET1921", "Un paramètre d'une fonction @gpu n'est pas nullable.", type.Span);
            return null;
        }
        if (type.BaseName == "GpuArray" && type.TypeArguments.Count == 0)
            return new KType(KScalar.Float32, IsList: true, IsGpuArray: true);
        if (type.BaseName is "List" or "ReadList" && type.TypeArguments.Count == 1)
        {
            TypeReferenceSyntax element = type.TypeArguments[0];
            if (element.BaseName is "Float" or "Float64" or "Number")
            {
                Report("FLET1921",
                    $"`List<{element.Name}>` n'entre pas dans un noyau : le GPU calcule sur 32 bits. Écrivez " +
                    "`List<Float32>`.", element.Span);
                return null;
            }
            if (ScalarOf(element.BaseName) is { } scalar && scalar != KScalar.Bool && element.TypeArguments.Count == 0)
                return new KType(scalar, IsList: true);
            Report("FLET1921",
                $"`List<{element.Name}>` n'entre pas dans un noyau : seules les listes de Int, Int32, UInt32 et " +
                "Float32 y entrent.", element.Span);
            return null;
        }
        if (type.TypeArguments.Count == 0 && ScalarOf(type.BaseName) is { } s)
            return new KType(s);
        string what = type.BaseName switch
        {
            "String" => "une chaîne",
            "Map" or "Set" or "Deque" => "une collection autre qu'une liste de nombres",
            _ => $"le type '{type.Name}'"
        };
        Report(type.BaseName == "String" ? "FLET1923" : "FLET1921",
            $"Le paramètre '{parameter.Identifier.Text}' est {what}, qui n'existe pas sur le GPU. Permis : Int, " +
            "Int32, UInt32, Float32, Float, Bool, List de Int, Int32, UInt32 ou Float32, et GpuArray.", type.Span);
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

    // ---- Portées -------------------------------------------------------------------------------------------------

    private KLocal Declare(string name, KType type, TextSpan span)
    {
        if (_scopes[^1].ContainsKey(name))
            Report("FLET1930", $"'{name}' est déjà déclaré dans ce bloc.", span);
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

    // ---- Instructions --------------------------------------------------------------------------------------------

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

    private KStmt? TranslateDeclaration(VariableDeclarationSyntax declaration)
    {
        if (declaration.IsReference || declaration.IsStatic)
        {
            Report("FLET1927", "Une déclaration `ref` ou `static` n'existe pas dans un noyau.", declaration.Span);
            return null;
        }
        if (declaration.Initializer is null)
        {
            Report("FLET1930", $"'{declaration.Identifier.Text}' est initialisée à sa déclaration dans un noyau.",
                declaration.Span);
            return null;
        }
        KExpr value = TranslateExpression(declaration.Initializer);
        KType type = value.Type;
        if (declaration.Type is { } written)
        {
            if (written.TypeArguments.Count > 0 || ScalarOf(written.BaseName) is not { } scalar)
            {
                Report("FLET1924",
                    $"Une locale de type '{written.Name}' n'existe pas dans un noyau : seuls les nombres et Bool.",
                    written.Span);
                return null;
            }
            type = new KType(scalar);
            value = Coerce(value, type, declaration.Initializer.Span);
        }
        if (type.IsList)
        {
            Report("FLET1924", "Une locale ne peut pas tenir une liste dans un noyau : utilisez le paramètre.",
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
                    Report("FLET1927", "`for await` n'existe pas dans un noyau.", loop.Span);
                    return null;
                }
                KExpr start = Coerce(TranslateExpression(range.Start), KType.Int, range.Start.Span);
                KExpr end = Coerce(TranslateExpression(range.End), KType.Int, range.End.Span);
                KExpr? step = range.Step is null
                    ? null
                    : Coerce(TranslateExpression(range.Step), KType.Int, range.Step.Span);
                if (step is not null && step is not KConst)
                    Report("FLET1930", "Le pas d'une boucle d'un noyau est une constante entière.", range.Step!.Span);
                if (step is KConst { Value: 0 })
                    Report("FLET1930", "Le pas d'une boucle ne vaut pas 0.", range.Step!.Span);
                _scopes.Add([]);
                KLocal variable = Declare(loop.Identifier.Text, KType.Int, loop.Identifier.Span);
                _loopDepth++;
                List<KStmt> body = TranslateBlock(loop.Body.Statements);
                _loopDepth--;
                _scopes.RemoveAt(_scopes.Count - 1);
                return new KFor(variable, start, end, step, body);
            }
            case ForStatementSyntax loop:
                Report("FLET1927",
                    "Dans un noyau, une boucle `for` parcourt un intervalle `a..b` ; pour une liste, " +
                    "`for (k in 0..liste.length)`.", loop.Collection.Span);
                return null;
            case BreakStatementSyntax brk:
                if (_loopDepth == 0)
                {
                    Report("FLET1920",
                        "`break` ne peut pas arrêter la boucle parallèle : ses itérations tournent en même temps.",
                        brk.Span);
                    return null;
                }
                return new KBreak();
            case ContinueStatementSyntax cont:
                return new KContinue(); // au niveau parallèle : finir cette itération
            case ReturnStatementSyntax ret:
                Report(ret.Expression is null ? "FLET1920" : "FLET1922",
                    ret.Expression is null
                        ? "`return` arrêterait toutes les itérations suivantes, ce qui n'a pas de sens en parallèle : " +
                          "utilisez `continue` pour finir une itération."
                        : "Une fonction @gpu ne rend pas de valeur.",
                    ret.Span);
                return null;
            case FunctionDeclarationSyntax nested:
                Report("FLET1926", "Une fonction locale (une closure) n'existe pas dans un noyau.", nested.Span);
                return null;
            default:
                Report("FLET1927",
                    $"L'instruction « {Describe(statement.Kind)} » n'existe pas dans un noyau GPU.", statement.Span);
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

    private KStmt? TranslateAssignment(AssignmentExpressionSyntax assignment)
    {
        string name = assignment.IdentifierToken.Text;
        if (Lookup(name) is not { } found)
        {
            if (_params.Any(p => p.Name == name))
                Report("FLET1929",
                    $"Le paramètre '{name}' est partagé par toutes les itérations : l'écrire serait une course.",
                    assignment.IdentifierToken.Span);
            else
                Report("FLET1930", $"'{name}' n'est pas déclaré.", assignment.IdentifierToken.Span);
            return null;
        }
        if (found.Depth < _parallelScopeDepth)
        {
            Report("FLET1929",
                $"'{name}' est déclarée hors de la boucle parallèle : toutes les itérations l'écriraient en même " +
                "temps (une course). Déclarez-la dans la boucle, ou écrivez le résultat dans une liste à l'indice " +
                "de l'itération.", assignment.IdentifierToken.Span);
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
        _ => Refuse($"L'affectation « {op.Text} » n'existe pas dans un noyau.", span)
    };

    private KStmt? TranslateStore(IndexAssignmentExpressionSyntax store)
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
        Report("FLET1930", "Dans un noyau, on indexe directement une liste reçue en paramètre.", receiver.Span);
        return null;
    }

    // ---- Expressions ---------------------------------------------------------------------------------------------

    private KExpr Refuse(string message, TextSpan span, string code = "FLET1930")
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
                    string => Refuse("Une chaîne n'existe pas sur le GPU.", literal.Span, "FLET1923"),
                    null => Refuse("`null` n'existe pas dans un noyau.", literal.Span),
                    _ => Refuse($"Le littéral « {literal.LiteralToken.Text} » n'existe pas dans un noyau.", literal.Span)
                };
            case InterpolatedStringExpressionSyntax interpolated:
                return Refuse("Une chaîne n'existe pas sur le GPU.", interpolated.Span, "FLET1923");
            case NameExpressionSyntax name:
            {
                string text = name.IdentifierToken.Text;
                if (Lookup(text) is { } found)
                    return new KLocalRef(found.Local.Type, found.Local);
                if (_params.FirstOrDefault(p => p.Name == text) is { } parameter)
                {
                    if (parameter.Type.IsList)
                        return Refuse($"La liste '{text}' s'utilise indexée (`{text}[i]`) ou par `{text}.length`.",
                            name.Span);
                    return new KParamRef(parameter.Type, parameter);
                }
                return Refuse(
                    $"'{text}' n'est ni un paramètre ni une locale de la fonction : un noyau ne lit pas les globales.",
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
                    Report("FLET1930", $"Le membre '{memberName}' n'existe pas dans un noyau (seul `liste.length`).",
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
                        return Refuse($"L'opérateur « {unary.OperatorToken.Text} » ne s'applique pas à {operand.Type}.",
                            unary.Span);
                }
            }
            case BinaryExpressionSyntax binary:
                return TranslateBinary(binary);
            case CallExpressionSyntax call:
                return TranslateCall(call);
            case AnonymousFunctionExpressionSyntax lambda:
                return Refuse("Une fonction anonyme (une closure) n'existe pas dans un noyau.", lambda.Span, "FLET1926");
            case ListExpressionSyntax or MapExpressionSyntax or GenericConstructionExpressionSyntax:
                return Refuse("Un noyau n'alloue rien : pas de liste, de map ni d'objet créés pendant le calcul.",
                    expression.Span, "FLET1924");
            case RangeExpressionSyntax:
                return Refuse("Un intervalle `a..b` n'existe que dans l'en-tête d'une boucle `for`.", expression.Span,
                    "FLET1924");
            case AssignmentExpressionSyntax or IndexAssignmentExpressionSyntax or MemberAssignmentExpressionSyntax:
                return Refuse("Une affectation est une instruction, pas une expression, dans un noyau.",
                    expression.Span);
            default:
                return Refuse($"La construction « {expression.Kind} » n'existe pas dans un noyau GPU.", expression.Span);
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
                return Refuse($"L'opérateur « {binary.OperatorToken.Text} » n'existe pas dans un noyau.",
                    binary.OperatorToken.Span);
        }
    }

    /// <summary>Le type commun de deux nombres : flottant s'il y en a un, sinon Int (Int32 et UInt32 seuls restent).</summary>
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
            return Refuse($"« {op} » ne s'applique pas à {left.Type} et {right.Type} dans un noyau.", span);
        return new KBinary(type, op, Coerce(left, type, span), Coerce(right, type, span));
    }

    private KExpr Comparison(KBinaryOp op, KExpr left, KExpr right, TextSpan span)
    {
        if (left.Type == KType.Bool && right.Type == KType.Bool && op is KBinaryOp.Eq or KBinaryOp.Ne)
            return new KBinary(KType.Bool, op, left, right);
        if (Promote(left.Type, right.Type) is not { } type)
            return Refuse($"On ne compare pas {left.Type} et {right.Type} dans un noyau.", span);
        return new KBinary(KType.Bool, op, Coerce(left, type, span), Coerce(right, type, span));
    }

    /// <summary>Conversion implicite permise par Froglet : entier → entier, entier → flottant. Jamais flottant → entier.</summary>
    private KExpr Coerce(KExpr value, KType target, TextSpan span)
    {
        if (value.Type == target)
            return value;
        if (target == KType.Bool || value.Type == KType.Bool)
            return Refuse($"Une valeur {value.Type} n'est pas un {target} : écrivez la comparaison.", span);
        if (value.Type.IsList)
            return Refuse("Une liste n'est pas un nombre.", span);
        if (value.Type.IsFloat && target.IsInteger)
            return Refuse($"Un flottant ne devient pas un {target} implicitement : écrivez `{target.Scalar}(…)`.", span);
        if (value is KConst c)
            return new KConst(target, target.IsInteger ? Math.Truncate(c.Value) : c.Value);
        return new KConvert(target, value);
    }

    private KExpr TranslateCall(CallExpressionSyntax call)
    {
        string? name = call.Target switch
        {
            NameExpressionSyntax n => n.IdentifierToken.Text,
            MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax { IdentifierToken.Text: "gpu" } } m =>
                m.NameToken.Text,
            _ => null
        };
        if (name is null || !(KBuiltins.Unary.Contains(name) || KBuiltins.Binary.Contains(name) ||
                              KBuiltins.IsConversion(name) || name == "clamp"))
        {
            ReportCall(call);
            return new KConst(KType.Int, 0);
        }
        if (call.Arguments.Any(argument => argument is NamedArgumentSyntax))
            return Refuse("Les fonctions intégrées d'un noyau prennent des arguments positionnels.", call.Span);
        List<KExpr> arguments = call.Arguments.Select(TranslateExpression).ToList();
        int expected = KBuiltins.Unary.Contains(name) || KBuiltins.IsConversion(name) ? 1 : name == "clamp" ? 3 : 2;
        if (arguments.Count != expected)
            return Refuse($"`{name}` prend {expected} argument(s).", call.Span);
        if (arguments.Any(a => !a.Type.IsNumeric))
            return Refuse($"`{name}` prend des nombres.", call.Span);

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
            Report("FLET1925", $"`{name}` s'appelle elle-même : la récursion n'existe pas sur le GPU.", call.Span);
        else if (name is "print" or "println" or "readLine" or "log" or "trace" or "sleep" or "now")
            Report("FLET1928",
                $"`{name}` fait une entrée-sortie, qui n'existe pas dans un noyau GPU : écrivez le résultat dans une " +
                "liste, et affichez-le après l'appel.", call.Span);
        else if (name is "spawn" or "send" or "ask" or "join" or "joinBlocking" or "await")
            Report("FLET1927", $"`{name}` (acteurs, workers, futures) n'existe pas dans un noyau.", call.Span);
        else if (name is not null && char.IsUpper(name[0]))
            Report("FLET1924", $"`{name}(…)` construit un objet : un noyau n'alloue rien.", call.Span);
        else
            Report("FLET1925",
                $"Un noyau n'appelle que les fonctions mathématiques intégrées (sqrt, sin, cos, tan, exp, log, pow, " +
                $"abs, floor, ceil, min, max, clamp) et les conversions ; `{name ?? "cet appel"}` n'en est pas une.",
                call.Span);
    }
}
