using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// List slices, <c>list[start:end:step]</c>, with the virtual machine's rules, which are Python's: negative
/// bounds count from the end, both are clamped, a negative step walks backwards from the end, an omitted part
/// takes its default, and a zero step is FLET2506. The result is a new list of the same element type.
/// </summary>
/// <remarks>
/// <para>
/// A slice that is only looked at is not copied. When the slice goes straight into a local, and until that
/// local's value is dead the program only indexes it and asks its length — no list is changed, nothing is
/// called, and no branch or label intervenes — the local is a view: the source list, held with a count of
/// its own, and the first position, the count and the step. Reading <c>window[i]</c> is then a bounds check
/// against the view's count and a load from the source's array. Nothing can tell the difference: a copy and
/// a view of a list nobody changes hold the same elements, and the view is gone before anything could change
/// one.
/// </para>
/// <para>
/// Measured on the slices kernel, the copy — a list header and 32 elements, allocated and freed every pass —
/// was the whole cost: 2.33 ms copied against the hand-written pointer-and-length version's 0.093 ms.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>A slice that was never copied: its source and which of its elements it selects, as C variables.</summary>
    private sealed record SliceView(string Source, string First, string Count, string Step, CValueModel.ListElement Element);

    private readonly Dictionary<int, SliceView> _sliceViewLocals = [];
    private readonly Dictionary<int, SliceView> _sliceViewSlots = [];

    /// <summary>
    /// One part of a slice as the runtime takes it — whether it is there, and its value. A part the lowering
    /// types Null is omitted; an Int is there; a nullable Int is decided at runtime, with FLET2501 for a
    /// value that is neither.
    /// </summary>
    private (string Present, string Value)? TrySlicePart(int index, FlowState state, int depth, int part,
        out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType type = Effective(state, depth);
        if (type.IsNull)
            return ("false", "0");
        if (!TryPeek(state, depth, out string? value, out reason))
            return null;
        string? cType = CValueModel.TryGetCType(module, type);
        if (cType == "int64_t")
            return ("true", value!);
        if (CValueModel.WidenedCType(cType) == "int64_t")
            return ("true", $"((int64_t)({value}))");
        if (cType == "FrogletValue")
        {
            string present = $"x{index}_has{part}";
            string number = $"x{index}_part{part}";
            Declare(present, "bool", owned: false);
            Declare(number, "int64_t", owned: false);
            _body.Append("    if (!froglet_slice_part(").Append(value).Append(", &").Append(present).Append(", &")
                .Append(number).AppendLine(", status)) goto " + EpilogueLabel + ";");
            return (present, number);
        }
        reason = UnsupportedList($"a slice bound of type '{type.DisplayName}'");
        return null;
    }

    private bool TryEmitSlice(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        int receiver = depth - 4;
        bool nullable = false;
        if (!TryGetListAt(state, receiver, out CValueModel.ListElement? element))
        {
            if (!TryGetNullableListAt(state, receiver, out element))
            {
                reason = UnsupportedList($"slicing '{Effective(state, receiver).DisplayName}'");
                return false;
            }
            nullable = true;
        }
        if (!TryPeek(state, receiver, out string? list, out reason))
            return false;
        if (nullable)
        {
            _body.Append("    if (").Append(list).Append(".kind == FROGLET_NULL) { froglet_fail(status, \"FLET2503\", ")
                .Append("\"Type 'Null' does not support slicing.\"); goto ").Append(EpilogueLabel).AppendLine("; }");
        }
        if (TrySlicePart(index, state, depth - 3, 0, out reason) is not { } start ||
            TrySlicePart(index, state, depth - 2, 1, out reason) is not { } end ||
            TrySlicePart(index, state, depth - 1, 2, out reason) is not { } step)
            return false;

        // The source can be read through its local only when the receiver is a loan of it: a local read for
        // the last time was taken, and holds nothing any more.
        int? lender = IsBorrowed(receiver) && _loanRoots.TryGetValue(receiver, out int root) && root == OriginOf(receiver)
            ? root
            : null;
        if (TryPlanSliceView(index, element!, lender) is { } plan)
        {
            string source = plan.LentBy is { } keeper ? CTypeNames.LocalName(keeper) : $"x{index}_source";
            string first = $"x{index}_first";
            string count = $"x{index}_count";
            string stride = $"x{index}_step";
            if (plan.LentBy is null)
                Declare(source, "FrogletValue", owned: true);
            Declare(first, "int64_t", owned: false);
            Declare(count, "int64_t", owned: false);
            Declare(stride, "int64_t", owned: false);
            _body.Append("    if (!froglet_slice_bounds(").Append(ListOf(list!)).Append("->count, ")
                .Append(start.Present).Append(", ").Append(start.Value).Append(", ")
                .Append(end.Present).Append(", ").Append(end.Value).Append(", ")
                .Append(step.Present).Append(", ").Append(step.Value).Append(", &").Append(first).Append(", &")
                .Append(count).AppendLine(", status)) goto " + EpilogueLabel + ";");
            _body.Append("    ").Append(stride).Append(" = ").Append(step.Present).Append(" ? ").Append(step.Value)
                .AppendLine(" : 1;");
            // A view only measured never reads where it starts or how it steps.
            _body.Append("    (void)").Append(first).Append("; (void)").Append(stride).AppendLine(";");
            // The view reads the source through the local it came from when that local keeps it until the
            // view's last read; otherwise it holds a count of its own. Either way the source may not change,
            // which the plan made sure of. Counting it every pass cost a third of the slices kernel: the
            // writes through the cell kept clang from holding the status in a register.
            if (plan.LentBy is null)
                _body.Append("    froglet_assign(&").Append(source).Append(", ").Append(list).AppendLine(");");

            if (!TryDeclareLocal(plan.Local, typed.LocalTypes[plan.Local] ?? Effective(state, receiver), out reason))
                return false;
            _body.Append("    froglet_release(&").Append(CTypeNames.LocalName(plan.Local)).AppendLine(");");
            foreach (int fused in plan.Fused)
                _fused.Add(fused);
            _sliceViewLocals[plan.Local] = new SliceView(source, first, count, stride, element!);
            ForgetSlot(receiver);
            return true;
        }

        return TryStoreOwnedCall(index, receiver,
            $"froglet_list_slice({ListOf(list!)}, {start.Present}, {start.Value}, {end.Present}, {end.Value}, " +
            $"{step.Present}, {step.Value}, status)", out reason);
    }

    /// <summary>The local a slice can be a view in, and the instructions its storing takes, or null.</summary>
    private sealed record SliceViewPlan(int Local, int[] Fused, int? LentBy);

    /// <summary>
    /// Whether the slice made at <paramref name="index"/> can be a view: stored straight into a local — the
    /// list check that follows a slice is satisfied by construction — whose every read, until its value is
    /// dead, is the receiver of an index or of <c>length</c>, in straight-line code that changes no list and
    /// calls nothing that could.
    /// </summary>
    private SliceViewPlan? TryPlanSliceView(int index, CValueModel.ListElement element, int? sourceLocal)
    {
        List<int> fused = [];
        int cursor = index + 1;
        if (cursor < typed.EndPoint && !_labels.Contains(cursor) &&
            module.Instructions[cursor] is { OpCode: OpCode.CheckType } check &&
            CValueModel.TryGetListElement(module, MemberName(check)) is { } checkedElement &&
            checkedElement.CType == element.CType)
        {
            fused.Add(cursor);
            cursor++;
        }
        if (cursor >= typed.EndPoint || _labels.Contains(cursor) ||
            module.Instructions[cursor] is not { OpCode: OpCode.StoreLocal } store)
            return null;
        fused.Add(cursor);
        int local = store.Operand;
        int lastUse = cursor;

        for (int scan = cursor + 1; scan < typed.EndPoint; scan++)
        {
            if (_labels.Contains(scan) || StateAt(scan) is not { } state)
                break;
            Instruction instruction = module.Instructions[scan];
            if (instruction.OpCode is OpCode.StoreLocal && instruction.Operand == local)
                break;
            if (!IsViewSafe(instruction, state))
                break;
            if (instruction.OpCode == OpCode.LoadLocal && instruction.Operand == local)
            {
                if (ViewConsumer(scan) is not { } consumer)
                    return null;
                lastUse = Math.Max(lastUse, consumer);
            }
        }

        // Every read the value has must have been one of those: past the last one, it is dead.
        if (_liveness.IsLiveOut(lastUse, local))
            return null;
        // And everything up to that last read was scanned and found safe.
        bool sourceKept = sourceLocal is { } lender && lender != local;
        for (int scan = cursor + 1; scan <= lastUse; scan++)
        {
            if (_labels.Contains(scan) || StateAt(scan) is not { } state ||
                !IsViewSafe(module.Instructions[scan], state) ||
                (module.Instructions[scan] is { OpCode: OpCode.StoreLocal } redefinition && redefinition.Operand == local))
                return null;
            if (module.Instructions[scan] is { OpCode: OpCode.StoreLocal } overwrite && overwrite.Operand == sourceLocal)
                sourceKept = false;
        }
        return new SliceViewPlan(local, fused.ToArray(), sourceKept ? sourceLocal : null);
    }

    private FlowState? StateAt(int index) =>
        index - _function.EntryPoint is var offset && offset >= 0 && offset < typed.States.Length
            ? typed.States[offset]
            : null;

    /// <summary>
    /// The instruction that consumes the value a LoadLocal at <paramref name="load"/> pushes, when that is an
    /// index into it or its <c>length</c>; null for anything else, a copy of it included.
    /// </summary>
    private int? ViewConsumer(int load)
    {
        if (StateAt(load) is not { } loadState)
            return null;
        int depth = loadState.Stack.Count;
        for (int scan = load + 1; scan < typed.EndPoint; scan++)
        {
            if (_labels.Contains(scan) || StateAt(scan) is not { } state)
                return null;
            Instruction instruction = module.Instructions[scan];
            int count = state.Stack.Count;
            if (instruction.OpCode == OpCode.Duplicate && count - 1 == depth)
                return null;
            if (PopCount(instruction) is not { } pops)
                return null;
            if (count - pops > depth)
                continue;
            bool index = instruction.OpCode == OpCode.GetIndex && count - 2 == depth;
            bool length = instruction.OpCode == OpCode.GetNativeProperty && count - 1 == depth &&
                MemberName(instruction) == "length";
            return index || length ? scan : null;
        }
        return null;
    }

    /// <summary>
    /// Whether an instruction may sit between a view's making and its last read: it changes no list and calls
    /// nothing that could, so the source's elements are the ones the view was made over.
    /// </summary>
    private bool IsViewSafe(Instruction instruction, FlowState state)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadLocal or OpCode.LoadConstant or OpCode.CheckType or OpCode.CastType or OpCode.StoreLocal or
                OpCode.Pop or
                OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or
                OpCode.Negate or OpCode.Not or OpCode.Equal or OpCode.NotEqual or OpCode.Less or
                OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or OpCode.ToBoolean or
                OpCode.Duplicate or OpCode.GetIndex or OpCode.GetNativeProperty or OpCode.CopyValue:
                return true;
            case OpCode.CallNative:
                return nativeFunctionName?.Invoke(instruction.Operand) == "std.str";
            case OpCode.CallNativeMethod:
            {
                int receiver = state.Stack.Count - instruction.Operand2 - 1;
                if (receiver < 0)
                    return false;
                IlValueType type = state.Stack[receiver];
                string name = MemberName(instruction);
                if (type.IsString)
                    return true;
                return CValueModel.TryGetMapLayout(module, type.DynamicTypeName) is not null &&
                    name is "containsKey" or "get";
            }
            default:
                return false;
        }
    }

    /// <summary>LoadLocal of a view, and the index and length that read it; null for everything else.</summary>
    private bool? TryEmitSliceViewInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        switch (instruction.OpCode)
        {
            case OpCode.LoadLocal when _sliceViewLocals.TryGetValue(instruction.Operand, out SliceView? view):
                ForgetSlot(depth);
                _sliceViewSlots[depth] = view;
                return true;

            case OpCode.GetIndex when _sliceViewSlots.Remove(depth - 2, out SliceView? view):
            {
                if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
                    !TryPeek(state, depth - 1, out string? position, out reason))
                {
                    reason ??= UnsupportedList("an index that is not statically an Int");
                    return false;
                }
                string slot = $"g{index}";
                Declare(slot, "int64_t", owned: false);
                _body.Append("    ").Append(slot).Append(" = froglet_list_slot_counted(").Append(view.Count)
                    .Append(", ").Append(position)
                    .AppendLine(", FROGLET_LIST_INDEX, \"List index must be an Int within bounds.\", status);");
                EmitStatusCheck();
                return TryPushElement(index, depth - 2, view.Source, $"{view.First} + {slot} * {view.Step}",
                    view.Element, out reason);
            }

            case OpCode.GetNativeProperty when _sliceViewSlots.Remove(depth - 1, out SliceView? view):
                ForgetSlot(depth - 1);
                return TryStore(index, depth - 1, view.Count, IntegerType, owned: false, out reason);

            case OpCode.StoreLocal:
                _sliceViewLocals.Remove(instruction.Operand);
                return null;

            default:
                return null;
        }
    }
}
