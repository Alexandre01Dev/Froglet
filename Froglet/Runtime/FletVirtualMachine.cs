using Froglet.Bytecode;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Runtime;

public sealed partial class FletVirtualMachine : IFletRuntimeExports, IFletObjectRuntime, IFletRuntimeHandleOwner, IDisposable
{
    private readonly BytecodeModule _module;
    private readonly FletLoweredModule _loweredModule;
    private readonly FletHost _host;
    private readonly FletValue[] _globals;
    private readonly FletReferenceCell?[] _globalCells;
    private readonly NativeMemberCacheEntry[] _nativeMemberCaches;
    private readonly HashSet<(long Identity, string Method)> _activeObjectHooks = [];
    private readonly List<ExceptionHandler> _exceptionHandlers = [];
    private readonly List<FletThrownError> _caughtErrors = [];
    private FletValue[] _stack;
    private CallFrame[] _callFrames;
    private int _stackPointer;
    private int _callFramePointer;
    private int _currentSourceIndex;
    private long _nextObjectIdentity = 1;
    private long _objectHandleGeneration = 1;
    private long _activeInstructionBudget;
    private long _executedInstructionCount;
    private FletValue? _unhandledErrorValue;
    private bool _isInitialized;
    private int _executionState;
    private int _executionThreadId;
    private bool _isDisposed;

    public FletVirtualMachine(
        BytecodeModule module,
        FletHost host,
        int initialStackCapacity = 256,
        int initialCallFrameCapacity = 64)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _loweredModule = FletLoweredModule.Create(_module);
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialStackCapacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialCallFrameCapacity);

        _globals = new FletValue[module.GlobalNames.Count];
        _globalCells = new FletReferenceCell?[module.GlobalNames.Count];
        foreach (FletCapture capture in module.Functions.SelectMany(function => function.Captures))
        {
            if (capture.Source == FletCaptureSource.Global && (uint)capture.Slot < (uint)_globalCells.Length)
                _globalCells[capture.Slot] ??= new FletReferenceCell(FletValue.Null);
        }
        _nativeMemberCaches = new NativeMemberCacheEntry[module.Instructions.Count];
        _stack = new FletValue[initialStackCapacity];
        _callFrames = new CallFrame[initialCallFrameCapacity];
        InitializeFastPath();
    }

    public bool IsInitialized => _isInitialized;

    // The public Execute (FletVirtualMachine.Futures.cs) runs this, then the continuations it queued.
    private FletExecutionResult ExecuteModuleBody(FletExecutionOptions? options)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        FletExecutionOptions executionOptions = ValidateOptions(options);
        BeginExecution(executionOptions);
        try
        {
            ResetExecutionState(clearGlobals: true);
            _nextObjectIdentity = 1;
            _objectHandleGeneration++;
            _isInitialized = false;
            FletExecutionResult result = ExecuteInstructions(0, executionOptions, stopOnRootReturn: false);
            if (!result.IsSuccess && result.Error is not null)
                DispatchUnhandledError(result.Error, executionOptions, _unhandledErrorValue);
            _isInitialized = result.IsSuccess;
            return result;
        }
        finally
        {
            EndExecution();
        }
    }

    // The public InvokeEvent (FletVirtualMachine.Futures.cs) runs this, then the continuations it queued.
    private FletExecutionResult InvokeEventBody(
        string eventName,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        FletExecutionOptions executionOptions = ValidateOptions(options);
        if (!_isInitialized)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4001",
                "Module initialization must complete before events can be invoked.",
                new TextSpan(0, 0),
                0));
        }

        if (!_loweredModule.TryGetEventGroup(eventName, out FletLoweredEventGroup? eventGroup))
            return FletExecutionResult.Success(FletValue.Null);

        FletEventHandler firstEventHandler = eventGroup!.Handlers[0];
        if (arguments.Length != firstEventHandler.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4002",
                $"Event '{eventName}' expects {firstEventHandler.ParameterCount} argument(s), " +
                $"but received {arguments.Length}.",
                firstEventHandler.Span,
                firstEventHandler.SourceIndex));
        }

        BeginExecution(executionOptions);
        try
        {
            FletExecutionResult result = FletExecutionResult.Success(FletValue.Null);
            foreach (FletEventHandler eventHandler in eventGroup.Handlers)
            {
                ResetExecutionState(clearGlobals: false);
                for (int index = 0; index < arguments.Length; index++)
                    Push(arguments[index]);

                Instruction callInstruction = new(
                    OpCode.CallFlet,
                    eventHandler.FunctionId,
                    arguments.Length,
                    eventHandler.Span,
                    eventHandler.SourceIndex);
                FletRuntimeError? error = EnterFunction(callInstruction, -1, out int entryPoint);
                if (error is not null)
                    return FletExecutionResult.Failure(error, _executedInstructionCount);

                result = ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
                if (!result.IsSuccess)
                    break;
            }

            if (!result.IsSuccess && result.Error is not null &&
                !string.Equals(eventName, "runtime.error", StringComparison.Ordinal))
            {
                DispatchUnhandledError(result.Error, executionOptions, _unhandledErrorValue);
            }
            return result;
        }
        finally
        {
            EndExecution();
        }
    }

    public FletExecutionResult InvokeEvent(
        string eventName,
        FletExecutionOptions? options = null) =>
        InvokeEvent(eventName, ReadOnlySpan<FletValue>.Empty, options);

    // The public InvokeFunction (FletVirtualMachine.Futures.cs) runs this, then the continuations it queued.
    private FletExecutionResult InvokeFunctionBody(
        string functionName,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        FletExecutionOptions executionOptions = ValidateOptions(options);
        if (!_isInitialized)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4001",
                "Module initialization must complete before functions can be invoked.",
                new TextSpan(0, 0),
                0));
        }

        int functionId = -1;
        for (int index = 0; index < _module.Functions.Count; index++)
        {
            if (!string.Equals(_module.Functions[index].Name, functionName, StringComparison.Ordinal))
                continue;
            if (functionId >= 0)
            {
                return FletExecutionResult.Failure(Error(
                    "FLET4009",
                    $"Function name '{functionName}' is ambiguous.",
                    new TextSpan(0, 0),
                    0));
            }
            functionId = index;
        }

        if (functionId < 0)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4008",
                $"Froglet function '{functionName}' was not found.",
                new TextSpan(0, 0),
                0));
        }

        FletFunction function = _module.Functions[functionId];
        if (arguments.Length != function.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4010",
                $"Function '{functionName}' expects {function.ParameterCount} argument(s), " +
                $"but received {arguments.Length}.",
                new TextSpan(0, 0),
                0));
        }

        BeginExecution(executionOptions);
        try
        {
            ResetExecutionState(clearGlobals: false);
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);

            Instruction callInstruction = new(
                OpCode.CallFlet,
                functionId,
                arguments.Length,
                new TextSpan(0, 0),
                0);
            FletRuntimeError? error = EnterFunction(callInstruction, -1, out int entryPoint);
            if (error is not null)
                return FletExecutionResult.Failure(error);

            return ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
        }
        finally
        {
            EndExecution();
        }
    }

    /// <summary>Invokes a named Froglet function without arguments.</summary>
    public FletExecutionResult InvokeFunction(
        string functionName,
        FletExecutionOptions? options = null) =>
        InvokeFunction(functionName, ReadOnlySpan<FletValue>.Empty, options);

    private FletExecutionResult ExecuteInstructions(
        int startInstructionPointer,
        FletExecutionOptions options,
        bool stopOnRootReturn,
        int rootCallFrameDepth = 0)
    {
        long executedInstructionCount = _executedInstructionCount;

        try
        {
            for (int instructionPointer = startInstructionPointer;
                 instructionPointer < _module.Instructions.Count;
                 instructionPointer++)
            {
                // The fast path (FletVirtualMachine.Fast.cs) runs what it can prove will succeed and stops at
                // the first instruction it leaves to this loop, uncounted. With a debugger attached, which traps
                // on every instruction, it does not run at all: a breakpoint inside code it took would be stepped
                // over. (It also counts against the trap, which is zero then, so it could not run one anyway.)
                if (_fastPathEnabled && _debugger is null)
                {
                    if (RunFast(ref instructionPointer, ref executedInstructionCount, out FletExecutionResult fastResult))
                        return fastResult;
                    if (instructionPointer >= _module.Instructions.Count)
                        break;
                }

                Instruction instruction = _module.Instructions[instructionPointer];
                _currentSourceIndex = instruction.SourceIndex;
                executedInstructionCount = _executedInstructionCount;
                if (executedInstructionCount >= _instructionTrap &&
                    OnInstructionTrap(instructionPointer, instruction, executedInstructionCount) is { } trapped)
                {
                    return trapped;
                }

                // A trace of values reads the stack before the instructions it watches (the fast path leaves them here).
                if (_valueTrace is not null && IsTraced(instructionPointer))
                    _valueTrace.OnInstruction(instructionPointer, _callFramePointer);

                executedInstructionCount = ++_executedInstructionCount;
                FletRuntimeError? error;

                try
                {
                    switch (instruction.OpCode)
                    {
                    case OpCode.LoadConstant:
                        Push(_module.Constants[instruction.Operand]);
                        break;
                    case OpCode.LoadGlobal:
                        Push(LoadGlobal(instruction.Operand));
                        break;
                    case OpCode.StoreGlobal:
                        StoreGlobal(instruction.Operand, Pop());
                        break;
                    case OpCode.LoadLocal:
                        Push(LoadLocal(instruction.Operand));
                        break;
                    case OpCode.StoreLocal:
                        StoreLocal(instruction.Operand, Pop());
                        break;
                    case OpCode.CreateLocalReference:
                        error = ExecuteCreateLocalReference(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateGlobalReference:
                        error = ExecuteCreateGlobalReference(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateObjectFieldReference:
                        error = ExecuteCreateObjectFieldReference(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateNativePropertyReference:
                        error = ExecuteCreateNativePropertyReference(instructionPointer, instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateIndexReference:
                        error = ExecuteCreateIndexReference(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.LoadReference:
                        error = ExecuteLoadReference(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.StoreReference:
                        error = ExecuteStoreReference(instruction, preserveValue: true);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.StoreReferenceDiscard:
                        error = ExecuteStoreReference(instruction, preserveValue: false);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CheckType:
                        error = ExecuteTypeCheck(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.TypeIs:
                        error = ExecuteTypeIs(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CastType:
                        error = ExecuteCastType(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CopyValue:
                        Push(CopyValue(Pop()));
                        break;
                    case OpCode.Duplicate:
                        Push(PeekValue());
                        break;
                    case OpCode.Add:
                    case OpCode.Subtract:
                    case OpCode.Multiply:
                    case OpCode.Divide:
                    case OpCode.Remainder:
                        error = ExecuteBinary(instruction.OpCode, instruction.Span);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.Negate:
                        error = ExecuteNegate(instruction.Span);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.Not:
                        Push(FletValue.FromBoolean(!Pop().IsTruthy()));
                        break;
                    case OpCode.Equal:
                    case OpCode.NotEqual:
                        ExecuteEquality(instruction.OpCode);
                        break;
                    case OpCode.Less:
                    case OpCode.LessOrEqual:
                    case OpCode.Greater:
                    case OpCode.GreaterOrEqual:
                        error = ExecuteComparison(instruction.OpCode, instruction.Span);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.ToBoolean:
                        Push(FletValue.FromBoolean(Pop().IsTruthy()));
                        break;
                    case OpCode.Jump:
                        instructionPointer = instruction.Operand - 1;
                        break;
                    case OpCode.JumpIfFalse:
                        if (!Pop().IsTruthy())
                            instructionPointer = instruction.Operand - 1;
                        break;
                    case OpCode.MakeClosure:
                        error = ExecuteMakeClosure(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.LoadUpvalue:
                        Push(GetUpvalue(instruction.Operand).Value);
                        break;
                    case OpCode.StoreUpvalue:
                        GetUpvalue(instruction.Operand).Value = Pop();
                        break;
                    case OpCode.CreateUpvalueReference:
                        Push(FletValue.FromReferenceCell(GetUpvalue(instruction.Operand)));
                        break;
                    case OpCode.FreshLocalCell:
                        FreshLocalCell(instruction.Operand);
                        break;
                    case OpCode.FreshGlobalCell:
                        FreshGlobalCell(instruction.Operand);
                        break;
                    case OpCode.CallValue:
                        error = ExecuteCallValue(instruction, instructionPointer, out int valueEntryPoint);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        instructionPointer = valueEntryPoint - 1;
                        break;
                    case OpCode.CallFlet:
                        error = EnterFunction(instruction, instructionPointer, out int entryPoint);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        instructionPointer = entryPoint - 1;
                        break;
                    case OpCode.CallObjectMethod:
                        error = ExecuteObjectMethodCall(instruction, instructionPointer, out int objectEntryPoint);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        instructionPointer = objectEntryPoint - 1;
                        break;
                    case OpCode.CallNative:
                        error = ExecuteNativeCall(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CallExtern:
                        error = ExecuteExternCall(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateObject:
                        error = ExecuteCreateObject(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.MakeEnum:
                        error = ExecuteMakeEnum(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.IsEnumVariant:
                        error = ExecuteIsEnumVariant(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.GetEnumPayload:
                        error = ExecuteGetEnumPayload(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.MakeRecord:
                        error = ExecuteMakeRecord(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CopyRecord:
                        error = ExecuteCopyRecord(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.GetRecordField:
                        error = ExecuteGetRecordField(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.UpdateRecordField:
                        error = ExecuteUpdateRecordField(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateError:
                        error = ExecuteCreateError(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.GetObjectField:
                        error = ExecuteGetObjectField(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.SetObjectField:
                        error = ExecuteSetObjectField(instruction, allowReadOnly: false);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.InitializeObjectField:
                        error = ExecuteSetObjectField(instruction, allowReadOnly: true);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.CreateList:
                        error = ExecuteCreateList(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.AppendChildren:
                        error = ExecuteAppendChildren(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.CreateMap:
                        error = ExecuteCreateMap(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.CreateCollection:
                        error = ExecuteCreateCollection(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CreateFuture or OpCode.CompleteFuture or OpCode.CompletedFuture or OpCode.FutureThen:
                        error = ExecuteFutureInstruction(instruction);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.GetIndex:
                        error = ExecuteGetIndex(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.SetIndex:
                        error = ExecuteSetIndex(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.SliceList:
                        error = ExecuteSliceList(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.GetIterationVersion:
                        error = ExecuteGetIterationVersion(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.GetIterationCount:
                        error = ExecuteGetIterationCount(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.GetIterationItem:
                        error = ExecuteGetIterationItem(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.GetIterationValue:
                        error = ExecuteGetIterationValue(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.CheckRangeStep:
                        error = ExecuteCheckRangeStep(instruction);
                        if (error is not null)
                        {
                            throw new FletVmErrorException(error);
                        }
                        break;
                    case OpCode.EnterTry:
                        if ((uint)instruction.Operand2 >= (uint)_module.Constants.Count ||
                            _module.Constants[instruction.Operand2].Kind != FletValueKind.String)
                        {
                            throw new FletVmErrorException(Error(
                                "FLET9024",
                                "ENTER_TRY contains an invalid catch type.",
                                instruction.Span));
                        }
                        _exceptionHandlers.Add(new ExceptionHandler(
                            instruction.Operand,
                            _module.Constants[instruction.Operand2].AsString(),
                            _callFramePointer,
                            _stackPointer));
                        break;
                    case OpCode.LeaveTry:
                        if (_exceptionHandlers.Count == 0)
                        {
                            return FletExecutionResult.Failure(Error(
                                "FLET9024",
                                "LEAVE_TRY was executed without an active handler.",
                                instruction.Span), executedInstructionCount);
                        }
                        _exceptionHandlers.RemoveAt(_exceptionHandlers.Count - 1);
                        break;
                    case OpCode.LeaveCatch:
                        if (_caughtErrors.Count == 0)
                        {
                            return FletExecutionResult.Failure(Error(
                                "FLET9025",
                                "LEAVE_CATCH was executed without an active caught error.",
                                instruction.Span), executedInstructionCount);
                        }
                        _caughtErrors.RemoveAt(_caughtErrors.Count - 1);
                        break;
                    case OpCode.Throw:
                        if (instruction.Operand == 1 && _caughtErrors.Count == 0)
                        {
                            return FletExecutionResult.Failure(Error(
                                "FLET9026",
                                "A bare throw was executed without an active caught error.",
                                instruction.Span), executedInstructionCount);
                        }
                        FletThrownError thrown = instruction.Operand == 1
                            ? _caughtErrors[^1]
                            : CreateThrownError(Pop(), instruction.Span);
                        if (instruction.Operand == 1)
                            _caughtErrors.RemoveAt(_caughtErrors.Count - 1);
                        if (_debugger is not null)
                            NotifyDebuggerOfError(thrown, instructionPointer);
                        if (!TryHandleThrownError(thrown, out int catchInstructionPointer))
                        {
                            _unhandledErrorValue = thrown.Value;
                            return FletExecutionResult.Failure(thrown.RuntimeError, executedInstructionCount);
                        }
                        instructionPointer = catchInstructionPointer - 1;
                        break;
                    case OpCode.GetNativeProperty:
                        error = ExecuteNativeMember(
                            instructionPointer,
                            instruction,
                            NativeMemberKind.Property,
                            0);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.CallNativeMethod:
                        error = ExecuteNativeMember(
                            instructionPointer,
                            instruction,
                            NativeMemberKind.Method,
                            instruction.Operand2);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        break;
                    case OpCode.Return:
                        RemoveHandlersForCurrentFrame();
                        error = ReturnFromFunction(instruction, out int returnInstructionPointer);
                        if (error is not null)
                            throw new FletVmErrorException(error);
                        if (stopOnRootReturn &&
                            returnInstructionPointer == -1 &&
                            _callFramePointer == rootCallFrameDepth)
                        {
                            return FletExecutionResult.Success(Pop(), executedInstructionCount);
                        }
                        instructionPointer = returnInstructionPointer;
                        break;
                    case OpCode.Pop:
                        Pop();
                        break;
                    case OpCode.Halt:
                        return FletExecutionResult.Success(FletValue.Null, executedInstructionCount);
                        default:
                            return FletExecutionResult.Failure(Error(
                                "FLET9004",
                                $"Unknown opcode '{instruction.OpCode}'.",
                                instruction.Span), executedInstructionCount);
                    }
                }
                catch (FletVmErrorException exception)
                {
                    if (_debugger is not null)
                        NotifyDebuggerOfError(exception.Error, instructionPointer);
                    if (TryHandleThrownError(exception.Error, out int catchInstructionPointer))
                    {
                        instructionPointer = catchInstructionPointer - 1;
                        continue;
                    }

                    return FletExecutionResult.Failure(exception.Error, executedInstructionCount);
                }
            }
        }
        catch (FletObjectHookException exception)
        {
            return FletExecutionResult.Failure(exception.Error, _executedInstructionCount);
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or InvalidOperationException)
        {
            return FletExecutionResult.Failure(Error(
                "FLET9005",
                $"Invalid bytecode state: {exception.Message}",
                new TextSpan(0, 0)), _executedInstructionCount);
        }

        return FletExecutionResult.Failure(Error(
            "FLET9006",
            "Bytecode ended without HALT.",
            new TextSpan(_module.Source.Length, 0), 0), executedInstructionCount);
    }

    private void ResetExecutionState(bool clearGlobals)
    {
        Array.Clear(_stack, 0, _stackPointer);
        _stackPointer = 0;
        Array.Clear(_callFrames, 0, _callFramePointer);
        _callFramePointer = 0;
        _exceptionHandlers.Clear();
        _caughtErrors.Clear();
        _unhandledErrorValue = null;
        _callbackFailure = null;
        if (clearGlobals)
        {
            Array.Clear(_globals);
            for (int slot = 0; slot < _globalCells.Length; slot++)
            {
                if (_globalCells[slot] is not null)
                    _globalCells[slot] = new FletReferenceCell(FletValue.Null);
            }
        }
    }

    private void DispatchUnhandledError(
        FletRuntimeError error,
        FletExecutionOptions options,
        FletValue? errorValue = null)
    {
        if (!_loweredModule.TryGetEventGroup("runtime.error", out FletLoweredEventGroup? errorGroup))
            return;

        foreach (FletEventHandler handler in errorGroup!.Handlers)
        {
            if (handler.ParameterCount != 1)
                continue;

            ResetExecutionState(clearGlobals: false);
            Push(errorValue ?? FletValue.FromError(error));
            Instruction callInstruction = new(
                OpCode.CallFlet,
                handler.FunctionId,
                1,
                handler.Span,
                handler.SourceIndex);
            if (EnterFunction(callInstruction, -1, out int entryPoint) is not null)
                continue;

            FletExecutionResult result = ExecuteInstructions(entryPoint, options, stopOnRootReturn: true);
            if (!result.IsSuccess)
                return;
        }
    }

    private static FletExecutionOptions ValidateOptions(FletExecutionOptions? options)
    {
        FletExecutionOptions executionOptions = options ?? FletExecutionOptions.Default;
        if (executionOptions.InstructionBudget <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                executionOptions.InstructionBudget,
                "The instruction budget must be greater than zero.");
        }

        return executionOptions;
    }

    public bool TryGetGlobal(string name, out FletValue value)
    {
        for (int index = 0; index < _module.GlobalNames.Count; index++)
        {
            string globalName = _module.GlobalNames[index];
            if (!globalName.StartsWith("$local:", StringComparison.Ordinal) &&
                string.Equals(globalName, name, StringComparison.Ordinal))
            {
                value = LoadGlobal(index);
                return true;
            }
        }

        value = FletValue.Null;
        return false;
    }

    public bool TryGetExportedValue(string name, out FletValue value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_isInitialized)
            throw new InvalidOperationException("The Froglet VM has not completed initialization.");
        foreach (FletExportedGlobal exportedGlobal in _module.ExportedGlobals)
        {
            if (string.Equals(exportedGlobal.Name, name, StringComparison.Ordinal))
            {
                value = LoadGlobal(exportedGlobal.Slot);
                return true;
            }
        }

        value = FletValue.Null;
        return false;
    }

    public FletObjectHandle GetExportedObject(string name)
    {
        if (!TryGetExportedValue(name, out FletValue value))
            throw new KeyNotFoundException($"Froglet does not export a global named '{name}'.");
        if (value.Kind != FletValueKind.Object)
            throw new InvalidOperationException($"Exported global '{name}' is not a Froglet object.");

        return CreateObjectHandle(value.AsObject());
    }

    public FletTypeHandle GetExportedType(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_isInitialized)
            throw new InvalidOperationException("The Froglet VM has not completed initialization.");
        foreach (FletClass definition in _module.Classes)
        {
            if (definition.IsExported && string.Equals(definition.Name, name, StringComparison.Ordinal))
                return CreateTypeHandle(definition);
        }

        throw new KeyNotFoundException($"Froglet does not export a type named '{name}'.");
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("The Froglet VM cannot be disposed while it is executing."); // NOSONAR: disposing mid-run would free the state the running code uses; refusing is the contract

        _isDisposed = true;
        _isInitialized = false;
        _objectHandleGeneration++;
        DisposeTimers();
        ResetExecutionState(clearGlobals: true);
    }

    internal FletObjectHandle CreateObjectHandle(FletObject value) =>
        new(this, value, _objectHandleGeneration);

    internal FletTypeHandle CreateTypeHandle(FletClass definition) =>
        new(this, definition, _objectHandleGeneration);

    private bool IsHandleGenerationValid(long generation) =>
        !_isDisposed &&
        _isInitialized &&
        generation == _objectHandleGeneration;

    private void EnsureHandleAccess(long generation)
    {
        if (!IsHandleGenerationValid(generation))
            throw new InvalidOperationException("The Froglet runtime handle is no longer valid.");
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("Froglet handles cannot be accessed while the VM is executing.");
    }

    internal FletValue GetStaticFieldValue(FletStaticField field) =>
        CopyBoundaryValue(LoadGlobal(field.GlobalSlot));

    internal void SetStaticFieldValue(FletStaticField field, FletValue value)
    {
        if (field.TypeName is not null &&
            !IsRuntimeValueAssignableTo(value, field.RuntimeTypeName ?? field.TypeName))
        {
            throw new ArgumentException(
                $"Static field '{field.Name}' expects '{field.TypeName}', but received " +
                $"'{FletTypeFacts.GetTypeName(value)}'.",
                nameof(value));
        }
        if (field.TypeName is not null)
            value = StoreAs(value, field.RuntimeTypeName ?? field.TypeName);
        StoreGlobal(field.GlobalSlot, CopyBoundaryValue(value));
    }

    internal FletExecutionResult InvokeObjectMethod(
        FletObjectHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        if (!ReferenceEquals(owner.Runtime, this) || !IsHandleGenerationValid(owner.Generation))
            return FletExecutionResult.Failure(Error("FLET4005", "The Froglet object handle is invalid."));
        if (arguments.Length != method.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4006",
                $"Method '{method.Name}' expects {method.ParameterCount} argument(s), " +
                $"but received {arguments.Length}."));
        }
        if (Volatile.Read(ref _executionState) != 0)
            return FletExecutionResult.Failure(Error("FLET4007", "The Froglet VM is already executing."));

        FletExecutionOptions executionOptions = ValidateOptions(options);
        BeginExecution(executionOptions);
        try
        {
            ResetExecutionState(clearGlobals: false);
            Push(FletValue.FromObject(owner.Value));
            FletFunction function = _module.Functions[method.FunctionId];
            for (int index = 0; index < arguments.Length; index++)
            {
                FletValue argument = function.Parameters[index].IsReference
                    ? arguments[index]
                    : CopyValue(arguments[index]);
                Push(argument);
            }

            Instruction callInstruction = new(
                OpCode.CallFlet,
                method.FunctionId,
                arguments.Length + 1,
                new TextSpan(0, 0),
                0);
            FletRuntimeError? error = EnterFunction(callInstruction, -1, out int entryPoint);
            if (error is not null)
                return FletExecutionResult.Failure(error);

            return ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
        }
        finally
        {
            EndExecution();
        }
    }

    internal FletExecutionResult InvokeStaticMethod(
        FletTypeHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        if (!ReferenceEquals(owner.Runtime, this) || !IsHandleGenerationValid(owner.Generation))
            return FletExecutionResult.Failure(Error("FLET4011", "The Froglet type handle is invalid."));
        if (arguments.Length != method.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4012",
                $"Static method '{owner.Name}.{method.Name}' expects {method.ParameterCount} argument(s), " +
                $"but received {arguments.Length}."));
        }
        if (Volatile.Read(ref _executionState) != 0)
            return FletExecutionResult.Failure(Error("FLET4007", "The Froglet VM is already executing."));

        FletExecutionOptions executionOptions = ValidateOptions(options);
        BeginExecution(executionOptions);
        try
        {
            ResetExecutionState(clearGlobals: false);
            FletFunction function = _module.Functions[method.FunctionId];
            for (int index = 0; index < arguments.Length; index++)
            {
                FletValue argument = function.Parameters[index].IsReference
                    ? arguments[index]
                    : CopyValue(arguments[index]);
                Push(argument);
            }

            Instruction callInstruction = new(
                OpCode.CallFlet,
                method.FunctionId,
                arguments.Length,
                new TextSpan(0, 0),
                0);
            FletRuntimeError? error = EnterFunction(callInstruction, -1, out int entryPoint);
            if (error is not null)
                return FletExecutionResult.Failure(error);

            return ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
        }
        finally
        {
            EndExecution();
        }
    }

    internal bool AreObjectsEqual(FletObject left, FletObject right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (!ReferenceEquals(left.Owner, right.Owner) ||
            left.ClassDefinition.Id != right.ClassDefinition.Id)
        {
            return false;
        }

        FletMethod? method = left.ClassDefinition.FindMethod("equals");
        if (method is null)
            return left.ClassDefinition.IsStruct && left.FieldValues.SequenceEqual(right.FieldValues);

        FletValue result = InvokeObjectHook(left, method, [FletValue.FromObject(right)]);
        return result.AsBoolean();
    }

    internal int GetObjectHashCode(FletObject value)
    {
        FletMethod? method = value.ClassDefinition.FindMethod("hashCode");
        if (method is null)
        {
            if (!value.ClassDefinition.IsStruct)
                return StableIdentityHash(value.Identity);
            // Deterministic, like every Froglet value hash (FletHashing), so a struct key orders a PersistentMap alike
            // in every run.
            int structuralHash = FletHashing.Seed(FletValueKind.Object);
            foreach (FletValue field in value.FieldValues)
                structuralHash = FletHashing.Combine(structuralHash, field.GetHashCode());
            return structuralHash;
        }

        long hash = InvokeObjectHook(value, method, []).AsInteger();
        return unchecked((int)(hash ^ (hash >> 32)));
    }

    internal string GetObjectDisplayString(FletObject value, FletValueDisplayContext context, int depth)
    {
        FletMethod? method = value.ClassDefinition.FindMethod("toString");
        if (method is null)
        {
            if (value.ClassDefinition.IsStruct)
                return FletValue.FormatObjectFields(value.ClassDefinition.Name, value.FieldValues, context, depth);
            return context.Append($"<{value.ClassDefinition.Name} #{value.Identity}>");
        }
        return InvokeObjectHook(value, method, []).ToDisplayString(context, depth);
    }

    bool IFletObjectRuntime.AreObjectsEqual(FletObject left, FletObject right) => AreObjectsEqual(left, right);

    int IFletObjectRuntime.GetObjectHashCode(FletObject value) => GetObjectHashCode(value);

    string IFletObjectRuntime.GetObjectDisplayString(
        FletObject value, FletValueDisplayContext context, int depth) =>
        GetObjectDisplayString(value, context, depth);

    FletValue IFletObjectRuntime.CreateDefaultList(FletListForm form) =>
        FletValue.FromList(FletList.CreateEmpty(_nextObjectIdentity++, form));

    FletValue IFletObjectRuntime.CreateDefaultMap() =>
        FletValue.FromMap(new FletMap(_nextObjectIdentity++, []));

    FletValue IFletObjectRuntime.AdoptList(FletValue[] ownedItems) =>
        FletValue.FromList(FletList.Adopt(_nextObjectIdentity++, ownedItems));

    FletValue IFletObjectRuntime.AdoptIntegerList(long[] ownedItems) =>
        FletValue.FromList(FletList.AdoptIntegers(_nextObjectIdentity++, ownedItems));

    FletValue IFletObjectRuntime.AdoptByteList(byte[] ownedBytes) =>
        FletValue.FromList(FletList.AdoptBytes(_nextObjectIdentity++, ownedBytes));

    BytecodeModule IFletObjectRuntime.Module => _module;

    FletValue IFletObjectRuntime.CreateEmptyCollection(FletValueKind kind) =>
        TryCreateEmptyCollection(kind, out FletValue created)
            ? created
            : throw new InvalidOperationException($"'{kind}' is not an element collection.");

    private bool TryCreateEmptyCollection(FletValueKind kind, out FletValue created) =>
        FletCollectionFactory.TryCreateEmpty(kind, _nextObjectIdentity++, out created);

    // Operand: the collection's FletValueKind. Operand2: 1 when a source value is on the stack to build from.
    private FletRuntimeError? ExecuteCreateCollection(Instruction instruction)
    {
        FletValueKind kind = (FletValueKind)instruction.Operand;
        if (instruction.Operand2 == 1 && FletCollectionFactory.AcceptsSource(kind))
        {
            if (!FletCollectionFactory.TryCreateFrom(kind, Pop(), out FletValue built, out var failure))
                return Error(failure!.Value.Code, failure.Value.Message, instruction.Span);
            Push(built);
            return null;
        }
        if (instruction.Operand2 != 0 || !TryCreateEmptyCollection(kind, out FletValue created))
        {
            return Error(
                "FLET9032",
                "Collection bytecode names a kind or a source count that no collection accepts.",
                instruction.Span);
        }
        Push(created);
        return null;
    }

    FletValue IFletObjectRuntime.CopyValue(FletValue value) => CopyValue(value);

    internal FletValue CopyBoundaryValue(FletValue value) => CopyValue(value);

    long IFletRuntimeHandleOwner.HandleGeneration => _objectHandleGeneration;

    bool IFletRuntimeHandleOwner.IsHandleValid(long generation) => IsHandleGenerationValid(generation);

    void IFletRuntimeHandleOwner.EnsureHandleAccess(long generation) => EnsureHandleAccess(generation);

    FletObjectHandle IFletRuntimeHandleOwner.CreateObjectHandle(FletObject value) => CreateObjectHandle(value);

    FletValue IFletRuntimeHandleOwner.CopyBoundaryValue(FletValue value) => CopyBoundaryValue(value);

    bool IFletRuntimeHandleOwner.IsRuntimeValueAssignableTo(FletValue value, string typeName) =>
        IsRuntimeValueAssignableTo(value, typeName);

    FletValue IFletRuntimeHandleOwner.StoreAs(FletValue value, string typeName) => StoreAs(value, typeName);

    FletValue IFletRuntimeHandleOwner.GetStaticFieldValue(FletStaticField field) => GetStaticFieldValue(field);

    void IFletRuntimeHandleOwner.SetStaticFieldValue(FletStaticField field, FletValue value) =>
        SetStaticFieldValue(field, value);

    FletExecutionResult IFletRuntimeHandleOwner.InvokeObjectMethod(
        FletObjectHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options) =>
        InvokeObjectMethod(owner, method, arguments, options);

    FletExecutionResult IFletRuntimeHandleOwner.InvokeStaticMethod(
        FletTypeHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options) =>
        InvokeStaticMethod(owner, method, arguments, options);

    private FletValue CopyValue(FletValue value) =>
        value.Kind == FletValueKind.Object && value.AsObject().ClassDefinition.IsStruct
            ? FletValue.FromObject(value.AsObject().Copy(_nextObjectIdentity++))
            : value;

    private FletValue InvokeObjectHook(
        FletObject receiver,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments)
    {
        bool ownsExecution = Volatile.Read(ref _executionState) == 0;
        if (!ownsExecution && Volatile.Read(ref _executionThreadId) != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Froglet value methods cannot run concurrently with the VM.");
        int stackBase = _stackPointer;
        int callFrameBase = _callFramePointer;
        int sourceIndex = _currentSourceIndex;
        (long Identity, string Method) hookKey = (receiver.Identity, method.Name);
        if (!_activeObjectHooks.Add(hookKey))
        {
            throw new FletObjectHookException(Error(
                "FLET2601",
                $"Value method '{receiver.ClassDefinition.Name}.{method.Name}' called itself recursively."));
        }

        if (ownsExecution)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (!_isInitialized)
            {
                _activeObjectHooks.Remove(hookKey);
                throw new InvalidOperationException("Froglet value methods require an initialized VM.");
            }
            BeginExecution(FletExecutionOptions.Default);
            ResetExecutionState(clearGlobals: false);
            stackBase = 0;
            callFrameBase = 0;
        }

        try
        {
            Push(FletValue.FromObject(receiver));
            for (int index = 0; index < arguments.Length; index++)
                Push(arguments[index]);

            Instruction callInstruction = new(
                OpCode.CallFlet,
                method.FunctionId,
                arguments.Length + 1,
                new TextSpan(0, 0),
                0);
            FletRuntimeError? error = EnterFunction(callInstruction, -1, out int entryPoint);
            if (error is not null)
                throw new FletObjectHookException(error);

            FletExecutionResult result = ExecuteInstructions(
                entryPoint,
                FletExecutionOptions.Default,
                stopOnRootReturn: true,
                callFrameBase);
            if (!result.IsSuccess)
                throw new FletObjectHookException(result.Error!);
            return result.Value;
        }
        finally
        {
            if (_stackPointer > stackBase)
                Array.Clear(_stack, stackBase, _stackPointer - stackBase);
            _stackPointer = stackBase;
            _callFramePointer = callFrameBase;
            _currentSourceIndex = sourceIndex;
            _activeObjectHooks.Remove(hookKey);
            if (ownsExecution)
                EndExecution();
        }
    }

    private static int StableIdentityHash(long identity) => unchecked((int)(identity ^ (identity >> 32)));

    private void BeginExecution(FletExecutionOptions options)
    {
        if (Interlocked.CompareExchange(ref _executionState, 1, 0) != 0)
            throw new InvalidOperationException("The Froglet VM is already executing.");
        Volatile.Write(ref _executionThreadId, Environment.CurrentManagedThreadId);
        _activeInstructionBudget = options.InstructionBudget;
        _activeAllocationBudget = Math.Max(0, options.AllocationBudget);
        _allocatedAtStart = _activeAllocationBudget > 0 ? GC.GetAllocatedBytesForCurrentThread() : 0;
        _executedInstructionCount = 0;
        ArmInstructionTrap();
    }

    private void EndExecution()
    {
        _debugger?.OnExecutionEnded();
        Volatile.Write(ref _executionThreadId, 0);
        Volatile.Write(ref _executionState, 0);
    }

    private FletRuntimeError Error(string code, string message) =>
        Error(code, message, new TextSpan(0, 0), 0);

    private FletRuntimeError? ExecuteBinary(OpCode opCode, TextSpan span)
    {
        FletValue right = Pop();
        FletValue left = Pop();

        if (opCode == OpCode.Add && left.Kind == FletValueKind.String && right.Kind == FletValueKind.String)
        {
            Push(FletValue.FromString(left.AsString() + right.AsString()));
            return null;
        }

        if (left.Kind == FletValueKind.Length || right.Kind == FletValueKind.Length)
            return ExecuteLengthBinary(opCode, left, right, span);

        if (!IsNumber(left) || !IsNumber(right))
        {
            return Error("FLET2001",
                $"Operator '{Display(opCode)}' requires numeric operands, found {left.Kind} and {right.Kind}.",
                span);
        }

        if (opCode is OpCode.Divide or OpCode.Remainder && right.AsFloat() == 0)
            return Error("FLET2002", "Division by zero.", span);

        try
        {
            if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
            {
                long leftInteger = left.AsInteger();
                long rightInteger = right.AsInteger();
                long integerResult = opCode switch
                {
                    OpCode.Add => checked(leftInteger + rightInteger),
                    OpCode.Subtract => checked(leftInteger - rightInteger),
                    OpCode.Multiply => checked(leftInteger * rightInteger),
                    OpCode.Divide => checked(leftInteger / rightInteger),
                    OpCode.Remainder => leftInteger % rightInteger,
                    _ => throw new InvalidOperationException($"Unsupported numeric opcode '{opCode}'.")
                };
                Push(FletValue.FromInteger(integerResult));
                return null;
            }

            double leftFloat = left.AsFloat();
            double rightFloat = right.AsFloat();
            double floatResult = opCode switch
            {
                OpCode.Add => leftFloat + rightFloat,
                OpCode.Subtract => leftFloat - rightFloat,
                OpCode.Multiply => leftFloat * rightFloat,
                OpCode.Divide => leftFloat / rightFloat,
                OpCode.Remainder => leftFloat % rightFloat,
                _ => throw new InvalidOperationException($"Unsupported numeric opcode '{opCode}'.")
            };
            Push(FletValue.FromFloat(floatResult));
            return null;
        }
        catch (OverflowException)
        {
            return Error("FLET2003", "Integer arithmetic overflow.", span);
        }
    }

    private FletRuntimeError? ExecuteLengthBinary(OpCode opCode, FletValue left, FletValue right, TextSpan span)
    {
        if (left.Kind == FletValueKind.Length && right.Kind == FletValueKind.Length &&
            opCode is OpCode.Add or OpCode.Subtract)
        {
            Length leftLength = left.AsLength();
            Length rightLength = right.AsLength();
            if (leftLength.Unit != rightLength.Unit)
            {
                return Error(
                    "FLET2001",
                    $"Length arithmetic requires matching units, found '{leftLength.UnitText}' and " +
                    $"'{rightLength.UnitText}'.",
                    span);
            }

            double result = opCode == OpCode.Add
                ? leftLength.Value + rightLength.Value
                : leftLength.Value - rightLength.Value;
            if (!double.IsFinite(result))
                return Error("FLET2003", "Length arithmetic overflow.", span);
            Push(FletValue.FromLength(new Length(result, leftLength.Unit)));
            return null;
        }

        if (left.Kind == FletValueKind.Length && IsNumber(right) &&
            opCode is OpCode.Multiply or OpCode.Divide)
        {
            double scalar = right.AsFloat();
            if (opCode == OpCode.Divide && scalar == 0)
                return Error("FLET2002", "Division by zero.", span);
            Length length = left.AsLength();
            double result = opCode == OpCode.Multiply ? length.Value * scalar : length.Value / scalar;
            if (!double.IsFinite(result))
                return Error("FLET2003", "Length arithmetic overflow.", span);
            Push(FletValue.FromLength(new Length(result, length.Unit)));
            return null;
        }

        if (right.Kind == FletValueKind.Length && IsNumber(left) && opCode == OpCode.Multiply)
        {
            Length length = right.AsLength();
            double result = left.AsFloat() * length.Value;
            if (!double.IsFinite(result))
                return Error("FLET2003", "Length arithmetic overflow.", span);
            Push(FletValue.FromLength(new Length(result, length.Unit)));
            return null;
        }

        return Error(
            "FLET2001",
            $"Operator '{Display(opCode)}' is not defined for '{FletTypeFacts.GetTypeName(left)}' and " +
            $"'{FletTypeFacts.GetTypeName(right)}'.",
            span);
    }

    private FletRuntimeError? ExecuteNegate(TextSpan span)
    {
        FletValue value = Pop();
        try
        {
            switch (value.Kind)
            {
                case FletValueKind.Length:
                {
                    Length length = value.AsLength();
                    Push(FletValue.FromLength(new Length(-length.Value, length.Unit)));
                    return null;
                }
                case FletValueKind.Integer:
                    Push(FletValue.FromInteger(checked(-value.AsInteger())));
                    return null;
                case FletValueKind.Float:
                    Push(FletValue.FromFloat(-value.AsFloat()));
                    return null;
                default:
                    return Error("FLET2001", $"Unary '-' requires a number, found {value.Kind}.", span);
            }
        }
        catch (OverflowException)
        {
            return Error("FLET2003", "Integer arithmetic overflow.", span);
        }
    }

    private void ExecuteEquality(OpCode opCode)
    {
        FletValue right = Pop();
        FletValue left = Pop();
        bool areEqual = left == right;
        Push(FletValue.FromBoolean(opCode == OpCode.Equal ? areEqual : !areEqual));
    }

    private FletRuntimeError? ExecuteComparison(OpCode opCode, TextSpan span)
    {
        FletValue right = Pop();
        FletValue left = Pop();
        if (left.Kind == FletValueKind.Length && right.Kind == FletValueKind.Length)
        {
            Length leftLength = left.AsLength();
            Length rightLength = right.AsLength();
            if (leftLength.Unit != rightLength.Unit)
            {
                return Error("FLET2001", "Length comparison requires matching units.", span);
            }
            Push(FletValue.FromBoolean(opCode switch
            {
                OpCode.Less => leftLength.Value < rightLength.Value,
                OpCode.LessOrEqual => leftLength.Value <= rightLength.Value,
                OpCode.Greater => leftLength.Value > rightLength.Value,
                OpCode.GreaterOrEqual => leftLength.Value >= rightLength.Value,
                _ => throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.")
            }));
            return null;
        }
        if (!IsNumber(left) || !IsNumber(right))
        {
            return Error("FLET2001",
                $"Operator '{Display(opCode)}' requires numeric operands, found {left.Kind} and {right.Kind}.",
                span);
        }

        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
        {
            // Two Ints compare as Ints: beyond 2^53 two of them can round to one double.
            long leftInteger = left.AsInteger();
            long rightInteger = right.AsInteger();
            Push(FletValue.FromBoolean(opCode switch
            {
                OpCode.Less => leftInteger < rightInteger,
                OpCode.LessOrEqual => leftInteger <= rightInteger,
                OpCode.Greater => leftInteger > rightInteger,
                OpCode.GreaterOrEqual => leftInteger >= rightInteger,
                _ => throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.")
            }));
            return null;
        }

        // An Int against a Float compares as two doubles, as C# and C compare a long with a double.
        double leftValue = left.AsFloat();
        double rightValue = right.AsFloat();
        bool result = opCode switch
        {
            OpCode.Less => leftValue < rightValue,
            OpCode.LessOrEqual => leftValue <= rightValue,
            OpCode.Greater => leftValue > rightValue,
            OpCode.GreaterOrEqual => leftValue >= rightValue,
            _ => throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.")
        };
        Push(FletValue.FromBoolean(result));
        return null;
    }

    private FletRuntimeError? ExecuteNativeCall(Instruction instruction)
    {
        NativeFunctionDescriptor function = _host.GetFunction(instruction.Operand);
        int argumentCount = instruction.Operand2;
        if (argumentCount > _stackPointer)
            return Error("FLET9007", "Native call requires more arguments than the stack contains.", instruction.Span);

        ReadOnlySpan<FletValue> arguments = _stack.AsSpan(_stackPointer - argumentCount, argumentCount);
        FletRuntimeError? bridgeError = PrepareNativeReferenceArguments(
            function.Parameters,
            hiddenArguments: 0,
            arguments,
            instruction,
            out FletValue[]? bridgedArguments,
            out List<(FletValue Reference, FletReferenceCell Cell)>? writeBacks);
        if (bridgeError is not null)
            return bridgeError;
        ReadOnlySpan<FletValue> invocationArguments = bridgedArguments is null ? arguments : bridgedArguments;
        FletCallContext context = new(_host, CurrentSource.FilePath, instruction.Span, this);
        FletCallResult callResult;

        try
        {
            callResult = function.Implementation(ref context, invocationArguments);
        }
        catch (Exception exception)
        {
            return Error("FLET3001",
                $"Native function '{function.QualifiedName}' failed: {exception.Message}",
                instruction.Span);
        }

        if (callResult.IsSuccess && writeBacks is not null)
        {
            bridgeError = CommitNativeReferenceArguments(writeBacks, instruction);
        }
        _stackPointer -= argumentCount;
        if (bridgeError is not null)
            return bridgeError;
        if (!callResult.IsSuccess)
            return Error(callResult.Error!.Code, callResult.Error.Message, instruction.Span);

        Push(callResult.Value);
        return null;
    }

    private FletRuntimeError? ExecuteTypeCheck(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9016", "Type-check bytecode contains an invalid type name.", instruction.Span);
        }

        FletValue value = PeekValue();
        string expectedType = _module.Constants[instruction.Operand].AsString();
        if (IsRuntimeValueAssignableTo(value, expectedType))
        {
            // The checked value is the one the declared place receives: an Int checked as a Float becomes it.
            if (value.Kind == FletValueKind.Integer)
                _stack[_stackPointer - 1] = StoreAs(value, expectedType);
            return null;
        }

        string actualType = FletTypeFacts.GetTypeName(value);
        string nominalRecordNote = value.Kind == FletValueKind.Record
            ? " (record type identity does not match)"
            : string.Empty;
        return Error(
            "FLET2005",
            $"Expected a value of type '{_module.GetDisplayTypeName(expectedType)}', found '{actualType}'" +
            $"{nominalRecordNote}.",
            instruction.Span);
    }

    private FletRuntimeError? ExecuteTypeIs(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9028", "TYPE_IS contains an invalid type name.", instruction.Span);
        }

        string typeName = _module.Constants[instruction.Operand].AsString();
        Push(FletValue.FromBoolean(IsRuntimeValueAssignableTo(Pop(), typeName)));
        return null;
    }

    private FletRuntimeError? ExecuteCastType(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9028", "CAST_TYPE contains an invalid type name.", instruction.Span);
        }

        FletValue value = PeekValue();
        string typeName = _module.Constants[instruction.Operand].AsString();
        if (IsRuntimeValueAssignableTo(value, typeName))
            return null;
        return Error("FLET2012", FletTypeFacts.DescribeFailedCast(value, _module.GetDisplayTypeName(typeName)),
            instruction.Span);
    }

    private FletRuntimeError? ExecuteCreateObject(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Classes.Count)
            return Error("FLET2401", $"Unknown class id '{instruction.Operand}'.", instruction.Span);

        FletClass classDefinition = _module.Classes[instruction.Operand];
        if (classDefinition.IsInterface)
            return Error("FLET2401", $"Interface '{classDefinition.Name}' cannot be instantiated.", instruction.Span);
        if (classDefinition.IsAbstract)
            return Error("FLET2401", $"Abstract class '{classDefinition.Name}' cannot be instantiated.", instruction.Span);
        Push(FletValue.FromObject(FletObject.Create(this, classDefinition, _nextObjectIdentity++)));
        return null;
    }

    private FletRuntimeError? ExecuteCreateError(Instruction instruction)
    {
        if (instruction.Operand is < 1 or > 2 || instruction.Operand > _stackPointer)
            return Error("FLET9027", "Error construction has invalid argument metadata.", instruction.Span);

        string message;
        string code;
        if (instruction.Operand == 1)
        {
            FletValue messageValue = Pop();
            if (messageValue.Kind != FletValueKind.String)
                return Error("FLET2005", "Error message must be a String.", instruction.Span);
            code = "FLET4000";
            message = messageValue.AsString();
        }
        else
        {
            FletValue messageValue = Pop();
            FletValue codeValue = Pop();
            if (messageValue.Kind != FletValueKind.String || codeValue.Kind != FletValueKind.String)
                return Error("FLET2005", "Error code and message must be Strings.", instruction.Span);
            code = codeValue.AsString();
            message = messageValue.AsString();
        }

        Push(FletValue.FromError(Error(code, message, instruction.Span)));
        return null;
    }

    private FletRuntimeError? ExecuteObjectMethodCall(
        Instruction instruction,
        int instructionPointer,
        out int entryPoint)
    {
        entryPoint = 0;
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9017", "Method-call bytecode contains an invalid member name.", instruction.Span);
        }

        int argumentCount = instruction.Operand2;
        if (argumentCount < 0 || argumentCount + 1 > _stackPointer)
            return Error("FLET9010", "Method call requires more values than the stack contains.", instruction.Span);

        int receiverIndex = _stackPointer - argumentCount - 1;
        FletValue receiverValue = _stack[receiverIndex];
        if (receiverValue.Kind != FletValueKind.Object)
            return Error("FLET2404", "Method calls on Froglet objects require an object receiver.", instruction.Span);

        FletObject receiver = receiverValue.AsObject();
        string methodName = _module.Constants[instruction.Operand].AsString();
        if (receiver is FletForeignObject foreign)
            return CallForeignMethod(foreign, methodName, receiverIndex, instruction, instructionPointer, out entryPoint);
        FletMethod? method = receiver.ClassDefinition.FindMethod(methodName);
        if (method is null)
        {
            return Error(
                "FLET2404",
                $"Class '{receiver.ClassDefinition.Name}' has no method '{methodName}'.",
                instruction.Span);
        }
        if (method.IsAbstract || method.FunctionId < 0)
        {
            return Error(
                "FLET2405",
                $"Abstract method '{receiver.ClassDefinition.Name}.{methodName}' has no implementation.",
                instruction.Span);
        }

        Instruction rewritten = new(
            OpCode.CallFlet,
            method.FunctionId,
            argumentCount + 1,
            instruction.Span,
            instruction.SourceIndex);
        return EnterFunction(rewritten, instructionPointer, out entryPoint);
    }

    private FletRuntimeError? ExecuteGetObjectField(Instruction instruction)
    {
        FletRuntimeError? error = TryGetObjectAndField(instruction, Pop(), out FletObject? value, out FletField? field);
        if (error is not null)
            return error;

        Push(value!.GetField(instruction.Operand));
        return null;
    }

    private FletRuntimeError? ExecuteSetObjectField(Instruction instruction, bool allowReadOnly)
    {
        FletValue fieldValue = Pop();
        FletValue receiver = Pop();
        FletRuntimeError? error = TryGetObjectAndField(
            instruction,
            receiver,
            out FletObject? value,
            out FletField? field);
        if (error is not null)
            return error;
        if (field!.IsConst)
        {
            return Error("FLET2402", $"Cannot assign to constant field '{field.Name}'.", instruction.Span);
        }
        if (field.TypeName is not null && !IsRuntimeValueAssignableTo(
                fieldValue, field.RuntimeTypeName ?? field.TypeName))
        {
            return Error(
                "FLET2403",
                $"Field '{field.Name}' expects '{field.TypeName}', " +
                $"but received '{FletTypeFacts.GetTypeName(fieldValue)}'.",
                instruction.Span);
        }
        if (field.TypeName is not null)
            fieldValue = StoreAs(fieldValue, field.RuntimeTypeName ?? field.TypeName);

        value!.SetField(instruction.Operand, fieldValue);
        Push(fieldValue);
        return null;
    }

    private FletRuntimeError? ExecuteCreateList(Instruction instruction)
    {
        int count = instruction.Operand;
        if (count < 0 || count > _stackPointer)
        {
            return Error("FLET9020", "List bytecode contains an invalid element count.", instruction.Span);
        }

        int start = _stackPointer - count;
        // One array, straight off the stack, in the narrowest form that holds every element and the static type
        // allows: a List<UInt8> literal is a byte array, a List<Int> one a long array.
        FletList list = FletList.Create(
            _nextObjectIdentity++, _stack.AsSpan(start, count), FletListForms.FromOperand(instruction.Operand2));
        Array.Clear(_stack, start, count);
        _stackPointer = start;
        Push(FletValue.FromList(list));
        return null;
    }

    private FletRuntimeError? ExecuteAppendChildren(Instruction instruction)
    {
        FletValue value = Pop();
        FletValue target = Pop();
        if (target.Kind != FletValueKind.List)
            return Error("FLET9020", "Child accumulator must be a List.", instruction.Span);

        return target.AsList().TryAppendChildren(value)
            ? null
            : Error("FLET2027", "A cyclic List cannot be flattened as children.", instruction.Span);
    }

    private FletRuntimeError? ExecuteCreateMap(Instruction instruction)
    {
        int entryCount = instruction.Operand;
        if (entryCount < 0 || entryCount > int.MaxValue / 2)
        {
            return Error("FLET9021", "Map bytecode contains an invalid entry count.", instruction.Span);
        }
        int valueCount = entryCount * 2;
        if (valueCount > _stackPointer)
        {
            return Error("FLET9021", "Map bytecode contains an invalid entry count.", instruction.Span);
        }

        int start = _stackPointer - valueCount;
        List<KeyValuePair<FletValue, FletValue>> entries = new(entryCount);
        for (int index = 0; index < entryCount; index++)
        {
            entries.Add(new KeyValuePair<FletValue, FletValue>(
                _stack[start + index * 2],
                _stack[start + index * 2 + 1]));
        }
        Array.Clear(_stack, start, valueCount);
        _stackPointer = start;
        Push(FletValue.FromMap(new FletMap(_nextObjectIdentity++, entries)));
        return null;
    }

    private FletRuntimeError? ExecuteGetIndex(Instruction instruction)
    {
        FletValue index = Pop();
        FletValue receiver = Pop();
        FletRuntimeError? error = TryReadIndex(receiver, index, instruction.Span, out FletValue value);
        if (error is not null)
            return error;

        Push(value);
        return null;
    }

    private FletRuntimeError? TryReadIndex(
        FletValue receiver,
        FletValue index,
        TextSpan span,
        out FletValue value)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = receiver.AsList();
            if (!TryGetListIndex(index, list.Count, out int listIndex))
            {
                value = FletValue.Null;
                return Error("FLET2501", "List index must be an Int within bounds.", span);
            }
            value = list[listIndex];
            return null;
        }
        if (receiver.Kind == FletValueKind.Deque)
        {
            FletDeque deque = receiver.AsDeque();
            if (!TryGetListIndex(index, deque.Count, out int dequeIndex))
            {
                value = FletValue.Null;
                return Error("FLET2501", "Deque index must be an Int within bounds.", span);
            }
            value = deque[dequeIndex];
            return null;
        }
        if (receiver.Kind == FletValueKind.PersistentList)
        {
            FletPersistentList persistent = receiver.AsPersistentList();
            if (!TryGetListIndex(index, persistent.Count, out int persistentIndex))
            {
                value = FletValue.Null;
                return Error("FLET2501", "PersistentList index must be an Int within bounds.", span);
            }
            value = persistent[persistentIndex];
            return null;
        }
        if (receiver.Kind == FletValueKind.PersistentMap)
        {
            if (!receiver.AsPersistentMap().TryGetValue(index, out value))
            {
                return Error(
                    "FLET2502",
                    $"PersistentMap does not contain key '{index.ToDisplayString()}'.",
                    span);
            }
            return null;
        }
        if (receiver.Kind == FletValueKind.SlotMap)
        {
            if (index.Kind != FletValueKind.Integer || !receiver.AsSlotMap().TryGet(index.AsInteger(), out value))
            {
                value = FletValue.Null;
                return Error("FLET2509", $"SlotMap has no live value for handle '{index.ToDisplayString()}': it was removed, or never issued.", span);
            }
            return null;
        }
        if (receiver.Kind == FletValueKind.SortedMap)
        {
            if (!receiver.AsSortedMap().TryGetValue(index, out value))
            {
                return Error(
                    "FLET2502",
                    $"SortedMap does not contain key '{index.ToDisplayString()}'.",
                    span);
            }
            return null;
        }
        if (receiver.Kind == FletValueKind.Map)
        {
            if (!receiver.AsMap().TryGetValue(index, out value))
            {
                return Error(
                    "FLET2502",
                    $"Map does not contain key '{index.ToDisplayString()}'.",
                    span);
            }
            return null;
        }

        value = FletValue.Null;
        return Error(
            "FLET2503",
            $"Type '{FletTypeFacts.GetTypeName(receiver)}' does not support indexing.",
            span);
    }

    private FletRuntimeError? ExecuteSetIndex(Instruction instruction)
    {
        FletValue value = Pop();
        FletValue index = Pop();
        FletValue receiver = Pop();
        FletRuntimeError? error = TryWriteIndex(receiver, index, value, instruction.Span);
        if (error is not null)
            return error;

        Push(value);
        return null;
    }

    private FletRuntimeError? TryWriteIndex(
        FletValue receiver,
        FletValue index,
        FletValue value,
        TextSpan span)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = receiver.AsList();
            if (!TryGetListIndex(index, list.Count, out int listIndex))
            {
                return Error("FLET2501", "List index must be an Int within bounds.", span);
            }
            list[listIndex] = value;
            return null;
        }
        if (receiver.Kind == FletValueKind.Deque)
        {
            FletDeque deque = receiver.AsDeque();
            if (!TryGetListIndex(index, deque.Count, out int dequeIndex))
                return Error("FLET2501", "Deque index must be an Int within bounds.", span);
            deque[dequeIndex] = value;
            return null;
        }
        if (receiver.Kind == FletValueKind.Map)
        {
            receiver.AsMap().Set(index, value);
            return null;
        }
        if (receiver.Kind == FletValueKind.SlotMap)
        {
            if (index.Kind != FletValueKind.Integer || !receiver.AsSlotMap().Set(index.AsInteger(), value))
                return Error("FLET2509", $"SlotMap has no live value for handle '{index.ToDisplayString()}': it was removed, or never issued.", span);
            return null;
        }
        if (receiver.Kind == FletValueKind.SortedMap)
        {
            FletSortedMap sorted = receiver.AsSortedMap();
            if (!sorted.TryAccept(index))
            {
                return Error(
                    "FLET2508",
                    $"A SortedMap orders numbers or Strings, one kind per collection, and cannot hold " +
                    $"'{FletTypeFacts.GetTypeName(index)}' {index.ToDisplayString()} here.",
                    span);
            }
            sorted.Set(index, value);
            return null;
        }

        return Error(
            "FLET2503",
            $"Type '{FletTypeFacts.GetTypeName(receiver)}' does not support indexed assignment.",
            span);
    }

    private FletRuntimeError? ExecuteSliceList(Instruction instruction)
    {
        FletValue stepValue = Pop();
        FletValue endValue = Pop();
        FletValue startValue = Pop();
        FletValue receiver = Pop();
        if (receiver.Kind != FletValueKind.List)
        {
            return Error(
                "FLET2503",
                $"Type '{FletTypeFacts.GetTypeName(receiver)}' does not support slicing.",
                instruction.Span);
        }
        if (!TryGetSlicePart(startValue, out long? rawStart) ||
            !TryGetSlicePart(endValue, out long? rawEnd) ||
            !TryGetSlicePart(stepValue, out long? rawStep))
        {
            return Error("FLET2501", "List slice bounds must be Int values.", instruction.Span);
        }

        long step = rawStep ?? 1;
        if (step == 0)
            return Error("FLET2506", "A List slice step cannot be zero.", instruction.Span);

        FletList source = receiver.AsList();
        bool forward = step > 0;
        long sliceStart = forward
            ? NormalizeForwardSliceIndex(rawStart, source.Count, 0)
            : NormalizeReverseSliceIndex(rawStart, source.Count, source.Count - 1L);
        long sliceEnd = forward
            ? NormalizeForwardSliceIndex(rawEnd, source.Count, source.Count)
            : NormalizeReverseSliceIndex(rawEnd, source.Count, -1);
        // One exact array, in the source's form: a list of Ints slices into a list of Ints (FletList.Slice, shared
        // with the IL).
        Push(FletValue.FromList(source.Slice(_nextObjectIdentity++, sliceStart, sliceEnd, step)));
        return null;
    }

    private FletRuntimeError? ExecuteGetIterationVersion(Instruction instruction)
    {
        FletValue collection = Pop();
        if (!TryGetCollectionState(collection, out _, out int version))
        {
            return Error(
                "FLET2503",
                $"Type '{FletTypeFacts.GetTypeName(collection)}' is not iterable.",
                instruction.Span);
        }

        Push(FletValue.FromInteger(version));
        return null;
    }

    private FletRuntimeError? ExecuteGetIterationCount(Instruction instruction)
    {
        FletValue expectedVersion = Pop();
        FletValue collection = Pop();
        FletRuntimeError? error = ValidateIterationVersion(
            collection,
            expectedVersion,
            instruction,
            out int count);
        if (error is not null)
            return error;

        Push(FletValue.FromInteger(count));
        return null;
    }

    private FletRuntimeError? ExecuteGetIterationItem(Instruction instruction)
    {
        FletValue expectedVersion = Pop();
        FletValue indexValue = Pop();
        FletValue collection = Pop();
        FletRuntimeError? error = ValidateIterationVersion(
            collection,
            expectedVersion,
            instruction,
            out int count);
        if (error is not null)
            return error;
        if (!TryGetListIndex(indexValue, count, out int index))
        {
            return Error("FLET9022", "Collection bytecode contains an invalid iteration index.", instruction.Span);
        }

        FletValue item = collection.Kind switch
        {
            FletValueKind.List => collection.AsList()[index],
            FletValueKind.Map => collection.AsMap().GetKeyAt(index),
            FletValueKind.Set => collection.AsSet().GetKeyAt(index),
            FletValueKind.PersistentList => collection.AsPersistentList()[index],
            FletValueKind.PersistentMap => collection.AsPersistentMap().GetKeyAt(index),
            FletValueKind.SortedSet => collection.AsSortedSet().GetKeyAt(index),
            FletValueKind.SortedMap => collection.AsSortedMap().GetKeyAt(index),
            FletValueKind.SlotMap => collection.AsSlotMap()[index],
            _ => collection.AsDeque()[index]
        };
        Push(item);
        return null;
    }

    // for (key, value in map): the value of the entry GetIterationItem read the key of, at the same index and
    // against the same version. The compiler emits it only over maps, or a value whose type it does not know.
    private FletRuntimeError? ExecuteGetIterationValue(Instruction instruction)
    {
        FletValue expectedVersion = Pop();
        FletValue indexValue = Pop();
        FletValue collection = Pop();
        if (collection.Kind is not (FletValueKind.Map or FletValueKind.SortedMap or FletValueKind.PersistentMap))
        {
            return Error(
                "FLET2503",
                $"Type '{FletTypeFacts.GetTypeName(collection)}' has no values to iterate: for (key, value in …) " +
                "takes a Map, SortedMap or PersistentMap.",
                instruction.Span);
        }
        FletRuntimeError? error = ValidateIterationVersion(collection, expectedVersion, instruction, out int count);
        if (error is not null)
            return error;
        if (!TryGetListIndex(indexValue, count, out int index))
        {
            return Error("FLET9022", "Collection bytecode contains an invalid iteration index.", instruction.Span);
        }

        Push(collection.Kind switch
        {
            FletValueKind.Map => collection.AsMap().GetValueAt(index),
            FletValueKind.SortedMap => collection.AsSortedMap().GetValueAt(index),
            _ => collection.AsPersistentMap().GetValueAt(index)
        });
        return null;
    }

    private FletRuntimeError? ValidateIterationVersion(
        FletValue collection,
        FletValue expectedVersion,
        Instruction instruction,
        out int count)
    {
        count = 0;
        if (expectedVersion.Kind != FletValueKind.Integer)
        {
            return Error("FLET9022", "Collection bytecode contains an invalid iteration version.", instruction.Span);
        }
        if (!TryGetCollectionState(collection, out count, out int currentVersion))
        {
            return Error(
                "FLET2503",
                $"Type '{FletTypeFacts.GetTypeName(collection)}' is not iterable.",
                instruction.Span);
        }
        if (expectedVersion.AsInteger() != currentVersion)
        {
            return Error(
                "FLET2504",
                "A collection cannot be modified while it is being iterated.",
                instruction.Span);
        }

        return null;
    }

    private static bool TryGetCollectionState(FletValue collection, out int count, out int version)
    {
        if (collection.Kind == FletValueKind.List)
        {
            FletList list = collection.AsList();
            count = list.Count;
            version = list.Version;
            return true;
        }
        if (collection.Kind == FletValueKind.Map)
        {
            FletMap map = collection.AsMap();
            count = map.Count;
            version = map.Version;
            return true;
        }
        if (collection.Kind == FletValueKind.Set)
        {
            FletSet set = collection.AsSet();
            count = set.Count;
            version = set.Version;
            return true;
        }
        if (collection.Kind == FletValueKind.Deque)
        {
            FletDeque deque = collection.AsDeque();
            count = deque.Count;
            version = deque.Version;
            return true;
        }
        // Persistent collections never change, so their version is constant and no loop can see one move.
        if (collection.Kind == FletValueKind.PersistentList)
        {
            count = collection.AsPersistentList().Count;
            version = 0;
            return true;
        }
        if (collection.Kind == FletValueKind.PersistentMap)
        {
            count = collection.AsPersistentMap().Count;
            version = 0;
            return true;
        }
        if (collection.Kind == FletValueKind.SortedSet)
        {
            count = collection.AsSortedSet().Count;
            version = collection.AsSortedSet().Version;
            return true;
        }
        if (collection.Kind == FletValueKind.SortedMap)
        {
            count = collection.AsSortedMap().Count;
            version = collection.AsSortedMap().Version;
            return true;
        }
        if (collection.Kind == FletValueKind.SlotMap)
        {
            count = collection.AsSlotMap().Count;
            version = collection.AsSlotMap().Version;
            return true;
        }

        count = 0;
        version = 0;
        return false;
    }

    private FletRuntimeError? ExecuteCheckRangeStep(Instruction instruction)
    {
        FletValue step = PeekValue();
        if (step.Kind != FletValueKind.Integer)
        {
            return Error("FLET9023", "Range bytecode contains a non-integer step.", instruction.Span);
        }
        if (step.AsInteger() == 0)
        {
            return Error("FLET2505", "A range step cannot be zero.", instruction.Span);
        }

        return null;
    }

    private static bool TryGetListIndex(FletValue value, int count, out int index)
    {
        if (value.Kind == FletValueKind.Integer)
        {
            long candidate = value.AsInteger();
            if (candidate < 0)
                candidate += count;
            if (candidate >= 0 && candidate < count)
            {
                index = (int)candidate;
                return true;
            }
        }

        index = 0;
        return false;
    }

    private static bool TryGetSlicePart(FletValue value, out long? result)
    {
        if (value.Kind == FletValueKind.Null)
        {
            result = null;
            return true;
        }
        if (value.Kind == FletValueKind.Integer)
        {
            result = value.AsInteger();
            return true;
        }

        result = null;
        return false;
    }

    private static long NormalizeForwardSliceIndex(long? value, int count, long fallback)
    {
        if (value is null)
            return fallback;

        long index = value.Value;
        if (index < 0)
            index += count;
        return Math.Clamp(index, 0, count);
    }

    private static long NormalizeReverseSliceIndex(long? value, int count, long fallback)
    {
        if (value is null)
            return fallback;

        long index = value.Value;
        if (index < 0)
            index += count;
        return Math.Clamp(index, -1, count - 1L);
    }

    private FletRuntimeError? TryGetObjectAndField(
        Instruction instruction,
        FletValue receiver,
        out FletObject? value,
        out FletField? field)
    {
        value = null;
        field = null;
        if (receiver.Kind != FletValueKind.Object)
            return Error("FLET2401", "Field access requires a Froglet object.", instruction.Span);

        value = receiver.AsObject();
        if (!value.ClassDefinition.IsCompatibleWithClassId(instruction.Operand2) ||
            (uint)instruction.Operand >= (uint)value.ClassDefinition.Fields.Count)
        {
            return Error(
                "FLET2401",
                $"Invalid field access for class '{value.ClassDefinition.Name}'.",
                instruction.Span);
        }

        field = value.ClassDefinition.Fields[instruction.Operand];
        return null;
    }

    private FletRuntimeError? ExecuteCreateLocalReference(Instruction instruction)
    {
        CallFrame frame = GetCurrentCallFrame(instruction.Operand);
        FletReferenceCell? cell = frame.LocalCells?[instruction.Operand];
        Push(cell is null
            ? FletValue.FromLocalReference(frame.BasePointer + instruction.Operand)
            : FletValue.FromReferenceCell(cell));
        return null;
    }

    private FletRuntimeError? ExecuteCreateGlobalReference(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_globals.Length)
            return Error("FLET9024", "Reference bytecode contains an invalid global slot.", instruction.Span);
        FletReferenceCell? cell = _globalCells[instruction.Operand];
        Push(cell is null ? FletValue.FromGlobalReference(instruction.Operand) : FletValue.FromReferenceCell(cell));
        return null;
    }

    private FletRuntimeError? ExecuteCreateObjectFieldReference(Instruction instruction)
    {
        FletValue receiver = Pop();
        FletRuntimeError? error = TryGetObjectAndField(
            instruction,
            receiver,
            out FletObject? value,
            out FletField? field);
        if (error is not null)
            return error;
        if (field!.IsConst)
            return Error("FLET2402", $"Cannot reference constant field '{field.Name}'.", instruction.Span);

        Push(FletValue.FromObjectFieldReference(value!, instruction.Operand));
        return null;
    }

    private FletRuntimeError? ExecuteCreateNativePropertyReference(
        int instructionPointer,
        Instruction instruction)
    {
        FletValue receiver = Pop();
        if (receiver.Kind != FletValueKind.NativeObject)
            return Error("FLET3004", "A native property reference requires a native object.", instruction.Span);
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9014", "Native reference bytecode contains an invalid member name.", instruction.Span);
        }

        string receiverType = receiver.NativeTypeName;
        string memberName = _module.Constants[instruction.Operand].AsString();
        ref NativeMemberCacheEntry cache = ref _nativeMemberCaches[instructionPointer];
        NativeMemberDescriptor? member = cache.Descriptor;
        if (member is null || !string.Equals(cache.TypeName, receiverType, StringComparison.Ordinal))
        {
            TryResolveRuntimeMember(receiver, receiverType, memberName, out member);
            if (member is not null)
                cache = new NativeMemberCacheEntry(receiverType, member);
        }
        if (member is null || member.Kind != NativeMemberKind.Property || !member.IsWritable)
        {
            return Error(
                "FLET3004",
                $"Native property '{receiverType}.{memberName}' is not writable.",
                instruction.Span);
        }

        Push(FletValue.FromNativePropertyReference(receiver, member));
        return null;
    }

    private bool TryResolveRuntimeMember(
        FletValue receiver,
        string receiverType,
        string memberName,
        out NativeMemberDescriptor? member)
    {
        if (_host.TryResolveMember(receiverType, memberName, out member) && member is not null)
            return true;
        if (receiver.Kind != FletValueKind.Object)
            return false;

        foreach (string assignableType in receiver.AsObject().ClassDefinition.AssignableTypeNames)
        {
            if (_host.TryResolveMember(assignableType, memberName, out member) && member is not null)
                return true;
        }
        return false;
    }

    private FletRuntimeError? ExecuteCreateIndexReference(Instruction instruction)
    {
        FletValue index = Pop();
        FletValue receiver = Pop();
        if (receiver.Kind is not FletValueKind.List and not FletValueKind.Map and not FletValueKind.Deque and
            not FletValueKind.SortedMap and not FletValueKind.SlotMap)
        {
            return Error(
                "FLET2503",
                $"Type '{FletTypeFacts.GetTypeName(receiver)}' does not support indexed assignment.",
                instruction.Span);
        }

        Push(FletValue.FromIndexReference(receiver, index));
        return null;
    }

    private FletRuntimeError? ExecuteLoadReference(Instruction instruction)
    {
        FletValue reference = Pop();
        if (reference.Kind != FletValueKind.Reference)
            return Error("FLET2007", "Expected a ref value.", instruction.Span);

        switch (reference.ReferenceKind)
        {
            case FletReferenceKind.Local:
                int stackIndex = reference.ReferenceSlot;
                if ((uint)stackIndex >= (uint)_stackPointer)
                    return Error("FLET2008", "A local ref is no longer valid.", instruction.Span);
                Push(_stack[stackIndex]);
                return null;
            case FletReferenceKind.Global:
                int globalSlot = reference.ReferenceSlot;
                if ((uint)globalSlot >= (uint)_globals.Length)
                    return Error("FLET2008", "A global ref is no longer valid.", instruction.Span);
                Push(LoadGlobal(globalSlot));
                return null;
            case FletReferenceKind.ObjectField:
                FletObject value = reference.ReferenceObject;
                int fieldSlot = reference.ReferenceSlot;
                if ((uint)fieldSlot >= (uint)value.ClassDefinition.Fields.Count)
                    return Error("FLET2008", "An object field ref is no longer valid.", instruction.Span);
                Push(value.GetField(fieldSlot));
                return null;
            case FletReferenceKind.NativeProperty:
                return ExecuteNativeReferenceAccessor(reference, null, instruction);
            case FletReferenceKind.Index:
                FletIndexReference index = reference.ReferenceIndex;
                FletRuntimeError? indexError = TryReadIndex(
                    index.Receiver,
                    index.Index,
                    instruction.Span,
                    out FletValue indexedValue);
                if (indexError is not null)
                    return indexError;
                Push(indexedValue);
                return null;
            case FletReferenceKind.External:
                Push(reference.ReferenceCell.Value);
                return null;
            default:
                return Error("FLET9024", "Reference bytecode contains an invalid target kind.", instruction.Span);
        }
    }

    private FletRuntimeError? ExecuteStoreReference(Instruction instruction, bool preserveValue)
    {
        FletValue value = Pop();
        FletValue reference = Pop();
        if (reference.Kind != FletValueKind.Reference)
            return Error("FLET2007", "Expected a ref value.", instruction.Span);

        switch (reference.ReferenceKind)
        {
            case FletReferenceKind.Local:
                int stackIndex = reference.ReferenceSlot;
                if ((uint)stackIndex >= (uint)_stackPointer)
                    return Error("FLET2008", "A local ref is no longer valid.", instruction.Span);
                _stack[stackIndex] = value;
                if (preserveValue)
                    Push(value);
                return null;
            case FletReferenceKind.Global:
                int globalSlot = reference.ReferenceSlot;
                if ((uint)globalSlot >= (uint)_globals.Length)
                    return Error("FLET2008", "A global ref is no longer valid.", instruction.Span);
                StoreGlobal(globalSlot, value);
                if (preserveValue)
                    Push(value);
                return null;
            case FletReferenceKind.ObjectField:
                FletObject target = reference.ReferenceObject;
                int fieldSlot = reference.ReferenceSlot;
                if ((uint)fieldSlot >= (uint)target.ClassDefinition.Fields.Count)
                    return Error("FLET2008", "An object field ref is no longer valid.", instruction.Span);
                FletField field = target.ClassDefinition.Fields[fieldSlot];
                if (field.IsConst)
                    return Error("FLET2402", $"Cannot assign to constant field '{field.Name}'.", instruction.Span);
                if (field.TypeName is not null && !IsRuntimeValueAssignableTo(
                    value, field.RuntimeTypeName ?? field.TypeName))
                {
                    return Error(
                        "FLET2403",
                        $"Field '{field.Name}' expects '{field.TypeName}', " +
                        $"but received '{FletTypeFacts.GetTypeName(value)}'.",
                        instruction.Span);
                }
                if (field.TypeName is not null)
                    value = StoreAs(value, field.RuntimeTypeName ?? field.TypeName);
                target.SetField(fieldSlot, value);
                if (preserveValue)
                    Push(value);
                return null;
            case FletReferenceKind.NativeProperty:
                FletRuntimeError? nativeError = ExecuteNativeReferenceAccessor(reference, value, instruction);
                if (nativeError is not null)
                    return nativeError;
                if (preserveValue)
                    Push(value);
                return null;
            case FletReferenceKind.Index:
                FletIndexReference index = reference.ReferenceIndex;
                FletRuntimeError? indexError = TryWriteIndex(
                    index.Receiver,
                    index.Index,
                    value,
                    instruction.Span);
                if (indexError is not null)
                    return indexError;
                if (preserveValue)
                    Push(value);
                return null;
            case FletReferenceKind.External:
                reference.ReferenceCell.Value = value;
                if (preserveValue)
                    Push(value);
                return null;
            default:
                return Error("FLET9024", "Reference bytecode contains an invalid target kind.", instruction.Span);
        }
    }

    private FletRuntimeError? ExecuteNativeReferenceAccessor(
        FletValue reference,
        FletValue? assignedValue,
        Instruction instruction)
    {
        NativeMemberDescriptor member = reference.ReferenceMember;
        FletNativeFunction? implementation = assignedValue.HasValue ? member.Setter : member.Implementation;
        if (implementation is null)
            return Error("FLET3004", $"Native property '{member.QualifiedName}' is not writable.", instruction.Span);

        int start = _stackPointer;
        Push(reference.ReferenceNativeReceiver);
        if (assignedValue.HasValue)
            Push(assignedValue.Value);
        FletCallContext context = new(_host, CurrentSource.FilePath, instruction.Span);
        FletCallResult result;
        try
        {
            result = implementation(ref context, _stack.AsSpan(start, _stackPointer - start));
        }
        catch (Exception exception)
        {
            Array.Clear(_stack, start, _stackPointer - start);
            _stackPointer = start;
            return Error(
                "FLET3001",
                $"Native property '{member.QualifiedName}' failed: {exception.Message}",
                instruction.Span);
        }

        Array.Clear(_stack, start, _stackPointer - start);
        _stackPointer = start;
        if (!result.IsSuccess)
            return Error(result.Error!.Code, result.Error.Message, instruction.Span);
        if (!assignedValue.HasValue)
            Push(result.Value);
        return null;
    }

    private FletRuntimeError? ExecuteNativeMember(
        int instructionPointer,
        Instruction instruction,
        NativeMemberKind expectedKind,
        int argumentCount)
    {
        int valueCount = argumentCount + 1;
        if (valueCount > _stackPointer)
        {
            return Error(
                "FLET9007",
                "Native member call requires more values than the stack contains.",
                instruction.Span);
        }
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return Error("FLET9014", "Native member bytecode contains an invalid member name.", instruction.Span);
        }

        int receiverIndex = _stackPointer - valueCount;
        FletValue receiver = _stack[receiverIndex];
        string receiverType = FletTypeFacts.GetTypeName(receiver);

        string memberName = _module.Constants[instruction.Operand].AsString();
        if (expectedKind == NativeMemberKind.Property && argumentCount == 0 &&
            receiver.Kind == FletValueKind.Length)
        {
            FletValue lengthMember = memberName switch
            {
                "value" => FletValue.FromFloat(receiver.AsLength().Value),
                "unit" => FletValue.FromLengthUnit(receiver.AsLength().Unit),
                _ => FletValue.Null
            };
            if (memberName is "value" or "unit")
            {
                Array.Clear(_stack, receiverIndex, valueCount);
                _stackPointer = receiverIndex;
                Push(lengthMember);
                return null;
            }
        }

        // What `for await` reads from a WorkerChannel's next(): a step's value and done, read as Length's are, so no
        // property named `value` or `done` is registered for every type to see.
        if (expectedKind == NativeMemberKind.Property && argumentCount == 0 && receiver.Kind == FletValueKind.Shared &&
            receiver.AsShared() is Workers.FletWorkerStep step && memberName is "value" or "done")
        {
            Array.Clear(_stack, receiverIndex, valueCount);
            _stackPointer = receiverIndex;
            Push(memberName == "value" ? step.Value : FletValue.FromBoolean(step.Done));
            return null;
        }

        if (expectedKind == NativeMemberKind.Property && argumentCount == 0 &&
            receiver.Kind == FletValueKind.Object &&
            receiver.AsObject().ClassDefinition.IsAssignableTo(FletTypeFacts.Error) &&
            receiver.AsObject().TryGetField(memberName, out FletValue errorField) &&
            memberName is "code" or "message" or "filePath")
        {
            Array.Clear(_stack, receiverIndex, valueCount);
            _stackPointer = receiverIndex;
            Push(errorField);
            return null;
        }

        ref NativeMemberCacheEntry cache = ref _nativeMemberCaches[instructionPointer];
        NativeMemberDescriptor? member = cache.Descriptor;
        if (member is null || !string.Equals(cache.TypeName, receiverType, StringComparison.Ordinal))
        {
            _host.TryResolveMember(receiverType, memberName, out member);
            if (member is not null)
                cache = new NativeMemberCacheEntry(receiverType, member);
        }

        if (member is null || member.Kind != expectedKind)
        {
            return Error(
                "FLET3004",
                $"Type '{receiverType}' has no {Display(expectedKind)} '{memberName}'.",
                instruction.Span);
        }

        if (argumentCount < member.MinimumArguments || argumentCount > member.MaximumArguments)
        {
            return Error(
                "FLET9015",
                $"Native member '{member.QualifiedName}' received an invalid argument count.",
                instruction.Span);
        }

        ReadOnlySpan<FletValue> arguments = _stack.AsSpan(receiverIndex, valueCount);
        FletRuntimeError? bridgeError = PrepareNativeReferenceArguments(
            member.Parameters,
            hiddenArguments: 1,
            arguments,
            instruction,
            out FletValue[]? bridgedArguments,
            out List<(FletValue Reference, FletReferenceCell Cell)>? writeBacks);
        if (bridgeError is not null)
            return bridgeError;
        ReadOnlySpan<FletValue> invocationArguments = bridgedArguments is null ? arguments : bridgedArguments;
        // The runtime lends itself to members too: a WorkerChannel's send and a Worker's join post back to it.
        FletCallContext context = new(_host, CurrentSource.FilePath, instruction.Span, this);
        FletCallResult callResult;
        try
        {
            callResult = member.Implementation(ref context, invocationArguments);
        }
        // A function the native called failed (List.sort's comparator): that failure, the value thrown included, is
        // thrown again here, at the native's call (TryHandleThrownError picks the value up).
        catch (NativeCallbackException callback)
        {
            _callbackFailure = callback.Thrown;
            return callback.Thrown.RuntimeError;
        }
        catch (Exception exception)
        {
            return Error(
                "FLET3001",
                $"Native member '{member.QualifiedName}' failed: {exception.Message}",
                instruction.Span);
        }

        if (callResult.IsSuccess && writeBacks is not null)
        {
            bridgeError = CommitNativeReferenceArguments(writeBacks, instruction);
        }
        _stackPointer -= valueCount;
        if (bridgeError is not null)
            return bridgeError;
        if (!callResult.IsSuccess)
            return Error(callResult.Error!.Code, callResult.Error.Message, instruction.Span);

        Push(callResult.Value);
        return null;
    }

    private FletRuntimeError? PrepareNativeReferenceArguments(
        IReadOnlyList<FletNativeParameterInfo> parameters,
        int hiddenArguments,
        ReadOnlySpan<FletValue> arguments,
        Instruction instruction,
        out FletValue[]? bridgedArguments,
        out List<(FletValue Reference, FletReferenceCell Cell)>? writeBacks)
    {
        bridgedArguments = null;
        writeBacks = null;
        if (!parameters.Any(parameter => parameter.IsReference))
            return null;

        bridgedArguments = arguments.ToArray();
        writeBacks = [];
        List<(FletValue Reference, FletReferenceCell Cell)> cells = [];
        for (int index = 0; index < parameters.Count; index++)
        {
            if (!parameters[index].IsReference)
                continue;
            int argumentIndex = index + hiddenArguments;
            if ((uint)argumentIndex >= (uint)bridgedArguments.Length)
                break;

            FletValue reference = bridgedArguments[argumentIndex];
            if (reference.Kind != FletValueKind.Reference)
            {
                return Error(
                    "FLET2007",
                    $"Native parameter '{parameters[index].Name}' requires a ref argument.",
                    instruction.Span);
            }
            FletReferenceCell? cell = cells
                .FirstOrDefault(candidate => reference.HasSameReferenceTarget(candidate.Reference))
                .Cell;
            if (cell is null)
            {
                Push(reference);
                FletRuntimeError? loadError = ExecuteLoadReference(instruction);
                if (loadError is not null)
                    return loadError;
                cell = new FletReferenceCell(Pop());
                cells.Add((reference, cell));
                writeBacks.Add((reference, cell));
            }
            bridgedArguments[argumentIndex] = FletValue.FromReferenceCell(cell);
        }
        return null;
    }

    private FletRuntimeError? CommitNativeReferenceArguments(
        IReadOnlyList<(FletValue Reference, FletReferenceCell Cell)> writeBacks,
        Instruction instruction)
    {
        foreach ((FletValue reference, FletReferenceCell cell) in writeBacks)
        {
            Push(reference);
            Push(cell.Value);
            FletRuntimeError? storeError = ExecuteStoreReference(instruction, preserveValue: false);
            if (storeError is not null)
                return storeError;
        }
        return null;
    }

    private FletRuntimeError? EnterFunction(
        Instruction instruction,
        int returnInstructionPointer,
        out int entryPoint,
        FletClosure? closure = null)
    {
        entryPoint = 0;
        if ((uint)instruction.Operand >= (uint)_module.Functions.Count)
            return Error("FLET9008", $"Unknown Froglet function id '{instruction.Operand}'.", instruction.Span);

        FletFunction function = _module.Functions[instruction.Operand];
        int argumentCount = instruction.Operand2;
        if (function.LocalCount < function.ParameterCount)
        {
            return Error("FLET9012",
                $"Function '{function.Name}' has fewer local slots than parameters.",
                instruction.Span);
        }

        if ((uint)function.EntryPoint >= (uint)_module.Instructions.Count)
        {
            return Error("FLET9013",
                $"Function '{function.Name}' has an invalid entry point.",
                instruction.Span);
        }

        if (argumentCount != function.ParameterCount)
        {
            return Error("FLET9009",
                $"Function '{function.Name}' expected {function.ParameterCount} argument(s), " +
                $"but bytecode supplied {argumentCount}.",
                instruction.Span);
        }

        if (argumentCount > _stackPointer)
        {
            return Error(
                "FLET9010",
                "Function call requires more arguments than the stack contains.",
                instruction.Span);
        }

        if (_callFramePointer == _callFrames.Length)
            Array.Resize(ref _callFrames, _callFrames.Length * 2);

        int basePointer = _stackPointer - argumentCount;
        for (int index = 0; index < function.Parameters.Count; index++)
        {
            FletParameterInfo parameter = function.Parameters[index];
            FletValue argument = _stack[basePointer + index];
            if (parameter.IsReference)
            {
                if (argument.Kind != FletValueKind.Reference)
                {
                    return Error(
                        "FLET2007",
                        $"Parameter '{parameter.Name}' requires a ref argument.",
                        instruction.Span);
                }

                Push(argument);
                FletRuntimeError? referenceError = ExecuteLoadReference(instruction);
                if (referenceError is not null)
                    return referenceError;
                argument = Pop();
            }
            else if (argument.Kind == FletValueKind.Reference)
            {
                return Error(
                    "FLET2007",
                    $"Parameter '{parameter.Name}' does not accept a ref argument.",
                    instruction.Span);
            }

            string? runtimeParameterType = parameter.RuntimeTypeName ?? parameter.TypeName;
            if (runtimeParameterType is null)
                continue;

            if (!IsRuntimeValueAssignableTo(argument, runtimeParameterType))
            {
                return Error(
                    "FLET2005",
                    $"Parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                    $"but received '{FletTypeFacts.GetTypeName(argument)}'.",
                    instruction.Span);
            }
            // A ref parameter's place is its target, typed as the parameter is (refs are invariant).
            if (!parameter.IsReference && argument.Kind == FletValueKind.Integer)
                _stack[basePointer + index] = StoreAs(argument, runtimeParameterType);
        }

        // Tiered loading (FletVirtualMachine.Tiering.cs): compiled code may take the call, its arguments checked.
        if (_callRedirect is not null &&
            TryRedirectCall(instruction.Operand, basePointer, argumentCount, returnInstructionPointer, closure,
                out entryPoint))
        {
            return null;
        }

        EnsureStackCapacity(basePointer + function.LocalCount);
        for (int slot = argumentCount; slot < function.LocalCount; slot++)
            _stack[basePointer + slot] = FletValue.Null;

        if (function.Captures.Count != (closure?.Cells.Length ?? 0))
            return Error("FLET9012", "A closure requires its captured environment.", instruction.Span);

        FletReferenceCell?[]? localCells = function.CapturedLocals.Count == 0
            ? null : new FletReferenceCell?[function.LocalCount];
        foreach (int slot in function.CapturedLocals)
        {
            if ((uint)slot >= (uint)function.LocalCount)
                return Error("FLET9012", "A captured local slot is invalid.", instruction.Span);
            localCells![slot] = new FletReferenceCell(_stack[basePointer + slot]);
        }
        _stackPointer = basePointer + function.LocalCount;
        _callFrames[_callFramePointer++] = new CallFrame(
            returnInstructionPointer,
            basePointer,
            function.LocalCount,
            instruction.Operand,
            localCells,
            closure?.Cells);
        entryPoint = function.EntryPoint;
        return null;
    }

    private FletRuntimeError? ReturnFromFunction(
        Instruction instruction,
        out int returnInstructionPointer)
    {
        returnInstructionPointer = 0;
        if (_callFramePointer == 0)
            return Error("FLET9011", "RETURN was executed without an active call frame.", instruction.Span);

        FletValue returnValue = Pop();
        CallFrame frame = _callFrames[--_callFramePointer];
        _callFrames[_callFramePointer] = default;
        FletFunction function = _module.Functions[frame.FunctionId];
        string? runtimeReturnType = function.RuntimeReturnTypeName ?? function.ReturnTypeName;
        if (runtimeReturnType is not null && !IsRuntimeValueAssignableTo(returnValue, runtimeReturnType))
        {
            return Error(
                "FLET2006",
                $"Function '{function.Name}' expects return type '{function.ReturnTypeName}', " +
                $"but returned '{FletTypeFacts.GetTypeName(returnValue)}'.",
                instruction.Span);
        }
        if (runtimeReturnType is not null)
            returnValue = StoreAs(returnValue, runtimeReturnType);

        Array.Clear(_stack, frame.BasePointer, _stackPointer - frame.BasePointer);
        _stackPointer = frame.BasePointer;
        Push(returnValue);
        returnInstructionPointer = frame.ReturnInstructionPointer;
        return null;
    }

    private void Push(FletValue value)
    {
        EnsureStackCapacity(_stackPointer + 1);

        _stack[_stackPointer++] = value;
    }

    private void EnsureStackCapacity(int requiredCapacity)
    {
        if (requiredCapacity <= _stack.Length)
            return;

        int newCapacity = _stack.Length;
        while (newCapacity < requiredCapacity)
            newCapacity *= 2;
        Array.Resize(ref _stack, newCapacity);
    }

    private FletValue Pop()
    {
        if (_stackPointer == 0)
            throw new InvalidOperationException("The value stack is empty.");

        FletValue value = _stack[--_stackPointer];
        _stack[_stackPointer] = FletValue.Null;
        return value;
    }

    private FletValue PeekValue()
    {
        if (_stackPointer == 0)
            throw new InvalidOperationException("The value stack is empty.");

        return _stack[_stackPointer - 1];
    }

    private FletValue LoadLocal(int slot)
    {
        CallFrame frame = GetCurrentCallFrame(slot);
        return frame.LocalCells?[slot]?.Value ?? _stack[frame.BasePointer + slot];
    }

    private void StoreLocal(int slot, FletValue value)
    {
        CallFrame frame = GetCurrentCallFrame(slot);
        FletReferenceCell? cell = frame.LocalCells?[slot];
        if (cell is null)
            _stack[frame.BasePointer + slot] = value;
        else
            cell.Value = value;
    }

    private CallFrame GetCurrentCallFrame(int slot)
    {
        if (_callFramePointer == 0)
            throw new InvalidOperationException("Local access requires an active call frame.");

        CallFrame frame = _callFrames[_callFramePointer - 1];
        if ((uint)slot >= (uint)frame.LocalCount)
            throw new InvalidOperationException($"Local slot '{slot}' is outside the current call frame.");

        return frame;
    }

    private SourceText CurrentSource => _module.Sources[_currentSourceIndex];

    private FletRuntimeError Error(
        string code,
        string message,
        TextSpan span,
        int? sourceIndex = null)
    {
        SourceText source = _module.Sources[sourceIndex ?? _currentSourceIndex];
        return new FletRuntimeError(
            code,
            message,
            source.FilePath,
            span,
            source.GetPosition(Math.Clamp(span.Start, 0, source.Length)));
    }

    private FletThrownError CreateThrownError(FletValue value, TextSpan span)
    {
        if (value.Kind == FletValueKind.Error)
            return new FletThrownError(value, value.AsError());

        if (value.Kind == FletValueKind.Object &&
            value.AsObject().ClassDefinition.IsAssignableTo(FletTypeFacts.Error))
        {
            FletObject errorObject = value.AsObject();
            string code = ReadErrorString(errorObject, "code", errorObject.ClassDefinition.Name);
            string message = ReadErrorString(errorObject, "message", errorObject.ClassDefinition.Name);
            string filePath = ReadErrorString(errorObject, "filePath", CurrentSource.FilePath);
            TextPosition position = CurrentSource.GetPosition(Math.Clamp(span.Start, 0, CurrentSource.Length));
            return new FletThrownError(
                value,
                new FletRuntimeError(code, message, filePath, span, position));
        }

        FletRuntimeError runtimeError = Error("FLET4000", value.ToDisplayString(), span);
        return new FletThrownError(FletValue.FromError(runtimeError), runtimeError);
    }

    private static string ReadErrorString(FletObject errorObject, string fieldName, string fallback) =>
        errorObject.TryGetField(fieldName, out FletValue value) && value.Kind == FletValueKind.String &&
        !string.IsNullOrEmpty(value.AsString())
            ? value.AsString()
            : fallback;

    private bool TryHandleThrownError(FletRuntimeError error, out int catchInstructionPointer)
    {
        // The failure of a function a native called carries the value that was thrown, which a catch receives.
        FletThrownError thrown = new(FletValue.FromError(error), error);
        bool fromCallback = _callbackFailure is { } failure && ReferenceEquals(failure.RuntimeError, error);
        if (fromCallback)
            thrown = _callbackFailure!.Value;
        _callbackFailure = null;
        if (TryHandleThrownError(thrown, out catchInstructionPointer))
            return true;
        if (fromCallback)
            _unhandledErrorValue = thrown.Value;
        return false;
    }

    private bool TryHandleThrownError(FletThrownError error, out int catchInstructionPointer)
    {
        catchInstructionPointer = 0;
        ExceptionHandler? matchingHandler = null;
        while (_exceptionHandlers.Count > 0)
        {
            ExceptionHandler candidate = _exceptionHandlers[^1];
            _exceptionHandlers.RemoveAt(_exceptionHandlers.Count - 1);
            if (!FletTypeFacts.IsValueAssignableTo(error.Value, candidate.CatchTypeName))
                continue;
            matchingHandler = candidate;
            break;
        }
        if (matchingHandler is null)
            return false;

        ExceptionHandler handler = matchingHandler.Value;
        while (_callFramePointer > handler.CallFrameDepth)
        {
            CallFrame frame = _callFrames[--_callFramePointer];
            _callFrames[_callFramePointer] = default;
            Array.Clear(_stack, frame.BasePointer, _stackPointer - frame.BasePointer);
            _stackPointer = frame.BasePointer;
        }

        Array.Clear(_stack, handler.StackPointer, _stackPointer - handler.StackPointer);
        _stackPointer = handler.StackPointer;
        Push(error.Value);

        _caughtErrors.Add(error);
        catchInstructionPointer = handler.CatchInstructionPointer;
        return true;
    }

    private void RemoveHandlersForCurrentFrame()
    {
        for (int index = _exceptionHandlers.Count - 1; index >= 0; index--)
        {
            if (_exceptionHandlers[index].CallFrameDepth == _callFramePointer)
                _exceptionHandlers.RemoveAt(index);
        }
    }
    private static bool IsNumber(FletValue value) =>
        value.Kind is FletValueKind.Integer or FletValueKind.Float;

    private static string Display(OpCode opCode) => opCode switch
    {
        OpCode.Add => "+",
        OpCode.Subtract => "-",
        OpCode.Multiply => "*",
        OpCode.Divide => "/",
        OpCode.Remainder => "%",
        OpCode.Equal => "==",
        OpCode.NotEqual => "!=",
        OpCode.Less => "<",
        OpCode.LessOrEqual => "<=",
        OpCode.Greater => ">",
        OpCode.GreaterOrEqual => ">=",
        _ => opCode.ToString()
    };

    private static string Display(NativeMemberKind kind) =>
        kind == NativeMemberKind.Property ? "property" : "method";

    private readonly record struct CallFrame(
        int ReturnInstructionPointer,
        int BasePointer,
        int LocalCount,
        int FunctionId,
        FletReferenceCell?[]? LocalCells,
        FletReferenceCell[]? Upvalues);

    private readonly record struct ExceptionHandler(
        int CatchInstructionPointer,
        string CatchTypeName,
        int CallFrameDepth,
        int StackPointer);

    private readonly record struct FletThrownError(FletValue Value, FletRuntimeError RuntimeError);

    private sealed class FletVmErrorException(FletRuntimeError error) : Exception
    {
        public FletRuntimeError Error { get; } = error;
    }

    private readonly record struct NativeMemberCacheEntry(
        string? TypeName,
        NativeMemberDescriptor? Descriptor);
}
