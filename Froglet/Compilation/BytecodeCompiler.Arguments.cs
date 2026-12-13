using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// Default parameter values and named arguments (Froglet 0.2, phase A3).
/// </summary>
/// <remarks>
/// <para>
/// Binding happens entirely at compile time. A call to a statically resolved Froglet function, method or constructor
/// is rewritten into an equivalent positional call whose arguments follow the parameter order, with every omitted
/// optional parameter filled by its default expression. The rest of the compiler, the bytecode and both backends
/// therefore never see a named argument or a missing argument.
/// </para>
/// <para>
/// Explicit arguments are evaluated once in source order before being loaded in parameter order.
/// Defaults are restricted to constant expressions (literals, a negated numeric literal, <c>null</c>,
/// and list or map literals of constants), so they can be compiled at any call site, and list or map defaults are
/// freshly allocated at every call.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    // A bound call remains positional, but carries the original evaluation order for code generation.
    private readonly Dictionary<CallExpressionSyntax, int[]> _argumentEvaluationOrders = new();

    /// <summary>Validates default values: constant, typed, after every required parameter, not on ref parameters.</summary>
    private void ValidateParameterDefaults(IReadOnlyList<ParameterSyntax> parameters, bool allowDefaults)
    {
        bool sawOptional = false;
        foreach (ParameterSyntax parameter in parameters)
        {
            if (parameter.DefaultValue is not { } defaultValue)
            {
                if (sawOptional)
                {
                    Report(
                        "FLET1296",
                        $"Required parameter '{parameter.Identifier.Text}' cannot follow a parameter with a default value.",
                        parameter.Span);
                }
                continue;
            }

            sawOptional = true;
            if (!allowDefaults)
            {
                Report("FLET1298", "Event handler parameters cannot declare default values.", defaultValue.Span);
                continue;
            }

            if (parameter.IsReference)
            {
                Report(
                    "FLET1298",
                    $"Ref parameter '{parameter.Identifier.Text}' cannot declare a default value.",
                    defaultValue.Span);
                continue;
            }

            if (!IsConstantDefault(defaultValue))
            {
                Report(
                    "FLET1295",
                    $"The default value of parameter '{parameter.Identifier.Text}' must be a constant expression " +
                    "(a literal, null, or a list or map of literals).",
                    defaultValue.Span);
                continue;
            }

            if (parameter.Type is null)
                continue;

            string defaultType = InferExpressionType(defaultValue);
            string parameterType = ResolveVisibleTypeName(_currentModule, parameter.Type.Name);
            if (!IsTypeAssignableTo(defaultType, parameterType) &&
                !IsCollectionLiteralAssignableTo(defaultValue, parameterType))
            {
                Report(
                    "FLET1216",
                    $"Default value for parameter '{parameter.Identifier.Text}' expects '{parameter.Type.Name}', " +
                    $"but received '{defaultType}'.",
                    defaultValue.Span);
            }
        }
    }

    /// <summary>
    /// Whether a list or map literal fits <paramref name="targetType"/> element by element, as it does in a typed
    /// declaration: <c>f([])</c> for a <c>List&lt;Int&gt;</c> parameter, whose literal alone is a <c>List&lt;Any&gt;</c>.
    /// </summary>
    private bool IsCollectionLiteralAssignableTo(ExpressionSyntax expression, string targetType)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;
        string target = targetType.EndsWith('?') ? targetType[..^1] : targetType;
        if (expression is ListExpressionSyntax list && FletTypeFacts.TryGetListElementType(target, out string elementType))
            return list.Elements.All(element => IsTypeAssignableTo(InferExpressionType(element), elementType));
        if (expression is MapExpressionSyntax map && FletTypeFacts.TryGetMapTypes(target, out string keyType, out string valueType))
        {
            return map.Entries.All(entry =>
                IsTypeAssignableTo(InferExpressionType(entry.Key), keyType) &&
                IsTypeAssignableTo(InferExpressionType(entry.Value), valueType));
        }
        return false;
    }

    private static bool IsConstantDefault(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax => true,
        ParenthesizedExpressionSyntax parenthesized => IsConstantDefault(parenthesized.Expression),
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.MinusToken or SyntaxKind.PlusToken } unary =>
            unary.Operand is LiteralExpressionSyntax { Value: long or double },
        ListExpressionSyntax list => list.Elements.All(IsConstantDefault),
        MapExpressionSyntax map => map.Entries.All(entry => IsConstantDefault(entry.Key) && IsConstantDefault(entry.Value)),
        _ => false
    };

    /// <summary>The number of parameters a call must supply explicitly.</summary>
    private static int CountRequiredParameters(IReadOnlyList<ParameterSyntax> parameters)
    {
        int required = 0;
        foreach (ParameterSyntax parameter in parameters)
        {
            if (!parameter.HasDefault)
                required++;
        }
        return required;
    }

    private static bool HasNamedArguments(IReadOnlyList<ExpressionSyntax> arguments) =>
        arguments.Any(argument => argument is NamedArgumentSyntax);

    /// <summary>
    /// Rewrites <paramref name="call"/> into a positional call in parameter order, filling omitted defaults.
    /// </summary>
    /// <remarks>
    /// Reports unknown, duplicate and out-of-order arguments. When the call supplies too many positional arguments
    /// they are kept, so the caller's arity check still reports them. A missing required argument is reported here;
    /// the returned call then has fewer arguments than parameters and the arity check stays silent for it.
    /// </remarks>
    private CallExpressionSyntax BindCallArguments(
        CallExpressionSyntax call,
        IReadOnlyList<ParameterSyntax> parameters,
        string calleeDescription,
        out bool reportedMissing)
    {
        reportedMissing = false;
        bool hasNamed = HasNamedArguments(call.Arguments);
        bool needsDefaults = call.Arguments.Count < parameters.Count &&
                             parameters.Skip(call.Arguments.Count).Any(parameter => parameter.HasDefault);
        if (!hasNamed && !needsDefaults)
            return call;

        ExpressionSyntax?[] bound = new ExpressionSyntax?[parameters.Count];
        List<ExpressionSyntax> extra = [];
        bool sawNamed = false;
        int position = 0;
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            if (argument is NamedArgumentSyntax named)
            {
                sawNamed = true;
                int index = IndexOfParameter(parameters, named.Name);
                if (index < 0)
                {
                    string? suggestion = SuggestName(
                        named.Name,
                        parameters.Select(parameter => parameter.Identifier.Text));
                    Report(
                        "FLET1290",
                        $"{calleeDescription} has no parameter named '{named.Name}'." +
                        (suggestion is null ? string.Empty : $" Did you mean '{suggestion}'?"),
                        named.NameToken.Span);
                    continue;
                }

                if (bound[index] is not null)
                {
                    Report(
                        "FLET1291",
                        $"Parameter '{named.Name}' of {calleeDescription} receives more than one argument.",
                        named.Span);
                    continue;
                }

                bound[index] = named.Expression;
                continue;
            }

            if (sawNamed)
            {
                Report(
                    "FLET1292",
                    "A positional argument cannot follow a named argument.",
                    argument.Span);
                continue;
            }

            if (position < bound.Length)
                bound[position] = argument;
            else
                extra.Add(argument);
            position++;
        }

        List<ExpressionSyntax> arguments = new(parameters.Count + extra.Count);
        for (int index = 0; index < parameters.Count; index++)
        {
            if (bound[index] is { } value)
            {
                arguments.Add(value);
                continue;
            }

            if (parameters[index].DefaultValue is { } defaultValue)
            {
                arguments.Add(defaultValue);
                continue;
            }

            Report(
                "FLET1293",
                $"{calleeDescription} is missing an argument for parameter '{parameters[index].Identifier.Text}'.",
                call.Span);
            reportedMissing = true;
            return new CallExpressionSyntax(
                call.Target,
                call.OpenParenthesisToken,
                arguments,
                call.CloseParenthesisToken);
        }

        arguments.AddRange(extra);
        CallExpressionSyntax result = new(call.Target, call.OpenParenthesisToken, arguments, call.CloseParenthesisToken);
        List<int> order = [];
        foreach (ExpressionSyntax supplied in call.Arguments)
        {
            ExpressionSyntax value = supplied is NamedArgumentSyntax named ? named.Expression : supplied;
            int index = arguments.FindIndex(argument => ReferenceEquals(argument, value));
            if (index >= 0 && !order.Contains(index))
                order.Add(index);
        }
        for (int index = 0; index < arguments.Count; index++)
        {
            if (!order.Contains(index))
                order.Add(index);
        }
        _argumentEvaluationOrders[result] = [.. order];
        return result;
    }

    /// <summary>Arity check that accounts for defaults: between the required count and the parameter count.</summary>
    private static bool IsArityValid(CallExpressionSyntax boundCall, IReadOnlyList<ParameterSyntax> parameters) =>
        boundCall.Arguments.Count >= CountRequiredParameters(parameters) &&
        boundCall.Arguments.Count <= parameters.Count;

    private static string DescribeExpectedArguments(IReadOnlyList<ParameterSyntax> parameters)
    {
        int required = CountRequiredParameters(parameters);
        return required == parameters.Count
            ? parameters.Count.ToString()
            : $"between {required} and {parameters.Count}";
    }

    /// <summary>
    /// Reports named arguments passed to a callee that cannot bind them (native functions, dynamic targets) and
    /// returns the call with plain positional expressions so compilation can continue.
    /// </summary>
    private CallExpressionSyntax RejectNamedArguments(CallExpressionSyntax call, string reason)
    {
        if (!HasNamedArguments(call.Arguments))
            return call;

        foreach (NamedArgumentSyntax named in call.Arguments.OfType<NamedArgumentSyntax>())
            Report("FLET1294", $"Named argument '{named.Name}' is not supported: {reason}", named.NameToken.Span);

        ExpressionSyntax[] positional = call.Arguments
            .Select(argument => argument is NamedArgumentSyntax named ? named.Expression : argument)
            .ToArray();
        return new CallExpressionSyntax(call.Target, call.OpenParenthesisToken, positional, call.CloseParenthesisToken);
    }

    /// <summary>A named argument reaching a callee that does not bind names (collections, events, dynamic values).</summary>
    private void CompileStrayNamedArgument(NamedArgumentSyntax named)
    {
        Report(
            "FLET1297",
            $"Named argument '{named.Name}' cannot be used here: only calls to Froglet functions, methods and " +
            "constructors accept named arguments.",
            named.Span);
        CompileExpression(named.Expression);
    }

    private static int IndexOfParameter(IReadOnlyList<ParameterSyntax> parameters, string name)
    {
        for (int index = 0; index < parameters.Count; index++)
        {
            if (parameters[index].Identifier.Text == name)
                return index;
        }
        return -1;
    }
}
