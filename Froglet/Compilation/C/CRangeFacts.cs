using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// The interval each Int local and stack slot can hold, at each instruction of a function, and from it the integer
/// additions, subtractions and multiplications that cannot overflow: their checked form's overflow test is dead, so
/// the emitter writes the plain operator.
/// </summary>
/// <remarks>
/// <para>
/// A forward abstract interpretation over the bytecode, on intervals [lo, hi] of Int64. Constants are exact; a
/// branch on <c>x &lt; y</c> narrows x and y on each side; <c>x % 8</c> is within (-8, 8); a checked operation's
/// result is clamped to Int64, since an operation that overflows fails rather than continuing. Joins take the
/// union, and a join visited more than a few times widens the bounds that are still moving to Int64's, so loops
/// end. What the analysis cannot follow — a call's result, a field, an element — is the whole of Int64.
/// </para>
/// <para>
/// Only locals that nothing but StoreLocal writes are tracked: not captured (a closure could write them), never
/// referenced (a ref could), held as <c>int64_t</c>. A function with a <c>try</c> is not analysed at all, since
/// its handler can be entered from the middle of any protected instruction. On the calls kernel the facts drop two
/// of fib's three overflow checks (<c>n - 1</c> and <c>n - 2</c> under <c>n &gt;= 2</c>) and the one of
/// <c>10 + index % 8</c>.
/// </para>
/// </remarks>
internal sealed class CRangeFacts
{
    private const int WideningVisits = 4;

    private readonly HashSet<int> _safe;

    private CRangeFacts(HashSet<int> safe) => _safe = safe;

    /// <summary>Whether the Add, Subtract or Multiply at <paramref name="index"/> provably cannot overflow Int64.</summary>
    internal bool CannotOverflow(int index) => _safe.Contains(index);

    private readonly record struct Range(long Lo, long Hi)
    {
        internal static readonly Range Top = new(long.MinValue, long.MaxValue);
        internal bool IsEmpty => Lo > Hi;
        internal Range Union(Range other) => new(Math.Min(Lo, other.Lo), Math.Max(Hi, other.Hi));
        internal Range Intersect(Range other) => new(Math.Max(Lo, other.Lo), Math.Min(Hi, other.Hi));

        internal static Range Clamp(Int128 lo, Int128 hi) => new(
            lo < long.MinValue ? long.MinValue : (long)lo,
            hi > long.MaxValue ? long.MaxValue : (long)hi);

        internal static bool Fits(Int128 lo, Int128 hi) => lo >= long.MinValue && hi <= long.MaxValue;
    }

    /// <summary>A comparison of two Int slots, with the locals they were loaded from, if any.</summary>
    private sealed record Condition(OpCode Comparison, Slot Left, Slot Right, bool Negated);

    private readonly record struct Slot(Range Range, int Local, Condition? Condition)
    {
        internal static readonly Slot Unknown = new(Range.Top, -1, null);
    }

    private sealed class State
    {
        internal required Range[] Locals;
        internal required List<Slot> Stack;

        internal State Clone() => new() { Locals = (Range[])Locals.Clone(), Stack = [.. Stack] };
    }

    internal static CRangeFacts Compute(BytecodeModule module, TypedFunction typed)
    {
        FletFunction function = typed.Function;
        int entry = function.EntryPoint;
        int count = typed.EndPoint - entry;
        HashSet<int> safe = [];
        if (count <= 0 || !CTryRegions.Compute(module, function, typed.EndPoint).IsEmpty)
            return new CRangeFacts(safe);

        bool[] tracked = TrackedLocals(module, typed);
        State?[] states = new State?[count];
        int[] visits = new int[count];
        Range[] initial = new Range[function.LocalCount];
        Array.Fill(initial, Range.Top);
        states[0] = new State { Locals = initial, Stack = [] };

        Queue<int> work = new();
        bool[] queued = new bool[count];
        work.Enqueue(0);
        queued[0] = true;
        while (work.Count > 0)
        {
            int offset = work.Dequeue();
            queued[offset] = false;
            if (states[offset] is not { } before || typed.States[offset] is null)
                continue;
            foreach ((int target, State after) in Step(module, typed, tracked, entry + offset, before, safe: null))
            {
                int targetOffset = target - entry;
                if (targetOffset < 0 || targetOffset >= count || typed.States[targetOffset] is null)
                    continue;
                if (!Merge(states, visits, targetOffset, after))
                    continue;
                if (!queued[targetOffset])
                {
                    work.Enqueue(targetOffset);
                    queued[targetOffset] = true;
                }
            }
        }

        // The facts are read off the fixed point, never from an intermediate state of the iteration.
        for (int offset = 0; offset < count; offset++)
        {
            if (states[offset] is { } before && typed.States[offset] is not null)
                _ = Step(module, typed, tracked, entry + offset, before, safe).ToList();
        }
        return new CRangeFacts(safe);
    }

    private static bool[] TrackedLocals(BytecodeModule module, TypedFunction typed)
    {
        FletFunction function = typed.Function;
        bool[] tracked = new bool[function.LocalCount];
        for (int local = 0; local < tracked.Length; local++)
        {
            tracked[local] = local < typed.LocalTypes.Length && typed.LocalTypes[local] is { } type &&
                CValueModel.TryGetCType(module, type) == "int64_t";
        }
        foreach (int captured in function.CapturedLocals)
        {
            if ((uint)captured < (uint)tracked.Length)
                tracked[captured] = false;
        }
        for (int index = function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.CreateLocalReference or OpCode.FreshLocalCell &&
                (uint)instruction.Operand < (uint)tracked.Length)
                tracked[instruction.Operand] = false;
        }
        return tracked;
    }

    /// <summary>Joins <paramref name="incoming"/> into the state at <paramref name="offset"/>; whether it changed.</summary>
    private static bool Merge(State?[] states, int[] visits, int offset, State incoming)
    {
        if (states[offset] is not { } existing)
        {
            states[offset] = incoming;
            visits[offset] = 1;
            return true;
        }
        if (existing.Stack.Count != incoming.Stack.Count)
        {
            // The typed lowering agrees on depths at a join; if it ever did not, know nothing there.
            bool lost = existing.Locals.Any(range => range != Range.Top) ||
                existing.Stack.Any(slot => slot != Slot.Unknown);
            for (int local = 0; local < existing.Locals.Length; local++)
                existing.Locals[local] = Range.Top;
            for (int slot = 0; slot < existing.Stack.Count; slot++)
                existing.Stack[slot] = Slot.Unknown;
            return lost;
        }

        bool widen = ++visits[offset] > WideningVisits;
        bool changed = false;
        for (int local = 0; local < existing.Locals.Length; local++)
        {
            Range merged = Join(existing.Locals[local], incoming.Locals[local], widen);
            if (merged != existing.Locals[local])
            {
                existing.Locals[local] = merged;
                changed = true;
            }
        }
        for (int slot = 0; slot < existing.Stack.Count; slot++)
        {
            Slot old = existing.Stack[slot];
            Slot other = incoming.Stack[slot];
            Range merged = Join(old.Range, other.Range, widen);
            int local = old.Local == other.Local ? old.Local : -1;
            Condition? condition = old.Condition is not null && old.Condition == other.Condition ? old.Condition : null;
            Slot joined = new(merged, local, condition);
            if (joined != old)
            {
                existing.Stack[slot] = joined;
                changed = true;
            }
        }
        return changed;
    }

    private static Range Join(Range existing, Range incoming, bool widen)
    {
        Range union = existing.Union(incoming);
        if (!widen)
            return union;
        return new Range(
            union.Lo < existing.Lo ? long.MinValue : union.Lo,
            union.Hi > existing.Hi ? long.MaxValue : union.Hi);
    }

    /// <summary>
    /// The states after the instruction at <paramref name="index"/>, with the instruction each goes to. With
    /// <paramref name="safe"/>, records the arithmetic that cannot overflow.
    /// </summary>
    private static IEnumerable<(int Target, State After)> Step(BytecodeModule module, TypedFunction typed,
        bool[] tracked, int index, State before, HashSet<int>? safe)
    {
        int entry = typed.Function.EntryPoint;
        Instruction instruction = module.Instructions[index];
        FlowState flow = typed.States[index - entry]!;
        State state = before.Clone();
        List<Slot> stack = state.Stack;
        int next = index + 1;

        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                stack.Add(module.Constants[instruction.Operand] is { Kind: FletValueKind.Integer } constant
                    ? new Slot(new Range(constant.AsInteger(), constant.AsInteger()), -1, null)
                    : Slot.Unknown);
                break;

            case OpCode.LoadLocal:
            {
                int local = instruction.Operand;
                bool known = (uint)local < (uint)tracked.Length && tracked[local];
                stack.Add(known ? new Slot(state.Locals[local], local, null) : Slot.Unknown);
                break;
            }

            case OpCode.StoreLocal:
            {
                if (stack.Count == 0)
                    return Unknown(typed, index, state);
                Slot stored = Pop(stack);
                int local = instruction.Operand;
                if ((uint)local < (uint)tracked.Length && tracked[local])
                {
                    state.Locals[local] = IsInt64(module, flow, flow.Stack.Count - 1) ? stored.Range : Range.Top;
                    Forget(stack, local);
                }
                break;
            }

            case OpCode.Duplicate:
                if (stack.Count == 0)
                    return Unknown(typed, index, state);
                stack.Add(stack[^1]);
                break;

            case OpCode.Pop:
                if (stack.Count == 0)
                    return Unknown(typed, index, state);
                Pop(stack);
                break;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
            {
                if (stack.Count < 2)
                    return Unknown(typed, index, state);
                Slot right = Pop(stack);
                Slot left = Pop(stack);
                bool integers = IsInt64(module, flow, flow.Stack.Count - 2) && IsInt64(module, flow, flow.Stack.Count - 1) &&
                    PushedInt64(module, typed, index);
                stack.Add(new Slot(integers ? Arithmetic(instruction.OpCode, left.Range, right.Range, index, safe) : Range.Top,
                    -1, null));
                break;
            }

            case OpCode.Negate:
            {
                if (stack.Count < 1)
                    return Unknown(typed, index, state);
                Slot operand = Pop(stack);
                bool integer = IsInt64(module, flow, flow.Stack.Count - 1) && PushedInt64(module, typed, index);
                stack.Add(new Slot(integer
                    ? Range.Clamp(-(Int128)operand.Range.Hi, -(Int128)operand.Range.Lo)
                    : Range.Top, -1, null));
                break;
            }

            case OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or OpCode.Equal
                or OpCode.NotEqual:
            {
                if (stack.Count < 2)
                    return Unknown(typed, index, state);
                Slot right = Pop(stack);
                Slot left = Pop(stack);
                bool integers = IsInt64(module, flow, flow.Stack.Count - 2) && IsInt64(module, flow, flow.Stack.Count - 1);
                stack.Add(integers
                    ? new Slot(new Range(0, 1), -1, new Condition(instruction.OpCode, left, right, Negated: false))
                    : Slot.Unknown);
                break;
            }

            case OpCode.Not:
            {
                if (stack.Count < 1)
                    return Unknown(typed, index, state);
                Slot operand = Pop(stack);
                stack.Add(operand.Condition is { } condition
                    ? new Slot(new Range(0, 1), -1, condition with { Negated = !condition.Negated })
                    : Slot.Unknown);
                break;
            }

            case OpCode.ToBoolean:
                break;

            case OpCode.Jump:
                return [(instruction.Operand, state)];

            case OpCode.JumpIfFalse:
            {
                if (stack.Count < 1)
                    return Unknown(typed, index, state);
                Slot condition = Pop(stack);
                List<(int, State)> successors = [];
                if (condition.Condition is not { } test)
                    return [(instruction.Operand, state), (next, state.Clone())];
                State taken = state.Clone();
                if (Refine(taken, test, holds: test.Negated))
                    successors.Add((instruction.Operand, taken));
                if (Refine(state, test, holds: !test.Negated))
                    successors.Add((next, state));
                return successors;
            }

            case OpCode.Return or OpCode.Halt or OpCode.Throw:
                return [];

            case OpCode.CallFlet when (uint)instruction.Operand < (uint)module.Functions.Count:
            {
                // A call pops its arguments and pushes its result; what lies below them is untouched, and no
                // tracked local can be written by it (none is referenced or captured).
                int arguments = module.Functions[instruction.Operand].ParameterCount;
                int depthAfter = DepthAfter(typed, index);
                if (arguments > stack.Count || depthAfter < 0)
                    return Unknown(typed, index, state);
                stack.RemoveRange(stack.Count - arguments, arguments);
                while (stack.Count < depthAfter)
                    stack.Add(Slot.Unknown);
                if (stack.Count != depthAfter)
                    return Unknown(typed, index, state);
                break;
            }

            default:
                return Unknown(typed, index, state);
        }

        return next < typed.EndPoint ? [(next, state)] : [];
    }

    /// <summary>An instruction the analysis does not follow: the locals stay, the stack is unknown.</summary>
    private static IEnumerable<(int, State)> Unknown(TypedFunction typed, int index, State state)
    {
        int depthAfter = DepthAfter(typed, index);
        state.Stack.Clear();
        for (int slot = 0; slot < Math.Max(0, depthAfter); slot++)
            state.Stack.Add(Slot.Unknown);
        int next = index + 1;
        return depthAfter >= 0 && next < typed.EndPoint ? [(next, state)] : [];
    }

    private static int DepthAfter(TypedFunction typed, int index)
    {
        int offset = index + 1 - typed.Function.EntryPoint;
        return offset < typed.States.Length && typed.States[offset] is { } after ? after.Stack.Count : -1;
    }

    private static Slot Pop(List<Slot> stack)
    {
        Slot top = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return top;
    }

    /// <summary>Drops what the stack remembers of <paramref name="local"/>, which was just overwritten.</summary>
    private static void Forget(List<Slot> stack, int local)
    {
        for (int slot = 0; slot < stack.Count; slot++)
        {
            Slot value = stack[slot];
            if (value.Local == local || value.Condition is { } condition &&
                (condition.Left.Local == local || condition.Right.Local == local))
                stack[slot] = new Slot(value.Range, value.Local == local ? -1 : value.Local, null);
        }
    }

    private static bool IsInt64(BytecodeModule module, FlowState flow, int depth) =>
        depth >= 0 && depth < flow.Stack.Count && CValueModel.TryGetCType(module, flow.Stack[depth]) == "int64_t";

    private static bool PushedInt64(BytecodeModule module, TypedFunction typed, int index)
    {
        int offset = index + 1 - typed.Function.EntryPoint;
        return offset < typed.States.Length && typed.States[offset] is { Stack.Count: > 0 } after &&
            CValueModel.TryGetCType(module, after.Stack[^1]) == "int64_t";
    }

    private static Range Arithmetic(OpCode operation, Range left, Range right, int index, HashSet<int>? safe)
    {
        switch (operation)
        {
            case OpCode.Add:
            {
                Int128 lo = (Int128)left.Lo + right.Lo, hi = (Int128)left.Hi + right.Hi;
                if (Range.Fits(lo, hi))
                    safe?.Add(index);
                return Range.Clamp(lo, hi);
            }
            case OpCode.Subtract:
            {
                Int128 lo = (Int128)left.Lo - right.Hi, hi = (Int128)left.Hi - right.Lo;
                if (Range.Fits(lo, hi))
                    safe?.Add(index);
                return Range.Clamp(lo, hi);
            }
            case OpCode.Multiply:
            {
                Int128 a = (Int128)left.Lo * right.Lo, b = (Int128)left.Lo * right.Hi;
                Int128 c = (Int128)left.Hi * right.Lo, d = (Int128)left.Hi * right.Hi;
                Int128 lo = Int128.Min(Int128.Min(a, b), Int128.Min(c, d));
                Int128 hi = Int128.Max(Int128.Max(a, b), Int128.Max(c, d));
                if (Range.Fits(lo, hi))
                    safe?.Add(index);
                return Range.Clamp(lo, hi);
            }
            case OpCode.Remainder when right.Lo == right.Hi && right.Lo != 0 && right.Lo != long.MinValue:
            {
                // C's and .NET's remainder takes the dividend's sign, and is smaller than the divisor in size.
                long bound = Math.Abs(right.Lo) - 1;
                return new Range(left.Lo >= 0 ? 0 : -bound, left.Hi <= 0 ? 0 : bound);
            }
            case OpCode.Divide when right.Lo == right.Hi && right.Lo > 0:
                return new Range(left.Lo / right.Lo, left.Hi / right.Lo);
            default:
                return Range.Top;
        }
    }

    /// <summary>
    /// Narrows the locals a comparison read to the side of the branch where it is <paramref name="holds"/>;
    /// false when that side cannot be reached.
    /// </summary>
    private static bool Refine(State state, Condition condition, bool holds)
    {
        OpCode comparison = holds ? condition.Comparison : Opposite(condition.Comparison);
        Range left = Current(state, condition.Left);
        Range right = Current(state, condition.Right);
        (Range newLeft, Range newRight) = comparison switch
        {
            OpCode.Less => (left.Intersect(new Range(long.MinValue, SafeDecrement(right.Hi))),
                right.Intersect(new Range(SafeIncrement(left.Lo), long.MaxValue))),
            OpCode.LessOrEqual => (left.Intersect(new Range(long.MinValue, right.Hi)),
                right.Intersect(new Range(left.Lo, long.MaxValue))),
            OpCode.Greater => (left.Intersect(new Range(SafeIncrement(right.Lo), long.MaxValue)),
                right.Intersect(new Range(long.MinValue, SafeDecrement(left.Hi)))),
            OpCode.GreaterOrEqual => (left.Intersect(new Range(right.Lo, long.MaxValue)),
                right.Intersect(new Range(long.MinValue, left.Hi))),
            OpCode.Equal => (left.Intersect(right), right.Intersect(left)),
            _ => (left, right)
        };
        if (newLeft.IsEmpty || newRight.IsEmpty)
            return false;
        if (condition.Left.Local >= 0)
            state.Locals[condition.Left.Local] = newLeft;
        if (condition.Right.Local >= 0)
            state.Locals[condition.Right.Local] = newRight;
        return true;
    }

    /// <summary>A side's range now: its local's, when it was loaded from one the stack still vouches for.</summary>
    private static Range Current(State state, Slot side) =>
        side.Local >= 0 ? state.Locals[side.Local].Intersect(side.Range) is { IsEmpty: false } both ? both : side.Range
            : side.Range;

    private static long SafeIncrement(long value) => value == long.MaxValue ? value : value + 1;

    private static long SafeDecrement(long value) => value == long.MinValue ? value : value - 1;

    private static OpCode Opposite(OpCode comparison) => comparison switch
    {
        OpCode.Less => OpCode.GreaterOrEqual,
        OpCode.LessOrEqual => OpCode.Greater,
        OpCode.Greater => OpCode.LessOrEqual,
        OpCode.GreaterOrEqual => OpCode.Less,
        OpCode.Equal => OpCode.NotEqual,
        OpCode.NotEqual => OpCode.Equal,
        _ => comparison
    };
}
