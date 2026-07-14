using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

internal sealed class TypedBytecodeLowerer(BytecodeModule module)
{
    public bool TryLower(FletFunction function, out TypedFunction? typedFunction, out string? failureReason)
    {
        typedFunction = null;
        failureReason = null;
        if (!TryGetSignature(function, out IlValueType[] parameterTypes, out IlValueType returnType, out failureReason))
            return false;

        int endPoint = FindEndPoint(function);
        FlowState?[] states = new FlowState?[endPoint - function.EntryPoint];
        IlValueType?[] initialLocals = new IlValueType?[function.LocalCount];
        for (int index = 0; index < parameterTypes.Length; index++)
            initialLocals[index] = parameterTypes[index];

        Queue<int> pending = new();
        states[0] = new FlowState(initialLocals, []);
        pending.Enqueue(function.EntryPoint);

        while (pending.Count > 0)
        {
            int instructionIndex = pending.Dequeue();
            FlowState state = states[instructionIndex - function.EntryPoint]!.Clone();
            Instruction instruction = module.Instructions[instructionIndex];
            if (!TryTransfer(
                    function,
                    instructionIndex,
                    endPoint,
                    instruction,
                    state,
                    returnType,
                    out int[] successors,
                    out failureReason))
            {
                return false;
            }

            foreach (int successor in successors)
            {
                if (!TryMergeState(
                        function,
                        successor,
                        state,
                        states,
                        pending,
                        out failureReason))
                {
                    return false;
                }
            }
        }

        IlValueType?[] localTypes = new IlValueType?[function.LocalCount];
        foreach (FlowState? state in states)
        {
            if (state is null)
                continue;
            for (int index = 0; index < state.Locals.Length; index++)
                localTypes[index] ??= state.Locals[index];
        }

        typedFunction = new TypedFunction(
            function,
            endPoint,
            parameterTypes,
            returnType,
            localTypes,
            states);
        return true;
    }

    private bool TryGetSignature(
        FletFunction function,
        out IlValueType[] parameterTypes,
        out IlValueType returnType,
        out string? failureReason)
    {
        parameterTypes = new IlValueType[function.ParameterCount];
        returnType = default;
        failureReason = null;
        if (function.LocalCount < function.ParameterCount)
        {
            failureReason = $"Function '{function.Name}' has invalid local metadata.";
            return false;
        }

        for (int index = 0; index < function.Parameters.Count; index++)
        {
            FletParameterInfo parameter = function.Parameters[index];
            if (parameter.IsReference)
            {
                failureReason = $"Parameter '{parameter.Name}' uses ref, which is not supported by IL yet.";
                return false;
            }
            if (!TryMapType(parameter.TypeName, out parameterTypes[index]))
            {
                failureReason =
                    $"Parameter '{parameter.Name}' must have an IL-supported explicit type, but found " +
                    $"'{parameter.TypeName ?? FletTypeFacts.Any}'.";
                return false;
            }
        }

        if (!TryMapType(function.ReturnTypeName, out returnType))
        {
            failureReason =
                $"Function '{function.Name}' must have an IL-supported explicit return type, but found " +
                $"'{function.ReturnTypeName ?? FletTypeFacts.Any}'.";
            return false;
        }
        return true;
    }

    private bool TryTransfer(
        FletFunction function,
        int instructionIndex,
        int endPoint,
        Instruction instruction,
        FlowState state,
        IlValueType returnType,
        out int[] successors,
        out string? failureReason)
    {
        successors = [];
        failureReason = null;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                if (!TryGetConstantType(instruction, out IlValueType constantType, out failureReason))
                    return false;
                state.Stack.Add(constantType);
                break;
            case OpCode.LoadLocal:
                if (!TryGetLocal(function, instruction, state, out IlValueType localType, out failureReason))
                    return false;
                state.Stack.Add(localType);
                break;
            case OpCode.StoreLocal:
                if (!TryPop(function, instruction, state, out IlValueType storedType, out failureReason))
                    return false;
                if ((uint)instruction.Operand >= (uint)state.Locals.Length)
                {
                    failureReason = $"Function '{function.Name}' stores an invalid local slot.";
                    return false;
                }
                if (state.Locals[instruction.Operand] is IlValueType existingType)
                {
                    if (!CanConvert(storedType, existingType))
                    {
                        failureReason =
                            $"Local slot {instruction.Operand} cannot convert '{storedType.DisplayName}' to " +
                            $"'{existingType.DisplayName}' inside '{function.Name}'.";
                        return false;
                    }
                    storedType = existingType;
                }
                state.Locals[instruction.Operand] = storedType;
                break;
            case OpCode.CheckType:
                if (!TryValidateTypeCheck(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.Duplicate:
                if (!TryPeek(function, instruction, state, out IlValueType duplicateType, out failureReason))
                    return false;
                state.Stack.Add(duplicateType);
                break;
            case OpCode.Pop:
                if (!TryPop(function, instruction, state, out _, out failureReason))
                    return false;
                break;
            case OpCode.Add:
            case OpCode.Subtract:
            case OpCode.Multiply:
            case OpCode.Divide:
            case OpCode.Remainder:
                if (!TryPopNumericPair(
                        function,
                        instruction,
                        state,
                        out IlValueType arithmeticLeft,
                        out IlValueType arithmeticRight,
                        out failureReason) ||
                    !TryPromoteNumeric(
                        function,
                        arithmeticLeft,
                        arithmeticRight,
                        out IlValueType arithmeticResult,
                        out failureReason))
                {
                    return false;
                }
                state.Stack.Add(arithmeticResult);
                break;
            case OpCode.Negate:
                if (!TryPop(function, instruction, state, out IlValueType negatedType, out failureReason))
                    return false;
                if (!negatedType.IsNumeric || negatedType.NumericType!.IsUnsigned)
                {
                    failureReason =
                        $"Unary negation requires a signed numeric type inside function '{function.Name}'.";
                    return false;
                }
                state.Stack.Add(negatedType);
                break;
            case OpCode.Equal:
            case OpCode.NotEqual:
                if (!TryPop(function, instruction, state, out IlValueType equalityRight, out failureReason) ||
                    !TryPop(function, instruction, state, out IlValueType equalityLeft, out failureReason))
                {
                    return false;
                }
                if (equalityLeft != equalityRight &&
                    !(equalityLeft.IsNumeric && equalityRight.IsNumeric &&
                      TryPromoteNumeric(
                          function,
                          equalityLeft,
                          equalityRight,
                          out _,
                          out failureReason)))
                {
                    failureReason = $"Equality operands use different IL types inside '{function.Name}'.";
                    return false;
                }
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.Less:
            case OpCode.LessOrEqual:
            case OpCode.Greater:
            case OpCode.GreaterOrEqual:
                if (!TryPopNumericPair(
                        function,
                        instruction,
                        state,
                        out IlValueType comparisonLeft,
                        out IlValueType comparisonRight,
                        out failureReason) ||
                    !TryPromoteNumeric(
                        function,
                        comparisonLeft,
                        comparisonRight,
                        out _,
                        out failureReason))
                {
                    return false;
                }
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.Not:
            case OpCode.ToBoolean:
                if (!TryPopExpected(
                        function,
                        instruction,
                        state,
                        IlValueType.Boolean,
                        out failureReason))
                {
                    return false;
                }
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.Jump:
                if (!TryValidateTarget(function, instruction, endPoint, out failureReason))
                    return false;
                successors = [instruction.Operand];
                return true;
            case OpCode.JumpIfFalse:
                if (!TryPopExpected(
                        function,
                        instruction,
                        state,
                        IlValueType.Boolean,
                        out failureReason) ||
                    !TryValidateTarget(function, instruction, endPoint, out failureReason))
                {
                    return false;
                }
                successors = [instruction.Operand, instructionIndex + 1];
                return true;
            case OpCode.Return:
                if (!TryPop(function, instruction, state, out IlValueType returnedType, out failureReason))
                    return false;
                if (!CanConvert(returnedType, returnType))
                {
                    failureReason =
                        $"Function '{function.Name}' cannot convert return type '{returnedType.DisplayName}' to " +
                        $"'{returnType.DisplayName}'.";
                    return false;
                }
                if (state.Stack.Count != 0)
                {
                    failureReason = $"Function '{function.Name}' returns with extra values on its IL stack.";
                    return false;
                }
                return true;
            default:
                failureReason =
                    $"Opcode '{instruction.OpCode}' is not supported by the typed IL backend yet " +
                    $"in function '{function.Name}'.";
                return false;
        }

        if (instructionIndex + 1 >= endPoint)
        {
            failureReason = $"Function '{function.Name}' reaches the end of its bytecode without returning.";
            return false;
        }
        successors = [instructionIndex + 1];
        return true;
    }

    private bool TryMergeState(
        FletFunction function,
        int instructionIndex,
        FlowState incoming,
        FlowState?[] states,
        Queue<int> pending,
        out string? failureReason)
    {
        failureReason = null;
        int stateIndex = instructionIndex - function.EntryPoint;
        FlowState? existing = states[stateIndex];
        if (existing is null)
        {
            states[stateIndex] = incoming.Clone();
            pending.Enqueue(instructionIndex);
            return true;
        }
        if (!existing.Stack.SequenceEqual(incoming.Stack))
        {
            failureReason = $"Control-flow paths have incompatible IL stacks in function '{function.Name}'.";
            return false;
        }
        for (int index = 0; index < existing.Locals.Length; index++)
        {
            if (existing.Locals[index] != incoming.Locals[index])
            {
                failureReason =
                    $"Control-flow paths disagree about local slot {index} in function '{function.Name}'.";
                return false;
            }
        }
        return true;
    }

    private bool TryGetConstantType(
        Instruction instruction,
        out IlValueType type,
        out string? failureReason)
    {
        type = default;
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)module.Constants.Count)
        {
            failureReason = "IL bytecode references an invalid constant.";
            return false;
        }

        FletValue value = module.Constants[instruction.Operand];
        type = value.Kind switch
        {
            FletValueKind.Integer => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)),
            FletValueKind.Float => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Float)),
            FletValueKind.Bool => IlValueType.Boolean,
            _ => default
        };
        if (value.Kind is FletValueKind.Integer or FletValueKind.Float or FletValueKind.Bool)
            return true;

        failureReason = $"Constant kind '{value.Kind}' is not supported by the typed IL backend yet.";
        return false;
    }

    private bool TryValidateTypeCheck(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out string? failureReason)
    {
        failureReason = null;
        if (!TryPeek(function, instruction, state, out IlValueType actualType, out failureReason))
            return false;
        if ((uint)instruction.Operand >= (uint)module.Constants.Count ||
            module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            failureReason = $"Function '{function.Name}' contains an invalid type check.";
            return false;
        }

        string expectedName = module.Constants[instruction.Operand].AsString();
        if (!TryMapType(expectedName, out IlValueType expectedType) || !CanConvert(actualType, expectedType))
        {
            failureReason =
                $"Runtime type check '{expectedName}' cannot be removed safely in function '{function.Name}'.";
            return false;
        }
        state.Stack[^1] = expectedType;
        return true;
    }

    private static bool TryGetLocal(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out string? failureReason)
    {
        type = default;
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)state.Locals.Length ||
            state.Locals[instruction.Operand] is not IlValueType knownType)
        {
            failureReason =
                $"Function '{function.Name}' reads local slot {instruction.Operand} before its IL type is known.";
            return false;
        }
        type = knownType;
        return true;
    }

    private static bool TryPopNumericPair(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType left,
        out IlValueType right,
        out string? failureReason)
    {
        left = default;
        right = default;
        if (!TryPop(function, instruction, state, out right, out failureReason) ||
            !TryPop(function, instruction, state, out left, out failureReason))
        {
            return false;
        }
        if (left.IsNumeric && right.IsNumeric)
            return true;

        failureReason =
            $"Opcode '{instruction.OpCode}' requires numeric operands inside function '{function.Name}'.";
        return false;
    }

    private static bool TryPromoteNumeric(
        FletFunction function,
        IlValueType left,
        IlValueType right,
        out IlValueType result,
        out string? failureReason)
    {
        result = default;
        failureReason = null;
        if (FletTypeFacts.TryPromoteNumericTypes(
                left.NumericType!.CanonicalName,
                right.NumericType!.CanonicalName,
                out FletNumericType? promotedType))
        {
            result = IlValueType.FromNumeric(promotedType!);
            return true;
        }

        failureReason =
            $"Numeric types '{left.DisplayName}' and '{right.DisplayName}' have no safe IL promotion " +
            $"inside function '{function.Name}'.";
        return false;
    }

    private static bool TryPopExpected(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        IlValueType expectedType,
        out string? failureReason)
    {
        if (!TryPop(function, instruction, state, out IlValueType actualType, out failureReason))
            return false;
        if (actualType == expectedType)
            return true;

        failureReason =
            $"Opcode '{instruction.OpCode}' expects '{expectedType.DisplayName}' but found " +
            $"'{actualType.DisplayName}' " +
            $"inside function '{function.Name}'.";
        return false;
    }

    private static bool TryPop(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out string? failureReason)
    {
        type = default;
        failureReason = null;
        if (state.Stack.Count == 0)
        {
            failureReason =
                $"Opcode '{instruction.OpCode}' underflows the IL stack inside function '{function.Name}'.";
            return false;
        }

        int index = state.Stack.Count - 1;
        type = state.Stack[index];
        state.Stack.RemoveAt(index);
        return true;
    }

    private static bool TryPeek(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out string? failureReason)
    {
        type = default;
        failureReason = null;
        if (state.Stack.Count == 0)
        {
            failureReason =
                $"Opcode '{instruction.OpCode}' underflows the IL stack inside function '{function.Name}'.";
            return false;
        }
        type = state.Stack[^1];
        return true;
    }

    private static bool TryValidateTarget(
        FletFunction function,
        Instruction instruction,
        int endPoint,
        out string? failureReason)
    {
        if (instruction.Operand >= function.EntryPoint && instruction.Operand < endPoint)
        {
            failureReason = null;
            return true;
        }

        failureReason = $"Function '{function.Name}' contains a jump outside its bytecode body.";
        return false;
    }

    private int FindEndPoint(FletFunction function)
    {
        int endPoint = module.Instructions.Count;
        foreach (FletFunction candidate in module.Functions)
        {
            if (candidate.EntryPoint > function.EntryPoint && candidate.EntryPoint < endPoint)
                endPoint = candidate.EntryPoint;
        }
        return endPoint;
    }

    internal static bool TryMapType(string? typeName, out IlValueType type)
    {
        if (typeName == FletTypeFacts.Bool)
        {
            type = IlValueType.Boolean;
            return true;
        }
        if (typeName is not null &&
            FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType))
        {
            type = IlValueType.FromNumeric(numericType!);
            return true;
        }

        type = default;
        return false;
    }

    private static bool CanConvert(IlValueType source, IlValueType target)
    {
        if (source == target)
            return true;
        if (!source.IsNumeric || !target.IsNumeric)
            return false;
        return FletTypeFacts.IsTypeAssignableTo(
            source.NumericType!.CanonicalName,
            target.NumericType!.CanonicalName);
    }

    private static FletNumericType GetRequiredNumericType(string typeName)
    {
        if (FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType))
            return numericType!;
        throw new InvalidOperationException($"Missing built-in numeric type '{typeName}'.");
    }
}
