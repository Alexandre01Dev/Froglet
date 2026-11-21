using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// List slices, <c>list[start:end:step]</c>, with the virtual machine's rules, which are Python's: negative
/// bounds count from the end, both are clamped, a negative step walks backwards from the end, an omitted part
/// takes its default, and a zero step is FLET2506. The result is a new list of the same element type.
/// </summary>
internal sealed partial class CFunctionEmitter
{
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
        if (!TryGetListAt(state, receiver, out CValueModel.ListElement? element))
        {
            reason = UnsupportedList($"slicing '{Effective(state, receiver).DisplayName}'");
            return false;
        }
        _ = element;
        if (!TryPeek(state, receiver, out string? list, out reason))
            return false;
        if (TrySlicePart(index, state, depth - 3, 0, out reason) is not { } start ||
            TrySlicePart(index, state, depth - 2, 1, out reason) is not { } end ||
            TrySlicePart(index, state, depth - 1, 2, out reason) is not { } step)
            return false;
        return TryStoreOwnedCall(index, receiver,
            $"froglet_list_slice({ListOf(list!)}, {start.Present}, {start.Value}, {end.Present}, {end.Value}, " +
            $"{step.Present}, {step.Value}, status)", out reason);
    }
}
