using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>Globals, in a program unit: one uniform C variable each, see <see cref="FletCCompiler.CompileProgram"/>.</summary>
internal sealed partial class CFunctionEmitter
{
    private static readonly IlValueType AnyType = IlValueType.FromDynamic(FletTypeFacts.Any);

    /// <summary>
    /// A global read: the value is copied out with a count of its own, never lent. Any call can store into a
    /// global, so a loan of one could be freed under the reader's feet, which a local's loan cannot be.
    /// </summary>
    private bool TryEmitLoadGlobal(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryAcceptGlobal(instruction.Operand, out reason))
            return false;
        ForgetSlot(depth);
        string read = IsCapturedGlobal(instruction.Operand)
            ? $"froglet_global_cell_value({CTypeNames.GlobalCellName(instruction.Operand)})"
            : CTypeNames.GlobalName(instruction.Operand);
        return TryStore(index, depth, read, AnyType, owned: false, out reason);
    }

    private bool TryEmitStoreGlobal(Instruction instruction, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryAcceptGlobal(instruction.Operand, out reason))
            return false;
        if (!TryPeek(state, depth - 1, out string? value, out reason) ||
            !TryConvert(value!, Effective(state, depth - 1), AnyType, out string? boxed, out reason))
            return false;
        if (IsCapturedGlobal(instruction.Operand))
        {
            _body.Append("    if (!froglet_global_cell_assign(&").Append(CTypeNames.GlobalCellName(instruction.Operand))
                .Append(", ").Append(boxed).Append(", status)) goto ").Append(EpilogueLabel).AppendLine(";");
        }
        else
        {
            _body.Append("    froglet_assign(&").Append(CTypeNames.GlobalName(instruction.Operand)).Append(", ")
                .Append(boxed).AppendLine(");");
        }
        ForgetSlot(depth - 1);
        return true;
    }

    /// <summary>
    /// FreshGlobalCell: a top-level loop variable a closure captures gets a new cell each iteration, holding the
    /// value the old one held, exactly as FreshLocalCell does for a local (FletVirtualMachine.FreshGlobalCell).
    /// </summary>
    private bool TryEmitFreshGlobalCell(int global, out FletCFallbackReason? reason)
    {
        if (!TryAcceptGlobal(global, out reason))
            return false;
        _body.Append("    if (!froglet_global_cell_fresh(&").Append(CTypeNames.GlobalCellName(global))
            .Append(", status)) goto ").Append(EpilogueLabel).AppendLine(";");
        return true;
    }

    private bool IsCapturedGlobal(int global) => TypedBytecodeLowerer.GetCapturedGlobalSlots(module).Contains(global);

    private bool TryAcceptGlobal(int global, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!programGlobals)
        {
            reason = new FletCFallbackReason("FLETC1512",
                "A global exists natively only in a whole program: compile it with CompileProgram.");
            return false;
        }
        return true;
    }
}
