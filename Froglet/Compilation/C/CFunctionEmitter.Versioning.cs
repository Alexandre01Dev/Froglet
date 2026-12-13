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

    /// <summary>An element of an Int list read at counter + base: its value is anywhere between the list's min and max.</summary>
    private sealed record SymElement(int List, Sym Base) : Sym;

    /// <summary>The count of a list a for loop iterates: it cannot change while a loop calm but for iterations runs.</summary>
    private sealed record SymIterationCount(int List) : Sym;

    /// <summary>Whether a value depends on elements: the guard bounds it by intervals rather than knowing it.</summary>
    private static bool IsRanged(Sym sym) => sym switch
    {
        SymElement => true,
        SymOp op => IsRanged(op.Left) || IsRanged(op.Right),
        _ => false
    };

    private sealed class VersionedLoop(CLoopFacts.Loop loop, int counter, int incrementStore, bool allowElements)
    {
        /// <summary>Whether Int elements may be bounded by the guard: false on the retry after their writes did not allow it.</summary>
        internal bool AllowElements { get; } = allowElements;

        /// <summary>Checked + - * whose operands depend on elements, which the guard bounds by interval arithmetic.</summary>
        internal Dictionary<int, Sym> RangedOps { get; } = [];

        /// <summary>Element reads bounded by the guard, with their list local and index base.</summary>
        internal Dictionary<int, (int List, Sym Base)> ElementReads { get; } = [];

        /// <summary>Items a for loop reads at counter + base: no bounds check to drop, but elements the guard can bound.</summary>
        internal Dictionary<int, (int List, Sym Base)> IterationReads { get; } = [];

        /// <summary>
        /// Items read at counter + base that the header has not tested, whatever their type: inside their list by the
        /// guard, so the fast copy reads them without a bounds check (a Float sum's block of eight reads index + k).
        /// </summary>
        internal Dictionary<int, (int List, Sym Base)> IterationAccesses { get; } = [];

        /// <summary>The header's exit jump, taken once the counter reaches the bound.</summary>
        internal int ExitJump { get; set; } = -1;

        /// <summary>
        /// Whether the guard reads elements (their range, for a sum or an operation that could overflow): then it
        /// proves one block of <see cref="GuardBlock"/> turns at a time, just before the fast copy runs them, so each
        /// element is read from memory once and from the cache the second time, instead of twice from memory.
        /// </summary>
        internal bool Blocked { get; set; }

        /// <summary>The constant the counter steps by: 1, or up to <see cref="MaxCountedStep"/> with a guard on the bound.</summary>
        internal long Step { get; set; } = 1;

        /// <summary>Locals the loop only adds to, <c>s += term</c>, with the term the guard bounds.</summary>
        internal List<(int Local, Sym Term)> Accumulators { get; } = [];

        /// <summary>Pairs of list locals the guard checks are not the same list: one is read for its bounds, the other written.</summary>
        internal HashSet<(int Read, int Written)> DistinctLists { get; } = [];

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

    /// <summary>
    /// Turns a blocked guard proves at once: 2048 Ints are 16 KB, which stay in a 32 KB level 1 cache between the
    /// guard's pass over them and the loop's.
    /// </summary>
    private const long GuardBlock = 2048;

    private static string BlockEndName(VersionedLoop versioned) => $"flet_blockend{versioned.Loop.Header}";

    private static string ReguardLabel(VersionedLoop versioned) => $"flet_reguard{versioned.Loop.Header}";

    /// <summary>
    /// The block's end as the fast copy tests it: a copy of <see cref="BlockEndName"/>, whose address the guard takes,
    /// so that no store in the loop can be thought to change it and clang can count the turns.
    /// </summary>
    private static string BlockLimitName(VersionedLoop versioned) => $"flet_blocklimit{versioned.Loop.Header}";

    /// <summary>
    /// The blocked versioned loop whose header exit is the JumpIfFalse at <paramref name="index"/>, if any: its fast
    /// copy leaves at the block's end and goes back to the guard while the bound is not reached.
    /// </summary>
    private VersionedLoop? BlockedExit(int index) =>
        ActiveVersionedLoop(index) is { Blocked: true } versioned && versioned.ExitJump == index ? versioned : null;

    /// <summary>The largest constant step a versioned loop's counter may take: a Float sum's blocks step by eight.</summary>
    private const long MaxCountedStep = 64;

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

    /// <summary>The token a for loop's item read at <paramref name="index"/>, put inside its list by the guard, may skip its bounds check under.</summary>
    private string? FastIterationToken(int index) =>
        ActiveVersionedLoop(index) is { } versioned && versioned.IterationAccesses.ContainsKey(index)
            ? FastToken(versioned.Loop)
            : null;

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
        // A guard that reads elements proves one block at a time: up to `limit`, the block's end, not the bound.
        versioned.Blocked = versioned.ElementReads.Count > 0 || versioned.Accumulators.Count > 0 ||
            versioned.RangedOps.Count > 0;
        string limit = bound;
        if (versioned.Blocked)
        {
            limit = BlockEndName(versioned);
            Declare(limit, "int64_t", owned: false);
            Declare(BlockLimitName(versioned), "int64_t", owned: false);
            conditions.Add($"froglet_counted_block({start}, {bound}, {CLong(GuardBlock)}, &{limit})");
        }
        foreach (int op in versioned.InvariantOps.Keys.Order())
            GuardValue(versioned, versioned.InvariantOps[op], values, conditions);
        HashSet<string> checks = new(StringComparer.Ordinal);
        foreach (Sym @base in versioned.AffineBases.Values)
        {
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_offsets_fit({start}, {limit}, {value}, {value})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        foreach ((int list, Sym @base) in versioned.Accesses.Values)
        {
            if (_loops.CountHolder(header, list) is not { } holder)
                return;
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_within({start}, {limit}, {value}, {value}, {HoistedCountName(holder, list)})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        if (versioned.Step > 1)
        {
            // i < bound, so i + step <= bound - 1 + step: in range when bound + (step - 1) is.
            string stepped = $"flet_step{header}";
            Declare(stepped, "int64_t", owned: false);
            conditions.Add($"!__builtin_add_overflow({bound}, {CLong(versioned.Step - 1)}, &{stepped})");
        }
        foreach ((int list, Sym @base) in versioned.IterationAccesses.Values)
        {
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_within({start}, {limit}, {value}, {value}, {GuardCount(list)})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        foreach ((int list, Sym @base) in versioned.IterationReads.Values)
        {
            // The loop reads these items itself; the guard reads them too, for their bounds, so they must exist.
            string value = GuardValue(versioned, @base, values, conditions);
            string check = $"froglet_counted_within({start}, {limit}, {value}, {value}, {GuardCount(list)})";
            if (checks.Add(check))
                conditions.Add(check);
        }
        if (versioned.ElementReads.Count > 0 || versioned.Accumulators.Count > 0 || versioned.RangedOps.Count > 0)
        {
            foreach ((int read, int written) in versioned.DistinctLists)
            {
                if (_loops.CountHolder(header, read) is not { } readHolder ||
                    _loops.CountHolder(header, written) is not { } writtenHolder)
                    return;
                conditions.Add($"{HoistedItemsName(readHolder, read)} != {HoistedItemsName(writtenHolder, written)}");
            }
            Dictionary<Sym, (string Low, string High)> ranges = [];
            foreach (int op in versioned.RangedOps.Keys.Order())
            {
                if (GuardRange(versioned, versioned.RangedOps[op], start, limit, values, ranges, conditions) is null)
                    return;
            }
            foreach ((int local, Sym term) in versioned.Accumulators)
            {
                if (GuardRange(versioned, term, start, limit, values, ranges, conditions) is not { } range)
                    return;
                conditions.Add($"froglet_counted_sum_fits({CTypeNames.LocalName(local)}, {start}, {limit}, " +
                    $"{range.Low}, {range.High})");
            }
        }
        if (versioned.FuelCost is { } cost)
            conditions.Add($"froglet_counted_fuel_fits({start}, {limit}, {cost}LL)");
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
            case SymIterationCount iterated:
                return GuardCount(iterated.List);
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
    /// The C names of the lowest and highest values <paramref name="sym"/> can take on any turn, computed at the guard
    /// with every overflow check its turns would make: an element's from its list's min and max over the indices the
    /// loop reads, an operation's from its operands' ends. Null when a list is not held.
    /// </summary>
    private (string Low, string High)? GuardRange(VersionedLoop versioned, Sym sym, string start, string bound,
        Dictionary<Sym, string> values, Dictionary<Sym, (string Low, string High)> ranges, List<string> conditions)
    {
        if (!IsRanged(sym))
        {
            string value = GuardValue(versioned, sym, values, conditions);
            return (value, value);
        }
        if (ranges.TryGetValue(sym, out (string Low, string High) known))
            return known;
        int header = versioned.Loop.Header;
        string low = "", high = "";
        void Name()
        {
            // Named once the operands' own ranges are: every range adds a condition, so the count is unique.
            low = $"flet_low{header}_{conditions.Count}";
            high = $"flet_high{header}_{conditions.Count}";
            Declare(low, "int64_t", owned: false);
            Declare(high, "int64_t", owned: false);
        }
        switch (sym)
        {
            case SymElement element:
            {
                string @base = GuardValue(versioned, element.Base, values, conditions);
                Name();
                conditions.Add($"froglet_counted_range_i64((const int64_t *){GuardItems(header, element.List)}, " +
                    $"{start}, {bound}, {@base}, &{low}, &{high})");
                break;
            }
            case SymOp op:
            {
                if (GuardRange(versioned, op.Left, start, bound, values, ranges, conditions) is not { } left ||
                    GuardRange(versioned, op.Right, start, bound, values, ranges, conditions) is not { } right)
                    return null;
                string helper = op.Op switch
                {
                    OpCode.Add => "add",
                    OpCode.Subtract => "sub",
                    _ => "mul"
                };
                Name();
                conditions.Add($"froglet_range_{helper}_i64({left.Low}, {left.High}, {right.Low}, {right.High}, " +
                    $"&{low}, &{high})");
                break;
            }
            default:
                return null;
        }
        ranges[sym] = (low, high);
        return (low, high);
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
        if (versioned.Blocked)
            _body.Append(ReguardLabel(versioned)).AppendLine(":;");
        string fast = LabelUse().Replace(text.Replace(token, "1"),
            match => defined.Contains(match.Groups[1].Value) ? match.Groups[1].Value + "_v" : match.Value);
        _body.Append("    if (").Append(versioned.Guard).AppendLine(") {");
        if (versioned.Blocked)
            _body.Append("    ").Append(BlockLimitName(versioned)).Append(" = ").Append(BlockEndName(versioned)).AppendLine(";");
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
            if ((TryVersion(loop, allowElements: true) ?? TryVersion(loop, allowElements: false)) is { } versioned)
                result[loop.Header] = versioned;
        }
        return result;
    }

    private VersionedLoop? TryVersion(CLoopFacts.Loop loop, bool allowElements)
    {
        if (!(loop.Calm || loop.CalmButIterations) || !loop.HasPreheader || loop.End - loop.Header > MaxVersionedLoopLength ||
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

        // The counter: written in the loop only by its safe increment, or by a step the guard checks, never through a
        // reference.
        int incrementStore = -1;
        long step = 1;
        for (int at = entry; at < typed.EndPoint; at++)
        {
            Instruction instruction = code[at];
            if (instruction.OpCode == OpCode.CreateLocalReference && instruction.Operand == counter)
                return null;
            if (!loop.Contains(at) || instruction.OpCode != OpCode.StoreLocal || instruction.Operand != counter)
                continue;
            if (incrementStore >= 0)
                return null;
            if (!IsSafeIncrement(at - 1))
            {
                if (CountedStep(at - 1, counter) is not { } stepped)
                    return null;
                step = stepped;
            }
            incrementStore = at;
        }
        if (incrementStore < 0)
            return null;

        int less = loop.Header + 1;
        while (less < loop.End && code[less].OpCode != OpCode.Less)
            less++;
        if (code[less].OpCode != OpCode.Less || typed.States[less - entry] is not { } lessState)
            return null;
        VersionedLoop versioned = new(loop, counter, incrementStore, allowElements) { Step = step, ExitJump = less + 1 };
        if (step > 1)
            versioned.FastOps.Add(incrementStore - 1);
        if (SymOf(versioned, less, lessState.Stack.Count - 1) is not { } bound || bound is SymAffine || IsRanged(bound))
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
        if (!loop.Calm)
        {
            // A for loop over a list: its items, read at the counter, are what the guard can bound. Those the header
            // has not tested, the guard puts inside their list.
            for (int at = less + 2; at <= loop.End; at++)
            {
                if (code[at].OpCode != OpCode.GetIterationItem || typed.States[at - entry] is not { } item)
                    continue;
                if (allowElements)
                    SymOfProducer(versioned, at, item.Stack.Count - 3);
                if (!(IsCheckedByLoopHeader(at) && IsLoopCounterRead(at - 2)) &&
                    IteratedList(versioned, at, item.Stack.Count - 3) is { } iterated &&
                    SymOf(versioned, at, item.Stack.Count - 2) is SymAffine position)
                {
                    versioned.IterationAccesses[at] = (iterated, position.Base);
                }
            }
            if (versioned.IterationReads.Count == 0 && versioned.IterationAccesses.Count == 0)
                return null;
            // Without element bounds, a loop over a list is worth copying only for the checks its accesses drop.
            if (!allowElements && versioned.IterationAccesses.Count == 0)
                return null;
        }
        else if (versioned.Accesses.Count == 0)
            return null;
        if (allowElements)
        {
            // Every Int + - * of the loop, not only those that make indices: one on elements is bounded by the guard.
            for (int at = loop.Header; at <= loop.End; at++)
            {
                if (code[at].OpCode is OpCode.Add or OpCode.Subtract or OpCode.Multiply && IsIntegerArithmetic(at) &&
                    typed.States[at - entry] is { } arithmetic)
                    SymOfProducer(versioned, at, arithmetic.Stack.Count - 2);
            }
            FindAccumulators(versioned);
            if (versioned.ElementReads.Count > 0 && !ElementsStayPut(versioned))
                return null;
            if (versioned.ElementReads.Count == 0 && versioned.Accumulators.Count == 0 && versioned.RangedOps.Count == 0 &&
                versioned.IterationAccesses.Count == 0)
                return null;
        }
        versioned.FuelCost = EveryTurnIncrements(loop, incrementStore) ? loop.End - loop.Header + 1 : null;
        return versioned;
    }

    /// <summary>
    /// The constant step of <c>counter = counter + step</c> whose Add is at <paramref name="add"/>, for a step from 2 to
    /// <see cref="MaxCountedStep"/>; null for anything else. Unlike <c>i += 1</c> the step can overflow below the bound,
    /// so only a versioned loop drops its check, under a guard on the bound.
    /// </summary>
    private long? CountedStep(int add, int counter)
    {
        int entry = _function.EntryPoint;
        if (add - 2 < entry || add + 1 >= typed.EndPoint)
            return null;
        IReadOnlyList<Instruction> code = module.Instructions;
        if (code[add - 2] is not { OpCode: OpCode.LoadLocal } load || load.Operand != counter ||
            code[add - 1] is not { OpCode: OpCode.LoadConstant } constant || code[add].OpCode != OpCode.Add ||
            code[add + 1] is not { OpCode: OpCode.StoreLocal } || !IsIntegerArithmetic(add) ||
            _labels.Contains(add - 1) || _labels.Contains(add) || _labels.Contains(add + 1) ||
            module.Constants[constant.Operand] is not { Kind: FletValueKind.Integer } value)
            return null;
        long step = value.AsInteger();
        return step is > 1 and <= MaxCountedStep ? step : null;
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

            case OpCode.GetIndex when versioned.AllowElements:
                // An Int element at counter + base, inside its list by the guard: bounded by the list's min and max.
                if (!versioned.Accesses.TryGetValue(producer, out (int List, Sym Base) element) ||
                    typed.States[producer + 1 - _function.EntryPoint] is not { } read || read.Stack.Count <= depth ||
                    CValueModel.TryGetCType(module, read.Stack[depth]) != "int64_t")
                    return null;
                versioned.ElementReads[producer] = element;
                return new SymElement(element.List, element.Base);

            case OpCode.GetIterationCount:
                // A for loop's `index < count` over a list local it does not write.
                return IteratedList(versioned, producer, depth) is { } counted ? new SymIterationCount(counted) : null;

            case OpCode.GetIterationItem when versioned.AllowElements:
            {
                // An Int item of a list at counter + base, as a for loop reads it: collection, position, version.
                if (IteratedList(versioned, producer, depth) is not { } iterated ||
                    SymOf(versioned, producer, depth + 1) is not SymAffine position ||
                    typed.States[producer + 1 - _function.EntryPoint] is not { } item || item.Stack.Count <= depth ||
                    CValueModel.TryGetCType(module, item.Stack[depth]) != "int64_t")
                    return null;
                versioned.IterationReads[producer] = (iterated, position.Base);
                return new SymElement(iterated, position.Base);
            }

            case OpCode.GetNativeProperty:
                // A held count, as the header's `i < list.length` reads it.
                return _loops.LengthReadLocal(producer) is { } list && _loops.CountHolder(producer, list) is { } holder
                    ? new SymCount(HoistedCountName(holder, list))
                    : null;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply when IsIntegerArithmetic(producer):
            {
                if (SymOf(versioned, producer, depth) is not { } left || SymOf(versioned, producer, depth + 1) is not { } right)
                    return null;
                if ((IsRanged(left) && right is SymAffine) || (left is SymAffine && IsRanged(right)))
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
                else if (IsRanged(result))
                    versioned.RangedOps[producer] = result;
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

    /// <summary>
    /// Locals the loop only adds to: one <c>s = s + term</c>, the only read and the only write of <c>s</c> in the loop,
    /// with a term that does not move with the counter. The guard proves no partial sum can overflow, from the term's
    /// interval and the number of turns, so the fast copy adds without a check and clang can vectorize the sum.
    /// </summary>
    private void FindAccumulators(VersionedLoop versioned)
    {
        CLoopFacts.Loop loop = versioned.Loop;
        IReadOnlyList<Instruction> code = module.Instructions;
        int entry = _function.EntryPoint;
        for (int store = loop.Header; store <= loop.End; store++)
        {
            if (code[store] is not { OpCode: OpCode.StoreLocal } instruction || instruction.Operand == versioned.Counter ||
                IsCapturedSlot(instruction.Operand) || typed.States[store - entry] is not { } state ||
                state.Stack.Count == 0 || CValueModel.TryGetCType(module, state.Stack[^1]) != "int64_t")
                continue;
            int local = instruction.Operand;
            int stores = 0, loads = 0;
            bool referenced = false;
            for (int at = entry; at < typed.EndPoint; at++)
            {
                if (code[at].Operand != local)
                    continue;
                if (code[at].OpCode == OpCode.CreateLocalReference)
                    referenced = true;
                else if (loop.Contains(at) && code[at].OpCode == OpCode.StoreLocal)
                    stores++;
                else if (loop.Contains(at) && code[at].OpCode == OpCode.LoadLocal)
                    loads++;
            }
            if (referenced || stores != 1 || loads != 1)
                continue;
            int depth = state.Stack.Count - 1;
            int? sum = Producer(loop, store, depth);
            if (sum is { } checkedAt && code[checkedAt].OpCode == OpCode.CheckType)
                sum = Producer(loop, checkedAt, depth);
            if (sum is not { } add || code[add].OpCode != OpCode.Add || !IsIntegerArithmetic(add) ||
                Producer(loop, add, depth) is not { } left || code[left] is not { OpCode: OpCode.LoadLocal } load ||
                load.Operand != local || SymOf(versioned, add, depth + 1) is not { } term || term is SymAffine)
                continue;
            versioned.FastOps.Add(add);
            versioned.Accumulators.Add((local, term));
        }
    }

    /// <summary>
    /// Whether the elements the guard bounds keep their values while the loop runs: a list read for its bounds is
    /// written only at the same index, after every read of it in the turn, and any other list written is a different
    /// list, which the guard checks.
    /// </summary>
    private bool ElementsStayPut(VersionedLoop versioned)
    {
        CLoopFacts.Loop loop = versioned.Loop;
        IReadOnlyList<Instruction> code = module.Instructions;
        int entry = _function.EntryPoint;
        for (int at = loop.Header; at <= loop.End; at++)
        {
            int fromTop = code[at].OpCode switch
            {
                OpCode.CreateIndexReference => 2,
                OpCode.SetIndex => 3,
                _ => 0
            };
            if (fromTop == 0)
                continue;
            if (typed.States[at - entry] is not { } state ||
                Producer(loop, at, state.Stack.Count - fromTop) is not { } listLoad ||
                code[listLoad] is not { OpCode: OpCode.LoadLocal } written ||
                _loops.CountHolder(at, written.Operand) is null)
                return false;
            foreach ((int read, (int list, Sym @base)) in versioned.ElementReads)
            {
                if (list != written.Operand)
                    versioned.DistinctLists.Add((list, written.Operand));
                else if (read > at || !versioned.Accesses.TryGetValue(at, out (int List, Sym Base) write) ||
                         write.Base != @base)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The list local an iteration instruction at <paramref name="at"/> reads, its collection at stack slot
    /// <paramref name="depth"/>: a local the loop does not write, holding a list of a known element layout. In a loop
    /// calm but for iterations nothing changes a list's structure, so its count and items stay where they are.
    /// </summary>
    private int? IteratedList(VersionedLoop versioned, int at, int depth)
    {
        if (Producer(versioned.Loop, at, depth) is not { } load || module.Instructions[load] is not
                { OpCode: OpCode.LoadLocal } local || IsCapturedSlot(local.Operand) ||
            typed.States[at - _function.EntryPoint] is not { } state || state.Stack.Count <= depth ||
            CValueModel.TryGetListElement(module, state.Stack[depth].DynamicTypeName) is null)
            return null;
        for (int other = _function.EntryPoint; other < typed.EndPoint; other++)
        {
            Instruction instruction = module.Instructions[other];
            if (instruction.Operand == local.Operand && (instruction.OpCode == OpCode.CreateLocalReference ||
                    (instruction.OpCode == OpCode.StoreLocal && versioned.Loop.Contains(other))))
                return null;
        }
        return local.Operand;
    }

    /// <summary>The C expression of a list's items at the guard: the hoisted pointer, or the list's own.</summary>
    private string GuardItems(int header, int list) =>
        _loops.CountHolder(header, list) is { } holder
            ? HoistedItemsName(holder, list)
            : $"(froglet_is_reference({CTypeNames.LocalName(list)}) ? froglet_as_list({CTypeNames.LocalName(list)})->items : NULL)";

    /// <summary>The C expression of a list's count at the guard.</summary>
    private static string GuardCount(int list) =>
        $"(froglet_is_reference({CTypeNames.LocalName(list)}) ? froglet_as_list({CTypeNames.LocalName(list)})->count : 0)";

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
