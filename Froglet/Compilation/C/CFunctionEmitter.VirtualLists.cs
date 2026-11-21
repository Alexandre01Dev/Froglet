using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Lists that are never a list at run time: a literal of known length, kept in a local and only ever read
/// back by a constant index or its length, is a handful of C variables.
/// </summary>
/// <remarks>
/// <para>
/// Measured first by hand on the allocation kernel, a record, a <c>with</c> copy and a list of three per
/// iteration: 1.50 ms with the list taken from the pool, 0.86 ms with it on the stack, 0.36–0.40 ms with
/// its three integers as three variables, against 0.36–0.38 ms for the hand-written C that keeps them in an
/// array on the stack.
/// </para>
/// <para>
/// A list is mutable and has an identity, which a record has not, so this is deliberately narrower than
/// virtual records. The decision is made before emitting, from the bytecode alone: the literal is stored
/// into a local that nothing else ever stores into or takes a reference to, and every read of that local is,
/// in the same basic block, an index by a constant within the literal's bounds or a length read. Then
/// nothing can mutate the list, nothing can compare its identity, and nothing can see it after the block:
/// there is no list to observe, only its elements.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private sealed record VirtualList(int Site, int Count, CValueModel.ListElement Element, string[] Elements);

    private readonly Dictionary<int, VirtualList> _virtualListLocals = [];
    private readonly Dictionary<int, VirtualList> _virtualListSlots = [];
    private Dictionary<int, (int Local, int Store)>? _virtualListSites;

    /// <summary>The list literals that qualify, by CreateList instruction, with their local and its store.</summary>
    private Dictionary<int, (int Local, int Store)> VirtualListSites => _virtualListSites ??= FindVirtualListSites();

    private Dictionary<int, (int Local, int Store)> FindVirtualListSites()
    {
        Dictionary<int, (int Local, int Store)> sites = [];
        int entry = _function.EntryPoint;
        int end = typed.EndPoint;
        HashSet<int> targets = [];
        Dictionary<int, int> stores = [];
        HashSet<int> referenced = [];
        for (int index = entry; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse)
                targets.Add(instruction.Operand);
            else if (instruction.OpCode == OpCode.StoreLocal)
                stores[instruction.Operand] = stores.GetValueOrDefault(instruction.Operand) + 1;
            else if (instruction.OpCode is OpCode.CreateLocalReference or OpCode.CreateUpvalueReference)
                referenced.Add(instruction.Operand);
        }

        for (int site = entry; site < end; site++)
        {
            Instruction create = module.Instructions[site];
            if (create.OpCode != OpCode.CreateList || create.Operand < 1)
                continue;
            int store = site + 1;
            if (store < end && module.Instructions[store].OpCode == OpCode.CheckType && !targets.Contains(store))
                store++;
            if (store >= end || targets.Contains(store) || module.Instructions[store].OpCode != OpCode.StoreLocal)
                continue;
            int local = module.Instructions[store].Operand;
            if (stores.GetValueOrDefault(local) != 1 || referenced.Contains(local))
                continue;
            if (!EveryReadIsConstantIndexOrLength(local, store, create.Operand, targets))
                continue;
            sites[site] = (local, store);
        }
        return sites;
    }

    private bool EveryReadIsConstantIndexOrLength(int local, int store, int count, HashSet<int> targets)
    {
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction load = module.Instructions[index];
            if (load.OpCode != OpCode.LoadLocal || load.Operand != local)
                continue;
            if (index < store)
                return false;
            // The same basic block: no label from the store up to the read and its consumer.
            for (int between = store + 1; between <= Math.Min(index + 2, typed.EndPoint - 1); between++)
            {
                if (targets.Contains(between))
                    return false;
            }
            if (index + 1 >= typed.EndPoint)
                return false;
            Instruction next = module.Instructions[index + 1];
            if (next.OpCode == OpCode.GetNativeProperty &&
                module.Constants[next.Operand] is { Kind: FletValueKind.String } property && property.AsString() == "length")
                continue;
            if (next.OpCode == OpCode.LoadConstant && index + 2 < typed.EndPoint &&
                module.Instructions[index + 2].OpCode == OpCode.GetIndex &&
                module.Constants[next.Operand] is { Kind: FletValueKind.Integer } constant &&
                constant.AsInteger() >= -count && constant.AsInteger() < count)
                continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// A qualifying literal and its store, as variables: each element is written once to a variable named
    /// after this instruction, and the local becomes a name for them. Nothing else is emitted for either.
    /// </summary>
    private bool TryEmitVirtualList(int index, Instruction instruction, FlowState state, int depth,
        out bool emitted, out FletCFallbackReason? reason)
    {
        emitted = false;
        reason = null;
        if (!VirtualListSites.TryGetValue(index, out (int Local, int Store) site))
            return true;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (CValueModel.TryGetListElement(module, pushed.DynamicTypeName) is not { } element)
            return true;

        int count = instruction.Operand;
        string[] elements = new string[count];
        for (int item = 0; item < count; item++)
        {
            if (!TryElementValue(state, depth - count + item, element, out string? value, out reason))
                return false;
            elements[item] = $"vl{index}_e{item}";
            Declare(elements[item], element.CType, owned: false);
            _body.Append("    ").Append(elements[item]).Append(" = ").Append(value).AppendLine(";");
        }
        UseList(element);
        for (int skipped = index + 1; skipped <= site.Store; skipped++)
            _fused.Add(skipped);
        _virtualListLocals[site.Local] = new VirtualList(index, count, element, elements);
        emitted = true;
        return true;
    }

    private bool TryLoadVirtualList(int local, int depth)
    {
        if (!_virtualListLocals.TryGetValue(local, out VirtualList? list))
            return false;
        ForgetSlot(depth);
        _virtualListSlots[depth] = list;
        return true;
    }

    /// <summary>An element of a virtual list by the constant index the bytecode just pushed, or null if not one.</summary>
    private bool? TryReadVirtualListElement(int index, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!_virtualListSlots.Remove(depth - 2, out VirtualList? list))
            return null;
        long position = module.Constants[module.Instructions[index - 1].Operand].AsInteger();
        if (position < 0)
            position += list.Count;
        string element = list.Elements[position];
        if (list.Element.IsRecord)
        {
            PushInlineRecord(index, depth - 2, list.Element.RecordId, element);
            return true;
        }
        return TryStore(index, depth - 2, element, list.Element.ElementType, owned: false, out reason);
    }

    private bool? TryReadVirtualListLength(int index, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!_virtualListSlots.Remove(depth - 1, out VirtualList? list))
            return null;
        return TryStore(index, depth - 1, $"{list.Count}LL", IntegerType, owned: false, out reason);
    }
}
