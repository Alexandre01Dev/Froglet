using System.Collections.ObjectModel;
using System.Reflection;
using System.Reflection.Emit;

namespace Froglet.Compilation.Il;

/// <summary>A typed Froglet function compiled to a dynamic .NET method.</summary>
public sealed class FletIlCompiledFunction
{
    private readonly DynamicMethod _method;
    private readonly Type[] _parameterTypes;
    private readonly ReadOnlyCollection<Type> _readOnlyParameterTypes;
    private readonly Type _returnType;

    internal FletIlCompiledFunction(
        string name,
        DynamicMethod method,
        Type[] parameterTypes,
        Type returnType)
    {
        Name = name;
        _method = method;
        _parameterTypes = (Type[])parameterTypes.Clone();
        _readOnlyParameterTypes = Array.AsReadOnly(_parameterTypes);
        _returnType = returnType;
    }

    public string Name { get; }

    public IReadOnlyList<Type> ParameterTypes => _readOnlyParameterTypes;

    public Type ReturnType => _returnType;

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
            if (argument is null || argument.GetType() != _parameterTypes[index])
            {
                string actualType = argument?.GetType().Name ?? "null";
                throw new ArgumentException(
                    $"Argument {index + 1} of Froglet function '{Name}' must be " +
                    $"'{_parameterTypes[index].Name}', not '{actualType}'.",
                    nameof(arguments));
            }
        }

        return _method.Invoke(null, arguments);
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
}
