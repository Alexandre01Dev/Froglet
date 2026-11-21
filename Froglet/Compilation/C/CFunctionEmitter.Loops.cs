using Froglet.Bytecode;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// native-objects: two facts about loops that the object and dispatch kernels need, and that hold for any loop.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    private Dictionary<int, bool>? _safeIncrements;

    /// <summary>
    /// Whether the Add at <paramref name="index"/> is a loop counter's `i += 1` that cannot overflow: the loop's
    /// header has just tested `i &lt; bound` with both Ints, and nothing in the loop writes `i` but this
    /// increment. Then `i &lt; bound &lt;= Int.MaxValue`, so `i + 1` is in range, and the checked add's
    /// overflow test — which clang cannot drop once the loop is rotated — is provably dead.
    /// </summary>
    private bool IsSafeIncrement(int index)
    {
        _safeIncrements ??= [];
        if (_safeIncrements.TryGetValue(index, out bool known))
            return known;
        bool safe = ComputeSafeIncrement(index);
        _safeIncrements[index] = safe;
        return safe;
    }

    private bool ComputeSafeIncrement(int index)
    {
        int entry = _function.EntryPoint;
        if (index - 2 < entry || index + 1 >= typed.EndPoint)
            return false;
        Instruction load = module.Instructions[index - 2];
        Instruction constant = module.Instructions[index - 1];
        Instruction store = module.Instructions[index + 1];
        if (load.OpCode != OpCode.LoadLocal || store.OpCode != OpCode.StoreLocal || store.Operand != load.Operand ||
            constant.OpCode != OpCode.LoadConstant || module.Constants[constant.Operand] is not
                { Kind: Runtime.FletValueKind.Integer } one || one.AsInteger() != 1 ||
            _labels.Contains(index - 1) || _labels.Contains(index) || _labels.Contains(index + 1))
            return false;
        int counter = load.Operand;
        if (IsCapturedSlot(counter))
            return false;

        foreach (CLoopFacts.Loop loop in _loops.Loops.Where(loop => loop.Contains(index)))
        {
            if (!HeaderTestsBelow(loop, counter))
                continue;
            bool writtenElsewhere = false;
            for (int other = loop.Header; other <= loop.End; other++)
            {
                Instruction instruction = module.Instructions[other];
                if (instruction.OpCode is OpCode.StoreLocal or OpCode.CreateLocalReference &&
                    instruction.Operand == counter && other != index + 1)
                    writtenElsewhere = true;
            }
            if (!writtenElsewhere)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a loop's header starts by loading <paramref name="counter"/> and leaves the loop unless it is
    /// below an Int, before anything else could change it.
    /// </summary>
    private bool HeaderTestsBelow(CLoopFacts.Loop loop, int counter)
    {
        int entry = _function.EntryPoint;
        if (module.Instructions[loop.Header] is not { OpCode: OpCode.LoadLocal } first || first.Operand != counter ||
            typed.States[loop.Header - entry] is not { } headerState)
            return false;
        int depth = headerState.Stack.Count;
        for (int index = loop.Header + 1; index < Math.Min(loop.End, loop.Header + 12); index++)
        {
            Instruction instruction = module.Instructions[index];
            if (typed.States[index - entry] is not { } state || state.Stack.Count < depth + 1 ||
                (index > loop.Header + 1 && _labels.Contains(index)))
                return false;
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.Return or OpCode.StoreLocal
                or OpCode.CallFlet or OpCode.CallValue or OpCode.CallObjectMethod)
                return false;
            if (instruction.OpCode != OpCode.Less)
                continue;
            // The counter is the left operand: still the value the header loaded, at the depth it loaded it.
            return state.Stack.Count == depth + 2 &&
                CValueModel.TryGetCType(module, state.Stack[depth]) == "int64_t" &&
                CValueModel.TryGetCType(module, state.Stack[depth + 1]) == "int64_t" &&
                module.Instructions[index + 1] is { OpCode: OpCode.JumpIfFalse } exit && !loop.Contains(exit.Operand);
        }
        return false;
    }

    // ---------------------------------------------------------------------------------------------------
    // Items borrowed from a list that cannot change during the loop
    // ---------------------------------------------------------------------------------------------------

    private HashSet<int>? _itemLocals;

    /// <summary>
    /// A loop variable that holds the items of a list of references without counting them: the list holds
    /// each one for as long as the variable can be read. That holds when the variable is written only by the
    /// iteration, is not read after the loop, the list's local is not written in the loop, and nothing the
    /// loop does can change any list — no list operation of its own, and every function it calls takes only
    /// parameters whose types cannot reach a list. Counting each item in and out was most of the difference
    /// between the dispatch kernel and its hand-written C.
    /// </summary>
    private bool IsItemLocal(int local)
    {
        _itemLocals ??= ComputeItemLocals();
        return _itemLocals.Contains(local);
    }

    private HashSet<int> ComputeItemLocals()
    {
        HashSet<int> locals = [];
        if (objects is null)
            return locals;
        Dictionary<int, int> stores = [];
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.StoreLocal or OpCode.CreateLocalReference)
                stores[instruction.Operand] = stores.GetValueOrDefault(instruction.Operand) + 1;
        }

        for (int index = _function.EntryPoint + 3; index + 1 < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode != OpCode.GetIterationItem ||
                module.Instructions[index + 1] is not { OpCode: OpCode.StoreLocal } store || _labels.Contains(index + 1) ||
                module.Instructions[index - 3] is not { OpCode: OpCode.LoadLocal } listLoad)
                continue;
            int local = store.Operand;
            int list = listLoad.Operand;
            if (stores.GetValueOrDefault(local) != 1 || IsCapturedSlot(local) || IsCapturedSlot(list) ||
                local < typed.ParameterTypes.Length ||
                typed.States[index - _function.EntryPoint] is not { } state ||
                CValueModel.TryGetListElement(module, state.Stack[^3].DynamicTypeName) is not { HoldsReferences: true })
                continue;

            CLoopFacts.Loop? loop = _loops.Loops.Where(candidate => candidate.Contains(index))
                .OrderBy(candidate => candidate.End - candidate.Header).FirstOrDefault();
            if (loop is null || !IsListQuietLoop(loop, list))
                continue;
            // Not read once the loop is left: the list may change after it.
            bool readOutside = false;
            for (int other = _function.EntryPoint; other < typed.EndPoint; other++)
            {
                if (!loop.Contains(other) && module.Instructions[other] is { OpCode: OpCode.LoadLocal } read &&
                    read.Operand == local)
                    readOutside = true;
            }
            if (!readOutside)
                locals.Add(local);
        }
        return locals;
    }

    /// <summary>
    /// Whether an iteration's version check is provably dead: its list is a local the loop does not write, and
    /// the loop cannot change any list (see <see cref="IsListQuietLoop"/>), so the version it took is the
    /// version the list still has.
    /// </summary>
    private bool IsQuietIteration(int index, Instruction instruction)
    {
        if (objects is null)
            return false;
        int listAt = instruction.OpCode == OpCode.GetIterationCount ? index - 2 : index - 3;
        if (listAt < _function.EntryPoint || module.Instructions[listAt] is not { OpCode: OpCode.LoadLocal } listLoad ||
            IsCapturedSlot(listLoad.Operand))
            return false;
        for (int between = listAt + 1; between < index; between++)
        {
            if (module.Instructions[between].OpCode != OpCode.LoadLocal || _labels.Contains(between))
                return false;
        }
        CLoopFacts.Loop? loop = _loops.Loops.Where(candidate => candidate.Contains(index))
            .OrderBy(candidate => candidate.End - candidate.Header).FirstOrDefault();
        return loop is not null && IsListQuietLoop(loop, listLoad.Operand);
    }

    private bool IsListQuietLoop(CLoopFacts.Loop loop, int list)
    {
        for (int index = loop.Header; index <= loop.End; index++)
        {
            Instruction instruction = module.Instructions[index];
            switch (instruction.OpCode)
            {
                case OpCode.StoreLocal or OpCode.CreateLocalReference when instruction.Operand == list:
                    return false;
                case OpCode.CallNativeMethod or OpCode.SetIndex or OpCode.CreateIndexReference or OpCode.CallValue
                    or OpCode.CallExtern or OpCode.CallNative or OpCode.StoreUpvalue or OpCode.SetObjectField
                    or OpCode.InitializeObjectField:
                    return false;
                case OpCode.CallFlet when !CannotReachLists(instruction.Operand):
                    return false;
                case OpCode.CallObjectMethod:
                {
                    string name = module.Constants[instruction.Operand].AsString();
                    foreach (Bytecode.FletClass definition in module.Classes)
                    {
                        if (definition.FindMethod(name) is { FunctionId: >= 0 } method && !CannotReachLists(method.FunctionId))
                            return false;
                    }
                    break;
                }
            }
        }
        return true;
    }

    /// <summary>Whether a callee can only see values whose types cannot lead to a list.</summary>
    private bool CannotReachLists(int callee) =>
        calleeParameters(callee) is { } parameters && module.Functions[callee].Captures.Count == 0 &&
        parameters.All(parameter => !parameter.IsReference && !objects!.CanReachList(parameter.DynamicTypeName) &&
            parameter.DynamicTypeName != Runtime.FletTypeFacts.Any);
}
