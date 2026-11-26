using System.Collections.ObjectModel;
using System.Reflection;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>A typed Froglet function compiled to a dynamic .NET method.</summary>
public sealed class FletIlCompiledFunction
{
    private readonly MethodInfo _method;
    private readonly Type[] _parameterTypes;
    private readonly ReadOnlyCollection<Type> _readOnlyParameterTypes;
    private readonly Type _returnType;
    private readonly FletIlInstructionBudget? _instructionBudget;

    internal FletIlCompiledFunction(
        string name,
        MethodInfo method,
        Type[] parameterTypes,
        Type returnType,
        FletIlInstructionBudget? instructionBudget)
    {
        Name = name;
        _method = method;
        _parameterTypes = (Type[])parameterTypes.Clone();
        _readOnlyParameterTypes = Array.AsReadOnly(_parameterTypes);
        _returnType = returnType;
        _instructionBudget = instructionBudget;
    }

    public string Name { get; }

    public IReadOnlyList<Type> ParameterTypes => _readOnlyParameterTypes;

    public Type ReturnType => _returnType;

    /// <summary>Gets whether the generated IL contains instruction-budget instrumentation.</summary>
    public bool HasInstructionBudget => _instructionBudget is not null;

    /// <summary>Gets the budgeted instruction count for the current or most recent invocation.</summary>
    public long ExecutedInstructionCount => _instructionBudget?.ExecutedInstructions ?? 0;

    /// <summary>Gets the configured instruction limit, or null for uninstrumented IL.</summary>
    public long? InstructionBudgetLimit => _instructionBudget?.Limit;

    /// <summary>The module's budget (one for all its functions), or null for uninstrumented IL.</summary>
    internal FletIlInstructionBudget? Budget => _instructionBudget;

    /// <summary>
    /// This function as a handler called each frame with one Float (its seconds) and returning nothing: a typed
    /// delegate over its entry (which starts the budget anew, as <see cref="Invoke"/> does), so that a call neither
    /// reflects nor allocates. False for any other signature.
    /// </summary>
    internal bool TryBindFrameHandler([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Action<double>? handler)
    {
        handler = null;
        if (_returnType != typeof(void) || _parameterTypes.Length != 1)
            return false;
        if (_parameterTypes[0] == typeof(double))
        {
            handler = _method.CreateDelegate<Action<double>>();
            return true;
        }
        if (_parameterTypes[0] == typeof(FletValue))
        {
            // An untyped parameter: the seconds as a Froglet value, as InvokeFletValues would pass them.
            Action<FletValue> dynamicHandler = _method.CreateDelegate<Action<FletValue>>();
            handler = seconds => dynamicHandler(FletValue.FromFloat(seconds));
            return true;
        }
        return false;
    }

    /// <summary>
    /// Invokes the compiled method through the tooling boundary. Runtime hot paths should create a typed delegate.
    /// </summary>
    public object? Invoke(params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length != _parameterTypes.Length)
        {
            throw new ArgumentException(
                $"Froglet function '{Name}' expects {_parameterTypes.Length} argument(s), " +
                $"but received {arguments.Length}.",
                nameof(arguments));
        }

        for (int index = 0; index < arguments.Length; index++)
        {
            object? argument = arguments[index];
            Type expectedType = _parameterTypes[index].IsByRef
                ? _parameterTypes[index].GetElementType()!
                : _parameterTypes[index];
            if ((argument is null && expectedType.IsValueType) ||
                (argument is not null && argument.GetType() != expectedType))
            {
                string actualType = argument?.GetType().Name ?? "null";
                throw new ArgumentException(
                    $"Argument {index + 1} of Froglet function '{Name}' must be " +
                    $"'{expectedType.Name}', not '{actualType}'.",
                    nameof(arguments));
            }
        }

        // Not wrapped: what the generated code throws reaches the caller as it is (a host out of memory included).
        return _method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null);
    }

    /// <summary>Invokes the generated function after converting Froglet values to its CLR signature.</summary>
    public object? InvokeFletValues(params FletValue[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length != _parameterTypes.Length)
        {
            throw new ArgumentException(
                $"Froglet function '{Name}' expects {_parameterTypes.Length} argument(s), " +
                $"but received {arguments.Length}.",
                nameof(arguments));
        }

        object?[] converted = new object?[arguments.Length];
        FletReferenceCell?[] references = new FletReferenceCell?[arguments.Length];
        for (int index = 0; index < arguments.Length; index++)
        {
            Type parameterType = _parameterTypes[index];
            if (!parameterType.IsByRef)
            {
                converted[index] = ConvertFletValue(arguments[index], parameterType);
                continue;
            }

            FletValue reference = arguments[index];
            if (reference.Kind != FletValueKind.Reference || reference.ReferenceKind != FletReferenceKind.External)
            {
                throw new ArgumentException(
                    $"Argument {index + 1} of Froglet function '{Name}' requires an external ref value.",
                    nameof(arguments));
            }
            FletReferenceCell cell = reference.ReferenceCell;
            references[index] = cell;
            converted[index] = ConvertFletValue(cell.Value, parameterType.GetElementType()!);
        }

        try
        {
            return Invoke(converted);
        }
        finally
        {
            for (int index = 0; index < references.Length; index++)
            {
                if (references[index] is not FletReferenceCell cell)
                    continue;
                object? value = converted[index];
                cell.Value = value is null ? FletValue.Null : IlNativeCallOperations.ToFletValue(value);
            }
        }
    }

    public TDelegate CreateDelegate<TDelegate>() where TDelegate : Delegate
    {
        MethodInfo invoke = typeof(TDelegate).GetMethod("Invoke")!;
        Type[] requestedParameters = invoke.GetParameters()
            .Select(parameter => parameter.ParameterType)
            .ToArray();
        if (invoke.ReturnType != _returnType || !requestedParameters.SequenceEqual(_parameterTypes))
        {
            throw new ArgumentException(
                $"Delegate '{typeof(TDelegate)}' does not match compiled Froglet function '{Name}'.",
                nameof(TDelegate));
        }

        return _method.CreateDelegate<TDelegate>();
    }

    internal static object? ConvertFletValue(FletValue value, Type targetType)
    {
        if (targetType == typeof(FletValue))
            return value;
        if (targetType == typeof(bool))
            return IlNativeCallOperations.ToClrValue(value, FletTypeFacts.Bool);
        if (targetType == typeof(string))
            return IlNativeCallOperations.ToClrValue(value, FletTypeFacts.String);
        if (targetType == typeof(object))
            return value.Kind == FletValueKind.Null ? null : value;

        FletNumericType? numericType = FletTypeFacts.NumericTypes
            .FirstOrDefault(candidate => candidate.ClrType == targetType);
        if (numericType is not null)
            return IlNativeCallOperations.ToClrValue(value, numericType.CanonicalName);

        throw new ArgumentException(
            $"Froglet function '{nameof(InvokeFletValues)}' cannot convert a value to '{targetType.Name}'.",
            nameof(targetType));
    }
}
