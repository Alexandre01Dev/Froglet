using Froglet.Bytecode;
using Froglet.Text;

namespace Froglet.Runtime;

// What std.plugins (Froglet/StandardLibrary/Plugins, Docs/froglet/plugins.md) needs of a machine: running one of its
// functions when another machine asks — the host calling into a plugin, or a plugin calling back into its host while
// the host waits for it — and calling a method of an object that lives on another machine.
public sealed partial class FletVirtualMachine
{
    /// <summary>
    /// Runs function <paramref name="functionId"/> with <paramref name="arguments"/> for another machine. When this
    /// machine is idle the call is a run of its own, bounded by <paramref name="instructionBudget"/>. When it is already
    /// running on this thread — it is the host, waiting inside a call to its plugin — the call runs on top of its stack,
    /// under what is left of the budget of the run in progress, as a function a native calls back does.
    /// </summary>
    internal FletExecutionResult RunFunctionFor(int functionId, ReadOnlySpan<FletValue> arguments, long instructionBudget)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if ((uint)functionId >= (uint)_module.Functions.Count)
            return FletExecutionResult.Failure(Error("FLET2404", $"No function {functionId} in this module."));
        FletFunction definition = _module.Functions[functionId];
        if (arguments.Length != definition.ParameterCount)
        {
            return FletExecutionResult.Failure(Error("FLET2029",
                $"'{definition.Name}' expects {definition.ParameterCount} argument(s), but received {arguments.Length}."));
        }

        if (Volatile.Read(ref _executionState) != 0)
        {
            if (Volatile.Read(ref _executionThreadId) != Environment.CurrentManagedThreadId)
                return FletExecutionResult.Failure(Error("FLET2030", "This machine is running on another thread."));
            return RunNested(functionId, arguments);
        }

        FletExecutionOptions options = new() { InstructionBudget = instructionBudget };
        BeginExecution(options);
        try
        {
            ResetExecutionState(clearGlobals: false);
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);
            Instruction call = new(OpCode.CallFlet, functionId, arguments.Length, new TextSpan(0, 0), 0);
            FletRuntimeError? error = EnterFunction(call, -1, out int entryPoint);
            if (error is not null)
                return FletExecutionResult.Failure(error, _executedInstructionCount);
            return ExecuteInstructions(entryPoint, options, stopOnRootReturn: true);
        }
        finally
        {
            EndExecution();
        }
    }

    private FletExecutionResult RunNested(int functionId, ReadOnlySpan<FletValue> arguments)
    {
        int stackBase = _stackPointer;
        int callFrameBase = _callFramePointer;
        int sourceIndex = _currentSourceIndex;
        FletValue? unhandled = _unhandledErrorValue;
        ExceptionHandler[] outerHandlers = _exceptionHandlers.ToArray();
        _exceptionHandlers.Clear();
        _unhandledErrorValue = null;
        long before = _executedInstructionCount;
        try
        {
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);
            Instruction call = new(OpCode.CallFlet, functionId, arguments.Length, new TextSpan(0, 0), sourceIndex);
            FletRuntimeError? error = EnterFunction(call, -1, out int entryPoint);
            if (error is not null)
                return FletExecutionResult.Failure(error);
            FletExecutionResult result = ExecuteInstructions(
                entryPoint, FletExecutionOptions.Default, stopOnRootReturn: true, callFrameBase);
            long spent = _executedInstructionCount - before;
            return result.IsSuccess
                ? FletExecutionResult.Success(result.Value, spent)
                : FletExecutionResult.Failure(result.Error!, spent);
        }
        finally
        {
            if (_stackPointer > stackBase)
                Array.Clear(_stack, stackBase, _stackPointer - stackBase);
            _stackPointer = stackBase;
            _callFramePointer = callFrameBase;
            _currentSourceIndex = sourceIndex;
            _unhandledErrorValue = unhandled;
            _exceptionHandlers.Clear();
            _exceptionHandlers.AddRange(outerHandlers);
        }
    }

    /// <summary>The module this machine runs.</summary>
    internal BytecodeModule LoadedModule => _module;

    /// <summary>A new object of <paramref name="classDefinition"/>, fields defaulted, its constructor not run.</summary>
    internal FletObject NewObjectFor(FletClass classDefinition) =>
        FletObject.Create(this, classDefinition, _nextObjectIdentity++);

    /// <summary>A fresh identity, for a value made for this machine by another (a proxy, a copied list).</summary>
    internal long NextIdentityFor() => _nextObjectIdentity++;

    internal FletValue ReadGlobalFor(int slot) => LoadGlobal(slot);

    internal void WriteGlobalFor(int slot, FletValue value) => StoreGlobal(slot, value);

    // A call on an object of another machine: its arguments leave this stack, the other machine runs the method, and
    // its result takes their place, as a native call's would.
    private FletRuntimeError? CallForeignMethod(
        FletForeignObject receiver,
        string methodName,
        int receiverIndex,
        Instruction instruction,
        int instructionPointer,
        out int entryPoint)
    {
        entryPoint = instructionPointer + 1;
        FletValue[] arguments = _stack.AsSpan(receiverIndex + 1, _stackPointer - receiverIndex - 1).ToArray();
        FletRuntimeError? failure = receiver.Invoker.Invoke(this, receiver, methodName, arguments, out FletValue result);
        Array.Clear(_stack, receiverIndex, _stackPointer - receiverIndex);
        _stackPointer = receiverIndex;
        if (failure is not null)
            return Error(failure.Code, failure.Message, instruction.Span);
        Push(result);
        return null;
    }
}
