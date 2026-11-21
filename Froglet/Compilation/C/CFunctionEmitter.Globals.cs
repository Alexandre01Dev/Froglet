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
        return TryStore(index, depth, CTypeNames.GlobalName(instruction.Operand), AnyType, owned: false, out reason);
    }

    private bool TryEmitStoreGlobal(Instruction instruction, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryAcceptGlobal(instruction.Operand, out reason))
            return false;
        if (!TryPeek(state, depth - 1, out string? value, out reason) ||
            !TryConvert(value!, Effective(state, depth - 1), AnyType, out string? boxed, out reason))
            return false;
        _body.Append("    froglet_assign(&").Append(CTypeNames.GlobalName(instruction.Operand)).Append(", ")
            .Append(boxed).AppendLine(");");
        ForgetSlot(depth - 1);
        return true;
    }

    private bool TryAcceptGlobal(int global, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!programGlobals)
        {
            reason = new FletCFallbackReason("FLETC1512",
                "A global exists natively only in a whole program: compile it with CompileProgram.");
            return false;
        }
        // A global a closure captures lives in a shared cell in the virtual machine; closures are not native.
        if (TypedBytecodeLowerer.GetCapturedGlobalSlots(module).Contains(global))
        {
            reason = new FletCFallbackReason("FLETC1512",
                $"The global '{module.GlobalNames[global]}' is captured by a closure, which the C backend does not emit yet.");
            return false;
        }
        return true;
    }
}
