using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>Provides C# invocation of one static method owned by an exported Froglet type.</summary>
public readonly struct FletStaticMethodHandle
{
    private readonly FletTypeHandle _owner;
    private readonly FletMethod _method;

    internal FletStaticMethodHandle(FletTypeHandle owner, FletMethod method)
    {
        _owner = owner;
        _method = method;
    }

    /// <summary>Gets the Froglet method name.</summary>
    public string Name => _method.Name;

    /// <summary>Gets the required argument count.</summary>
    public int ParameterCount => _method.ParameterCount;

    /// <summary>Gets the optional declared Froglet return type.</summary>
    public string? ReturnTypeName => _method.ReturnTypeName;

    /// <summary>Invokes the static method in its owning runtime.</summary>
    public FletExecutionResult Invoke(
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null) =>
        _owner.Runtime.InvokeStaticMethod(_owner, _method, arguments, options);
}
