using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Js.Web.Wasm;

/// <summary>The C type a compute value has: a Float is a double, an Int an int64_t, a Bool an int.</summary>
internal enum WasmType
{
    None,
    F64,
    I64,
    Bool,
    Void,

    /// <summary>A List&lt;Float&gt;: its elements copied into the instance's memory as doubles.</summary>
    ListF64,

    /// <summary>A List&lt;Int&gt;: its elements copied as doubles too (every Int a page holds as a Number is safe).</summary>
    ListI64,

    /// <summary>A reference to an element of a List&lt;Float&gt; (<c>xs[i] = ...</c>, <c>xs[i] += ...</c>).</summary>
    RefF64,

    /// <summary>A reference to an element of a List&lt;Int&gt;.</summary>
    RefI64
}

/// <summary>Why a function is outside the compute subset, at the instruction that puts it there.</summary>
internal sealed class WasmUnsupportedException(string message, int pc) : Exception(message)
{
    public int Pc { get; } = pc;
}

/// <summary>
/// One function of the compute subset as C (<see cref="WasmComputeBuild"/>): the typed bytecode, a stack machine,
/// becomes C whose stack slots are variables named by depth and type (<c>sd2</c>, <c>si0</c>) and whose jumps are
/// gotos; clang -O3 turns that into the same code a hand-written function would give. Every way the virtual machine
/// can fail (an Int overflow, a division by zero, a range step of zero, a Float out of Int's range) traps, and the
/// trap sends the call back to the JavaScript function, which fails exactly as the virtual machine does.
/// </summary>
internal sealed class WasmCEmitter
{
    private readonly BytecodeModule _module;
    private readonly FletHost _host;
    private readonly TypedFunction _typed;
    private readonly Func<int, bool> _requireCallee;
    private readonly StringBuilder _body = new();
    private readonly SortedSet<string> _stackVariables = new(StringComparer.Ordinal);

    private IReadOnlyDictionary<int, FletValue> _constants = new Dictionary<int, FletValue>();

    /// <summary>The module variables that are constants (<see cref="ConstantGlobals"/>), which a compute function may read.</summary>
    public WasmCEmitter WithConstants(IReadOnlyDictionary<int, FletValue> constants)
    {
        _constants = constants;
        return this;
    }

    /// <summary>
    /// The globals stored once in the whole module, with a number or a Bool literal (<c>const R = 150.0;</c>,
    /// <c>math.PI</c>): what a compute function reads of them is that literal.
    /// </summary>
    public static Dictionary<int, FletValue> ConstantGlobals(BytecodeModule module)
    {
        Dictionary<int, int> stores = [];
        Dictionary<int, FletValue> values = [];
        IReadOnlyList<Instruction> instructions = module.Instructions;
        for (int pc = 0; pc < instructions.Count; pc++)
        {
            if (instructions[pc].OpCode is not (OpCode.StoreGlobal or OpCode.CreateGlobalReference or OpCode.FreshGlobalCell))
                continue;
            int slot = instructions[pc].Operand;
            stores[slot] = stores.GetValueOrDefault(slot) + (instructions[pc].OpCode == OpCode.StoreGlobal ? 1 : 2);
            int source = pc - 1;
            while (source >= 0 && instructions[source].OpCode is OpCode.CheckType or OpCode.CastType or OpCode.CopyValue)
                source--;
            if (source >= 0 && instructions[source].OpCode == OpCode.LoadConstant &&
                module.Constants[instructions[source].Operand] is { Kind: FletValueKind.Integer or FletValueKind.Float or FletValueKind.Bool } value)
            {
                values[slot] = value;
            }
        }
        return values.Where(entry => stores.GetValueOrDefault(entry.Key) == 1)
            .ToDictionary(entry => entry.Key, entry => entry.Value);
    }

    public WasmCEmitter(BytecodeModule module, FletHost host, TypedFunction typed, Func<int, bool> requireCallee)
    {
        _module = module;
        _host = host;
        _typed = typed;
        _requireCallee = requireCallee;
    }

    public static string Name(int id) => "f" + id.ToString(CultureInfo.InvariantCulture);

    public static WasmType Classify(IlValueType type)
    {
        if (type.IsVoid || type.IsNull)
            return WasmType.Void;
        if (type.IsDynamicReference)
            return type.DynamicTypeName switch
            {
                "Float64" or "Float" => WasmType.RefF64,
                "Int64" or "Int" => WasmType.RefI64,
                _ => WasmType.None
            };
        if (type.IsManagedReference && type.NumericType is not null && type.Nominal is null)
        {
            Type element = type.ClrType.GetElementType()!;
            return element == typeof(double) ? WasmType.RefF64 : element == typeof(long) ? WasmType.RefI64 : WasmType.None;
        }
        if (type.IsDynamic)
        {
            return type.DynamicTypeName switch
            {
                "List<Float>" => WasmType.ListF64,
                "List<Int>" => WasmType.ListI64,
                // A value the lowering holds dynamically but whose type it knows (read through a reference).
                "Float64" or "Float" => WasmType.F64,
                "Int64" or "Int" => WasmType.I64,
                "Bool" => WasmType.Bool,
                _ => WasmType.None
            };
        }
        if (type.IsBoolean)
            return WasmType.Bool;
        if (type.IsNumeric)
        {
            if (type.ClrType == typeof(double))
                return WasmType.F64;
            if (type.ClrType == typeof(long))
                return WasmType.I64;
        }
        return WasmType.None;
    }

    public static string CType(WasmType type) => type switch
    {
        WasmType.F64 => "double",
        WasmType.I64 => "int64_t",
        WasmType.Bool => "int",
        WasmType.ListF64 or WasmType.ListI64 => "fl_list",
        WasmType.RefF64 or WasmType.RefI64 => "fl_ref",
        _ => "void"
    };

    public static bool IsList(WasmType type) => type is WasmType.ListF64 or WasmType.ListI64;

    private static WasmType Element(WasmType list) => list == WasmType.ListF64 ? WasmType.F64 : WasmType.I64;

    private static string Letter(WasmType type) => type switch
    {
        WasmType.F64 => "d",
        WasmType.I64 => "i",
        WasmType.Bool => "b",
        WasmType.ListF64 => "lf",
        WasmType.ListI64 => "li",
        WasmType.RefF64 => "rf",
        WasmType.RefI64 => "ri",
        _ => throw new InvalidOperationException()
    };

    /// <summary>The C signature of the function: <c>static double f12(double l0,int64_t l1)</c>.</summary>
    public string Signature(int id)
    {
        StringBuilder signature = new();
        signature.Append("static ").Append(CType(ReturnType())).Append(' ').Append(Name(id)).Append('(');
        for (int index = 0; index < _typed.Function.ParameterCount; index++)
        {
            if (index > 0)
                signature.Append(',');
            signature.Append(CType(ParameterType(index))).Append(" l").Append(index.ToString(CultureInfo.InvariantCulture));
        }
        if (_typed.Function.ParameterCount == 0)
            signature.Append("void");
        return signature.Append(')').ToString();
    }

    public int ParameterCount => _typed.Function.ParameterCount;

    public WasmType ParameterType(int index) => Classify(_typed.ParameterTypes[index]);

    public WasmType ReturnType() => Classify(_typed.ReturnType);

    /// <summary>The function's C definition, or a <see cref="WasmUnsupportedException"/>.</summary>
    public string Emit(int id)
    {
        FletFunction function = _typed.Function;
        if (Environment.GetEnvironmentVariable("FROG_WASM_DUMP") == "1")
        {
            for (int pc = function.EntryPoint; pc < _typed.EndPoint; pc++)
            {
                FlowState? state = _typed.States[pc - function.EntryPoint];
                Instruction i = _module.Instructions[pc];
                Console.Error.WriteLine($"{pc} {i.OpCode} {i.Operand} {i.Operand2} | " +
                    (state is null ? "-" : string.Join(", ", state.Stack.Select(t => t.DisplayName))));
            }
            Console.Error.WriteLine("params " + string.Join(", ", _typed.ParameterTypes.Select(t => t.DisplayName + "/" + t.DynamicTypeName)) +
                " locals " + string.Join(", ", _typed.LocalTypes.Select(t => t?.DisplayName ?? "?")));
        }
        if (function.Captures.Count > 0 || function.CapturedLocals.Count > 0)
            throw new WasmUnsupportedException("it captures variables (a closure)", -1);
        for (int index = 0; index < function.ParameterCount; index++)
        {
            if (function.Parameters[index].IsReference)
                throw new WasmUnsupportedException($"its parameter '{function.Parameters[index].Name}' is a ref", -1);
            if (ParameterType(index) is WasmType.None or WasmType.Void)
            {
                throw new WasmUnsupportedException(
                    $"its parameter '{function.Parameters[index].Name}' is a {_typed.ParameterTypes[index].DisplayName}; " +
                    "a compute function takes Int, Float, Bool, List<Float> and List<Int>", -1);
            }
        }
        if (ReturnType() == WasmType.None || IsList(ReturnType()))
        {
            throw new WasmUnsupportedException(
                $"it returns a {_typed.ReturnType.DisplayName}; a compute function returns Int, Float, Bool or nothing",
                -1);
        }

        StringBuilder locals = new();
        for (int slot = function.ParameterCount; slot < _typed.LocalTypes.Length; slot++)
        {
            IlValueType? type = _typed.LocalTypes[slot];
            if (type is null)
                continue;
            WasmType local = Classify(type.Value);
            if (local is WasmType.None)
            {
                throw new WasmUnsupportedException(
                    $"its local variable {slot} holds a {type.Value.DisplayName}; a compute function computes on Int, Float and Bool",
                    function.EntryPoint);
            }
            if (local is WasmType.Void)
                continue;
            locals.Append(CType(local)).Append(" l").Append(slot.ToString(CultureInfo.InvariantCulture))
                .Append(IsList(local) ? "={0};" : "=0;");
        }

        HashSet<int> targets = [];
        for (int pc = function.EntryPoint; pc < _typed.EndPoint; pc++)
        {
            Instruction instruction = _module.Instructions[pc];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse && Reachable(pc))
                targets.Add(instruction.Operand);
        }
        for (int pc = function.EntryPoint; pc < _typed.EndPoint; pc++)
        {
            if (targets.Contains(pc))
                _body.Append("L").Append(pc.ToString(CultureInfo.InvariantCulture)).Append(":;\n");
            if (!Reachable(pc))
                continue;
            EmitInstruction(pc, _module.Instructions[pc], id);
        }
        // A function whose end is reachable without a return (a Void one) returns there.
        if (ReturnType() != WasmType.Void)
            _body.Append("__builtin_unreachable();\n");

        StringBuilder code = new();
        code.Append(Signature(id)).Append("{\n");
        if (locals.Length > 0)
            code.Append(locals).Append('\n');
        foreach (string variable in _stackVariables)
            code.Append(variable).Append(";\n");
        code.Append(_body).Append("}\n");
        return code.ToString();
    }

    private bool Reachable(int pc) => _typed.States[pc - _typed.Function.EntryPoint] is not null;

    private FlowState State(int pc) => _typed.States[pc - _typed.Function.EntryPoint]!;

    /// <summary>The type of the value <paramref name="depthFromTop"/> below the top of the stack before pc runs.</summary>
    private WasmType TypeAt(int pc, int depthFromTop)
    {
        List<IlValueType> stack = State(pc).Stack;
        WasmType type = Classify(stack[stack.Count - 1 - depthFromTop]);
        // The lowering types a compound assignment's result Any (xs[i] *= k): the slot holds what was last pushed.
        if (type == WasmType.None && _pushed.TryGetValue(stack.Count - 1 - depthFromTop, out WasmType pushed))
            type = pushed;
        if (type == WasmType.None)
        {
            throw new WasmUnsupportedException(
                $"it computes a {stack[stack.Count - 1 - depthFromTop].DisplayName}; a compute function computes on Int, Float and Bool", pc);
        }
        return type;
    }

    private int Depth(int pc) => State(pc).Stack.Count;

    /// <summary>The variable holding stack slot <paramref name="depth"/> as <paramref name="type"/>.</summary>
    private string Slot(int depth, WasmType type)
    {
        string name = "s" + Letter(type) + depth.ToString(CultureInfo.InvariantCulture);
        _stackVariables.Add(CType(type) + " " + name);
        return name;
    }

    /// <summary>The slot <paramref name="depthFromTop"/> below the top before pc, converted to <paramref name="to"/>.</summary>
    private string Operand(int pc, int depthFromTop, WasmType to)
    {
        WasmType from = TypeAt(pc, depthFromTop);
        string name = Slot(Depth(pc) - 1 - depthFromTop, from);
        return Convert(name, from, to, pc);
    }

    private static string Convert(string code, WasmType from, WasmType to, int pc)
    {
        if (from == to)
            return code;
        return (from, to) switch
        {
            (WasmType.I64, WasmType.F64) => "(double)" + code,
            (WasmType.I64 or WasmType.F64, WasmType.Bool) => "(" + code + "!=0)",
            _ => throw new WasmUnsupportedException($"a {from} where a {to} is expected", pc)
        };
    }

    private void Line(string code) => _body.Append(code).Append(";\n");

    private void Push(int pc, int depth, WasmType type, string code)
    {
        if (type == WasmType.Void)
        {
            Line("(void)(" + code + ")");
            return;
        }
        Line(Slot(depth, type) + "=" + code);
        _pushed[depth] = type;
    }

    private readonly Dictionary<int, WasmType> _pushed = [];

    /// <summary>The type the instruction at pc leaves on top of the stack, as the state after it says.</summary>
    private WasmType ResultType(int pc, WasmType fallback)
    {
        int next = pc + 1 - _typed.Function.EntryPoint;
        if (next < _typed.States.Length && _typed.States[next] is { } after && after.Stack.Count == Depth(pc) + 1 - Popped(pc))
        {
            WasmType type = Classify(after.Stack[^1]);
            if (type is not WasmType.None)
                return type;
        }
        return fallback;
    }

    private int Popped(int pc) => _module.Instructions[pc].OpCode switch
    {
        OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or OpCode.Equal or
            OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or
            OpCode.GetIndex or OpCode.CreateIndexReference => 2,
        OpCode.SetIndex => 3,
        _ => 1
    };

    private void EmitInstruction(int pc, Instruction instruction, int id)
    {
        int depth = Depth(pc);
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                EmitConstant(pc, depth, _module.Constants[instruction.Operand]);
                return;
            case OpCode.LoadGlobal when _constants.TryGetValue(instruction.Operand, out FletValue constant):
                EmitConstant(pc, depth, constant);
                return;
            case OpCode.LoadLocal:
            {
                WasmType type = LocalType(instruction.Operand, pc);
                if (type != WasmType.Void)
                    Push(pc, depth, type, "l" + instruction.Operand.ToString(CultureInfo.InvariantCulture));
                return;
            }
            case OpCode.StoreLocal:
            {
                WasmType type = LocalType(instruction.Operand, pc);
                if (type != WasmType.Void)
                    Line("l" + instruction.Operand.ToString(CultureInfo.InvariantCulture) + "=" + Operand(pc, 0, type));
                return;
            }
            case OpCode.Duplicate:
            {
                WasmType type = TypeAt(pc, 0);
                if (type != WasmType.Void)
                    Push(pc, depth, type, Slot(depth - 1, type));
                return;
            }
            case OpCode.Pop or OpCode.CopyValue:
                return;
            case OpCode.FreshLocalCell:
                return; // Captured locals were refused above: nothing to renew.
            case OpCode.CheckType or OpCode.CastType:
            {
                string typeName = _module.Constants[instruction.Operand].AsString();
                WasmType type = TypeAt(pc, 0);
                bool satisfied = (typeName, type) switch
                {
                    ("Int", WasmType.I64) or ("Float", WasmType.F64) or ("Bool", WasmType.Bool) => true,
                    ("Int?" or "Any" or "Any?", WasmType.I64) or ("Float?" or "Any" or "Any?", WasmType.F64) => true,
                    ("Bool?" or "Any" or "Any?", WasmType.Bool) => true,
                    ("List<Float>", WasmType.ListF64) or ("List<Int>", WasmType.ListI64) => true,
                    _ => false
                };
                if (!satisfied)
                    throw new WasmUnsupportedException($"it checks a value against the type '{typeName}'", pc);
                return;
            }
            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
                EmitArithmetic(pc, depth, instruction.OpCode);
                return;
            case OpCode.Negate:
            {
                WasmType type = TypeAt(pc, 0);
                string value = Operand(pc, 0, type);
                if (type == WasmType.I64)
                    Push(pc, depth - 1, type, "fl_ineg(" + value + ")");
                else if (type == WasmType.F64)
                    Push(pc, depth - 1, type, "-" + value);
                else
                    throw new WasmUnsupportedException("it negates a Bool", pc);
                return;
            }
            case OpCode.Not:
                Push(pc, depth - 1, WasmType.Bool, "!" + Operand(pc, 0, WasmType.Bool));
                return;
            case OpCode.ToBoolean:
            {
                WasmType type = TypeAt(pc, 0);
                if (type != WasmType.Bool)
                    Push(pc, depth - 1, WasmType.Bool, Operand(pc, 0, WasmType.Bool));
                return;
            }
            case OpCode.Equal or OpCode.NotEqual:
            {
                WasmType left = TypeAt(pc, 1);
                WasmType right = TypeAt(pc, 0);
                string test;
                if (left == right && left is WasmType.I64 or WasmType.Bool)
                    test = Operand(pc, 1, left) + "==" + Operand(pc, 0, right);
                else if (left is WasmType.I64 or WasmType.F64 && right is WasmType.I64 or WasmType.F64)
                    test = "fl_feq(" + Operand(pc, 1, WasmType.F64) + "," + Operand(pc, 0, WasmType.F64) + ")";
                else
                    throw new WasmUnsupportedException($"it compares a {left} with a {right}", pc);
                Push(pc, depth - 2, WasmType.Bool, instruction.OpCode == OpCode.Equal ? test : "!(" + test + ")");
                return;
            }
            case OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual:
            {
                WasmType left = TypeAt(pc, 1);
                WasmType right = TypeAt(pc, 0);
                if (left is not (WasmType.I64 or WasmType.F64) || right is not (WasmType.I64 or WasmType.F64))
                    throw new WasmUnsupportedException($"it orders a {left} and a {right}", pc);
                WasmType common = left == WasmType.I64 && right == WasmType.I64 ? WasmType.I64 : WasmType.F64;
                string symbol = instruction.OpCode switch
                {
                    OpCode.Less => "<",
                    OpCode.LessOrEqual => "<=",
                    OpCode.Greater => ">",
                    _ => ">="
                };
                Push(pc, depth - 2, WasmType.Bool, Operand(pc, 1, common) + symbol + Operand(pc, 0, common));
                return;
            }
            case OpCode.Jump:
                Line("goto L" + instruction.Operand.ToString(CultureInfo.InvariantCulture));
                return;
            case OpCode.JumpIfFalse:
                Line("if(!" + Operand(pc, 0, WasmType.Bool) + ")goto L" + instruction.Operand.ToString(CultureInfo.InvariantCulture));
                return;
            case OpCode.CheckRangeStep:
                Push(pc, depth - 1, WasmType.I64, "fl_step(" + Operand(pc, 0, WasmType.I64) + ")");
                return;
            case OpCode.CallFlet:
                EmitCall(pc, depth, instruction, id);
                return;
            case OpCode.CallNative:
                EmitNative(pc, depth, instruction);
                return;
            case OpCode.GetIndex:
            {
                WasmType list = TypeAt(pc, 1);
                if (!IsList(list))
                    throw new WasmUnsupportedException($"it indexes a {list}", pc);
                Push(pc, depth - 2, Element(list), (list == WasmType.ListF64 ? "fl_getf(" : "fl_geti(") +
                    Operand(pc, 1, list) + "," + Operand(pc, 0, WasmType.I64) + ")");
                return;
            }
            case OpCode.SetIndex:
            {
                WasmType list = TypeAt(pc, 2);
                if (!IsList(list))
                    throw new WasmUnsupportedException($"it assigns an element of a {list}", pc);
                Push(pc, depth - 3, Element(list), (list == WasmType.ListF64 ? "fl_setf(" : "fl_seti(") +
                    Operand(pc, 2, list) + "," + Operand(pc, 1, WasmType.I64) + "," + Operand(pc, 0, Element(list)) + ")");
                return;
            }
            case OpCode.CreateIndexReference:
            {
                WasmType list = TypeAt(pc, 1);
                if (!IsList(list))
                    throw new WasmUnsupportedException($"it takes a reference into a {list}", pc);
                Push(pc, depth - 2, list == WasmType.ListF64 ? WasmType.RefF64 : WasmType.RefI64,
                    "fl_xr(" + Operand(pc, 1, list) + "," + Operand(pc, 0, WasmType.I64) + ")");
                return;
            }
            case OpCode.LoadReference:
            {
                WasmType reference = TypeAt(pc, 0);
                if (reference is not (WasmType.RefF64 or WasmType.RefI64))
                    throw new WasmUnsupportedException("it reads through a reference to something other than a list's element", pc);
                Push(pc, depth - 1, reference == WasmType.RefF64 ? WasmType.F64 : WasmType.I64,
                    (reference == WasmType.RefF64 ? "*" : "(int64_t)*") + Operand(pc, 0, reference) + ".p");
                return;
            }
            case OpCode.StoreReference or OpCode.StoreReferenceDiscard:
            {
                WasmType reference = TypeAt(pc, 1);
                if (reference is not (WasmType.RefF64 or WasmType.RefI64))
                    throw new WasmUnsupportedException("it writes through a reference to something other than a list's element", pc);
                WasmType element = reference == WasmType.RefF64 ? WasmType.F64 : WasmType.I64;
                string store = (element == WasmType.F64 ? "fl_wf(" : "fl_wi(") + Operand(pc, 1, reference) + "," + Operand(pc, 0, element) + ")";
                if (instruction.OpCode == OpCode.StoreReference)
                    Push(pc, depth - 2, element, store);
                else
                    Line(store);
                return;
            }
            case OpCode.Return:
            {
                WasmType type = ReturnType();
                if (type == WasmType.Void)
                    Line("return");
                else
                    Line("return " + Operand(pc, 0, type));
                return;
            }
            default:
                throw new WasmUnsupportedException(Describe(instruction.OpCode), pc);
        }
    }

    private static string Describe(OpCode opCode) => opCode switch
    {
        OpCode.LoadGlobal or OpCode.StoreGlobal => "it reads or writes a module variable (a compute function reads only constants: 'const NAME = 1.5;')",
        OpCode.CreateList or OpCode.CreateMap or OpCode.CreateCollection or OpCode.SliceList =>
            "it creates a collection (a compute function reads and writes the elements of the List<Float> and List<Int> it is given)",
        OpCode.GetIterationCount or OpCode.GetIterationItem or OpCode.GetIterationVersion or OpCode.GetIterationValue =>
            "it iterates with 'for (x in list)' (write 'for (i in 0..len(list))' and index the list)",
        OpCode.CreateLocalReference or OpCode.CreateGlobalReference or OpCode.CreateObjectFieldReference =>
            "it takes a reference to a variable or a field (a compute function passes values)",
        OpCode.MakeRecord or OpCode.GetRecordField or OpCode.UpdateRecordField or OpCode.CopyRecord => "it uses a record",
        OpCode.MakeClosure or OpCode.CallValue or OpCode.LoadUpvalue or OpCode.StoreUpvalue => "it makes or calls a closure",
        OpCode.CallNativeMethod or OpCode.GetNativeProperty => "it calls a method of a host object (the DOM, a String...)",
        OpCode.EnterTry or OpCode.LeaveTry or OpCode.LeaveCatch or OpCode.Throw or OpCode.CreateError => "it throws or catches",
        _ => "it uses " + opCode + ", which the compute subset has not"
    };

    private WasmType LocalType(int slot, int pc)
    {
        if (slot < _typed.Function.ParameterCount)
            return ParameterType(slot);
        IlValueType? type = (uint)slot < (uint)_typed.LocalTypes.Length ? _typed.LocalTypes[slot] : null;
        WasmType local = type is null ? WasmType.None : Classify(type.Value);
        if (local == WasmType.None)
            throw new WasmUnsupportedException($"its local variable {slot} has no Int, Float or Bool type", pc);
        return local;
    }

    private void EmitConstant(int pc, int depth, FletValue value)
    {
        switch (value.Kind)
        {
            case FletValueKind.Integer:
            {
                long n = value.AsInteger();
                Push(pc, depth, WasmType.I64, n == long.MinValue
                    ? "(-9223372036854775807LL-1)"
                    : n.ToString(CultureInfo.InvariantCulture) + "LL");
                return;
            }
            case FletValueKind.Float:
                Push(pc, depth, WasmType.F64, FloatLiteral(value.AsFloat()));
                return;
            case FletValueKind.Bool:
                Push(pc, depth, WasmType.Bool, value.AsBoolean() ? "1" : "0");
                return;
            case FletValueKind.Null when ReturnType() == WasmType.Void:
                return; // The value a Void function returns: nothing to hold.
            default:
                throw new WasmUnsupportedException($"it uses a {value.Kind} constant", pc);
        }
    }

    internal static string FloatLiteral(double value)
    {
        if (double.IsNaN(value))
            return "__builtin_nan(\"\")";
        if (double.IsPositiveInfinity(value))
            return "__builtin_inf()";
        if (double.IsNegativeInfinity(value))
            return "(-__builtin_inf())";
        if (value == 0)
            return double.IsNegative(value) ? "(-0.0)" : "0.0";
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        if (!text.Contains('.') && !text.Contains('E'))
            text += ".0";
        return value < 0 ? "(" + text + ")" : text;
    }

    private void EmitArithmetic(int pc, int depth, OpCode opCode)
    {
        WasmType left = TypeAt(pc, 1);
        WasmType right = TypeAt(pc, 0);
        if (left is not (WasmType.I64 or WasmType.F64) || right is not (WasmType.I64 or WasmType.F64))
            throw new WasmUnsupportedException($"it applies {opCode} to a {left} and a {right}", pc);
        if (left == WasmType.I64 && right == WasmType.I64)
        {
            string helper = opCode switch
            {
                OpCode.Add => "fl_iadd",
                OpCode.Subtract => "fl_isub",
                OpCode.Multiply => "fl_imul",
                OpCode.Divide => "fl_idiv",
                _ => "fl_irem"
            };
            Push(pc, depth - 2, WasmType.I64, helper + "(" + Operand(pc, 1, WasmType.I64) + "," + Operand(pc, 0, WasmType.I64) + ")");
            return;
        }
        string a = Operand(pc, 1, WasmType.F64);
        string b = Operand(pc, 0, WasmType.F64);
        string code = opCode switch
        {
            OpCode.Add => a + "+" + b,
            OpCode.Subtract => a + "-" + b,
            OpCode.Multiply => a + "*" + b,
            OpCode.Divide => "fl_fdiv(" + a + "," + b + ")",
            _ => "fl_frem(" + a + "," + b + ")"
        };
        Push(pc, depth - 2, WasmType.F64, code);
    }

    private void EmitCall(int pc, int depth, Instruction instruction, int id)
    {
        int callee = instruction.Operand;
        int count = instruction.Operand2;
        if (!_requireCallee(callee))
        {
            throw new WasmUnsupportedException(
                $"it calls '{_module.Functions[callee].Name}', which is outside the compute subset", pc);
        }
        TypedFunction target = _calleeTypes!(callee);
        if (target.Function.ParameterCount != count)
            throw new WasmUnsupportedException($"it calls '{target.Function.Name}' with {count} arguments", pc);
        List<string> arguments = [];
        for (int index = 0; index < count; index++)
            arguments.Add(Operand(pc, count - 1 - index, Classify(target.ParameterTypes[index])));
        WasmType result = Classify(target.ReturnType);
        string call = Name(callee) + "(" + string.Join(',', arguments) + ")";
        if (result == WasmType.Void)
            Line(call);
        else
            Push(pc, depth - count, result, call);
    }

    private Func<int, TypedFunction>? _calleeTypes;

    public WasmCEmitter WithCallees(Func<int, TypedFunction> types)
    {
        _calleeTypes = types;
        return this;
    }

    private void EmitNative(int pc, int depth, Instruction instruction)
    {
        NativeFunctionDescriptor native = _host.GetFunction(instruction.Operand);
        int count = instruction.Operand2;
        WasmType[] kinds = new WasmType[count];
        for (int index = 0; index < count; index++)
            kinds[index] = TypeAt(pc, count - 1 - index);
        string Argument(int index, WasmType to) => Operand(pc, count - 1 - index, to);
        bool numbers = kinds.All(kind => kind is WasmType.I64 or WasmType.F64);
        bool anyFloat = kinds.Any(kind => kind == WasmType.F64);
        int at = depth - count;
        string name = native.QualifiedName;
        switch (name)
        {
            case "std.Float" when count == 1 && numbers:
                Push(pc, at, WasmType.F64, Argument(0, WasmType.F64));
                return;
            case "std.Int" when count == 1 && kinds[0] == WasmType.I64:
                Push(pc, at, WasmType.I64, Argument(0, WasmType.I64));
                return;
            case "std.Int" when count == 1 && kinds[0] == WasmType.F64:
                Push(pc, at, WasmType.I64, "fl_ftoi(" + Argument(0, WasmType.F64) + ")");
                return;
            case "std.len" when count == 1 && IsList(kinds[0]):
                Push(pc, at, WasmType.I64, "(int64_t)" + Argument(0, kinds[0]) + ".n");
                return;
            case "std.min" or "std.max" when count == 2 && numbers:
            {
                string op = name == "std.min" ? "min" : "max";
                if (anyFloat)
                    Push(pc, at, WasmType.F64, "__builtin_wasm_" + op + "_f64(" + Argument(0, WasmType.F64) + "," + Argument(1, WasmType.F64) + ")");
                else
                    Push(pc, at, WasmType.I64, "fl_i" + op + "(" + Argument(0, WasmType.I64) + "," + Argument(1, WasmType.I64) + ")");
                return;
            }
            case "std.clamp" when count == 3 && numbers:
                if (anyFloat)
                    Push(pc, at, WasmType.F64, "fl_fclamp(" + Argument(0, WasmType.F64) + "," + Argument(1, WasmType.F64) + "," + Argument(2, WasmType.F64) + ")");
                else
                    Push(pc, at, WasmType.I64, "fl_iclamp(" + Argument(0, WasmType.I64) + "," + Argument(1, WasmType.I64) + "," + Argument(2, WasmType.I64) + ")");
                return;
            case "nativemath.isNaN" when count == 1:
            {
                string x = Argument(0, WasmType.F64);
                Push(pc, at, WasmType.Bool, "(" + x + "!=" + x + ")");
                return;
            }
            case "nativemath.isFinite" when count == 1:
                Push(pc, at, WasmType.Bool, "__builtin_isfinite(" + Argument(0, WasmType.F64) + ")");
                return;
            case "nativemath.sqrt" or "nativemath.abs" or "nativemath.floor" or "nativemath.ceil" when count == 1:
            {
                string builtin = name switch
                {
                    "nativemath.sqrt" => "__builtin_sqrt",
                    "nativemath.abs" => "__builtin_fabs",
                    "nativemath.floor" => "__builtin_floor",
                    _ => "__builtin_ceil"
                };
                Push(pc, at, WasmType.F64, builtin + "(" + Argument(0, WasmType.F64) + ")");
                return;
            }
            case var math when math.StartsWith("nativemath.", StringComparison.Ordinal) &&
                WasmComputeBuild.MathImports.ContainsKey(math["nativemath.".Length..]):
            {
                string function = math["nativemath.".Length..];
                if (WasmComputeBuild.MathImports[function].Arguments != count)
                    break;
                Push(pc, at, WasmType.F64, "fl_m_" + function + "(" +
                    string.Join(',', Enumerable.Range(0, count).Select(index => Argument(index, WasmType.F64))) + ")");
                return;
            }
        }
        throw new WasmUnsupportedException(
            $"it calls the native {name}, which the compute subset has not (std.math, min, max, clamp, Int and Float have it)", pc);
    }
}
