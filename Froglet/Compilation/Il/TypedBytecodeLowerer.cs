using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

internal sealed class TypedBytecodeLowerer(
    BytecodeModule module,
    FletHost? host = null,
    IlValueType?[]? knownGlobalTypes = null)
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
        IlValueType?[] initialGlobals = knownGlobalTypes is null
            ? new IlValueType?[module.GlobalNames.Count]
            : (IlValueType?[])knownGlobalTypes.Clone();
        for (int index = 0; index < parameterTypes.Length; index++)
            initialLocals[index] = parameterTypes[index];

        Queue<int> pending = new();
        states[0] = new FlowState(initialLocals, initialGlobals, []);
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

            if (instruction.OpCode == OpCode.EnterTry)
            {
                FlowState catchState = state.Clone();
                catchState.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Error));
                if (!TryMergeState(
                        function,
                        instruction.Operand,
                        catchState,
                        states,
                        pending,
                        out failureReason))
                {
                    return false;
                }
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
        IlValueType?[] globalTypes = (IlValueType?[])initialGlobals.Clone();
        foreach (FlowState? state in states)
        {
            if (state is null)
                continue;
            for (int index = 0; index < state.Locals.Length; index++)
                localTypes[index] ??= state.Locals[index];
            for (int index = 0; index < state.Globals.Length; index++)
                globalTypes[index] ??= state.Globals[index];
        }

        typedFunction = new TypedFunction(
            function,
            endPoint,
            parameterTypes,
            returnType,
            localTypes,
            globalTypes,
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
            if (parameter.TypeName is null)
            {
                parameterTypes[index] = IlValueType.Dynamic;
            }
            else if (!TryMapType(parameter.TypeName, out parameterTypes[index]))
            {
                failureReason =
                    $"Parameter '{parameter.Name}' must have an IL-supported explicit type, but found " +
                    $"'{parameter.TypeName ?? FletTypeFacts.Any}'.";
                return false;
            }
            if (parameterTypes[index].IsVoid)
            {
                failureReason = $"Parameter '{parameter.Name}' cannot use the Void type.";
                return false;
            }
            if (parameter.IsReference)
                parameterTypes[index] = IlValueType.FromReference(parameterTypes[index]);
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
            case OpCode.LoadGlobal:
                if ((uint)instruction.Operand >= (uint)state.Globals.Length)
                {
                    failureReason = $"Function '{function.Name}' loads an invalid global slot.";
                    return false;
                }
                if (state.Globals[instruction.Operand] is not IlValueType globalType)
                {
                    failureReason =
                        $"Function '{function.Name}' reads global '{module.GlobalNames[instruction.Operand]}' " +
                        "before its IL type is known.";
                    return false;
                }
                state.Stack.Add(globalType);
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
            case OpCode.StoreGlobal:
                if (!TryPop(function, instruction, state, out IlValueType storedGlobalType, out failureReason))
                    return false;
                if ((uint)instruction.Operand >= (uint)state.Globals.Length)
                {
                    failureReason = $"Function '{function.Name}' stores an invalid global slot.";
                    return false;
                }
                if (state.Globals[instruction.Operand] is IlValueType existingGlobalType)
                {
                    if (!CanConvert(storedGlobalType, existingGlobalType))
                    {
                        failureReason =
                            $"Global '{module.GlobalNames[instruction.Operand]}' cannot convert " +
                            $"'{storedGlobalType.DisplayName}' to '{existingGlobalType.DisplayName}'.";
                        return false;
                    }
                    storedGlobalType = existingGlobalType;
                }
                state.Globals[instruction.Operand] = storedGlobalType;
                break;
            case OpCode.CreateLocalReference:
                if (!TryGetLocal(function, instruction, state, out IlValueType referencedLocal, out failureReason))
                    return false;
                state.Stack.Add(referencedLocal.IsReference
                    ? referencedLocal
                    : IlValueType.FromReference(referencedLocal));
                break;
            case OpCode.CreateGlobalReference:
                if ((uint)instruction.Operand >= (uint)state.Globals.Length ||
                    state.Globals[instruction.Operand] is not IlValueType referencedGlobal)
                {
                    failureReason = $"Function '{function.Name}' references a global with no known IL type.";
                    return false;
                }
                state.Stack.Add(IlValueType.FromReference(referencedGlobal));
                break;
            case OpCode.CreateObjectFieldReference:
                if (!TryPopDynamic(function, instruction, state, out IlValueType objectReference, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.FromDynamicReference(GetObjectFieldType(instruction, objectReference)));
                break;
            case OpCode.CreateNativePropertyReference:
                if (!TryPopDynamic(function, instruction, state, out IlValueType nativeReference, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.FromDynamicReference(
                    GetNativeMemberType(instruction, nativeReference, NativeMemberKind.Property)));
                break;
            case OpCode.CreateIndexReference:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType indexedReference, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(IlValueType.FromDynamicReference(GetIndexedType(indexedReference)));
                break;
            case OpCode.LoadReference:
                if (!TryPop(function, instruction, state, out IlValueType loadedReference, out failureReason))
                    return false;
                if (!loadedReference.IsReference)
                {
                    failureReason = $"LoadReference expects a managed reference inside '{function.Name}'.";
                    return false;
                }
                state.Stack.Add(loadedReference.ElementType);
                break;
            case OpCode.StoreReference:
            case OpCode.StoreReferenceDiscard:
                if (!TryPop(function, instruction, state, out IlValueType referenceValue, out failureReason) ||
                    !TryPop(function, instruction, state, out IlValueType storedReference, out failureReason))
                {
                    return false;
                }
                if (!storedReference.IsReference || !CanConvert(referenceValue, storedReference.ElementType))
                {
                    failureReason = $"StoreReference received incompatible IL types inside '{function.Name}'.";
                    return false;
                }
                if (instruction.OpCode == OpCode.StoreReference)
                    state.Stack.Add(storedReference.ElementType);
                break;
            case OpCode.CheckType:
                if (!TryValidateTypeCheck(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.TypeIs:
                if (!TryPop(function, instruction, state, out IlValueType testedType, out failureReason))
                    return false;
                if (testedType.IsVoid ||
                    (uint)instruction.Operand >= (uint)module.Constants.Count ||
                    module.Constants[instruction.Operand].Kind != FletValueKind.String)
                {
                    failureReason = $"Function '{function.Name}' contains an invalid runtime type test.";
                    return false;
                }
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.CopyValue:
                if (!TryPop(function, instruction, state, out IlValueType copiedType, out failureReason) ||
                    copiedType.IsVoid)
                {
                    failureReason ??= $"Function '{function.Name}' cannot copy a Void value.";
                    return false;
                }
                state.Stack.Add(copiedType);
                break;
            case OpCode.CreateError:
                if (instruction.Operand is < 1 or > 2 || state.Stack.Count < instruction.Operand)
                {
                    failureReason = $"Function '{function.Name}' constructs Error with invalid arguments.";
                    return false;
                }
                for (int index = 0; index < instruction.Operand; index++)
                {
                    if (!TryPop(function, instruction, state, out IlValueType errorArgument, out failureReason) ||
                        (!errorArgument.IsString && !errorArgument.IsDynamic))
                    {
                        failureReason ??= $"Error arguments must be String inside '{function.Name}'.";
                        return false;
                    }
                }
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Error));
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
                if (state.Stack.Count >= 2 &&
                    (state.Stack[^2].IsDynamic || state.Stack[^1].IsDynamic))
                {
                    state.Stack.RemoveRange(state.Stack.Count - 2, 2);
                    state.Stack.Add(IlValueType.Dynamic);
                    break;
                }
                if (instruction.OpCode == OpCode.Add &&
                    state.Stack.Count >= 2 &&
                    state.Stack[^2].IsString &&
                    state.Stack[^1].IsString)
                {
                    state.Stack.RemoveRange(state.Stack.Count - 2, 2);
                    state.Stack.Add(IlValueType.String);
                    break;
                }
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
                if (negatedType.IsDynamic)
                {
                    state.Stack.Add(IlValueType.Dynamic);
                    break;
                }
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
                if (equalityLeft.IsVoid || equalityRight.IsVoid)
                {
                    failureReason = $"Void values cannot be compared inside '{function.Name}'.";
                    return false;
                }
                if (equalityLeft.IsNumeric && equalityRight.IsNumeric &&
                    !TryPromoteNumeric(function, equalityLeft, equalityRight, out _, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.Less:
            case OpCode.LessOrEqual:
            case OpCode.Greater:
            case OpCode.GreaterOrEqual:
                if (state.Stack.Count >= 2 &&
                    (state.Stack[^2].IsDynamic || state.Stack[^1].IsDynamic))
                {
                    state.Stack.RemoveRange(state.Stack.Count - 2, 2);
                    state.Stack.Add(IlValueType.Boolean);
                    break;
                }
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
                if (!TryPop(function, instruction, state, out IlValueType truthyType, out failureReason))
                    return false;
                if (truthyType.IsVoid)
                {
                    failureReason = $"Void cannot be converted to Bool inside '{function.Name}'.";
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
                if (!TryPop(function, instruction, state, out IlValueType conditionType, out failureReason) ||
                    conditionType.IsVoid ||
                    !TryValidateTarget(function, instruction, endPoint, out failureReason))
                {
                    failureReason ??= $"Void cannot be used as a condition inside '{function.Name}'.";
                    return false;
                }
                successors = [instruction.Operand, instructionIndex + 1];
                return true;
            case OpCode.EnterTry:
                if (!TryValidateTarget(function, instruction, endPoint, out failureReason))
                    return false;
                successors = [instructionIndex + 1];
                return true;
            case OpCode.LeaveTry:
            case OpCode.LeaveCatch:
                break;
            case OpCode.Throw:
                if (instruction.Operand == 0 &&
                    !TryPop(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                if (state.Stack.Count != 0)
                {
                    failureReason = $"Throw leaves extra values on the IL stack inside '{function.Name}'.";
                    return false;
                }
                return true;
            case OpCode.CallFlet:
                if (!TryTransferFletCall(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CallObjectMethod:
                if (!TryTransferObjectMethodCall(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CallNative:
                if (!TryTransferNativeCall(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CreateObject:
                if ((uint)instruction.Operand >= (uint)module.Classes.Count)
                {
                    failureReason = $"Function '{function.Name}' creates an invalid class id.";
                    return false;
                }
                state.Stack.Add(IlValueType.FromDynamic(module.Classes[instruction.Operand].Name));
                break;
            case OpCode.GetObjectField:
                if (!TryPopDynamic(function, instruction, state, out IlValueType objectValue, out failureReason))
                    return false;
                state.Stack.Add(GetObjectFieldType(instruction, objectValue));
                break;
            case OpCode.SetObjectField:
            case OpCode.InitializeObjectField:
                if (!TryPop(function, instruction, state, out IlValueType fieldValue, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType fieldReceiver, out failureReason))
                {
                    return false;
                }
                IlValueType fieldType = GetObjectFieldType(instruction, fieldReceiver);
                if (!CanConvert(fieldValue, fieldType))
                {
                    failureReason = $"Object field assignment cannot convert '{fieldValue.DisplayName}' to " +
                        $"'{fieldType.DisplayName}' inside '{function.Name}'.";
                    return false;
                }
                state.Stack.Add(fieldType);
                break;
            case OpCode.CreateList:
                if (instruction.Operand < 0 || state.Stack.Count < instruction.Operand)
                {
                    failureReason = $"Function '{function.Name}' creates a List with invalid element metadata.";
                    return false;
                }
                IlValueType listElementType = InferCommonDynamicType(
                    state.Stack.Skip(state.Stack.Count - instruction.Operand));
                state.Stack.RemoveRange(state.Stack.Count - instruction.Operand, instruction.Operand);
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.MakeListType(listElementType.DisplayName)));
                break;
            case OpCode.CreateMap:
                int mapValueCount = instruction.Operand * 2;
                if (instruction.Operand < 0 || state.Stack.Count < mapValueCount)
                {
                    failureReason = $"Function '{function.Name}' creates a Map with invalid entry metadata.";
                    return false;
                }
                state.Stack.RemoveRange(state.Stack.Count - mapValueCount, mapValueCount);
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Map));
                break;
            case OpCode.GetIndex:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType indexedType, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(GetIndexedType(indexedType));
                break;
            case OpCode.SetIndex:
                if (!TryPop(function, instruction, state, out IlValueType indexedValue, out failureReason) ||
                    !TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType indexedReceiver, out failureReason))
                {
                    return false;
                }
                IlValueType indexedElement = GetIndexedType(indexedReceiver);
                if (!CanConvert(indexedValue, indexedElement))
                {
                    failureReason = $"Indexed assignment cannot convert '{indexedValue.DisplayName}' to " +
                        $"'{indexedElement.DisplayName}' inside '{function.Name}'.";
                    return false;
                }
                state.Stack.Add(indexedElement);
                break;
            case OpCode.SliceList:
                for (int index = 0; index < 3; index++)
                {
                    if (!TryPop(function, instruction, state, out _, out failureReason))
                        return false;
                }
                if (!TryPopDynamic(function, instruction, state, out IlValueType slicedType, out failureReason))
                    return false;
                state.Stack.Add(slicedType);
                break;
            case OpCode.GetIterationVersion:
                if (!TryPopDynamic(function, instruction, state, out _, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)));
                break;
            case OpCode.GetIterationCount:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)));
                break;
            case OpCode.GetIterationItem:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType iteratedType, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(GetIndexedType(iteratedType));
                break;
            case OpCode.CheckRangeStep:
                if (!TryPeek(function, instruction, state, out IlValueType rangeStep, out failureReason) ||
                    (!rangeStep.IsNumeric && !rangeStep.IsDynamic))
                {
                    failureReason ??= $"Range step must be numeric inside '{function.Name}'.";
                    return false;
                }
                break;
            case OpCode.GetNativeProperty:
                if (!TryPopDynamic(function, instruction, state, out IlValueType propertyReceiver, out failureReason))
                    return false;
                state.Stack.Add(GetNativeMemberType(instruction, propertyReceiver, NativeMemberKind.Property));
                break;
            case OpCode.CallNativeMethod:
                if (instruction.Operand2 < 0 || state.Stack.Count < instruction.Operand2 + 1)
                {
                    failureReason = $"Native method call has invalid argument metadata inside '{function.Name}'.";
                    return false;
                }
                state.Stack.RemoveRange(state.Stack.Count - instruction.Operand2, instruction.Operand2);
                if (!TryPopDynamic(function, instruction, state, out IlValueType methodReceiver, out failureReason))
                    return false;
                state.Stack.Add(GetNativeMemberType(instruction, methodReceiver, NativeMemberKind.Method));
                break;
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
            case OpCode.Halt:
                if (!returnType.IsVoid)
                {
                    failureReason = $"Only a Void module initializer may contain Halt in '{function.Name}'.";
                    return false;
                }
                if (state.Stack.Count != 0)
                {
                    failureReason = $"Module initializer '{function.Name}' halts with extra IL stack values.";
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

    private bool TryTransferFletCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out string? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)module.Functions.Count)
        {
            failureReason = $"Function '{caller.Name}' calls an invalid Froglet function id.";
            return false;
        }

        FletFunction callee = module.Functions[instruction.Operand];
        if (instruction.Operand2 != callee.ParameterCount || state.Stack.Count < callee.ParameterCount)
        {
            failureReason = $"Call to '{callee.Name}' has invalid argument metadata.";
            return false;
        }

        for (int index = callee.ParameterCount - 1; index >= 0; index--)
        {
            FletParameterInfo parameter = callee.Parameters[index];
            if (!TryMapType(parameter.TypeName, out IlValueType parameterType) || parameterType.IsVoid)
            {
                failureReason =
                    $"Parameter '{parameter.Name}' of called function '{callee.Name}' has no concrete IL type.";
                return false;
            }
            if (parameter.IsReference)
                parameterType = IlValueType.FromReference(parameterType);

            IlValueType argumentType = state.Stack[^1];
            state.Stack.RemoveAt(state.Stack.Count - 1);
            if ((parameter.IsReference && argumentType != parameterType &&
                 (!argumentType.IsDynamicReference ||
                  !CanConvert(argumentType.ElementType, parameterType.ElementType))) ||
                (!parameter.IsReference && !CanConvert(argumentType, parameterType)))
            {
                failureReason =
                    $"Call to '{callee.Name}' cannot convert '{argumentType.DisplayName}' to " +
                    $"'{parameterType.DisplayName}'.";
                return false;
            }
        }

        if (!TryMapType(callee.ReturnTypeName, out IlValueType returnType))
        {
            failureReason = $"Called function '{callee.Name}' has no concrete IL return type.";
            return false;
        }
        state.Stack.Add(returnType.IsVoid ? IlValueType.Null : returnType);
        return true;
    }

    private bool TryTransferNativeCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out string? failureReason)
    {
        failureReason = null;
        if (host is null)
        {
            failureReason = $"Function '{caller.Name}' requires a native host for IL compilation.";
            return false;
        }
        NativeFunctionDescriptor descriptor;
        try
        {
            descriptor = host.GetFunction(instruction.Operand);
        }
        catch (ArgumentOutOfRangeException)
        {
            failureReason = $"Function '{caller.Name}' calls an invalid native function id.";
            return false;
        }
        if (instruction.Operand2 < descriptor.MinimumArguments ||
            instruction.Operand2 > descriptor.MaximumArguments ||
            state.Stack.Count < instruction.Operand2)
        {
            failureReason = $"Native call '{descriptor.QualifiedName}' has invalid argument metadata.";
            return false;
        }

        state.Stack.RemoveRange(state.Stack.Count - instruction.Operand2, instruction.Operand2);
        if (!TryMapType(descriptor.ReturnTypeName, out IlValueType returnType))
        {
            failureReason =
                $"Native function '{descriptor.QualifiedName}' returns dynamic type " +
                $"'{descriptor.ReturnTypeName ?? FletTypeFacts.Any}', which requires the general IL tier.";
            return false;
        }
        state.Stack.Add(returnType.IsVoid ? IlValueType.Null : returnType);
        return true;
    }

    private bool TryTransferObjectMethodCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out string? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)module.Constants.Count ||
            module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            failureReason = $"Function '{caller.Name}' calls an object method with invalid metadata.";
            return false;
        }

        int argumentCount = instruction.Operand2;
        if (argumentCount < 0 || state.Stack.Count < argumentCount + 1)
        {
            failureReason = $"Method call inside '{caller.Name}' has invalid argument metadata.";
            return false;
        }

        for (int index = 0; index < argumentCount; index++)
        {
            // The receiver needs Froglet's dynamic representation for runtime dispatch,
            // but method arguments may already have concrete IL types.
            if (!TryPop(caller, instruction, state, out _, out failureReason))
                return false;
        }

        if (!TryPopDynamic(caller, instruction, state, out IlValueType receiverType, out failureReason))
            return false;

        state.Stack.Add(GetObjectMethodType(instruction, receiverType));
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
            if (existing.Locals[index] is null && incoming.Locals[index] is IlValueType incomingLocal)
            {
                existing.Locals[index] = incomingLocal;
                pending.Enqueue(instructionIndex);
            }
            else if (incoming.Locals[index] is not null && existing.Locals[index] != incoming.Locals[index])
            {
                failureReason =
                    $"Control-flow paths disagree about local slot {index} in function '{function.Name}'.";
                return false;
            }
        }
        for (int index = 0; index < existing.Globals.Length; index++)
        {
            if (existing.Globals[index] is null && incoming.Globals[index] is IlValueType incomingGlobal)
            {
                existing.Globals[index] = incomingGlobal;
                pending.Enqueue(instructionIndex);
            }
            else if (incoming.Globals[index] is not null && existing.Globals[index] != incoming.Globals[index])
            {
                failureReason =
                    $"Control-flow paths disagree about global slot {index} in function '{function.Name}'.";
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
            FletValueKind.String => IlValueType.String,
            FletValueKind.Null => IlValueType.Null,
            _ => default
        };
        if (value.Kind is FletValueKind.Integer or FletValueKind.Float or FletValueKind.Bool or
            FletValueKind.String or FletValueKind.Null)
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
        if (expectedType.IsVoid)
            expectedType = IlValueType.Null;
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

    private static bool TryPopDynamic(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out string? failureReason)
    {
        if (!TryPop(function, instruction, state, out type, out failureReason))
            return false;
        if (type.IsDynamic)
            return true;
        failureReason =
            $"Opcode '{instruction.OpCode}' requires a dynamic Froglet value, found '{type.DisplayName}' " +
            $"inside function '{function.Name}'.";
        return false;
    }

    private IlValueType GetObjectFieldType(Instruction instruction, IlValueType receiverType)
    {
        if ((uint)instruction.Operand2 >= (uint)module.Classes.Count)
            return IlValueType.Dynamic;
        FletClass classDefinition = module.Classes[instruction.Operand2];
        if ((uint)instruction.Operand >= (uint)classDefinition.Fields.Count)
            return IlValueType.Dynamic;
        string? fieldTypeName = classDefinition.Fields[instruction.Operand].TypeName;
        return TryMapType(fieldTypeName, out IlValueType fieldType)
            ? fieldType
            : IlValueType.FromDynamic(fieldTypeName ?? FletTypeFacts.Any);
    }

    private IlValueType GetNativeMemberType(
        Instruction instruction,
        IlValueType receiverType,
        NativeMemberKind kind)
    {
        if (host is null || (uint)instruction.Operand >= (uint)module.Constants.Count ||
            module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return IlValueType.Dynamic;
        }
        string memberName = module.Constants[instruction.Operand].AsString();
        IEnumerable<NativeMemberDescriptor> candidates = host.GetMemberCandidates(memberName)
            .Where(candidate => candidate.Kind == kind);
        if (receiverType.DynamicTypeName is string receiverName && receiverName != FletTypeFacts.Any)
        {
            candidates = candidates.Where(candidate =>
                string.Equals(candidate.TypeName, FletTypeFacts.GetRuntimeTypeName(receiverName),
                    StringComparison.Ordinal));
        }
        string?[] returnTypes = candidates.Select(candidate => candidate.ReturnTypeName).Distinct().ToArray();
        return returnTypes.Length == 1 && TryMapType(returnTypes[0], out IlValueType returnType)
            ? (returnType.IsVoid ? IlValueType.Null : returnType)
            : IlValueType.Dynamic;
    }

    private IlValueType GetObjectMethodType(Instruction instruction, IlValueType receiverType)
    {
        if (receiverType.DynamicTypeName is not string receiverName ||
            receiverName == FletTypeFacts.Any ||
            (uint)instruction.Operand >= (uint)module.Constants.Count ||
            module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return IlValueType.Dynamic;
        }

        FletClass? classDefinition = module.Classes.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, receiverName, StringComparison.Ordinal));
        if (classDefinition is null)
            return IlValueType.Dynamic;

        string memberName = module.Constants[instruction.Operand].AsString();
        FletMethod? method = classDefinition.FindMethod(memberName);
        if (method is null || method.ParameterCount != instruction.Operand2)
            return IlValueType.Dynamic;

        return TryMapType(method.ReturnTypeName, out IlValueType returnType)
            ? (returnType.IsVoid ? IlValueType.Null : returnType)
            : IlValueType.Dynamic;
    }

    private static IlValueType GetIndexedType(IlValueType receiverType)
    {
        if (receiverType.DynamicTypeName is not null &&
            FletTypeFacts.TryGetListElementType(receiverType.DynamicTypeName, out string elementTypeName) &&
            TryMapType(elementTypeName, out IlValueType elementType))
        {
            return elementType;
        }
        return IlValueType.Dynamic;
    }

    private static IlValueType InferCommonDynamicType(IEnumerable<IlValueType> types)
    {
        IlValueType[] values = types.ToArray();
        if (values.Length == 0)
            return IlValueType.Dynamic;
        IlValueType first = values[0];
        return values.All(type => type == first) ? first : IlValueType.Dynamic;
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
        if (typeName == FletTypeFacts.String)
        {
            type = IlValueType.String;
            return true;
        }
        if (typeName == FletTypeFacts.Null)
        {
            type = IlValueType.Null;
            return true;
        }
        if (typeName == FletTypeFacts.Void)
        {
            type = IlValueType.Void;
            return true;
        }
        if (typeName is not null &&
            FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType))
        {
            type = IlValueType.FromNumeric(numericType!);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(typeName))
        {
            type = IlValueType.FromDynamic(typeName);
            return true;
        }

        type = default;
        return false;
    }

    private static bool CanConvert(IlValueType source, IlValueType target)
    {
        if (source == target)
            return true;
        if (source.IsNull && target.IsVoid)
            return true;
        if (source.IsDynamic || target.IsDynamic)
        {
            if (!source.IsDynamic || !target.IsDynamic)
                return true;
            return true;
        }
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
