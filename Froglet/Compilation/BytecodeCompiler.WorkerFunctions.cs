using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// `worker fun(T): R` parameters (FROGLET_SPEC.md §10.6): a function a library may hand to another worker. The parameter
// accepts only what Worker.spawn accepts as its entry — a function declared at module scope, or a lambda written in the
// call — and the checks Worker.spawn makes on its entry (FLET1981, FLET1982, FLET1983) run at the call, where the
// function is written, not in the library. Inside the library the parameter is a worker function: it may be Worker.spawn's
// entry or argument, or a value sent on a WorkerChannel, and it crosses as its function and its captured consts.
internal sealed partial class BytecodeCompiler
{
    /// <summary>What a parameter declared with <c>worker</c> holds.</summary>
    private enum WorkerFunctionShape
    {
        None,

        /// <summary><c>f: worker fun(T): R</c>.</summary>
        Function,

        /// <summary><c>tasks: List&lt;worker fun(): R&gt;</c>: each element is one.</summary>
        FunctionList
    }

    /// <summary>What a worker-function expression is, by how the compiler knows what it captures.</summary>
    private enum WorkerFunctionKind
    {
        /// <summary>Not a worker function: any other function value, or not a function.</summary>
        None,

        /// <summary>A function declared at module scope: checked at this site.</summary>
        ModuleFunction,

        /// <summary>A lambda written here: checked at this site.</summary>
        Lambda,

        /// <summary>A worker parameter (or an element of a worker list): already checked where it was given.</summary>
        Parameter
    }

    /// <summary>The builder of each lambda compiled, so that a site can check what the one written there captures.</summary>
    private readonly Dictionary<AnonymousFunctionExpressionSyntax, FunctionBuilder> _lambdaBuilders =
        new(ReferenceEqualityComparer.Instance);

    private static WorkerFunctionShape GetWorkerShape(ParameterSyntax parameter) => parameter.Type switch
    {
        { IsWorker: true, IsNullable: false } => WorkerFunctionShape.Function,
        { BaseName: FletTypeFacts.List, IsNullable: false, TypeArguments: [{ IsWorker: true }] } =>
            WorkerFunctionShape.FunctionList,
        _ => WorkerFunctionShape.None
    };

    /// <summary>
    /// FLET1992: <c>worker</c> is written only on the type of a parameter, <c>worker fun(T): R</c> or
    /// <c>List&lt;worker fun(T): R&gt;</c>.
    /// </summary>
    private void ValidateWorkerTypePlacements()
    {
        ModuleState saved = _currentModule;
        foreach (ModuleState module in _modules.Values)
        {
            SyntaxNode root = module.Source.SyntaxTree.Root;
            HashSet<TypeReferenceSyntax> allowed = new(ReferenceEqualityComparer.Instance);
            foreach (ParameterSyntax parameter in root.DescendantsAndSelf().OfType<ParameterSyntax>())
            {
                switch (GetWorkerShape(parameter))
                {
                    case WorkerFunctionShape.Function:
                        allowed.Add(parameter.Type!);
                        break;
                    case WorkerFunctionShape.FunctionList:
                        allowed.Add(parameter.Type!.TypeArguments[0]);
                        break;
                }
            }
            foreach (TypeReferenceSyntax type in root.DescendantsAndSelf().OfType<TypeReferenceSyntax>())
            {
                if (!type.IsWorker || allowed.Contains(type))
                    continue;
                SetCurrentModule(module);
                Report("FLET1992",
                    "'worker' marks the type of a parameter that takes a function another worker may run: " +
                    "'f: worker fun(Int): Int' or 'tasks: List<worker fun(): Int>'. A variable, a field, a result or " +
                    "another type argument cannot hold one.", type.WorkerToken!.Span);
            }
        }
        SetCurrentModule(saved);
    }

    /// <summary>What <paramref name="expression"/> is as a worker function; <paramref name="function"/> names a module one.</summary>
    private WorkerFunctionKind ClassifyWorkerFunction(ExpressionSyntax expression, out FunctionBuilder? function)
    {
        function = null;
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return ClassifyWorkerFunction(parenthesized.Expression, out function);
            case AnonymousFunctionExpressionSyntax:
                return WorkerFunctionKind.Lambda;
            case NameExpressionSyntax name when TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol):
                return symbol!.Worker == WorkerFunctionShape.Function
                    ? WorkerFunctionKind.Parameter
                    : WorkerFunctionKind.None;
            case NameExpressionSyntax name when TryResolveFunction(name.IdentifierToken.Text, out function) &&
                                                function is { DeclaringClass: null }:
                return WorkerFunctionKind.ModuleFunction;
            case IndexExpressionSyntax { Receiver: NameExpressionSyntax list } when
                TryLookupVariable(list.IdentifierToken.Text, out VariableSymbol? listSymbol) &&
                listSymbol!.Worker == WorkerFunctionShape.FunctionList:
                return WorkerFunctionKind.Parameter;
            default:
                function = null;
                return WorkerFunctionKind.None;
        }
    }

    /// <summary>
    /// Records the checks a worker function written at this site needs, once its code is compiled: what a lambda
    /// captures (FLET1982), the statics its code reaches (FLET1983), and a module function's declared result.
    /// <paramref name="expression"/> has been compiled.
    /// </summary>
    private void RecordWorkerFunctionSite(ExpressionSyntax expression, WorkerFunctionKind kind, FunctionBuilder? function,
        string given)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;
        IReadOnlyList<ParameterSyntax>? parameters = null;
        switch (kind)
        {
            case WorkerFunctionKind.ModuleFunction when function is not null:
                parameters = function.Parameters;
                _workerSpawnSites.Add(new WorkerSpawnSite(function, _currentModule, expression.Span, false, given));
                break;
            case WorkerFunctionKind.Lambda when expression is AnonymousFunctionExpressionSyntax lambda &&
                                                _lambdaBuilders.TryGetValue(lambda, out FunctionBuilder? builder):
                parameters = lambda.Parameters;
                _workerSpawnSites.Add(new WorkerSpawnSite(builder, _currentModule, expression.Span, true, given));
                break;
        }
        if (parameters is not null && parameters.Any(parameter => parameter.IsReference))
        {
            Report("FLET1982", $"The function given to {given} cannot take a ref parameter: a reference would reach " +
                "into the memory of the runtime that wrote it.", expression.Span);
        }
    }

    /// <summary>
    /// An argument for a <c>worker</c> parameter: a function declared at module scope, a lambda written here, or the
    /// caller's own worker parameter (FLET1981 otherwise); for a <c>List&lt;worker fun&gt;</c>, a list written here of
    /// such functions, or the caller's own worker list.
    /// </summary>
    private void CompileWorkerFunctionArgument(ExpressionSyntax argument, ParameterSyntax parameter,
        WorkerFunctionShape shape, string? targetType)
    {
        string given = $"parameter '{parameter.Identifier.Text}'";
        if (shape == WorkerFunctionShape.Function)
        {
            WorkerFunctionKind kind = ClassifyWorkerFunction(argument, out FunctionBuilder? function);
            if (kind == WorkerFunctionKind.None)
                ReportNotAWorkerFunction(argument.Span, given);
            CompileValueArgument(argument, targetType);
            RecordWorkerFunctionSite(argument, kind, function, given);
            return;
        }

        if (argument is NameExpressionSyntax listName &&
            TryLookupVariable(listName.IdentifierToken.Text, out VariableSymbol? listSymbol) &&
            listSymbol!.Worker == WorkerFunctionShape.FunctionList)
        {
            CompileValueArgument(argument, targetType);
            return;
        }
        if (argument is not ListExpressionSyntax list)
        {
            Report("FLET1981",
                $"{Capitalize(given)} takes a list written in the call, '[fun() {{ ... }}, …]', of functions declared " +
                "at module scope or lambdas, so the compiler can check what each one captures; a list held in a " +
                "variable could hold any function.", argument.Span);
            CompileValueArgument(argument, targetType);
            return;
        }
        List<(ExpressionSyntax Element, WorkerFunctionKind Kind, FunctionBuilder? Function)> elements = [];
        foreach (ExpressionSyntax element in list.Elements)
        {
            WorkerFunctionKind kind = ClassifyWorkerFunction(element, out FunctionBuilder? function);
            if (kind == WorkerFunctionKind.None)
                ReportNotAWorkerFunction(element.Span, given);
            elements.Add((element, kind, function));
        }
        CompileValueArgument(argument, targetType);
        foreach ((ExpressionSyntax element, WorkerFunctionKind kind, FunctionBuilder? function) in elements)
            RecordWorkerFunctionSite(element, kind, function, given);
    }

    private void ReportNotAWorkerFunction(TextSpan span, string given) =>
        Report("FLET1981",
            $"{Capitalize(given)} runs on another worker: it takes a function declared at module scope or a lambda " +
            "written in the call, so the compiler can check what it captures and which statics it reaches; a " +
            "function held in a variable, or a method, could carry anything.", span);
}
