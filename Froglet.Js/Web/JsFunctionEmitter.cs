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
    }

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
                    Flush();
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
                Emit(pc, _module.Instructions[pc]);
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
                variables.Add("c" + slot + "={v:" + (local < Function.ParameterCount ? "l" + slot : "null") + "}");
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
                Flush();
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
            _stack[index] = new Val(temp, true, true, value.Negated is null ? null : "!" + temp);
        }
    }

    /// <summary>A statement, after the entries still on the stack are evaluated (the bytecode's order).</summary>
    private void Statement(string code)
    {
        MaterializeAll();
        _body.Append(code).Append(";\n");
    }

    /// <summary>The stack into the slot variables, as a jump or a join expects it.</summary>
    private void Flush()
    {
        MaterializeAll();
        for (int index = 0; index < _stack.Count; index++)
        {
            string slot = "s" + index.ToString(CultureInfo.InvariantCulture);
            _slots = Math.Max(_slots, index + 1);
            if (_stack[index].Code != slot)
                _body.Append(slot).Append('=').Append(_stack[index].Code).Append(";\n");
        }
    }

    private void ResetToSlots(int pc)
    {
        _stack.Clear();
        int depth = State(pc).Stack.Count;
        for (int index = 0; index < depth; index++)
        {
            _slots = Math.Max(_slots, index + 1);
            _stack.Add(new Val("s" + index.ToString(CultureInfo.InvariantCulture), true, false));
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

    private static string Args(IEnumerable<Val> values) => string.Join(',', values.Select(value => value.Code));

    // ───────────────────────────── instructions ─────────────────────────────

    private void Emit(int pc, Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                Push(Constant(_module.Constants[instruction.Operand]));
                break;
            case OpCode.LoadGlobal:
                Push(new Val(Global(instruction.Operand), true, false));
                break;
            case OpCode.StoreGlobal:
                Statement(Global(instruction.Operand) + "=" + Pop().Code);
                break;
            case OpCode.LoadLocal:
                Push(new Val(Local(instruction.Operand), true, false));
                break;
            case OpCode.StoreLocal:
                Statement(Local(instruction.Operand) + "=" + Pop().Code);
                break;
            case OpCode.CopyValue:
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
                Val value = Pop();
                Push(Call(_context.Check(value.Code, typeName, instruction.OpCode == OpCode.CheckType ? "FLET2005" : "FLET2012")));
                break;
            }
            case OpCode.TypeIs:
            {
                string typeName = ConstantText(instruction.Operand);
                Val value = Pop();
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
                Push(Call(kind == JsKind.Int
                    ? _context.Use("n") + "(" + value.Code + ")"
                    : _context.Use("n") + "(" + _context.Use("N0") + "(" + value.Code + "))"));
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
                    entries.Append('[').Append(values[index].Code).Append(',').Append(values[index + 1].Code).Append(']');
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
                string local = Local(instruction.Operand);
                Push(new Val("{g:()=>" + local + ",s:x=>" + local + "=x}", true, false));
                break;
            }
            case OpCode.CreateGlobalReference:
            {
                string global = Global(instruction.Operand);
                Push(new Val("{g:()=>" + global + ",s:x=>" + global + "=x}", true, false));
                break;
            }
            case OpCode.LoadReference:
                Push(Call(Pop().Operand + ".g()"));
                break;
            case OpCode.StoreReference or OpCode.StoreReferenceDiscard:
            {
                Val value = Pop();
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
            case OpCode.CheckRangeStep:
                Push(Call(_context.Use("rs") + "(" + Pop().Code + ")"));
                break;
            case OpCode.MakeRecord:
                EmitMakeRecord(pc, instruction);
                break;
            case OpCode.GetRecordField:
                Push(new Val(Pop().Operand + ".v[" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "]", true, false));
                break;
            case OpCode.UpdateRecordField:
            {
                Val[] values = PopMany(2);
                Push(Call(_context.Use("ru") + "(" + values[0].Code + "," +
                    instruction.Operand.ToString(CultureInfo.InvariantCulture) + "," + values[1].Code + ")"));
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
                string code = value.Code;
                string? returnType = Function.RuntimeReturnTypeName ?? Function.ReturnTypeName;
                if (!_topLevel && returnType is not null && returnType != FletTypeFacts.Void &&
                    !_context.Types.Satisfies(TypeAt(pc, 0), returnType))
                {
                    code = _context.Check(code, returnType, "FLET2006");
                }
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
                Statement("u" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + ".v=" + Pop().Code);
                break;
            case OpCode.CreateUpvalueReference:
            {
                string cell = "u" + instruction.Operand.ToString(CultureInfo.InvariantCulture);
                Push(new Val("{g:()=>" + cell + ".v,s:x=>" + cell + ".v=x}", true, false));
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
            default:
                throw Unsupported("FLETJS002", WhatIsRefused(instruction.OpCode));
        }
    }

    private static string WhatIsRefused(OpCode opCode) => opCode switch
    {
        OpCode.FreshGlobalCell => "a closure made in a loop of the module's top-level code is not in the web build yet: " +
            "make it in a function",
        OpCode.EnterTry or OpCode.LeaveTry or OpCode.LeaveCatch or OpCode.Throw or OpCode.CreateError =>
            "try, catch and throw are not in the web build yet",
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
        FletValueKind.Float => throw Unsupported("FLETJS003", "Float values are not in the web build yet: only Int numbers are"),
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
        for (int index = 0; index < callee.ParameterCount; index++)
        {
            string name = "a" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(name);
            FletParameterInfo parameter = callee.Parameters[index];
            string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            arguments.Add(parameter.IsReference || typeName is null || typeName == FletTypeFacts.Any + "?"
                ? name
                : _context.Check(name, typeName, "FLET2005"));
        }
        string wrapper = "(" + string.Join(',', parameters) + ")=>" + FunctionName(id) + "(" + string.Join(',', arguments) + ")";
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
        Push(Call(_context.Use("X") + "(\"" + symbol + "\"," + Args(values) + ")"));
    }

    private void EmitEquality(int pc, bool equal)
    {
        (JsKind left, _) = KindAt(pc, 1);
        (JsKind right, _) = KindAt(pc, 0);
        Val[] values = PopMany(2);
        bool primitive = left is JsKind.Int or JsKind.String or JsKind.Bool or JsKind.Null ||
            right is JsKind.Int or JsKind.String or JsKind.Bool or JsKind.Null;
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
        if (left == JsKind.Int && right == JsKind.Int)
        {
            Push(Bool(values[0].Operand + symbol + values[1].Operand, values[0].Operand + inverse + values[1].Operand));
            return;
        }
        string test = _context.Use("C") + "(\"" + symbol + "\"," + Args(values) + ")";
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
        kind == JsKind.Bool || value.Negated is not null ? value.Code : _context.Use("t") + "(" + value.Code + ")";

    private void EmitCall(int pc, Instruction instruction)
    {
        FletFunction callee = _module.Functions[instruction.Operand];
        int count = instruction.Operand2;
        Val[] arguments = PopMany(count);
        string[] codes = new string[count];
        for (int index = 0; index < count; index++)
        {
            codes[index] = arguments[index].Code;
            if (index >= callee.Parameters.Count)
                continue;
            FletParameterInfo parameter = callee.Parameters[index];
            string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
            if (parameter.IsReference || typeName is null || typeName == FletTypeFacts.Any + "?")
                continue;
            if (!_context.Types.Satisfies(TypeAt(pc, count - 1 - index), typeName))
                codes[index] = _context.Check(codes[index], typeName, "FLET2005");
        }
        Push(Call(FunctionName(instruction.Operand) + "(" + string.Join(',', codes) + ")"));
    }

    internal static string FunctionName(int id) => "f" + id.ToString(CultureInfo.InvariantCulture);

    private void EmitMakeRecord(int pc, Instruction instruction)
    {
        FletRecordDefinition definition = _module.Records[instruction.Operand];
        int count = instruction.Operand2;
        Val[] values = PopMany(count);
        string[] codes = new string[count];
        for (int index = 0; index < count; index++)
        {
            codes[index] = values[index].Code;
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
                ? payload[index].Code
                : _context.Check(payload[index].Code, typeName, "FLET2005");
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
                    _ => Call(_context.Use("S") + "(" + args + ")")
                });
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
            case "std.range" when kinds.All(kind => kind == JsKind.Int):
                Push(Call(_context.Use("rg") + "(" + args + ")"));
                return;
            case "webplatform.form":
                Push(Call(_context.Use("pf") + "()"));
                return;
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
            codes[index] = arguments[index].Operand;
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
            else if (c == '$' && at + 2 < template.Length && template[at + 1] == 'f' && template[at + 2] is 'l' or 'j')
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
            (JsKind.List, "length", true, 0) => new Val(r + ".length", true, false),
            (JsKind.List, "last", true, 0) => Call(_context.Use("ll") + "(" + all + ")"),
            (JsKind.List, "add", false, 1) => Call(_context.Use("la") + "(" + all + ")"),
            (JsKind.List, "removeAt", false, 1) => Call(_context.Use("lr") + "(" + all + ")"),
            (JsKind.List, "contains", false, 1) => Call(_context.Use("lc") + "(" + all + ")"),
            (JsKind.List, "indexOf", false, 1) => Call(_context.Use("lx") + "(" + all + ")"),
            (JsKind.List, "clear", false, 0) => Call(_context.Use("lk") + "(" + all + ")"),
            (JsKind.List, "pop", false, 0) => Call(_context.Use("lp") + "(" + all + ")"),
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
