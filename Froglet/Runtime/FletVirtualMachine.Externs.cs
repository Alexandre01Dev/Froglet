using Froglet.Bytecode;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine
{
    /// <summary>
    /// A resolved extern: its address, its release function's (0 without <c>free</c>) and the stub for its
    /// signature, bound on first call.
    /// </summary>
    private sealed record ExternBinding(nint Address, nint Release, FletExternCalls.Stub Stub);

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
            if (!FletExternCalls.TryResolve(_host, _module, declaration, out nint address, out nint release,
                    out string? code, out string? message))
            {
                return Error(code!, message!, declaration.Span, declaration.SourceIndex);
            }
            binding = new ExternBinding(address, release, FletExternCalls.GetStub(declaration));
            _externBindings[instruction.Operand] = binding;
        }

        if (FletExternCalls.HasReferenceParameters(declaration))
            return ExecuteExternCallWithReferences(instruction, declaration, binding, argumentCount);

        FletValue result;
        try
        {
            result = FletExternCalls.Invoke(
                binding.Stub,
                binding.Address,
                declaration,
                _stack.AsSpan(_stackPointer - argumentCount, argumentCount),
                _module,
                binding.Release);
        }
        catch (FletExternContractException exception)
        {
            return Error("FLET2005", exception.Detail, instruction.Span);
        }
        catch (FletExternNullException exception)
        {
            return Error("FLET3105", exception.Detail, instruction.Span);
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

    /// <summary>
    /// An extern with <c>ref</c> parameters: each variable is read through its reference; a scalar or a pointer
    /// goes to the library in a cell, and what it left there is stored back through the reference — with the
    /// target's own contract, as an assignment through a ref has — once the call has returned.
    /// </summary>
    private FletRuntimeError? ExecuteExternCallWithReferences(
        Instruction instruction,
        FletExternFunction declaration,
        ExternBinding binding,
        int argumentCount)
    {
        int start = _stackPointer - argumentCount;
        FletValue[] references = _stack.AsSpan(start, argumentCount).ToArray();
        FletValue[] arguments = new FletValue[argumentCount];
        for (int index = 0; index < argumentCount; index++)
        {
            if (!declaration.Parameters[index].IsReference)
            {
                arguments[index] = references[index];
                continue;
            }
            // A ref list's variable is read the same way; its elements come back through the list itself.
            Push(references[index]);
            FletRuntimeError? loadError = ExecuteLoadReference(instruction);
            if (loadError is not null)
                return loadError;
            arguments[index] = Pop();
        }

        FletValue[] written = new FletValue[argumentCount];
        FletValue result;
        try
        {
            result = FletExternCalls.Invoke(
                binding.Stub,
                binding.Address,
                declaration,
                arguments,
                _module,
                binding.Release,
                written);
        }
        catch (FletExternContractException exception)
        {
            return Error("FLET2005", exception.Detail, instruction.Span);
        }
        catch (FletExternNullException exception)
        {
            return Error("FLET3105", exception.Detail, instruction.Span);
        }
        catch (OverflowException exception)
        {
            return Error("FLET2003",
                $"Extern function '{declaration.Name}' wrote a value outside the supported range: " +
                exception.Message,
                instruction.Span);
        }

        for (int index = 0; index < argumentCount; index++)
        {
            if (!declaration.Parameters[index].IsReference || declaration.Parameters[index].IsList)
                continue;
            Push(references[index]);
            Push(written[index]);
            FletRuntimeError? storeError = ExecuteStoreReference(instruction, preserveValue: false);
            if (storeError is not null)
                return storeError;
        }

        _stackPointer -= argumentCount;
        Push(result);
        return null;
    }
}
