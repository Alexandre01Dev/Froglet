using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Sum types and errors: enums and <c>Result</c> as value structs, <c>null</c>, the <c>Error</c> value, and
/// <c>try</c>/<c>catch</c>/<c>finally</c>/<c>throw</c> through the status the rest of the emitter already
/// propagates.
/// </summary>
/// <remarks>
/// <para>
/// <b>Exceptions without unwinding.</b> A failure natively is a status code and a jump to the one epilogue,
/// which releases everything the frame holds. Inside a <c>try</c> body the jump goes to the handler instead.
/// Every instruction is emitted by the shared code exactly as it would be anywhere else, and only afterwards
/// are its <c>goto flet_done</c> failure exits pointed at a landing pad of its own: there, a failure the
/// interpreter would not catch still goes to the epilogue, the loops being left settle what they deferred,
/// and every record the handler reads that is still taken apart into C variables is put back into a cell,
/// because after a handler, as after any label, nothing is virtual. A <c>return</c> is the exception — its
/// exit is not a failure, and a failure while converting the returned value is the caller's, as it is in the
/// interpreter, which checks a return contract after the frame is gone.
/// </para>
/// <para>
/// <b>Strings, for now.</b> The backend has no string yet. An <c>Error</c> needs only static ones — its code
/// and message are literals, or the runtime's own codes — so a string constant and an error's <c>code</c> are
/// carried as C expressions of static strings that only the operations here consume: building an error,
/// comparing two of them, checking one against <c>String</c>. Anything else that meets one finds no C type
/// for it and refuses, which is the failure mode the rest of the emitter is built around.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private static readonly IlValueType ErrorType = IlValueType.FromDynamic(FletTypeFacts.Error);

    private CTryRegions? _tryRegions;

    private CTryRegions TryRegions => _tryRegions ??= CTryRegions.Compute(module, typed.Function, typed.EndPoint);

    /// <summary>String slots, as C expressions of static strings: see the remarks.</summary>
    private readonly Dictionary<int, string> _staticStrings = [];

    /// <summary>
    /// Value structs whose variant the code just tested, by depth: after `Duplicate; IsEnumVariant v;
    /// JumpIfFalse L` the fall-through has the subject as `v`, and a label only that jump reaches has it as the
    /// other variant when there are two. A payload read then names its field instead of selecting by tag.
    /// Kept only across the instructions of a match arm's head; anything else forgets it.
    /// </summary>
    private readonly Dictionary<int, int> _knownVariants = [];

    /// <summary>
    /// Slots holding a String payload just read out of a value struct: a literal, by the module's test, so a
    /// CHECK_TYPE against String that follows the read cannot fail and is no code.
    /// </summary>
    private readonly HashSet<int> _literalPayloads = [];

    /// <summary>A variant test about to be branched on: the jump, the subject's depth, the variant.</summary>
    private (int Jump, int Depth, int Variant, int EnumId)? _variantTest;

    /// <summary>What a label reached by a single variant test learns, installed when the label is emitted.</summary>
    private readonly Dictionary<int, (int Depth, int Excluded, int EnumId)> _labelNarrowing = [];

    /// <summary>The landing pads of each handler, written where the handler starts.</summary>
    private readonly Dictionary<int, StringBuilder> _handlerPads = [];

    /// <summary>Enums whose boxed cells this function makes or tests, by definition.</summary>
    private readonly SortedSet<int> _boxedEnums = [];

    /// <summary>Records an enum's variant table as used, with the records its payload contracts name.</summary>
    private void UseBoxedEnum(int enumId)
    {
        if (_boxedEnums.Add(enumId))
            _usedRecords.UnionWith(CValueModel.RecordsOfEnum(module, enumId));
    }

    /// <summary>Every sum struct this function's code names, so the unit can declare it.</summary>
    internal IReadOnlyCollection<string> UsedSumTypes
    {
        get
        {
            HashSet<string> used = new(_declarations.Values.Where(CValueModel.IsSumCType), StringComparer.Ordinal);
            used.UnionWith(_boxedEnums.Select(CValueModel.VariantTableUse));
            used.UnionWith(_sumConversions);
            IEnumerable<IlValueType> boundary = typed.ParameterTypes.Append(typed.ReturnType);
            foreach (IlValueType type in boundary)
            {
                if (CValueModel.TryGetCType(module, type, atBoundary: IsEntryPoint) is { } cType &&
                    CValueModel.IsSumCType(cType))
                    used.Add(cType);
            }
            return used;
        }
    }

    /// <summary>
    /// Emits one instruction: the sum-type cases here, everything else through the shared dispatch, and then
    /// the failure exits of a protected instruction pointed at its handler.
    /// </summary>
    private bool TryEmitWithSumTypes(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        if (TryRegions.Refusal is { } refusal)
        {
            reason = refusal;
            return false;
        }

        // What the shared code clears at a label and above the stack top, this clears for its own slots.
        if (_labels.Contains(index))
            _staticStrings.Clear();
        foreach (int dead in _staticStrings.Keys.Where(depth => depth >= state.Stack.Count).ToList())
            _staticStrings.Remove(dead);

        if (TryRegions.IsHandlerStart(index) && !TryEnterHandler(index, state, out reason))
            return false;
        TrackKnownVariantsBefore(index, instruction, state);
        ForgetCheckedSlots(index, instruction, state);

        int handler = TryRegions.HandlerOf(index);
        Dictionary<int, VirtualRecord>? virtualLocals = handler >= 0 ? new(_virtualLocals) : null;
        int start = _body.Length;

        if (instruction.OpCode == OpCode.Jump && !TryWidenOnJump(instruction, state, out reason))
            return false;

        bool? handled = TryEmitSumTypeInstruction(index, instruction, state, out reason);
        if (handled == false)
            return false;
        if (handled is null && !TryEmitInstruction(index, instruction, state, out reason))
            return false;

        if (handler >= 0 && instruction.OpCode != OpCode.Return)
            RouteFailuresToHandler(index, start, handler, virtualLocals!);
        TrackKnownVariantsAfter(index, instruction, state);
        if (instruction.OpCode == OpCode.Throw)
            _reachable = false;
        return true;
    }

    private void TrackKnownVariantsBefore(int index, Instruction instruction, FlowState state)
    {
        if (_labels.Contains(index))
        {
            _knownVariants.Clear();
            if (_labelNarrowing.Remove(index, out (int Depth, int Excluded, int EnumId) narrowing) &&
                SumLayoutAt(state, narrowing.Depth) is { } layout && layout.EnumId == narrowing.EnumId)
            {
                int[] others = Enumerable.Range(0, layout.Variants.Length)
                    .Where(variant => variant != narrowing.Excluded && layout.Variants[variant].Present).ToArray();
                if (others.Length == 1)
                    _knownVariants[narrowing.Depth] = others[0];
            }
        }

        if (instruction.OpCode != OpCode.CheckType || _labels.Contains(index))
            _literalPayloads.Clear();
        // Only the instructions of an arm's head keep what is known; any other may write the slot.
        if (instruction.OpCode is not (OpCode.Duplicate or OpCode.GetEnumPayload or OpCode.IsEnumVariant or
                OpCode.JumpIfFalse or OpCode.Pop or OpCode.CheckType))
            _knownVariants.Clear();
        foreach (int dead in _knownVariants.Keys.Where(depth => depth >= state.Stack.Count).ToList())
            _knownVariants.Remove(dead);
    }

    private void TrackKnownVariantsAfter(int index, Instruction instruction, FlowState state)
    {
        int depth = state.Stack.Count;
        switch (instruction.OpCode)
        {
            case OpCode.Duplicate when _knownVariants.TryGetValue(depth - 1, out int variant):
                _knownVariants[depth] = variant;
                break;
            // The subject is consumed; the slot now holds the payload.
            case OpCode.GetEnumPayload:
                _knownVariants.Remove(depth - 1);
                break;
            case OpCode.IsEnumVariant:
                _knownVariants.Remove(depth - 1);
                if (index + 1 < typed.EndPoint && module.Instructions[index + 1].OpCode == OpCode.JumpIfFalse &&
                    index > _function.EntryPoint && module.Instructions[index - 1].OpCode == OpCode.Duplicate &&
                    SumLayoutAt(state, depth - 2) is { } layout && layout.EnumId == instruction.Operand)
                    _variantTest = (index + 1, depth - 2, instruction.Operand2, instruction.Operand);
                break;
            case OpCode.JumpIfFalse when _variantTest is { } test && test.Jump == index:
                _variantTest = null;
                _knownVariants[test.Depth] = test.Variant;
                if (IsReachedOnlyBy(instruction.Operand, index))
                    _labelNarrowing[instruction.Operand] = (test.Depth, test.Variant, test.EnumId);
                break;
        }
        if (instruction.OpCode != OpCode.IsEnumVariant && _variantTest is { } pending && pending.Jump != index + 1)
            _variantTest = null;
    }

    /// <summary>Whether the only way into <paramref name="label"/> is the jump at <paramref name="source"/>.</summary>
    private bool IsReachedOnlyBy(int label, int source)
    {
        if (label <= _function.EntryPoint || module.Instructions[label - 1].OpCode is not
                (OpCode.Jump or OpCode.Return or OpCode.Throw))
            return false;
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            if (index != source && module.Instructions[index] is { OpCode: OpCode.Jump or OpCode.JumpIfFalse or OpCode.EnterTry } jump &&
                jump.Operand == label && typed.States[index - _function.EntryPoint] is not null)
                return false;
        }
        return true;
    }

    /// <summary>
    /// The one edge where the lowering lets two paths disagree on a slot's type: a <c>Jump</c> into a label
    /// only jumps reach, whose top slot it has widened to <c>Any</c> (see <c>TryWidenMergedStack</c>). The
    /// value is boxed into the label's slot on this edge; without it, a <c>match</c> whose arms give an
    /// <c>Int</c> and an <c>Any</c> read the label's dynamic slot on the path that had written the integer.
    /// </summary>
    private bool TryWidenOnJump(Instruction instruction, FlowState state, out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        int target = instruction.Operand - _function.EntryPoint;
        if (depth == 0 || target < 0 || target >= typed.States.Length ||
            typed.States[target] is not { } targetState || targetState.Stack.Count != depth)
            return true;

        IlValueType wanted = targetState.Stack[depth - 1];
        IlValueType have = Effective(state, depth - 1);
        if (!TryGetCType(wanted, $"stack slot {depth - 1}", out string? wantedCType, out reason) ||
            !TryGetCType(have, $"stack slot {depth - 1}", out string? haveCType, out reason))
            return false;
        if (string.Equals(wantedCType, haveCType, StringComparison.Ordinal))
            return true;

        if (!TryPeek(state, depth - 1, out string? value, out reason) ||
            !TryConvert(value!, have, wanted, out string? converted, out reason))
            return false;
        string slot = CTypeNames.StackName(depth - 1, wantedCType!, owned: true);
        StoreInto(slot, wanted, converted!, owned: false, movedFrom: null);
        if (ConversionCanFail(have, wanted))
            EmitStatusCheck();
        ForgetSlot(depth - 1);
        return true;
    }

    /// <summary>
    /// The sum-type cases. Null means the instruction is not one of them and the shared dispatch emits it.
    /// </summary>
    private bool? TryEmitSumTypeInstruction(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return TryEmitSumConstant(index, instruction, depth, out reason);

            case OpCode.Duplicate when _staticStrings.TryGetValue(depth - 1, out string? duplicated):
                // Merge of the strings branch: a literal the native String backs is copied by the general
                // Duplicate too, so the copy's slot holds the String as well as the C literal.
                if (IsBackedText(depth - 1))
                {
                    _staticStrings[depth] = duplicated;
                    BackText(depth, duplicated);
                    return null;
                }
                ForgetSlot(depth);
                _staticStrings[depth] = duplicated;
                return true;

            // Before the string cases: a literal checked against Optional<String> is that, not a String check.
            case OpCode.CheckType when FletTypeFacts.TryGetOptionalValueType(
                                           module.Constants[instruction.Operand].AsString(), out string optionalOf) &&
                                       !module.Constants[instruction.Operand].AsString().EndsWith('?'):
                return TryEmitOptionalCheck(index, state, depth, optionalOf, out reason);

            case OpCode.CheckType when _literalPayloads.Contains(depth - 1) &&
                                       module.Constants[instruction.Operand].AsString() == FletTypeFacts.String:
                return true;

            // Checking a string against String: a static string is one by construction.
            case OpCode.CheckType when _staticStrings.ContainsKey(depth - 1):
                if (module.Constants[instruction.Operand].AsString() == FletTypeFacts.String)
                    return true;
                // Merge of the strings branch: a literal the native String backs is checked like any String.
                if (IsBackedText(depth - 1))
                    return null;
                reason = FletCFallbackReason.UnsupportedType(
                    module.Constants[instruction.Operand].AsString(), "a type check of a String");
                return false;

            case OpCode.Equal or OpCode.NotEqual:
                return TryEmitSumComparison(index, instruction, state, depth, out reason);

            case OpCode.CheckType when IsCheckProvenByCall(index, instruction, state, depth):
                return true;

            case OpCode.CheckType when HasPageHandleCollision(module.Constants[instruction.Operand].AsString()) &&
                                       IsDynamicValue(Effective(state, depth - 1)):
            case OpCode.CheckType when IsNullableRecordContract(module.Constants[instruction.Operand].AsString()) &&
                                       !_virtualSlots.ContainsKey(depth - 1):
                return TryEmitReferenceContractCheck(index, instruction, state, depth, out reason);

            case OpCode.CheckType when module.Constants[instruction.Operand].AsString() is FletTypeFacts.Error or "Error?" &&
                                       IsDynamicValue(Effective(state, depth - 1)):
                return TryEmitErrorCheck(index, instruction, state, depth, out reason);

            case OpCode.CheckType when IsEnumContract(module.Constants[instruction.Operand].AsString()):
                return TryEmitEnumContractCheck(index, instruction, state, depth, out reason);

            // The contract checks the shared code leaves out between two dynamic values, then the shared case.
            case OpCode.Return when !typed.ReturnType.IsVoid:
                return TryEnforceReturnContract(state, depth, out reason) ? null : false;

            case OpCode.CallFlet:
                return TryEnforceParameterContracts(instruction, state, depth, out reason) ? null : false;

            // A dynamic condition is the virtual machine's truthiness test; the shared jump then branches on
            // the bool it leaves in the slot.
            case OpCode.JumpIfFalse when depth > 0 && IsDynamicValue(Effective(state, depth - 1)):
            {
                if (!TryPeek(state, depth - 1, out string? condition, out reason))
                    return false;
                string test = CTypeNames.StackName(depth - 1, "bool", owned: true);
                ForgetSlot(depth - 1);
                Declare(test, "bool", owned: false);
                _body.Append("    ").Append(test).Append(" = froglet_truthy(").Append(condition).AppendLine(");");
                _scalarSlots[depth - 1] = IlValueType.Boolean;
                return null;
            }

            case OpCode.MakeEnum:
                return TryEmitMakeEnum(index, instruction, state, depth, out reason);

            case OpCode.IsEnumVariant:
                return TryEmitIsEnumVariant(index, instruction, state, depth, out reason);

            case OpCode.GetEnumPayload:
                return TryEmitGetEnumPayload(index, instruction, state, depth, out reason);

            case OpCode.TypeIs:
                return TryEmitSumTypeIs(index, instruction, state, depth, out reason);

            case OpCode.CreateError:
                return TryEmitCreateError(index, instruction, state, depth, out reason);

            case OpCode.GetNativeProperty when IsErrorSlot(state, depth - 1):
                return TryEmitErrorProperty(index, instruction, state, depth, out reason);

            // A try is a statement, so the stack is empty when one starts; the handler's state is the
            // lowering's EnterTry state plus the error, and an empty stack is what makes that one slot.
            case OpCode.EnterTry:
                if (depth == 0)
                    return true;
                reason = FletCFallbackReason.UnexpectedStack($"a try entered with {depth} value(s) on the stack");
                return false;

            case OpCode.LeaveTry:
                return true;

            case OpCode.LeaveCatch:
                if (ModuleRethrows)
                    _body.Append("    if (!froglet_leave_catch(status)) goto ").Append(EpilogueLabel).AppendLine(";");
                return true;

            case OpCode.Throw:
                _throwIndex = index;
                return TryEmitThrow(instruction, state, depth, out reason);

            default:
                return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Contracts between dynamic values
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether a value of <paramref name="source"/> needs a runtime test to be held as <paramref name="target"/>:
    /// both are dynamic values — between C types the conversion itself is the test — and the source type is
    /// not assignable to the target's. A null the lowering types as Null needs one only where null is refused.
    /// </summary>
    private bool NeedsDynamicContract(IlValueType declaredSource, IlValueType source, IlValueType target)
    {
        if (!IsDynamicValue(source) || !IsDynamicValue(target) || target.DynamicTypeName is not { } targetName)
            return false;
        if (declaredSource.IsNull)
            return !FletTypeFacts.IsNullableType(targetName);
        if (declaredSource.DynamicTypeName is not { } sourceName)
            return true;
        // A record has two spellings, the display name a slot carries and the runtime key a contract does; the
        // same definition under both is the same type, and checking it would build a record kept virtual.
        if (CValueModel.TryResolveRecordId(module, sourceName, out int sourceRecord) &&
            CValueModel.TryResolveRecordId(module, targetName, out int targetRecord) &&
            sourceRecord == targetRecord && (!sourceName.EndsWith('?') || targetName.EndsWith('?')))
            return false;
        if (FletTypeFacts.IsTypeAssignableTo(sourceName, targetName))
            return false;
        // The same type with its records named by key on one side and by name on the other, also across modules
        // (`Map<String, Pos>` against `Map<String, (Pos's key, declared in another module)>`).
        if (SameTypeIgnoringRecordKeys(sourceName, targetName) ||
            (!sourceName.EndsWith('?') && SameTypeIgnoringRecordKeys(sourceName + "?", targetName)))
            return false;
        // The same two spellings inside a collection: a `Map<String, Diag>?` field read into a parameter whose contract
        // names `Map<String, (Diag's runtime key)>?`. Compared as written, without the keys.
        string sourceDisplay = module.GetDisplayTypeName(sourceName);
        string targetDisplay = module.GetDisplayTypeName(targetName);
        return (sourceDisplay == sourceName && targetDisplay == targetName) ||
            !FletTypeFacts.IsTypeAssignableTo(sourceDisplay, targetDisplay);
    }

    private bool TryEmitContract(string value, string contract, string code, string message,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string test;
        // An enum or a Result is tested as CHECK_TYPE tests it; the runtime's contract tables do not name one.
        if (IsEnumContract(contract))
        {
            if (!TryRenderEnumTest(value, contract, out string? enumTest, out reason))
                return false;
            test = enumTest!;
        }
        // A graph record may have the same display name as a DOM handle (notably Node).
        // Source record contracts carry nominal runtime keys. Do not let the display-name
        // fallback in the field table turn a page argument or result into that record.
        else if (HasPageHandleCollision(contract))
        {
            test = contract.EndsWith('?')
                ? $"(({value}).kind == FROGLET_HANDLE || ({value}).kind == FROGLET_NULL)"
                : $"(({value}).kind == FROGLET_HANDLE)";
        }
        else if (checkTable(contract) is { } table)
        {
            test = $"froglet_check_accepts(&{table}, {value})";
        }
        else
        {
            reason = FletCFallbackReason.UnsupportedType(contract, "a runtime contract");
            return false;
        }
        _body.Append("    if (!").Append(test).AppendLine(") {");
        _body.Append("        froglet_fail(status, \"").Append(code).Append("\", \"")
            .Append(message.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal))
            .AppendLine("\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }

    /// <summary>
    /// A return value is checked against the declared return type once the frame is gone, with FLET2006, as
    /// the virtual machine checks it. Between two C types the conversion is the check; between two dynamic
    /// values the shared code had none, so an `Any` returned as `Int?` was never tested.
    /// </summary>
    private bool TryEnforceReturnContract(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (depth == 0 || ByValueReturn >= 0 ||
            !NeedsDynamicContract(state.Stack[depth - 1], Effective(state, depth - 1), typed.ReturnType))
            return true;
        string contract = _function.RuntimeReturnTypeName ?? _function.ReturnTypeName ?? FletTypeFacts.Any;
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        return TryEmitContract(value!, contract, "FLET2006",
            $"Function '{_function.Name}' expects return type '{_function.ReturnTypeName}'.", out reason);
    }

    /// <summary>A parameter's contract, checked by the caller before the call as the virtual machine does.</summary>
    private bool TryEnforceParameterContracts(Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if ((uint)instruction.Operand >= (uint)module.Functions.Count ||
            calleeParameters(instruction.Operand) is not { } parameters)
            return true;
        FletFunction callee = module.Functions[instruction.Operand];
        for (int argument = 0; argument < parameters.Length && argument < callee.Parameters.Count; argument++)
        {
            int slot = depth - parameters.Length + argument;
            // A record crossing by value is a struct of its fields, typed by construction.
            if (slot < 0 || (instruction.Operand != entryFunctionId &&
                    CValueModel.TryGetByValueRecord(module, parameters[argument]) >= 0) ||
                !NeedsDynamicContract(state.Stack[slot], Effective(state, slot), parameters[argument]))
                continue;
            FletParameterInfo parameter = callee.Parameters[argument];
            // A dynamic value into a struct parameter: the unbox is the contract, and it has to fail before the
            // call as the virtual machine's parameter check does, not inside an argument list.
            if (IsDynamicValue(Effective(state, slot)) &&
                CValueModel.IsSumCType(CValueModel.TryGetCType(module, parameters[argument])))
            {
                if (!TryPeek(state, slot, out string? boxed, out reason) ||
                    !TryConvert(boxed!, Effective(state, slot), parameters[argument], out string? unboxed, out reason))
                    return false;
                _body.Append("    (void)").Append(unboxed).AppendLine(";");
                EmitStatusCheck();
                continue;
            }
            if ((parameter.RuntimeTypeName ?? parameter.TypeName) is not { } contract)
                continue;
            if (!TryPeek(state, slot, out string? value, out reason) ||
                !TryEmitContract(value!, contract, "FLET2005",
                    $"Parameter '{parameter.Name}' expects '{parameter.TypeName}'.", out reason))
                return false;
        }

        return true;
    }

    /// <summary>
    /// A type check of a call's result against the callee's own return type, which the callee has already
    /// enforced on every path (see <see cref="TryEnforceReturnContract"/>): `Int? found = lookup(i)`.
    /// </summary>
    private bool IsCheckProvenByCall(int index, Instruction instruction, FlowState state, int depth)
    {
        if (depth == 0 || _labels.Contains(index) || index - 1 < _function.EntryPoint ||
            module.Instructions[index - 1] is not { OpCode: OpCode.CallFlet } call ||
            calleeReturn?.Invoke(call.Operand) is not { } returned ||
            !TypedBytecodeLowerer.TryMapType(module.Constants[instruction.Operand].AsString(), out IlValueType expected))
            return false;
        return returned == expected && Effective(state, depth - 1) == expected && IsDynamicValue(expected);
    }

    /// <summary>
    /// The display string of an enum held as its value struct, for `str`, `print` and interpolation: boxed into
    /// its cell — the variant's definition and the payloads — and displayed by the runtime function every boxed
    /// enum goes through, so `Circle(3)` reads the same whichever way the value was held. The box is released
    /// with the other temporaries.
    /// </summary>
    private bool TryDisplaySumType(IlValueType type, string value, bool print, out string? display,
        out FletCFallbackReason? reason)
    {
        display = null;
        if (!TryConvert(value, type, IlValueType.Dynamic, out string? boxed, out reason))
            return false;
        display = print ? $"froglet_print_value({boxed}, status)" : $"froglet_text_display_value({boxed}, status)";
        return true;
    }

    /// <summary>
    /// CHECK_TYPE against `Optional&lt;T&gt;`, the spelled-out `T?`: FletTypeFacts answers it as null or a `T`, and
    /// so does this, through `T?`'s contract. A value already statically a `T`, or the null constant, needs no test.
    /// </summary>
    private bool TryEmitOptionalCheck(int index, FlowState state, int depth, string valueType,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string nullable = valueType + "?";
        IlValueType source = Effective(state, depth - 1);
        IlValueType declared = state.Stack[depth - 1];
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        bool proven = declared.IsNull ||
            (source.IsString || declared.IsString) && valueType == FletTypeFacts.String ||
            declared.DynamicTypeName is { } sourceName && FletTypeFacts.IsTypeAssignableTo(sourceName, nullable) ||
            !IsDynamicValue(source);
        if (!proven && !TryEmitContract(value!, nullable, "FLET2005",
                $"Expected a value of type '{module.GetDisplayTypeName(nullable)}'.", out reason))
            return false;
        return TryStore(index, depth - 1, value!, source, owned: false, out reason);
    }

    /// <summary>CHECK_TYPE against Error on a dynamic value: an Error cell, or null where the contract allows it.</summary>
    private bool TryEmitErrorCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        string contract = module.Constants[instruction.Operand].AsString();
        IlValueType source = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!state.Stack[depth - 1].IsNull || !contract.EndsWith('?'))
        {
            string test = contract.EndsWith('?')
                ? $"(froglet_is_error_value({value}) || {value}.kind == FROGLET_NULL)"
                : $"froglet_is_error_value({value})";
            _body.Append("    if (!").Append(test).AppendLine(") {");
            _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
                .Append(contract).AppendLine("'.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }
        return TryStore(index, depth - 1, value!, source, owned: false, out reason);
    }

    /// <summary>A contract naming an enum or a Result, nullable or not.</summary>
    private bool IsEnumContract(string contract) =>
        CValueModel.TryGetBoxedEnum(module, contract) >= 0 ||
        CValueModel.TryGetSumLayout(module, contract.EndsWith('?') ? contract[..^1] : contract) is not null;

    /// <summary>
    /// A C test of a dynamic value against an enum contract, as FletTypeFacts.IsValueAssignableTo answers it: an
    /// enum is any of its variants; a Result instantiation is Ok or Err with a payload its type argument accepts.
    /// </summary>
    private bool TryRenderEnumTest(string value, string contract, out string? test, out FletCFallbackReason? reason)
    {
        test = null;
        reason = null;
        bool nullable = contract.EndsWith('?');
        string name = nullable ? contract[..^1] : contract;
        int enumId = FletTypeFacts.TryGetResultTypes(name, out string success, out string error)
            ? CValueModel.IndexOfEnum(module, FletTypeFacts.Result)
            : CValueModel.IndexOfEnum(module, name);
        if (enumId < 0 || CValueModel.TryGetBoxedEnum(module, module.Enums[enumId].Name) < 0)
        {
            reason = UnsupportedEnum($"a runtime check against '{contract}'");
            return false;
        }

        UseBoxedEnum(enumId);
        string table = CValueModel.VariantTableName(enumId);
        string inner;
        if (name != FletTypeFacts.Result && module.Enums[enumId].Name == FletTypeFacts.Result)
        {
            List<string> variants = [];
            foreach ((int variant, string argument) in new[] { (0, success), (1, error) })
            {
                if (argument == FletTypeFacts.Never)
                    continue;
                string payload = $"froglet_enum_payload({value}, 0)";
                string? payloadTest = checkTable(argument) is { } payloadTable
                    ? $"froglet_check_accepts(&{payloadTable}, {payload})"
                    : PayloadKindTest(payload, argument);
                if (payloadTest is null)
                {
                    reason = FletCFallbackReason.UnsupportedType(argument, "a Result payload check");
                    return false;
                }
                variants.Add($"(froglet_is_variant({value}, &{table}[{variant}]) && {payloadTest})");
            }
            inner = variants.Count == 0 ? "false" : $"({string.Join(" || ", variants)})";
        }
        else
        {
            inner = $"(froglet_variant_index({value}, {table}, {module.Enums[enumId].Variants.Count}) >= 0)";
        }

        test = nullable ? $"({value}.kind == FROGLET_NULL || {inner})" : inner;
        return true;
    }

    /// <summary>
    /// A Result payload's test for the contracts no check table renders, as FletTypeFacts.IsValueAssignableTo answers
    /// them: <c>Error</c> is an Error value or an instance of an error class (the test TryEmitErrorCheck makes), and
    /// <c>Void</c> is null alone. Null otherwise. A bare <c>List</c> is not one of them: the virtual machine accepts any
    /// list, and a native list laid out for its element type would then be read as a list of values.
    /// </summary>
    private static string? PayloadKindTest(string payload, string contract)
    {
        bool nullable = contract.EndsWith('?');
        string? test = (nullable ? contract[..^1] : contract) switch
        {
            FletTypeFacts.Error => $"froglet_is_error_value({payload})",
            FletTypeFacts.Void => $"({payload}.kind == FROGLET_NULL)",
            _ => null
        };
        return test is null || !nullable ? test : $"({payload}.kind == FROGLET_NULL || {test})";
    }

    /// <summary>
    /// CHECK_TYPE against an enum. A dynamic value is tested as the virtual machine tests it, with FLET2005; into
    /// a value struct, the unbox is that test. A value struct of the same enum is already one by construction.
    /// </summary>
    private bool? TryEmitEnumContractCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string contract = module.Constants[instruction.Operand].AsString();
        IlValueType source = Effective(state, depth - 1);
        if (!IsDynamicValue(source))
            return null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason) ||
            !TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!IsDynamicValue(pushed))
            return TryStore(index, depth - 1, value!, source, owned: false, out reason);

        if (!state.Stack[depth - 1].IsNull || !contract.EndsWith('?'))
        {
            if (!TryRenderEnumTest(value!, contract, out string? test, out reason))
                return false;
            _body.Append("    if (!").Append(test).AppendLine(") {");
            _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
                .Append(module.GetDisplayTypeName(contract).Replace("\"", "\\\"", StringComparison.Ordinal))
                .AppendLine("'.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }
        return TryStore(index, depth - 1, value!, source, owned: false, out reason);
    }

    private readonly HashSet<string> _sumConversions = new(StringComparer.Ordinal);

    private int _boxes;

    /// <summary>
    /// The conversions sum types add to the shared ones: a value struct boxed into a cell where a dynamic value
    /// is needed, a dynamic value unboxed into a struct (which tests it), and one struct of an enum into another
    /// of the same enum — `Result&lt;Int, Never&gt;` into the declared `Result&lt;Int, String&gt;` — field by field.
    /// Null when the conversion is not one of these.
    /// </summary>
    private bool? TryConvertSumType(string expression, string? from, string? to, out string? converted,
        out FletCFallbackReason? reason)
    {
        converted = null;
        reason = null;
        // An Error reaching a dynamic slot is boxed into its cell, and read back out of it.
        if (from == CValueModel.ErrorCType && to == "FrogletValue")
        {
            // A boxed Error can be compared with another, which reads its site.
            _sumConversions.Add(CValueModel.ErrorDetailsUse);
            string errorBox = $"flet_box{_boxes++}";
            Declare(errorBox, "FrogletValue", owned: true);
            _body.Append("    froglet_move(&").Append(errorBox).Append(", froglet_error_box(").Append(expression)
                .AppendLine(", status));");
            EmitStatusCheck();
            converted = errorBox;
            return true;
        }
        if (from == "FrogletValue" && to == CValueModel.ErrorCType)
        {
            converted = $"froglet_error_unbox({expression}, status)";
            return true;
        }

        // A struct of scalars reaching a dynamic slot is boxed into an object cell of its class, and read back
        // out of one, which checks the class (CObjectModel.IsBoxedValue).
        int fromStruct = CObjectModel.StructIdOfValueName(from);
        int toStruct = CObjectModel.StructIdOfValueName(to);
        if ((fromStruct >= 0 && to == "FrogletValue") || (from == "FrogletValue" && toStruct >= 0))
        {
            int structId = fromStruct >= 0 ? fromStruct : toStruct;
            if (objects is null || !CObjectModel.IsBoxedValue(module, module.Classes[structId].Name))
            {
                reason = new FletCFallbackReason("FLETC1511",
                    $"A struct '{module.Classes[structId].Name}' with an `equals`, `hashCode` or `toString` hook held as a dynamic value.");
                return false;
            }
            objects.UseBoxedStruct(structId);
            if (fromStruct >= 0)
            {
                string structBox = $"flet_box{_boxes++}";
                Declare(structBox, "FrogletValue", owned: true);
                _body.Append("    froglet_move(&").Append(structBox).Append(", ").Append(from).Append("_box(")
                    .Append(expression).AppendLine(", status));");
                EmitStatusCheck();
                converted = structBox;
                return true;
            }
            converted = $"{to}_unbox({expression}, status)";
            return true;
        }

        bool fromSum = CValueModel.IsSumCType(from);
        bool toSum = CValueModel.IsSumCType(to);
        if (!fromSum && !toSum)
            return null;

        if (fromSum && to == "FrogletValue")
        {
            CValueModel.SumLayout layout = CValueModel.TryGetSumLayoutByCName(module, from!)!;
            UseBoxedEnum(layout.EnumId);
            _sumConversions.Add(from!);
            // A box is a new cell with a count of one, and a converted expression is read as borrowed: the
            // count goes to a slot of its own, released when it is next written or at the epilogue.
            string box = $"flet_box{_boxes++}";
            Declare(box, "FrogletValue", owned: true);
            _body.Append("    froglet_move(&").Append(box).Append(", ").Append(from).Append("_box(").Append(expression)
                .AppendLine(", status));");
            EmitStatusCheck();
            converted = box;
            return true;
        }
        if (from == "FrogletValue" && toSum)
        {
            CValueModel.SumLayout layout = CValueModel.TryGetSumLayoutByCName(module, to!)!;
            UseBoxedEnum(layout.EnumId);
            _sumConversions.Add(to!);
            converted = $"{to}_unbox({expression}, status)";
            return true;
        }
        if (fromSum && toSum &&
            CValueModel.TryGetSumLayoutByCName(module, from!) is { } source &&
            CValueModel.TryGetSumLayoutByCName(module, to!) is { } target && source.EnumId == target.EnumId)
        {
            return TryConvertBetweenLayouts(expression, source, target, out converted, out reason);
        }

        reason = UnsupportedEnum($"the conversion from '{from}' to '{to}'");
        return false;
    }

    private bool TryConvertBetweenLayouts(string expression, CValueModel.SumLayout source,
        CValueModel.SumLayout target, out string? converted, out FletCFallbackReason? reason)
    {
        converted = null;
        reason = null;
        List<string> initialisers = [$".tag = {expression}.tag"];
        for (int variant = 0; variant < source.Variants.Length; variant++)
        {
            // A variant the target cannot hold would be a conversion that can fail; the lowering never asks
            // for one, since it only ever widens a Result's type arguments.
            if (source.Variants[variant].Present && !target.Variants[variant].Present)
            {
                reason = UnsupportedEnum($"narrowing '{source.TypeName}' to '{target.TypeName}'");
                return false;
            }
        }
        foreach (CValueModel.SumField field in target.Fields)
        {
            List<(int Variant, CValueModel.SumField Source)> sources = [];
            for (int variant = 0; variant < source.Variants.Length; variant++)
            {
                if (!source.Variants[variant].Present)
                    continue;
                for (int payload = 0; payload < source.Variants[variant].Payload.Length; payload++)
                {
                    if (target.Variants[variant].Payload[payload] != field)
                        continue;
                    if (source.Variants[variant].Payload[payload].CType != field.CType)
                    {
                        reason = UnsupportedEnum($"converting '{source.TypeName}' to '{target.TypeName}'");
                        return false;
                    }
                    sources.Add((variant, source.Variants[variant].Payload[payload]));
                }
            }
            if (sources.Count == 0)
                continue;
            string value = $"{expression}.{sources[^1].Source.Name}";
            for (int item = sources.Count - 2; item >= 0; item--)
            {
                value = $"({expression}.tag == {sources[item].Variant}u ? {expression}.{sources[item].Source.Name} : {value})";
            }
            initialisers.Add($".{field.Name} = {value}");
        }

        _sumConversions.Add(target.CName);
        converted = $"({target.CName}){{ {string.Join(", ", initialisers)} }}";
        return true;
    }

    /// <summary>A host handle whose name also occurs as the display name of a user record.</summary>
    private bool HasPageHandleCollision(string contract) =>
        FletCDom.IsHandleTypeName(contract) &&
        module.GetRuntimeTypeCheck(contract).Shape is FletRuntimeTypeCheck.Kind.Unresolved &&
        CValueModel.TryResolveRecordByDisplayName(module, contract, out _);

    /// <summary>A contract that is a record or null: `Vec?`, in either of its spellings.</summary>
    private bool IsNullableRecordContract(string contract)
    {
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
        return resolved.Shape is FletRuntimeTypeCheck.Kind.Record
            ? resolved.Nullable
            : contract.EndsWith('?') && CValueModel.TryResolveRecordByDisplayName(module, contract, out _);
    }

    /// <summary>
    /// A nullable record or a page handle shadowed by a record name needs its actual contract.
    /// The shared receiver test would require a non-null record in both cases.
    /// </summary>
    private bool TryEmitReferenceContractCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string contract = module.Constants[instruction.Operand].AsString();
        IlValueType source = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!(state.Stack[depth - 1].IsNull && contract.EndsWith('?')) &&
            !TryEmitContract(value!, contract, "FLET2005",
                $"Expected a value of type '{module.GetDisplayTypeName(contract)}'.", out reason))
            return false;
        return TryStore(index, depth - 1, value!, source, owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Constants: null, and static strings
    // ---------------------------------------------------------------------------------------------------

    private bool? TryEmitSumConstant(int index, Instruction instruction, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        FletValue constant = module.Constants[instruction.Operand];
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        // A null the lowering types as Null has no C type of its own; it is the dynamic null, which every
        // consumer that can take a null takes as a dynamic value. A Void function's closing `return null` is
        // the common case, and the reason `sort` was refused.
        if (constant.Kind == FletValueKind.Null && pushed.IsNull)
        {
            string name = CTypeNames.StackName(depth, "FrogletValue", owned: true);
            ForgetSlot(depth);
            Declare(name, "FrogletValue", owned: true);
            _body.Append("    froglet_move(&").Append(name).AppendLine(", froglet_null());");
            _scalarSlots[depth] = IlValueType.Dynamic;
            return true;
        }

        if (constant.Kind == FletValueKind.String && pushed.IsString)
        {
            // Merge of the strings branch: the slot holds the native String (CFunctionEmitter.Strings.cs) for
            // every String consumer, and the C literal is kept beside it for the ones here that take one —
            // Error(code, message), `error.code == "..."`, `throw "text"`. A constant with no C literal form
            // is only refused by those.
            ForgetSlot(depth);
            if (CValueModel.TryRenderCString(constant.AsString()) is { } literal)
                _staticStrings[depth] = literal;
            return TryEmitTextLiteral(index, instruction, depth, out reason);
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------------
    // Enums
    // ---------------------------------------------------------------------------------------------------

    private CValueModel.SumLayout? SumLayoutAt(FlowState state, int depth) =>
        depth >= 0 && depth < state.Stack.Count &&
        CValueModel.TryGetCType(module, Effective(state, depth)) is { } cType && CValueModel.IsSumCType(cType)
            ? CValueModel.TryGetSumLayoutByCName(module, cType)
            : null;

    private bool IsErrorSlot(FlowState state, int depth) =>
        depth >= 0 && depth < state.Stack.Count &&
        CValueModel.TryGetCType(module, Effective(state, depth)) == CValueModel.ErrorCType;

    /// <summary>
    /// The typed slot a payload contract stands for. A String is the native String's own type: as a dynamic
    /// contract it has no C type of its own.
    /// </summary>
    private static IlValueType PayloadType(string contract) =>
        contract == FletTypeFacts.String ? IlValueType.String : IlValueType.FromDynamic(contract);

    private static FletCFallbackReason UnsupportedEnum(string where) => new(
        "FLETC1512",
        $"The C backend does not emit {where} yet: its enums are value structs whose payloads are Int, Float " +
        "or Bool.");

    /// <summary>
    /// Builds a variant as a compound literal of its struct. A payload that is already of its field's C type
    /// cannot fail the variant's contract; a dynamic one is checked as the virtual machine checks it, with its
    /// code, before it is read out.
    /// </summary>
    private bool TryEmitMakeEnum(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if ((uint)instruction.Operand >= (uint)module.Enums.Count ||
            (uint)instruction.Operand2 >= (uint)module.Enums[instruction.Operand].Variants.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack("an enum construction with invalid metadata");
            return false;
        }

        FletEnumDefinition definition = module.Enums[instruction.Operand];
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (TryGetPreciseResult(instruction, state, depth, out IlValueType precise))
            return TryEmitPreciseResult(index, instruction, state, depth, precise, out reason);
        if (CValueModel.TryGetSumLayout(module, pushed.DynamicTypeName) is not { } layout ||
            layout.EnumId != instruction.Operand)
        {
            if (CValueModel.TryGetCType(module, pushed) == "FrogletValue" &&
                CValueModel.TryGetBoxedEnum(module, pushed.DynamicTypeName) == instruction.Operand)
                return TryEmitBoxedEnum(index, instruction, state, depth, out reason);
            reason = UnsupportedEnum($"'{pushed.DisplayName}'");
            return false;
        }

        CValueModel.SumVariant variant = layout.Variants[instruction.Operand2];
        int count = variant.Payload.Length;
        int resultDepth = depth - count;
        List<string> initialisers = [$".tag = {instruction.Operand2}u"];
        for (int payload = 0; payload < count; payload++)
        {
            int slot = resultDepth + payload;
            IlValueType source = Effective(state, slot);
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;

            IlValueType declared = PayloadType(variant.PayloadTypes[payload]);
            if (IsDynamicValue(source) && !(source.IsString && declared.IsString))
            {
                if (checkTable(variant.PayloadTypes[payload]) is not { } table)
                {
                    reason = FletCFallbackReason.UnsupportedType(variant.PayloadTypes[payload], "an enum payload check");
                    return false;
                }
                _body.Append("    if (!froglet_check_accepts(&").Append(table).Append(", ").Append(value)
                    .AppendLine(")) {");
                _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Enum variant '")
                    .Append(definition.Name).Append('.').Append(variant.Name).AppendLine(" rejected a payload.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
            }
            if (!TryConvert(value!, source, declared, out string? converted, out reason))
                return false;
            initialisers.Add($".{variant.Payload[payload].Name} = {converted}");
        }

        return TryStore(index, resultDepth, $"({layout.CName}){{ {string.Join(", ", initialisers)} }}", pushed,
            owned: false, out reason);
    }

    /// <summary>
    /// A Result built from scalars: the built-in definition's payloads are `Any?`, so the lowering types it
    /// `Result`, which is a cell; its payload says what it really is — `Ok(Int)` is a `Result&lt;Int, Never&gt;` —
    /// and that is a value struct, converted where it meets the declared `Result&lt;Int, String&gt;` or boxed where
    /// only a dynamic value will do.
    /// </summary>
    private bool TryGetPreciseResult(Instruction instruction, FlowState state, int depth, out IlValueType precise)
    {
        precise = default;
        FletEnumDefinition definition = module.Enums[instruction.Operand];
        if (definition.Name != FletTypeFacts.Result || definition.Variants[instruction.Operand2].PayloadTypes.Count != 1 ||
            depth < 1)
            return false;
        IlValueType payloadSource = Effective(state, depth - 1);
        string argument;
        if (payloadSource.IsString)
        {
            // A String payload is a literal wherever the module only ever puts literals into enums.
            if (CValueModel.TryGetPayloadCType(module, FletTypeFacts.String) is null)
                return false;
            argument = FletTypeFacts.String;
        }
        else
        {
            if (CValueModel.TryGetCType(module, payloadSource) is not { } cType ||
                CValueModel.ScalarSuffix(cType) is null || payloadSource.IsDynamic &&
                CValueModel.TryGetDynamicScalarType(module, payloadSource.DynamicTypeName) is null)
                return false;
            argument = payloadSource is { IsDynamic: true, DynamicTypeName: { } name }
                ? name
                : payloadSource.DisplayName;
        }
        string type = definition.Variants[instruction.Operand2].Name == "Ok"
            ? FletTypeFacts.MakeResultType(argument, FletTypeFacts.Never)
            : FletTypeFacts.MakeResultType(FletTypeFacts.Never, argument);
        precise = IlValueType.FromDynamic(type);
        return CValueModel.TryGetSumLayout(module, type) is not null;
    }

    private bool TryEmitPreciseResult(int index, Instruction instruction, FlowState state, int depth,
        IlValueType precise, out FletCFallbackReason? reason)
    {
        CValueModel.SumLayout layout = CValueModel.TryGetSumLayout(module, precise.DynamicTypeName)!;
        CValueModel.SumVariant variant = layout.Variants[instruction.Operand2];
        if (!TryPeek(state, depth - 1, out string? value, out reason) ||
            !TryConvert(value!, Effective(state, depth - 1), PayloadType(variant.PayloadTypes[0]),
                out string? converted, out reason))
            return false;

        string slot = CTypeNames.StackName(depth - 1, layout.CName, owned: true);
        ForgetSlot(depth - 1);
        Declare(slot, layout.CName, owned: false);
        _body.Append("    ").Append(slot).Append(" = (").Append(layout.CName).Append("){ .tag = ")
            .Append(instruction.Operand2).Append("u, .").Append(variant.Payload[0].Name).Append(" = ")
            .Append(converted).AppendLine(" };");
        // The lowering's type for the slot is `Result`; this is what it holds.
        _scalarSlots[depth - 1] = precise;
        return true;
    }

    /// <summary>
    /// An enum built as a cell: its variant's definition, and each payload written through the definition's
    /// contract, as MAKE_ENUM checks it, with the virtual machine's FLET2005.
    /// </summary>
    private bool TryEmitBoxedEnum(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int count = module.Enums[instruction.Operand].Variants[instruction.Operand2].PayloadTypes.Count;
        int resultDepth = depth - count;
        string[] payloads = new string[count];
        for (int payload = 0; payload < count; payload++)
        {
            int slot = resultDepth + payload;
            if (!TryPeek(state, slot, out string? value, out reason) ||
                !TryConvert(value!, Effective(state, slot), IlValueType.Dynamic, out payloads[payload]!, out reason))
                return false;
        }

        UseBoxedEnum(instruction.Operand);
        string scratch = Scratch(resultDepth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_enum_new(&")
            .Append(CValueModel.VariantTableName(instruction.Operand)).Append('[').Append(instruction.Operand2)
            .AppendLine("], status));");
        EmitStatusCheck();
        // native-objects: a boxed enum that can be on a reference cycle carries the mark the collector follows.
        if (objects?.IsCyclicEnum(instruction.Operand) == true)
            _body.Append("    ").Append(scratch).AppendLine(".auxiliary = FROGLET_AUX_CYCLIC;");
        for (int payload = 0; payload < count; payload++)
        {
            _body.Append("    if (!froglet_record_init_field(").Append(scratch).Append(", ").Append(payload)
                .Append(", ").Append(payloads[payload]).Append(", status)) goto ").Append(EpilogueLabel).AppendLine(";");
        }
        return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
    }

    /// <summary>A dynamic value's variant: a cell of that variant's definition, which no other value is.</summary>
    private bool TryEmitBoxedVariantTest(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? subject, out reason))
            return false;
        ForgetSlot(depth - 1);
        // An enum the runtime cannot box never exists natively, so no value is a variant of it.
        if (CValueModel.TryGetBoxedEnum(module, module.Enums[instruction.Operand].Name) < 0)
            return TryStore(index, depth - 1, "false", IlValueType.Boolean, owned: false, out reason);
        UseBoxedEnum(instruction.Operand);
        return TryStore(index, depth - 1,
            $"froglet_is_variant({subject}, &{CValueModel.VariantTableName(instruction.Operand)}[{instruction.Operand2}])",
            IlValueType.Boolean, owned: false, out reason);
    }

    /// <summary>A boxed enum's payload, with a count of its own: the cell it is read from is the slot it replaces.</summary>
    private bool TryEmitBoxedPayload(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? subject, out reason))
            return false;
        _body.Append("    if (!froglet_enum_has_payload(").Append(subject).Append(", ").Append(instruction.Operand)
            .AppendLine(")) {");
        _body.AppendLine(
            "        froglet_fail(status, FROGLET_ENUM_PAYLOAD, \"Enum payload access does not match the selected variant.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        string scratch = Scratch(depth - 1);
        _body.Append("    froglet_assign(&").Append(scratch).Append(", froglet_enum_payload(").Append(subject)
            .Append(", ").Append(instruction.Operand).AppendLine("));");
        ForgetSlot(depth - 1);
        return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
    }

    private bool TryEmitIsEnumVariant(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (SumLayoutAt(state, depth - 1) is not { } layout)
        {
            if (IsDynamicValue(Effective(state, depth - 1)))
                return TryEmitBoxedVariantTest(index, instruction, state, depth, out reason);
            reason = UnsupportedEnum($"a variant test on '{Effective(state, depth - 1).DisplayName}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? subject, out reason))
            return false;

        // The virtual machine compares the enum's name and then the variant's: a value of another enum is
        // never this variant, which for a struct is known without looking at it.
        string test = layout.EnumId == instruction.Operand && layout.Variants[instruction.Operand2].Present
            ? $"({subject}.tag == {instruction.Operand2}u)"
            : "false";
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, test, IlValueType.Boolean, owned: false, out reason);
    }

    /// <summary>
    /// Reads a payload by index, as the virtual machine does: whichever variant is there, and FLET2001 when it
    /// has no payload at that index. The compiler always tests the variant first, so the check folds away.
    /// </summary>
    private bool TryEmitGetEnumPayload(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (SumLayoutAt(state, depth - 1) is not { } layout)
        {
            if (IsDynamicValue(Effective(state, depth - 1)))
                return TryEmitBoxedPayload(index, instruction, state, depth, out reason);
            reason = UnsupportedEnum($"a payload read from '{Effective(state, depth - 1).DisplayName}'");
            return false;
        }

        int payload = instruction.Operand;
        int[] carriers = layout.VariantsWithPayload(payload).ToArray();
        // A variant the match has just tested: its own field, and no tag test at all.
        if (_knownVariants.TryGetValue(depth - 1, out int known))
        {
            if (!carriers.Contains(known))
            {
                reason = UnsupportedEnum("a payload read the tested variant does not have");
                return false;
            }
            carriers = [known];
        }
        CValueModel.SumField[] fields = carriers.Select(variant => layout.Variants[variant].Payload[payload])
            .Distinct().ToArray();
        if (fields.Length == 0)
        {
            reason = UnsupportedEnum("a payload read no variant can satisfy");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? subject, out reason))
            return false;

        int present = layout.Variants.Count(variant => variant.Present);
        if (carriers.Length != present && !_knownVariants.ContainsKey(depth - 1))
        {
            _body.Append("    if (!(").Append(string.Join(" || ", carriers.Select(variant =>
                    $"{subject}.tag == {variant}u")))
                .AppendLine(")) {");
            _body.AppendLine(
                "        froglet_fail(status, FROGLET_ENUM_PAYLOAD, \"Enum payload access does not match the selected variant.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        if (fields.Length == 1)
        {
            IlValueType payloadType = PayloadType(layout.Variants[carriers[0]].PayloadTypes[payload]);
            ForgetSlot(depth - 1);
            // A String field is a literal, which outlives every slot: it is lent rather than counted.
            if (fields[0].CType == CValueModel.TextFieldCType && payloadType.IsString)
            {
                _literalPayloads.Add(depth - 1);
                return TryBorrow(index, depth - 1, $"{subject}.{fields[0].Name}", payloadType, out reason);
            }
            return TryStore(index, depth - 1, $"{subject}.{fields[0].Name}", payloadType, owned: false, out reason);
        }

        // Variants that disagree on the type at this index: the payload is read by tag and boxed, which is what
        // the lowering types it as anyway — and once the match has tested the variant, clang knows the tag.
        string? selected = null;
        foreach (CValueModel.SumField field in fields.Reverse())
        {
            int[] users = carriers.Where(variant => layout.Variants[variant].Payload[payload] == field).ToArray();
            IlValueType fieldType = PayloadType(layout.Variants[users[0]].PayloadTypes[payload]);
            if (!TryConvert($"{subject}.{field.Name}", fieldType, IlValueType.Dynamic, out string? boxed, out reason))
                return false;
            selected = selected is null
                ? boxed
                : $"({string.Join(" || ", users.Select(variant => $"{subject}.tag == {variant}u"))} ? {boxed} : {selected})";
        }
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, selected!, IlValueType.Dynamic, owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Comparisons and type tests
    // ---------------------------------------------------------------------------------------------------

    private bool? TryEmitSumComparison(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        bool equal = instruction.OpCode == OpCode.Equal;
        int left = depth - 2;
        int right = depth - 1;
        bool leftNull = state.Stack[left].IsNull;
        bool rightNull = state.Stack[right].IsNull;

        string? test = null;
        if (_staticStrings.TryGetValue(left, out string? leftText) &&
            _staticStrings.TryGetValue(right, out string? rightText))
        {
            test = $"froglet_cstr_equals({leftText}, {rightText})";
        }
        // A string, an enum or an error is never null.
        else if ((_staticStrings.ContainsKey(left) || SumLayoutAt(state, left) is not null || IsErrorSlot(state, left)) &&
                 rightNull ||
                 (_staticStrings.ContainsKey(right) || SumLayoutAt(state, right) is not null || IsErrorSlot(state, right)) &&
                 leftNull)
        {
            test = "false";
        }
        // A struct against a dynamic value: the struct is boxed, and the runtime's equality decides, as
        // FletValue.Equals would — a different enum, a null or a number is simply not equal.
        else if ((SumLayoutAt(state, left) is not null) != (SumLayoutAt(state, right) is not null) &&
                 IsDynamicValue(Effective(state, SumLayoutAt(state, left) is null ? left : right)))
        {
            if (!TryPeek(state, left, out string? leftValue, out reason) ||
                !TryPeek(state, right, out string? rightValue, out reason) ||
                !TryConvert(leftValue!, Effective(state, left), IlValueType.Dynamic, out string? leftBoxed, out reason) ||
                !TryConvert(rightValue!, Effective(state, right), IlValueType.Dynamic, out string? rightBoxed, out reason))
                return false;
            test = $"froglet_equals({leftBoxed}, {rightBoxed})";
        }
        else if (SumLayoutAt(state, left) is { } leftLayout && SumLayoutAt(state, right) is { } rightLayout)
        {
            if (leftLayout.CName != rightLayout.CName)
            {
                reason = UnsupportedEnum($"comparing '{leftLayout.TypeName}' with '{rightLayout.TypeName}'");
                return false;
            }
            if (!TryPeek(state, left, out string? leftValue, out reason) ||
                !TryPeek(state, right, out string? rightValue, out reason))
                return false;
            test = $"{leftLayout.CName}_equals({leftValue}, {rightValue})";
        }
        // Merge of the strings branch: only a C string with no native String behind it is refused here; a
        // literal the String backs is compared by the general path, as a String.
        else if ((_staticStrings.ContainsKey(left) && !IsBackedText(left)) ||
                 (_staticStrings.ContainsKey(right) && !IsBackedText(right)))
        {
            reason = FletCFallbackReason.UnsupportedType(FletTypeFacts.String, "a comparison");
            return false;
        }
        // Against null, equality is a kind test: FletValue.Equals is true for two nulls and false for null and
        // anything else, a number included. A slot of a C type is never null.
        else if (leftNull != rightNull)
        {
            int other = leftNull ? right : left;
            if (!TryGetCType(Effective(state, other), $"stack slot {other}", out string? otherCType, out reason))
                return false;
            if (otherCType == "FrogletValue")
            {
                if (!TryPeek(state, other, out string? otherValue, out reason))
                    return false;
                test = $"({otherValue}.kind == FROGLET_NULL)";
            }
            else
            {
                test = "false";
            }
        }

        if (test is null)
            return null;
        ForgetSlot(left);
        ForgetSlot(right);
        _staticStrings.Remove(left);
        _staticStrings.Remove(right);
        return TryStore(index, left, equal ? test : $"!{test}", IlValueType.Boolean, owned: false, out reason);
    }

    private bool? TryEmitSumTypeIs(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string typeName = module.Constants[instruction.Operand].AsString();
        bool known = IsErrorSlot(state, depth - 1)
            ? typeName == FletTypeFacts.Error
            : SumLayoutAt(state, depth - 1) is { } layout &&
              CValueModel.TryGetSumLayout(module, typeName)?.CName == layout.CName;
        if (!known && typeName == FletTypeFacts.Error && IsDynamicValue(Effective(state, depth - 1)))
        {
            // Natively the only Error values are Error cells: an Error class is not emitted.
            if (!TryPeek(state, depth - 1, out string? boxed, out reason))
                return false;
            ForgetSlot(depth - 1);
            return TryStore(index, depth - 1, $"froglet_is_error_value({boxed})", IlValueType.Boolean, owned: false,
                out reason);
        }
        if (!known)
        {
            // A dynamic value against an enum: the same test CHECK_TYPE makes, as a Bool.
            if (!IsDynamicValue(Effective(state, depth - 1)) || !IsEnumContract(typeName))
                return null;
            if (!TryPeek(state, depth - 1, out string? subject, out reason) ||
                !TryRenderEnumTest(subject!, typeName, out string? test, out reason))
                return false;
            ForgetSlot(depth - 1);
            return TryStore(index, depth - 1, test!, IlValueType.Boolean, owned: false, out reason);
        }

        // A value of the struct's own type always is one: an Error natively is never anything else.
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, "true", IlValueType.Boolean, owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Errors and exceptions
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// `Error(code, message)` or `Error(message)`, whose code is FLET4000. A code the runtime keeps for
    /// failures no handler may catch would let a program throw something its own catch could not receive
    /// natively, where the interpreter catches it, so that one case is refused.
    /// </summary>
    private bool TryEmitCreateError(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int arguments = instruction.Operand;
        if (arguments is < 1 or > 2 || depth < arguments)
        {
            reason = FletCFallbackReason.UnexpectedStack("an error construction with invalid metadata");
            return false;
        }

        string code = "FROGLET_THROWN_VALUE";
        if (arguments == 2)
        {
            if (!_staticStrings.TryGetValue(depth - 2, out string? codeText))
                return TryEmitCreateErrorWithComputedCode(index, state, depth, out reason);
            // Only a literal can be checked here, and a code read from another error is one the runtime made.
            if (IsReservedCode(codeText))
            {
                reason = new FletCFallbackReason(
                    "FLETC1513",
                    $"The C backend reserves the error code {codeText} for failures no handler may catch.");
                return false;
            }
            code = codeText;
        }

        if (!_staticStrings.TryGetValue(depth - 1, out string? message))
        {
            // A message computed at run time — `panic(text)`, `assert(ok, describe(level))`, `Error(code, a + b)` —
            // is kept by the runtime with the Error it makes.
            if (!Effective(state, depth - 1).IsString || !TryPeek(state, depth - 1, out string? text, out reason))
            {
                reason ??= FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "an error message");
                return false;
            }
            Instruction made = module.Instructions[index];
            string variable = $"r{index}_error";
            Declare(variable, CValueModel.ErrorCType, owned: false);
            _body.Append("    ").Append(variable).Append(" = froglet_error_of_text(").Append(code).Append(", ")
                .Append(text).Append(", ").Append(made.Span.Start).Append(", ").Append(made.Span.Length).Append(", ")
                .Append(made.SourceIndex).AppendLine(", status);");
            EmitStatusCheck();
            for (int slot = depth - arguments; slot < depth; slot++)
            {
                _staticStrings.Remove(slot);
                ForgetSlot(slot);
            }
            return TryStore(index, depth - arguments, variable, ErrorType, owned: false, out reason);
        }

        for (int slot = depth - arguments; slot < depth; slot++)
        {
            _staticStrings.Remove(slot);
            ForgetSlot(slot);
        }
        return TryStore(index, depth - arguments, ErrorValue(index, code, message), ErrorType, owned: false, out reason);
    }

    /// <summary>
    /// `Error(code, message)` whose code is a String computed at run time — `Error(code, text)` in a function handed
    /// the code: the runtime keeps both texts with the Error (froglet_error_of_texts), the message being a literal
    /// or computed too. Whether the code is one the runtime keeps for itself is known only then, and checked there.
    /// </summary>
    private bool TryEmitCreateErrorWithComputedCode(int index, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!Effective(state, depth - 2).IsString || !TryPeek(state, depth - 2, out string? code, out reason))
        {
            reason ??= FletCFallbackReason.UnsupportedType(Effective(state, depth - 2).DisplayName, "an error code");
            return false;
        }
        string messageArguments;
        if (_staticStrings.TryGetValue(depth - 1, out string? literal))
        {
            messageArguments = $"froglet_null(), {literal}";
        }
        else if (Effective(state, depth - 1).IsString && TryPeek(state, depth - 1, out string? text, out reason))
        {
            messageArguments = $"{text}, NULL";
        }
        else
        {
            reason ??= FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "an error message");
            return false;
        }
        Instruction made = module.Instructions[index];
        string variable = $"r{index}_error";
        Declare(variable, CValueModel.ErrorCType, owned: false);
        _body.Append("    ").Append(variable).Append(" = froglet_error_of_texts(").Append(code).Append(", ")
            .Append(messageArguments).Append(", ").Append(made.Span.Start).Append(", ").Append(made.Span.Length)
            .Append(", ").Append(made.SourceIndex).AppendLine(", status);");
        EmitStatusCheck();
        for (int slot = depth - 2; slot < depth; slot++)
        {
            _staticStrings.Remove(slot);
            ForgetSlot(slot);
        }
        return TryStore(index, depth - 2, variable, ErrorType, owned: false, out reason);
    }

    private bool? _moduleRethrows;

    /// <summary>
    /// Whether a bare <c>throw</c> can run anywhere in the module. The caught-error stack is observable only
    /// through one — LEAVE_CATCH pops what its own handler pushed, so it never finds the stack empty — and
    /// without one the stack is not kept at all. On the exceptions kernel keeping it was a third of the
    /// distance to the hand-written C.
    /// </summary>
    /// <remarks>
    /// The rethrow the compiler writes after a catch's last clause, for an error no clause matched, does not
    /// count: natively every caught value is an Error and the clauses a function the backend accepts can have
    /// all test <c>Error</c>, so the last one always matches. The whole module is scanned rather than the unit,
    /// which only ever keeps the stack where it was not strictly needed.
    /// </remarks>
    private bool ModuleRethrows => _moduleRethrows ??= Enumerable.Range(0, module.Instructions.Count).Any(index =>
        module.Instructions[index] is { OpCode: OpCode.Throw, Operand: 1 } && !IsNoMatchRethrow(index));

    /// <summary>
    /// The compiler's rethrow for an error no catch clause matched: reached only by the last clause's failed
    /// <c>TypeIs Error</c>, and not by falling through. Jumps name absolute instructions, so the whole stream
    /// is searched for the ones reaching it.
    /// </summary>
    private bool IsNoMatchRethrow(int index)
    {
        if (index == 0 || module.Instructions[index - 1].OpCode is not (OpCode.Jump or OpCode.Return))
            return false;
        int jumps = 0;
        bool guarded = false;
        for (int source = 0; source < module.Instructions.Count; source++)
        {
            Instruction instruction = module.Instructions[source];
            if (instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse) || instruction.Operand != index)
                continue;
            jumps++;
            guarded = instruction.OpCode == OpCode.JumpIfFalse && source > 0 &&
                module.Instructions[source - 1] is { OpCode: OpCode.TypeIs } test &&
                module.Constants[test.Operand].Kind == FletValueKind.String &&
                module.Constants[test.Operand].AsString() == FletTypeFacts.Error;
        }
        return jumps == 1 && guarded;
    }

    // FLET5001 and FLET5002 are the budget's (froglet_catchable never lets a handler see them): an Error a program
    // builds with one of them is caught on the virtual machine, so natively it is refused, as the FLET9 codes are.
    private static bool IsReservedCode(string literal) =>
        literal is "\"FLET9025\"" or "\"FLET9026\"" or "\"FLET9030\"" or "\"FLET9031\"" or "\"FLET9032\""
            or "\"FLET5001\"" or "\"FLET5002\"";

    /// <summary>`error.code`, as a static string. The message is refused: see the remarks on catching.</summary>
    private bool TryEmitErrorProperty(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string name = module.Constants[instruction.Operand].AsString();
        if (name is not ("code" or "message"))
        {
            reason = new FletCFallbackReason(
                "FLETC1514",
                $"The C backend does not read Error.{name}: the native runtime does not know an error's source file.");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;

        // A message is the interpreter's text only for some errors, which the runtime knows and checks.
        if (name == "message")
        {
            _sumConversions.Add(CValueModel.ErrorDetailsUse);
            ForgetSlot(depth - 1);
            return TryStoreOwnedCall(index, depth - 1, $"froglet_error_message({receiver}, status)", out reason);
        }

        // native-objects: an Error may be an error-class instance, whose code is its field as it is now.
        if (HasErrorClasses)
        {
            ForgetSlot(depth - 1);
            return TryStoreOwnedCall(index, depth - 1, $"froglet_error_code_text({receiver}, status)", out reason);
        }

        string variable = $"r{index}_code";
        Declare(variable, "const char *", owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(receiver).AppendLine(".code;");
        ForgetSlot(depth - 1);
        _staticStrings[depth - 1] = variable;
        // Compared with a literal, which is what a catch clause mostly does, the code stays a C string: no
        // String is built. Anything else gets the native String beside it.
        bool compared = index + 2 < typed.EndPoint &&
            module.Instructions[index + 1] is { OpCode: OpCode.LoadConstant } constant &&
            module.Constants[constant.Operand].Kind == FletValueKind.String &&
            module.Instructions[index + 2].OpCode is OpCode.Equal or OpCode.NotEqual &&
            !_labels.Contains(index + 1) && !_labels.Contains(index + 2);
        if (compared)
            return true;
        if (!TryStoreOwnedCall(index, depth - 1, $"froglet_text_from_cstr({variable}, status)", out reason))
            return false;
        _staticStrings[depth - 1] = variable;
        BackText(depth - 1, variable);
        return true;
    }

    /// <summary>The C initialiser of an Error made by the instruction at <paramref name="index"/>, whose message is exact.</summary>
    private string ErrorValue(int index, string code, string message)
    {
        Instruction instruction = module.Instructions[index];
        return $"({CValueModel.ErrorCType}){{ {code}, {message}, {instruction.Span.Start}, {instruction.Span.Length}, " +
            $"{instruction.SourceIndex}, true, NULL }}";
    }

    private int _throwIndex;

    private bool TryEmitThrow(Instruction instruction, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (instruction.Operand == 1)
        {
            _body.AppendLine("    froglet_rethrow(status);");
            _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
            return true;
        }

        // The interpreter throws an Error as it is, and anything else as FLET4000 with its display text,
        // which for a String is the string.
        if (_staticStrings.TryGetValue(depth - 1, out string? text))
        {
            _body.Append("    FLET_THROW(status, ").Append(ErrorValue(_throwIndex, "FROGLET_THROWN_VALUE", text))
                .AppendLine(");");
        }
        else if (IsText(state, depth - 1))
        {
            if (!TryPeek(state, depth - 1, out string? dynamicText, out reason))
                return false;
            _sumConversions.Add(CValueModel.ErrorDetailsUse);
            Instruction site = module.Instructions[_throwIndex];
            string thrown = $"x{_throwIndex}_thrown";
            Declare(thrown, CValueModel.ErrorCType, owned: false);
            _body.Append("    ").Append(thrown).Append(" = froglet_error_of_text(FROGLET_THROWN_VALUE, ")
                .Append(dynamicText).Append(", ").Append(site.Span.Start).Append(", ").Append(site.Span.Length)
                .Append(", ").Append(site.SourceIndex).AppendLine(", status);");
            EmitStatusCheck();
            _body.Append("    FLET_THROW(status, ").Append(thrown).AppendLine(");");
        }
        else if (IsErrorSlot(state, depth - 1))
        {
            if (!TryPeek(state, depth - 1, out string? error, out reason))
                return false;
            _body.Append("    FLET_THROW(status, ").Append(error).AppendLine(");");
        }
        else if (TryEmitThrowErrorObject(state, depth, out reason) is { } errorObject) // native-objects
        {
            return errorObject;
        }
        // An `Error?` the code has just tested for null (`if (failure != null) { throw failure; }`): held as a
        // dynamic value, the boxed Error or an error-class instance, read back and thrown as it is.
        else if (Effective(state, depth - 1).DynamicTypeName == "Error?" &&
                 CValueModel.TryGetCType(module, Effective(state, depth - 1)) == "FrogletValue")
        {
            reason = null;
            if (!TryPeek(state, depth - 1, out string? boxed, out reason))
                return false;
            string thrown = $"x{_throwIndex}_thrown";
            Declare(thrown, CValueModel.ErrorCType, owned: false);
            _body.Append("    ").Append(thrown).Append(" = froglet_error_unbox(").Append(boxed).AppendLine(", status);");
            EmitStatusCheck();
            _body.Append("    FLET_THROW(status, ").Append(thrown).AppendLine(");");
        }
        else if (TryDynamicOperand(state, depth - 1, out string? dynamicThrown, out _))
        {
            reason = null;
            _sumConversions.Add(CValueModel.ErrorDetailsUse);
            Instruction site = module.Instructions[_throwIndex];
            string thrown = $"x{_throwIndex}_thrown";
            string msg = $"x{_throwIndex}_msg";
            Declare(thrown, CValueModel.ErrorCType, owned: false);
            Declare(msg, "FrogletValue", owned: false);
            _body.Append("    if (froglet_is_error_value(").Append(dynamicThrown).AppendLine(")) {");
            _body.Append("        ").Append(thrown).Append(" = froglet_error_unbox(").Append(dynamicThrown).AppendLine(", status);");
            _body.Append("    } else {").AppendLine();
            _body.Append("        ").Append(msg).Append(" = froglet_text_display(").Append(dynamicThrown).AppendLine(", status);");
            _body.Append("        if (!froglet_failed(status)) {").AppendLine();
            _body.Append("            ").Append(thrown).Append(" = froglet_error_of_text(FROGLET_THROWN_VALUE, ")
                .Append(msg).Append(", ").Append(site.Span.Start).Append(", ").Append(site.Span.Length)
                .Append(", ").Append(site.SourceIndex).AppendLine(", status);");
            _body.Append("            froglet_release(&").Append(msg).AppendLine(");");
            _body.AppendLine("        }");
            _body.AppendLine("    }");
            EmitStatusCheck();
            _body.Append("    FLET_THROW(status, ").Append(thrown).AppendLine(");");
        }
        else
        {
            reason ??= FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "a thrown value");
            return false;
        }

        _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
        return true;
    }

    /// <summary>
    /// Starts a handler: every landing pad of its body — each has taken the failure out of the status into the
    /// error slot — then the handler itself, which pushes it onto the caught-error stack where that stack is
    /// kept. A handler no failure can reach has no label at all — C would reject one nothing jumps to — and its
    /// code is left unreachable.
    /// </summary>
    private bool TryEnterHandler(int index, FlowState state, out FletCFallbackReason? reason)
    {
        reason = null;
        if (state.Stack.Count != 1)
        {
            reason = FletCFallbackReason.UnexpectedStack($"a handler entered with {state.Stack.Count} values");
            return false;
        }

        // A handler is entered from failures, never by falling through, so nothing carries over: the same
        // reset a label makes, and the pads have already put what the handler reads into cells.
        for (int depth = 0; depth < _borrowed.Count; depth++)
            SetBorrowed(depth, false);
        _scalarSlots.Clear();
        _virtualSlots.Clear();
        _virtualLocals.Clear();
        _virtualReferences.Clear();
        _staticStrings.Clear();

        if (!_handlerPads.Remove(index, out StringBuilder? pads))
            return true;

        _body.Append(pads);
        _body.Append("flet_h").Append(index).AppendLine(":;");
        // Each pad has already moved the failure into the error slot.
        string slot = CTypeNames.StackName(0, CValueModel.ErrorCType, owned: true);
        Declare(slot, CValueModel.ErrorCType, owned: false);
        if (ModuleRethrows)
        {
            _body.Append("    if (!froglet_caught_push(").Append(slot).Append(", status)) goto ").Append(EpilogueLabel)
                .AppendLine(";");
        }
        _reachable = true;
        return true;
    }

    /// <summary>
    /// Points the failure exits an instruction just emitted at a landing pad for its handler, and writes the
    /// pad: a failure no handler may catch goes on to the epilogue; otherwise it leaves the status for the error
    /// slot, the loops being left settle what they deferred, and the records the handler will read are put into
    /// cells, as they would be at a label.
    /// </summary>
    private void RouteFailuresToHandler(int index, int start, int handler,
        Dictionary<int, VirtualRecord> virtualLocals)
    {
        const string failure = "goto " + EpilogueLabel + ";";
        if (_body.ToString(start, _body.Length - start).IndexOf(failure, StringComparison.Ordinal) < 0)
            return;
        string pad = $"flet_pad{index}";
        _body.Replace(failure, $"goto {pad};", start, _body.Length - start);

        int mark = _body.Length;
        _body.Append(pad).AppendLine(":;");
        _body.Append("    if (!froglet_catchable(status)) goto ").Append(EpilogueLabel).AppendLine(";");
        // The failure leaves the status before anything else runs: a cell allocated below checks the status,
        // and would otherwise read the failure being caught as its own.
        string errorSlot = CTypeNames.StackName(0, CValueModel.ErrorCType, owned: true);
        Declare(errorSlot, CValueModel.ErrorCType, owned: false);
        _body.Append("    ").Append(errorSlot).AppendLine(" = FLET_CATCH(status);");
        _body.Append(LoopExitCode(index, handler, "    "));
        foreach ((int local, VirtualRecord virtualRecord) in virtualLocals.OrderBy(entry => entry.Key))
        {
            if (!_liveness.IsLiveIn(handler, local))
                continue;
            string name = CTypeNames.LocalName(local);
            Declare(name, "FrogletValue", owned: !IsParameterSlot(name));
            EmitMaterialisation(name, virtualRecord);
        }
        _body.Append("    goto flet_h").Append(handler).AppendLine(";");

        if (!_handlerPads.TryGetValue(handler, out StringBuilder? pads))
            _handlerPads[handler] = pads = new StringBuilder();
        pads.Append(_body.ToString(mark, _body.Length - mark));
        _body.Length = mark;
    }
}
