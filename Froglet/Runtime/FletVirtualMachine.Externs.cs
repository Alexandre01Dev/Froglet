using Froglet.Bytecode;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine
{
    /// <summary>A resolved extern: its address and the stub for its signature, bound on first call.</summary>
    private sealed record ExternBinding(nint Address, FletExternCalls.Stub Stub);

    private ExternBinding?[]? _externBindings;

    /// <summary>
    /// <see cref="OpCode.CallExtern"/>: resolves the extern on first call, then calls it with the arguments
    /// on top of the stack. A library or symbol that cannot be found is a Froglet error pointing at the
    /// declaration, and it is tried again on the next call rather than remembered, so a library installed
    /// while the program runs is picked up.
    /// </summary>
    private FletRuntimeError? ExecuteExternCall(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Externs.Count)
            return Error("FLET9032", $"Unknown extern function id '{instruction.Operand}'.", instruction.Span);

        FletExternFunction declaration = _module.Externs[instruction.Operand];
        int argumentCount = instruction.Operand2;
        if (argumentCount != declaration.Parameters.Count || argumentCount > _stackPointer)
        {
            return Error("FLET9032",
                $"Extern function '{declaration.Name}' was called with invalid argument metadata.",
                instruction.Span);
        }

        _externBindings ??= new ExternBinding?[_module.Externs.Count];
        ExternBinding? binding = _externBindings[instruction.Operand];
        if (binding is null)
        {
            if (!FletExternCalls.TryResolve(_host, _module, declaration, out nint address,
                    out string? code, out string? message))
            {
                return Error(code!, message!, declaration.Span, declaration.SourceIndex);
            }
            binding = new ExternBinding(address, FletExternCalls.GetStub(declaration));
            _externBindings[instruction.Operand] = binding;
        }

        FletValue result;
        try
        {
            result = FletExternCalls.Invoke(
                binding.Stub,
                binding.Address,
                declaration,
                _stack.AsSpan(_stackPointer - argumentCount, argumentCount),
                _module);
        }
        catch (FletExternContractException exception)
        {
            return Error("FLET2005", exception.Detail, instruction.Span);
        }
        catch (OverflowException exception)
        {
            return Error("FLET2003",
                $"Extern function '{declaration.Name}' returned a value outside the supported range: " +
                exception.Message,
                instruction.Span);
        }

        _stackPointer -= argumentCount;
        Push(result);
        return null;
    }
}
