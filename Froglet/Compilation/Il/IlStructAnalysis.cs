using Froglet.Bytecode;

namespace Froglet.Compilation.Il;

/// <summary>
/// Decides which structs the IL tier may hold as .NET value types, from a first refined lowering in which every
/// struct is still an object.
/// </summary>
/// <remarks>
/// <para>
/// The virtual machine holds a struct as a heap object and copies it where the compiler emitted
/// <c>CopyValue</c>: an assignment, an argument, a return. Between copies, a local and the receiver of a method
/// called on it are the same object, so a method mutating <c>this</c> mutates the local. A .NET value type
/// reproduces that exactly when a mutating operation's receiver is the local's own storage, which it is when
/// the receiver was pushed by <c>LoadLocal</c> of that local in the same straight-line run of code: that load
/// becomes an address load. A receiver that is a fresh value — just built, just copied, just returned — has no
/// other owner, so mutating a copy of it is mutating it.
/// </para>
/// <para>
/// Any other receiver of a mutating operation — a value that went through a merge of control flow, a duplicate,
/// a local reloaded after a store — could be shared in the virtual machine, so the struct keeps its object form
/// for the whole compilation. Receivers that are dynamic values are not concerned: they are boxes, and a box
/// is mutated in place exactly as the virtual machine's object is.
/// </para>
/// </remarks>
internal static class IlStructAnalysis
{
    internal sealed record Result(IReadOnlySet<int> Structs, IReadOnlySet<int> AddressLoads);

    public static Result Analyze(BytecodeModule module, IReadOnlyDictionary<int, TypedFunction> functions)
    {
        HashSet<int> candidates = [];
        HashSet<int> unsafeStructs = [];
        HashSet<int> addressLoads = [];
        foreach (TypedFunction function in functions.Values)
        {
            HashSet<int> jumpTargets = CollectJumpTargets(module, function);
            int entryPoint = function.Function.EntryPoint;
            for (int index = entryPoint; index < function.EndPoint; index++)
            {
                if (function.States[index - entryPoint] is not FlowState state)
                    continue;
                foreach (IlValueType type in state.Stack)
                {
                    if (StructId(type) is int seen)
                        candidates.Add(seen);
                }
                Instruction instruction = module.Instructions[index];
                int receiverDepth = instruction.OpCode switch
                {
                    OpCode.CallObjectMethod => instruction.Operand2,
                    OpCode.CreateObjectFieldReference => 0,
                    OpCode.SetObjectField or OpCode.InitializeObjectField => 1,
                    _ => -1
                };
                if (receiverDepth < 0 || state.Stack.Count <= receiverDepth)
                    continue;
                if (StructId(state.Stack[state.Stack.Count - 1 - receiverDepth]) is not int structId)
                    continue;
                // A method the generated code cannot call directly would be called through the runtime on a
                // boxed copy, and its mutation lost; such a struct stays an object.
                if (instruction.OpCode == OpCode.CallObjectMethod &&
                    !IsDirectlyCallable(module, functions, structId, instruction))
                {
                    unsafeStructs.Add(structId);
                    continue;
                }

                int producer = FindProducer(module, function, index, receiverDepth, jumpTargets);
                if (producer < 0)
                {
                    unsafeStructs.Add(structId);
                    continue;
                }
                Instruction produced = module.Instructions[producer];
                switch (produced.OpCode)
                {
                    case OpCode.LoadLocal when !function.Function.CapturedLocals.Contains(produced.Operand) &&
                                              !TouchesLocal(module, producer + 1, index, produced.Operand):
                        addressLoads.Add(producer);
                        break;
                    case OpCode.CreateObject or OpCode.CopyValue or OpCode.CallFlet or OpCode.CallObjectMethod:
                        break;
                    default:
                        unsafeStructs.Add(structId);
                        break;
                }
            }
        }

        candidates.ExceptWith(unsafeStructs);
        // An address load only matters for a struct that becomes a value; the others keep loading the object.
        return new Result(candidates, addressLoads);
    }

    private static bool IsDirectlyCallable(
        BytecodeModule module,
        IReadOnlyDictionary<int, TypedFunction> functions,
        int structId,
        Instruction instruction)
    {
        if ((uint)instruction.Operand >= (uint)module.Constants.Count)
            return false;
        FletMethod? method = module.Classes[structId].FindMethod(module.Constants[instruction.Operand].AsString());
        return method is { FunctionId: >= 0 } && method.ParameterCount == instruction.Operand2 &&
            functions.TryGetValue(method.FunctionId, out TypedFunction? callee) &&
            callee.Function.Captures.Count == 0 &&
            callee.ParameterTypes.Length == instruction.Operand2 + 1;
    }

    private static int? StructId(IlValueType type) =>
        type.Nominal is IlClassLayout { Definition.IsStruct: true } layout && !type.IsReference
            ? layout.Definition.Id
            : null;

    /// <summary>
    /// The instruction that pushed the value found at <paramref name="depth"/> below the top of the stack when
    /// <paramref name="use"/> runs, walking back through straight-line code only; -1 when a jump target lies in
    /// between, since the value could then come from another path.
    /// </summary>
    private static int FindProducer(
        BytecodeModule module,
        TypedFunction function,
        int use,
        int depth,
        HashSet<int> jumpTargets)
    {
        int entryPoint = function.Function.EntryPoint;
        int height = function.States[use - entryPoint]!.Stack.Count - 1 - depth;
        for (int index = use - 1; index >= entryPoint; index--)
        {
            if (jumpTargets.Contains(index + 1))
                return -1;
            if (function.States[index - entryPoint] is not FlowState state)
                return -1;
            int remaining = state.Stack.Count - TypedBytecodeLowerer.GetOperandCount(module, module.Instructions[index]);
            if (remaining <= height)
                return index;
        }
        return -1;
    }

    /// <summary>Whether anything in <c>[start, end)</c> stores to the local or takes a reference to it.</summary>
    private static bool TouchesLocal(BytecodeModule module, int start, int end, int slot)
    {
        for (int index = start; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.StoreLocal or OpCode.CreateLocalReference && instruction.Operand == slot)
                return true;
        }
        return false;
    }

    private static HashSet<int> CollectJumpTargets(BytecodeModule module, TypedFunction function)
    {
        HashSet<int> targets = [];
        for (int index = function.Function.EntryPoint; index < function.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.EnterTry)
                targets.Add(instruction.Operand);
        }
        return targets;
    }
}
