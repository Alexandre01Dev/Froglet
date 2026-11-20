using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine : IFletCallbackInvoker
{
    /// <summary>
    /// Calls a function value this virtual machine built — a callback a native module was handed — once module
    /// initialization has completed. A value built by another runtime is refused with the code a Froglet call
    /// uses for the same mistake.
    /// </summary>
    /// <remarks>
    /// Call it from the thread that drains the host scheduler, between executions: a native function running
    /// inside this VM must not call back into it.
    /// </remarks>
    public FletExecutionResult InvokeFunctionValue(
        FletValue function,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        FletExecutionOptions executionOptions = ValidateOptions(options);
        if (!_isInitialized)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4001",
                "Module initialization must complete before function values can be invoked."));
        }

        if (function.Kind != FletValueKind.Function || !ReferenceEquals(function.AsClosure().Owner, this))
        {
            return FletExecutionResult.Failure(Error(
                "FLET2028",
                "The called value is not a function belonging to this runtime."));
        }

        FletClosure closure = function.AsClosure();
        FletFunction definition = _module.Functions[closure.FunctionId];
        if (arguments.Length != definition.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET2029",
                $"Function expects {definition.ParameterCount} argument(s), but received {arguments.Length}."));
        }

        BeginExecution(executionOptions);
        try
        {
            ResetExecutionState(clearGlobals: false);
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);

            Instruction call = new(OpCode.CallFlet, closure.FunctionId, arguments.Length, new TextSpan(0, 0), 0);
            FletRuntimeError? error = EnterFunction(call, -1, out int entryPoint, closure);
            if (error is not null)
                return FletExecutionResult.Failure(error, _executedInstructionCount);

            return ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
        }
        finally
        {
            EndExecution();
        }
    }

    private FletRuntimeError? ExecuteMakeClosure(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Functions.Count)
            return Error("FLET9008", "Closure references an unknown function.", instruction.Span);
        FletFunction function = _module.Functions[instruction.Operand];
        FletReferenceCell[] cells = new FletReferenceCell[function.Captures.Count];
        for (int index = 0; index < cells.Length; index++)
        {
            FletCapture capture = function.Captures[index];
            CallFrame? frame = _callFramePointer == 0 ? null : _callFrames[_callFramePointer - 1];
            FletReferenceCell? cell = capture.Source switch
            {
                FletCaptureSource.Global when (uint)capture.Slot < (uint)_globalCells.Length =>
                    _globalCells[capture.Slot],
                FletCaptureSource.Local when frame is { } localFrame &&
                    (uint)capture.Slot < (uint)localFrame.LocalCount => localFrame.LocalCells?[capture.Slot],
                FletCaptureSource.Upvalue when frame is { Upvalues: { } upvalues } &&
                    (uint)capture.Slot < (uint)upvalues.Length => upvalues[capture.Slot],
                _ => null
            };
            if (cell is null)
                return Error("FLET9012", "Invalid closure capture metadata.", instruction.Span);
            cells[index] = cell;
        }
        Push(FletValue.FromClosure(new FletClosure(this, instruction.Operand, function, cells)));
        return null;
    }

    private FletValue LoadGlobal(int slot) => _globalCells[slot]?.Value ?? _globals[slot];

    private void StoreGlobal(int slot, FletValue value)
    {
        if (_globalCells[slot] is { } cell)
            cell.Value = value;
        else
            _globals[slot] = value;
    }

    private void FreshGlobalCell(int slot)
    {
        FletReferenceCell? cell = _globalCells[slot];
        if (cell is null)
            throw new InvalidOperationException("Invalid captured global slot.");
        _globalCells[slot] = new FletReferenceCell(cell.Value);
    }

    private FletReferenceCell GetUpvalue(int slot)
    {
        if (_callFramePointer == 0 || _callFrames[_callFramePointer - 1].Upvalues is not { } cells ||
            (uint)slot >= (uint)cells.Length)
            throw new InvalidOperationException("Invalid upvalue slot.");
        return cells[slot];
    }

    private void FreshLocalCell(int slot)
    {
        CallFrame frame = GetCurrentCallFrame(slot);
        if (frame.LocalCells?[slot] is not { } cell)
            throw new InvalidOperationException("Invalid captured local slot.");
        frame.LocalCells[slot] = new FletReferenceCell(cell.Value);
    }

    private FletRuntimeError? ExecuteCallValue(Instruction instruction, int returnInstructionPointer, out int entryPoint)
    {
        entryPoint = 0;
        int count = instruction.Operand2;
        int targetIndex = _stackPointer - count - 1;
        if (targetIndex < 0)
            return Error("FLET9010", "Function call is missing a target or arguments.", instruction.Span);
        FletValue target = _stack[targetIndex];
        if (target.Kind != FletValueKind.Function || !ReferenceEquals(target.AsClosure().Owner, this))
            return Error("FLET2028", "The called value is not a function belonging to this runtime.", instruction.Span);
        FletClosure closure = target.AsClosure();
        FletFunction function = _module.Functions[closure.FunctionId];
        if (count != function.ParameterCount)
            return Error("FLET2029", $"Function expects {function.ParameterCount} argument(s), but received {count}.",
                instruction.Span);
        Array.Copy(_stack, targetIndex + 1, _stack, targetIndex, count);
        _stack[--_stackPointer] = FletValue.Null;
        Instruction call = new(OpCode.CallFlet, closure.FunctionId, count, instruction.Span, instruction.SourceIndex);
        return EnterFunction(call, returnInstructionPointer, out entryPoint, closure);
    }
}
