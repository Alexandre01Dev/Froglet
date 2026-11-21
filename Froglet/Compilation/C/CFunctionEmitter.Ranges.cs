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
    /// The value at <paramref name="depth"/> as a C bool. A Bool the lowering typed dynamically — a field read
    /// from a record of records — is unboxed, with the status checked. Anything not statically a Bool is
    /// refused: a condition or a `!` on another value follows the interpreter's truthiness, which a bool
    /// conversion would not reproduce.
    /// </summary>
    private bool TryReadBool(int index, FlowState state, int depth, string where, out string? condition,
        out FletCFallbackReason? reason)
    {
        condition = null;
        if (!TryPeek(state, depth, out string? source, out reason))
            return false;
        IlValueType operand = Effective(state, depth);
        if (operand.IsBoolean)
        {
            condition = source;
            return true;
        }
        if (!(operand.IsDynamic && string.Equals(operand.DynamicTypeName, FletTypeFacts.Bool, StringComparison.Ordinal)))
        {
            reason = FletCFallbackReason.UnsupportedType(operand.DisplayName, where);
            return false;
        }
        if (!TryConvert(source!, operand, IlValueType.Boolean, out string? converted, out reason))
            return false;
        if (!ConversionCanFail(operand, IlValueType.Boolean))
        {
            condition = converted;
            return true;
        }
        string scratch = $"n{index}";
        Declare(scratch, "bool", owned: false);
        _body.Append("    ").Append(scratch).Append(" = ").Append(converted).AppendLine(";");
        EmitStatusCheck();
        condition = scratch;
        return true;
    }
}
