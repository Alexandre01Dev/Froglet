using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// native-objects: which objects, closures and capture cells never outlive the frame that makes them, and so
/// can live in that frame's C locals instead of the cell pool.
/// </summary>
/// <remarks>
/// <para>
/// The hand-written C for the object and closure kernels keeps every object and environment on the stack,
/// because none escapes; clang then holds their fields in registers. The same is legal here exactly when the
/// value cannot be reached after its frame returns: it is never returned, stored in a field, a list, a record or
/// a cell, captured by a closure that escapes, or passed where any of that happens. That last part is
/// interprocedural, so each function gets a summary — which of its parameters can escape, and which it can
/// return — computed to a fixed point over the unit, starting from "nothing escapes" and only ever growing.
/// </para>
/// <para>
/// A frame-local cell is declared in the frame and given a count that cannot reach zero, so the ordinary
/// retain and release code is correct on it unchanged and clang folds it away. One instance per allocation site
/// is live at a time — the site is refused otherwise — which is what lets a loop reuse the same storage: by the
/// time the site runs again, nothing still reads the previous instance.
/// </para>
/// </remarks>
internal sealed partial class CObjectModel
{
    private readonly Dictionary<int, bool[]> _parameterEscapes = [];
    private readonly Dictionary<int, HashSet<int>> _resultParameters = [];

    /// <summary>Functions that can return something other than one of their parameters.</summary>
    private readonly HashSet<int> _returnsOther = [];

    /// <summary>
    /// For each function, the functions whose analysis read its summary (<see cref="ReadSummary"/>): the ones to
    /// analyse again when that summary grows.
    /// </summary>
    private readonly Dictionary<int, HashSet<int>> _summaryReaders = [];
    private readonly Dictionary<int, HashSet<int>> _frameSites = [];
    private readonly Dictionary<int, HashSet<int>> _frameCells = [];

    /// <summary>Whether the object or closure a site in a function makes lives in the frame.</summary>
    internal bool IsFrameSite(int functionId, int instruction) =>
        _frameSites.TryGetValue(functionId, out HashSet<int>? sites) && sites.Contains(instruction);

    /// <summary>Whether a captured variable's cell lives in the frame.</summary>
    internal bool IsFrameCell(int functionId, int slot) =>
        _frameCells.TryGetValue(functionId, out HashSet<int>? cells) && cells.Contains(slot);

    private void ComputeEscapes(FletLoweredModule lowered)
    {
        foreach ((int functionId, TypedFunction typed) in _functions)
        {
            _parameterEscapes[functionId] = new bool[typed.ParameterTypes.Length];
            _resultParameters[functionId] = [];
        }

        // Summaries to a fixed point: each analysis can only add escapes and results. Every function is analysed
        // once, then again only when the summary of a function it calls has grown since: the analysis is monotone,
        // so this reaches the fixed point that analysing every function until none changes reaches, with a third of
        // the analyses on a program of plain calls. Each function's last flow was computed from the summaries as
        // they finally stand, which is what DecideFrameStorage reads.
        Dictionary<int, FunctionFlow> flows = [];
        SortedSet<int> pending = [.. _functions.Keys];
        while (pending.Count > 0)
        {
            int functionId = pending.Min;
            pending.Remove(functionId);
            TypedFunction typed = _functions[functionId];
            FunctionFlow flow = Analyse(functionId, typed);
            flows[functionId] = flow;
            bool changed = false;
            bool[] escapes = _parameterEscapes[functionId];
            for (int parameter = 0; parameter < escapes.Length; parameter++)
            {
                if (!escapes[parameter] && flow.Escaped.Contains(ParameterSite(parameter)))
                {
                    escapes[parameter] = true;
                    changed = true;
                }
            }
            foreach (int site in flow.Returned)
            {
                if (site == Unknown)
                {
                    if (_returnsOther.Add(functionId))
                        changed = true;
                    continue;
                }
                if (site < 0 && _resultParameters[functionId].Add(-site - 1))
                    changed = true;
            }
            if (changed && _summaryReaders.TryGetValue(functionId, out HashSet<int>? readers))
                pending.UnionWith(readers);
        }

        foreach ((int functionId, FunctionFlow flow) in flows)
            DecideFrameStorage(functionId, _functions[functionId], flow);
    }

    private static int ParameterSite(int parameter) => -parameter - 1;

    /// <summary>
    /// Notes that <paramref name="reader"/>'s analysis reads <paramref name="callee"/>'s summary. Every read of
    /// <see cref="_parameterEscapes"/>, <see cref="_resultParameters"/> or <see cref="_returnsOther"/> during an
    /// analysis goes after this call: a read not noted would leave a stale flow behind.
    /// </summary>
    private void ReadSummary(int callee, int reader)
    {
        if (!_summaryReaders.TryGetValue(callee, out HashSet<int>? readers))
            _summaryReaders[callee] = readers = [];
        readers.Add(reader);
    }

    /// <summary>Whether a function never writes a parameter: no store, no ref, no capture.</summary>
    internal bool IsLentParameterOf(int functionId, int parameter)
    {
        if (!_functions.TryGetValue(functionId, out TypedFunction? typed) || parameter >= typed.ParameterTypes.Length ||
            typed.Function.CapturedLocals.Contains(parameter))
            return false;
        for (int index = typed.Function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = _module.Instructions[index];
            if (instruction.OpCode is OpCode.StoreLocal or OpCode.CreateLocalReference && instruction.Operand == parameter)
                return false;
        }
        return true;
    }

    /// <summary>A value the analysis does not follow — a field read, a call's result, a constant.</summary>
    private const int Unknown = int.MinValue;

    private static HashSet<int> UnknownValue() => [Unknown];

    /// <summary>Locals that only ever hold frame objects or closures — or null — and so need no counting.</summary>
    internal bool IsFrameLocal(int functionId, int local) =>
        _frameLocals.TryGetValue(functionId, out HashSet<int>? locals) && locals.Contains(local);

    private readonly Dictionary<int, HashSet<int>> _frameLocals = [];

    /// <summary>What the abstract run of one function found.</summary>
    private sealed class FunctionFlow
    {
        internal HashSet<int> Escaped { get; } = [];
        internal HashSet<int> Returned { get; } = [];
        /// <summary>The allocation sites each local may hold, before each instruction.</summary>
        internal Dictionary<int, HashSet<int>[]> LocalsBefore { get; } = [];
        internal Dictionary<int, List<HashSet<int>>> StackBefore { get; } = [];
    }

    private FunctionFlow Analyse(int functionId, TypedFunction typed)
    {
        FletFunction function = typed.Function;
        FunctionFlow flow = new();
        int locals = function.LocalCount;
        HashSet<int>[] entryLocals = new HashSet<int>[locals];
        for (int local = 0; local < locals; local++)
            entryLocals[local] = local < function.ParameterCount && !function.CapturedLocals.Contains(local)
                ? [ParameterSite(local)]
                : [];
        // A captured parameter goes into its cell on entry, which is a store into a cell: it escapes.
        foreach (int slot in function.CapturedLocals)
        {
            if (slot < function.ParameterCount)
                flow.Escaped.Add(ParameterSite(slot));
        }

        // In the order of the instructions, each once while it waits: a loop's body is visited again once its
        // whole state grew, not once per edge that reached it.
        SortedSet<int> pending = [function.EntryPoint];
        flow.LocalsBefore[function.EntryPoint] = entryLocals;
        flow.StackBefore[function.EntryPoint] = [];
        while (pending.Count > 0)
        {
            int index = pending.Min;
            pending.Remove(index);
            if (index >= typed.EndPoint || typed.States[index - function.EntryPoint] is null)
                continue;
            // The sets are shared with the instruction's own state, not copied: Transfer replaces a set it changes
            // rather than changing it, and Merge replaces a set it grows (see Merge).
            HashSet<int>[] state = [.. flow.LocalsBefore[index]];
            List<HashSet<int>> stack = [.. flow.StackBefore[index]];
            Instruction instruction = _module.Instructions[index];
            int nextDepth = index + 1 < typed.EndPoint && typed.States[index + 1 - function.EntryPoint] is { } after
                ? after.Stack.Count
                : -1;
            Transfer(functionId, typed, index, instruction, state, stack, nextDepth, flow);

            foreach (int successor in Successors(index, instruction, typed))
            {
                if (successor >= typed.EndPoint || typed.States[successor - function.EntryPoint] is null)
                    continue;
                if (Merge(flow, successor, state, stack))
                    pending.Add(successor);
            }
        }
        return flow;
    }

    private static IEnumerable<int> Successors(int index, Instruction instruction, TypedFunction typed)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Jump:
                yield return instruction.Operand;
                yield break;
            case OpCode.JumpIfFalse:
                yield return instruction.Operand;
                yield return index + 1;
                yield break;
            case OpCode.Return or OpCode.Halt or OpCode.Throw:
                yield break;
            default:
                if (index + 1 < typed.EndPoint)
                    yield return index + 1;
                yield break;
        }
    }

    private static bool Merge(FunctionFlow flow, int target, HashSet<int>[] locals, List<HashSet<int>> stack)
    {
        // No set is ever changed once a state holds it: Transfer replaces a set rather than changing it, and a merge
        // that grows a set replaces it with a grown copy. States therefore share their sets, and a first visit copies
        // only the arrays. Copying every local's set at every instruction's first visit was most of the analysis's
        // time on a large function (Tadpole's layout: 2 s of the 9 its 3 405 functions took).
        if (!flow.LocalsBefore.TryGetValue(target, out HashSet<int>[]? existing))
        {
            flow.LocalsBefore[target] = [.. locals];
            flow.StackBefore[target] = [.. stack];
            return true;
        }
        bool changed = false;
        for (int local = 0; local < existing.Length; local++)
        {
            if (!ReferenceEquals(existing[local], locals[local]) && !existing[local].IsSupersetOf(locals[local]))
            {
                existing[local] = [.. existing[local], .. locals[local]];
                changed = true;
            }
        }
        List<HashSet<int>> existingStack = flow.StackBefore[target];
        for (int depth = 0; depth < Math.Min(existingStack.Count, stack.Count); depth++)
        {
            if (!ReferenceEquals(existingStack[depth], stack[depth]) && !existingStack[depth].IsSupersetOf(stack[depth]))
            {
                existingStack[depth] = [.. existingStack[depth], .. stack[depth]];
                changed = true;
            }
        }
        return changed;
    }

    private void Transfer(int functionId, TypedFunction typed, int index, Instruction instruction,
        HashSet<int>[] locals, List<HashSet<int>> stack, int nextDepth, FunctionFlow flow)
    {
        FletFunction function = typed.Function;
        HashSet<int> Pop()
        {
            if (stack.Count == 0)
                return UnknownValue();
            HashSet<int> top = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            return top;
        }
        void Escape(HashSet<int> sites)
        {
            foreach (int site in sites)
            {
                if (site != Unknown)
                    flow.Escaped.Add(site);
            }
        }
        void Push(HashSet<int> sites) => stack.Add(sites);
        void PushUnknownTo(int depth)
        {
            while (depth >= 0 && stack.Count < depth)
                stack.Add(UnknownValue());
        }

        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant or OpCode.LoadGlobal or OpCode.LoadUpvalue or OpCode.CreateUpvalueReference
                or OpCode.CreateGlobalReference:
                Push(UnknownValue());
                break;
            case OpCode.LoadLocal:
                Push(function.CapturedLocals.Contains(instruction.Operand)
                    ? UnknownValue()
                    : new HashSet<int>(locals[instruction.Operand]));
                break;
            case OpCode.StoreLocal:
            {
                HashSet<int> value = Pop();
                if (function.CapturedLocals.Contains(instruction.Operand))
                    Escape(value);
                else
                    locals[instruction.Operand] = value;
                break;
            }
            case OpCode.CreateLocalReference:
                // The callee can read the local through the ref and keep what it finds.
                if (!function.CapturedLocals.Contains(instruction.Operand))
                {
                    Escape(locals[instruction.Operand]);
                    // A new set: the old one may be the instruction's own state (Analyse).
                    locals[instruction.Operand] = new HashSet<int>(locals[instruction.Operand]) { Unknown };
                }
                Push(UnknownValue());
                break;
            case OpCode.Pop:
                Pop();
                break;
            case OpCode.Duplicate:
                Push(stack.Count > 0 ? new HashSet<int>(stack[^1]) : UnknownValue());
                break;
            case OpCode.CheckType or OpCode.CastType or OpCode.CopyValue or OpCode.FreshLocalCell or OpCode.Jump:
                break;
            case OpCode.TypeIs or OpCode.Negate or OpCode.Not or OpCode.ToBoolean or OpCode.GetObjectField
                or OpCode.CreateObjectFieldReference or OpCode.LoadReference or OpCode.GetRecordField
                or OpCode.GetNativeProperty:
                Pop();
                Push(UnknownValue());
                break;
            case OpCode.JumpIfFalse:
                Pop();
                break;
            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder
                or OpCode.Equal or OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater
                or OpCode.GreaterOrEqual or OpCode.GetIndex:
                Pop();
                Pop();
                Push(UnknownValue());
                break;
            case OpCode.Return:
            {
                HashSet<int> value = Pop();
                foreach (int site in value)
                {
                    // A value made here and returned is new to the caller: unknown there, and escaped here.
                    if (site >= 0)
                        flow.Escaped.Add(site);
                    flow.Returned.Add(site >= 0 ? Unknown : site);
                }
                break;
            }
            case OpCode.CreateObject or OpCode.MakeClosure:
                Push([index]);
                break;
            case OpCode.SetObjectField or OpCode.InitializeObjectField:
            {
                HashSet<int> value = Pop();
                Escape(value);
                Pop();
                Push(value);
                break;
            }
            case OpCode.StoreReference or OpCode.StoreReferenceDiscard:
            {
                HashSet<int> value = Pop();
                Escape(value);
                Pop();
                if (instruction.OpCode == OpCode.StoreReference)
                    Push(value);
                break;
            }
            case OpCode.StoreUpvalue:
                Escape(Pop());
                break;
            case OpCode.CallFlet:
            {
                int count = instruction.Operand2;
                List<HashSet<int>> arguments = [];
                for (int argument = 0; argument < count; argument++)
                    arguments.Insert(0, Pop());
                ReadSummary(instruction.Operand, functionId);
                HashSet<int> result = !_parameterEscapes.ContainsKey(instruction.Operand) ||
                    _returnsOther.Contains(instruction.Operand)
                        ? UnknownValue()
                        : [];
                if (_parameterEscapes.TryGetValue(instruction.Operand, out bool[]? escapes))
                {
                    for (int argument = 0; argument < arguments.Count; argument++)
                    {
                        if (argument >= escapes.Length || escapes[argument])
                            Escape(arguments[argument]);
                    }
                    foreach (int parameter in _resultParameters[instruction.Operand])
                    {
                        if (parameter < arguments.Count)
                            result.UnionWith(arguments[parameter]);
                    }
                }
                else
                {
                    foreach (HashSet<int> argument in arguments)
                        Escape(argument);
                }
                if (nextDepth > stack.Count)
                    Push(result);
                break;
            }
            case OpCode.CallObjectMethod:
            {
                int count = instruction.Operand2 + 1;
                List<HashSet<int>> arguments = [];
                for (int argument = 0; argument < count; argument++)
                    arguments.Insert(0, Pop());
                IReadOnlyList<int> targets = MethodTargets(typed, index, instruction);
                foreach (int target in targets)
                    ReadSummary(target, functionId);
                HashSet<int> result = targets.Count == 0 || targets.Any(target =>
                    !_parameterEscapes.ContainsKey(target) || _returnsOther.Contains(target))
                        ? UnknownValue()
                        : [];
                if (targets.Count == 0)
                {
                    foreach (HashSet<int> argument in arguments)
                        Escape(argument);
                }
                foreach (int target in targets)
                {
                    if (!_parameterEscapes.TryGetValue(target, out bool[]? escapes))
                    {
                        foreach (HashSet<int> argument in arguments)
                            Escape(argument);
                        continue;
                    }
                    for (int argument = 0; argument < arguments.Count; argument++)
                    {
                        if (argument >= escapes.Length || escapes[argument])
                            Escape(arguments[argument]);
                    }
                    foreach (int parameter in _resultParameters[target])
                    {
                        if (parameter < arguments.Count)
                            result.UnionWith(arguments[parameter]);
                    }
                }
                if (nextDepth > stack.Count)
                    Push(result);
                break;
            }
            case OpCode.CallValue:
            {
                int count = instruction.Operand2;
                for (int argument = 0; argument < count; argument++)
                    Escape(Pop());
                // The target is only called: its body gets its cells, never the closure.
                Pop();
                if (nextDepth > stack.Count)
                    Push(UnknownValue());
                break;
            }
            default:
                // Anything else may keep what it is given: every value on the stack escapes, and the stack is
                // whatever depth the lowering says, of values this analysis does not follow.
                foreach (HashSet<int> value in stack)
                    Escape(value);
                stack.Clear();
                PushUnknownTo(nextDepth);
                break;
        }
    }

    /// <summary>The methods a CallObjectMethod can run, as the emitter resolves them.</summary>
    private List<int> MethodTargets(TypedFunction typed, int index, Instruction instruction)
    {
        string name = _module.Constants[instruction.Operand].AsString();
        int receiverDepth = (typed.States[index - typed.Function.EntryPoint]?.Stack.Count ?? 0) - instruction.Operand2 - 1;
        FlowState? state = typed.States[index - typed.Function.EntryPoint];
        string? receiverType = state is not null && receiverDepth >= 0 && receiverDepth < state.Stack.Count
            ? state.Stack[receiverDepth].DynamicTypeName
            : null;
        FletClass? staticClass = TryResolveClass(_module, receiverType);
        IEnumerable<FletClass> candidates = staticClass is { IsStruct: true }
            ? [staticClass]
            : staticClass is not null
                ? ConcreteClassesOf(staticClass)
                : _module.Classes.Where(definition => !definition.IsInterface && !definition.IsAbstract);
        HashSet<int> targets = [];
        foreach (FletClass candidate in candidates)
        {
            if (candidate.FindMethod(name) is { FunctionId: >= 0, IsAbstract: false } method)
                targets.Add(method.FunctionId);
        }
        return targets.ToList();
    }

    /// <summary>
    /// Which sites and cells of a function get frame storage: non-escaping, one instance live at a time, and —
    /// for an object — no counted field, since a frame cell is never freed and so never releases its fields; a
    /// closure only over frame cells, a frame cell only under frame closures.
    /// </summary>
    private void DecideFrameStorage(int functionId, TypedFunction typed, FunctionFlow flow)
    {
        FletFunction function = typed.Function;
        CLocalLiveness liveness = CLocalLiveness.Compute(_module, typed);
        HashSet<int> sites = [];
        for (int index = function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = _module.Instructions[index];
            if (instruction.OpCode is not (OpCode.CreateObject or OpCode.MakeClosure) || flow.Escaped.Contains(index) ||
                !flow.LocalsBefore.TryGetValue(index, out HashSet<int>[]? before))
                continue;
            if (instruction.OpCode == OpCode.CreateObject &&
                ((uint)instruction.Operand >= (uint)_module.Classes.Count || _module.Classes[instruction.Operand].IsStruct ||
                 _module.Classes[instruction.Operand].Fields.Any(field => TryGetClassFieldCType(_module, field) != "int64_t" &&
                     TryGetClassFieldCType(_module, field) != "double" && TryGetClassFieldCType(_module, field) != "bool")))
                continue;
            // The previous instance of this site must be dead when the site runs again: not in a live local,
            // not on the stack.
            bool previousLive = false;
            for (int local = 0; local < before.Length; local++)
            {
                if (before[local].Contains(index) && liveness.IsLiveIn(index, local))
                    previousLive = true;
            }
            if (flow.StackBefore[index].Any(set => set.Contains(index)))
                previousLive = true;
            if (!previousLive)
                sites.Add(index);
        }

        // Closures and cells decide each other: drop whichever side breaks the rule until nothing changes.
        HashSet<int> cells = [.. function.CapturedLocals];
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int slot in cells.ToList())
            {
                if (!IsFrameCellCandidate(functionId, typed, flow, liveness, slot, sites))
                {
                    cells.Remove(slot);
                    changed = true;
                }
            }
            foreach (int site in sites.ToList())
            {
                Instruction instruction = _module.Instructions[site];
                if (instruction.OpCode != OpCode.MakeClosure)
                    continue;
                bool allFrameCells = _module.Functions[instruction.Operand].Captures.All(capture =>
                    capture.Source == FletCaptureSource.Local && cells.Contains(capture.Slot));
                if (!allFrameCells)
                {
                    sites.Remove(site);
                    changed = true;
                }
            }
        }
        _frameSites[functionId] = sites;
        _frameCells[functionId] = cells;

        // The locals every store fills with a frame site's value: what they hold is null or a frame cell,
        // neither of which is counted, so storing over one needs no release.
        HashSet<int> frameLocals = [];
        Dictionary<int, bool> verdict = [];
        for (int index = function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = _module.Instructions[index];
            int local = instruction.Operand;
            if (instruction.OpCode == OpCode.CreateLocalReference)
            {
                verdict[local] = false;
                continue;
            }
            if (instruction.OpCode != OpCode.StoreLocal || !flow.StackBefore.TryGetValue(index, out List<HashSet<int>>? stack) ||
                stack.Count == 0)
                continue;
            HashSet<int> stored = stack[^1];
            bool frame = stored.Count > 0 && stored.All(site => site >= 0 && sites.Contains(site));
            verdict[local] = verdict.TryGetValue(local, out bool previous) ? previous && frame : frame;
        }
        foreach ((int local, bool frame) in verdict)
        {
            if (frame && local >= function.ParameterCount && !function.CapturedLocals.Contains(local))
                frameLocals.Add(local);
        }
        _frameLocals[functionId] = frameLocals;
    }

    private bool IsFrameCellCandidate(int functionId, TypedFunction typed, FunctionFlow flow, CLocalLiveness liveness,
        int slot, HashSet<int> frameSites)
    {
        FletFunction function = typed.Function;
        // Every closure capturing the cell is made here, and lives in the frame too.
        foreach (((int lambda, int capture), (int owner, int ownerSlot)) in _captureOwners)
        {
            if (owner != functionId || ownerSlot != slot)
                continue;
            if (_module.Functions[lambda].Captures[capture].Source != FletCaptureSource.Local)
                return false;
        }
        for (int index = function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = _module.Instructions[index];
            switch (instruction.OpCode)
            {
                case OpCode.CreateLocalReference when instruction.Operand == slot:
                    return false;
                case OpCode.MakeClosure when _module.Functions[instruction.Operand].Captures.Any(capture =>
                    capture.Source == FletCaptureSource.Local && capture.Slot == slot):
                    if (!frameSites.Contains(index))
                        return false;
                    break;
                case OpCode.FreshLocalCell when instruction.Operand == slot:
                {
                    // The storage is reused, so no live closure may still hold the previous cell.
                    if (!flow.LocalsBefore.TryGetValue(index, out HashSet<int>[]? before))
                        break;
                    for (int local = 0; local < before.Length; local++)
                    {
                        if (!liveness.IsLiveIn(index, local))
                            continue;
                        foreach (int site in before[local])
                        {
                            if (site >= 0 && _module.Instructions[site].OpCode == OpCode.MakeClosure &&
                                _module.Functions[_module.Instructions[site].Operand].Captures.Any(capture =>
                                    capture.Source == FletCaptureSource.Local && capture.Slot == slot))
                                return false;
                        }
                    }
                    if (flow.StackBefore[index].Any(set => set.Any(site => site >= 0 &&
                            _module.Instructions[site].OpCode == OpCode.MakeClosure)))
                        return false;
                    break;
                }
            }
        }
        return true;
    }
}
