using Froglet.Bytecode;

namespace Froglet.Runtime;

public readonly struct FletMethodHandle
{
    private readonly FletObjectHandle _owner;
    private readonly FletMethod _method;

    internal FletMethodHandle(FletObjectHandle owner, FletMethod method)
    {
        _owner = owner;
        _method = method;
    }

    public string Name => _method.Name;

    public int ParameterCount => _method.ParameterCount;

    public string? ReturnTypeName => _method.ReturnTypeName;

    public FletExecutionResult Invoke(
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null) =>
        _owner.VirtualMachine.InvokeObjectMethod(_owner, _method, arguments, options);
}
