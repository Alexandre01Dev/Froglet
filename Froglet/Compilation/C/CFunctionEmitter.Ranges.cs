using Froglet.Runtime;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>Range loops: the checks a <c>for (i in a..b step s)</c> performs before it starts.</summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// The step of a range loop, checked once before the loop and left on the stack, as the virtual machine
    /// does: a step that is not an integer is a bytecode error (FLET9023), and a zero step would never end
    /// (FLET2505). A step the lowering proved to be an <c>Int</c> needs only the zero check, which clang
    /// removes entirely for a constant step.
    /// </summary>
    private bool TryEmitCheckRangeStep(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? step, out reason))
            return false;

        string? cType = CValueModel.TryGetCType(module, Effective(state, depth - 1));
        string value;
        if (cType == "int64_t")
        {
            value = step!;
        }
        else if (cType == "FrogletValue")
        {
            _body.Append("    if (").Append(step).AppendLine(".kind != FROGLET_INTEGER) {");
            _body.AppendLine("        froglet_fail(status, \"FLET9023\", \"Range bytecode contains a non-integer step.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
            value = $"froglet_as_i64({step})";
        }
        else
        {
            reason = FletCFallbackReason.UnsupportedType(Effective(state, depth - 1).DisplayName, "a range step");
            return false;
        }

        _body.Append("    if (").Append(value).AppendLine(" == 0) {");
        _body.AppendLine("        froglet_fail(status, \"FLET2505\", \"A range step cannot be zero.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }

    /// <summary>
    /// The value at <paramref name="depth"/> as a C bool, by the interpreter's truthiness — what <c>if</c>,
    /// <c>while</c>, <c>!</c>, <c>&amp;&amp;</c> and <c>||</c> all apply: null is false, a Bool is itself, a number is true unless it is zero (a
    /// Float by its bits, so -0.0 and NaN are true), a collection unless it is empty, anything else true.
    /// Typed values get the comparison inline; a dynamic one asks the runtime, where the rule lives once.
    /// </summary>
    private bool TryReadTruth(int index, FlowState state, int depth, string where, out string? condition,
        out FletCFallbackReason? reason)
    {
        condition = null;
        reason = null;
        if (_virtualSlots.ContainsKey(depth))
        {
            condition = "true";
            return true;
        }
        if (!TryPeek(state, depth, out string? source, out reason))
            return false;
        IlValueType operand = Effective(state, depth);
        string? cType = CValueModel.TryGetCType(module, operand);
        if (operand.IsBoolean || cType == "bool")
        {
            condition = source;
            return true;
        }
        if (NumericShape(cType) is { Integer: true })
        {
            condition = $"({source} != 0)";
            return true;
        }
        if (cType is "double" or "float")
        {
            condition = $"froglet_f64_truthy((double){source})";
            return true;
        }
        // A String or a map the slot is typed as: true unless empty, read inline (strings: Strings.cs).
        if (operand.IsString)
        {
            condition = $"(froglet_text_length({source}) != 0)";
            return true;
        }
        if (CValueModel.TryGetMapLayout(module, operand.DynamicTypeName) is not null)
        {
            condition = $"(froglet_as_map({source})->count != 0)";
            return true;
        }
        if (cType == "FrogletValue")
        {
            condition = $"froglet_truthy({source})";
            return true;
        }
        reason = FletCFallbackReason.UnsupportedType(operand.DisplayName, where);
        return false;
    }
}
