using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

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
        CLoopFacts.Loop? loop = _loops.Loops.Where(candidate => candidate.Contains(index))
            .OrderBy(candidate => candidate.End - candidate.Header).FirstOrDefault();
        if (loop is null)
            return false;
        int listAt = instruction.OpCode == OpCode.GetIterationCount ? index - 2 : index - 3;
        // A Float sum's block of eight reads its items at `index + k`: the position is an Int sum, not one load.
        if (instruction.OpCode == OpCode.GetIterationItem && typed.States[index - _function.EntryPoint] is { } state &&
            Producer(loop, index, state.Stack.Count - 3) is { } produced)
            listAt = produced;
        if (listAt < _function.EntryPoint || module.Instructions[listAt] is not { OpCode: OpCode.LoadLocal } listLoad ||
            IsCapturedSlot(listLoad.Operand))
            return false;
        for (int between = listAt + 1; between < index; between++)
        {
            if (module.Instructions[between].OpCode is not (OpCode.LoadLocal or OpCode.LoadConstant or OpCode.Add) ||
                _labels.Contains(between))
                return false;
        }
        return IsListQuietLoop(loop, listLoad.Operand);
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

    /// <summary>
    /// Whether the GetIterationItem at <paramref name="index"/> reads the element its loop's header has just tested:
    /// <c>i &lt; count</c> by GetIterationCount on the same list, index and version variables, with nothing between the
    /// two but that comparison, its exit jump and the three loads — no jump lands in between, so no other path
    /// arrives. The version was checked then and nothing since could move it.
    /// </summary>
    private bool IsCheckedByLoopHeader(int index)
    {
        int count = index - 6;
        if (count - 3 < _function.EntryPoint)
            return false;
        for (int between = count + 1; between <= index; between++)
        {
            if (_labels.Contains(between))
                return false;
        }
        IReadOnlyList<Instruction> code = module.Instructions;
        return code[count].OpCode == OpCode.GetIterationCount &&
            code[count + 1].OpCode == OpCode.Less && code[count + 2].OpCode == OpCode.JumpIfFalse &&
            SameVariable(code[count - 2], code[index - 3]) &&   // the list
            SameVariable(code[count - 3], code[index - 2]) &&   // the index
            SameVariable(code[count - 1], code[index - 1]);     // the version
    }

    private static bool SameVariable(Instruction a, Instruction b) =>
        a.OpCode is OpCode.LoadLocal or OpCode.LoadGlobal && a.OpCode == b.OpCode && a.Operand == b.Operand;

    /// <summary>
    /// Whether the load at <paramref name="load"/> reads a local that is a loop counter from 0: every store into it in
    /// this function is the constant 0, or itself plus a positive constant — the hidden index of a <c>for</c>, which a
    /// Float sum's blocks step by eight. The checked addition fails rather than wrap, so such a local is never negative
    /// where it was tested below a count, and `(uint64_t)i &lt; count` adds nothing to `i &lt; count`.
    /// </summary>
    private bool IsLoopCounterRead(int load)
    {
        Instruction read = module.Instructions[load];
        if (read.OpCode != OpCode.LoadLocal || read.Operand < typed.ParameterTypes.Length ||
            _function.CapturedLocals.Contains(read.Operand))
            return false;
        int local = read.Operand;
        IReadOnlyList<Instruction> code = module.Instructions;
        for (int at = _function.EntryPoint; at < typed.EndPoint; at++)
        {
            Instruction instruction = code[at];
            if (instruction.OpCode == OpCode.CreateLocalReference && instruction.Operand == local)
                return false;
            if (instruction.OpCode != OpCode.StoreLocal || instruction.Operand != local)
                continue;
            bool zero = at >= 1 && code[at - 1] is { OpCode: OpCode.LoadConstant } constant &&
                module.Constants[constant.Operand] is { Kind: FletValueKind.Integer } value && value.AsInteger() == 0;
            bool increment = at >= 3 && code[at - 1].OpCode == OpCode.Add &&
                code[at - 2] is { OpCode: OpCode.LoadConstant } one &&
                module.Constants[one.Operand] is { Kind: FletValueKind.Integer } step && step.AsInteger() >= 1 &&
                code[at - 3] is { OpCode: OpCode.LoadLocal } self && self.Operand == local;
            if (!zero && !increment)
                return false;
        }
        return true;
    }
}
