using Froglet.Bytecode;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Compilation.Il;

/// <remarks>
/// Passing the IL tier's generated types (<c>types</c>) switches on <em>refined</em> lowering: user-defined
/// types become nominal IL types carried in generated .NET types, and values read out of them are typed by
/// their contracts. The C backend passes nothing and gets exactly the lowering it always had; every
/// refinement is guarded by that parameter. <c>forIl</c> keeps on the virtual machine what typed IL cannot run but
/// the C backend refuses with its own codes: a worker spawned or awaited.
/// </remarks>
internal sealed partial class TypedBytecodeLowerer(
    FletLoweredModule loweredModule,
    FletHost? host = null,
    IlValueType?[]? knownGlobalTypes = null,
    bool typedMaps = false,
    IlGeneratedTypes? types = null,
    IReadOnlySet<int>? addressLoads = null,
    bool typedCells = false,
    bool forIl = false)
{
    private readonly BytecodeModule _module = loweredModule.Module;

    /// <summary>Whether this lowering produces nominal types (the IL tier's refined mode).</summary>
    private bool Refined => types is not null;

    /// <summary>
    /// Locals the current refined attempt keeps in the uniform representation, because some store into them
    /// or some merge reaching them could not keep the nominal one.
    /// </summary>
    private HashSet<int> _uniformLocals = [];

    /// <summary>The local a failed refined attempt could not type nominally, or -1.</summary>
    private int _conflictingLocal = -1;

    /// <summary>The most (instructions times locals) one function may ask of the inference: about 40 MB.</summary>
    internal const long MaximumFlowCells = 500_000;

    public bool TryLower(
        FletFunction function,
        out TypedFunction? typedFunction,
        out FletIlFallbackReason? failureReason)
    {
        if (!Refined)
            return TryLowerOnce(function, out typedFunction, out failureReason);

        // A refined attempt that trips over a local holding both a nominal and a uniform value is retried with
        // that local kept uniform; each retry pins one more local, so this ends.
        _uniformLocals = [];
        while (true)
        {
            _conflictingLocal = -1;
            if (TryLowerOnce(function, out typedFunction, out failureReason))
                return true;
            if (_conflictingLocal < 0 || !_uniformLocals.Add(_conflictingLocal))
                return false;
        }
    }

    private bool TryLowerOnce(
        FletFunction function,
        out TypedFunction? typedFunction,
        out FletIlFallbackReason? failureReason)
    {
        typedFunction = null;
        failureReason = null;
        int endPoint = loweredModule.GetExtentEnd(function.EntryPoint);
        // The inference keeps the type of every local at every instruction: instructions times locals, 80 bytes or so
        // each (8 000 locals in one function took 11 GB). Past this the function, and its module, stays on the virtual
        // machine, which compiles it flat (security audit of 2026-11-25, F6).
        long flowCells = (long)(endPoint - function.EntryPoint) * function.LocalCount;
        if (flowCells > MaximumFlowCells)
        {
            failureReason = Fallback(
                FletIlFallbackCode.FunctionTooLarge,
                $"Function '{function.Name}' has {function.LocalCount} locals over {endPoint - function.EntryPoint} " +
                $"instructions: inferring their types would take more memory than typed IL allows itself.",
                function);
            return false;
        }
        if (!TryGetSignature(function, out IlValueType[] parameterTypes, out IlValueType returnType, out failureReason))
            return false;

        FlowState?[] states = new FlowState?[endPoint - function.EntryPoint];
        IlValueType?[] initialLocals = new IlValueType?[function.LocalCount];
        IlValueType?[] initialGlobals = knownGlobalTypes is null
            ? new IlValueType?[_module.GlobalNames.Count]
            : (IlValueType?[])knownGlobalTypes.Clone();
        for (int index = 0; index < parameterTypes.Length; index++)
        {
            initialLocals[index] = Refined && _uniformLocals.Contains(index)
                ? parameterTypes[index].Widen()
                : parameterTypes[index];
        }
        // A captured slot lives in a shared FletReferenceCell, which holds a dynamic value, so the slot is
        // dynamic for the whole function. The set of captured globals is read from the module exactly as
        // the virtual machine reads it when it allocates its own global cells.
        foreach (int slot in function.CapturedLocals)
        {
            if ((uint)slot >= (uint)initialLocals.Length)
            {
                failureReason = Fallback(
                    FletIlFallbackCode.InvalidSlotMetadata,
                    $"Function '{function.Name}' captures the invalid local slot {slot}.",
                    function,
                    EntryInstruction(function));
                return false;
            }
            if (initialLocals[slot] is { IsManagedReference: true })
            {
                failureReason = Fallback(
                    FletIlFallbackCode.ClosureUnsupported,
                    $"Function '{function.Name}' captures a ref parameter, which has no shared cell.",
                    function,
                    EntryInstruction(function));
                return false;
            }
            initialLocals[slot] = IlValueType.Dynamic;
        }
        foreach (int slot in GetCapturedGlobalSlots(_module))
            initialGlobals[slot] = IlValueType.Dynamic;

        Queue<int> pending = new();
        states[0] = new FlowState(initialLocals, initialGlobals, []);
        pending.Enqueue(function.EntryPoint);

        while (pending.Count > 0)
        {
            int instructionIndex = pending.Dequeue();
            FlowState state = states[instructionIndex - function.EntryPoint]!.Clone();
            Instruction instruction = _module.Instructions[instructionIndex];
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
                        instruction,
                        instruction.Operand,
                        endPoint,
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
                        instruction,
                        successor,
                        endPoint,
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
        HashSet<IlValueType?[]> seenGlobals = new(ReferenceEqualityComparer.Instance);
        foreach (FlowState? state in states)
        {
            if (state is null)
                continue;
            for (int index = 0; index < state.Locals.Length; index++)
                localTypes[index] ??= state.Locals[index];
            if (!seenGlobals.Add(state.Globals))
                continue;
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

    private FletIlFallbackReason Fallback(
        FletIlFallbackCode code,
        string message,
        FletFunction function,
        Instruction? instruction = null)
    {
        string? filePath = null;
        TextSpan? span = null;
        string? construct = null;
        if (instruction is { } source)
        {
            span = source.Span;
            construct = source.OpCode.ToString();
            filePath = (uint)source.SourceIndex < (uint)_module.Sources.Count
                ? _module.Sources[source.SourceIndex].FilePath
                : _module.Source.FilePath;
        }
        return new FletIlFallbackReason(code, message, function.Name, construct, filePath, span);
    }

    private Instruction? EntryInstruction(FletFunction function) =>
        (uint)function.EntryPoint < (uint)_module.Instructions.Count
            ? _module.Instructions[function.EntryPoint]
            : null;

    /// <summary>
    /// Tells whether a runtime type name mentions a record of this module. A record type is dynamic in
    /// typed IL, so this no longer decides a fallback; it decides where the nominal identity of a record
    /// has to be checked at runtime, because no IL type can carry it.
    /// </summary>
    internal static bool ContainsRecordRuntimeType(BytecodeModule module, string? typeName) =>
        typeName is not null &&
        module.Records.Any(record => typeName.Contains(record.RuntimeTypeKey, StringComparison.Ordinal));

    private bool TryGetSignature(
        FletFunction function,
        out IlValueType[] parameterTypes,
        out IlValueType returnType,
        out FletIlFallbackReason? failureReason)
    {
        parameterTypes = new IlValueType[function.ParameterCount];
        returnType = default;
        failureReason = null;
        if (function.LocalCount < function.ParameterCount)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidFunctionMetadata,
                $"Function '{function.Name}' has invalid local metadata.",
                function,
                EntryInstruction(function));
            return false;
        }

        for (int index = 0; index < function.Parameters.Count; index++)
        {
            FletParameterInfo parameter = function.Parameters[index];
            string? parameterTypeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            if (parameterTypeName is null)
            {
                parameterTypes[index] = IlValueType.Dynamic;
            }
            else if (!MapParameterType(function, parameter, parameterTypeName, out parameterTypes[index]))
            {
                failureReason = Fallback(
                    FletIlFallbackCode.UnsupportedParameterType,
                    $"Parameter '{parameter.Name}' must have an IL-supported explicit type, but found " +
                    $"'{parameter.TypeName ?? FletTypeFacts.Any}'.",
                    function,
                    EntryInstruction(function));
                return false;
            }
            if (parameterTypes[index].IsVoid)
            {
                failureReason = Fallback(
                    FletIlFallbackCode.VoidParameter,
                    $"Parameter '{parameter.Name}' cannot use the Void type.",
                    function,
                    EntryInstruction(function));
                return false;
            }
            if (parameter.IsReference)
                parameterTypes[index] = IlValueType.FromReference(parameterTypes[index]);
        }

        string? returnTypeName = function.RuntimeReturnTypeName ?? function.ReturnTypeName;
        if (!MapRefinedType(returnTypeName, out returnType))
        {
            failureReason = Fallback(
                FletIlFallbackCode.UnsupportedReturnType,
                $"Function '{function.Name}' must have an IL-supported explicit return type, but found " +
                $"'{function.ReturnTypeName ?? FletTypeFacts.Any}'.",
                function,
                EntryInstruction(function));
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
        out FletIlFallbackReason? failureReason)
    {
        successors = [];
        failureReason = null;
        if (Refined && !IsNominalAware(instruction) && !IsNullableScalarAware(_module, instruction, state.Stack) &&
            !IsEnumAware(instruction, state.Stack))
            WidenNominalOperands(state, GetOperandCount(instruction));
        else if (Refined && !IsElementReferenceAware(instruction))
            WidenElementReferences(state, GetOperandCount(instruction));
        switch (instruction.OpCode)
        {
            case OpCode.LoadUpvalue:
                if (!TryValidateUpvalue(function, instruction, out failureReason))
                    return false;
                state.Stack.Add(CellReadType(function.CaptureTypeNames is { } captureTypes &&
                    instruction.Operand < captureTypes.Count ? captureTypes[instruction.Operand] : null));
                break;
            case OpCode.StoreUpvalue:
                if (!TryValidateUpvalue(function, instruction, out failureReason) ||
                    !TryPop(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                break;
            case OpCode.CreateUpvalueReference:
                if (!TryValidateUpvalue(function, instruction, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.FromDynamicReference(IlValueType.Dynamic));
                break;
            case OpCode.FreshLocalCell:
                if (!function.CapturedLocals.Contains(instruction.Operand))
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidSlotMetadata,
                        $"Function '{function.Name}' refreshes local slot {instruction.Operand}, " +
                        "which holds no shared cell.",
                        function,
                        instruction);
                    return false;
                }
                break;
            case OpCode.FreshGlobalCell:
                if (!GetCapturedGlobalSlots(_module).Contains(instruction.Operand))
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidSlotMetadata,
                        $"Function '{function.Name}' refreshes global slot {instruction.Operand}, " +
                        "which holds no shared cell.",
                        function,
                        instruction);
                    return false;
                }
                break;
            case OpCode.MakeClosure:
                if (!TryTransferMakeClosure(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CallValue:
                if (!TryTransferCallValue(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.LoadConstant:
                if (!TryGetConstantType(function, instruction, out IlValueType constantType, out failureReason))
                    return false;
                state.Stack.Add(constantType);
                break;
            case OpCode.LoadLocal:
                if (!TryGetLocal(function, instruction, state, out IlValueType localType, out failureReason))
                    return false;
                // A captured local is read as the type its variable is declared with (typedCells).
                if (localType.IsDynamic && function.CellTypeNames is { } cellTypes &&
                    cellTypes.TryGetValue(instruction.Operand, out string? cellTypeName) &&
                    function.CapturedLocals.Contains(instruction.Operand))
                {
                    localType = CellReadType(cellTypeName);
                }
                // A struct local whose load feeds a mutating receiver is loaded as its address, so the
                // mutation lands in the local, as it lands in the virtual machine's shared object.
                if (Refined && localType.IsNominal && localType.Nominal is IlStructLayout &&
                    addressLoads?.Contains(instructionIndex) == true)
                {
                    localType = IlValueType.FromReference(localType);
                }
                state.Stack.Add(localType);
                break;
            case OpCode.LoadGlobal:
                if ((uint)instruction.Operand >= (uint)state.Globals.Length)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidSlotMetadata,
                        $"Function '{function.Name}' loads an invalid global slot.",
                        function,
                        instruction);
                    return false;
                }
                if (state.Globals[instruction.Operand] is not IlValueType globalType)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.GlobalTypeUnknown,
                        $"Function '{function.Name}' reads global '{_module.GlobalNames[instruction.Operand]}' " +
                        "before its IL type is known.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(globalType);
                break;
            case OpCode.StoreLocal:
                if (!TryPop(function, instruction, state, out IlValueType storedType, out failureReason))
                    return false;
                if ((uint)instruction.Operand >= (uint)state.Locals.Length)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidSlotMetadata,
                        $"Function '{function.Name}' stores an invalid local slot.",
                        function,
                        instruction);
                    return false;
                }
                if (Refined && _uniformLocals.Contains(instruction.Operand))
                    storedType = storedType.Widen();
                if (state.Locals[instruction.Operand] is IlValueType existingType)
                {
                    if (!CanConvert(storedType, existingType))
                    {
                        if (Refined && (storedType.IsNominal || existingType.IsNominal))
                            _conflictingLocal = instruction.Operand;
                        failureReason = Fallback(
                            FletIlFallbackCode.LocalTypeConflict,
                            $"Local slot {instruction.Operand} cannot convert '{storedType.DisplayName}' to " +
                            $"'{existingType.DisplayName}' inside '{function.Name}'.",
                            function,
                            instruction);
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
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidSlotMetadata,
                        $"Function '{function.Name}' stores an invalid global slot.",
                        function,
                        instruction);
                    return false;
                }
                if (state.Globals[instruction.Operand] is IlValueType existingGlobalType)
                {
                    if (!CanConvert(storedGlobalType, existingGlobalType))
                    {
                        failureReason = Fallback(
                            FletIlFallbackCode.GlobalTypeConflict,
                            $"Global '{_module.GlobalNames[instruction.Operand]}' cannot convert " +
                            $"'{storedGlobalType.DisplayName}' to '{existingGlobalType.DisplayName}'.",
                            function,
                            instruction);
                        return false;
                    }
                    storedGlobalType = existingGlobalType;
                }
                state.SetGlobal(instruction.Operand, storedGlobalType);
                break;
            case OpCode.CreateLocalReference:
                if (!TryGetLocal(function, instruction, state, out IlValueType referencedLocal, out failureReason))
                    return false;
                // A captured slot is a shared cell, so a reference to it is the cell itself, exactly as the
                // virtual machine builds it; the cell outlives the frame and aliases the closure's view.
                if (function.CapturedLocals.Contains(instruction.Operand))
                {
                    state.Stack.Add(IlValueType.FromDynamicReference(IlValueType.Dynamic));
                    break;
                }
                // No reference path knows a .NET Nullable: a referenced nullable scalar local is kept uniform, by
                // the retry a conflicting local starts.
                if (Refined && IlNullableScalarType.Is(referencedLocal, out _))
                {
                    _conflictingLocal = instruction.Operand;
                    failureReason = Fallback(
                        FletIlFallbackCode.LocalTypeConflict,
                        $"Local slot {instruction.Operand} holds a nullable scalar and is referenced inside " +
                        $"'{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(referencedLocal.IsReference
                    ? referencedLocal
                    : IlValueType.FromReference(referencedLocal));
                break;
            case OpCode.CreateGlobalReference:
                if (GetCapturedGlobalSlots(_module).Contains(instruction.Operand) &&
                    (uint)instruction.Operand < (uint)state.Globals.Length)
                {
                    state.Stack.Add(IlValueType.FromDynamicReference(IlValueType.Dynamic));
                    break;
                }
                if ((uint)instruction.Operand >= (uint)state.Globals.Length ||
                    state.Globals[instruction.Operand] is not IlValueType referencedGlobal)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.GlobalTypeUnknown,
                        $"Function '{function.Name}' references a global with no known IL type.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(IlValueType.FromReference(referencedGlobal));
                break;
            case OpCode.CreateObjectFieldReference:
                if (Refined && TryGetTypedFieldReference(instruction, state, out IlValueType fieldReference))
                {
                    state.Stack[^1] = fieldReference;
                    break;
                }
                if (!TryPopReceiver(function, instruction, state, out IlValueType objectReference, out failureReason))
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
                IlValueType elementReference = IlValueType.FromDynamicReference(GetIndexedType(indexedReference));
                // Refined: held as receiver and index until something needs the runtime's reference object.
                state.Stack.Add(Refined ? IlValueType.FromElementReference(elementReference) : elementReference);
                break;
            case OpCode.LoadReference:
                if (!TryPop(function, instruction, state, out IlValueType loadedReference, out failureReason))
                    return false;
                if (!loadedReference.IsReference)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidReferenceMetadata,
                        $"LoadReference expects a managed reference inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(ContractTypedReferenceLoad(loadedReference) ?? loadedReference.ElementType);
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
                    failureReason = Fallback(
                        FletIlFallbackCode.ReferenceStoreTypeMismatch,
                        $"StoreReference received incompatible IL types inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                if (instruction.OpCode == OpCode.StoreReference)
                    state.Stack.Add(storedReference.ElementType);
                break;
            case OpCode.CheckType:
                if (!TryValidateTypeCheck(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CastType:
                // The guard of `value as T` tests a dynamic value: a typed or nominal one is boxed first, and the
                // CheckType after the guard narrows it again, so a downcast between two classes lowers too.
                if (!TryPeek(function, instruction, state, out IlValueType castSource, out failureReason))
                    return false;
                if (castSource.IsVoid ||
                    (uint)instruction.Operand >= (uint)_module.Constants.Count ||
                    _module.Constants[instruction.Operand].Kind != FletValueKind.String)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidMetadataReference,
                        $"Function '{function.Name}' contains an invalid cast.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack[^1] = IlValueType.Dynamic;
                break;
            case OpCode.TypeIs:
                if (!TryPop(function, instruction, state, out IlValueType testedType, out failureReason))
                    return false;
                if (testedType.IsVoid ||
                    (uint)instruction.Operand >= (uint)_module.Constants.Count ||
                    _module.Constants[instruction.Operand].Kind != FletValueKind.String)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidMetadataReference,
                        $"Function '{function.Name}' contains an invalid runtime type test.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.CopyValue:
                if (!TryPop(function, instruction, state, out IlValueType copiedType, out failureReason))
                    return false;
                if (copiedType.IsVoid)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.VoidValueUse,
                        $"Function '{function.Name}' cannot copy a Void value.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(copiedType.IsNominalReference ? copiedType.ElementType : copiedType);
                break;
            case OpCode.CreateError:
                if (instruction.Operand is < 1 or > 2 || state.Stack.Count < instruction.Operand)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Function '{function.Name}' constructs Error with invalid arguments.",
                        function,
                        instruction);
                    return false;
                }
                for (int index = 0; index < instruction.Operand; index++)
                {
                    if (!TryPop(function, instruction, state, out IlValueType errorArgument, out failureReason))
                        return false;
                    if (!errorArgument.IsString && !errorArgument.IsDynamic)
                    {
                        failureReason = Fallback(
                            FletIlFallbackCode.UnsupportedErrorArgument,
                            $"Error arguments must be String inside '{function.Name}'.",
                            function,
                            instruction);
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
                        instruction,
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
                    failureReason = Fallback(
                        FletIlFallbackCode.UnsignedNegation,
                        $"Unary negation requires a signed numeric type inside function '{function.Name}'.",
                        function,
                        instruction);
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
                    failureReason = Fallback(
                        FletIlFallbackCode.VoidValueUse,
                        $"Void values cannot be compared inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                if (equalityLeft.IsNumeric && equalityRight.IsNumeric &&
                    !TryPromoteNumeric(function, instruction, equalityLeft, equalityRight, out _, out failureReason))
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
                        instruction,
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
                    failureReason = Fallback(
                        FletIlFallbackCode.VoidValueUse,
                        $"Void cannot be converted to Bool inside '{function.Name}'.",
                        function,
                        instruction);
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
                if (!TryPop(function, instruction, state, out IlValueType conditionType, out failureReason))
                    return false;
                if (conditionType.IsVoid)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.VoidValueUse,
                        $"Void cannot be used as a condition inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                if (!TryValidateTarget(function, instruction, endPoint, out failureReason))
                    return false;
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
                    failureReason = Fallback(
                        FletIlFallbackCode.StackImbalance,
                        $"Throw leaves extra values on the IL stack inside '{function.Name}'.",
                        function,
                        instruction);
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
            case OpCode.CallExtern:
                if (!TryTransferExternCall(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.MakeEnum:
                if ((uint)instruction.Operand >= (uint)_module.Enums.Count ||
                    (uint)instruction.Operand2 >= (uint)_module.Enums[instruction.Operand].Variants.Count)
                {
                    failureReason = Fallback(FletIlFallbackCode.InvalidMetadataReference,
                        $"Function '{function.Name}' constructs an invalid enum variant.", function, instruction);
                    return false;
                }
                FletEnumDefinition enumDefinition = _module.Enums[instruction.Operand];
                // A payload travels as dynamic values, so a data-carrying variant needs no special shape:
                // the helper applies the same payload type rule the VM applies.
                int payloadCount = enumDefinition.Variants[instruction.Operand2].PayloadTypes.Count;
                if (state.Stack.Count < payloadCount)
                {
                    failureReason = Fallback(FletIlFallbackCode.InvalidOperandMetadata,
                        $"Enum construction inside '{function.Name}' has an invalid stack shape.",
                        function, instruction);
                    return false;
                }
                if (Refined && payloadCount == 1 && IsAnyPayload(enumDefinition.Variants[instruction.Operand2]))
                    types!.GetSpecializedVariant(instruction.Operand, instruction.Operand2, state.Stack[^1]);
                for (int index = 0; index < payloadCount; index++)
                {
                    if (!TryPop(function, instruction, state, out _, out failureReason))
                        return false;
                }
                // Built here, so a value of the enum: refined, it stays the enum object it is built as.
                state.Stack.Add(Refined && types!.GetEnumType(instruction.Operand, enumDefinition.Name) is { } built
                    ? IlValueType.FromNominal(built)
                    : IlValueType.FromDynamic(enumDefinition.Name));
                break;
            case OpCode.IsEnumVariant:
                if ((uint)instruction.Operand >= (uint)_module.Enums.Count ||
                    (uint)instruction.Operand2 >= (uint)_module.Enums[instruction.Operand].Variants.Count)
                {
                    failureReason = Fallback(FletIlFallbackCode.InvalidMetadataReference,
                        $"Function '{function.Name}' matches an invalid enum variant.", function, instruction);
                    return false;
                }
                // Matching only compares the enum and variant names, exactly as the VM does, so a payload
                // changes nothing here.
                if (!TryPopEnumSubject(function, instruction, state, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.Boolean);
                break;
            case OpCode.GetEnumPayload:
                bool enumSubject = state.Stack.Count > 0 && IsEnumValue(state.Stack[^1]);
                if (!TryPopEnumSubject(function, instruction, state, out failureReason))
                    return false;
                // The opcode carries only the payload index, as in the VM, so the extracted value stays
                // dynamic rather than claiming the declared payload type of a variant it does not name — unless
                // the check that follows says what it must be (TryGetCheckedPayloadType).
                state.Stack.Add(Refined && enumSubject &&
                                TryGetCheckedPayloadType(function, instructionIndex, endPoint, out IlValueType checkedPayload)
                    ? checkedPayload
                    : IlValueType.FromDynamic(FletTypeFacts.Any));
                break;
            case OpCode.MakeRecord:
            case OpCode.CopyRecord:
            case OpCode.GetRecordField:
            case OpCode.UpdateRecordField:
                if (!TryTransferRecordOperation(function, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.CreateObject:
                if ((uint)instruction.Operand >= (uint)_module.Classes.Count)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidMetadataReference,
                        $"Function '{function.Name}' creates an invalid class id.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(
                    types?.GetStruct(instruction.Operand) is { } createdStruct
                        ? IlValueType.FromNominal(createdStruct)
                        : types?.GetClass(instruction.Operand) is { Definition.IsAbstract: false } created
                            ? IlValueType.FromNominal(created)
                            : IlValueType.FromDynamic(_module.Classes[instruction.Operand].Name));
                break;
            case OpCode.GetObjectField:
                if (!TryPopReceiver(function, instruction, state, out IlValueType objectValue, out failureReason))
                    return false;
                state.Stack.Add(GetObjectFieldType(instruction, objectValue));
                break;
            case OpCode.SetObjectField:
            case OpCode.InitializeObjectField:
                if (!TryPop(function, instruction, state, out IlValueType fieldValue, out failureReason) ||
                    !TryPopReceiver(function, instruction, state, out IlValueType fieldReceiver, out failureReason))
                {
                    return false;
                }
                IlValueType fieldType = GetObjectFieldType(instruction, fieldReceiver);
                if (!CanConvert(fieldValue, fieldType))
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.FieldStoreTypeMismatch,
                        $"Object field assignment cannot convert '{fieldValue.DisplayName}' to " +
                        $"'{fieldType.DisplayName}' inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(fieldType);
                break;
            case OpCode.CreateList:
                if (instruction.Operand < 0 || state.Stack.Count < instruction.Operand)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Function '{function.Name}' creates a List with invalid element metadata.",
                        function,
                        instruction);
                    return false;
                }
                IlValueType listElementType = InferCommonDynamicType(
                    state.Stack.Skip(state.Stack.Count - instruction.Operand));
                state.Stack.RemoveRange(state.Stack.Count - instruction.Operand, instruction.Operand);
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.MakeListType(listElementType.DisplayName)));
                break;
            case OpCode.AppendChildren:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                break;
            // Futures (IlDynamicOperations.Futures.cs): a Future is a dynamic value; completing one and attaching a
            // continuation consume their operands.
            case OpCode.CreateFuture:
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Future));
                break;
            case OpCode.CompletedFuture:
                if (!TryPop(function, instruction, state, out _, out failureReason))
                    return false;
                state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Future));
                break;
            case OpCode.CompleteFuture or OpCode.FutureThen:
                if (!TryPop(function, instruction, state, out _, out failureReason) ||
                    !TryPop(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                break;
            case OpCode.CreateCollection:
                string? collectionName = (FletValueKind)instruction.Operand switch
                {
                    FletValueKind.Set => FletTypeFacts.Set,
                    FletValueKind.Deque => FletTypeFacts.Deque,
                    FletValueKind.PriorityQueue => FletTypeFacts.PriorityQueue,
                    FletValueKind.PersistentList => FletTypeFacts.PersistentList,
                    FletValueKind.PersistentMap => FletTypeFacts.PersistentMap,
                    FletValueKind.SortedSet => FletTypeFacts.SortedSet,
                    FletValueKind.SortedMap => FletTypeFacts.SortedMap,
                    FletValueKind.SlotMap => FletTypeFacts.SlotMap,
                    _ => null
                };
                if (instruction.Operand2 == 1 && collectionName is not null &&
                    !TryPopDynamic(function, instruction, state, out _, out failureReason))
                {
                    return false;
                }
                if (collectionName is null || instruction.Operand2 is not (0 or 1))
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Function '{function.Name}' creates a collection of an unknown kind.",
                        function,
                        instruction);
                    return false;
                }
                state.Stack.Add(IlValueType.FromDynamic(collectionName));
                break;
            case OpCode.CreateMap:
                int mapValueCount = instruction.Operand * 2;
                if (instruction.Operand < 0 || state.Stack.Count < mapValueCount)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Function '{function.Name}' creates a Map with invalid entry metadata.",
                        function,
                        instruction);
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
                    failureReason = Fallback(
                        FletIlFallbackCode.IndexStoreTypeMismatch,
                        $"Indexed assignment cannot convert '{indexedValue.DisplayName}' to " +
                        $"'{indexedElement.DisplayName}' inside '{function.Name}'.",
                        function,
                        instruction);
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
                // The iteration's version, then its index (both Int, checked when emitted), then the iterated value.
                if (!TryPopMany(function, instruction, state, 2, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType iteratedType, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(GetIteratedType(iteratedType));
                break;
            case OpCode.GetIterationValue:
                // As GetIterationItem, the value of the entry instead of its key.
                if (!TryPopMany(function, instruction, state, 2, out failureReason) ||
                    !TryPopDynamic(function, instruction, state, out IlValueType mapType, out failureReason))
                {
                    return false;
                }
                state.Stack.Add(GetIterationValueType(mapType));
                break;
            case OpCode.CheckRangeStep:
                if (!TryPeek(function, instruction, state, out IlValueType rangeStep, out failureReason))
                    return false;
                if (!rangeStep.IsNumeric && !rangeStep.IsDynamic)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.NonNumericOperand,
                        $"Range step must be numeric inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                break;
            case OpCode.GetNativeProperty:
                if (!TryPopNativeReceiver(function, instruction, state, out IlValueType propertyReceiver, out failureReason))
                    return false;
                state.Stack.Add(GetNativeMemberType(instruction, propertyReceiver, NativeMemberKind.Property));
                break;
            case OpCode.CallNativeMethod:
                if (instruction.Operand2 < 0 || state.Stack.Count < instruction.Operand2 + 1)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Native method call has invalid argument metadata inside '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                IlValueType? lastArgument = instruction.Operand2 > 0 ? state.Stack[^1] : null;
                state.Stack.RemoveRange(state.Stack.Count - instruction.Operand2, instruction.Operand2);
                if (!TryPopNativeReceiver(function, instruction, state, out IlValueType methodReceiver, out failureReason))
                    return false;
                if (forIl && VirtualMachineWorkerMember(instruction, methodReceiver) is string workerMember)
                {
                    failureReason = WorkerStaysOnTheVirtualMachine(function, instruction, workerMember);
                    return false;
                }
                state.Stack.Add(TryGetCollectionLookupWithFallback(instruction, methodReceiver, lastArgument) ??
                    GetNativeMemberType(instruction, methodReceiver, NativeMemberKind.Method));
                break;
            case OpCode.Return:
                if (!TryPop(function, instruction, state, out IlValueType returnedType, out failureReason))
                    return false;
                if (!CanConvert(returnedType, returnType, isChecked: true))
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.ReturnTypeMismatch,
                        $"Function '{function.Name}' cannot convert return type '{returnedType.DisplayName}' to " +
                        $"'{returnType.DisplayName}'.",
                        function,
                        instruction);
                    return false;
                }
                if (state.Stack.Count != 0)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.StackImbalance,
                        $"Function '{function.Name}' returns with extra values on its IL stack.",
                        function,
                        instruction);
                    return false;
                }
                return true;
            case OpCode.Halt:
                if (!returnType.IsVoid)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Only a Void module initializer may contain Halt in '{function.Name}'.",
                        function,
                        instruction);
                    return false;
                }
                if (state.Stack.Count != 0)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.StackImbalance,
                        $"Module initializer '{function.Name}' halts with extra IL stack values.",
                        function,
                        instruction);
                    return false;
                }
                return true;
            default:
                failureReason = Fallback(
                    FletIlFallbackCode.UnsupportedOpcode,
                    $"Opcode '{instruction.OpCode}' is not supported by the typed IL backend yet " +
                    $"in function '{function.Name}'.",
                    function,
                    instruction);
                return false;
        }

        if (instructionIndex + 1 >= endPoint)
        {
            failureReason = Fallback(
                FletIlFallbackCode.StackImbalance,
                $"Function '{function.Name}' reaches the end of its bytecode without returning.",
                function,
                instruction);
            return false;
        }
        successors = [instructionIndex + 1];
        return true;
    }

    private bool TryTransferFletCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)_module.Functions.Count)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Function '{caller.Name}' calls an invalid Froglet function id.",
                caller,
                instruction);
            return false;
        }

        FletFunction callee = _module.Functions[instruction.Operand];
        if (instruction.Operand2 != callee.ParameterCount || state.Stack.Count < callee.ParameterCount)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Call to '{callee.Name}' has invalid argument metadata.",
                caller,
                instruction);
            return false;
        }
        // A function that captures receives its environment from the function value that carries it, so a
        // direct call cannot supply one. The virtual machine refuses the same call with FLET9012.
        if (callee.Captures.Count != 0)
        {
            failureReason = Fallback(
                FletIlFallbackCode.ClosureUnsupported,
                $"Called function '{callee.Name}' captures {callee.Captures.Count} cell(s) and has no " +
                "environment on a direct call.",
                caller,
                instruction);
            return false;
        }

        for (int index = callee.ParameterCount - 1; index >= 0; index--)
        {
            FletParameterInfo parameter = callee.Parameters[index];
            string? parameterTypeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            IlValueType parameterType;
            if (parameterTypeName is null)
            {
                // An untyped callee parameter is fully supported: the callee lowers it as the
                // dynamic representation and the call site boxes the argument into a FletValue.
                parameterType = IlValueType.Dynamic;
            }
            else if (!MapParameterType(callee, parameter, parameterTypeName, out parameterType) || parameterType.IsVoid)
            {
                failureReason = Fallback(
                    FletIlFallbackCode.CalleeParameterTypeUnsupported,
                    $"Parameter '{parameter.Name}' of called function '{callee.Name}' has no concrete IL type.",
                    caller,
                    instruction);
                return false;
            }
            if (parameter.IsReference)
                parameterType = IlValueType.FromReference(parameterType);

            IlValueType argumentType = state.Stack[^1].WithoutOrigin();
            state.Stack.RemoveAt(state.Stack.Count - 1);
            if ((parameter.IsReference && argumentType != parameterType &&
                 (!argumentType.IsDynamicReference ||
                  !CanConvert(argumentType.ElementType, parameterType.ElementType))) ||
                (!parameter.IsReference && !CanConvert(argumentType, parameterType, isChecked: true)))
            {
                failureReason = Fallback(
                    FletIlFallbackCode.CallArgumentTypeMismatch,
                    $"Call to '{callee.Name}' cannot convert '{argumentType.DisplayName}' to " +
                    $"'{parameterType.DisplayName}'.",
                    caller,
                    instruction);
                return false;
            }
        }

        if (!MapRefinedType(callee.RuntimeReturnTypeName ?? callee.ReturnTypeName, out IlValueType returnType))
        {
            failureReason = Fallback(
                FletIlFallbackCode.CalleeReturnTypeUnsupported,
                $"Called function '{callee.Name}' has no concrete IL return type.",
                caller,
                instruction);
            return false;
        }
        state.Stack.Add(returnType.IsVoid ? IlValueType.Null : returnType);
        return true;
    }

    /// <summary>
    /// An extern's arguments are its function's own parameters, so they arrive typed; its result is the
    /// exact C type mapped back, and a <c>Void</c> one is null, as for a native function.
    /// </summary>
    private bool TryTransferExternCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)_module.Externs.Count ||
            instruction.Operand2 != _module.Externs[instruction.Operand].Parameters.Count ||
            state.Stack.Count < instruction.Operand2)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Function '{caller.Name}' calls an invalid extern function.",
                caller,
                instruction);
            return false;
        }

        FletExternFunction declaration = _module.Externs[instruction.Operand];
        int start = state.Stack.Count - instruction.Operand2;
        for (int index = 0; index < declaration.Parameters.Count; index++)
        {
            // A ref is read and written through a managed reference to the variable; one held any other way
            // (a dynamic reference to a captured local) has no typed path to the native cell.
            if (declaration.Parameters[index].IsReference && !state.Stack[start + index].IsManagedReference)
            {
                failureReason = Fallback(
                    FletIlFallbackCode.InvalidOperandMetadata,
                    $"Function '{caller.Name}' passes a ref to extern '{declaration.Name}' that is not a typed " +
                    "reference.",
                    caller,
                    instruction);
                return false;
            }
        }
        state.Stack.RemoveRange(start, instruction.Operand2);
        state.Stack.Add(MapExternResult(declaration.ReturnType));
        return true;
    }

    /// <summary>
    /// The IL type an extern's C value is held in — its result, or one of its parameters without the <c>ref</c>:
    /// null for Void, as for a native function; a Pointer as the Int it is erased to; a <c>String?</c> or a
    /// <c>Pointer?</c> as the dynamic value a nullable is.
    /// </summary>
    internal static IlValueType MapExternResult(FletExternType type)
    {
        // A record travels through the typed lowering as a dynamic value named by its display name.
        if (type.IsRecord)
            return IlValueType.FromDynamic(type.RecordName!);
        if (type.Scalar == FletExternScalar.Void)
            return IlValueType.Null;
        string name = type.Scalar == FletExternScalar.Pointer
            ? FletTypeFacts.Int
            : FletExternType.ScalarTypeName(type.Scalar);
        TryMapType(type.IsNullable ? $"{name}?" : name, out IlValueType mapped);
        return mapped;
    }

    private bool TryTransferNativeCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if (host is null)
        {
            failureReason = Fallback(
                FletIlFallbackCode.NativeHostMissing,
                $"Function '{caller.Name}' requires a native host for IL compilation.",
                caller,
                instruction);
            return false;
        }
        NativeFunctionDescriptor descriptor;
        try
        {
            descriptor = host.GetFunction(instruction.Operand);
        }
        catch (ArgumentOutOfRangeException)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Function '{caller.Name}' calls an invalid native function id.",
                caller,
                instruction);
            return false;
        }
        if (forIl && descriptor.ModuleName == "std" && descriptor.Name == FletTypeFacts.Worker)
        {
            failureReason = WorkerStaysOnTheVirtualMachine(caller, instruction, "Worker.spawn");
            return false;
        }
        if (instruction.Operand2 < descriptor.MinimumArguments ||
            instruction.Operand2 > descriptor.MaximumArguments ||
            state.Stack.Count < instruction.Operand2)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Native call '{descriptor.QualifiedName}' has invalid argument metadata.",
                caller,
                instruction);
            return false;
        }

        // A standard-library global is typed by its arguments, exactly as the emitter will emit it.
        if (IlStandardCalls.TryClassify(descriptor, state.Stack, instruction.Operand2, out IlStandardCall standard))
        {
            state.Stack.RemoveRange(state.Stack.Count - instruction.Operand2, instruction.Operand2);
            state.Stack.Add(standard.Result);
            return true;
        }

        state.Stack.RemoveRange(state.Stack.Count - instruction.Operand2, instruction.Operand2);
        if (!TryMapType(descriptor.ReturnTypeName, out IlValueType returnType))
        {
            failureReason = Fallback(
                FletIlFallbackCode.NativeReturnTypeUnknown,
                $"Native function '{descriptor.QualifiedName}' returns dynamic type " +
                $"'{descriptor.ReturnTypeName ?? FletTypeFacts.Any}', which requires the general IL tier.",
                caller,
                instruction);
            return false;
        }
        state.Stack.Add(returnType.IsVoid ? IlValueType.Null : returnType);
        return true;
    }

    /// <summary>
    /// Record values travel as dynamic values. Construction, copy, field read and copy-with each pop what the
    /// virtual machine pops and push what it pushes; the runtime helpers apply the same checks it applies.
    /// </summary>
    private bool TryTransferRecordOperation(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        bool indexedByField = instruction.OpCode is OpCode.GetRecordField or OpCode.UpdateRecordField;
        int recordId = indexedByField ? instruction.Operand2 : instruction.Operand;
        if ((uint)recordId >= (uint)_module.Records.Count)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                $"Function '{caller.Name}' uses an unknown record.",
                caller,
                instruction);
            return false;
        }

        FletRecordDefinition definition = _module.Records[recordId];
        if (indexedByField && (uint)instruction.Operand >= (uint)definition.Fields.Count)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                $"Function '{caller.Name}' uses an unknown field of record '{definition.Name}'.",
                caller,
                instruction);
            return false;
        }

        switch (instruction.OpCode)
        {
            case OpCode.MakeRecord:
                if (instruction.Operand2 != definition.Fields.Count)
                {
                    failureReason = Fallback(
                        FletIlFallbackCode.InvalidOperandMetadata,
                        $"Record '{definition.Name}' is built with an invalid field count.",
                        caller,
                        instruction);
                    return false;
                }
                for (int index = 0; index < definition.Fields.Count; index++)
                {
                    if (!TryPop(caller, instruction, state, out _, out failureReason))
                        return false;
                }
                break;
            case OpCode.CopyRecord:
                if (!TryPopRecordReceiver(caller, instruction, state, out failureReason))
                    return false;
                break;
            case OpCode.GetRecordField:
                if (!TryPopRecordReceiver(caller, instruction, state, out failureReason))
                    return false;
                break;
            default:
                if (!TryPop(caller, instruction, state, out _, out failureReason))
                    return false;
                if (!TryPopRecordReceiver(caller, instruction, state, out failureReason))
                    return false;
                break;
        }

        // Refined: a record with a generated layout is carried as its struct, and a field read is typed by
        // the field's contract, which the record's construction checked.
        IlRecordLayout? layout = types?.GetRecord(recordId);
        if (instruction.OpCode == OpCode.GetRecordField)
        {
            FletRecordFieldDefinition field = definition.Fields[instruction.Operand];
            state.Stack.Add(layout is not null && !layout.FieldTypes[instruction.Operand].IsDynamic
                ? layout.FieldTypes[instruction.Operand]
                : ContractTypedFieldRead(field) ?? IlValueType.FromDynamic(field.TypeName ?? FletTypeFacts.Any));
            return true;
        }

        state.Stack.Add(layout is not null
            ? IlValueType.FromNominal(layout)
            : IlValueType.FromDynamic(definition.Name));
        return true;
    }

    /// <summary>
    /// With <c>typedMaps</c> (the C backend), a field read from a record held uniformly — one with a String
    /// field, say — typed by the field's contract when that contract is exactly <c>Int</c>, <c>Bool</c> or
    /// <c>String</c>: the virtual machine checks it when the record is built and on every <c>with</c>, and a
    /// value of those kinds is stored as itself, so `road.minutes` is an Int, `best[place] + road.minutes`
    /// is typed Int arithmetic rather than a dynamic sum, and `road.to` can key a typed map or queue. Float
    /// stays dynamic: the virtual machine may keep an Int in a Float slot, and a typed read would then divide
    /// differently.
    /// </summary>
    private IlValueType? ContractTypedFieldRead(FletRecordFieldDefinition field)
    {
        if (!typedMaps || Refined || field.TypeName != (field.RuntimeTypeName ?? field.TypeName))
            return null;
        return field.TypeName switch
        {
            FletTypeFacts.Int => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)),
            FletTypeFacts.Bool => IlValueType.Boolean,
            FletTypeFacts.String => IlValueType.String,
            _ => null
        };
    }

    /// <summary>
    /// With <c>typedMaps</c> (the C backend), the value read through a dynamic reference whose element contract is
    /// exactly <c>Int</c>, <c>Bool</c> or <c>String</c> — `m[k]` of a <c>Map&lt;String, String&gt;</c> in `m[k] += "!"`,
    /// a typed list's element, a field — typed by that contract, as a record field's read is
    /// (<see cref="ContractTypedFieldRead"/>): every store into such an element meets the contract first, so the
    /// compound assignment is typed arithmetic or concatenation rather than a dynamic sum.
    /// </summary>
    private IlValueType? ContractTypedReferenceLoad(IlValueType reference)
    {
        if (!typedMaps || Refined || !reference.IsDynamicReference)
            return null;
        return reference.DynamicTypeName switch
        {
            FletTypeFacts.Int => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)),
            FletTypeFacts.Bool => IlValueType.Boolean,
            FletTypeFacts.String => IlValueType.String,
            _ => null
        };
    }

    /// <summary>
    /// A record operation's receiver: dynamic, as always, or in refined lowering any nominal value — one of
    /// another type is boxed by the emitter and refused by the same check a dynamic one meets.
    /// </summary>
    private bool TryPopRecordReceiver(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason) =>
        TryPopReceiver(caller, instruction, state, out _, out failureReason);

    /// <summary>
    /// The receiver of an opcode that takes a dynamic one, or in refined lowering a nominal one: the emitter
    /// handles it as it is, or boxes it and meets the same check a dynamic receiver meets.
    /// </summary>
    private bool TryPopReceiver(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        if (Refined && state.Stack.Count > 0 && (state.Stack[^1].IsNominal || state.Stack[^1].IsNominalReference))
        {
            type = state.Stack[^1];
            state.Stack.RemoveAt(state.Stack.Count - 1);
            failureReason = null;
            return true;
        }
        return TryPopDynamic(caller, instruction, state, out type, out failureReason);
    }

    /// <summary>
    /// A function value becomes a dynamic value carrying the shared cells it captures. Each capture must
    /// resolve to a cell the generated method can reach: a captured global's static cell, a captured local
    /// cell of the enclosing frame, or one of the enclosing closure's own upvalues.
    /// </summary>
    private bool TryTransferMakeClosure(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)_module.Functions.Count)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                $"Function '{caller.Name}' builds a function value from an unknown function.",
                caller,
                instruction);
            return false;
        }

        FletFunction target = _module.Functions[instruction.Operand];
        IReadOnlySet<int> capturedGlobals = GetCapturedGlobalSlots(_module);
        foreach (FletCapture capture in target.Captures)
        {
            bool reachable = capture.Source switch
            {
                FletCaptureSource.Global => capturedGlobals.Contains(capture.Slot),
                FletCaptureSource.Local => caller.CapturedLocals.Contains(capture.Slot),
                FletCaptureSource.Upvalue => (uint)capture.Slot < (uint)caller.Captures.Count,
                _ => false
            };
            if (reachable)
                continue;

            failureReason = Fallback(
                FletIlFallbackCode.InvalidSlotMetadata,
                $"Function value '{target.Name}' captures {capture.Source} slot {capture.Slot}, " +
                $"which '{caller.Name}' holds no shared cell for.",
                caller,
                instruction);
            return false;
        }

        state.Stack.Add(IlValueType.FromDynamic(FletTypeFacts.Any));
        return true;
    }

    /// <summary>
    /// The type a read of a closure's cell pushes. A cell holds a dynamic value; with <c>typedCells</c> (the C and web
    /// builds) one whose variable is declared with a type every store is checked against (a typed parameter or
    /// variable, a const: FletFunction.CellTypeNames) is read as that type, as a parameter of that type is, so that
    /// members of a page handle or a String's concatenation keep their static types inside a function that makes a
    /// closure (FLETC1511). The emitters convert the cell's value as they convert any dynamic value to its type.
    /// </summary>
    private IlValueType CellReadType(string? declaredType)
    {
        if (!typedCells || declaredType is null || declaredType == FletTypeFacts.Any ||
            declaredType == FletTypeFacts.Any + "?" || FletTypeFacts.IsFunctionType(declaredType))
        {
            return IlValueType.Dynamic;
        }
        return TryMapType(declaredType, out IlValueType mapped) && !mapped.IsVoid && !mapped.IsNull &&
            !mapped.IsReference
            ? mapped
            : IlValueType.Dynamic;
    }

    private bool TryValidateUpvalue(
        FletFunction function,
        Instruction instruction,
        out FletIlFallbackReason? failureReason)
    {
        if ((uint)instruction.Operand < (uint)function.Captures.Count)
        {
            failureReason = null;
            return true;
        }

        failureReason = Fallback(
            FletIlFallbackCode.InvalidSlotMetadata,
            $"Function '{function.Name}' reaches upvalue slot {instruction.Operand}, which it does not capture.",
            function,
            instruction);
        return false;
    }

    /// <summary>
    /// The global slots some function captures, which therefore live in a shared cell for the whole run.
    /// This is the same question the virtual machine answers when it allocates <c>_globalCells</c>, asked of
    /// the same metadata, so both backends put the same globals behind a cell.
    /// </summary>
    internal static IReadOnlySet<int> GetCapturedGlobalSlots(BytecodeModule module) =>
        CapturedGlobalSlots.GetValue(module, static key => key.Functions
            .SelectMany(function => function.Captures)
            .Where(capture => capture.Source == FletCaptureSource.Global &&
                (uint)capture.Slot < (uint)key.GlobalNames.Count)
            .Select(capture => capture.Slot)
            .ToHashSet());

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BytecodeModule, IReadOnlySet<int>>
        CapturedGlobalSlots = new();

    /// <summary>Calls a function value: the target and its arguments are dynamic, and so is the result.</summary>
    private bool TryTransferCallValue(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        int argumentCount = instruction.Operand2;
        if (argumentCount < 0 || state.Stack.Count < argumentCount + 1)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Function value call inside '{caller.Name}' has invalid argument metadata.",
                caller,
                instruction);
            return false;
        }

        for (int index = 0; index < argumentCount; index++)
        {
            if (!TryPop(caller, instruction, state, out IlValueType argumentType, out failureReason))
                return false;
            // A ref argument reaches the callee as a reference value, and the generated dispatch hands
            // its arguments over as plain Froglet values: it has no way to bind one to a byref parameter.
            // The VM binds it, so the function stays there rather than being lowered into a call that
            // would fail at runtime. This is independent of captures.
            if (!argumentType.IsReference)
                continue;
            failureReason = Fallback(
                FletIlFallbackCode.ClosureUnsupported,
                $"A function value call inside '{caller.Name}' passes a ref argument, which the generated " +
                "dispatch cannot bind.",
                caller,
                instruction);
            return false;
        }

        if (!TryPopDynamic(caller, instruction, state, out IlValueType target, out failureReason))
            return false;

        state.Stack.Add(CallValueResultType(target));
        return true;
    }

    /// <summary>
    /// The type a call through a function value pushes. With <c>typedCells</c> (the C and web builds), a target whose
    /// static type is a function type returns that type's result: every way into a slot of a function type checks the
    /// value's signature against it (FLET2005), and the function checks its own returns, so a List or a Map that comes
    /// back keeps its type, as a cell's value does (CellReadType). Otherwise, and for a target of unknown signature,
    /// the result is a dynamic Any (CellReadType's own rule); the emitters convert it as they convert any dynamic value
    /// to its type.
    /// </summary>
    /// <example>
    /// In the C and web builds, for the target's static type:
    /// <code>
    /// f: fun(): List&lt;Int&gt;          f() pushes List&lt;Int&gt;   (FLETC1510 on f().length before: it was Any)
    /// f: fun(): Map&lt;String, Int&gt;   f() pushes Map&lt;String, Int&gt;
    /// f: fun(Int): Int              f(2) pushes Int
    /// f: fun(): Void, or Any g     f(), g() push Any
    /// </code>
    /// The IL tier (typedCells false) pushes Any in every case.
    /// </example>
    private IlValueType CallValueResultType(IlValueType target) =>
        target.DynamicTypeName is { } signature &&
        FletTypeFacts.TryGetFunctionType(signature, out _, out string result)
            ? CellReadType(result)
            : IlValueType.Dynamic;

    private bool TryTransferObjectMethodCall(
        FletFunction caller,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                $"Function '{caller.Name}' calls an object method with invalid metadata.",
                caller,
                instruction);
            return false;
        }

        int argumentCount = instruction.Operand2;
        if (argumentCount < 0 || state.Stack.Count < argumentCount + 1)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidOperandMetadata,
                $"Method call inside '{caller.Name}' has invalid argument metadata.",
                caller,
                instruction);
            return false;
        }

        for (int index = 0; index < argumentCount; index++)
        {
            // The receiver needs Froglet's dynamic representation for runtime dispatch,
            // but method arguments may already have concrete IL types.
            if (!TryPop(caller, instruction, state, out _, out failureReason))
                return false;
        }

        if (!TryPopReceiver(caller, instruction, state, out IlValueType receiverType, out failureReason))
            return false;
        if (HasCapturingObjectMethod(instruction, receiverType))
        {
            failureReason = Fallback(
                FletIlFallbackCode.ClosureUnsupported,
                "An object method that captures has no environment on a method call.",
                caller,
                instruction);
            return false;
        }

        state.Stack.Add(GetObjectMethodType(instruction, receiverType));
        return true;
    }

    private bool HasCapturingObjectMethod(Instruction instruction, IlValueType receiverType)
    {
        if (receiverType.DynamicTypeName is not string receiverName ||
            (uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return false;
        }
        FletClass? classDefinition = _module.Classes.FirstOrDefault(candidate => candidate.Name == receiverName);
        FletMethod? method = classDefinition?.FindMethod(_module.Constants[instruction.Operand].AsString());
        return method is not null && (uint)method.FunctionId < (uint)_module.Functions.Count &&
            _module.Functions[method.FunctionId].Captures.Count != 0;
    }

    /// <summary>
    /// Two paths can reach one point carrying different IL types for the same value — the arms of a match
    /// that yields a payload on one side and a typed constant on the other. Rather than refuse the function,
    /// the merged slot widens to the dynamic representation and the narrower path converts on its own edge.
    /// </summary>
    /// <remarks>
    /// The widening is deliberately narrow, because the conversion has to be emittable. Only the top of the
    /// stack widens, only when the depths match and nothing below it differs, and only when every way into
    /// the merge point is an unconditional jump: a conditional branch carries its condition above the value,
    /// so the value could not be converted at the branch, and a fall-through has no edge of its own to
    /// convert on — the lowered state records one stack per instruction, not one per edge. Widening is
    /// monotone, from a concrete type to the dynamic one and never back, so re-queueing the merge point
    /// still terminates.
    /// </remarks>
    private bool TryWidenMergedStack(
        FletFunction function,
        Instruction instruction,
        int instructionIndex,
        int endPoint,
        FlowState existing,
        FlowState incoming,
        Queue<int> pending,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        bool widenable = instruction.OpCode == OpCode.Jump &&
            existing.Stack.Count == incoming.Stack.Count &&
            existing.Stack.Count > 0 &&
            existing.Stack.Take(existing.Stack.Count - 1)
                .SequenceEqual(incoming.Stack.Take(incoming.Stack.Count - 1)) &&
            CanWidenToDynamic(existing.Stack[^1]) &&
            CanWidenToDynamic(incoming.Stack[^1]) &&
            OnlyReachedByJumps(function, instructionIndex, endPoint) &&
            !UsesExceptionRegions(function, endPoint);

        if (!widenable)
        {
            failureReason = Fallback(
                FletIlFallbackCode.ControlFlowStackMismatch,
                $"Control-flow paths have incompatible IL stacks in function '{function.Name}'.",
                function,
                instruction);
            return false;
        }

        if (existing.Stack[^1] == IlValueType.Dynamic)
            return true;

        existing.Stack[^1] = IlValueType.Dynamic;
        pending.Enqueue(instructionIndex);
        return true;
    }

    /// <summary>
    /// Two paths whose stacks differ only in the source type of dynamic values (<c>upcoming ?? source.next()</c>
    /// joins a <c>Future&lt;Received&gt;?</c> local with the Any a call returned) already hold one representation,
    /// FletValue: the merged slot forgets the type name, and no path converts anything. Monotone like the widening,
    /// from a named dynamic type to the plain one, so re-queueing the merge point still terminates.
    /// </summary>
    private static bool TryMergeDynamicStacks(FlowState existing, FlowState incoming, int instructionIndex,
        Queue<int> pending)
    {
        if (existing.Stack.Count != incoming.Stack.Count)
            return false;
        for (int index = 0; index < existing.Stack.Count; index++)
        {
            IlValueType left = existing.Stack[index];
            IlValueType right = incoming.Stack[index];
            if (left != right && !(left.IsDynamic && right.IsDynamic && !left.IsNominal && !right.IsNominal))
                return false;
        }
        bool changed = false;
        for (int index = 0; index < existing.Stack.Count; index++)
        {
            if (existing.Stack[index] == incoming.Stack[index] || existing.Stack[index] == IlValueType.Dynamic)
                continue;
            existing.Stack[index] = IlValueType.Dynamic;
            changed = true;
        }
        if (changed)
            pending.Enqueue(instructionIndex);
        return true;
    }

    /// <summary>
    /// Typed IL runs Futures, but a worker's family, and the Futures of joining it and of a channel's send, receive
    /// and next, still live in the virtual machine (StandardWorkers.cs): a module that spawns a worker, or awaits one
    /// of those on a receiver typed Worker or WorkerChannel, stays on the VM. The blocking forms run on typed IL.
    /// </summary>
    private FletIlFallbackReason WorkerStaysOnTheVirtualMachine(FletFunction function, Instruction instruction,
        string operation) =>
        Fallback(
            FletIlFallbackCode.AsyncUnsupported,
            $"{operation} runs on the virtual machine's worker scheduler, in function '{function.Name}'.",
            function,
            instruction);

    private string? VirtualMachineWorkerMember(Instruction instruction, IlValueType receiverType)
    {
        if (receiverType.DynamicTypeName is not string receiverName ||
            (uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return null;
        }
        string member = _module.Constants[instruction.Operand].AsString();
        return FletTypeFacts.GetRuntimeTypeName(receiverName) switch
        {
            FletTypeFacts.Worker when member == "join" => "Worker.join",
            FletTypeFacts.WorkerChannel when member is "send" or "receive" or "next" => "WorkerChannel." + member,
            _ => null
        };
    }

    /// <summary>A value widens only if the emitter can convert it to the dynamic representation.</summary>
    private static bool CanWidenToDynamic(IlValueType type) =>
        !type.IsReference && !type.IsVoid &&
        (type.IsDynamic || type.IsNumeric || type.IsBoolean || type.IsString || type.IsNull || type.IsNominal);

    /// <summary>
    /// True when control can only arrive at this point through an unconditional jump: the instruction before
    /// it must not be able to fall into it. Every other edge would need a conversion the emitter has no site
    /// for.
    /// </summary>
    private bool OnlyReachedByJumps(FletFunction function, int instructionIndex, int endPoint)
    {
        if (instructionIndex <= function.EntryPoint || instructionIndex >= endPoint)
            return false;

        return _module.Instructions[instructionIndex - 1].OpCode is
            OpCode.Jump or OpCode.Return or OpCode.Throw or OpCode.Halt;
    }

    /// <summary>
    /// True when the body opens an exception region. A jump that crosses one is emitted as `leave`, which
    /// empties the evaluation stack, so a value cannot be converted on that edge and carried across. The
    /// lowerer cannot tell which jump the emitter will turn into a `leave`, so it declines to widen anywhere
    /// in such a function rather than guess.
    /// </summary>
    private bool UsesExceptionRegions(FletFunction function, int endPoint)
    {
        for (int index = function.EntryPoint; index >= 0 && index < endPoint && index < _module.Instructions.Count;
             index++)
        {
            if (_module.Instructions[index].OpCode == OpCode.EnterTry)
                return true;
        }

        return false;
    }

    private bool TryMergeState(
        FletFunction function,
        Instruction instruction,
        int instructionIndex,
        int endPoint,
        FlowState incoming,
        FlowState?[] states,
        Queue<int> pending,
        out FletIlFallbackReason? failureReason)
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
        if (!existing.Stack.SequenceEqual(incoming.Stack) &&
            !TryMergeDynamicStacks(existing, incoming, instructionIndex, pending) &&
            !TryWidenMergedStack(function, instruction, instructionIndex, endPoint, existing, incoming, pending,
                out failureReason))
        {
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
                if (Refined && (existing.Locals[index]!.Value.IsNominal || incoming.Locals[index]!.Value.IsNominal))
                    _conflictingLocal = index;
                failureReason = Fallback(
                    FletIlFallbackCode.ControlFlowLocalTypeMismatch,
                    $"Control-flow paths disagree about local slot {index} in function '{function.Name}'.",
                    function,
                    instruction);
                return false;
            }
        }
        // States sharing their globals agree on every one of them.
        for (int index = 0; !ReferenceEquals(existing.Globals, incoming.Globals) && index < existing.Globals.Length;
             index++)
        {
            if (existing.Globals[index] is null && incoming.Globals[index] is IlValueType incomingGlobal)
            {
                existing.SetGlobal(index, incomingGlobal);
                pending.Enqueue(instructionIndex);
            }
            else if (incoming.Globals[index] is not null && existing.Globals[index] != incoming.Globals[index])
            {
                failureReason = Fallback(
                    FletIlFallbackCode.ControlFlowGlobalTypeMismatch,
                    $"Control-flow paths disagree about global slot {index} in function '{function.Name}'.",
                    function,
                    instruction);
                return false;
            }
        }
        return true;
    }

    private bool TryGetConstantType(
        FletFunction function,
        Instruction instruction,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        type = default;
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                "IL bytecode references an invalid constant.",
                function,
                instruction);
            return false;
        }

        FletValue value = _module.Constants[instruction.Operand];
        type = value.Kind switch
        {
            FletValueKind.Integer => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Int)),
            FletValueKind.Float => IlValueType.FromNumeric(GetRequiredNumericType(FletTypeFacts.Float)),
            FletValueKind.Bool => IlValueType.Boolean,
            FletValueKind.String => IlValueType.String,
            FletValueKind.Null => IlValueType.Null,
            // Dimensional constants carry a unit, so they stay dynamic FletValues: the existing dynamic
            // arithmetic and comparison helpers already enforce the unit rules the VM applies.
            FletValueKind.Length => IlValueType.FromDynamic(FletTypeFacts.Length),
            FletValueKind.LengthUnit => IlValueType.FromDynamic(FletTypeFacts.LengthUnit),
            _ => default
        };
        if (value.Kind is FletValueKind.Integer or FletValueKind.Float or FletValueKind.Bool or
            FletValueKind.String or FletValueKind.Null or FletValueKind.Length or FletValueKind.LengthUnit)
            return true;

        FletIlFallbackCode fallbackCode = value.Kind switch
        {
            FletValueKind.Function => FletIlFallbackCode.ClosureUnsupported,
            _ => FletIlFallbackCode.UnsupportedConstantKind
        };
        failureReason = Fallback(
            fallbackCode,
            $"Constant kind '{value.Kind}' is not supported by the typed IL backend yet.",
            function,
            instruction);
        return false;
    }

    private bool TryValidateTypeCheck(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        if (!TryPeek(function, instruction, state, out IlValueType actualType, out failureReason))
            return false;
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            failureReason = Fallback(
                FletIlFallbackCode.InvalidMetadataReference,
                $"Function '{function.Name}' contains an invalid type check.",
                function,
                instruction);
            return false;
        }

        string expectedName = _module.Constants[instruction.Operand].AsString();
        if (!MapRefinedType(expectedName, out IlValueType expectedType) ||
            !CanConvert(actualType, expectedType, isChecked: true))
        {
            failureReason = Fallback(
                FletIlFallbackCode.RuntimeTypeCheckUnprovable,
                $"Runtime type check '{expectedName}' cannot be removed safely in function '{function.Name}'.",
                function,
                instruction);
            return false;
        }
        if (expectedType.IsVoid)
            expectedType = IlValueType.Null;
        state.Stack[^1] = expectedType;
        return true;
    }

    private bool TryGetLocal(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        type = default;
        failureReason = null;
        if ((uint)instruction.Operand >= (uint)state.Locals.Length ||
            state.Locals[instruction.Operand] is not IlValueType knownType)
        {
            failureReason = Fallback(
                FletIlFallbackCode.LocalTypeUnknown,
                $"Function '{function.Name}' reads local slot {instruction.Operand} before its IL type is known.",
                function,
                instruction);
            return false;
        }
        type = knownType;
        return true;
    }

    private bool TryPopNumericPair(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType left,
        out IlValueType right,
        out FletIlFallbackReason? failureReason)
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

        failureReason = Fallback(
            FletIlFallbackCode.NonNumericOperand,
            $"Opcode '{instruction.OpCode}' requires numeric operands inside function '{function.Name}'.",
            function,
            instruction);
        return false;
    }

    private bool TryPopDynamic(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        if (!TryPop(function, instruction, state, out type, out failureReason))
            return false;
        if (type.IsDynamic)
            return true;
        failureReason = Fallback(
            FletIlFallbackCode.DynamicReceiverExpected,
            $"Opcode '{instruction.OpCode}' requires a dynamic Froglet value, found '{type.DisplayName}' " +
            $"inside function '{function.Name}'.",
            function,
            instruction);
        return false;
    }

    /// <summary>
    /// Pops the receiver of a native property or method. A native member takes a Froglet value, so a typed String,
    /// Bool or number is accepted too: the emitter boxes it on the way in, and it is reported here as a dynamic value
    /// of its own runtime type, which is what selects the member — <c>text.length</c> on a <c>String</c> parameter
    /// resolves to String.length, not to every member called <c>length</c>.
    /// </summary>
    private bool TryPopNativeReceiver(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        if (!TryPop(function, instruction, state, out type, out failureReason))
            return false;
        if (type.IsDynamic)
            return true;

        string? runtimeTypeName = type switch
        {
            { IsString: true } => FletTypeFacts.String,
            { IsBoolean: true } => FletTypeFacts.Bool,
            { IsNumeric: true } => type.NumericType!.CanonicalName,
            _ => null
        };
        if (runtimeTypeName is not null)
        {
            type = IlValueType.FromDynamic(runtimeTypeName);
            return true;
        }

        failureReason = Fallback(
            FletIlFallbackCode.DynamicReceiverExpected,
            $"Opcode '{instruction.OpCode}' requires a dynamic Froglet value, found '{type.DisplayName}' " +
            $"inside function '{function.Name}'.",
            function,
            instruction);
        return false;
    }

    private IlValueType GetObjectFieldType(Instruction instruction, IlValueType receiverType)
    {
        if ((uint)instruction.Operand2 >= (uint)_module.Classes.Count)
            return IlValueType.Dynamic;
        FletClass classDefinition = _module.Classes[instruction.Operand2];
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
        if ((uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return IlValueType.Dynamic;
        }
        string memberName = _module.Constants[instruction.Operand].AsString();
        if (TryGetCollectionMemberType(instruction, receiverType, memberName, kind, out IlValueType collectionResult))
            return collectionResult;
        if (host is null)
            return IlValueType.Dynamic;
        IEnumerable<NativeMemberDescriptor> candidates = host.GetMemberCandidates(memberName)
            .Where(candidate => candidate.Kind == kind);
        if (receiverType.DynamicTypeName is string receiverName && receiverName != FletTypeFacts.Any)
        {
            // A numeric receiver arrives by its canonical name (Float64, Int64, TryPopNativeReceiver) while its
            // members are declared on the name written in source (Float, Int): both are one numeric type. Without
            // this `x.toFixed(2)` was an Any, which the C backend refuses to store into a Map<String, String>.
            string runtimeName = FletTypeFacts.GetRuntimeTypeName(receiverName);
            FletTypeFacts.TryGetNumericType(runtimeName, out FletNumericType? receiverNumeric);
            candidates = candidates.Where(candidate =>
                string.Equals(candidate.TypeName, runtimeName, StringComparison.Ordinal) ||
                (receiverNumeric is not null &&
                 FletTypeFacts.TryGetNumericType(candidate.TypeName, out FletNumericType? candidateNumeric) &&
                 candidateNumeric == receiverNumeric));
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
            (uint)instruction.Operand >= (uint)_module.Constants.Count ||
            _module.Constants[instruction.Operand].Kind != FletValueKind.String)
        {
            return IlValueType.Dynamic;
        }

        FletClass? classDefinition = _module.Classes.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, receiverName, StringComparison.Ordinal));
        if (classDefinition is null)
            return IlValueType.Dynamic;

        string memberName = _module.Constants[instruction.Operand].AsString();
        FletMethod? method = classDefinition.FindMethod(memberName);
        if (method is null || method.ParameterCount != instruction.Operand2)
            return IlValueType.Dynamic;

        return TryMapType(method.ReturnTypeName, out IlValueType returnType)
            ? (returnType.IsVoid ? IlValueType.Null : returnType)
            : IlValueType.Dynamic;
    }

    /// <summary>
    /// What indexing a receiver gives: a typed list's element, or a dynamic value. With <c>typedMaps</c> — the
    /// C backend asks for it — a typed map's value too, which is as safe to trust as the list's element: both
    /// are the declared type of a collection only typed code writes, and the VM's own indexing hands back
    /// exactly what was stored. The IL tier gets a map's value through <see cref="TryGetCollectionIndexedType"/>,
    /// only for the types whose values have one kind.
    /// </summary>
    private IlValueType GetIndexedType(IlValueType receiverType)
    {
        if (TryGetCollectionIndexedType(receiverType, out IlValueType collectionElement))
            return collectionElement;
        if (receiverType.DynamicTypeName is not null &&
            FletTypeFacts.TryGetListElementType(receiverType.DynamicTypeName, out string elementTypeName) &&
            TryMapType(elementTypeName, out IlValueType elementType))
        {
            return elementType;
        }
        if (typedMaps && receiverType.DynamicTypeName is not null &&
            FletTypeFacts.TryGetMapTypes(receiverType.DynamicTypeName, out _, out string valueTypeName) &&
            TryMapType(valueTypeName, out IlValueType valueType))
        {
            return valueType;
        }
        return IlValueType.Dynamic;
    }

    /// <summary>What a `for` over a receiver binds: a list's element, and with <c>typedMaps</c> a map's key.</summary>
    private IlValueType GetIteratedType(IlValueType receiverType)
    {
        if (TryGetCollectionIteratedType(receiverType, out IlValueType collectionElement))
            return collectionElement;
        if (typedMaps && receiverType.DynamicTypeName is not null &&
            FletTypeFacts.TryGetMapTypes(receiverType.DynamicTypeName, out string keyTypeName, out _) &&
            TryMapType(keyTypeName, out IlValueType keyType))
        {
            return keyType;
        }
        return GetIndexedType(receiverType);
    }

    /// <summary>
    /// What the value of <c>for (key, value in map)</c> binds: what <c>map[key]</c> gives, for a receiver typed as
    /// a map; dynamic for anything else, which the operation itself checks.
    /// </summary>
    private IlValueType GetIterationValueType(IlValueType receiverType) =>
        receiverType.DynamicTypeName is { } receiver &&
        (FletTypeFacts.TryGetMapTypes(receiver, out _, out _) ||
         FletTypeFacts.TryGetKeyedCollectionType(receiver, out _, out _, out _))
            ? GetIndexedType(receiverType)
            : IlValueType.Dynamic;

    private static IlValueType InferCommonDynamicType(IEnumerable<IlValueType> types)
    {
        IlValueType[] values = types.ToArray();
        if (values.Length == 0)
            return IlValueType.Dynamic;
        IlValueType first = values[0];
        return values.All(type => type == first) ? first : IlValueType.Dynamic;
    }

    private bool TryPromoteNumeric(
        FletFunction function,
        Instruction instruction,
        IlValueType left,
        IlValueType right,
        out IlValueType result,
        out FletIlFallbackReason? failureReason)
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

        failureReason = Fallback(
            FletIlFallbackCode.NumericPromotionUnavailable,
            $"Numeric types '{left.DisplayName}' and '{right.DisplayName}' have no safe IL promotion " +
            $"inside function '{function.Name}'.",
            function,
            instruction);
        return false;
    }

    /// <summary>Pops <paramref name="count"/> values off the top of the stack, whatever their types.</summary>
    private bool TryPopMany(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        int count,
        out FletIlFallbackReason? failureReason)
    {
        failureReason = null;
        for (int popped = 0; popped < count; popped++)
        {
            if (!TryPop(function, instruction, state, out _, out failureReason))
                return false;
        }
        return true;
    }

    private bool TryPop(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        type = default;
        failureReason = null;
        if (state.Stack.Count == 0)
        {
            failureReason = Fallback(
                FletIlFallbackCode.StackImbalance,
                $"Opcode '{instruction.OpCode}' underflows the IL stack inside function '{function.Name}'.",
                function,
                instruction);
            return false;
        }

        int index = state.Stack.Count - 1;
        type = state.Stack[index];
        state.Stack.RemoveAt(index);
        return true;
    }

    private bool TryPeek(
        FletFunction function,
        Instruction instruction,
        FlowState state,
        out IlValueType type,
        out FletIlFallbackReason? failureReason)
    {
        type = default;
        failureReason = null;
        if (state.Stack.Count == 0)
        {
            failureReason = Fallback(
                FletIlFallbackCode.StackImbalance,
                $"Opcode '{instruction.OpCode}' underflows the IL stack inside function '{function.Name}'.",
                function,
                instruction);
            return false;
        }
        type = state.Stack[^1];
        return true;
    }

    private bool TryValidateTarget(
        FletFunction function,
        Instruction instruction,
        int endPoint,
        out FletIlFallbackReason? failureReason)
    {
        if (instruction.Operand >= function.EntryPoint && instruction.Operand < endPoint)
        {
            failureReason = null;
            return true;
        }

        failureReason = Fallback(
            FletIlFallbackCode.InvalidJumpTarget,
            $"Function '{function.Name}' contains a jump outside its bytecode body.",
            function,
            instruction);
        return false;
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
        // A Duration or an Angle is always a Float at run time (FletTypeFacts.IsRuntimeValueAssignableTo), its dimension
        // checked at compile time: carried as a Float64, as Float is, rather than as a dynamic value — the units kernel
        // ran 21 times slower than C# for it.
        if (typeName is FletTypeFacts.Duration or FletTypeFacts.Angle &&
            FletTypeFacts.TryGetNumericType(FletTypeFacts.Float, out FletNumericType? floatType))
        {
            type = IlValueType.FromNumeric(floatType!);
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

    /// <remarks>
    /// <c>isChecked</c> says whether the virtual machine checks the value's contract at this point — a
    /// parameter, a return, a type check — so that a dynamic value may enter a nominal slot through a
    /// conversion that repeats that check. Anywhere else a nominal slot accepts only a value already proven to
    /// be of its type.
    /// </remarks>
    private static bool CanConvert(IlValueType source, IlValueType target, bool isChecked = false)
    {
        if (source == target)
            return true;
        // A scalar or null is a value of its nullable scalar. Where a contract is checked, a nullable scalar
        // meets a scalar's as the dynamic value it stands for, null refused.
        if (IlNullableScalarType.Is(target, out IlNullableScalarType? nullableTarget) &&
            (source.IsNull ||
             ((source.IsNumeric || source.IsBoolean) && CanConvert(source, nullableTarget.Underlying, isChecked))))
            return true;
        if (isChecked && IlNullableScalarType.Is(source, out _) && (target.IsNumeric || target.IsBoolean))
            return CanConvert(IlValueType.Dynamic, target, isChecked);
        if (source.IsNominalReference || target.IsNominalReference)
        {
            // A struct's address and its value convert into each other: a load, or a spill to a temporary
            // whose address a struct method takes as its receiver.
            if (ReferenceEquals(source.Nominal, target.Nominal) && (source.IsNominal || target.IsNominal))
                return true;
            return source.IsNominalReference && target.IsDynamic;
        }
        if (source.IsNominal || target.IsNominal)
        {
            if (source.IsNominal && target.IsNominal)
                return ReferenceEquals(source.Nominal, target.Nominal) || IsClassUpcast(source, target) ||
                    IsEnumWidening(source, target) ||
                    // Down to a derived class only where the virtual machine checks the contract (an argument, a
                    // return), as a smart cast or an `is` binding leaves it: the emitter checks it there too. An
                    // enum value meets another contract of its enum the same way.
                    (isChecked && (IsClassUpcast(target, source) || IsSameEnum(source, target)));
            if (source.IsNominal)
                return target.IsDynamic;
            return isChecked && source.IsDynamic;
        }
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

    /// <summary>
    /// A class value read as one of its base classes: the generated .NET class derives from the base's, so the same
    /// reference is already of the target type and the conversion emits nothing.
    /// </summary>
    internal static bool IsClassUpcast(IlValueType source, IlValueType target) =>
        source.IsNominal && target.IsNominal &&
        source.Nominal is IlClassLayout derived && target.Nominal is IlClassLayout baseLayout &&
        derived.DerivesFrom(baseLayout);

    private static FletNumericType GetRequiredNumericType(string typeName)
    {
        if (FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType))
            return numericType!;
        throw new InvalidOperationException($"Missing built-in numeric type '{typeName}'.");
    }
}
