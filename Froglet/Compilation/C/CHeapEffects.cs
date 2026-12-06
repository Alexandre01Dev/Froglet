using System.Runtime.CompilerServices;
using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>
/// Which functions leave the existing heap as it is: they write no field of an object, no element of a list, no
/// global, no captured variable and no reference, and they run no code that is not known (a closure, a virtual or
/// native call, a C function). They may make new values and hold counts of their own; they never overwrite a value
/// that something else holds. A value the caller lends them out of a field therefore stays alive for the whole
/// call, so the caller need not count it (<see cref="CFunctionEmitter"/>'s field reads).
/// </summary>
/// <remarks>
/// A class's constructor writes the fields of the object it makes, which this analysis cannot tell apart from any
/// other field write, so constructors and their callers do not qualify. A record is made whole (MakeRecord), so a
/// function returning a new record does.
/// </remarks>
internal static class CHeapEffects
{
    private static readonly ConditionalWeakTable<BytecodeModule, bool[]> Preserving = new();

    /// <summary>The List methods that add to a list or read it, never dropping a value it held.</summary>
    internal static readonly HashSet<string> NonDroppingListMethods = ["add", "join", "contains", "indexOf"];

    /// <summary>Whether a call of <paramref name="functionId"/> leaves every existing value where it is.</summary>
    internal static bool PreservesHeap(BytecodeModule module, int functionId) =>
        functionId >= 0 && functionId < module.Functions.Count &&
        Preserving.GetValue(module, Compute)[functionId];

    /// <summary>Whether a call of a List method named by constant <paramref name="nameConstant"/> drops nothing.</summary>
    internal static bool IsNonDroppingListMethod(BytecodeModule module, int nameConstant) =>
        nameConstant >= 0 && nameConstant < module.Constants.Count &&
        module.Constants[nameConstant].Kind == Froglet.Runtime.FletValueKind.String &&
        NonDroppingListMethods.Contains(module.Constants[nameConstant].AsString());

    private static bool[] Compute(BytecodeModule module)
    {
        int count = module.Functions.Count;
        // A function's code runs from its entry point to the next function's; past the last one, to the end.
        int[] order = Enumerable.Range(0, count).OrderBy(id => module.Functions[id].EntryPoint).ToArray();
        int[] end = new int[count];
        for (int rank = 0; rank < count; rank++)
        {
            end[order[rank]] = rank + 1 < count
                ? module.Functions[order[rank + 1]].EntryPoint
                : module.Instructions.Count;
        }

        // Optimistic start, then every function that writes, or calls one that may, is taken out until nothing
        // changes: recursion between preserving functions stays preserving.
        bool[] preserving = new bool[count];
        List<int>[] callees = new List<int>[count];
        for (int id = 0; id < count; id++)
        {
            callees[id] = [];
            preserving[id] = ScanBody(module, module.Functions[id].EntryPoint, end[id], callees[id]);
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int id = 0; id < count; id++)
            {
                if (!preserving[id])
                    continue;
                foreach (int callee in callees[id])
                {
                    if (callee < 0 || callee >= count || !preserving[callee])
                    {
                        preserving[id] = false;
                        changed = true;
                        break;
                    }
                }
            }
        }
        return preserving;
    }

    private static bool ScanBody(BytecodeModule module, int start, int end, List<int> callees)
    {
        for (int at = start; at < end && at < module.Instructions.Count; at++)
        {
            Instruction instruction = module.Instructions[at];
            switch (instruction.OpCode)
            {
                case OpCode.CallFlet:
                    callees.Add(instruction.Operand);
                    break;
                case OpCode.CallNativeMethod when IsNonDroppingListMethod(module, instruction.Operand):
                    break;
                case OpCode.StoreGlobal or OpCode.CreateGlobalReference or OpCode.CreateObjectFieldReference or
                    OpCode.CreateNativePropertyReference or OpCode.CreateIndexReference or OpCode.StoreReference or
                    OpCode.StoreReferenceDiscard or OpCode.SetObjectField or OpCode.InitializeObjectField or
                    OpCode.SetIndex or OpCode.CallObjectMethod or OpCode.CallNative or OpCode.CallNativeMethod or
                    OpCode.CallValue or OpCode.CallExtern or OpCode.StoreUpvalue or OpCode.CreateUpvalueReference or
                    OpCode.AppendChildren or OpCode.UpdateRecordField or OpCode.CompleteFuture or
                    OpCode.FutureThen or OpCode.CreateFuture or OpCode.Halt:
                    return false;
            }
        }
        return true;
    }
}
