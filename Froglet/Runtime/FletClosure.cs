using Froglet.Bytecode;

namespace Froglet.Runtime;

// A closure belongs to the VM that created it; cells survive the creating call frame.
internal sealed class FletClosure(FletVirtualMachine owner, int functionId, FletFunction function, FletReferenceCell[] cells)
{
    public FletVirtualMachine Owner { get; } = owner;
    public int FunctionId { get; } = functionId;
    public FletFunction Function { get; } = function;
    public FletReferenceCell[] Cells { get; } = cells;
}
