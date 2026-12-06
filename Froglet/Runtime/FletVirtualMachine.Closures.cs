using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine : IFletCallbackInvoker
{
    // The public InvokeFunctionValue (FletVirtualMachine.Futures.cs) runs this, then the continuations it queued.
    private FletExecutionResult InvokeFunctionValueBody(
        FletValue function,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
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

    /// <summary>The failure of a function a native called (List.sort's comparator), on its way to ExecuteNativeMember.</summary>
    private FletThrownError? _callbackFailure;

    /// <summary>
    /// A function value called from inside a native member, while this machine is executing the call to that native
    /// (IFletObjectRuntime.CallFunction): List.sort's comparator. It runs on this machine's stack, above the native's
    /// arguments, the way a value method (InvokeObjectHook) runs.
    /// </summary>
    /// <remarks>
    /// The handlers of the code around the native are set aside while the function runs: a failure inside it may be
    /// caught by a <c>try</c> of its own, and otherwise ends the nested run, so that it comes back through the native
    /// call — which gives up — and is thrown again at the native's call site, where the program's own <c>try</c> sees
    /// the very value that was thrown (<see cref="NativeCallbackException"/>, <see cref="TryHandleThrownError(FletRuntimeError, out int)"/>).
    /// </remarks>
    FletValue IFletObjectRuntime.CallFunction(FletValue function, ReadOnlySpan<FletValue> arguments)
    {
        if (Volatile.Read(ref _executionState) == 0 ||
            Volatile.Read(ref _executionThreadId) != Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("A native calls Froglet functions only while the VM runs it.");
        }
        if (function.Kind != FletValueKind.Function || !ReferenceEquals(function.AsClosure().Owner, this))
            throw new NativeCallbackException(Thrown(Error(
                "FLET2028", "The called value is not a function belonging to this runtime.")));
        FletClosure closure = function.AsClosure();
        FletFunction definition = _module.Functions[closure.FunctionId];
        if (arguments.Length != definition.ParameterCount)
        {
            throw new NativeCallbackException(Thrown(Error("FLET2029",
                $"Function expects {definition.ParameterCount} argument(s), but received {arguments.Length}.")));
        }

        int stackBase = _stackPointer;
        int callFrameBase = _callFramePointer;
        int sourceIndex = _currentSourceIndex;
        FletValue? unhandled = _unhandledErrorValue;
        ExceptionHandler[] outerHandlers = _exceptionHandlers.ToArray();
        _exceptionHandlers.Clear();
        _unhandledErrorValue = null;
        try
        {
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);
            Instruction call = new(OpCode.CallFlet, closure.FunctionId, arguments.Length, new TextSpan(0, 0), sourceIndex);
            FletRuntimeError? error = EnterFunction(call, -1, out int entryPoint, closure);
            if (error is not null)
                throw new NativeCallbackException(Thrown(error));
            FletExecutionResult result = ExecuteInstructions(
                entryPoint, FletExecutionOptions.Default, stopOnRootReturn: true, callFrameBase);
            if (!result.IsSuccess)
            {
                FletThrownError thrown = _unhandledErrorValue is { } value
                    ? new FletThrownError(value, result.Error!)
                    : Thrown(result.Error!);
                throw new NativeCallbackException(thrown);
            }
            return result.Value;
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

    private static FletThrownError Thrown(FletRuntimeError error) => new(FletValue.FromError(error), error);

    /// <summary>A function a native called failed; ExecuteNativeMember throws the failure again at the native's call.</summary>
    private sealed class NativeCallbackException(FletThrownError thrown) : Exception(thrown.RuntimeError.Message)
    {
        public FletThrownError Thrown { get; } = thrown;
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
