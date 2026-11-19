using Froglet.Bytecode;

namespace Froglet.Runtime;

// A closure belongs to the VM that created it; cells survive the creating call frame.
/// <summary>
/// A function value. <see cref="Owner"/> is the virtual machine that built it, or <c>null</c> when typed IL
/// built it: both backends compare the owner by reference, so a value from one never runs on the other.
/// </summary>
internal sealed class FletClosure(FletVirtualMachine? owner, int functionId, FletFunction function, FletReferenceCell[] cells)
{
    public FletVirtualMachine? Owner { get; } = owner;
    public int FunctionId { get; } = functionId;
    public FletFunction Function { get; } = function;
    public FletReferenceCell[] Cells { get; } = cells;
}
