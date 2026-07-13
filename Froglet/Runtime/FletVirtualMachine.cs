using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Runtime;

public sealed class FletVirtualMachine
{
    private readonly BytecodeModule _module;
    private readonly FletHost _host;
    private readonly FletValue[] _globals;
    private readonly NativeMemberCacheEntry[] _nativeMemberCaches;
    private FletValue[] _stack;
    private CallFrame[] _callFrames;
    private int _stackPointer;
    private int _callFramePointer;
    private int _currentSourceIndex;
    private long _nextObjectIdentity = 1;
    private bool _isInitialized;

    public FletVirtualMachine(
        BytecodeModule module,
        FletHost host,
        int initialStackCapacity = 256,
        int initialCallFrameCapacity = 64)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        if (initialStackCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialStackCapacity));
        if (initialCallFrameCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialCallFrameCapacity));

        _globals = new FletValue[module.GlobalNames.Count];
        _nativeMemberCaches = new NativeMemberCacheEntry[module.Instructions.Count];
        _stack = new FletValue[initialStackCapacity];
        _callFrames = new CallFrame[initialCallFrameCapacity];
    }

    public bool IsInitialized => _isInitialized;

    public FletExecutionResult Execute(FletExecutionOptions? options = null)
    {
        FletExecutionOptions executionOptions = ValidateOptions(options);
        ResetExecutionState(clearGlobals: true);
        _nextObjectIdentity = 1;
        _isInitialized = false;
        FletExecutionResult result = ExecuteInstructions(0, executionOptions, stopOnRootReturn: false);
        _isInitialized = result.IsSuccess;
        return result;
    }

    public FletExecutionResult InvokeEvent(
        string eventName,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null)
    {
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

        FletEventHandler? eventHandler = null;
        foreach (FletEventHandler candidate in _module.EventHandlers)
        {
            if (string.Equals(candidate.EventName, eventName, StringComparison.Ordinal))
            {
                eventHandler = candidate;
                break;
            }
        }

        if (eventHandler is null)
            return FletExecutionResult.Success(FletValue.Null);

        if (arguments.Length != eventHandler.ParameterCount)
        {
            return FletExecutionResult.Failure(Error(
                "FLET4002",
                $"Event '{eventName}' expects {eventHandler.ParameterCount} argument(s), " +
                $"but received {arguments.Length}.",
                eventHandler.Span,
                eventHandler.SourceIndex));
        }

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
            return FletExecutionResult.Failure(error);

        return ExecuteInstructions(entryPoint, executionOptions, stopOnRootReturn: true);
    }

    public FletExecutionResult InvokeEvent(
        string eventName,
        FletExecutionOptions? options = null) =>
        InvokeEvent(eventName, ReadOnlySpan<FletValue>.Empty, options);

    private FletExecutionResult ExecuteInstructions(
        int startInstructionPointer,
        FletExecutionOptions options,
        bool stopOnRootReturn)
    {
        long executedInstructionCount = 0;

        try
        {
            for (int instructionPointer = startInstructionPointer;
                 instructionPointer < _module.Instructions.Count;
                 instructionPointer++)
            {
                Instruction instruction = _module.Instructions[instructionPointer];
                _currentSourceIndex = instruction.SourceIndex;
                if (executedInstructionCount >= options.InstructionBudget)
                {
                    return FletExecutionResult.Failure(
                        Error(
                            "FLET5001",
                            $"Instruction budget of {options.InstructionBudget} was exceeded.",
                            instruction.Span),
                        executedInstructionCount);
                }

                executedInstructionCount++;
                FletRuntimeError? error;

                switch (instruction.OpCode)
                {
                    case OpCode.LoadConstant:
                        Push(_module.Constants[instruction.Operand]);
                        break;
                    case OpCode.LoadGlobal:
                        Push(_globals[instruction.Operand]);
                        break;
                    case OpCode.StoreGlobal:
                        _globals[instruction.Operand] = Pop();
                        break;
                    case OpCode.LoadLocal:
                        Push(LoadLocal(instruction.Operand));
                        break;
                    case OpCode.StoreLocal:
                        StoreLocal(instruction.Operand, Pop());
                        break;
                    case OpCode.CheckType:
                        error = ExecuteTypeCheck(instruction);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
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
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.Negate:
                        error = ExecuteNegate(instruction.Span);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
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
                            return FletExecutionResult.Failure(error, executedInstructionCount);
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
                    case OpCode.CallFlet:
                        error = EnterFunction(instruction, instructionPointer, out int entryPoint);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        instructionPointer = entryPoint - 1;
                        break;
                    case OpCode.CallNative:
                        error = ExecuteNativeCall(instruction);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.CreateObject:
                        error = ExecuteCreateObject(instruction);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.GetObjectField:
                        error = ExecuteGetObjectField(instruction);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.SetObjectField:
                        error = ExecuteSetObjectField(instruction);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.GetNativeProperty:
                        error = ExecuteNativeMember(
                            instructionPointer,
                            instruction,
                            NativeMemberKind.Property,
                            0);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.CallNativeMethod:
                        error = ExecuteNativeMember(
                            instructionPointer,
                            instruction,
                            NativeMemberKind.Method,
                            instruction.Operand2);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        break;
                    case OpCode.Return:
                        error = ReturnFromFunction(instruction, out int returnInstructionPointer);
                        if (error is not null)
                            return FletExecutionResult.Failure(error, executedInstructionCount);
                        if (stopOnRootReturn && returnInstructionPointer == -1 && _callFramePointer == 0)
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
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or InvalidOperationException)
        {
            return FletExecutionResult.Failure(Error(
                "FLET9005",
                $"Invalid bytecode state: {exception.Message}",
                new TextSpan(0, 0)), executedInstructionCount);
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
        _callFramePointer = 0;
        if (clearGlobals)
            Array.Clear(_globals);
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
                value = _globals[index];
                return true;
            }
        }

        value = FletValue.Null;
        return false;
    }

    private FletRuntimeError? ExecuteBinary(OpCode opCode, TextSpan span)
    {
        FletValue right = Pop();
        FletValue left = Pop();

        if (opCode == OpCode.Add && left.Kind == FletValueKind.String && right.Kind == FletValueKind.String)
        {
            Push(FletValue.FromString(left.AsString() + right.AsString()));
            return null;
        }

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

    private FletRuntimeError? ExecuteNegate(TextSpan span)
    {
        FletValue value = Pop();
        try
        {
            switch (value.Kind)
            {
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
        if (!IsNumber(left) || !IsNumber(right))
        {
            return Error("FLET2001",
                $"Operator '{Display(opCode)}' requires numeric operands, found {left.Kind} and {right.Kind}.",
                span);
        }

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
        FletCallContext context = new(_host, CurrentSource.FilePath, instruction.Span);
        FletCallResult callResult;

        try
        {
            callResult = function.Implementation(ref context, arguments);
        }
        catch (Exception exception)
        {
            return Error("FLET3001",
                $"Native function '{function.QualifiedName}' failed: {exception.Message}",
                instruction.Span);
        }

        _stackPointer -= argumentCount;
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
        if (FletTypeFacts.IsValueAssignableTo(value, expectedType))
            return null;

        return Error(
            "FLET2005",
            $"Expected a value of type '{expectedType}', found '{FletTypeFacts.GetTypeName(value)}'.",
            instruction.Span);
    }

    private FletRuntimeError? ExecuteCreateObject(Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)_module.Classes.Count)
            return Error("FLET2401", $"Unknown class id '{instruction.Operand}'.", instruction.Span);

        FletClass classDefinition = _module.Classes[instruction.Operand];
        Push(FletValue.FromObject(new FletObject(classDefinition, _nextObjectIdentity++)));
        return null;
    }

    private FletRuntimeError? ExecuteGetObjectField(Instruction instruction)
    {
        FletRuntimeError? error = TryGetObjectAndField(instruction, Pop(), out FletObject? value, out FletField? field);
        if (error is not null)
            return error;

        Push(value!.GetField(instruction.Operand));
        return null;
    }

    private FletRuntimeError? ExecuteSetObjectField(Instruction instruction)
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
        if (field!.IsReadOnly)
            return Error("FLET2402", $"Cannot assign to constant field '{field.Name}'.", instruction.Span);
        if (field.TypeName is not null && !FletTypeFacts.IsValueAssignableTo(fieldValue, field.TypeName))
        {
            return Error(
                "FLET2403",
                $"Field '{field.Name}' expects '{field.TypeName}', " +
                $"but received '{FletTypeFacts.GetTypeName(fieldValue)}'.",
                instruction.Span);
        }

        value!.SetField(instruction.Operand, fieldValue);
        Push(fieldValue);
        return null;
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
        if (value.ClassDefinition.Id != instruction.Operand2 ||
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
        FletCallContext context = new(_host, CurrentSource.FilePath, instruction.Span);
        FletCallResult callResult;
        try
        {
            callResult = member.Implementation(ref context, arguments);
        }
        catch (Exception exception)
        {
            return Error(
                "FLET3001",
                $"Native member '{member.QualifiedName}' failed: {exception.Message}",
                instruction.Span);
        }

        _stackPointer -= valueCount;
        if (!callResult.IsSuccess)
            return Error(callResult.Error!.Code, callResult.Error.Message, instruction.Span);

        Push(callResult.Value);
        return null;
    }

    private FletRuntimeError? EnterFunction(
        Instruction instruction,
        int returnInstructionPointer,
        out int entryPoint)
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
            if (parameter.TypeName is null)
                continue;

            FletValue argument = _stack[basePointer + index];
            if (!FletTypeFacts.IsValueAssignableTo(argument, parameter.TypeName))
            {
                return Error(
                    "FLET2005",
                    $"Parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                    $"but received '{FletTypeFacts.GetTypeName(argument)}'.",
                    instruction.Span);
            }
        }

        EnsureStackCapacity(basePointer + function.LocalCount);
        for (int slot = argumentCount; slot < function.LocalCount; slot++)
            _stack[basePointer + slot] = FletValue.Null;

        _stackPointer = basePointer + function.LocalCount;
        _callFrames[_callFramePointer++] = new CallFrame(
            returnInstructionPointer,
            basePointer,
            function.LocalCount,
            instruction.Operand);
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
        FletFunction function = _module.Functions[frame.FunctionId];
        if (function.ReturnTypeName is not null &&
            !FletTypeFacts.IsValueAssignableTo(returnValue, function.ReturnTypeName))
        {
            return Error(
                "FLET2006",
                $"Function '{function.Name}' expects return type '{function.ReturnTypeName}', " +
                $"but returned '{FletTypeFacts.GetTypeName(returnValue)}'.",
                instruction.Span);
        }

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
        return _stack[frame.BasePointer + slot];
    }

    private void StoreLocal(int slot, FletValue value)
    {
        CallFrame frame = GetCurrentCallFrame(slot);
        _stack[frame.BasePointer + slot] = value;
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
        int FunctionId);

    private readonly record struct NativeMemberCacheEntry(
        string? TypeName,
        NativeMemberDescriptor? Descriptor);
}
