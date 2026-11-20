using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Emits one Froglet function as a C function, from the same typed lowering the IL tier consumes.
/// </summary>
/// <remarks>
/// <para>
/// The bytecode is a stack machine and C is not, so the operand stack becomes ordinary C locals named by
/// depth and type. The typed lowering already states the type of every stack slot at every instruction, which
/// is what makes this possible without the emitter doing its own inference: whatever the IL tier believes
/// about a value, this emitter believes too, and a disagreement between the two backends would be a bug in
/// one emitter rather than a difference of opinion about the program.
/// </para>
/// <para>
/// Control flow is emitted as labels and <c>goto</c>. That reads oddly for hand-written C and is exactly
/// right for generated C: bytecode jumps are absolute instruction indices, so a label per target is a
/// faithful translation, and clang rebuilds the loops from it.
/// </para>
/// <para>
/// <b>Ownership.</b> Every slot holding a reference owns a count of it. A store therefore goes through
/// <c>froglet_assign</c> when the value stays owned elsewhere, or <c>froglet_move</c> when the count is being
/// handed over, and never through a plain assignment. All of them are released at <em>one</em> epilogue that
/// every path reaches, including a failure: with <c>goto</c> for control flow there is no lexical scope to
/// hang a release on, and a release per exit would have to be correct on every path separately. Returning
/// goes through the epilogue too, with the result retained and the rest released, so the caller receives a
/// count it owns.
/// </para>
/// <para>
/// This is more retain and release traffic than a program strictly needs — a value moved from one slot to
/// the next is counted up and down again. That is deliberate for a first version: it is uniformly correct,
/// and the measurement comes before the optimisation rather than after it.
/// </para>
/// </remarks>
internal sealed class CFunctionEmitter(
    BytecodeModule module,
    TypedFunction typed,
    int functionId,
    Func<int, string?> calleeName,
    Func<int, IlValueType[]?> calleeParameters,
    Func<string, string?> checkTable)
{
    private const string EpilogueLabel = "flet_done";
    private const string ResultName = "flet_result";

    private readonly FletFunction _function = typed.Function;
    private readonly SortedDictionary<string, string> _declarations = new(StringComparer.Ordinal);
    private readonly List<string> _ownedSlots = [];
    private readonly HashSet<int> _labels = [];
    private readonly HashSet<int> _usedRecords = [];
    private readonly StringBuilder _body = new();

    /// <summary>
    /// Whether the value at each stack depth is borrowed rather than owned, maintained as the body is
    /// emitted. A value loaded from a local is borrowed: the local owns it, and counting it again costs an
    /// increment and a decrement for a slot that will be dead within a few instructions. Measured on the
    /// record kernel, that traffic was half the native backend's remaining time — 26.9 ms down to 13.4 ms
    /// with the counting removed altogether — so it is worth knowing which slots genuinely need it.
    /// </summary>
    private readonly List<bool> _borrowed = [];

    /// <summary>The emitted function's C name.</summary>
    internal string Name { get; } = CTypeNames.FunctionName(typed.Function.Name, functionId);

    /// <summary>Record definitions this function needs a static table for.</summary>
    internal IReadOnlySet<int> UsedRecords => _usedRecords;

    /// <summary>Emits the signature, for the forward declarations at the top of the unit.</summary>
    internal bool TryEmitSignature(out string? signature, out FletCFallbackReason? reason)
    {
        signature = null;
        // A signature is the boundary: a value arriving here, or leaving, comes from code the C backend did
        // not emit, so `Any` is refused there even though it is accepted inside the body.
        if (!TryGetCType(typed.ReturnType, "return type", out string? returnType, out reason, atBoundary: true))
            return false;

        StringBuilder builder = new();
        builder.Append(returnType).Append(' ').Append(Name).Append('(');
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (!TryGetCType(typed.ParameterTypes[index], $"parameter {index}", out string? parameter,
                    out reason, atBoundary: true))
                return false;
            builder.Append(parameter).Append(' ').Append(CTypeNames.LocalName(index)).Append(", ");
        }

        signature = builder.Append("FrogletStatus *status)").ToString();
        return true;
    }

    /// <summary>Emits the whole function definition, or says why it cannot be emitted.</summary>
    internal bool TryEmit(out string? definition, out FletCFallbackReason? reason)
    {
        definition = null;
        if (!TryEmitSignature(out string? signature, out reason))
            return false;

        CollectLabels();
        if (!TryEmitBody(out reason))
            return false;

        StringBuilder builder = new();
        builder.Append(signature).AppendLine().AppendLine("{");

        // A parameter arrives borrowed from the caller, and this function's epilogue releases every slot it
        // holds, so a dynamic parameter is retained on entry. One increment, and in exchange a store into a
        // parameter slot needs no special case anywhere else.
        List<string> dynamicParameters = [];
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (CValueModel.TryGetCType(module, typed.ParameterTypes[index]) == "FrogletValue")
                dynamicParameters.Add(CTypeNames.LocalName(index));
        }

        foreach ((string name, string cType) in _declarations)
        {
            if (IsParameterSlot(name))
                continue;
            builder.Append("    ").Append(cType).Append(' ').Append(name)
                .AppendLine(cType == "FrogletValue" ? " = froglet_null();" : " = 0;");
        }

        if (!typed.ReturnType.IsVoid)
        {
            if (!TryGetCType(typed.ReturnType, "return type", out string? returnType, out reason))
                return false;
            builder.Append("    ").Append(returnType).Append(' ').Append(ResultName)
                .AppendLine(returnType == "FrogletValue" ? " = froglet_null();" : " = 0;");
        }

        builder.AppendLine();
        foreach (string parameter in dynamicParameters)
            builder.Append("    froglet_retain(").Append(parameter).AppendLine(");");
        if (dynamicParameters.Count > 0)
            builder.AppendLine();

        builder.Append(_body);

        builder.Append(EpilogueLabel).AppendLine(":;");
        foreach (string slot in _ownedSlots.Order(StringComparer.Ordinal))
            builder.Append("    froglet_release(&").Append(slot).AppendLine(");");
        foreach (string parameter in dynamicParameters)
            builder.Append("    froglet_release(&").Append(parameter).AppendLine(");");
        builder.AppendLine(typed.ReturnType.IsVoid ? "    return;" : $"    return {ResultName};");

        definition = builder.AppendLine("}").ToString();
        return true;
    }

    private bool IsParameterSlot(string name)
    {
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (string.Equals(name, CTypeNames.LocalName(index), StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private void CollectLabels()
    {
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse)
                _labels.Add(instruction.Operand);
        }
    }

    private bool TryEmitBody(out FletCFallbackReason? reason)
    {
        reason = null;
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            FlowState? state = typed.States[index - _function.EntryPoint];
            if (_labels.Contains(index))
            {
                // The fall-through path's borrows are copied into the owning slots first, so that after the
                // label every slot is owned whichever path arrived — the same thing each jump does.
                if (state is not null)
                    MaterialiseBorrowedSlots(state);
                _body.Append('L').Append(index).AppendLine(":;");
                for (int depth = 0; state is not null && depth < state.Stack.Count; depth++)
                    SetBorrowed(depth, false);
            }

            // No state means the lowering proved the instruction unreachable. Emitting it would need a type
            // for its operands that nothing established, so it is left out rather than guessed at.
            if (state is null)
                continue;

            if (!TryEmitInstruction(index, module.Instructions[index], state, out reason))
                return false;
        }

        return true;
    }

    private bool TryEmitInstruction(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return TryEmitLoadConstant(index, instruction, depth, out reason);

            case OpCode.LoadLocal:
            {
                if (!TryGetPushedType(index, out IlValueType pushed, out reason))
                    return false;
                IlValueType localType = typed.LocalTypes[instruction.Operand] ?? pushed;
                if (!TryDeclareLocal(instruction.Operand, localType, out reason))
                    return false;
                return TryBorrow(index, depth, CTypeNames.LocalName(instruction.Operand), localType,
                    out reason);
            }

            case OpCode.StoreLocal:
            {
                IlValueType sourceType = state.Stack[depth - 1];
                IlValueType localType = typed.LocalTypes[instruction.Operand] ?? sourceType;
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!TryDeclareLocal(instruction.Operand, localType, out reason))
                    return false;
                if (!TryConvert(source!, sourceType, localType, out string? converted, out reason))
                    return false;

                // A slot that owns its count and is about to be popped hands it over: one decrement on the
                // local's old value instead of an increment here and a decrement at the epilogue.
                bool transfers = !IsBorrowed(depth - 1) &&
                    string.Equals(converted, source, StringComparison.Ordinal) &&
                    CValueModel.TryGetCType(module, localType) == "FrogletValue";
                StoreInto(
                    CTypeNames.LocalName(instruction.Operand),
                    localType,
                    transfers ? $"froglet_take(&{source})" : converted!,
                    owned: transfers,
                    movedFrom: null);
                return true;
            }

            // For a scalar there is nothing to copy: the value is the bits. A record is immutable, and the
            // virtual machine's own copy of one is a shallow snapshot of fields it cannot change, so sharing
            // the cell is indistinguishable from copying it.
            case OpCode.CopyValue:
                return true;

            case OpCode.CheckType:
                return TryEmitTypeCheck(index, instruction, state, depth, out reason);

            case OpCode.Duplicate:
            {
                IlValueType sourceType = state.Stack[depth - 1];
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                return TryBorrow(index, depth, source!, sourceType, out reason);
            }

            // The value stays in its slot and is released at the epilogue, so dropping it needs no code.
            case OpCode.Pop:
                return true;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
                return TryEmitArithmetic(index, instruction, state, depth, out reason);

            case OpCode.Negate:
                return TryEmitNegate(index, state, depth, out reason);

            case OpCode.Not:
            {
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!state.Stack[depth - 1].IsBoolean)
                {
                    reason = FletCFallbackReason.UnsupportedType(state.Stack[depth - 1].DisplayName, "negation");
                    return false;
                }
                return TryStore(index, depth - 1, $"!{source}", IlValueType.Boolean, owned: false, out reason);
            }

            case OpCode.Equal or OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual
                or OpCode.Greater or OpCode.GreaterOrEqual:
                return TryEmitComparison(index, instruction, state, depth, out reason);

            case OpCode.Jump:
                MaterialiseBorrowedSlots(state);
                _body.Append("    goto L").Append(instruction.Operand).AppendLine(";");
                return true;

            case OpCode.JumpIfFalse:
            {
                MaterialiseBorrowedSlots(state);
                if (!TryPeek(state, depth - 1, out string? condition, out reason))
                    return false;
                if (!state.Stack[depth - 1].IsBoolean)
                {
                    reason = FletCFallbackReason.UnsupportedType(
                        state.Stack[depth - 1].DisplayName, "branch condition");
                    return false;
                }
                _body.Append("    if (!").Append(condition).Append(") goto L")
                    .Append(instruction.Operand).AppendLine(";");
                return true;
            }

            case OpCode.MakeRecord:
                return TryEmitMakeRecord(index, instruction, state, depth, out reason);

            case OpCode.GetRecordField:
                return TryEmitGetRecordField(index, instruction, state, depth, out reason);

            case OpCode.UpdateRecordField:
                return TryEmitUpdateRecordField(index, instruction, state, depth, out reason);

            case OpCode.CopyRecord:
                return TryEmitCopyRecord(index, instruction, state, depth, out reason);

            case OpCode.CallFlet:
                return TryEmitCall(index, instruction, state, depth, out reason);

            case OpCode.Return:
            {
                if (typed.ReturnType.IsVoid)
                {
                    _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                    return true;
                }
                if (!TryPeek(state, depth - 1, out string? result, out reason))
                    return false;
                if (!TryConvert(result!, state.Stack[depth - 1], typed.ReturnType,
                        out string? converted, out reason))
                    return false;

                // The result is retained before the epilogue releases the slot it came from, so the count
                // the caller receives is one this function hands over rather than one it is still using.
                StoreInto(ResultName, typed.ReturnType, converted!, owned: false, movedFrom: null,
                    declare: false);
                _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                return true;
            }

            default:
                reason = FletCFallbackReason.UnsupportedOpCode(instruction.OpCode);
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Records
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitMakeRecord(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand, out FletRecordDefinition? definition, out reason))
            return false;

        int fieldCount = instruction.Operand2;
        if (fieldCount != definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"'{definition.Name}' takes {definition.Fields.Count} fields, the bytecode supplies {fieldCount}");
            return false;
        }

        // The record is built in a scratch slot: its own result sits at the depth of the first field, so
        // writing it there before the fields are read would destroy field zero.
        int resultDepth = depth - fieldCount;
        string scratch = Scratch(resultDepth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_new(&")
            .Append(CValueModel.RecordDefinitionName(instruction.Operand)).AppendLine(", status));");
        EmitStatusCheck();

        for (int field = 0; field < fieldCount; field++)
        {
            IlValueType fieldType = state.Stack[resultDepth + field];
            if (!TryPeek(state, resultDepth + field, out string? value, out reason))
                return false;
            if (!TryConvert(value!, fieldType, IlValueType.FromDynamic(FletTypeFacts.Any),
                    out string? boxed, out reason))
                return false;

            // The contract is checked here, as the virtual machine checks it, and the failure is the same
            // FLET2005 — a native binary that accepted a field the interpreter refuses would be a type hole.
            _body.Append("    if (!froglet_record_init_field(").Append(scratch).Append(", ").Append(field)
                .Append(", ").Append(boxed).AppendLine(", status)) goto " + EpilogueLabel + ";");
        }

        return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
    }

    private bool TryEmitGetRecordField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand2, out FletRecordDefinition? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }

        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;
        EmitReceiverCheck(receiver!, instruction.Operand2, definition.Name);
        if (!TryGetPushedType(index, out IlValueType fieldType, out reason))
            return false;

        // A field whose slot is a scalar holds no count, so it is read without taking one: no temporary, no
        // increment, no decrement. The borrow is valid because it is consumed in this same statement.
        if (!IsDynamicValue(fieldType))
        {
            return TryStore(
                index, depth - 1,
                $"froglet_record_field_borrowed({receiver}, {fieldIndex})",
                IlValueType.FromDynamic(FletTypeFacts.Any),
                owned: false,
                out reason);
        }

        // Scratch otherwise: the receiver and the result share a depth, so reading the field into that slot
        // would release the record being read from.
        string scratch = Scratch(depth - 1);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_field(")
            .Append(receiver).Append(", ").Append(fieldIndex).AppendLine("));");
        return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
    }

    private bool TryEmitUpdateRecordField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand2, out FletRecordDefinition? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }

        if (!TryPeek(state, depth - 2, out string? receiver, out reason) ||
            !TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!TryConvert(value!, state.Stack[depth - 1], IlValueType.FromDynamic(FletTypeFacts.Any),
                out string? boxed, out reason))
            return false;

        EmitReceiverCheck(receiver!, instruction.Operand2, definition.Name);
        string scratch = Scratch(depth - 2);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_with(")
            .Append(receiver).Append(", ").Append(fieldIndex).Append(", ").Append(boxed)
            .AppendLine(", status));");
        EmitStatusCheck();
        return TryStoreOwnedFromScratch(index, depth - 2, scratch, out reason);
    }

    private bool TryEmitCopyRecord(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand, out FletRecordDefinition? definition, out reason))
            return false;
        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;

        EmitReceiverCheck(receiver!, instruction.Operand, definition!.Name);
        string scratch = Scratch(depth - 1);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_copy(")
            .Append(receiver).AppendLine(", status));");
        EmitStatusCheck();
        return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
    }

    private void EmitReceiverCheck(string receiver, int recordId, string recordName)
    {
        _body.Append("    if (!froglet_is_record_of(").Append(receiver).Append(", &")
            .Append(CValueModel.RecordDefinitionName(recordId))
            .AppendLine(")) {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected record '")
            .Append(recordName).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    private bool TryGetRecord(int recordId, out FletRecordDefinition? definition,
        out FletCFallbackReason? reason)
    {
        definition = null;
        reason = null;
        if ((uint)recordId >= (uint)module.Records.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"record id {recordId} is outside the module");
            return false;
        }

        definition = module.Records[recordId];
        _usedRecords.Add(recordId);

        // A record typed by another record needs that one's table too, or the field contract would point at
        // a definition the unit never declared.
        foreach (FletRecordFieldDefinition field in definition.Fields)
        {
            string contract = field.RuntimeTypeName ?? field.TypeName;
            FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
            int nested = resolved.Shape is FletRuntimeTypeCheck.Kind.Record
                ? CValueModel.IndexOfRecord(module, resolved.Record!)
                : CValueModel.TryResolveRecordByDisplayName(module, contract, out int named) ? named : -1;
            if (nested >= 0 && _usedRecords.Add(nested))
            {
                // Reached transitively, so its own record-typed fields need declaring as well.
                if (!TryGetRecord(nested, out _, out reason))
                    return false;
            }
        }

        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Scalars and arithmetic
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitTypeCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expectedName = module.Constants[instruction.Operand].AsString();
        IlValueType sourceType = state.Stack[depth - 1];

        if (!TypedBytecodeLowerer.TryMapType(expectedName, out IlValueType expected) || expected.IsVoid)
        {
            reason = FletCFallbackReason.UnsupportedType(expectedName, "type check target");
            return false;
        }

        // A dynamic value against a record contract is a real test, not a conversion, and the virtual
        // machine performs it even when the static type looks sufficient. Both spellings of a record's name
        // are accepted here — the runtime key a contract carries and the display name the lowering uses for
        // a slot — because missing one would silently skip a check the interpreter makes.
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(expectedName);
        int expectedRecord = resolved.Shape is FletRuntimeTypeCheck.Kind.Record
            ? CValueModel.IndexOfRecord(module, resolved.Record!)
            : CValueModel.TryResolveRecordByDisplayName(module, expectedName, out int named) ? named : -1;
        if (expectedRecord >= 0)
        {
            if (!TryPeek(state, depth - 1, out string? subject, out reason))
                return false;
            if (!TryGetRecord(expectedRecord, out FletRecordDefinition? expectedDefinition, out reason))
                return false;

            EmitReceiverCheck(subject!, expectedRecord, expectedDefinition!.Name);
            return true;
        }

        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;

        // A dynamic value is really tested, as the virtual machine tests it, and the failure is the same
        // FLET2005. A value that already has a concrete type cannot fail its own contract, so there the
        // opcode is only the conversion that follows.
        if (IsDynamicValue(sourceType))
        {
            if (checkTable(expectedName) is not { } table)
            {
                reason = FletCFallbackReason.UnsupportedType(expectedName, "runtime type check");
                return false;
            }

            _body.Append("    if (!froglet_check_accepts(&").Append(table).Append(", ").Append(value)
                .AppendLine(")) {");
            _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
                .Append(module.GetDisplayTypeName(expectedName).Replace("\"", "\\\"", StringComparison.Ordinal))
                .AppendLine("'.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        // The opcode leaves the checked value typed as the contract, so the conversion is part of it: on a
        // dynamic source that is the kind-checked read, and the slot it lands in is a different one.
        return TryStore(index, depth - 1, value!, sourceType, owned: false, out reason);
    }

    private bool TryEmitLoadConstant(int index, Instruction instruction, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        FletValue constant = module.Constants[instruction.Operand];
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryRenderLiteral(constant, pushed, out string? literal))
        {
            reason = FletCFallbackReason.UnsupportedType(
                pushed.DisplayName, $"constant of kind {constant.Kind}");
            return false;
        }

        return TryStore(index, depth, literal!, pushed, owned: false, out reason);
    }

    private bool TryEmitArithmetic(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        string helper = instruction.OpCode switch
        {
            OpCode.Add => "add",
            OpCode.Subtract => "sub",
            OpCode.Multiply => "mul",
            OpCode.Divide => "div",
            _ => "rem"
        };

        // Arithmetic on dynamic values — which is what reading a record field gives — goes through the
        // runtime, where the virtual machine's promotion and overflow rules live. The operands are boxed
        // first if either arrived typed, so the one implementation of those rules sees both.
        if (IsDynamicValue(pushed))
        {
            IlValueType dynamic = IlValueType.FromDynamic(FletTypeFacts.Any);
            if (!TryPeek(state, depth - 2, out string? dynamicLeft, out reason) ||
                !TryPeek(state, depth - 1, out string? dynamicRight, out reason))
                return false;

            // Both operands already a scalar of the same type: the arithmetic is done on them and the
            // result boxed once, rather than boxing both to call a helper whose first act is to unbox them.
            // The rules are the same either way — the runtime's dynamic path on two Integers is the checked
            // integer path, and on two Floats the floating one.
            string? operandCType = CValueModel.TryGetCType(module, state.Stack[depth - 2]);
            if (operandCType is not null &&
                operandCType == CValueModel.TryGetCType(module, state.Stack[depth - 1]) &&
                CValueModel.TryGetHelperSuffix(operandCType) is { } typedSuffix)
            {
                string typed = CValueModel.IsFloatingPoint(operandCType) && instruction.OpCode is
                        OpCode.Add or OpCode.Subtract or OpCode.Multiply
                    ? $"{dynamicLeft} {(instruction.OpCode == OpCode.Add ? "+" :
                        instruction.OpCode == OpCode.Subtract ? "-" : "*")} {dynamicRight}"
                    : $"froglet_{helper}_{typedSuffix}({dynamicLeft}, {dynamicRight}, status)";
                if (!TryStore(index, depth - 2, typed, state.Stack[depth - 2], owned: false, out reason))
                    return false;
                EmitStatusCheck();
                return true;
            }
            if (!TryConvert(dynamicLeft!, state.Stack[depth - 2], dynamic, out string? boxedLeft, out reason) ||
                !TryConvert(dynamicRight!, state.Stack[depth - 1], dynamic, out string? boxedRight, out reason))
                return false;

            string scratch = Scratch(depth - 2);
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_dyn_").Append(helper)
                .Append('(').Append(boxedLeft).Append(", ").Append(boxedRight).AppendLine(", status));");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, depth - 2, scratch, out reason);
        }

        string? pushedCType = CValueModel.TryGetCType(module, pushed);
        if (CValueModel.TryGetHelperSuffix(pushedCType) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "arithmetic result");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        if (!TryConvert(left!, state.Stack[depth - 2], pushed, out string? leftValue, out reason) ||
            !TryConvert(right!, state.Stack[depth - 1], pushed, out string? rightValue, out reason))
            return false;

        // Floating point addition, subtraction and multiplication cannot fail, so they are emitted as plain
        // operators; division and remainder are errors on zero in Froglet rather than infinities, which is
        // why those two go through the runtime on every type.
        if (CValueModel.IsFloatingPoint(pushedCType) && instruction.OpCode is
                OpCode.Add or OpCode.Subtract or OpCode.Multiply)
        {
            string @operator = instruction.OpCode switch
            {
                OpCode.Add => "+",
                OpCode.Subtract => "-",
                _ => "*"
            };
            return TryStore(index, depth - 2, $"{leftValue} {@operator} {rightValue}", pushed,
                owned: false, out reason);
        }

        if (!TryStore(index, depth - 2, $"froglet_{helper}_{suffix}({leftValue}, {rightValue}, status)",
                pushed, owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    private bool TryEmitNegate(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        if (IsDynamicValue(pushed))
        {
            if (!TryPeek(state, depth - 1, out string? dynamicSource, out reason))
                return false;
            if (!TryConvert(dynamicSource!, state.Stack[depth - 1],
                    IlValueType.FromDynamic(FletTypeFacts.Any), out string? boxed, out reason))
                return false;

            string scratch = Scratch(depth - 1);
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_dyn_neg(")
                .Append(boxed).AppendLine(", status));");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
        }

        string? negateCType = CValueModel.TryGetCType(module, pushed);
        if (CValueModel.TryGetHelperSuffix(negateCType) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "negation");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? source, out reason))
            return false;
        if (!TryConvert(source!, state.Stack[depth - 1], pushed, out string? value, out reason))
            return false;

        if (CValueModel.IsFloatingPoint(negateCType))
            return TryStore(index, depth - 1, $"-{value}", pushed, owned: false, out reason);

        if (!TryStore(index, depth - 1, $"froglet_neg_{suffix}({value}, status)", pushed,
                owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    private bool TryEmitComparison(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType leftType = state.Stack[depth - 2];
        IlValueType rightType = state.Stack[depth - 1];
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;

        // Two dynamic values compare structurally, which for records means definition by reference then
        // field by field — the virtual machine's own rule, rendered in C rather than restated.
        if (IsDynamicValue(leftType) && IsDynamicValue(rightType))
        {
            if (instruction.OpCode is OpCode.Equal or OpCode.NotEqual)
            {
                string call = $"froglet_equals({left}, {right})";
                return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? call : $"!{call}",
                    IlValueType.Boolean, owned: false, out reason);
            }

            string ordering = instruction.OpCode switch
            {
                OpCode.Less => "less",
                OpCode.LessOrEqual => "less_or_equal",
                OpCode.Greater => "greater",
                _ => "greater_or_equal"
            };
            if (!TryStore(index, depth - 2, $"froglet_dyn_{ordering}({left}, {right}, status)",
                    IlValueType.Boolean, owned: false, out reason))
                return false;
            EmitStatusCheck();
            return true;
        }

        IlValueType operandType = IsDynamicValue(leftType) ? rightType : leftType;
        if (!TryConvert(left!, leftType, operandType, out string? leftValue, out reason) ||
            !TryConvert(right!, rightType, operandType, out string? rightValue, out reason))
            return false;

        // Float equality follows .NET's double.Equals, under which NaN equals NaN. Emitting `==` here would
        // be a silent disagreement with the virtual machine on exactly one input, which is the worst kind.
        string? operandCType = CValueModel.TryGetCType(module, operandType);
        if (instruction.OpCode is OpCode.Equal or OpCode.NotEqual &&
            CValueModel.IsFloatingPoint(operandCType) &&
            CValueModel.TryGetHelperSuffix(operandCType) is { } suffix)
        {
            string call = $"froglet_eq_{suffix}({leftValue}, {rightValue})";
            return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? call : $"!{call}",
                IlValueType.Boolean, owned: false, out reason);
        }

        // Comparable when the representation is a C scalar: a bool for equality, a number for everything.
        if (operandCType is not ("bool" or "int64_t" or "double"))
        {
            reason = FletCFallbackReason.UnsupportedType(operandType.DisplayName, "comparison operand");
            return false;
        }
        if (operandCType == "bool" && instruction.OpCode is not (OpCode.Equal or OpCode.NotEqual))
        {
            reason = FletCFallbackReason.UnsupportedType(
                operandType.DisplayName, $"ordering comparison with '{instruction.OpCode}'");
            return false;
        }

        string @operator = instruction.OpCode switch
        {
            OpCode.Equal => "==",
            OpCode.NotEqual => "!=",
            OpCode.Less => "<",
            OpCode.LessOrEqual => "<=",
            OpCode.Greater => ">",
            _ => ">="
        };
        return TryStore(index, depth - 2, $"{leftValue} {@operator} {rightValue}", IlValueType.Boolean,
            owned: false, out reason);
    }

    private bool TryEmitCall(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (calleeName(instruction.Operand) is not { } callee ||
            calleeParameters(instruction.Operand) is not { } parameters)
        {
            reason = new FletCFallbackReason(
                "FLETC1505",
                $"'{_function.Name}' calls a function the C backend could not emit, so it cannot be emitted " +
                "either; a call into the interpreter would need both to agree on every live value.");
            return false;
        }

        int argumentCount = parameters.Length;
        StringBuilder call = new(callee);
        call.Append('(');
        for (int argument = 0; argument < argumentCount; argument++)
        {
            int slot = depth - argumentCount + argument;
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (!TryConvert(value!, state.Stack[slot], parameters[argument], out string? converted, out reason))
                return false;
            call.Append(converted).Append(", ");
        }
        call.Append("status)");

        int resultDepth = depth - argumentCount;
        bool returnsValue = typed.States[index + 1 - _function.EntryPoint] is { } next &&
            next.Stack.Count > resultDepth;
        if (!returnsValue)
        {
            _body.Append("    (void)").Append(call).AppendLine(";");
            EmitStatusCheck();
            return true;
        }

        // A callee hands back a count it no longer holds, so the result is stored as owned. The scratch slot
        // is needed because the result's depth is an argument's depth.
        string scratch = Scratch(resultDepth);
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (CValueModel.TryGetCType(module, pushed) == "FrogletValue")
        {
            Declare(scratch, "FrogletValue", owned: true);
            _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
        }

        if (!TryStore(index, resultDepth, call.ToString(), pushed, owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Slots, ownership and conversion
    // ---------------------------------------------------------------------------------------------------

    private string Scratch(int depth)
    {
        string name = $"flet_t{depth}";
        Declare(name, "FrogletValue", owned: true);
        return name;
    }

    /// <summary>Moves a scratch slot's count into the stack slot that should hold it.</summary>
    private bool TryStoreOwnedFromScratch(int index, int depth, string scratch,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        // The runtime hands back a dynamic value. Where the slot is a scalar — a field typed `Int`, say —
        // it is read out and the scratch released, so nothing is boxed for the length of one statement.
        if (!IsDynamicValue(pushed))
        {
            if (!TryStore(index, depth, scratch, IlValueType.FromDynamic(FletTypeFacts.Any),
                    owned: false, out reason))
                return false;
            _body.Append("    froglet_release(&").Append(scratch).AppendLine(");");
            return true;
        }

        return TryStore(index, depth, $"froglet_take(&{scratch})", null, owned: true, out reason);
    }

    /// <summary>
    /// Stores an expression into the stack slot at <paramref name="depth"/>, whose type is whatever the
    /// lowering says this instruction pushes.
    /// </summary>
    /// <summary>
    /// Pushes a value that something else already owns — a local, or another slot — as a plain copy into the
    /// borrowing variable for that depth. No retain, because the owner keeps its count for as long as this
    /// slot is read, and no release, because this slot never held one.
    /// </summary>
    private bool TryBorrow(int index, int depth, string expression, IlValueType expressionType,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryGetCType(pushed, $"stack slot {depth}", out string? cType, out reason))
            return false;
        if (!TryConvert(expression, expressionType, pushed, out string? converted, out reason))
            return false;

        // A conversion makes a new value rather than aliasing the old one, so the result is not a borrow of
        // anything and belongs in the owning slot — where a boxed scalar costs nothing to release anyway.
        bool isCopy = string.Equals(converted, expression, StringComparison.Ordinal);
        string name = CTypeNames.StackName(depth, cType!, owned: !isCopy);
        Declare(name, cType!, owned: !isCopy && cType == "FrogletValue");
        if (!string.Equals(name, converted, StringComparison.Ordinal))
            _body.Append("    ").Append(name).Append(" = ").Append(converted).AppendLine(";");
        SetBorrowed(depth, isCopy);

        if (ConversionCanFail(expressionType, pushed))
            EmitStatusCheck();
        return true;
    }

    private bool TryStore(int index, int depth, string expression, IlValueType? expressionType, bool owned,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryGetCType(pushed, $"stack slot {depth}", out string? cType, out reason))
            return false;

        string converted = expression;
        if (expressionType is { } source && !owned &&
            !TryConvert(expression, source, pushed, out converted!, out reason))
            return false;

        string name = CTypeNames.StackName(depth, cType!, owned: true);
        Declare(name, cType!, owned: cType == "FrogletValue");
        StoreInto(name, pushed, converted, owned, movedFrom: null);
        SetBorrowed(depth, false);

        // Reading a scalar out of a dynamic value is kind-checked, and a mismatch means the lowering and the
        // runtime disagree — a compiler bug rather than a program error, which is why the virtual machine
        // throws there. It is reported rather than read, so the check is honoured here.
        if (expressionType is { } checked_source && ConversionCanFail(checked_source, pushed))
            EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// Writes one store. A reference-holding slot never takes a plain assignment: it releases what it held,
    /// and either retains the new value or accepts a count handed over to it.
    /// </summary>
    private void StoreInto(string slot, IlValueType slotType, string expression, bool owned,
        string? movedFrom, bool declare = true)
    {
        if (declare && CValueModel.TryGetCType(module, slotType) is { } cType)
            Declare(slot, cType, owned: cType == "FrogletValue");

        if (CValueModel.TryGetCType(module, slotType) != "FrogletValue")
        {
            // A conversion that turns out to be the identity leaves the value where it already is. Emitting
            // `x = x` would be dead code that clang rejects under -Wself-assign, and the build uses -Werror
            // on purpose, so generated C has to be clean rather than merely valid.
            if (string.Equals(slot, expression, StringComparison.Ordinal))
                return;
            _body.Append("    ").Append(slot).Append(" = ").Append(expression).AppendLine(";");
            return;
        }

        _body.Append("    froglet_").Append(owned ? "move" : "assign").Append("(&").Append(slot)
            .Append(", ").Append(expression).AppendLine(");");
        _ = movedFrom;
    }

    private bool TryDeclareLocal(int slot, IlValueType type, out FletCFallbackReason? reason)
    {
        if (!TryGetCType(type, $"local {slot}", out string? cType, out reason))
            return false;
        Declare(CTypeNames.LocalName(slot), cType!, owned: cType == "FrogletValue");
        return true;
    }

    private void Declare(string name, string cType, bool owned)
    {
        _declarations[name] = cType;
        if (owned && !IsParameterSlot(name) && !_ownedSlots.Contains(name))
            _ownedSlots.Add(name);
    }

    /// <summary>
    /// The conversion between two slots, decided by their C types rather than by whether the lowering calls
    /// them dynamic. That distinction matters now that a dynamic slot whose contract is one scalar kind is
    /// held as that scalar: two slots the lowering both calls dynamic may have different representations,
    /// and reading one as the other would be a reinterpretation rather than a conversion.
    /// </summary>
    private bool TryConvert(string expression, IlValueType source, IlValueType target,
        out string? converted, out FletCFallbackReason? reason)
    {
        converted = expression;
        reason = null;
        if (source == target)
            return true;
        if (!TryGetCType(source, "conversion source", out string? from, out reason))
        {
            // A Null-typed value has no representation of its own, but it is a value every dynamic slot can
            // hold, so boxing it is a conversion rather than a failure.
            if (!source.IsNull)
                return false;
            from = null;
            reason = null;
        }
        if (!TryGetCType(target, "conversion target", out string? to, out reason))
            return false;
        if (string.Equals(from, to, StringComparison.Ordinal))
            return true;

        if (to == "FrogletValue")
        {
            converted = from switch
            {
                null => "froglet_null()",
                "bool" => $"froglet_from_bool({expression})",
                "int64_t" => $"froglet_from_i64({expression})",
                "double" => $"froglet_from_f64({expression})",
                _ => null
            };
            if (converted is null)
            {
                reason = FletCFallbackReason.UnsupportedType(
                    source.DisplayName, "boxing into a dynamic value");
                return false;
            }
            return true;
        }

        if (from == "FrogletValue")
        {
            converted = to switch
            {
                "bool" => $"froglet_unbox_bool({expression}, status)",
                "int64_t" => $"froglet_unbox_i64({expression}, status)",
                "double" => $"froglet_unbox_f64({expression}, status)",
                _ => null
            };
            if (converted is null)
            {
                reason = FletCFallbackReason.UnsupportedType(
                    target.DisplayName, "reading a dynamic value as a typed one");
                return false;
            }
            return true;
        }

        reason = new FletCFallbackReason(
            "FLETC1508",
            $"The C backend does not emit the numeric conversion from '{source.DisplayName}' to " +
            $"'{target.DisplayName}' yet; a C cast does not check a range and the virtual machine may.");
        return false;
    }

    /// <summary>
    /// Whether a conversion reads a scalar out of a dynamic value, which is the only one that can fail.
    /// Read where a store is emitted, so the kind check the runtime makes is actually honoured.
    /// </summary>
    private bool IsDynamicValue(IlValueType type) =>
        CValueModel.TryGetCType(module, type) == "FrogletValue";

    private bool ConversionCanFail(IlValueType source, IlValueType target) =>
        CValueModel.TryGetCType(module, source) == "FrogletValue" &&
        !target.IsVoid &&
        CValueModel.TryGetCType(module, target) is { } to && to != "FrogletValue";

    // A failure is returned, not thrown, so every call that can fail jumps to the one epilogue — which
    // releases what the function holds before returning, on the failing path as on every other.
    private void EmitStatusCheck() =>
        _body.Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");

    private bool TryPeek(FlowState state, int depth, out string? name, out FletCFallbackReason? reason)
    {
        name = null;
        reason = null;
        if (depth < 0 || depth >= state.Stack.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"depth {depth} is outside a stack of {state.Stack.Count}");
            return false;
        }
        if (!TryGetCType(state.Stack[depth], $"stack slot {depth}", out string? cType, out reason))
            return false;

        bool owned = !IsBorrowed(depth);
        name = CTypeNames.StackName(depth, cType!, owned);
        Declare(name, cType!, owned: owned && cType == "FrogletValue");
        return true;
    }

    private bool IsBorrowed(int depth) => depth >= 0 && depth < _borrowed.Count && _borrowed[depth];

    private void SetBorrowed(int depth, bool borrowed)
    {
        while (_borrowed.Count <= depth)
            _borrowed.Add(false);
        _borrowed[depth] = borrowed;
    }

    /// <summary>
    /// Copies every borrowed slot into its owning counterpart, so that at a label every path agrees on
    /// which slots hold a count. Without it the epilogue would have to know which path reached it, and a
    /// borrowed slot released once would be a reference the program never took.
    /// </summary>
    private void MaterialiseBorrowedSlots(FlowState state)
    {
        for (int depth = 0; depth < state.Stack.Count; depth++)
        {
            if (!IsBorrowed(depth))
                continue;
            if (CValueModel.TryGetCType(module, state.Stack[depth]) is not { } cType)
                continue;

            string borrowed = CTypeNames.StackName(depth, cType, owned: false);
            string owned = CTypeNames.StackName(depth, cType, owned: true);
            Declare(borrowed, cType, owned: false);
            Declare(owned, cType, owned: cType == "FrogletValue");
            if (cType == "FrogletValue")
                _body.Append("    froglet_assign(&").Append(owned).Append(", ").Append(borrowed).AppendLine(");");
            else
                _body.Append("    ").Append(owned).Append(" = ").Append(borrowed).AppendLine(";");
            SetBorrowed(depth, false);
        }
    }

    /// <summary>
    /// The type an instruction leaves on top of the stack, read from the next instruction's state rather
    /// than inferred here. The lowering is the authority on that, and duplicating its inference in the
    /// emitter is how two backends come to disagree.
    /// </summary>
    private bool TryGetPushedType(int index, out IlValueType pushed, out FletCFallbackReason? reason)
    {
        pushed = default;
        reason = null;
        int next = index + 1 - _function.EntryPoint;
        if (next < 0 || next >= typed.States.Length || typed.States[next] is not { } state ||
            state.Stack.Count == 0)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"instruction {index} pushes a value no later state names");
            return false;
        }

        pushed = state.Stack[^1];
        return true;
    }

    private bool TryGetCType(IlValueType type, string where, out string? cType,
        out FletCFallbackReason? reason, bool atBoundary = false)
    {
        cType = type.IsVoid ? "void" : CValueModel.TryGetCType(module, type, atBoundary);
        reason = cType is null ? FletCFallbackReason.UnsupportedType(type.DisplayName, where) : null;
        return cType is not null;
    }

    private static bool TryRenderLiteral(FletValue constant, IlValueType pushed, out string? literal)
    {
        literal = null;
        switch (constant.Kind)
        {
            case FletValueKind.Bool:
                literal = constant.AsBoolean() ? "true" : "false";
                return true;

            case FletValueKind.Null when pushed.IsDynamic || pushed.IsNull:
                literal = "froglet_null()";
                return true;

            case FletValueKind.Integer:
            {
                long value = constant.AsInteger();
                // The most negative literal cannot be written in C: it parses as unary minus applied to a
                // value one past the maximum. The macro is the only portable spelling.
                string text = value == long.MinValue
                    ? "INT64_MIN"
                    : value.ToString(CultureInfo.InvariantCulture) + "LL";
                literal = pushed.IsDynamic ? $"froglet_from_i64({text})" : text;
                return true;
            }

            case FletValueKind.Float:
            {
                double value = constant.AsFloat();
                string text = double.IsNaN(value)
                    ? "((double)NAN)"
                    : double.IsPositiveInfinity(value)
                        ? "INFINITY"
                        : double.IsNegativeInfinity(value)
                            ? "-INFINITY"
                            : value.ToString("R", CultureInfo.InvariantCulture);
                if (text.IndexOfAny(['.', 'e', 'E', 'N', 'I']) < 0)
                    text += ".0";
                literal = pushed.IsDynamic ? $"froglet_from_f64({text})" : text;
                return true;
            }

            default:
                return false;
        }
    }
}
