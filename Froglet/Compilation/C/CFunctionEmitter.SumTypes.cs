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

    /// <summary>The landing pads of each handler, written where the handler starts.</summary>
    private readonly Dictionary<int, StringBuilder> _handlerPads = [];

    /// <summary>Every sum struct this function's code names, so the unit can declare it.</summary>
    internal IReadOnlyCollection<string> UsedSumTypes
    {
        get
        {
            HashSet<string> used = new(_declarations.Values.Where(CValueModel.IsSumCType), StringComparer.Ordinal);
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

        int handler = TryRegions.HandlerOf(index);
        Dictionary<int, VirtualRecord>? virtualLocals = handler >= 0 ? new(_virtualLocals) : null;
        int start = _body.Length;

        bool? handled = TryEmitSumTypeInstruction(index, instruction, state, out reason);
        if (handled == false)
            return false;
        if (handled is null && !TryEmitInstruction(index, instruction, state, out reason))
            return false;

        if (handler >= 0 && instruction.OpCode != OpCode.Return)
            RouteFailuresToHandler(index, start, handler, virtualLocals!);
        if (instruction.OpCode == OpCode.Throw)
            _reachable = false;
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
                ForgetSlot(depth);
                _staticStrings[depth] = duplicated;
                return true;

            // Checking a string against String: a static string is one by construction.
            case OpCode.CheckType when _staticStrings.ContainsKey(depth - 1):
                if (module.Constants[instruction.Operand].AsString() == FletTypeFacts.String)
                    return true;
                reason = FletCFallbackReason.UnsupportedType(
                    module.Constants[instruction.Operand].AsString(), "a type check of a String");
                return false;

            case OpCode.Equal or OpCode.NotEqual:
                return TryEmitSumComparison(index, instruction, state, depth, out reason);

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
                _body.Append("    if (!froglet_leave_catch(status)) goto ").Append(EpilogueLabel).AppendLine(";");
                return true;

            case OpCode.Throw:
                return TryEmitThrow(instruction, state, depth, out reason);

            default:
                return null;
        }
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
            if (CValueModel.TryRenderCString(constant.AsString()) is not { } literal)
            {
                reason = FletCFallbackReason.UnsupportedType(
                    FletTypeFacts.String, "a string constant holding NUL or an unpaired surrogate");
                return false;
            }
            ForgetSlot(depth);
            _staticStrings[depth] = literal;
            return true;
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
        if (CValueModel.TryGetSumLayout(module, pushed.DynamicTypeName) is not { } layout ||
            layout.EnumId != instruction.Operand)
        {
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

            IlValueType declared = IlValueType.FromDynamic(variant.PayloadTypes[payload]);
            if (IsDynamicValue(source))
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

    private bool TryEmitIsEnumVariant(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (SumLayoutAt(state, depth - 1) is not { } layout)
        {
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
            reason = UnsupportedEnum($"a payload read from '{Effective(state, depth - 1).DisplayName}'");
            return false;
        }

        int payload = instruction.Operand;
        int[] carriers = layout.VariantsWithPayload(payload).ToArray();
        CValueModel.SumField[] fields = carriers.Select(variant => layout.Variants[variant].Payload[payload])
            .Distinct().ToArray();
        if (fields.Length != 1)
        {
            reason = UnsupportedEnum(fields.Length == 0
                ? "a payload read no variant can satisfy"
                : "a payload read whose index holds different types in different variants");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? subject, out reason))
            return false;

        int present = layout.Variants.Count(variant => variant.Present);
        if (carriers.Length != present)
        {
            _body.Append("    if (!(").Append(string.Join(" || ", carriers.Select(variant =>
                    $"{subject}.tag == {variant}u")))
                .AppendLine(")) {");
            _body.AppendLine(
                "        froglet_fail(status, FROGLET_ENUM_PAYLOAD, \"Enum payload access does not match the selected variant.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        IlValueType payloadType = IlValueType.FromDynamic(layout.Variants[carriers[0]].PayloadTypes[payload]);
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, $"{subject}.{fields[0].Name}", payloadType, owned: false, out reason);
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
        else if (_staticStrings.ContainsKey(left) || _staticStrings.ContainsKey(right))
        {
            reason = FletCFallbackReason.UnsupportedType(FletTypeFacts.String, "a comparison");
            return false;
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
        if (!known)
            return null;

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
            {
                reason = FletCFallbackReason.UnsupportedType(Effective(state, depth - 2).DisplayName, "an error code");
                return false;
            }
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
            reason = FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "an error message");
            return false;
        }

        for (int slot = depth - arguments; slot < depth; slot++)
        {
            _staticStrings.Remove(slot);
            ForgetSlot(slot);
        }
        return TryStore(index, depth - arguments, $"({CValueModel.ErrorCType}){{ {code}, {message} }}", ErrorType,
            owned: false, out reason);
    }

    private static bool IsReservedCode(string literal) =>
        literal is "\"FLET9025\"" or "\"FLET9026\"" or "\"FLET9030\"" or "\"FLET9031\"";

    /// <summary>`error.code`, as a static string. The message is refused: see the remarks on catching.</summary>
    private bool TryEmitErrorProperty(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string name = module.Constants[instruction.Operand].AsString();
        if (name != "code")
        {
            // A caught runtime failure carries the native runtime's message, which is not the interpreter's
            // text, so reading one would be the first place the two disagree.
            reason = new FletCFallbackReason(
                "FLETC1514",
                $"The C backend does not read Error.{name}: a caught runtime failure's message is not the " +
                "interpreter's text, and the backend has no String to hold it in yet.");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;

        string variable = $"r{index}_code";
        Declare(variable, "const char *", owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(receiver).AppendLine(".code;");
        ForgetSlot(depth - 1);
        _staticStrings[depth - 1] = variable;
        return true;
    }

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
            _body.Append("    froglet_fail(status, FROGLET_THROWN_VALUE, ").Append(text).AppendLine(");");
        }
        else if (IsErrorSlot(state, depth - 1))
        {
            if (!TryPeek(state, depth - 1, out string? error, out reason))
                return false;
            _body.Append("    froglet_fail(status, ").Append(error).Append(".code, ").Append(error)
                .AppendLine(".message);");
        }
        else
        {
            reason = FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "a thrown value");
            return false;
        }

        _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
        return true;
    }

    /// <summary>
    /// Starts a handler: every landing pad of its body, then the handler itself, which takes the failure out
    /// of the status into the error slot and onto the caught-error stack. A handler no failure can reach has
    /// no label at all — C would reject one nothing jumps to — and its code is left unreachable.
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
        string slot = CTypeNames.StackName(0, CValueModel.ErrorCType, owned: true);
        Declare(slot, CValueModel.ErrorCType, owned: false);
        _body.Append("    ").Append(slot).AppendLine(" = froglet_catch(status);");
        _body.Append("    if (!froglet_caught_push(").Append(slot).Append(", status)) goto ").Append(EpilogueLabel)
            .AppendLine(";");
        _reachable = true;
        return true;
    }

    /// <summary>
    /// Points the failure exits an instruction just emitted at a landing pad for its handler, and writes the
    /// pad: a failure no handler may catch goes on to the epilogue; otherwise the loops being left settle what
    /// they deferred and the records the handler will read are put into cells, as they would be at a label.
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
