using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Js.Web;

/// <summary>
/// One function (or the module's top-level code) as JavaScript, from the typed lowering the C backend uses.
/// </summary>
/// <remarks>
/// <para>
/// The bytecode is a stack machine. Its stack is kept symbolically: each entry is the JavaScript expression that
/// computes it, so <c>"Count: " + str(count)</c> comes out as one expression. Before any statement (a store, a call
/// whose result is dropped, a jump), the entries still waiting below are evaluated into constants first, so the order
/// of evaluation is the bytecode's. Where paths join, the stack lives in variables <c>s0</c>, <c>s1</c>…
/// </para>
/// <para>
/// Control flow is rebuilt from the jumps, as a WebAssembly stackifier does: a backward jump makes a loop
/// (<c>for(;;)</c>, the jump a <c>continue</c>), a forward jump a labelled block it breaks out of. The blocks are
/// widened until they nest; the bytecode comes from structured source, so they always do, and a function whose jumps
/// would not nest is refused rather than emitted wrong. A block opened by a conditional jump to its own end is an
/// <c>if</c>, and one whose then-part ends by jumping over the next block an <c>if</c>/<c>else</c>.
/// </para>
/// </remarks>
internal sealed class JsFunctionEmitter
{
    private enum RegionKind { Loop, Block, If, Else }

    private sealed class Region(RegionKind kind, int start, int end)
    {
        public RegionKind Kind { get; set; } = kind;
        public int Start { get; set; } = start;
        public int End { get; } = end;
        public int Id { get; set; }
        public bool LabelUsed { get; set; }
        /// <summary>For an If paired with an Else: the else part's end.</summary>
        public Region? Else { get; set; }
        public Region? ThenOf { get; set; }
    }

    private sealed record Val(string Code, bool Atomic, bool Pure, string? Negated = null)
    {
        public string Operand => Atomic ? Code : "(" + Code + ")";

        /// <summary>A concatenation of Strings, which another concatenation takes without parentheses.</summary>
        public bool Concat { get; init; }

        /// <summary>
        /// A Float held as a raw JavaScript number: where the typed lowering proves the value a Float. Anywhere else (a
        /// dynamic value, a list's element, a record's field, a closure's cell) a Float is boxed as <c>$F</c>, so that
        /// it stays apart from an Int with the same value (<c>typeOf</c>, <c>is Int</c>, integer division).
        /// </summary>
        public bool F { get; init; }
    }

    /// <summary>Whether the lowering's type is Float (or a Duration or an Angle, Floats at run time): a raw number.</summary>
    private static bool IsFloat(IlValueType type) =>
        type.IsNumeric && type.NumericType!.CanonicalName is FletTypeFacts.Float or "Float64";

    /// <summary>The value in the representation of <paramref name="type"/>: raw when it is a Float, boxed otherwise.</summary>
    private Val Adjust(Val value, IlValueType type) => IsFloat(type) ? Raw(value) : Dyn(value);

    /// <summary>The value as a raw Float: unboxed, or an Int made a number (an Int is a Float at run time).</summary>
    private Val Raw(Val value) =>
        value.F ? value : Call(_context.Use("fu") + "(" + value.Code + ")") with { F = true };

    /// <summary>The value as a dynamic one: a raw Float boxed, anything else as it is.</summary>
    private Val Dyn(Val value) =>
        value.F ? Call(_context.Use("fb") + "(" + value.Code + ")") : value;

    /// <summary>The representation a local slot holds: a captured one is a cell's dynamic value.</summary>
    private IlValueType StorageOf(int slot) =>
        IsCaptured(slot) ? IlValueType.Dynamic : _typed.LocalTypes[slot] ?? IlValueType.Dynamic;

    private IlValueType GlobalStorageOf(int slot) =>
        (uint)slot < (uint)_typed.GlobalTypes.Length ? _typed.GlobalTypes[slot] ?? IlValueType.Dynamic : IlValueType.Dynamic;

    private static string ConcatOperand(Val value) => value.Concat ? value.Code : value.Operand;

    private readonly JsModuleContext _context;
    private readonly BytecodeModule _module;
    private readonly TypedFunction _typed;
    private readonly int _start;
    private readonly int _end;
    private readonly bool _topLevel;
    private readonly StringBuilder _body = new();
    private readonly List<Val> _stack = [];
    private readonly List<Region> _regions = [];
    private readonly List<Region> _open = [];
    private readonly HashSet<int> _targets = [];
    private int _temps;
    private int _slots;
    private bool _live = true;

    public JsFunctionEmitter(JsModuleContext context, TypedFunction typed, int start, int end, bool topLevel)
    {
        _context = context;
        _module = context.Module;
        _typed = typed;
        _start = start;
        _end = end;
        _topLevel = topLevel;
    }

    private FletFunction Function => _typed.Function;

    /// <summary>The function's body statements (the declarations of its variables first).</summary>
    public string EmitBody()
    {
        FindRegions();
        for (int pc = _start; pc < _end; pc++)
        {
            CloseRegionsAt(pc);
            if (!Reachable(pc))
            {
                _live = false;
                continue;
            }
            bool target = _targets.Contains(pc);
            List<Region> opening = _regions.Where(region => region.Start == pc && region.Kind is RegionKind.Loop or RegionKind.Block)
                .ToList();
            if (target || opening.Count > 0)
            {
                if (_live)
                    Flush(pc);
                foreach (Region region in opening)
                {
                    _body.Append(Label(region));
                    _body.Append(region.Kind == RegionKind.Loop ? "for(;;){\n" : "{\n");
                    _open.Add(region);
                }
                ResetToSlots(pc);
            }
            _live = true;
            try
            {
                Instruction instruction = _module.Instructions[pc];
                Emit(pc, instruction);
                // The value an instruction leaves on top takes the representation its type has there: a Float the
                // lowering proves is raw, any other value dynamic (a Float read from a list or a cell is unboxed).
                if (_live && _stack.Count > 0 && pc + 1 < _end && Reachable(pc + 1) &&
                    instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse or OpCode.Return or OpCode.Halt) &&
                    State(pc + 1).Stack.Count == _stack.Count)
                {
                    _stack[^1] = Adjust(_stack[^1], TypeAt(pc + 1, 0));
                }
            }
            catch (JsUnsupportedException exception)
            {
                exception.Instruction ??= _module.Instructions[pc];
                throw;
            }
        }
        CloseRegionsAt(_end);
        if (_open.Count > 0)
            throw Unsupported("FLETJS009", "the control flow of this function could not be rebuilt in JavaScript");

        StringBuilder declarations = new();
        List<string> variables = [];
        if (!_topLevel)
        {
            for (int local = Function.ParameterCount; local < Function.LocalCount; local++)
            {
                if (!IsCaptured(local))
                    variables.Add("l" + local.ToString(CultureInfo.InvariantCulture));
            }
            // A captured variable lives in a cell, as on the virtual machine: the closures made here hold the cell, and
            // a parameter starts its cell with the argument.
            foreach (int local in Function.CapturedLocals.Order())
            {
                string slot = local.ToString(CultureInfo.InvariantCulture);
                // A cell holds a dynamic value: a Float parameter is boxed into it.
                string initial = local >= Function.ParameterCount
                    ? "null"
                    : local < _typed.ParameterTypes.Length && IsFloat(_typed.ParameterTypes[local])
                        ? _context.Use("fb") + "(l" + slot + ")"
                        : "l" + slot;
                variables.Add("c" + slot + "={v:" + initial + "}");
            }
        }
        for (int slot = 0; slot < _slots; slot++)
            variables.Add("s" + slot.ToString(CultureInfo.InvariantCulture));
        if (variables.Count > 0)
            declarations.Append("let ").Append(string.Join(',', variables)).Append(";\n");

        string body = _body.ToString();
        foreach (Region region in _regions)
        {
            string placeholder = Placeholder(region);
            body = body.Replace(placeholder, region.LabelUsed ? LabelName(region) + ":" : "", StringComparison.Ordinal);
        }
        return declarations + body;
    }

    // ───────────────────────────── control flow ─────────────────────────────

    /// <summary>TypedFunction.States is indexed from the function's entry point (the top-level code's is 0).</summary>
    private bool Reachable(int pc) => _typed.States[pc - _typed.Function.EntryPoint] is not null;

    private FlowState State(int pc) => _typed.States[pc - _typed.Function.EntryPoint]
        ?? throw new InvalidOperationException($"Instruction {pc} is unreachable.");

    private void FindRegions()
    {
        Dictionary<int, int> loopEnds = [];
        Dictionary<int, List<int>> forward = [];
        for (int pc = _start; pc < _end; pc++)
        {
            if (!Reachable(pc))
                continue;
            Instruction instruction = _module.Instructions[pc];
            if (instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse))
                continue;
            int target = instruction.Operand;
            if (target < _start || target > _end)
                throw Unsupported("FLETJS009", "a jump leaves the function");
            _targets.Add(target);
            if (target <= pc)
            {
                loopEnds[target] = Math.Max(loopEnds.GetValueOrDefault(target, pc + 1), pc + 1);
            }
            else
            {
                if (!forward.TryGetValue(target, out List<int>? sources))
                    forward[target] = sources = [];
                sources.Add(pc);
            }
        }

        foreach ((int header, int end) in loopEnds)
            _regions.Add(new Region(RegionKind.Loop, header, end));
        foreach ((int target, List<int> sources) in forward)
        {
            // A jump to the end of the loop it is in is that loop's break; it needs no block.
            if (sources.All(source => _regions.Any(loop => loop.Kind == RegionKind.Loop && loop.End == target &&
                    loop.Start <= source)))
                continue;
            // A jump to the next instruction needs nothing either.
            if (sources.All(source => source + 1 == target))
                continue;
            _regions.Add(new Region(RegionKind.Block, sources.Min(), target));
        }

        // Widen blocks until every two regions nest: a block crossed by a region that starts before it starts with
        // it; a block that a later block crosses is taken into that one.
        bool changed = true;
        int rounds = 0;
        while (changed)
        {
            changed = false;
            if (++rounds > 10_000)
                throw Unsupported("FLETJS009", "the control flow of this function could not be rebuilt in JavaScript");
            foreach (Region a in _regions)
            {
                foreach (Region b in _regions)
                {
                    if (ReferenceEquals(a, b) || !(a.Start < b.Start && b.Start < a.End && a.End < b.End))
                        continue;
                    // a starts first and ends inside b: b must contain a.
                    if (b.Kind == RegionKind.Block)
                    {
                        b.Start = a.Start;
                        changed = true;
                    }
                    else
                    {
                        throw Unsupported("FLETJS009", "the control flow of this function could not be rebuilt in JavaScript");
                    }
                }
            }
        }

        // Outer first: earlier start, then later end, then a block around a loop of the same extent.
        _regions.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start)
            : a.End != b.End ? b.End.CompareTo(a.End)
            : (a.Kind == RegionKind.Block ? 0 : 1).CompareTo(b.Kind == RegionKind.Block ? 0 : 1));
        for (int index = 0; index < _regions.Count; index++)
            _regions[index].Id = index;

        FindConditionals(forward);
    }

    /// <summary>Blocks that are if statements, and pairs that are if/else.</summary>
    private void FindConditionals(Dictionary<int, List<int>> forward)
    {
        foreach (Region block in _regions.Where(region => region.Kind == RegionKind.Block))
        {
            Instruction first = _module.Instructions[block.Start];
            if (first.OpCode != OpCode.JumpIfFalse || first.Operand != block.End)
                continue;
            // Nothing else may open at the same instruction inside it: it opens after the condition, they before.
            if (_regions.Any(other => !ReferenceEquals(other, block) && other.Start == block.Start &&
                    other.Id > block.Id))
                continue;
            block.Kind = RegionKind.If;
        }

        foreach (Region then in _regions.Where(region => region.Kind == RegionKind.If))
        {
            int t = then.End;
            Instruction last = _module.Instructions[t - 1];
            if (last.OpCode != OpCode.Jump || last.Operand <= t || !Reachable(t - 1) ||
                forward.GetValueOrDefault(t)?.Count != 1)
                continue;
            int u = last.Operand;
            // The block that jump breaks out of: it starts with the if, and nothing lies between them.
            Region? outer = _regions.FirstOrDefault(region => region.Kind == RegionKind.Block && region.Start == then.Start &&
                region.End == u && region.Id == then.Id - 1);
            if (outer is null)
                continue;
            outer.Kind = RegionKind.Else;
            then.Else = outer;
            outer.ThenOf = then;
        }
    }

    private static string Placeholder(Region region) => "\u0001" + region.Id.ToString(CultureInfo.InvariantCulture) + "\u0002";

    private static string LabelName(Region region) => "L" + region.Id.ToString(CultureInfo.InvariantCulture);

    private static string Label(Region region) => Placeholder(region);

    private void CloseRegionsAt(int pc)
    {
        bool closed = false;
        while (_open.Count > 0 && _open[^1].End == pc)
        {
            Region region = _open[^1];
            if (_live)
                Flush(pc);
            switch (region.Kind)
            {
                case RegionKind.Loop:
                    if (_live)
                        _body.Append("break;\n");
                    _body.Append("}\n");
                    break;
                case RegionKind.If when region.Else is not null:
                    // The then-part's jump over the else part was taken as its end.
                    _open.RemoveAt(_open.Count - 1);
                    _body.Append("}else{\n");
                    ResetToSlots(pc);
                    _live = true;
                    continue;
                default:
                    _body.Append("}\n");
                    break;
            }
            _open.RemoveAt(_open.Count - 1);
            closed = true;
        }
        if (closed && pc < _end && Reachable(pc))
        {
            ResetToSlots(pc);
            _live = true;
        }
    }

    /// <summary>The statement that jumps to <paramref name="target"/> from <paramref name="pc"/>, or "" for none.</summary>
    private string JumpTo(int pc, int target, bool conditional)
    {
        if (target <= pc)
        {
            for (int index = _open.Count - 1; index >= 0; index--)
            {
                Region region = _open[index];
                if (region.Kind == RegionKind.Loop && region.Start == target)
                {
                    if (!conditional && pc == region.End - 1)
                        return "";
                    return InnermostLoop() == region ? "continue;" : Labelled("continue", region);
                }
            }
            throw Unsupported("FLETJS009", "a backward jump to no loop");
        }
        if (target == pc + 1)
            return "";
        for (int index = _open.Count - 1; index >= 0; index--)
        {
            Region region = _open[index];
            if (region.End != target)
                continue;
            if (region.Kind == RegionKind.Loop)
                return InnermostLoop() == region ? "break;" : Labelled("break", region);
            return Labelled("break", region);
        }
        throw Unsupported("FLETJS009", "the control flow of this function could not be rebuilt in JavaScript");
    }

    private Region? InnermostLoop()
    {
        for (int index = _open.Count - 1; index >= 0; index--)
        {
            if (_open[index].Kind == RegionKind.Loop)
                return _open[index];
        }
        return null;
    }

    private static string Labelled(string keyword, Region region)
    {
        region.LabelUsed = true;
        return keyword + " " + LabelName(region) + ";";
    }

    // ───────────────────────────── the symbolic stack ─────────────────────────────

    private void Push(Val value) => _stack.Add(value);

    private Val Pop()
    {
        if (_stack.Count == 0)
            throw new InvalidOperationException("The web backend's stack is empty.");
        Val value = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        return value;
    }

    private Val[] PopMany(int count)
    {
        Val[] values = new Val[count];
        for (int index = count - 1; index >= 0; index--)
            values[index] = Pop();
        return values;
    }

    /// <summary>Every entry that is not a constant or a literal is evaluated into a constant, bottom first.</summary>
    private void MaterializeAll()
    {
        for (int index = 0; index < _stack.Count; index++)
        {
            Val value = _stack[index];
            // A slot read in its own place stays: only Flush writes a slot, and it writes slot i from entry i.
            if (value.Pure || value.Code == "s" + index.ToString(CultureInfo.InvariantCulture))
                continue;
            string temp = "t" + (_temps++).ToString(CultureInfo.InvariantCulture);
            _body.Append("const ").Append(temp).Append('=').Append(value.Code).Append(";\n");
            _stack[index] = new Val(temp, true, true, value.Negated is null ? null : "!" + temp) { F = value.F };
        }
    }

    /// <summary>A statement, after the entries still on the stack are evaluated (the bytecode's order).</summary>
    private void Statement(string code)
    {
        MaterializeAll();
        _body.Append(code).Append(";\n");
    }

    /// <summary>
    /// The stack into the slot variables, as a jump or a join expects it; each entry in the representation it has at
    /// <paramref name="target"/> (a Float raw there, or boxed where the join widened it), when that is known.
    /// </summary>
    private void Flush(int? target = null)
    {
        MaterializeAll();
        List<IlValueType>? types = target is { } at && at >= _start && at < _end && Reachable(at) &&
            State(at).Stack.Count == _stack.Count
                ? State(at).Stack
                : null;
        for (int index = 0; index < _stack.Count; index++)
        {
            string slot = "s" + index.ToString(CultureInfo.InvariantCulture);
            _slots = Math.Max(_slots, index + 1);
            Val value = types is null ? _stack[index] : Adjust(_stack[index], types[index]);
            if (value.Code != slot)
                _body.Append(slot).Append('=').Append(value.Code).Append(";\n");
        }
    }

    private void ResetToSlots(int pc)
    {
        _stack.Clear();
        List<IlValueType> types = State(pc).Stack;
        for (int index = 0; index < types.Count; index++)
        {
            _slots = Math.Max(_slots, index + 1);
            _stack.Add(new Val("s" + index.ToString(CultureInfo.InvariantCulture), true, false) { F = IsFloat(types[index]) });
        }
    }

    /// <summary>The kind of the stack entry <paramref name="fromTop"/> below the top before instruction <paramref name="pc"/>.</summary>
    private (JsKind Kind, int Definition) KindAt(int pc, int fromTop)
    {
        List<IlValueType> stack = State(pc).Stack;
        return _context.Types.KindOf(stack[stack.Count - 1 - fromTop]);
    }

    private IlValueType TypeAt(int pc, int fromTop)
    {
        List<IlValueType> stack = State(pc).Stack;
        return stack[stack.Count - 1 - fromTop];
    }

    private static Val Expr(string code) => new(code, false, false);

    private static Val Call(string code) => new(code, true, false);

    private static Val Literal(string code) => new(code, !code.StartsWith('-'), true);

    private static Val Bool(string code, string negated) => new(code, false, false, negated);

    /// <summary>Arguments for a runtime helper or a JavaScript call, which take dynamic values: a raw Float is boxed.</summary>
    private string Args(IEnumerable<Val> values) => string.Join(',', values.Select(value => Dyn(value).Code));

    // ───────────────────────────── instructions ─────────────────────────────

    private void Emit(int pc, Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                Push(Constant(_module.Constants[instruction.Operand]));
                break;
            case OpCode.LoadGlobal:
                Push(new Val(Global(instruction.Operand), true, false) { F = IsFloat(GlobalStorageOf(instruction.Operand)) });
                break;
            case OpCode.StoreGlobal:
                Statement(Global(instruction.Operand) + "=" + Adjust(Pop(), GlobalStorageOf(instruction.Operand)).Code);
                break;
            case OpCode.LoadLocal:
                Push(new Val(Local(instruction.Operand), true, false) { F = IsFloat(StorageOf(instruction.Operand)) });
                break;
            case OpCode.StoreLocal:
                Statement(Local(instruction.Operand) + "=" + Adjust(Pop(), StorageOf(instruction.Operand)).Code);
                break;
            // A struct is copied, as the virtual machine copies it; nothing else is, so a module without structs
            // emits nothing.
            case OpCode.CopyValue:
                if (_module.Classes.Any(definition => definition.IsStruct))
                    Push(Call(_context.Use("sv") + "(" + Pop().Code + ")"));
                break;
            case OpCode.Duplicate:
            {
                if (!_stack[^1].Pure)
                    MaterializeAll();
                Push(_stack[^1]);
                break;
            }
            case OpCode.Pop:
            {
                Val value = Pop();
                if (!value.Pure && !IsName(value.Code))
                    Statement(value.Code);
                break;
            }
            case OpCode.CheckType:
            case OpCode.CastType:
            {
                string typeName = ConstantText(instruction.Operand);
                if (_context.Types.Satisfies(TypeAt(pc, 0), typeName))
                    break;
                Val value = Dyn(Pop());
                Push(Call(_context.Check(value.Code, typeName, instruction.OpCode == OpCode.CheckType ? "FLET2005" : "FLET2012")));
                break;
            }
            case OpCode.TypeIs:
            {
                string typeName = ConstantText(instruction.Operand);
                Val value = Dyn(Pop());
                string test = _context.Predicate(typeName) + "(" + value.Code + ")";
                Push(Bool(test, "!" + test));
                break;
            }
            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
                EmitArithmetic(pc, instruction.OpCode);
                break;
            case OpCode.Negate:
            {
                (JsKind kind, _) = KindAt(pc, 0);
                Val value = Pop();
                if (value.F)
                {
                    Push(Expr("-" + value.Operand) with { F = true });
                    break;
                }
                value = Dyn(value);
                Push(Call(kind == JsKind.Int
                    ? _context.Use("n") + "(" + value.Code + ")"
                    : _context.Use("N0") + "(" + value.Code + ")"));
                break;
            }
            case OpCode.Not:
            {
                (JsKind kind, _) = KindAt(pc, 0);
                Val value = Pop();
                Push(Not(value, kind));
                break;
            }
            case OpCode.ToBoolean:
            {
                (JsKind kind, _) = KindAt(pc, 0);
                if (kind != JsKind.Bool)
                {
                    Val value = Pop();
                    if (value.F)
                    {
                        Push(Bool(value.Operand + "!==0", value.Operand + "===0"));
                        break;
                    }
                    string test = _context.Use("t") + "(" + value.Code + ")";
                    Push(Bool(test, "!" + test));
                }
                break;
            }
            case OpCode.Equal or OpCode.NotEqual:
                EmitEquality(pc, instruction.OpCode == OpCode.Equal);
                break;
            case OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual:
                EmitComparison(pc, instruction.OpCode);
                break;
            case OpCode.Jump:
            {
                Flush();
                // The then-part's last jump, over the else part, is the else itself: nothing to write.
                bool elseJump = _open.Count > 0 && _open[^1] is { Kind: RegionKind.If, Else: { } other } then &&
                    then.End == pc + 1 && other.End == instruction.Operand;
                if (!elseJump)
                {
                    string jump = JumpTo(pc, instruction.Operand, conditional: false);
                    if (jump.Length > 0)
                        _body.Append(jump).Append('\n');
                }
                _live = false;
                break;
            }
            case OpCode.JumpIfFalse:
                EmitConditional(pc, instruction);
                break;
            case OpCode.CallFlet:
                EmitCall(pc, instruction);
                break;
            case OpCode.CallNative:
                EmitNative(pc, instruction);
                break;
            case OpCode.GetNativeProperty:
                EmitMember(pc, ConstantText(instruction.Operand), 0, property: true);
                break;
            case OpCode.CallNativeMethod:
                EmitMember(pc, ConstantText(instruction.Operand), instruction.Operand2, property: false);
                break;
            case OpCode.CreateList:
                Push(Literal("[" + Args(PopMany(instruction.Operand)) + "]") with { Pure = false });
                break;
            case OpCode.CreateMap:
            {
                Val[] values = PopMany(instruction.Operand * 2);
                StringBuilder entries = new();
                for (int index = 0; index < values.Length; index += 2)
                {
                    if (index > 0)
                        entries.Append(',');
                    entries.Append('[').Append(Dyn(values[index]).Code).Append(',').Append(Dyn(values[index + 1]).Code).Append(']');
                }
                Push(Call(_context.Use("M") + "([" + entries + "])"));
                break;
            }
            case OpCode.GetIndex:
            {
                Val[] values = PopMany(2);
                Push(Call(_context.Use("gi") + "(" + Args(values) + ")"));
                break;
            }
            case OpCode.SetIndex:
            {
                Val[] values = PopMany(3);
                Push(Call(_context.Use("si") + "(" + Args(values) + ")"));
                break;
            }
            case OpCode.CreateIndexReference:
            {
                Val[] values = PopMany(2);
                Push(Call(_context.Use("xr") + "(" + Args(values) + ")"));
                break;
            }
            case OpCode.CreateLocalReference:
            {
                Push(new Val(Reference(Local(instruction.Operand), IsFloat(StorageOf(instruction.Operand))), true, false));
                break;
            }
            case OpCode.CreateGlobalReference:
            {
                Push(new Val(Reference(Global(instruction.Operand), IsFloat(GlobalStorageOf(instruction.Operand))), true, false));
                break;
            }
            case OpCode.LoadReference:
                Push(Call(Pop().Operand + ".g()"));
                break;
            case OpCode.StoreReference or OpCode.StoreReferenceDiscard:
            {
                Val value = Dyn(Pop());
                Val reference = Pop();
                string store = reference.Operand + ".s(" + value.Code + ")";
                if (instruction.OpCode == OpCode.StoreReference)
                    Push(Call(store));
                else
                    Statement(store);
                break;
            }
            case OpCode.GetIterationVersion:
                Push(Call(_context.Use("iv") + "(" + Pop().Code + ")"));
                break;
            case OpCode.GetIterationCount:
                Push(Call(_context.Use("ic") + "(" + Args(PopMany(2)) + ")"));
                break;
            case OpCode.GetIterationItem:
                Push(Call(_context.Use("ii") + "(" + Args(PopMany(3)) + ")"));
                break;
            case OpCode.GetIterationValue:
                Push(Call(_context.Use("iw") + "(" + Args(PopMany(3)) + ")"));
                break;
            case OpCode.CheckRangeStep:
                Push(Call(_context.Use("rs") + "(" + Pop().Code + ")"));
                break;
            case OpCode.MakeRecord:
                EmitMakeRecord(pc, instruction);
                break;
            case OpCode.GetRecordField:
                // A record's struct field is read as a copy (the virtual machine's GetRecordField copies it).
                if (_module.Classes.Any(definition => definition.IsStruct))
                    Push(Call(_context.Use("sv") + "(" + Pop().Operand + ".v[" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "])"));
                else
                    Push(new Val(Pop().Operand + ".v[" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "]", true, false));
                break;
            case OpCode.UpdateRecordField:
            {
                Val[] values = PopMany(2);
                Push(Call(_context.Use("ru") + "(" + values[0].Code + "," +
                    instruction.Operand.ToString(CultureInfo.InvariantCulture) + "," + Dyn(values[1]).Code + ")"));
                break;
            }
            case OpCode.CopyRecord:
            {
                _context.Use("R");
                Val record = Pop();
                Push(Call("new $R(" + record.Operand + ".d," + record.Operand + ".v.slice())"));
                break;
            }
            case OpCode.MakeEnum:
                EmitMakeEnum(instruction);
                break;
            case OpCode.IsEnumVariant:
            {
                string definition = _context.Enum(instruction.Operand);
                Val subject = Pop();
                if (!subject.Pure)
                {
                    Push(subject);
                    MaterializeAll();
                    subject = Pop();
                }
                string test = $"({subject.Code} instanceof $N&&{subject.Code}.d==={definition}&&{subject.Code}.k==={instruction.Operand2})";
                Push(new Val(test, true, false, "!" + test));
                break;
            }
            case OpCode.GetEnumPayload:
                Push(Call(_context.Use("np") + "(" + Pop().Code + "," + instruction.Operand.ToString(CultureInfo.InvariantCulture) + ")"));
                break;
            case OpCode.Return:
            {
                Val value = Pop();
                string? returnType = Function.RuntimeReturnTypeName ?? Function.ReturnTypeName;
                if (!_topLevel && returnType is not null && returnType != FletTypeFacts.Void &&
                    !_context.Types.Satisfies(TypeAt(pc, 0), returnType))
                {
                    value = Call(_context.Check(Dyn(value).Code, returnType, "FLET2006"));
                }
                // Returned in the representation the function's callers take (CallFlet): a Float return raw.
                string code = _topLevel ? Dyn(value).Code : Adjust(value, _typed.ReturnType).Code;
                Statement("return " + code);
                _live = false;
                break;
            }
            case OpCode.Halt:
                _live = false;
                break;
            case OpCode.MakeClosure:
                EmitMakeClosure(instruction.Operand);
                break;
            case OpCode.LoadUpvalue:
                Push(new Val("u" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + ".v", true, false));
                break;
            case OpCode.StoreUpvalue:
                Statement("u" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + ".v=" + Dyn(Pop()).Code);
                break;
            case OpCode.CreateUpvalueReference:
            {
                string cell = "u" + instruction.Operand.ToString(CultureInfo.InvariantCulture);
                Push(new Val("({g:()=>" + cell + ".v,s:x=>" + cell + ".v=x})", true, false));
                break;
            }
            case OpCode.FreshLocalCell:
            {
                if (!IsCaptured(instruction.Operand))
                    break;
                string cell = "c" + instruction.Operand.ToString(CultureInfo.InvariantCulture);
                Statement(cell + "={v:" + cell + ".v}");
                break;
            }
            case OpCode.CallValue:
            {
                int count = instruction.Operand2;
                Val[] values = PopMany(count);
                Val target = Pop();
                Push(Call(_context.Use("cv") + "(" + target.Code + "," + count.ToString(CultureInfo.InvariantCulture) + ")(" +
                    Args(values) + ")"));
                break;
            }
            // An error made and thrown (panic, assert, throw Error(...)) with no try to catch it: the page's call fails
            // with the error's code and message, as the virtual machine's run fails. try and catch stay refused.
            case OpCode.CreateError when instruction.Operand is 1 or 2:
            {
                Val message = Dyn(Pop());
                Val code = instruction.Operand == 2 ? Dyn(Pop()) : Literal(JsText.Quote("FLET4000"));
                Push(Call(_context.Use("er") + "(" + code.Code + "," + message.Code + ")"));
                break;
            }
            case OpCode.Throw when instruction.Operand == 0:
                Statement(_context.Use("th") + "(" + Dyn(Pop()).Code + ")");
                _live = false;
                break;
            // Classes: an instance is a $O, its class's definition (O<id>: name, the names it is assignable to,
            // its fields' defaults, its methods) and its fields in an array, as the virtual machine's object is.
            case OpCode.CreateObject:
                Push(Call("new " + _context.Use("O") + "(" + _context.Class(instruction.Operand) + ")"));
                break;
            case OpCode.GetObjectField:
                Push(new Val(Pop().Operand + ".f[" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "]", true, false));
                break;
            case OpCode.SetObjectField or OpCode.InitializeObjectField:
                EmitSetObjectField(pc, instruction);
                break;
            case OpCode.CallObjectMethod:
                EmitObjectMethodCall(pc, instruction);
                break;
            // list[a:b:step]: a new list, the bounds normalized as the virtual machine normalizes them.
            case OpCode.SliceList:
                Push(Call(_context.Use("ls") + "(" + Args(PopMany(4)) + ")"));
                break;
            // `this.x = …`, `this.x += …`: a reference to the field, its object evaluated once.
            case OpCode.CreateObjectFieldReference:
                Push(Call(_context.Use("or") + "(" + Pop().Code + "," + instruction.Operand.ToString(CultureInfo.InvariantCulture) + ")"));
                break;
            default:
                throw Unsupported("FLETJS002", WhatIsRefused(instruction.OpCode));
        }
    }

    /// <summary>
    /// A reference to a variable: a getter and a setter of dynamic values (a raw Float variable boxed out, unboxed in),
    /// in parentheses, since a statement that starts with a brace is a block.
    /// </summary>
    private string Reference(string variable, bool rawFloat) => rawFloat
        ? "({g:()=>" + _context.Use("fb") + "(" + variable + "),s:x=>" + variable + "=" + _context.Use("fu") + "(x)})"
        : "({g:()=>" + variable + ",s:x=>" + variable + "=x})";

    private static string WhatIsRefused(OpCode opCode) => opCode switch
    {
        OpCode.FreshGlobalCell => "a closure made in a loop of the module's top-level code is not in the web build yet: " +
            "make it in a function",
        OpCode.EnterTry or OpCode.LeaveTry or OpCode.LeaveCatch or OpCode.Throw or OpCode.CreateError =>
            "try and catch are not in the web build yet (an uncaught throw, panic and assert are)",
        OpCode.CreateObject or OpCode.GetObjectField or OpCode.SetObjectField or OpCode.InitializeObjectField
            or OpCode.CallObjectMethod or OpCode.CreateObjectFieldReference =>
            "classes and structs are not in the web build yet: use records",
        OpCode.CallExtern => "extern functions (C libraries) cannot run in a browser",
        OpCode.CreateFuture or OpCode.CompleteFuture or OpCode.CompletedFuture or OpCode.FutureThen =>
            "async functions are not in the web build yet",
        OpCode.CreateCollection => "Set, Deque, PriorityQueue and the sorted and persistent collections are not in the web build yet: use List and Map",
        OpCode.SliceList => "list slices are not in the web build yet",
        _ => $"the bytecode operation {opCode} is not in the web build yet"
    };

    private Val Constant(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer => Literal(JsText.Int(value.AsInteger())),
        FletValueKind.String => Literal(JsText.Quote(value.AsString())),
        FletValueKind.Bool => new Val(value.AsBoolean() ? "true" : "false", true, true, value.AsBoolean() ? "false" : "true"),
        FletValueKind.Null => Literal("null"),
        FletValueKind.Float => Literal(JsText.Float(value.AsFloat())) with { F = true },
        _ => throw Unsupported("FLETJS002", $"a constant of kind {value.Kind} is not in the web build yet")
    };

    private string ConstantText(int index) => _module.Constants[index].AsString();

    private string Local(int slot)
    {
        if (_topLevel)
            throw Unsupported("FLETJS002", "a local variable in the module's top-level code");
        return IsCaptured(slot)
            ? "c" + slot.ToString(CultureInfo.InvariantCulture) + ".v"
            : "l" + slot.ToString(CultureInfo.InvariantCulture);
    }

    private bool IsCaptured(int slot) => !_topLevel && Function.CapturedLocals.Contains(slot);

    /// <summary>
    /// MakeClosure: a JavaScript function holding the cells the closure captures, taking exactly the function's
    /// parameters and checking each against its declared type, as the virtual machine checks a function value's
    /// arguments on entering it. A function that captures nothing is made once (its value keeps one identity, so that
    /// <c>removeEventListener("click", onClick)</c> finds what <c>addEventListener("click", onClick)</c> added).
    /// </summary>
    private void EmitMakeClosure(int id)
    {
        FletFunction callee = _module.Functions[id];
        List<string> cells = [];
        foreach (FletCapture capture in callee.Captures)
        {
            string slot = capture.Slot.ToString(CultureInfo.InvariantCulture);
            cells.Add(capture.Source switch
            {
                FletCaptureSource.Local => "c" + slot,
                FletCaptureSource.Upvalue => "u" + slot,
                _ => _context.GlobalCell(capture.Slot)
            });
        }
        List<string> parameters = [];
        // The cells are taken now, not when the closure runs: a loop's fresh cell (FreshLocalCell) replaces the
        // variable that names it, and each closure keeps its own.
        List<string> held = cells.Select((_, index) => "k" + index.ToString(CultureInfo.InvariantCulture)).ToList();
        List<string> arguments = [.. held];
        _context.Functions.TryGetValue(id, out TypedFunction? typedCallee);
        for (int index = 0; index < callee.ParameterCount; index++)
        {
            string name = "a" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(name);
            FletParameterInfo parameter = callee.Parameters[index];
            string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            string argument = parameter.IsReference || typeName is null || typeName == FletTypeFacts.Any + "?"
                ? name
                : _context.Check(name, typeName, "FLET2005");
            // A function value takes dynamic values; a Float parameter of its body takes a raw number.
            if (typedCallee is not null && index < typedCallee.ParameterTypes.Length && IsFloat(typedCallee.ParameterTypes[index]))
                argument = _context.Use("fu") + "(" + argument + ")";
            arguments.Add(argument);
        }
        string call = FunctionName(id) + "(" + string.Join(',', arguments) + ")";
        // ...and gives a dynamic value back: a Float result boxed.
        if (typedCallee is not null && IsFloat(typedCallee.ReturnType))
            call = _context.Use("fb") + "(" + call + ")";
        string wrapper = "(" + string.Join(',', parameters) + ")=>" + call;
        if (callee.Captures.Count == 0)
        {
            string cached = _context.FunctionValue(id);
            Push(new Val("(" + cached + "||(" + cached + "=" + wrapper + "))", true, false));
            return;
        }
        Push(new Val("((" + string.Join(',', held) + ")=>" + wrapper + ")(" + string.Join(',', cells) + ")", true, false));
    }

    private static string Global(int slot) => "g" + slot.ToString(CultureInfo.InvariantCulture);

    private static bool IsName(string code) => code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$');

    private Val Not(Val value, JsKind kind)
    {
        if (value.Negated is not null)
            return Bool(value.Negated, value.Code);
        if (kind == JsKind.Bool)
            return Bool("!" + value.Operand, value.Code);
        // A Float is falsy only at zero (NaN is truthy, as on the virtual machine).
        if (value.F)
            return Bool(value.Operand + "===0", value.Operand + "!==0");
        string test = _context.Use("t") + "(" + value.Code + ")";
        return Bool("!" + test, test);
    }

    private void EmitArithmetic(int pc, OpCode opCode)
    {
        (JsKind left, _) = KindAt(pc, 1);
        (JsKind right, _) = KindAt(pc, 0);
        Val[] values = PopMany(2);
        if (opCode == OpCode.Add && left == JsKind.String && right == JsKind.String)
        {
            // Concatenation of two Strings is associative: a chain needs no parentheses.
            Push(new Val(ConcatOperand(values[0]) + "+" + ConcatOperand(values[1]), false, false) { Concat = true });
            return;
        }
        string symbol = opCode switch
        {
            OpCode.Add => "+",
            OpCode.Subtract => "-",
            OpCode.Multiply => "*",
            OpCode.Divide => "/",
            _ => "%"
        };
        if (left == JsKind.Int && right == JsKind.Int)
        {
            string helper = opCode switch
            {
                OpCode.Add => "a",
                OpCode.Subtract => "s",
                OpCode.Multiply => "m",
                OpCode.Divide => "d",
                _ => "r"
            };
            Push(Call(_context.Use(helper) + "(" + Args(values) + ")"));
            return;
        }
        // A Float with a Float or an Int: IEEE arithmetic on numbers, as the virtual machine computes in doubles; a
        // division or a remainder by zero (either zero) fails with FLET2002 there too.
        if ((values[0].F || values[1].F) && left is JsKind.Int or JsKind.Float && right is JsKind.Int or JsKind.Float)
        {
            string a = FloatOperand(values[0], left);
            string b = FloatOperand(values[1], right);
            Push(opCode switch
            {
                OpCode.Divide => Call(_context.Use("fd") + "(" + a + "," + b + ")") with { F = true },
                OpCode.Remainder => Call(_context.Use("fr") + "(" + a + "," + b + ")") with { F = true },
                _ => Expr(a + symbol + b) with { F = true }
            });
            return;
        }
        Push(Call(_context.Use("X") + "(\"" + symbol + "\"," + Dyn(values[0]).Code + "," + Dyn(values[1]).Code + ")"));
    }

    /// <summary>An operand of Float arithmetic: a raw Float as it is, an Int as a number (a BigInt one converted).</summary>
    private string FloatOperand(Val value, JsKind kind)
    {
        if (value.F)
            return value.Operand;
        // An Int literal is a safe number already.
        if (value.Pure && value.Code.All(c => char.IsAsciiDigit(c)))
            return value.Code;
        return kind == JsKind.Int ? _context.Use("fi") + "(" + value.Code + ")" : Raw(value).Operand;
    }

    private void EmitEquality(int pc, bool equal)
    {
        (JsKind left, _) = KindAt(pc, 1);
        (JsKind right, _) = KindAt(pc, 0);
        Val[] values = PopMany(2);
        // A Float equals a number of the same value, an Int included, and NaN equals NaN, as the virtual machine's
        // FletValue.Equals has it.
        if (values[0].F || values[1].F)
        {
            string floats = _context.Use("fq") + "(" + values[0].Code + "," + values[1].Code + ")";
            Push(equal ? Bool(floats, "!" + floats) : Bool("!" + floats, floats));
            return;
        }
        // Two Ints, or anything with a String, a Bool or null, compare as JavaScript primitives; an Int with a value
        // of unknown type may meet a boxed Float of the same value, which $q compares.
        bool primitive = left is JsKind.String or JsKind.Bool or JsKind.Null or JsKind.Object ||
            right is JsKind.String or JsKind.Bool or JsKind.Null or JsKind.Object ||
            left == JsKind.Int && right == JsKind.Int;
        if (primitive)
        {
            string same = values[0].Operand + "===" + values[1].Operand;
            string different = values[0].Operand + "!==" + values[1].Operand;
            Push(equal ? Bool(same, different) : Bool(different, same));
            return;
        }
        string test = _context.Use("q") + "(" + Args(values) + ")";
        Push(equal ? Bool(test, "!" + test) : Bool("!" + test, test));
    }

    private void EmitComparison(int pc, OpCode opCode)
    {
        (JsKind left, _) = KindAt(pc, 1);
        (JsKind right, _) = KindAt(pc, 0);
        Val[] values = PopMany(2);
        (string symbol, string inverse) = opCode switch
        {
            OpCode.Less => ("<", ">="),
            OpCode.LessOrEqual => ("<=", ">"),
            OpCode.Greater => (">", "<="),
            _ => (">=", "<")
        };
        // Ints and Floats compare as JavaScript numbers (a BigInt with a Number exactly); NaN compares false.
        if (left is JsKind.Int or JsKind.Float && right is JsKind.Int or JsKind.Float)
        {
            // A Float not held raw (a record's field, a list's element) is a boxed $F, which JavaScript's < would
            // read as NaN: it is unboxed first. An Int stays itself, a BigInt comparing exactly with a Number.
            if (left == JsKind.Float)
                values[0] = Raw(values[0]);
            if (right == JsKind.Float)
                values[1] = Raw(values[1]);
            bool floats = values[0].F || values[1].F;
            Push(floats
                ? Bool(values[0].Operand + symbol + values[1].Operand, "!(" + values[0].Operand + symbol + values[1].Operand + ")")
                : Bool(values[0].Operand + symbol + values[1].Operand, values[0].Operand + inverse + values[1].Operand));
            return;
        }
        string test = _context.Use("C") + "(\"" + symbol + "\"," + Dyn(values[0]).Code + "," + Dyn(values[1]).Code + ")";
        Push(Bool(test, "!" + test));
    }

    private void EmitConditional(int pc, Instruction instruction)
    {
        (JsKind kind, _) = KindAt(pc, 0);
        Val condition = Pop();
        Region? opening = _regions.FirstOrDefault(region => region.Start == pc && region.Kind == RegionKind.If);
        if (opening is not null)
        {
            // The entries below the condition are evaluated (and written to their slots) first, as the bytecode
            // computed them first; the condition reads no slot those writes change (a slot is only ever read in its
            // own place or through a constant), so it is evaluated where the if tests it.
            Flush();
            if (opening.Else is { } outer)
            {
                _body.Append(Label(outer));
                _open.Add(outer);
            }
            _body.Append(Label(opening));
            _body.Append("if(").Append(Truth(condition, kind)).Append("){\n");
            _open.Add(opening);
            return;
        }

        Flush();
        string jump = JumpTo(pc, instruction.Operand, conditional: true);
        if (jump.Length == 0)
            return;
        Val negated = Not(condition, kind);
        _body.Append("if(").Append(negated.Code).Append(')').Append(jump).Append('\n');
    }

    /// <summary>The JavaScript condition true exactly when Froglet finds <paramref name="value"/> truthy.</summary>
    private string Truth(Val value, JsKind kind) =>
        kind == JsKind.Bool || value.Negated is not null ? value.Code
        : value.F ? value.Operand + "!==0"
        : _context.Use("t") + "(" + value.Code + ")";

    private void EmitCall(int pc, Instruction instruction)
    {
        FletFunction callee = _module.Functions[instruction.Operand];
        _context.Functions.TryGetValue(instruction.Operand, out TypedFunction? typedCallee);
        int count = instruction.Operand2;
        Val[] arguments = PopMany(count);
        string[] codes = new string[count];
        for (int index = 0; index < count; index++)
        {
            Val argument = arguments[index];
            if (index < callee.Parameters.Count)
            {
                FletParameterInfo parameter = callee.Parameters[index];
                string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
                if (!parameter.IsReference && typeName is not null && typeName != FletTypeFacts.Any + "?" &&
                    !_context.Types.Satisfies(TypeAt(pc, count - 1 - index), typeName))
                {
                    argument = Call(_context.Check(Dyn(argument).Code, typeName, "FLET2005"));
                }
            }
            // In the representation the callee's parameter has: a Float parameter takes a raw number.
            codes[index] = typedCallee is not null && index < typedCallee.ParameterTypes.Length
                ? Adjust(argument, typedCallee.ParameterTypes[index]).Code
                : Dyn(argument).Code;
        }
        bool rawResult = typedCallee is not null && IsFloat(typedCallee.ReturnType);
        Push(Call(FunctionName(instruction.Operand) + "(" + string.Join(',', codes) + ")") with { F = rawResult });
    }

    internal static string FunctionName(int id) => "f" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A field stored: the value is checked against the field's type (FLET2403, as the virtual machine checks it)
    /// unless its static type proves it, and is the instruction's result, as on the virtual machine.
    /// </summary>
    private void EmitSetObjectField(int pc, Instruction instruction)
    {
        IlValueType receiverType = TypeAt(pc, 1);
        Val[] values = PopMany(2);
        string code = Dyn(values[1]).Code;
        if (ClassOf(receiverType) is { } definition && instruction.Operand < definition.Fields.Count)
        {
            FletField field = definition.Fields[instruction.Operand];
            if (field.IsConst && instruction.OpCode == OpCode.SetObjectField)
                throw Unsupported("FLETJS002", $"an assignment to the constant field '{field.Name}'");
            string? typeName = field.RuntimeTypeName ?? field.TypeName;
            if (typeName is not null && typeName != FletTypeFacts.Any + "?" && !_context.Types.Satisfies(TypeAt(pc, 0), typeName))
                code = _context.Check(code, typeName, "FLET2403");
        }
        Push(Call("(" + values[0].Operand + ".f[" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "]=" + code + ")"));
    }

    /// <summary>The class a value of static type <paramref name="type"/> is an instance of, when the type names one.</summary>
    private FletClass? ClassOf(IlValueType type)
    {
        if (!type.IsDynamic || type.DynamicTypeName is not { } name)
            return null;
        return _context.Types.ClassNamed(name.EndsWith('?') ? name[..^1] : name);
    }

    /// <summary>
    /// A method call. When every class the receiver's static type admits has the same function for the method (it is
    /// not overridden below that type), the function is called directly, its arguments checked and represented as a
    /// direct call's are; otherwise the call goes through the receiver's class ($mc), whose table adapts the dynamic
    /// arguments to the function and checks them against its own parameters, as the virtual machine's dispatch does.
    /// </summary>
    private void EmitObjectMethodCall(int pc, Instruction instruction)
    {
        string name = ConstantText(instruction.Operand);
        int count = instruction.Operand2;
        IlValueType receiverType = TypeAt(pc, count);
        if (receiverType.IsDynamic && receiverType.DynamicTypeName is { } typeName && !typeName.EndsWith('?'))
        {
            int target = -1;
            bool single = true;
            foreach (FletClass definition in _module.Classes)
            {
                if (definition.IsInterface || definition.IsAbstract || !definition.IsAssignableTo(typeName))
                    continue;
                FletMethod? method = definition.FindMethod(name);
                if (method is null || method.FunctionId < 0)
                    continue;
                if (target < 0)
                    target = method.FunctionId;
                else if (target != method.FunctionId)
                    single = false;
            }
            if (single && target >= 0 && _context.Functions.ContainsKey(target))
            {
                EmitCall(pc, new Instruction(OpCode.CallFlet, target, count + 1, instruction.Span, instruction.SourceIndex));
                return;
            }
        }
        Val[] values = PopMany(count + 1);
        Push(Call(_context.Use("mc") + "(" + string.Join(',', new[] { values[0].Code, JsText.Quote(name) }
            .Concat(values.Skip(1).Select(value => Dyn(value).Code))) + ")"));
    }

    private void EmitMakeRecord(int pc, Instruction instruction)
    {
        FletRecordDefinition definition = _module.Records[instruction.Operand];
        int count = instruction.Operand2;
        Val[] values = PopMany(count);
        string[] codes = new string[count];
        for (int index = 0; index < count; index++)
        {
            // A record's fields hold dynamic values (a Float boxed).
            codes[index] = Dyn(values[index]).Code;
            FletRecordFieldDefinition field = definition.Fields[index];
            string typeName = field.RuntimeTypeName ?? field.TypeName;
            if (!_context.Types.Satisfies(TypeAt(pc, count - 1 - index), typeName))
                codes[index] = _context.Check(codes[index], typeName, "FLET2005");
        }
        Push(Call("new $R(" + _context.Record(instruction.Operand) + ",[" + string.Join(',', codes) + "])"));
    }

    private void EmitMakeEnum(Instruction instruction)
    {
        FletEnumDefinition definition = _module.Enums[instruction.Operand];
        FletEnumVariantDefinition variant = definition.Variants[instruction.Operand2];
        string name = _context.Enum(instruction.Operand);
        string variantIndex = instruction.Operand2.ToString(CultureInfo.InvariantCulture);
        if (variant.PayloadTypes.Count == 0)
        {
            Push(Call(_context.Use("ne") + "(" + name + "," + variantIndex + ")"));
            return;
        }
        Val[] payload = PopMany(variant.PayloadTypes.Count);
        string[] codes = new string[payload.Length];
        for (int index = 0; index < payload.Length; index++)
        {
            string typeName = variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index];
            codes[index] = _context.Types.KindOfName(typeName).Kind == JsKind.Unknown && typeName.StartsWith(FletTypeFacts.Any, StringComparison.Ordinal)
                ? Dyn(payload[index]).Code
                : _context.Check(Dyn(payload[index]).Code, typeName, "FLET2005");
        }
        Push(Call("new $N(" + name + "," + variantIndex + ",[" + string.Join(',', codes) + "])"));
    }

    private void EmitNative(int pc, Instruction instruction)
    {
        NativeFunctionDescriptor native = _context.Host.GetFunction(instruction.Operand);
        int count = instruction.Operand2;
        JsKind[] kinds = new JsKind[count];
        for (int index = 0; index < count; index++)
            kinds[index] = KindAt(pc, count - 1 - index).Kind;
        Val[] arguments = PopMany(count);
        string args = Args(arguments);
        bool numbers = kinds.All(kind => kind is JsKind.Int or JsKind.Float);
        bool anyFloat = arguments.Any(argument => argument.F);
        switch (native.QualifiedName)
        {
            case "std.print":
                Push(Call(_context.Use("P") + "(" + args + ")"));
                return;
            case "std.str" or "std.String":
                Push(kinds[0] switch
                {
                    JsKind.String => arguments[0],
                    JsKind.Int or JsKind.Bool => Call("String(" + args + ")"),
                    // A Float as the virtual machine writes it (.NET's "G": 1E+21, 1E-05, -0).
                    _ when arguments[0].F => Call(_context.Use("fs") + "(" + arguments[0].Code + ")"),
                    _ => Call(_context.Use("S") + "(" + args + ")")
                });
                return;
            case "std.Int" when arguments[0].F || kinds[0] != JsKind.Int:
                Push(Call(_context.Use("fI") + "(" + (arguments[0].F ? arguments[0].Code : args) + ")"));
                return;
            case "std.Float":
                Push(arguments[0].F
                    ? arguments[0]
                    : kinds[0] == JsKind.Int
                        ? Call(_context.Use("fi") + "(" + args + ")") with { F = true }
                        : Call(_context.Use("fF") + "(" + args + ")") with { F = true });
                return;
            case "std.min" or "std.max" when count == 2 && numbers && anyFloat:
                Push(Call("Math." + (native.QualifiedName == "std.min" ? "min" : "max") + "(" +
                    FloatOperand(arguments[0], kinds[0]) + "," + FloatOperand(arguments[1], kinds[1]) + ")") with { F = true });
                return;
            case "std.clamp" when numbers && anyFloat:
                Push(Call(_context.Use("fc") + "(" + string.Join(',', arguments.Select((argument, index) =>
                    FloatOperand(argument, kinds[index]))) + ")") with { F = true });
                return;
            case "std.len":
                Push(kinds[0] switch
                {
                    JsKind.String or JsKind.List => new Val(arguments[0].Operand + ".length", true, false),
                    JsKind.Map => new Val(arguments[0].Operand + ".size", true, false),
                    _ => Call(_context.Use("L") + "(" + args + ")")
                });
                return;
            case "std.typeOf":
                Push(Call(_context.Use("tn") + "(" + args + ")"));
                return;
            case "std.Int" when kinds[0] == JsKind.Int:
                Push(arguments[0]);
                return;
            case "std.min" when count == 2:
                Push(Call(_context.Use("mn") + "(" + args + ")"));
                return;
            case "std.max" when count == 2:
                Push(Call(_context.Use("mx") + "(" + args + ")"));
                return;
            case "std.clamp" when kinds.All(kind => kind == JsKind.Int):
                Push(Call(_context.Use("cl") + "(" + args + ")"));
                return;
            case "std.panic":
                Push(Call(_context.Use("E") + "(\"FLET2010\"," + args + ")"));
                return;
            case "std.assert":
                Push(Call(_context.Use("as") + "(" + args + ")"));
                return;
            // now(): the seconds of a monotonic clock since its first reading, as FletClock.System counts them.
            case "std.now" when count == 0:
                Push(Call(_context.Use("nw") + "()") with { F = true });
                return;
            case "std.range" when kinds.All(kind => kind == JsKind.Int):
                Push(Call(_context.Use("rg") + "(" + args + ")"));
                return;
            case "webplatform.form":
                Push(Call(_context.Use("pf") + "()"));
                return;
            // std.math (StandardMathModule.cs): the browser's Math, but for round (half away from zero, $rn) and pow
            // (C's pow(1, NaN) and pow(-1, Infinity), $pw).
            case "nativemath.isNaN" or "nativemath.isFinite":
            {
                string test = "Number." + native.QualifiedName["nativemath.".Length..] + "(" +
                    FloatOperand(arguments[0], kinds[0]) + ")";
                Push(Bool(test, "!" + test));
                return;
            }
            case "nativemath.round" or "nativemath.pow":
                Push(Call(_context.Use(native.QualifiedName == "nativemath.round" ? "rn" : "pw") + "(" +
                    string.Join(',', arguments.Select((argument, index) => FloatOperand(argument, kinds[index]))) + ")")
                    with { F = true });
                return;
            case var math when math.StartsWith("nativemath.", StringComparison.Ordinal):
                Push(Call("Math." + math["nativemath.".Length..] + "(" +
                    string.Join(',', arguments.Select((argument, index) => FloatOperand(argument, kinds[index]))) + ")")
                    with { F = true });
                return;
            // std.trace: the browser's performance timeline, every call guarded (froglet-lib.js, chunk tr).
            case "std.trace.mark" or "std.trace.measure" or "std.trace.plot" or "std.trace.frame":
                Push(Call(_context.Use("tr") + "." + native.QualifiedName["std.trace.".Length..] + "(" + args + ")"));
                return;
            case "std.trace.report":
            {
                string report = _context.Use("tr") + ".report(" + args + ")";
                Push(Bool(report, "!" + report));
                return;
            }
            default:
                if (JsPageNatives.TryGet(native.QualifiedName, out JsPageNatives.Native? page))
                {
                    // A std.dom logic exports its table (__froglet), through which the page runtime reaches it.
                    if (native.QualifiedName.StartsWith("std.dom.", StringComparison.Ordinal))
                        _context.Use("fl");
                    Push(EmitPageNative(pc, page!, arguments));
                    return;
                }
                throw Unsupported("FLETJS001",
                    $"the native function {native.QualifiedName}({count} argument{(count == 1 ? "" : "s")}) has no JavaScript implementation in the web build");
        }
    }

    /// <summary>
    /// A std.dom or std.json native: its JavaScript, the receiver as <c>$0</c> and the arguments as <c>$1</c>…; a
    /// receiver that may be null is checked first, so that a missing element fails as FLET3304 where JavaScript would
    /// throw a TypeError. An optional argument left out drops its place in the call.
    /// </summary>
    private Val EmitPageNative(int pc, JsPageNatives.Native native, Val[] arguments)
    {
        int count = arguments.Length;
        string[] codes = new string[count];
        for (int index = 0; index < count; index++)
            codes[index] = Dyn(arguments[index]).Operand;
        if (native.HasReceiver && count > 0)
        {
            IlValueType receiver = TypeAt(pc, count - 1);
            bool nullable = receiver.IsNull || !receiver.IsDynamic || receiver.DynamicTypeName is null ||
                receiver.DynamicTypeName.EndsWith('?') || receiver.DynamicTypeName == FletTypeFacts.Any;
            if (nullable)
                codes[0] = _context.Use("nn") + "(" + arguments[0].Code + ")";
        }
        string template = native.Js;
        int first = native.HasReceiver ? 0 : 1;
        // Absent optional arguments, from the last: ",$k" goes.
        for (int index = native.Arity - 1; index >= count; index--)
            template = template.Replace(",$" + (index + first).ToString(CultureInfo.InvariantCulture), "", StringComparison.Ordinal);
        StringBuilder code = new();
        for (int at = 0; at < template.Length; at++)
        {
            char c = template[at];
            if (c == '$' && at + 1 < template.Length && char.IsAsciiDigit(template[at + 1]))
            {
                int index = template[at + 1] - '0';
                code.Append(codes[index - first]);
                at++;
            }
            else if (c == '$' && at + 2 < template.Length && template[at + 1] == 'f' && template[at + 2] is 'l' or 'j' or 'g')
            {
                code.Append(_context.Use("f" + template[at + 2]));
                at += 2;
            }
            else
            {
                code.Append(c);
            }
        }
        return native.ReturnsBool
            ? Bool(code.ToString(), "!(" + code + ")")
            : Call(code.ToString()) with { Atomic = false };
    }

    private void EmitMember(int pc, string name, int count, bool property)
    {
        (JsKind receiverKind, _) = KindAt(pc, count);
        JsKind[] kinds = new JsKind[count];
        for (int index = 0; index < count; index++)
            kinds[index] = KindAt(pc, count - 1 - index).Kind;
        Val[] arguments = PopMany(count);
        Val receiver = Pop();
        string r = receiver.Operand;
        string args = Args(arguments);
        string all = count == 0 ? receiver.Code : receiver.Code + "," + args;
        Val? result = (receiverKind, name, property, count) switch
        {
            (JsKind.String, "length", true, 0) => new Val(r + ".length", true, false),
            (JsKind.String, "isEmpty", true, 0) => Bool(r + ".length===0", r + ".length!==0"),
            (JsKind.String, "contains" or "startsWith" or "endsWith" or "indexOf", false, 1) =>
                StringSearch(r, name, arguments[0], kinds[0]),
            (JsKind.String, "substring", false, 1 or 2) => Call(_context.Use("ss") + "(" + all + ")"),
            (JsKind.String, "replace", false, 2) => Call(_context.Use("sr") + "(" + all + ")"),
            (JsKind.String, "trim", false, 0) => Call(_context.Use("st") + "(" + all + ")"),
            (JsKind.String, "toUpper", false, 0) => Call(_context.Use("su") + "(" + all + ")"),
            (JsKind.String, "toLower", false, 0) => Call(_context.Use("sl") + "(" + all + ")"),
            (JsKind.Float or JsKind.Int, "toFixed", false, 1) =>
                Call(_context.Use("tf") + "(" + Raw(receiver).Code + "," + arguments[0].Code + ")"),
            (JsKind.List, "length", true, 0) => new Val(r + ".length", true, false),
            (JsKind.List, "last", true, 0) => Call(_context.Use("ll") + "(" + all + ")"),
            (JsKind.List, "add", false, 1) => Call(_context.Use("la") + "(" + all + ")"),
            (JsKind.List, "removeAt", false, 1) => Call(_context.Use("lr") + "(" + all + ")"),
            (JsKind.List, "contains", false, 1) => Call(_context.Use("lc") + "(" + all + ")"),
            (JsKind.List, "indexOf", false, 1) => Call(_context.Use("lx") + "(" + all + ")"),
            (JsKind.List, "clear", false, 0) => Call(_context.Use("lk") + "(" + all + ")"),
            (JsKind.List, "truncate", false, 1) => Call(_context.Use("lt") + "(" + all + ")"),
            (JsKind.List, "pop", false, 0) => Call(_context.Use("lp") + "(" + all + ")"),
            (JsKind.List, "sort", false, 0 or 1) => Call(_context.Use("lo") + "(" + all + ")"),
            (JsKind.Map, "length", true, 0) => new Val(r + ".size", true, false),
            (JsKind.Map, "containsKey", false, 1) => Call(_context.Use("mh") + "(" + all + ")"),
            (JsKind.Map, "get", false, 1 or 2) => Call(_context.Use("mg") + "(" + all + ")"),
            (JsKind.Map, "set", false, 2) => Call(_context.Use("ms") + "(" + all + ")"),
            (JsKind.Map, "remove", false, 1) => Call(_context.Use("mr") + "(" + all + ")"),
            (JsKind.Map, "clear", false, 0) => Call(_context.Use("mk") + "(" + all + ")"),
            _ => null
        };
        if (result is null)
        {
            string what = receiverKind == JsKind.Unknown ? "a value whose type is not known when it is compiled" : receiverKind.ToString();
            throw Unsupported("FLETJS007",
                $"the member '{name}' of {what} is not in the web build yet{(receiverKind == JsKind.Unknown ? " (give the value a type)" : "")}");
        }
        Push(result);
    }

    private Val StringSearch(string receiver, string name, Val argument, JsKind kind)
    {
        string value = kind == JsKind.String
            ? argument.Code
            : _context.Use("sa") + "(" + argument.Code + "," + JsText.Quote(name + " expects a String argument.") + ")";
        string method = name switch
        {
            "contains" => "includes",
            _ => name
        };
        return Call(receiver + "." + method + "(" + value + ")");
    }

    private JsUnsupportedException Unsupported(string code, string what) =>
        new(code, $"{(_topLevel ? "The module's top-level code" : $"Function '{Function.Name}'")}: {what}.");
}
