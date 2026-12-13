using Froglet.Bytecode;

namespace Froglet.Runtime.Workers;

/// <summary>
/// A worker function on its way to another worker (FROGLET_SPEC.md §10.6): what a value passed to a
/// <c>worker fun</c> parameter becomes when it crosses — as a <c>Worker.spawn</c> argument or a value sent on a
/// <c>WorkerChannel</c>. Every worker runs the same compiled program, so the function crosses by its identity, the
/// index of its function in the module; its captures, consts the compiler checked to hold immutable values, cross as
/// they are; and the consts its code reads come along, since a worker has statics of its own and starts with only those
/// its entry reaches.
/// </summary>
/// <remarks>
/// The receiving runtime makes a closure of its own from it (<see cref="FletVirtualMachine"/>'s
/// <c>AdoptWorkerFunction</c>): a function value always belongs to one runtime. Nothing in it can be written, so two
/// workers may hold it at once.
/// </remarks>
internal sealed class FletWorkerFunction(
    BytecodeModule module,
    int functionId,
    string name,
    FletValue[] captures,
    (int Slot, FletValue Value)[] statics) : FletSharedObject
{
    /// <summary>The compiled program the function belongs to: only a runtime of the same program can run it.</summary>
    public BytecodeModule Module { get; } = module;

    /// <summary>The function's index in <see cref="BytecodeModule.Functions"/>.</summary>
    public int FunctionId { get; } = functionId;

    /// <summary>The values the closure captured, in capture order.</summary>
    public FletValue[] Captures { get; } = captures;

    /// <summary>The const statics its code reads, with the values they held where it was made.</summary>
    public (int Slot, FletValue Value)[] Statics { get; } = statics;

    public override string TypeName => "Function";

    public override string DisplayText => $"<worker fun {name}>";
}
