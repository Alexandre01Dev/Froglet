using System.Text;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Versioned counted loops: an innermost calm loop <c>while (i &lt; bound) { ... i += 1; }</c> that indexes its
/// steady lists with <c>i</c> plus something the loop does not change is emitted twice. A guard before it checks,
/// once, that none of that index arithmetic can overflow on any turn and that every such index is inside its list;
/// when it holds, a copy of the loop without those checks runs, and clang can vectorize it. When it does not, the
/// loop as it was emitted before runs, so a program fails exactly where and how it failed before.
/// </summary>
/// <remarks>
/// <para>
/// The checks were what kept clang from vectorizing: a bounds or overflow check leaves the loop through the failure
/// path, and clang 23 vectorizes no loop with such an exit and a store. With the guard, a five-point blur over a
/// <c>List&lt;Float&gt;</c> went from 1.1–1.8 ms to 0.5 ms on the numeric bench (Tools/FrogletBenchmarks/Numeric).
/// </para>
/// <para>
/// The analysis gives each Int the loop computes a symbolic value: <em>invariant</em> (constants and locals the loop
/// never writes, combined by + - *), or <em>affine</em>, the counter plus an invariant. The counter runs from its
/// value on entry to the bound minus one, so an affine value is at its extremes on the first and the last turn, and the
/// guard checks those two ends. Both copies are the same text; the token <see cref="FastToken"/> marks what the fast
/// copy drops and is replaced by 1 in it and by 0 in the checked copy, so the C compiler removes it either way.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>A symbolic Int: a constant, an invariant local, a list's held count, an invariant op, or counter + base.</summary>
    private abstract record Sym;

    private sealed record SymConstant(long Value) : Sym;

    private sealed record SymLocal(int Local) : Sym;

    private sealed record SymCount(string Variable) : Sym;

    private sealed record SymOp(OpCode Op, Sym Left, Sym Right) : Sym;

    private sealed record SymAffine(Sym Base) : Sym;

    private sealed class VersionedLoop(CLoopFacts.Loop loop, int counter, int incrementStore)
    {
        internal CLoopFacts.Loop Loop { get; } = loop;

        /// <summary>The local the header tests below the bound, and that only <c>i += 1</c> writes in the loop.</summary>
        internal int Counter { get; } = counter;

        /// <summary>The StoreLocal of the counter's increment: a read of the counter after it is a turn ahead.</summary>
        internal int IncrementStore { get; } = incrementStore;

        internal Sym Bound { get; set; } = new SymConstant(0);

        /// <summary>Checked + - * whose result is invariant or affine: plain C in the fast copy.</summary>
        internal HashSet<int> FastOps { get; } = [];

        /// <summary>The invariant results, which the guard computes with the same overflow checks.</summary>
        internal Dictionary<int, Sym> InvariantOps { get; } = [];

        /// <summary>The affine results, whose ends the guard checks.</summary>
        internal Dictionary<int, Sym> AffineBases { get; } = [];

        /// <summary>Element accesses whose index is affine, with the list local and the index's base.</summary>
        internal Dictionary<int, (int List, Sym Base)> Accesses { get; } = [];

        internal Dictionary<(int At, int Depth), Sym?> Memo { get; } = [];

        /// <summary>Where the loop's text starts in the body, once its header is reached; -1 when it is not versioned.</summary>
        internal int Start { get; set; } = -1;

        internal string Guard { get; set; } = "";

        /// <summary>
        /// The fuel of the loop's one back edge, when every turn passes the increment before it: the loop then takes
        /// at most <c>bound - start</c> back edges, and the fast copy can charge them without a check. Null otherwise.
        /// </summary>
        internal int? FuelCost { get; set; }
    }

    private const int MaxVersionedLoopLength = 400;

    private Dictionary<int, VersionedLoop>? _versionedLoops;

    /// <summary>The index variables of references taken at an affine index in the loop being emitted, with their list.</summary>
    private readonly Dictionary<string, int> _fastIndexVariables = new(StringComparer.Ordinal);

    private static string FastToken(CLoopFacts.Loop loop) => $"FLET_FAST_{loop.Header}";

    private Dictionary<int, VersionedLoop> VersionedLoops => _versionedLoops ??= ComputeVersionedLoops();

    /// <summary>The versioned loop whose text is being emitted at <paramref name="index"/>, if any.</summary>
    private VersionedLoop? ActiveVersionedLoop(int index)
    {
        foreach (VersionedLoop versioned in VersionedLoops.Values)
        {
            if (versioned.Start >= 0 && versioned.Loop.Contains(index))
                return versioned;
        }
        return null;
    }

    /// <summary>The token a checked + - * at <paramref name="index"/> may drop its overflow check under, or null.</summary>
    private string? FastOffsetToken(int index) =>
        ActiveVersionedLoop(index) is { } versioned && versioned.FastOps.Contains(index) ? FastToken(versioned.Loop) : null;

    /// <summary>The token a bounds check at <paramref name="index"/> may be skipped under, or null.</summary>
    private string? FastSlotToken(int index, string indexValue, int? loanRoot)
    {
        if (loanRoot is not { } list || ActiveVersionedLoop(index) is not { } versioned)
            return null;
        if (versioned.Accesses.TryGetValue(index, out (int List, Sym Base) access) && access.List == list)
            return FastToken(versioned.Loop);
        return _fastIndexVariables.TryGetValue(indexValue, out int referenced) && referenced == list
            ? FastToken(versioned.Loop)
            : null;
    }

    /// <summary>Notes a reference taken at an affine index, so the store through it can skip its bounds check.</summary>
    private void NoteFastIndexVariable(int index, string indexVariable)
    {
        if (ActiveVersionedLoop(index) is { } versioned && versioned.Accesses.TryGetValue(index, out (int List, Sym Base) access))
            _fastIndexVariables[indexVariable] = access.List;
        else
            _fastIndexVariables.Remove(indexVariable);
    }

    /// <summary>At a header about to be emitted: writes nothing yet, but marks where a versioned loop's text starts.</summary>
    private void BeginVersionedLoop(int header, bool reachable)
    {
        if (!VersionedLoops.TryGetValue(header, out VersionedLoop? versioned))
            return;
        versioned.Start = -1;
        if (!reachable)
            return;
        List<string> conditions = [];
        Dictionary<Sym, string> values = [];
        string start = CTypeNames.LocalName(versioned.Counter);
        string bound = GuardValue(versioned, versioned.Bound, values, conditions);
        foreach (int op in versioned.InvariantOps.Keys.Order())
            GuardValue(versioned, versioned.InvariantOps[op], values, conditions);
        HashSet<string> checks = new(StringComparer.Ordinal);
        foreach (Sym @base in versioned.AffineBases.Values)
        {
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_offsets_fit({start}, {bound}, {value}, {value})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        foreach ((int list, Sym @base) in versioned.Accesses.Values)
        {
            if (_loops.CountHolder(header, list) is not { } holder)
                return;
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_within({start}, {bound}, {value}, {value}, {HoistedCountName(holder, list)})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        if (versioned.FuelCost is { } cost)
            conditions.Add($"froglet_counted_fuel_fits({start}, {bound}, {cost}LL)");
        versioned.Guard = string.Join(" &&\n        ", conditions);
        versioned.Start = _body.Length;
    }

    /// <summary>
    /// The C name of an invariant's value at the guard, computing it — with every overflow check its turns would make —
    /// into a variable of its own the first time.
    /// </summary>
    private string GuardValue(VersionedLoop versioned, Sym sym, Dictionary<Sym, string> values, List<string> conditions)
    {
        switch (sym)
        {
            case SymConstant constant:
                return CLong(constant.Value);
            case SymLocal local:
                return CTypeNames.LocalName(local.Local);
            case SymCount count:
                return count.Variable;
        }
        if (values.TryGetValue(sym, out string? known))
            return known;
        SymOp op = (SymOp)sym;
        string left = GuardValue(versioned, op.Left, values, conditions);
        string right = GuardValue(versioned, op.Right, values, conditions);
        string name = $"flet_guard{versioned.Loop.Header}_{values.Count}";
        Declare(name, "int64_t", owned: false);
        string builtin = op.Op switch
        {
            OpCode.Add => "add",
            OpCode.Subtract => "sub",
            _ => "mul"
        };
        conditions.Add($"!__builtin_{builtin}_overflow({left}, {right}, &{name})");
        values[sym] = name;
        return name;
    }

    /// <summary>
    /// After the back edge of a versioned loop: the text emitted since its header becomes the guarded fast copy, with
    /// its own labels, followed by the checked copy.
    /// </summary>
    private void FinishVersionedLoop(int index)
    {
        VersionedLoop? versioned = VersionedLoops.Values.FirstOrDefault(candidate => candidate.Loop.End == index);
        if (versioned is null)
            return;
        string token = FastToken(versioned.Loop);
        _fastIndexVariables.Clear();
        if (versioned.Start < 0)
        {
            // Not versioned after all (its header was not reached by falling into it): the checked copy only.
            _body.Replace(token, "0");
            return;
        }
        string text = _body.ToString(versioned.Start, _body.Length - versioned.Start);
        _body.Length = versioned.Start;
        versioned.Start = -1;

        HashSet<string> defined = [.. LabelDefinition().Matches(text).Select(match => match.Groups[1].Value)];
        string fast = LabelUse().Replace(text.Replace(token, "1"),
            match => defined.Contains(match.Groups[1].Value) ? match.Groups[1].Value + "_v" : match.Value);
        _body.Append("    if (").Append(versioned.Guard).AppendLine(") {");
        if (versioned.FuelCost is { } cost)
        {
            // The guard proved the fuel covers every back edge: add the charges up, and settle on each way out.
            string spent = $"flet_spent{versioned.Loop.Header}";
            Declare(spent, "int64_t", owned: false);
            string charge = FuelCharge(versioned.Loop.End, versioned.Loop.Header, "");
            fast = fast.Replace(charge, $"{spent} += {cost}LL;\n");
            fast = GotoStatement().Replace(fast, match =>
                match.Groups[1].Value.EndsWith("_v", StringComparison.Ordinal)
                    ? match.Value
                    : $"{{ FROGLET_FUEL_SETTLE({spent}); {match.Value} }}");
            _body.Append("    ").Append(spent).AppendLine(" = 0;");
        }
        _body.Append(fast);
        _body.AppendLine("    }");
        _body.Append(text.Replace(token, "0"));
    }

    [GeneratedRegex(@"\b(L\d+):;")]
    private static partial Regex LabelDefinition();

    [GeneratedRegex(@"\b(L\d+)\b")]
    private static partial Regex LabelUse();

    [GeneratedRegex(@"\bgoto (\w+);")]
    private static partial Regex GotoStatement();

    private static string CLong(long value) => value == long.MinValue ? "INT64_MIN" : $"{value}LL";

    private Dictionary<int, VersionedLoop> ComputeVersionedLoops()
    {
        Dictionary<int, VersionedLoop> result = [];
        foreach (CLoopFacts.Loop loop in _loops.Loops)
        {
            if (TryVersion(loop) is { } versioned)
                result[loop.Header] = versioned;
        }
        return result;
    }

    private VersionedLoop? TryVersion(CLoopFacts.Loop loop)
    {
        if (!loop.Calm || !loop.HasPreheader || loop.End - loop.Header > MaxVersionedLoopLength ||
            _loops.Loops.Any(other => other != loop && loop.Contains(other.Header)))
            return null;
        IReadOnlyList<Instruction> code = module.Instructions;
        int entry = _function.EntryPoint;
        if (code[loop.Header] is not { OpCode: OpCode.LoadLocal } first)
            return null;
        int counter = first.Operand;
        if (IsCapturedSlot(counter) || !HeaderTestsBelow(loop, counter))
            return null;

        // Nothing jumps into the loop from outside: its header falls through from the preheader only.
        for (int at = entry; at < typed.EndPoint; at++)
        {
            if (code[at].OpCode is OpCode.Jump or OpCode.JumpIfFalse && !loop.Contains(at) &&
                loop.Contains(code[at].Operand))
                return null;
        }

        // The counter: written in the loop only by its safe increment, never through a reference.
        int incrementStore = -1;
        for (int at = entry; at < typed.EndPoint; at++)
        {
            Instruction instruction = code[at];
            if (instruction.OpCode == OpCode.CreateLocalReference && instruction.Operand == counter)
                return null;
            if (!loop.Contains(at) || instruction.OpCode != OpCode.StoreLocal || instruction.Operand != counter)
                continue;
            if (incrementStore >= 0 || !IsSafeIncrement(at - 1))
                return null;
            incrementStore = at;
        }
        if (incrementStore < 0)
            return null;

        int less = loop.Header + 1;
        while (less < loop.End && code[less].OpCode != OpCode.Less)
            less++;
        if (code[less].OpCode != OpCode.Less || typed.States[less - entry] is not { } lessState)
            return null;
        VersionedLoop versioned = new(loop, counter, incrementStore);
        if (SymOf(versioned, less, lessState.Stack.Count - 1) is not { } bound || bound is SymAffine)
            return null;
        versioned.Bound = bound;

        for (int at = less + 2; at <= loop.End; at++)
        {
            int fromTop = code[at].OpCode switch
            {
                OpCode.GetIndex or OpCode.CreateIndexReference => 1,
                OpCode.SetIndex => 2,
                _ => 0
            };
            if (fromTop == 0 || typed.States[at - entry] is not { } state)
                continue;
            int depth = state.Stack.Count - fromTop;
            if (SymOf(versioned, at, depth) is SymAffine affine &&
                Producer(loop, at, depth - 1) is { } listLoad && code[listLoad] is { OpCode: OpCode.LoadLocal } list &&
                _loops.CountHolder(at, list.Operand) is not null)
            {
                versioned.Accesses[at] = (list.Operand, affine.Base);
            }
        }
        if (versioned.Accesses.Count == 0)
            return null;
        versioned.FuelCost = EveryTurnIncrements(loop, incrementStore) ? loop.End - loop.Header + 1 : null;
        return versioned;
    }

    /// <summary>
    /// Whether the loop's only backward jump is its last one, to its header, and no jump from before the increment
    /// lands after it: then every back edge follows an increment, and the turns are counted by the counter.
    /// </summary>
    private bool EveryTurnIncrements(CLoopFacts.Loop loop, int incrementStore)
    {
        for (int at = loop.Header; at <= loop.End; at++)
        {
            if (module.Instructions[at] is not { OpCode: OpCode.Jump or OpCode.JumpIfFalse } jump)
                continue;
            int target = jump.Operand;
            if (target <= at && !(at == loop.End && target == loop.Header && jump.OpCode == OpCode.Jump))
                return false;
            if (at < incrementStore && target > incrementStore && loop.Contains(target))
                return false;
        }
        return true;
    }

    /// <summary>The symbolic value of stack slot <paramref name="depth"/> as the instruction at <paramref name="at"/> sees it.</summary>
    private Sym? SymOf(VersionedLoop versioned, int at, int depth)
    {
        if (versioned.Memo.TryGetValue((at, depth), out Sym? known))
            return known;
        Sym? sym = Producer(versioned.Loop, at, depth) is { } producer ? SymOfProducer(versioned, producer, depth) : null;
        versioned.Memo[(at, depth)] = sym;
        return sym;
    }

    private Sym? SymOfProducer(VersionedLoop versioned, int producer, int depth)
    {
        Instruction instruction = module.Instructions[producer];
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return module.Constants[instruction.Operand] is { Kind: FletValueKind.Integer } value
                    ? new SymConstant(value.AsInteger())
                    : null;

            case OpCode.LoadLocal:
                return typed.States[producer + 1 - _function.EntryPoint] is { } after && after.Stack.Count > depth &&
                    CValueModel.TryGetCType(module, after.Stack[depth]) == "int64_t"
                    ? SymOfLocal(versioned, producer, instruction.Operand)
                    : null;

            case OpCode.CheckType:
                // `Int c = row + x;` checks the value it stores; an Int that is an Int keeps its value.
                return typed.States[producer - _function.EntryPoint] is { } before && before.Stack.Count == depth + 1 &&
                    CValueModel.TryGetCType(module, before.Stack[depth]) == "int64_t" &&
                    typed.States[producer + 1 - _function.EntryPoint] is { } checkedState &&
                    CValueModel.TryGetCType(module, checkedState.Stack[depth]) == "int64_t"
                    ? SymOf(versioned, producer, depth)
                    : null;

            case OpCode.GetNativeProperty:
                // A held count, as the header's `i < list.length` reads it.
                return _loops.LengthReadLocal(producer) is { } list && _loops.CountHolder(producer, list) is { } holder
                    ? new SymCount(HoistedCountName(holder, list))
                    : null;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply when IsIntegerArithmetic(producer):
            {
                if (SymOf(versioned, producer, depth) is not { } left || SymOf(versioned, producer, depth + 1) is not { } right)
                    return null;
                Sym? result = (left, right, instruction.OpCode) switch
                {
                    (SymAffine affine, SymAffine, _) => null,
                    (SymAffine affine, _, OpCode.Add or OpCode.Subtract) =>
                        new SymAffine(new SymOp(instruction.OpCode, affine.Base, right)),
                    (_, SymAffine affine, OpCode.Add) => new SymAffine(new SymOp(OpCode.Add, left, affine.Base)),
                    (SymAffine, _, _) or (_, SymAffine, _) => null,
                    _ => new SymOp(instruction.OpCode, left, right)
                };
                if (result is null)
                    return null;
                versioned.FastOps.Add(producer);
                if (result is SymAffine produced)
                    versioned.AffineBases[producer] = produced.Base;
                else
                    versioned.InvariantOps[producer] = result;
                return result;
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// A local read at <paramref name="load"/>: the counter, before its increment; an Int the loop never writes; or a
    /// local the loop writes once, in the same straight run of code before this read, with a value this can follow.
    /// </summary>
    private Sym? SymOfLocal(VersionedLoop versioned, int load, int local)
    {
        CLoopFacts.Loop loop = versioned.Loop;
        if (local == versioned.Counter)
            return load < versioned.IncrementStore ? new SymAffine(new SymConstant(0)) : null;
        if (IsCapturedSlot(local))
            return null;
        int? store = null;
        for (int at = _function.EntryPoint; at < typed.EndPoint; at++)
        {
            Instruction instruction = module.Instructions[at];
            if (instruction.OpCode == OpCode.CreateLocalReference && instruction.Operand == local)
                return null;
            if (loop.Contains(at) && instruction.OpCode == OpCode.StoreLocal && instruction.Operand == local)
            {
                if (store is not null)
                    return null;
                store = at;
            }
        }
        if (store is not { } written)
            return new SymLocal(local);
        if (written > load)
            return null;
        for (int between = written + 1; between <= load; between++)
        {
            if (_labels.Contains(between))
                return null;
        }
        return typed.States[written - _function.EntryPoint] is { } state
            ? SymOf(versioned, written, state.Stack.Count - 1)
            : null;
    }

    /// <summary>Whether the arithmetic at <paramref name="at"/> takes two Ints.</summary>
    private bool IsIntegerArithmetic(int at)
    {
        if (typed.States[at - _function.EntryPoint] is not { } state || state.Stack.Count < 2)
            return false;
        return CValueModel.TryGetCType(module, state.Stack[^1]) == "int64_t" &&
            CValueModel.TryGetCType(module, state.Stack[^2]) == "int64_t";
    }

    /// <summary>
    /// The instruction that pushed stack slot <paramref name="depth"/> as the instruction at <paramref name="at"/> sees
    /// it, found without crossing a label, or null.
    /// </summary>
    private int? Producer(CLoopFacts.Loop loop, int at, int depth)
    {
        int entry = _function.EntryPoint;
        for (int candidate = at - 1; candidate >= loop.Header; candidate--)
        {
            if (typed.States[candidate - entry] is not { } before || typed.States[candidate + 1 - entry] is not { } after ||
                _labels.Contains(candidate + 1))
                return null;
            // The nearest instruction that leaves the slot on top pushed it; one in between that takes the stack below
            // it wrote it in a way this does not follow.
            if (after.Stack.Count == depth + 1)
                return candidate;
            if (after.Stack.Count <= depth || before.Stack.Count <= depth)
                return null;
        }
        return null;
    }
}
