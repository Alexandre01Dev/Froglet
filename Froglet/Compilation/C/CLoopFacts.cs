using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// What the C backend can prove about each loop of a function before emitting it: which lists keep the same
/// value on every iteration, and whether anything in the loop can change a list's length or watch its
/// version.
/// </summary>
/// <remarks>
/// <para>
/// Measured before a line of this was written, by applying each transformation by hand to the emitted C of
/// the particles kernel (best of 15 runs, 300 000 element updates). With the list lent rather than retained
/// it ran in 0.16 ms against 0.10 ms for the hand-written struct array, and the bounds checks were worth
/// nothing at all. The rest was memory: every element written bumped the list's version, a load and a store
/// through the list from one iteration to the next, and every turn re-read the length, because a store into
/// the element array may alias the header as far as C knows. Reading the length once and bumping the
/// version once, when the loop is left, brought it to 0.10–0.12 ms: the hand-written C.
/// </para>
/// <para>
/// Both are legal only where nothing in the loop could tell the difference. A <em>calm</em> loop calls
/// nothing, iterates nothing and changes no list's structure, so no list's length can change inside it and no
/// iteration can observe a version until the loop is left. A list is <em>steady</em> in a loop when the loop
/// reads it from a local that it never writes or gives away, so it is the same list on every iteration and
/// that local still holds it wherever the loop is left from.
/// </para>
/// <para>
/// Loops are found from their back edges: an unconditional jump to an earlier instruction. A header with a
/// conditional back edge is left alone, because leaving that loop is a fall-through rather than a jump, and
/// the code that settles a loop's deferred effects is placed on the jumps that leave it.
/// </para>
/// </remarks>
internal sealed class CLoopFacts
{
    internal sealed class Loop(int header, int end)
    {
        /// <summary>The first instruction of the loop: the label its back edge jumps to.</summary>
        internal int Header { get; } = header;

        /// <summary>The last back edge.</summary>
        internal int End { get; } = end;

        /// <summary>Nothing in the loop calls, iterates or changes a list's structure.</summary>
        internal bool Calm { get; set; }

        /// <summary>
        /// Calm but for iterating collections: nothing else calls or changes a list's structure, so the count of a
        /// list it iterates and does not write cannot change while it runs.
        /// </summary>
        internal bool CalmButIterations { get; set; }

        /// <summary>The loop is entered only by falling into its header, so code can run once before it.</summary>
        internal bool HasPreheader { get; set; }

        /// <summary>List locals the loop reads and never writes or gives away.</summary>
        internal HashSet<int> SteadyLists { get; } = [];

        /// <summary>
        /// Steady lists the loop writes elements of: their version is bumped once, when it is left. In a calm loop,
        /// or in one whose only other effect is iterating collections that cannot be these lists — another kind, or
        /// lists of another element layout, which are never the same list — so no iteration in it watches them.
        /// </summary>
        internal HashSet<int> FoldedTouches { get; } = [];

        /// <summary>
        /// Steady lists whose length is read once, before a calm loop with a preheader: by its length reads,
        /// and by the bounds checks of its element reads and writes, which then compare against a register
        /// instead of reloading the header through memory the element stores may alias.
        /// </summary>
        internal HashSet<int> HoistedCounts { get; } = [];

        /// <summary>Length reads of a steady list, by instruction, answered from a hoisted count.</summary>
        internal Dictionary<int, int> LengthReads { get; } = [];

        /// <summary>
        /// The one list an <em>append loop</em> adds to: a loop with a preheader and no loop inside it, whose only
        /// use of any list is <c>add</c> on this steady local. Its count, capacity and element pointer live in
        /// registers for the length of the loop and are written back on every way out.
        /// </summary>
        internal int? AppendTarget { get; set; }

        internal bool Contains(int index) => index >= Header && index <= End;
    }

    private readonly List<Loop> _loops;

    private CLoopFacts(List<Loop> loops) => _loops = loops;

    internal IReadOnlyList<Loop> Loops => _loops;

    /// <summary>The innermost calm loop containing <paramref name="index"/>, if any.</summary>
    internal Loop? InnermostCalm(int index)
    {
        Loop? best = null;
        foreach (Loop loop in _loops)
        {
            if (loop.Calm && loop.Contains(index) && (best is null || loop.End - loop.Header < best.End - best.Header))
                best = loop;
        }
        return best;
    }

    /// <summary>The innermost loop containing <paramref name="index"/> that folds the touches of <paramref name="local"/>.</summary>
    internal Loop? InnermostFolding(int index, int local)
    {
        Loop? best = null;
        foreach (Loop loop in _loops)
        {
            if (loop.FoldedTouches.Contains(local) && loop.Contains(index) &&
                (best is null || loop.End - loop.Header < best.End - best.Header))
                best = loop;
        }
        return best;
    }

    /// <summary>The loops a jump from <paramref name="index"/> to <paramref name="target"/> leaves.</summary>
    internal IEnumerable<Loop> LeftBy(int index, int target) =>
        _loops.Where(loop => loop.Contains(index) && !loop.Contains(target));

    /// <summary>The append loop containing <paramref name="index"/>, if any.</summary>
    internal Loop? AppendLoopAt(int index) =>
        _loops.FirstOrDefault(loop => loop.AppendTarget is not null && loop.Contains(index));

    /// <summary>The local whose hoisted count answers the length read at <paramref name="index"/>.</summary>
    internal int? LengthReadLocal(int index)
    {
        foreach (Loop loop in _loops)
        {
            if (loop.LengthReads.TryGetValue(index, out int local))
                return local;
        }
        return null;
    }

    /// <summary>
    /// The loop holding <paramref name="local"/>'s count in a variable at <paramref name="index"/>: the one
    /// enclosing loop that hoisted it, if any. Within that loop the count cannot change, because it is calm.
    /// </summary>
    internal Loop? CountHolder(int index, int local) =>
        _loops.FirstOrDefault(loop => loop.Contains(index) && loop.HoistedCounts.Contains(local));

    internal static CLoopFacts Compute(
        BytecodeModule module, TypedFunction typed, CLocalLiveness liveness, Func<int, bool> isListLocal)
    {
        int entry = typed.Function.EntryPoint;
        int end = typed.EndPoint;

        Dictionary<int, List<int>> jumpsTo = [];
        Dictionary<int, int> latches = [];
        HashSet<int> conditionalBackEdges = [];
        for (int index = entry; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse))
                continue;
            int target = instruction.Operand;
            if (!jumpsTo.TryGetValue(target, out List<int>? sources))
                jumpsTo[target] = sources = [];
            sources.Add(index);
            if (target > index)
                continue;
            if (instruction.OpCode == OpCode.Jump)
                latches[target] = Math.Max(latches.GetValueOrDefault(target, index), index);
            else
                conditionalBackEdges.Add(target);
        }

        List<Loop> loops = [];
        foreach ((int header, int latch) in latches)
        {
            if (conditionalBackEdges.Contains(header) || header <= entry)
                continue;
            Loop loop = new(header, latch);
            Analyse(module, typed, liveness, isListLocal, loop, jumpsTo);
            loops.Add(loop);
        }

        // An append loop keeps its list's header in registers, which two nested loops would both try to do.
        foreach (Loop outer in loops)
        {
            if (outer.AppendTarget is not null &&
                loops.Any(inner => inner != outer && outer.Contains(inner.Header) && outer.Contains(inner.End)))
            {
                outer.AppendTarget = null;
            }
        }

        // A count needed inside nested calm loops is read before the outermost one that allows it: once for the
        // whole nest rather than once per turn of the outer loop, and held by exactly one loop.
        foreach (Loop inner in loops)
        {
            foreach (int local in inner.HoistedCounts.ToList())
            {
                if (loops.Any(outer => outer != inner && outer.HoistedCounts.Contains(local) &&
                                       outer.Header <= inner.Header && outer.End >= inner.End))
                {
                    inner.HoistedCounts.Remove(local);
                }
            }
        }

        return new CLoopFacts(loops);
    }

    private static void Analyse(BytecodeModule module, TypedFunction typed, CLocalLiveness liveness,
        Func<int, bool> isListLocal, Loop loop, Dictionary<int, List<int>> jumpsTo)
    {
        int entry = typed.Function.EntryPoint;
        Instruction before = module.Instructions[loop.Header - 1];
        loop.HasPreheader =
            before.OpCode is not (OpCode.Jump or OpCode.Return or OpCode.Halt or OpCode.Throw) &&
            jumpsTo[loop.Header].All(loop.Contains);

        bool calm = true;
        // Calm but for iterations, whose collections' layouts are collected: none of them can be a list of another
        // layout, so a write to one of those cannot be watched by them.
        bool calmButIterations = true;
        HashSet<string> iteratedLayouts = new(StringComparer.Ordinal);
        bool appendOnly = true;
        List<(int Index, int Depth)> appends = [];
        HashSet<int> written = [];
        HashSet<int> loadedLists = [];
        List<(int Index, int Depth)> elementWrites = [];
        List<(int Index, int Depth)> lengthReads = [];
        List<(int Index, int Depth)> elementReads = [];
        for (int index = loop.Header; index <= loop.End; index++)
        {
            if (typed.States[index - entry] is not { } state)
                continue;
            Instruction instruction = module.Instructions[index];
            int depth = state.Stack.Count;
            switch (instruction.OpCode)
            {
                case OpCode.LoadLocal:
                    // A last read hands the value over: the local is not holding it once the loop is left.
                    if (!liveness.IsLiveOut(index, instruction.Operand))
                        written.Add(instruction.Operand);
                    if (isListLocal(instruction.Operand))
                        loadedLists.Add(instruction.Operand);
                    break;

                case OpCode.StoreLocal:
                    written.Add(instruction.Operand);
                    break;

                case OpCode.CreateIndexReference:
                    elementWrites.Add((index, depth - 2));
                    appendOnly = false;
                    break;

                case OpCode.GetIndex:
                    elementReads.Add((index, depth - 2));
                    appendOnly = false;
                    break;

                case OpCode.SetIndex:
                    elementWrites.Add((index, depth - 3));
                    appendOnly = false;
                    break;

                case OpCode.GetIterationVersion or OpCode.GetIterationCount or OpCode.GetIterationItem
                    or OpCode.GetIterationValue:
                {
                    calm = false;
                    appendOnly = false;
                    int collection = depth - (instruction.OpCode switch
                    {
                        OpCode.GetIterationVersion => 1,
                        OpCode.GetIterationCount => 2,
                        _ => 3
                    });
                    string? iterated = collection >= 0 ? state.Stack[collection].DynamicTypeName : null;
                    if (iterated is null)
                        calmButIterations = false;
                    else if (FletTypeFacts.TryGetListElementType(iterated, out _))
                    {
                        if (CValueModel.TryGetListElement(module, iterated) is { } layout)
                            iteratedLayouts.Add(layout.DefinitionName);
                        else
                            calmButIterations = false;
                    }
                    else if (iterated is FletTypeFacts.List or FletTypeFacts.Any)
                        calmButIterations = false;
                    break;
                }

                case OpCode.CallNativeMethod:
                    calm = false;
                    calmButIterations = false;
                    if (module.Constants[instruction.Operand] is { Kind: FletValueKind.String } method &&
                        method.AsString() == "add" && instruction.Operand2 == 1)
                    {
                        appends.Add((index, depth - 2));
                    }
                    else
                    {
                        appendOnly = false;
                    }
                    break;

                case OpCode.GetNativeProperty:
                    appendOnly = false;
                    if (module.Constants[instruction.Operand] is { Kind: FletValueKind.String } name &&
                        name.AsString() == "length")
                    {
                        lengthReads.Add((index, depth - 1));
                    }
                    else
                    {
                        calm = false;
                        calmButIterations = false;
                    }
                    break;

                // Reads, arithmetic, records, element reads and writes, and new lists: none of them can
                // change the length of a list that already exists, and none reads a version.
                case OpCode.LoadConstant or OpCode.CheckType or OpCode.CastType or OpCode.TypeIs or OpCode.CopyValue
                    or OpCode.Duplicate or OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide
                    or OpCode.Remainder or OpCode.Negate or OpCode.Not or OpCode.Equal or OpCode.NotEqual
                    or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual
                    or OpCode.ToBoolean or OpCode.Jump or OpCode.JumpIfFalse or OpCode.Pop or OpCode.Return
                    or OpCode.CreateList or OpCode.MakeRecord
                    or OpCode.CopyRecord or OpCode.GetRecordField or OpCode.UpdateRecordField:
                    break;

                case OpCode.LoadReference or OpCode.StoreReference or OpCode.StoreReferenceDiscard:
                    appendOnly = false;
                    // native-objects: a store through a ref to a local can rewrite a list's local with no
                    // StoreLocal in the loop, so such a loop's lists are not steady.
                    if (instruction.OpCode != OpCode.LoadReference && depth >= 2 && state.Stack[depth - 2].IsManagedReference)
                    {
                        calm = false;
                        calmButIterations = false;
                    }
                    break;

                default:
                    calm = false;
                    calmButIterations = false;
                    appendOnly = false;
                    break;
            }
        }

        loop.Calm = calm;
        loop.CalmButIterations = calmButIterations;
        foreach (int local in loadedLists)
        {
            if (!written.Contains(local))
                loop.SteadyLists.Add(local);
        }

        // Every add must be on the same steady local, and no other list may even be loaded: another local
        // could hold the same list and see its header out of date.
        if (appendOnly && loop.HasPreheader && appends.Count > 0 && loadedLists.Count == 1 &&
            loop.SteadyLists.Count == 1)
        {
            int target = loop.SteadyLists.Single();
            if (appends.All(site => ProducerLocal(module, typed, loop, site.Index, site.Depth, jumpsTo) == target))
                loop.AppendTarget = target;
        }
        if (calm || calmButIterations)
        {
            foreach ((int index, int depth) in elementWrites)
            {
                if (ProducerLocal(module, typed, loop, index, depth, jumpsTo) is not { } local ||
                    !loop.SteadyLists.Contains(local))
                    continue;
                // Not calm: only a list no iteration of the loop can be is folded.
                if (!calm && (typed.States[index - entry] is not { } writeState ||
                        CValueModel.TryGetListElement(module, writeState.Stack[depth].DynamicTypeName) is not { } layout ||
                        iteratedLayouts.Contains(layout.DefinitionName)))
                    continue;
                loop.FoldedTouches.Add(local);
            }
        }
        if (!calm)
            return;
        if (!loop.HasPreheader)
            return;
        foreach ((int index, int depth) in lengthReads)
        {
            if (ProducerLocal(module, typed, loop, index, depth, jumpsTo) is { } local && loop.SteadyLists.Contains(local))
            {
                loop.HoistedCounts.Add(local);
                loop.LengthReads[index] = local;
            }
        }
        foreach ((int index, int depth) in elementReads.Concat(elementWrites))
        {
            if (ProducerLocal(module, typed, loop, index, depth, jumpsTo) is { } local && loop.SteadyLists.Contains(local))
                loop.HoistedCounts.Add(local);
        }
    }

    /// <summary>
    /// The local whose load put the value at stack <paramref name="depth"/> as seen by the instruction at
    /// <paramref name="index"/>, when that is known without following a jump: the nearest earlier instruction
    /// that pushed that slot, provided no label lies in between.
    /// </summary>
    private static int? ProducerLocal(BytecodeModule module, TypedFunction typed, Loop loop, int index, int depth,
        Dictionary<int, List<int>> jumpsTo)
    {
        int entry = typed.Function.EntryPoint;
        for (int candidate = index - 1; candidate >= loop.Header; candidate--)
        {
            if (typed.States[candidate - entry] is not { } before ||
                typed.States[candidate + 1 - entry] is not { } after)
                return null;
            if (jumpsTo.ContainsKey(candidate + 1))
                return null;
            int depthBefore = before.Stack.Count;
            if (depthBefore > depth)
                continue;
            if (depthBefore == depth && after.Stack.Count == depth + 1 &&
                module.Instructions[candidate] is { OpCode: OpCode.LoadLocal } load)
            {
                return load.Operand;
            }
            return null;
        }
        return null;
    }
}
