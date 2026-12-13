using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>Integer arithmetic the interval analysis proves cannot overflow (<see cref="CRangeFacts"/>).</summary>
internal sealed partial class CFunctionEmitter
{
    private CRangeFacts? _ranges;

    /// <summary>
    /// The plain C operator for the Add, Subtract or Multiply at <paramref name="index"/> when its operands' ranges
    /// keep the Int64 result in range, so the checked form's overflow test could never fire; otherwise null.
    /// </summary>
    private string? UncheckedIntegerOperator(int index, OpCode operation)
    {
        if (operation is not (OpCode.Add or OpCode.Subtract or OpCode.Multiply))
            return null;
        _ranges ??= CRangeFacts.Compute(module, typed);
        if (!_ranges.CannotOverflow(index))
            return null;
        return operation switch
        {
            OpCode.Add => "+",
            OpCode.Subtract => "-",
            _ => "*"
        };
    }
}
