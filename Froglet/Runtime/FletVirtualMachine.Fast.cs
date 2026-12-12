using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Hosting;

namespace Froglet.Runtime;

/// <summary>
/// The virtual machine's fast path: a second dispatch loop that runs the instructions it can prove will succeed
/// and hands every other one, unexecuted, to the reference loop in <c>FletVirtualMachine.cs</c>.
/// </summary>
/// <remarks>
/// <para>
/// The reference loop is the semantics. This loop is an accelerator with one rule: an instruction it runs must
/// leave exactly the state the reference loop would have left — value stack, frames, globals, object
/// identities, instruction count — and an instruction it cannot vouch for is returned to the reference loop
/// before anything has been changed. So every error, every error code and message, every budget failure and
/// every real-time rule is still produced by the reference loop, and the fast path cannot invent a new one.
/// </para>
/// <para>
/// It wins by keeping the stack pointer, the instruction pointer, the instruction count and the current frame
/// in locals; by reading its own flat instruction array instead of the module's interface-typed list; by
/// answering type contracts from checks resolved once per site instead of looking a name up on every check;
/// and by running Int and Float arithmetic, comparisons and branches inline, without the reference loop's
/// generic paths.
/// </para>
/// <para>
/// Its instruction array has the module's indexing, one entry per bytecode instruction. A superinstruction
/// occupies the entry of the first instruction it fuses and leaves the following entries as they were, so a
/// jump into the middle of a fused sequence, a return address, an exception handler or a native member cache
/// all keep meaning what they meant. Superinstructions are private to this loop: they never enter the
/// module, so neither the typed IL tier nor the native C backend ever sees one.
/// </para>
/// <para>
/// The instruction budget is counted exactly. A plain instruction counts one; a superinstruction counts the
/// instructions it stands for and only runs when the budget has room for all of them, otherwise its first
/// instruction goes to the reference loop alone, which fails at the same instruction it always did.
/// </para>
/// <para>
/// Debugger. The reference loop runs the fast path only while no debugger is attached, and the fast path counts
/// against <c>_instructionTrap</c>, the reference loop's single check point, rather than the raw budget: with a
/// debugger attached the trap is zero, so not one instruction would run here even without that gate.
/// </para>
/// <para>
/// Drift. Where a fast case does not call the reference method it stands for, its result must still be the
/// reference loop's: VirtualMachineFastPathTests runs programs, and every corpus program, both ways and compares
/// how they end. A new opcode, or a reference handler that changes, is caught there.
/// </para>
/// </remarks>
public sealed partial class FletVirtualMachine
{
    private Instruction[] _instructionArray = [];
    private FastInstruction[] _fastCode = [];
    private FletValue[] _fastConstants = [];
    private FastFunction[] _fastFunctions = [];
    private FastTypeCheck[] _fastChecks = [];
    private FletRecordDefinition[] _fastRecords = [];
    private FastSite[] _fastSites = [];
    private Dictionary<string, FastTypeCheck> _fastChecksByName = new(StringComparer.Ordinal);
    private bool _fastPathEnabled;

    /// <summary>
    /// Whether the fast path runs. Off, every instruction goes through the reference loop: the differential
    /// tests run each program both ways.
    /// </summary>
    internal bool IsFastPathEnabled
    {
        get => _fastPathEnabled;
        set => _fastPathEnabled = value;
    }

    /// <summary>The fast path's opcodes. Values below <see cref="FirstSuperinstruction"/> mirror one bytecode instruction.</summary>
    private enum FastOp : byte
    {
        /// <summary>Always handed to the reference loop.</summary>
        Slow,
        LoadConstant,
        LoadLocal,
        StoreLocal,
        LoadGlobal,
        StoreGlobal,
        Pop,
        Duplicate,
        Add,
        Subtract,
        Multiply,
        Divide,
        Remainder,
        Negate,
        Not,
        ToBoolean,
        Equal,
        NotEqual,
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual,
        Jump,
        JumpIfFalse,
        CheckType,
        CallFlet,
        Return,
        GetRecordField,
        GetObjectField,
        SetObjectField,
        CreateObjectFieldReference,
        CreateLocalReference,
        LoadReference,
        StoreReference,
        StoreReferenceDiscard,
        CallObjectMethod,
        MakeEnum,
        IsEnumVariant,
        GetEnumPayload,
        MakeRecord,
        UpdateRecordField,
        GetIndex,
        SetIndex,
        GetIterationCount,
        GetIterationItem,
        EnterTry,
        LeaveTry,
        LeaveCatch,
        CallValue,
        LoadUpvalue,
        StoreUpvalue,
        FreshLocalCell,

        /// <summary>A CreateIndexReference whose ref provably reaches only the store that follows it.</summary>
        CreateIndexReferenceDeferred,

        /// <summary>GetNativeProperty or CallNativeMethod: a few standard members run here (<see cref="NativeDirect"/>).</summary>
        NativeMember,

        /// <summary>CopyValue: a struct object is copied, any other value is left as it is.</summary>
        CopyValue,

        /// <summary>Runs the reference handler of the instruction without leaving this loop.</summary>
        Handler,

        // Superinstructions. Each stands for the sequence in its comment and behaves exactly as that sequence
        // would, except that it does not write the scratch slots above the stack pointer the sequence would
        // have pushed to and popped from: slots at or above the stack pointer are dead, and nothing reads them.
        // `op` is an arithmetic or comparison opcode, held in Sub.

        FirstSuperinstruction = 128,

        /// <summary>LoadLocal A; LoadLocal B.</summary>
        LoadLocalLocal = FirstSuperinstruction,

        /// <summary>LoadLocal A; LoadConstant B.</summary>
        LoadLocalConstant,

        /// <summary>LoadLocal A; LoadConstant B; op.</summary>
        ArithmeticLocalConstant,

        /// <summary>LoadLocal A; LoadLocal B; op.</summary>
        ArithmeticLocalLocal,

        /// <summary>LoadLocal A; LoadConstant B; op; StoreLocal C.</summary>
        ArithmeticLocalConstantStore,

        /// <summary>LoadLocal A; LoadLocal B; op; StoreLocal C.</summary>
        ArithmeticLocalLocalStore,

        /// <summary>LoadConstant B; op.</summary>
        ArithmeticConstant,

        /// <summary>LoadLocal A; op.</summary>
        ArithmeticLocal,

        /// <summary>op; StoreLocal C.</summary>
        ArithmeticStore,

        /// <summary>op (a comparison); JumpIfFalse C.</summary>
        CompareJump,

        /// <summary>LoadLocal A; LoadLocal B; op (a comparison); JumpIfFalse C.</summary>
        CompareLocalLocalJump,

        /// <summary>LoadLocal A; LoadConstant B; op (a comparison); JumpIfFalse C.</summary>
        CompareLocalConstantJump,

        /// <summary>CheckType (check B); StoreLocal C.</summary>
        CheckTypeStoreLocal,

        /// <summary>LoadLocal A; GetRecordField (field C of record B).</summary>
        LoadLocalRecordField
    }

    /// <summary>One entry of the fast instruction array.</summary>
    private struct FastInstruction
    {
        public FastOp Op;

        /// <summary>How many bytecode instructions this entry stands for, and so how many it counts.</summary>
        public byte Length;

        /// <summary>The arithmetic or comparison opcode a superinstruction applies.</summary>
        public FastOp Sub;

        public int A;
        public int B;
        public int C;
    }

    /// <summary>What a call needs to know about its callee, resolved once.</summary>
    private sealed class FastFunction
    {
        public int EntryPoint;
        public int ParameterCount;
        public int LocalCount;

        /// <summary>
        /// No ref parameter, no captured local, no captured environment and valid metadata: the call needs
        /// nothing but its arguments' contracts checked, a frame pushed and its locals cleared.
        /// </summary>
        public bool IsSimpleCall;

        public FastTypeCheck?[] ParameterChecks = [];
        public bool[] ParameterIsReference = [];
        public bool HasReferenceParameters;
        public int CaptureCount;

        /// <summary>Valid metadata and no captured local: a closure call needs only its environment's size checked.</summary>
        public bool IsClosureCall;
        public FastTypeCheck? ReturnCheck;
    }

    /// <summary>
    /// What one instruction site learnt, or was given, ahead of time: a monomorphic cache for an object
    /// operation (the last class and what it answered) or the contracts of a construction.
    /// </summary>
    /// <remarks>
    /// A class definition is immutable, so what a site computes from one — a field's compatibility and
    /// contract, a method's implementation — stays true for it; another class simply recomputes.
    /// </remarks>
    private sealed class FastSite
    {
        public FletClass? Class;
        public bool Valid;
        public bool IsConst;
        public int CalleeId;
        public FastTypeCheck? Check;
        public FastTypeCheck?[] Checks = [];
        public string? Name;
        public string? VariantName;
        public FletRecordDefinition? Record;
        /// <summary>The one value of a payload-free enum variant built at this site, made at its first use.</summary>
        public FletValue? EmptyVariant;

        /// <summary>A native member site: its arguments after the receiver, and whether it reads a property.</summary>
        public int NativeArgumentCount;
        public bool NativeIsProperty;

        /// <summary>The receiver kind <see cref="Direct"/> was learned for; null before the first run.</summary>
        public FletValueKind? NativeReceiverKind;

        /// <summary>What this site runs in the fast loop for <see cref="NativeReceiverKind"/>.</summary>
        public NativeDirect Direct;
    }

    /// <summary>
    /// The standard members a native member site runs without its reference handler: each is the member the
    /// host resolves for the receiver's type, cannot fail, takes no ref, and is one line of the standard module.
    /// </summary>
    private enum NativeDirect : byte
    {
        /// <summary>The reference handler runs the member.</summary>
        None,
        ListAdd,
        ListLength,
        StringLength,
        MapLength
    }

    /// <summary>
    /// A type contract of one written name, resolved once, answering what
    /// <see cref="IsRuntimeValueAssignableTo(FletValue, string)"/> would answer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A contract that reduces to a kind test is answered by the same <see cref="FletRuntimeTypeCheck"/> the
    /// module caches. Any other is answered by the full check
    /// (<see cref="IsUnresolvedRuntimeValueAssignableTo"/>), memoised only where its answer provably depends on
    /// less than the whole value. No second rule of assignability exists here: every memo stores an answer
    /// the full check gave.
    /// </para>
    /// <para>
    /// What the full check reads, by value kind, for a fixed name:
    /// </para>
    /// <list type="bullet">
    /// <item>Null, Bool, Length, LengthUnit, String, List, Map, Error, Ref, Future, Set, Deque, PriorityQueue:
    /// only the kind. Every branch tests the kind, and <see cref="FletTypeFacts.GetTypeName"/> is a constant for
    /// each of them. Memoised per kind.</item>
    /// <item>An object: only its class, an immutable definition. Memoised for the last class seen.</item>
    /// <item>An enum: only its enum name, unless the name or one of its nullable forms is a <c>Result</c> or a
    /// function type, whose checks read the payload or the closure. Memoised for the last enum name seen when
    /// the name allows it.</item>
    /// <item>A <c>Result&lt;S, E&gt;</c> name: the full check's loop parses it, then starts over on the payload
    /// with S or E — exactly a fresh check of the payload. The name is parsed once here and the payload goes to
    /// the check of S or E.</item>
    /// <item>A function, against a function type: whether the closure belongs to this module (tested every
    /// time, it is a reference comparison) and then only its <see cref="FletFunction"/>, an immutable
    /// definition. Memoised for the last definition seen. Against a name with no function type in its nullable
    /// chain: only the kind, memoised per kind.</item>
    /// <item>Int and Float (a range), records and native objects: the value itself. Not memoised.</item>
    /// </list>
    /// </remarks>
    private sealed class FastTypeCheck
    {
        private readonly BytecodeModule _module;
        private readonly string _name;
        private readonly FletRuntimeTypeCheck _resolved;
        private readonly bool _widensIntegers;
        private readonly sbyte[] _kindAnswers = new sbyte[32];
        private readonly bool _enumNameDecides;
        private readonly bool _isFunctionType;
        private readonly bool _functionKindDecides;
        private FletFunction? _lastFunction;
        private bool _lastFunctionAccepted;
        private readonly FastTypeCheck? _okCheck;
        private readonly FastTypeCheck? _errorCheck;
        private FletClass? _lastClass;
        private bool _lastClassAccepted;
        private string? _lastEnumName;
        private bool _lastEnumAccepted;

        /// <param name="module">The module whose records and contracts the name is read against.</param>
        /// <param name="name">The written type name.</param>
        /// <param name="unresolvedOnly">
        /// True for the payload check of a <c>Result</c>: the full check's loop answers the payload without the
        /// resolved shortcut, so this check must too.
        /// </param>
        public FastTypeCheck(BytecodeModule module, string name, bool unresolvedOnly = false)
        {
            _module = module;
            _name = name;
            _resolved = unresolvedOnly ? FletRuntimeTypeCheck.Unresolved : module.GetRuntimeTypeCheck(name);
            _widensIntegers = _resolved.WidensIntegers;

            if (!FletTypeFacts.IsNullableType(name) &&
                FletTypeFacts.TryGetResultTypes(name, out string successType, out string errorType))
            {
                _okCheck = new FastTypeCheck(module, successType, unresolvedOnly: true);
                _errorCheck = new FastTypeCheck(module, errorType, unresolvedOnly: true);
            }

            _isFunctionType = FletTypeFacts.IsFunctionType(name);
            _enumNameDecides = true;
            _functionKindDecides = true;
            string current = name;
            while (true)
            {
                bool isFunction = FletTypeFacts.IsFunctionType(current);
                if (isFunction)
                    _functionKindDecides = false;
                if (isFunction || FletTypeFacts.TryGetResultTypes(current, out _, out _))
                {
                    _enumNameDecides = false;
                    break;
                }
                if (!FletTypeFacts.IsNullableType(current))
                    break;
                string inner = FletTypeFacts.GetNonNullableTypeName(current);
                if (inner == current)
                    break;
                current = inner;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Accepts(in FletValue value) =>
            _resolved.Shape != FletRuntimeTypeCheck.Kind.Unresolved ? _resolved.Accepts(value) : AcceptsUnresolved(value);

        /// <summary>
        /// <see cref="Accepts"/> for a value on its way into a place declared with this name, which it then
        /// becomes what the place holds: an Int under a floating-point type turns into its Float, as
        /// <see cref="StoreAs(BytecodeModule, FletValue, string)"/> does on the reference path.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Admits(ref FletValue value)
        {
            if (!Accepts(value))
                return false;
            if (_widensIntegers && value.Kind == FletValueKind.Integer)
                value = FletValue.FromFloat(value.AsInteger());
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool AcceptsUnresolved(FletValue value)
        {
            switch (value.Kind)
            {
                case FletValueKind.Null:
                case FletValueKind.Bool:
                case FletValueKind.Length:
                case FletValueKind.LengthUnit:
                case FletValueKind.String:
                case FletValueKind.List:
                case FletValueKind.Map:
                case FletValueKind.Error:
                case FletValueKind.Reference:
                case FletValueKind.Future:
                case FletValueKind.Set:
                case FletValueKind.Deque:
                case FletValueKind.PriorityQueue:
                {
                    ref sbyte answer = ref _kindAnswers[(int)value.Kind];
                    if (answer == 0)
                        answer = IsUnresolvedRuntimeValueAssignableTo(_module, value, _name) ? (sbyte)1 : (sbyte)-1;
                    return answer > 0;
                }

                case FletValueKind.Object:
                {
                    FletClass definition = ((FletObject)value.RawReference!).ClassDefinition;
                    if (ReferenceEquals(definition, _lastClass))
                        return _lastClassAccepted;
                    bool accepted = IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                    _lastClass = definition;
                    _lastClassAccepted = accepted;
                    return accepted;
                }

                case FletValueKind.Function when _isFunctionType:
                {
                    // The full check's ownership test, then an answer that reads only the closure's definition.
                    FletClosure closure = (FletClosure)value.RawReference!;
                    bool belongsToModule = closure.Owner is { } owner
                        ? ReferenceEquals(owner._module, _module)
                        : (uint)closure.FunctionId < (uint)_module.Functions.Count &&
                          ReferenceEquals(_module.Functions[closure.FunctionId], closure.Function);
                    if (!belongsToModule)
                        return false;
                    if (ReferenceEquals(closure.Function, _lastFunction))
                        return _lastFunctionAccepted;
                    bool accepted = IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                    _lastFunction = closure.Function;
                    _lastFunctionAccepted = accepted;
                    return accepted;
                }

                case FletValueKind.Function when _functionKindDecides:
                {
                    ref sbyte answer = ref _kindAnswers[(int)value.Kind];
                    if (answer == 0)
                        answer = IsUnresolvedRuntimeValueAssignableTo(_module, value, _name) ? (sbyte)1 : (sbyte)-1;
                    return answer > 0;
                }

                case FletValueKind.Enum when _okCheck is not null:
                {
                    // The full check's loop, once round: the payload is then checked from the top against S or E.
                    FletEnumValue result = (FletEnumValue)value.RawReference!;
                    if (result.EnumName != FletTypeFacts.Result || result.Payload.Count != 1)
                        return false;
                    return result.VariantName switch
                    {
                        "Ok" => _okCheck.Accepts(result.Payload[0]),
                        "Err" => _errorCheck!.Accepts(result.Payload[0]),
                        _ => false
                    };
                }

                case FletValueKind.Enum when _enumNameDecides:
                {
                    string enumName = ((FletEnumValue)value.RawReference!).EnumName;
                    if (_lastEnumName is not null && string.Equals(enumName, _lastEnumName, StringComparison.Ordinal))
                        return _lastEnumAccepted;
                    bool accepted = IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
                    _lastEnumName = enumName;
                    _lastEnumAccepted = accepted;
                    return accepted;
                }

                default:
                    // A Result name checked against a non-enum: the full check's loop answers false without
                    // reading anything else, and so does the full check called here.
                    return IsUnresolvedRuntimeValueAssignableTo(_module, value, _name);
            }
        }
    }

    /// <summary>The check of a written type name, shared by every site that writes the same name.</summary>
    private FastTypeCheck? CheckFor(string? typeName)
    {
        if (typeName is null)
            return null;
        if (!_fastChecksByName.TryGetValue(typeName, out FastTypeCheck? check))
        {
            check = new FastTypeCheck(_module, typeName);
            _fastChecksByName.Add(typeName, check);
        }
        return check;
    }

    private void InitializeFastPath()
    {
        _instructionArray = _module.Instructions as Instruction[] ?? [.. _module.Instructions];
        _fastConstants = _module.Constants as FletValue[] ?? [.. _module.Constants];
        _fastRecords = _module.Records as FletRecordDefinition[] ?? [.. _module.Records];

        List<FastTypeCheck> checks = [];

        int instructionCount = _instructionArray.Length;
        _fastFunctions = new FastFunction[_module.Functions.Count];
        for (int id = 0; id < _fastFunctions.Length; id++)
        {
            FletFunction function = _module.Functions[id];
            FastFunction fast = new()
            {
                EntryPoint = function.EntryPoint,
                ParameterCount = function.ParameterCount,
                LocalCount = function.LocalCount,
                ParameterChecks = new FastTypeCheck?[function.ParameterCount],
                ParameterIsReference = new bool[function.ParameterCount],
                ReturnCheck = CheckFor(function.RuntimeReturnTypeName ?? function.ReturnTypeName)
            };
            bool simple = function.LocalCount >= function.ParameterCount &&
                (uint)function.EntryPoint < (uint)instructionCount &&
                function.CapturedLocals.Count == 0 &&
                function.Captures.Count == 0 &&
                // A function tiered loading watches is entered through EnterFunction, where its call is counted.
                _callRedirect?.Watches(id) != true;
            for (int index = 0; index < function.ParameterCount; index++)
            {
                FletParameterInfo parameter = function.Parameters[index];
                fast.ParameterIsReference[index] = parameter.IsReference;
                fast.HasReferenceParameters |= parameter.IsReference;
                fast.ParameterChecks[index] = CheckFor(parameter.RuntimeTypeName ?? parameter.TypeName);
            }
            fast.IsSimpleCall = simple;
            fast.CaptureCount = function.Captures.Count;
            fast.IsClosureCall = function.LocalCount >= function.ParameterCount &&
                (uint)function.EntryPoint < (uint)instructionCount &&
                function.CapturedLocals.Count == 0;
            _fastFunctions[id] = fast;
        }

        Dictionary<int, int> checkByConstant = [];
        List<FastSite> sites = [];
        _fastCode = new FastInstruction[instructionCount];
        for (int index = 0; index < instructionCount; index++)
        {
            Instruction instruction = _instructionArray[index];
            ref FastInstruction fast = ref _fastCode[index];
            fast.Length = 1;
            fast.A = instruction.Operand;
            fast.B = instruction.Operand2;
            fast.Op = IsTraced(index) ? FastOp.Slow : TranslateInstruction(instruction, index, instructionCount);
            if (fast.Op == FastOp.CheckType)
            {
                if (!checkByConstant.TryGetValue(instruction.Operand, out int checkIndex))
                {
                    checkIndex = checks.Count;
                    checks.Add(CheckFor(_fastConstants[instruction.Operand].AsString())!);
                    checkByConstant.Add(instruction.Operand, checkIndex);
                }
                fast.B = checkIndex;
            }
            else if (fast.Op is FastOp.GetObjectField or FastOp.SetObjectField or FastOp.CreateObjectFieldReference or
                FastOp.StoreReference or FastOp.StoreReferenceDiscard or FastOp.CallObjectMethod or
                FastOp.MakeEnum or FastOp.IsEnumVariant or FastOp.MakeRecord or FastOp.UpdateRecordField or
                FastOp.NativeMember)
            {
                fast.C = sites.Count;
                sites.Add(CreateSite(fast.Op, instruction));
            }
        }
        _fastSites = [.. sites];
        MarkDeferredIndexReferences();

        _fastChecks = [.. checks];
        FuseSuperinstructions();
        _fastPathEnabled = true;
    }

    /// <summary>
    /// Replaces the entry of each instruction that starts a fusable sequence with a superinstruction. Every
    /// index is considered on its own and the longest sequence wins, so an entry inside a fused sequence keeps
    /// its own (possibly fused) form for a jump that lands there.
    /// </summary>
    /// <remarks>
    /// Only instructions that already translated to a plain fast opcode are fused, so every operand a
    /// superinstruction reads was checked by <see cref="TranslateInstruction"/>; a sequence that includes an
    /// instruction left to the reference loop is never fused.
    /// </remarks>
    private void FuseSuperinstructions()
    {
        FastInstruction[] code = _fastCode;
        FastInstruction[] fused = (FastInstruction[])code.Clone();
        FastOp OpAt(int index) => index < code.Length ? code[index].Op : FastOp.Slow;
        static bool IsArithmetic(FastOp op) => op is >= FastOp.Add and <= FastOp.Remainder;
        static bool IsComparison(FastOp op) => op is >= FastOp.Less and <= FastOp.GreaterOrEqual;

        for (int index = 0; index < code.Length; index++)
        {
            FastOp first = OpAt(index);
            FastOp second = OpAt(index + 1);
            FastOp third = OpAt(index + 2);
            FastOp fourth = OpAt(index + 3);
            ref FastInstruction target = ref fused[index];

            if (first == FastOp.LoadLocal && second is FastOp.LoadLocal or FastOp.LoadConstant)
            {
                bool constant = second == FastOp.LoadConstant;
                if (IsArithmetic(third) && fourth == FastOp.StoreLocal)
                {
                    Set(ref target,
                        constant ? FastOp.ArithmeticLocalConstantStore : FastOp.ArithmeticLocalLocalStore,
                        4, third, code[index].A, code[index + 1].A, code[index + 3].A);
                    continue;
                }
                if (IsComparison(third) && fourth == FastOp.JumpIfFalse)
                {
                    Set(ref target,
                        constant ? FastOp.CompareLocalConstantJump : FastOp.CompareLocalLocalJump,
                        4, third, code[index].A, code[index + 1].A, code[index + 3].A);
                    continue;
                }
                if (IsArithmetic(third))
                {
                    Set(ref target,
                        constant ? FastOp.ArithmeticLocalConstant : FastOp.ArithmeticLocalLocal,
                        3, third, code[index].A, code[index + 1].A, 0);
                    continue;
                }
                Set(ref target,
                    constant ? FastOp.LoadLocalConstant : FastOp.LoadLocalLocal,
                    2, FastOp.Slow, code[index].A, code[index + 1].A, 0);
                continue;
            }
            if (first == FastOp.LoadLocal && second == FastOp.GetRecordField)
            {
                Set(ref target, FastOp.LoadLocalRecordField, 2, FastOp.Slow,
                    code[index].A, code[index + 1].B, code[index + 1].A);
                continue;
            }
            if (first == FastOp.LoadLocal && IsArithmetic(second))
            {
                Set(ref target, FastOp.ArithmeticLocal, 2, second, code[index].A, 0, 0);
                continue;
            }
            if (first == FastOp.LoadConstant && IsArithmetic(second))
            {
                Set(ref target, FastOp.ArithmeticConstant, 2, second, 0, code[index].A, 0);
                continue;
            }
            if (IsArithmetic(first) && second == FastOp.StoreLocal)
            {
                Set(ref target, FastOp.ArithmeticStore, 2, first, 0, 0, code[index + 1].A);
                continue;
            }
            if (IsComparison(first) && second == FastOp.JumpIfFalse)
            {
                Set(ref target, FastOp.CompareJump, 2, first, 0, 0, code[index + 1].A);
                continue;
            }
            if (first == FastOp.CheckType && second == FastOp.StoreLocal)
                Set(ref target, FastOp.CheckTypeStoreLocal, 2, FastOp.Slow, 0, code[index].B, code[index + 1].A);
        }

        _fastCode = fused;

        static void Set(ref FastInstruction target, FastOp op, byte length, FastOp sub, int a, int b, int c)
        {
            target.Op = op;
            target.Length = length;
            target.Sub = sub;
            target.A = a;
            target.B = b;
            target.C = c;
        }
    }

    /// <summary>
    /// Marks each CreateIndexReference whose ref can only be read by the StoreReference or
    /// StoreReferenceDiscard that consumes it, so the fast path may build it without allocating
    /// (<see cref="FletReferenceKind.CompactIndex"/>).
    /// </summary>
    /// <remarks>
    /// The walk follows the value stack from the instruction after the reference: every instruction until the
    /// store must have a known stack effect and never reach below the ref, and none may be a jump target or a
    /// function entry, so the region is entered only through the reference and left only through the store
    /// (or an exception, which discards the ref). A call inside the region runs in frames above the ref. The
    /// ref is therefore never duplicated, compared, hashed, passed or kept: the one thing that tells a compact
    /// reference from an ordinary one, its encoding, cannot be observed.
    /// </remarks>
    private void MarkDeferredIndexReferences()
    {
        Instruction[] instructions = _instructionArray;
        HashSet<int> entries = [];
        foreach (Instruction instruction in instructions)
        {
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.EnterTry)
                entries.Add(instruction.Operand);
        }
        foreach (FletFunction function in _module.Functions)
            entries.Add(function.EntryPoint);

        for (int start = 0; start < instructions.Length; start++)
        {
            if (instructions[start].OpCode != OpCode.CreateIndexReference || _fastCode[start].Op != FastOp.Handler)
                continue;
            int depth = 0;
            for (int index = start + 1; index < instructions.Length && index - start <= 64; index++)
            {
                if (entries.Contains(index))
                    break;
                Instruction instruction = instructions[index];
                if (depth == 1 && instruction.OpCode is OpCode.StoreReference or OpCode.StoreReferenceDiscard)
                {
                    _fastCode[start].Op = FastOp.CreateIndexReferenceDeferred;
                    break;
                }
                if (!TryGetStackEffect(instruction, out int pops, out int pushes) || pops > depth)
                    break;
                depth += pushes - pops;
            }
        }
    }

    /// <summary>The values an instruction pops and pushes, for the opcodes a deferred region may contain.</summary>
    private static bool TryGetStackEffect(Instruction instruction, out int pops, out int pushes)
    {
        pushes = 1;
        switch (instruction.OpCode)
        {
            // Locals and globals live below every operand slot of their frame (the deferred reference
            // checks that it sits above its frame's locals), so a store to one cannot reach the ref.
            case OpCode.StoreLocal:
            case OpCode.StoreGlobal:
            case OpCode.Pop:
                pops = 1;
                pushes = 0;
                return true;
            case OpCode.Duplicate:
                pops = 1;
                pushes = 2;
                return true;
            case OpCode.LoadLocal:
            case OpCode.LoadConstant:
            case OpCode.LoadGlobal:
            case OpCode.LoadUpvalue:
                pops = 0;
                return true;
            case OpCode.Not:
            case OpCode.Negate:
            case OpCode.ToBoolean:
            case OpCode.CheckType:
            case OpCode.CopyValue:
            case OpCode.GetRecordField:
            case OpCode.GetObjectField:
            case OpCode.GetEnumPayload:
            case OpCode.IsEnumVariant:
            case OpCode.GetNativeProperty:
                pops = 1;
                return true;
            case OpCode.Add:
            case OpCode.Subtract:
            case OpCode.Multiply:
            case OpCode.Divide:
            case OpCode.Remainder:
            case OpCode.Equal:
            case OpCode.NotEqual:
            case OpCode.Less:
            case OpCode.LessOrEqual:
            case OpCode.Greater:
            case OpCode.GreaterOrEqual:
            case OpCode.GetIndex:
            case OpCode.UpdateRecordField:
                pops = 2;
                return true;
            case OpCode.CallFlet:
            case OpCode.CallNative:
            case OpCode.MakeRecord:
                pops = instruction.Operand2;
                return pops >= 0;
            case OpCode.CallObjectMethod:
            case OpCode.CallNativeMethod:
                pops = instruction.Operand2 + 1;
                return instruction.Operand2 >= 0;
            default:
                pops = 0;
                pushes = 0;
                return false;
        }
    }

    /// <summary>The ahead-of-time part of a site: the contracts a construction checks, the names a match reads.</summary>
    private FastSite CreateSite(FastOp op, Instruction instruction)
    {
        FastSite site = new();
        switch (op)
        {
            case FastOp.CallObjectMethod:
                site.Name = _fastConstants[instruction.Operand].AsString();
                break;
            case FastOp.MakeEnum:
            {
                FletEnumVariantDefinition variant = _module.Enums[instruction.Operand].Variants[instruction.Operand2];
                site.Name = _module.Enums[instruction.Operand].Name;
                site.VariantName = variant.Name;
                site.Checks = new FastTypeCheck?[variant.PayloadTypes.Count];
                for (int index = 0; index < site.Checks.Length; index++)
                    site.Checks[index] = CheckFor(variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index]);
                break;
            }
            case FastOp.IsEnumVariant:
                site.Name = _module.Enums[instruction.Operand].Name;
                site.VariantName = _module.Enums[instruction.Operand].Variants[instruction.Operand2].Name;
                break;
            case FastOp.MakeRecord:
            {
                FletRecordDefinition record = _fastRecords[instruction.Operand];
                site.Record = record;
                site.Checks = new FastTypeCheck?[record.Fields.Count];
                for (int index = 0; index < site.Checks.Length; index++)
                    site.Checks[index] = CheckFor(record.Fields[index].RuntimeTypeName ?? record.Fields[index].TypeName);
                break;
            }
            case FastOp.UpdateRecordField:
            {
                FletRecordDefinition record = _fastRecords[instruction.Operand2];
                FletRecordFieldDefinition field = record.Fields[instruction.Operand];
                site.Record = record;
                site.Check = CheckFor(field.RuntimeTypeName ?? field.TypeName);
                break;
            }
            case FastOp.NativeMember:
                // An invalid name stays null, and the site then never runs a member here: the reference handler
                // reports FLET9014.
                if ((uint)instruction.Operand < (uint)_fastConstants.Length &&
                    _fastConstants[instruction.Operand].Kind == FletValueKind.String)
                {
                    site.Name = _fastConstants[instruction.Operand].AsString();
                }
                site.NativeIsProperty = instruction.OpCode == OpCode.GetNativeProperty;
                site.NativeArgumentCount = site.NativeIsProperty ? 0 : instruction.Operand2;
                break;
        }
        return site;
    }

    /// <summary>
    /// Fills a native member site's cache for a receiver of <paramref name="kind"/>: which standard member, if
    /// any, the reference handler would call for it, with this site's name and argument count.
    /// </summary>
    /// <remarks>
    /// Only List, String and Map receivers are learned: their type name is a constant of their kind, so the
    /// member the host resolves depends on nothing else, and none of the handler's special receivers (Length,
    /// a worker step, an Error object) is one of them. The member must be the standard module's own function,
    /// compared as a delegate, so a host that registers another one keeps its member.
    /// </remarks>
    private void LearnNativeMemberSite(FastSite site, FletValueKind kind)
    {
        site.NativeReceiverKind = kind;
        site.Direct = NativeDirect.None;
        string? typeName = kind switch
        {
            FletValueKind.List => FletTypeFacts.List,
            FletValueKind.String => FletTypeFacts.String,
            FletValueKind.Map => FletTypeFacts.Map,
            _ => null
        };
        if (typeName is null || site.Name is null ||
            !_host.TryResolveMember(typeName, site.Name, out NativeMemberDescriptor? member) || member is null ||
            member.Kind != (site.NativeIsProperty ? NativeMemberKind.Property : NativeMemberKind.Method) ||
            site.NativeArgumentCount < member.MinimumArguments || site.NativeArgumentCount > member.MaximumArguments)
        {
            return;
        }
        foreach (FletNativeParameterInfo parameter in member.Parameters)
        {
            if (parameter.IsReference)
                return;
        }

        FletNativeFunction implementation = member.Implementation;
        site.Direct = (kind, site.NativeArgumentCount) switch
        {
            (FletValueKind.List, 1) when implementation == StandardListAdd => NativeDirect.ListAdd,
            (FletValueKind.List, 0) when implementation == StandardListLength => NativeDirect.ListLength,
            (FletValueKind.String, 0) when implementation == StandardStringLength => NativeDirect.StringLength,
            (FletValueKind.Map, 0) when implementation == StandardMapLength => NativeDirect.MapLength,
            _ => NativeDirect.None
        };
    }

    // The standard module's functions, as delegates: a delegate equals another over the same static method.
    private static readonly FletNativeFunction StandardListAdd = StandardLibrary.StandardFletModule.ListAdd;
    private static readonly FletNativeFunction StandardListLength = StandardLibrary.StandardFletModule.ListLength;
    private static readonly FletNativeFunction StandardStringLength = StandardLibrary.StandardFletModule.StringLength;
    private static readonly FletNativeFunction StandardMapLength = StandardLibrary.StandardFletModule.MapLength;

    /// <summary>
    /// Fills an object site's cache for <paramref name="definition"/>: whether the instruction's field
    /// access is valid for it, whether the field is constant, and the field's contract.
    /// </summary>
    private void LearnFieldSite(FastSite site, FletClass definition, int fieldSlot, int classId)
    {
        site.Class = definition;
        site.Valid = definition.IsCompatibleWithClassId(classId) && (uint)fieldSlot < (uint)definition.Fields.Count;
        if (!site.Valid)
            return;
        FletField field = definition.Fields[fieldSlot];
        site.IsConst = field.IsConst;
        site.Check = field.TypeName is null ? null : CheckFor(field.RuntimeTypeName ?? field.TypeName);
    }

    /// <summary>
    /// Fills a reference site's cache for the field <paramref name="fieldSlot"/> of <paramref name="definition"/>,
    /// as a ref store reads it: no class compatibility test, only the slot.
    /// </summary>
    private void LearnReferenceFieldSite(FastSite site, FletClass definition, int fieldSlot)
    {
        site.Class = definition;
        site.CalleeId = fieldSlot;
        site.Valid = (uint)fieldSlot < (uint)definition.Fields.Count;
        if (!site.Valid)
            return;
        FletField field = definition.Fields[fieldSlot];
        site.IsConst = field.IsConst;
        site.Check = field.TypeName is null ? null : CheckFor(field.RuntimeTypeName ?? field.TypeName);
    }

    /// <summary>Fills a method site's cache for <paramref name="definition"/>.</summary>
    private void LearnMethodSite(FastSite site, FletClass definition, int argumentCount)
    {
        site.Class = definition;
        FletMethod? method = definition.FindMethod(site.Name!);
        site.Valid = method is { IsAbstract: false } &&
            (uint)method.FunctionId < (uint)_fastFunctions.Length &&
            _fastFunctions[method.FunctionId].IsSimpleCall &&
            argumentCount + 1 == _fastFunctions[method.FunctionId].ParameterCount;
        site.CalleeId = site.Valid ? method!.FunctionId : -1;
    }

    /// <summary>
    /// Reads through a ref as <c>ExecuteLoadReference</c> does, for the targets that cannot run code; false
    /// for a native property, an index, or a target that is no longer valid. <paramref name="stackLimit"/> is
    /// the stack pointer the reference handler would compare a local ref with.
    /// </summary>
    private bool TryLoadReference(in FletValue reference, FletValue[] stack, int stackLimit, out FletValue value)
    {
        ulong slot = (ulong)reference.RawBits;
        switch (reference.ReferenceKind)
        {
            case FletReferenceKind.Local:
                if (slot >= (ulong)stackLimit)
                    break;
                value = stack[(int)slot];
                return true;
            case FletReferenceKind.Global:
                if (slot >= (ulong)_globals.Length)
                    break;
                value = LoadGlobal((int)slot);
                return true;
            case FletReferenceKind.ObjectField:
            {
                FletObject target = (FletObject)reference.RawReference!;
                if (slot >= (ulong)target.ClassDefinition.Fields.Count)
                    break;
                value = target.GetField((int)slot);
                return true;
            }
            case FletReferenceKind.External:
                value = ((FletReferenceCell)reference.RawReference!).Value;
                return true;
        }
        value = default;
        return false;
    }

    /// <summary>
    /// The callee a <c>CallObjectMethod</c> site resolves to for <paramref name="receiver"/>'s class, or -1 when
    /// the call is not a simple one (the reference handler then reports whatever is wrong).
    /// </summary>
    private int FindMethodSite(in FletValue receiver, int siteIndex, int argumentCount)
    {
        if (receiver.Kind != FletValueKind.Object)
            return -1;
        FletClass definition = ((FletObject)receiver.RawReference!).ClassDefinition;
        FastSite site = _fastSites[siteIndex];
        if (!ReferenceEquals(site.Class, definition))
            LearnMethodSite(site, definition, argumentCount);
        return site.Valid ? site.CalleeId : -1;
    }

    /// <summary>
    /// EnterFunction's argument checks for a callee with ref parameters: a ref argument must be a ref whose
    /// target can be read without running code, and its contract is checked on the value it reads (the frame
    /// keeps the ref); any other argument must not be a ref.
    /// </summary>
    private bool CheckReferenceArguments(FastFunction callee, FletValue[] stack, int basePointer, int sp)
    {
        FastTypeCheck?[] parameterChecks = callee.ParameterChecks;
        bool[] parameterIsReference = callee.ParameterIsReference;
        for (int index = 0; index < parameterChecks.Length; index++)
        {
            FletValue argument = stack[basePointer + index];
            if (parameterIsReference[index])
            {
                if (argument.Kind != FletValueKind.Reference ||
                    !TryLoadReference(argument, stack, sp, out FletValue referenced))
                    return false;
                argument = referenced;
                // The frame keeps the ref: its target is typed as the parameter is (refs are invariant).
                FastTypeCheck? referenceCheck = parameterChecks[index];
                if (referenceCheck is not null && !referenceCheck.Accepts(argument))
                    return false;
                continue;
            }
            if (argument.Kind == FletValueKind.Reference)
                return false;
            FastTypeCheck? check = parameterChecks[index];
            if (check is not null && !check.Admits(ref stack[basePointer + index]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// <c>CallValue</c> on a closure of this machine whose function captures no local: ExecuteCallValue's
    /// checks, then EnterFunction's, then the same moves (arguments down over the callee, a frame whose
    /// upvalues are the closure's cells). Returns the new stack pointer, or -1 with nothing changed.
    /// </summary>
    private int TryEnterClosure(FletValue[] stack, int sp, int argumentCount, int instructionPointer, out int entryPoint)
    {
        entryPoint = 0;
        int targetIndex = sp - argumentCount - 1;
        if (targetIndex < 0)
            return -1;
        ref FletValue target = ref stack[targetIndex];
        if (target.Kind != FletValueKind.Function)
            return -1;
        FletClosure closure = (FletClosure)target.RawReference!;
        if (!ReferenceEquals(closure.Owner, this) || (uint)closure.FunctionId >= (uint)_fastFunctions.Length)
            return -1;
        FastFunction callee = _fastFunctions[closure.FunctionId];
        if (!callee.IsClosureCall || argumentCount != callee.ParameterCount ||
            callee.CaptureCount != closure.Cells.Length || _callFramePointer == _callFrames.Length)
            return -1;
        int basePointer = targetIndex;
        int frameTop = basePointer + callee.LocalCount;
        if (frameTop > stack.Length)
            return -1;
        // EnterFunction runs after the arguments moved down one slot, so a local ref may point one slot
        // lower than it did; it reads them where they will be.
        if (callee.HasReferenceParameters)
            return -1;
        FastTypeCheck?[] parameterChecks = callee.ParameterChecks;
        for (int index = 0; index < argumentCount; index++)
        {
            ref FletValue argument = ref stack[targetIndex + 1 + index];
            FastTypeCheck? check = parameterChecks[index];
            if (argument.Kind == FletValueKind.Reference || (check is not null && !check.Admits(ref argument)))
                return -1;
        }

        Array.Copy(stack, targetIndex + 1, stack, targetIndex, argumentCount);
        stack[sp - 1] = default;
        for (int slot = sp - 1; slot < frameTop; slot++)
            stack[slot] = default;
        _callFrames[_callFramePointer++] = new CallFrame(
            instructionPointer, basePointer, callee.LocalCount, closure.FunctionId, null, closure.Cells);
        entryPoint = callee.EntryPoint;
        return frameTop;
    }

    /// <summary><c>GetObjectField</c> in place on the receiver's slot, when the access is valid.</summary>
    private bool TryGetObjectFieldFast(ref FletValue receiver, in FastInstruction instruction)
    {
        if (receiver.Kind != FletValueKind.Object)
            return false;
        FletObject target = (FletObject)receiver.RawReference!;
        FastSite site = _fastSites[instruction.C];
        if (!ReferenceEquals(site.Class, target.ClassDefinition))
            LearnFieldSite(site, target.ClassDefinition, instruction.A, instruction.B);
        if (!site.Valid)
            return false;
        receiver = target.GetField(instruction.A);
        return true;
    }

    /// <summary><c>CreateObjectFieldReference</c> in place on the receiver's slot, when the field may be referenced.</summary>
    private bool TryCreateObjectFieldReferenceFast(ref FletValue receiver, in FastInstruction instruction)
    {
        if (receiver.Kind != FletValueKind.Object)
            return false;
        FletObject target = (FletObject)receiver.RawReference!;
        FastSite site = _fastSites[instruction.C];
        if (!ReferenceEquals(site.Class, target.ClassDefinition))
            LearnFieldSite(site, target.ClassDefinition, instruction.A, instruction.B);
        if (!site.Valid || site.IsConst)
            return false;
        receiver = FletValue.FromObjectFieldReference(target, instruction.A);
        return true;
    }

    /// <summary><c>IsEnumVariant</c> in place on the subject's slot. It cannot fail.</summary>
    private static void IsEnumVariantFast(ref FletValue subject, FastSite site)
    {
        bool matches = false;
        if (subject.Kind == FletValueKind.Enum)
        {
            FletEnumValue value = (FletEnumValue)subject.RawReference!;
            matches = string.Equals(value.EnumName, site.Name, StringComparison.Ordinal) &&
                string.Equals(value.VariantName, site.VariantName, StringComparison.Ordinal);
        }
        subject = FletValue.BooleanOf(matches);
    }

    /// <summary><c>GetEnumPayload</c> in place on the subject's slot, when the payload exists.</summary>
    private static bool TryGetEnumPayloadFast(ref FletValue subject, int index)
    {
        if (subject.Kind != FletValueKind.Enum)
            return false;
        IReadOnlyList<FletValue> payload = ((FletEnumValue)subject.RawReference!).Payload;
        if ((uint)index >= (uint)payload.Count)
            return false;
        subject = payload[index];
        return true;
    }

    /// <summary>
    /// The out-of-line fast operations on the value stack. Each checks everything its reference handler would
    /// check before changing anything, and returns the new stack pointer, or -1 with nothing changed.
    /// </summary>
    private int RunStackOperation(FletValue[] stack, int sp, in FastInstruction instruction)
    {
        switch (instruction.Op)
        {
            case FastOp.SetObjectField:
            {
                if (sp < 2)
                    return -1;
                ref FletValue receiver = ref stack[sp - 2];
                if (receiver.Kind != FletValueKind.Object)
                    return -1;
                FletObject target = (FletObject)receiver.RawReference!;
                FastSite site = _fastSites[instruction.C];
                if (!ReferenceEquals(site.Class, target.ClassDefinition))
                    LearnFieldSite(site, target.ClassDefinition, instruction.A, instruction.B);
                FletValue value = stack[sp - 1];
                if (!site.Valid || site.IsConst || (site.Check is not null && !site.Check.Admits(ref value)))
                    return -1;
                target.SetField(instruction.A, value);
                stack[sp - 1] = default;
                receiver = value;
                return sp - 1;
            }

            case FastOp.LoadReference:
            {
                if (sp == 0)
                    return -1;
                ref FletValue reference = ref stack[sp - 1];
                if (reference.Kind != FletValueKind.Reference ||
                    !TryLoadReference(reference, stack, sp - 1, out FletValue loaded))
                    return -1;
                reference = loaded;
                return sp;
            }

            case FastOp.StoreReference:
            case FastOp.StoreReferenceDiscard:
            {
                if (sp < 2)
                    return -1;
                FletValue reference = stack[sp - 2];
                FletValue value = stack[sp - 1];
                if (reference.Kind != FletValueKind.Reference)
                    return -1;
                ulong slot = (ulong)reference.RawBits;
                switch (reference.ReferenceKind)
                {
                    case FletReferenceKind.Local:
                        if (slot >= (ulong)(sp - 2))
                            return -1;
                        stack[sp - 1] = default;
                        stack[sp - 2] = default;
                        stack[(int)slot] = value;
                        break;
                    case FletReferenceKind.ObjectField:
                    {
                        FletObject target = (FletObject)reference.RawReference!;
                        FastSite site = _fastSites[instruction.C];
                        if (!ReferenceEquals(site.Class, target.ClassDefinition) || (ulong)site.CalleeId != slot)
                        {
                            if (slot >= (ulong)target.ClassDefinition.Fields.Count)
                                return -1;
                            LearnReferenceFieldSite(site, target.ClassDefinition, (int)slot);
                        }
                        if (!site.Valid || site.IsConst || (site.Check is not null && !site.Check.Admits(ref value)))
                            return -1;
                        stack[sp - 1] = default;
                        stack[sp - 2] = default;
                        target.SetField((int)slot, value);
                        break;
                    }
                    case FletReferenceKind.External:
                        stack[sp - 1] = default;
                        stack[sp - 2] = default;
                        ((FletReferenceCell)reference.RawReference!).Value = value;
                        break;
                    case FletReferenceKind.Index when reference.IsCompactIndexReference:
                    {
                        // TryWriteIndex, for the receivers a compact reference can hold, with an Int index.
                        FletValue key = FletValue.FromInteger(reference.RawBits);
                        switch (reference.RawReference)
                        {
                            case FletList list:
                            {
                                if (!TryGetListIndex(key, list.Count, out int position))
                                    return -1;
                                stack[sp - 1] = default;
                                stack[sp - 2] = default;
                                list[position] = value;
                                break;
                            }
                            case FletDeque deque:
                            {
                                if (!TryGetListIndex(key, deque.Count, out int position))
                                    return -1;
                                stack[sp - 1] = default;
                                stack[sp - 2] = default;
                                deque[position] = value;
                                break;
                            }
                            case FletMap map:
                                stack[sp - 1] = default;
                                stack[sp - 2] = default;
                                map.Set(key, value);
                                break;
                            default:
                                return -1;
                        }
                        break;
                    }
                    default:
                        return -1;
                }
                sp -= 2;
                if (instruction.Op == FastOp.StoreReference)
                    stack[sp++] = value;
                return sp;
            }

            case FastOp.MakeEnum:
            {
                FastSite site = _fastSites[instruction.C];
                FastTypeCheck?[] payloadChecks = site.Checks;
                int payloadCount = payloadChecks.Length;
                if (payloadCount > sp || (payloadCount == 0 && sp == stack.Length))
                    return -1;
                int start = sp - payloadCount;
                for (int index = 0; index < payloadCount; index++)
                {
                    FastTypeCheck? check = payloadChecks[index];
                    if (check is not null && !check.Admits(ref stack[start + index]))
                        return -1;
                }
                if (payloadCount == 0)
                {
                    // A variant carrying nothing is one immutable value with no identity: made once per site and
                    // shared, as the IL shares its singleton. Equality then meets it on the reference fast path.
                    stack[start] = site.EmptyVariant ??= FletValue.FromEnumOwning(site.Name!, site.VariantName!, []);
                    return start + 1;
                }
                FletValue[] payload = stack.AsSpan(start, payloadCount).ToArray();
                stack.AsSpan(start, payloadCount).Clear();
                stack[start] = FletValue.FromEnumOwning(site.Name!, site.VariantName!, payload);
                return start + 1;
            }

            case FastOp.MakeRecord:
            {
                FastSite site = _fastSites[instruction.C];
                FastTypeCheck?[] fieldChecks = site.Checks;
                int fieldCount = fieldChecks.Length;
                if (fieldCount > sp || (fieldCount == 0 && sp == stack.Length))
                    return -1;
                int start = sp - fieldCount;
                for (int index = 0; index < fieldCount; index++)
                {
                    FastTypeCheck? check = fieldChecks[index];
                    if (check is not null && !check.Admits(ref stack[start + index]))
                        return -1;
                }
                // Up to four fields held in the record itself: one object, not an object and an array.
                FletRecordValue record = FletInlineRecordValue.Create(site.Record!, stack.AsSpan(start, fieldCount));
                stack.AsSpan(start, fieldCount).Clear();
                stack[start] = FletValue.FromRecordValue(record);
                return start + 1;
            }

            case FastOp.UpdateRecordField:
            {
                if (sp < 2)
                    return -1;
                ref FletValue receiver = ref stack[sp - 2];
                FastSite site = _fastSites[instruction.C];
                if (receiver.Kind != FletValueKind.Record)
                    return -1;
                FletRecordValue record = (FletRecordValue)receiver.RawReference!;
                FletValue value = stack[sp - 1];
                if (!ReferenceEquals(record.Definition, site.Record) ||
                    (site.Check is not null && !site.Check.Admits(ref value)))
                    return -1;
                stack[sp - 1] = default;
                receiver = FletValue.FromRecordValue(record.WithField(instruction.A, value));
                return sp - 1;
            }

            case FastOp.GetIndex:
            {
                if (sp < 2)
                    return -1;
                ref FletValue receiver = ref stack[sp - 2];
                FletValue index = stack[sp - 1];
                FletValue item;
                if (receiver.Kind == FletValueKind.List)
                {
                    FletList list = (FletList)receiver.RawReference!;
                    if (!TryGetListIndex(index, list.Count, out int position))
                        return -1;
                    item = list[position];
                }
                else if (receiver.Kind == FletValueKind.Map &&
                    index.Kind is FletValueKind.Integer or FletValueKind.String)
                {
                    // An Int or String key hashes and compares without running Froglet code: against a key of
                    // another kind, FletValue.Equals answers false without calling a hook.
                    if (!((FletMap)receiver.RawReference!).TryGetValue(index, out item))
                        return -1;
                }
                else
                {
                    return -1;
                }
                stack[sp - 1] = default;
                receiver = item;
                return sp - 1;
            }

            case FastOp.SetIndex:
            {
                if (sp < 3)
                    return -1;
                ref FletValue receiver = ref stack[sp - 3];
                FletValue index = stack[sp - 2];
                FletValue value = stack[sp - 1];
                if (receiver.Kind == FletValueKind.List)
                {
                    FletList list = (FletList)receiver.RawReference!;
                    if (!TryGetListIndex(index, list.Count, out int position))
                        return -1;
                    list[position] = value;
                }
                else if (receiver.Kind == FletValueKind.Map &&
                    index.Kind is FletValueKind.Integer or FletValueKind.String)
                {
                    ((FletMap)receiver.RawReference!).Set(index, value);
                }
                else
                {
                    return -1;
                }
                stack[sp - 1] = default;
                stack[sp - 2] = default;
                receiver = value;
                return sp - 2;
            }

            case FastOp.GetIterationCount:
            {
                if (sp < 2)
                    return -1;
                ref FletValue collection = ref stack[sp - 2];
                ref FletValue expectedVersion = ref stack[sp - 1];
                if (collection.Kind != FletValueKind.List || expectedVersion.Kind != FletValueKind.Integer)
                    return -1;
                FletList list = (FletList)collection.RawReference!;
                if (expectedVersion.RawBits != list.Version)
                    return -1;
                expectedVersion = default;
                collection = FletValue.FromInteger(list.Count);
                return sp - 1;
            }

            case FastOp.GetIterationItem:
            {
                if (sp < 3)
                    return -1;
                ref FletValue collection = ref stack[sp - 3];
                FletValue index = stack[sp - 2];
                ref FletValue expectedVersion = ref stack[sp - 1];
                if (collection.Kind != FletValueKind.List || expectedVersion.Kind != FletValueKind.Integer)
                    return -1;
                FletList list = (FletList)collection.RawReference!;
                if (expectedVersion.RawBits != list.Version || !TryGetListIndex(index, list.Count, out int position))
                    return -1;
                expectedVersion = default;
                stack[sp - 2] = default;
                collection = list[position];
                return sp - 2;
            }

            case FastOp.CreateIndexReferenceDeferred:
            {
                // ExecuteCreateIndexReference, without the FletIndexReference for an Int index.
                if (sp < 2)
                    return -1;
                ref FletValue receiver = ref stack[sp - 2];
                ref FletValue index = ref stack[sp - 1];
                if (receiver.Kind is not (FletValueKind.List or FletValueKind.Map or FletValueKind.Deque) ||
                    index.Kind != FletValueKind.Integer)
                    return -1;
                // The walk that marked this site proved no instruction reaches below the ref; this proves no
                // local is the ref's slot, so LoadLocal and StoreLocal cannot read or replace it either.
                if (_callFramePointer > 0)
                {
                    ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
                    if (sp - 2 < frame.BasePointer + frame.LocalCount)
                        return -1;
                }
                receiver = FletValue.FromCompactIndexReference(receiver.RawReference!, index.RawBits);
                index = default;
                return sp - 1;
            }

            case FastOp.NativeMember:
            {
                // ExecuteNativeMember, for the standard members LearnNativeMemberSite found for this receiver kind:
                // the same member, called with the same values, leaving the same stack.
                FastSite site = _fastSites[instruction.C];
                int receiverIndex = sp - 1 - site.NativeArgumentCount;
                if (receiverIndex < 0)
                    return -1;
                ref FletValue receiver = ref stack[receiverIndex];
                if (site.NativeReceiverKind != receiver.Kind)
                    LearnNativeMemberSite(site, receiver.Kind);
                switch (site.Direct)
                {
                    case NativeDirect.ListAdd:
                        ((FletList)receiver.RawReference!).Add(stack[sp - 1]);
                        stack[sp - 1] = default;
                        receiver = FletValue.Null;
                        return receiverIndex + 1;
                    case NativeDirect.ListLength:
                        receiver = FletValue.FromInteger(((FletList)receiver.RawReference!).Count);
                        return receiverIndex + 1;
                    case NativeDirect.StringLength:
                        receiver = FletValue.FromInteger(((string)receiver.RawReference!).Length);
                        return receiverIndex + 1;
                    case NativeDirect.MapLength:
                        receiver = FletValue.FromInteger(((FletMap)receiver.RawReference!).Count);
                        return receiverIndex + 1;
                    default:
                        return -1;
                }
            }

            case FastOp.LoadUpvalue:
            {
                if (_callFramePointer == 0 || sp == stack.Length ||
                    _callFrames[_callFramePointer - 1].Upvalues is not { } upvalues ||
                    (uint)instruction.A >= (uint)upvalues.Length)
                    return -1;
                stack[sp] = upvalues[instruction.A].Value;
                return sp + 1;
            }

            case FastOp.StoreUpvalue:
            {
                // The reference handler finds the cell before it pops, so an invalid slot leaves the stack.
                if (_callFramePointer == 0 || sp == 0 ||
                    _callFrames[_callFramePointer - 1].Upvalues is not { } upvalues ||
                    (uint)instruction.A >= (uint)upvalues.Length)
                    return -1;
                FletValue value = stack[sp - 1];
                stack[sp - 1] = default;
                upvalues[instruction.A].Value = value;
                return sp - 1;
            }

            case FastOp.FreshLocalCell:
            {
                if (_callFramePointer == 0)
                    return -1;
                ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
                int slot = instruction.A;
                if (frame.LocalCells is not { } localCells || (uint)slot >= (uint)frame.LocalCount ||
                    localCells[slot] is not { } cell)
                    return -1;
                localCells[slot] = new FletReferenceCell(cell.Value);
                return sp;
            }

            default:
                return -1;
        }
    }

    /// <summary>The fast opcode of one bytecode instruction, or <see cref="FastOp.Slow"/>.</summary>
    /// <remarks>
    /// Every operand that can be checked without running is checked here, so the loop need not check it again:
    /// a constant index, a global slot, a jump target, a callee. An instruction whose operands do not check is
    /// left to the reference loop, which reports it as it always did. The last instruction of the module is
    /// always left to the reference loop, so the loop never runs off the end on its own.
    /// </remarks>
    private FastOp TranslateInstruction(Instruction instruction, int index, int instructionCount)
    {
        if (index == instructionCount - 1)
            return FastOp.Slow;

        int operand = instruction.Operand;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return (uint)operand < (uint)_fastConstants.Length ? FastOp.LoadConstant : FastOp.Slow;
            case OpCode.LoadLocal:
                return FastOp.LoadLocal;
            case OpCode.StoreLocal:
                return FastOp.StoreLocal;
            case OpCode.LoadGlobal:
                return (uint)operand < (uint)_globals.Length ? FastOp.LoadGlobal : FastOp.Slow;
            case OpCode.StoreGlobal:
                return (uint)operand < (uint)_globals.Length ? FastOp.StoreGlobal : FastOp.Slow;
            case OpCode.Pop:
                return FastOp.Pop;
            case OpCode.Duplicate:
                return FastOp.Duplicate;
            case OpCode.Add:
                return FastOp.Add;
            case OpCode.Subtract:
                return FastOp.Subtract;
            case OpCode.Multiply:
                return FastOp.Multiply;
            case OpCode.Divide:
                return FastOp.Divide;
            case OpCode.Remainder:
                return FastOp.Remainder;
            case OpCode.Negate:
                return FastOp.Negate;
            case OpCode.Not:
                return FastOp.Not;
            case OpCode.ToBoolean:
                return FastOp.ToBoolean;
            case OpCode.Equal:
                return FastOp.Equal;
            case OpCode.NotEqual:
                return FastOp.NotEqual;
            case OpCode.Less:
                return FastOp.Less;
            case OpCode.LessOrEqual:
                return FastOp.LessOrEqual;
            case OpCode.Greater:
                return FastOp.Greater;
            case OpCode.GreaterOrEqual:
                return FastOp.GreaterOrEqual;
            case OpCode.Jump:
                return (uint)operand < (uint)instructionCount ? FastOp.Jump : FastOp.Slow;
            case OpCode.JumpIfFalse:
                return (uint)operand < (uint)instructionCount ? FastOp.JumpIfFalse : FastOp.Slow;
            case OpCode.CheckType:
                return (uint)operand < (uint)_fastConstants.Length &&
                    _fastConstants[operand].Kind == FletValueKind.String
                        ? FastOp.CheckType
                        : FastOp.Slow;
            case OpCode.CallFlet:
                return (uint)operand < (uint)_fastFunctions.Length &&
                    _fastFunctions[operand].IsSimpleCall &&
                    instruction.Operand2 == _fastFunctions[operand].ParameterCount
                        ? FastOp.CallFlet
                        : FastOp.Handler;
            case OpCode.Return:
                return FastOp.Return;
            case OpCode.GetRecordField:
                return (uint)instruction.Operand2 < (uint)_fastRecords.Length &&
                    (uint)operand < (uint)_fastRecords[instruction.Operand2].Fields.Count
                        ? FastOp.GetRecordField
                        : FastOp.Handler;
            case OpCode.GetObjectField:
                return FastOp.GetObjectField;
            case OpCode.SetObjectField:
            case OpCode.InitializeObjectField:
                // The reference handler treats both alike: allowReadOnly is not read.
                return FastOp.SetObjectField;
            case OpCode.CreateObjectFieldReference:
                return FastOp.CreateObjectFieldReference;
            case OpCode.CreateLocalReference:
                return FastOp.CreateLocalReference;
            case OpCode.LoadReference:
                return FastOp.LoadReference;
            case OpCode.StoreReference:
                return FastOp.StoreReference;
            case OpCode.StoreReferenceDiscard:
                return FastOp.StoreReferenceDiscard;
            case OpCode.CallObjectMethod:
                return (uint)operand < (uint)_fastConstants.Length &&
                    _fastConstants[operand].Kind == FletValueKind.String && instruction.Operand2 >= 0
                        ? FastOp.CallObjectMethod
                        : FastOp.Handler;
            case OpCode.MakeEnum:
            case OpCode.IsEnumVariant:
                return (uint)operand < (uint)_module.Enums.Count &&
                    (uint)instruction.Operand2 < (uint)_module.Enums[operand].Variants.Count
                        ? instruction.OpCode == OpCode.MakeEnum ? FastOp.MakeEnum : FastOp.IsEnumVariant
                        : FastOp.Handler;
            case OpCode.GetEnumPayload:
                return FastOp.GetEnumPayload;
            case OpCode.MakeRecord:
                return (uint)operand < (uint)_fastRecords.Length &&
                    instruction.Operand2 == _fastRecords[operand].Fields.Count
                        ? FastOp.MakeRecord
                        : FastOp.Handler;
            case OpCode.UpdateRecordField:
                return (uint)instruction.Operand2 < (uint)_fastRecords.Length &&
                    (uint)operand < (uint)_fastRecords[instruction.Operand2].Fields.Count
                        ? FastOp.UpdateRecordField
                        : FastOp.Handler;
            case OpCode.GetIndex:
                return FastOp.GetIndex;
            case OpCode.SetIndex:
                return FastOp.SetIndex;
            case OpCode.GetIterationCount:
                return FastOp.GetIterationCount;
            case OpCode.GetIterationItem:
                return FastOp.GetIterationItem;
            case OpCode.EnterTry:
                return (uint)instruction.Operand2 < (uint)_fastConstants.Length &&
                    _fastConstants[instruction.Operand2].Kind == FletValueKind.String
                        ? FastOp.EnterTry
                        : FastOp.Slow;
            case OpCode.LeaveTry:
                return FastOp.LeaveTry;
            case OpCode.LeaveCatch:
                return FastOp.LeaveCatch;
            case OpCode.CallValue:
                return instruction.Operand2 >= 0 ? FastOp.CallValue : FastOp.Handler;
            case OpCode.LoadUpvalue:
                return FastOp.LoadUpvalue;
            case OpCode.StoreUpvalue:
                return FastOp.StoreUpvalue;
            case OpCode.FreshLocalCell:
                return FastOp.FreshLocalCell;
            case OpCode.CopyValue:
                return FastOp.CopyValue;
            case OpCode.CreateGlobalReference:
            case OpCode.CreateNativePropertyReference:
            case OpCode.CreateIndexReference:
            case OpCode.TypeIs:
            case OpCode.CastType:
            case OpCode.MakeClosure:
            case OpCode.CreateUpvalueReference:
            case OpCode.FreshGlobalCell:
            case OpCode.CallNative:
            case OpCode.CallExtern:
            case OpCode.CreateObject:
            case OpCode.CopyRecord:
            case OpCode.CreateError:
            case OpCode.CreateList:
            case OpCode.AppendChildren:
            case OpCode.CreateMap:
            case OpCode.CreateCollection:
            case OpCode.SliceList:
            case OpCode.GetIterationVersion:
            case OpCode.GetIterationValue:
            case OpCode.CheckRangeStep:
                return FastOp.Handler;
            case OpCode.GetNativeProperty:
                return FastOp.NativeMember;
            case OpCode.CallNativeMethod:
                return instruction.Operand2 >= 0 ? FastOp.NativeMember : FastOp.Handler;
            default:
                // Halt, the exception opcodes, and any opcode this loop does not know yet.
                return FastOp.Slow;
        }
    }

    /// <summary>
    /// Runs instructions from <paramref name="instructionPointer"/> until one must go to the reference loop.
    /// </summary>
    /// <returns>
    /// True when the execution ended here, with <paramref name="result"/>; false when the instruction now at
    /// <paramref name="instructionPointer"/> is the reference loop's to run, not yet counted.
    /// </returns>
    private bool RunFast(
        ref int instructionPointer,
        ref long executedInstructionCount,
        out FletExecutionResult result)
    {
        result = default;
        FastInstruction[] code = _fastCode;
        FletValue[] constants = _fastConstants;
        FletValue[] stack = _stack;
        int sp = _stackPointer;
        int ip = instructionPointer;
        long count = _executedInstructionCount;
        // The debugger's trap, which is the budget when no debugger is attached: the fast path stops where the
        // reference loop's single check point would fire, and leaves that instruction to it.
        long budget = _instructionTrap;

        int bp = 0;
        int localCount = 0;
        FletReferenceCell?[]? cells = null;
        int calleeId = 0;
        int callArgumentCount = 0;
        if (_callFramePointer > 0)
        {
            ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
            bp = frame.BasePointer;
            localCount = frame.LocalCount;
            cells = frame.LocalCells;
        }

        while (true)
        {
            if ((uint)ip >= (uint)code.Length)
                break;
            ref FastInstruction instruction = ref code[ip];
            if (budget - count < instruction.Length)
                break;

            switch (instruction.Op)
            {
                case FastOp.LoadConstant:
                    if (sp == stack.Length)
                        goto Exit;
                    stack[sp++] = constants[instruction.A];
                    break;

                case FastOp.LoadLocal:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount || sp == stack.Length)
                        goto Exit;
                    FletReferenceCell? cell = cells?[slot];
                    stack[sp] = cell is null ? stack[bp + slot] : cell.Value;
                    sp++;
                    break;
                }

                case FastOp.StoreLocal:
                {
                    int slot = instruction.A;
                    if (sp == 0 || (uint)slot >= (uint)localCount)
                        goto Exit;
                    // Popped and cleared before the local is written, in the reference order, so a local that
                    // aliased the popped slot would end up holding the value, as it does there.
                    FletValue value = stack[--sp];
                    stack[sp] = default;
                    FletReferenceCell? cell = cells?[slot];
                    if (cell is null)
                        stack[bp + slot] = value;
                    else
                        cell.Value = value;
                    break;
                }

                case FastOp.LoadGlobal:
                    if (sp == stack.Length)
                        goto Exit;
                    stack[sp++] = LoadGlobal(instruction.A);
                    break;

                case FastOp.StoreGlobal:
                    if (sp == 0)
                        goto Exit;
                    sp--;
                    StoreGlobal(instruction.A, stack[sp]);
                    stack[sp] = default;
                    break;

                case FastOp.Pop:
                    if (sp == 0)
                        goto Exit;
                    stack[--sp] = default;
                    break;

                case FastOp.Duplicate:
                    if (sp == 0 || sp == stack.Length)
                        goto Exit;
                    stack[sp] = stack[sp - 1];
                    sp++;
                    break;

                case FastOp.Add:
                case FastOp.Subtract:
                case FastOp.Multiply:
                case FastOp.Divide:
                case FastOp.Remainder:
                {
                    // The result goes through a local: written straight into the left operand's slot, a
                    // refusal would have destroyed the operand the reference handler still has to read.
                    if (sp < 2 || !TryArithmetic(instruction.Op, stack[sp - 2], stack[sp - 1], out FletValue sum))
                        goto Exit;
                    stack[sp - 2] = sum;
                    stack[--sp] = default;
                    break;
                }

                case FastOp.Negate:
                {
                    if (sp == 0)
                        goto Exit;
                    ref FletValue operand = ref stack[sp - 1];
                    if (operand.Kind == FletValueKind.Integer && operand.RawBits != long.MinValue)
                        operand = FletValue.FromInteger(-operand.RawBits);
                    else if (operand.Kind == FletValueKind.Float)
                        operand = FletValue.FromFloat(-operand.RawFloat);
                    else
                        goto Exit;
                    break;
                }

                case FastOp.Not:
                    if (sp == 0)
                        goto Exit;
                    stack[sp - 1] = FletValue.BooleanOf(!IsTruthyFast(stack[sp - 1]));
                    break;

                case FastOp.ToBoolean:
                    if (sp == 0)
                        goto Exit;
                    stack[sp - 1] = FletValue.BooleanOf(IsTruthyFast(stack[sp - 1]));
                    break;

                case FastOp.Equal:
                case FastOp.NotEqual:
                {
                    if (sp < 2 || !TryScalarEquals(stack[sp - 2], stack[sp - 1], out bool equal))
                        goto Exit;
                    stack[sp - 2] = FletValue.BooleanOf(equal == (instruction.Op == FastOp.Equal));
                    stack[--sp] = default;
                    break;
                }

                case FastOp.Less:
                case FastOp.LessOrEqual:
                case FastOp.Greater:
                case FastOp.GreaterOrEqual:
                {
                    if (sp < 2 || !TryCompare(instruction.Op, stack[sp - 2], stack[sp - 1], out bool comparison))
                        goto Exit;
                    stack[sp - 2] = FletValue.BooleanOf(comparison);
                    stack[--sp] = default;
                    break;
                }

                case FastOp.Jump:
                    count++;
                    ip = instruction.A;
                    continue;

                case FastOp.JumpIfFalse:
                {
                    if (sp == 0)
                        goto Exit;
                    bool truthy = IsTruthyFast(stack[sp - 1]);
                    stack[--sp] = default;
                    count++;
                    ip = truthy ? ip + 1 : instruction.A;
                    continue;
                }

                case FastOp.CheckType:
                    if (sp == 0 || !_fastChecks[instruction.B].Admits(ref stack[sp - 1]))
                        goto Exit;
                    break;

                case FastOp.CopyValue:
                {
                    // Push(CopyValue(Pop())) in place: only a struct object is copied (with the next identity, as
                    // there); every other value is itself.
                    if (sp == 0)
                        goto InvokeHandler;
                    ref FletValue top = ref stack[sp - 1];
                    if (top.Kind == FletValueKind.Object)
                        top = CopyValue(top);
                    break;
                }

                case FastOp.GetRecordField:
                {
                    if (sp == 0)
                        goto Exit;
                    ref FletValue receiver = ref stack[sp - 1];
                    if (receiver.Kind != FletValueKind.Record)
                        goto Exit;
                    FletRecordValue record = (FletRecordValue)receiver.RawReference!;
                    if (!ReferenceEquals(record.Definition, _fastRecords[instruction.B]))
                        goto Exit;
                    FletValue field = record.GetField(instruction.A);
                    // CopyValue only allocates for a struct object, and allocates exactly as the reference
                    // handler does, identity included.
                    receiver = field.Kind == FletValueKind.Object ? CopyValue(field) : field;
                    break;
                }

                case FastOp.CallFlet:
                    calleeId = instruction.A;
                    callArgumentCount = instruction.B;
                    goto EnterCall;

                case FastOp.CallObjectMethod:
                {
                    int argumentCount = instruction.B;
                    calleeId = argumentCount + 1 > sp
                        ? -1
                        : FindMethodSite(stack[sp - argumentCount - 1], instruction.C, argumentCount);
                    if (calleeId < 0)
                        goto InvokeHandler;
                    callArgumentCount = argumentCount + 1;
                    goto EnterCall;
                }

                case FastOp.GetObjectField:
                    if (sp == 0 || !TryGetObjectFieldFast(ref stack[sp - 1], instruction))
                        goto InvokeHandler;
                    break;

                case FastOp.CreateObjectFieldReference:
                    if (sp == 0 || !TryCreateObjectFieldReferenceFast(ref stack[sp - 1], instruction))
                        goto InvokeHandler;
                    break;

                case FastOp.CreateLocalReference:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount || sp == stack.Length)
                        goto InvokeHandler;
                    FletReferenceCell? cell = cells?[slot];
                    stack[sp++] = cell is null
                        ? FletValue.FromLocalReference(bp + slot)
                        : FletValue.FromReferenceCell(cell);
                    break;
                }

                case FastOp.IsEnumVariant:
                    if (sp == 0)
                        goto InvokeHandler;
                    IsEnumVariantFast(ref stack[sp - 1], _fastSites[instruction.C]);
                    break;

                case FastOp.GetEnumPayload:
                    if (sp == 0 || !TryGetEnumPayloadFast(ref stack[sp - 1], instruction.A))
                        goto InvokeHandler;
                    break;

                case FastOp.SetObjectField:
                case FastOp.LoadReference:
                case FastOp.StoreReference:
                case FastOp.StoreReferenceDiscard:
                case FastOp.MakeEnum:
                case FastOp.MakeRecord:
                case FastOp.UpdateRecordField:
                case FastOp.GetIndex:
                case FastOp.SetIndex:
                case FastOp.GetIterationCount:
                case FastOp.GetIterationItem:
                case FastOp.LoadUpvalue:
                case FastOp.StoreUpvalue:
                case FastOp.FreshLocalCell:
                case FastOp.CreateIndexReferenceDeferred:
                case FastOp.NativeMember:
                {
                    // Out of line, so their temporaries are not this loop's: each returns the new stack
                    // pointer, or -1 to hand the instruction to its reference handler unchanged.
                    int next = RunStackOperation(stack, sp, instruction);
                    if (next < 0)
                        goto InvokeHandler;
                    sp = next;
                    break;
                }

                case FastOp.CallValue:
                {
                    int next = TryEnterClosure(stack, sp, instruction.B, ip, out int entryPoint);
                    if (next < 0)
                        goto InvokeHandler;
                    ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
                    sp = next;
                    bp = frame.BasePointer;
                    localCount = frame.LocalCount;
                    cells = null;
                    count++;
                    ip = entryPoint;
                    continue;
                }

                case FastOp.EnterTry:
                    _exceptionHandlers.Add(new ExceptionHandler(
                        instruction.A, (string)constants[instruction.B].RawReference!, _callFramePointer, sp));
                    break;

                case FastOp.LeaveTry:
                    if (_exceptionHandlers.Count == 0)
                        goto Exit;
                    _exceptionHandlers.RemoveAt(_exceptionHandlers.Count - 1);
                    break;

                case FastOp.LeaveCatch:
                    if (_caughtErrors.Count == 0)
                        goto Exit;
                    _caughtErrors.RemoveAt(_caughtErrors.Count - 1);
                    break;

                case FastOp.Return:
                {
                    if (_callFramePointer == 0 || sp == 0)
                        goto Exit;
                    ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
                    int returnPointer = frame.ReturnInstructionPointer;
                    int frameBase = frame.BasePointer;
                    // A frame entered from outside the loop returns through the reference loop, which ends
                    // the execution there; so does a frame that has popped below its own base.
                    if (returnPointer < 0 || frameBase > sp - 1)
                        goto Exit;
                    FastTypeCheck? returnCheck = _fastFunctions[frame.FunctionId].ReturnCheck;
                    if (returnCheck is not null && !returnCheck.Admits(ref stack[sp - 1]))
                        goto Exit;

                    // The reference loop removes this frame's handlers before anything else; nothing above can
                    // fail after this point, and the removal reads nothing the return changes.
                    if (_exceptionHandlers.Count != 0)
                        RemoveHandlersForCurrentFrame();
                    FletValue returnValue = stack[sp - 1];
                    frame = default;
                    _callFramePointer--;
                    stack.AsSpan(frameBase + 1, sp - frameBase - 1).Clear();
                    stack[frameBase] = returnValue;
                    sp = frameBase + 1;
                    if (_callFramePointer > 0)
                    {
                        ref CallFrame caller = ref _callFrames[_callFramePointer - 1];
                        bp = caller.BasePointer;
                        localCount = caller.LocalCount;
                        cells = caller.LocalCells;
                    }
                    else
                    {
                        bp = 0;
                        localCount = 0;
                        cells = null;
                    }
                    count++;
                    ip = returnPointer + 1;
                    continue;
                }

                case FastOp.LoadLocalLocal:
                {
                    int first = instruction.A;
                    int second = instruction.B;
                    if ((uint)first >= (uint)localCount || (uint)second >= (uint)localCount ||
                        stack.Length - sp < 2)
                        goto Exit;
                    if (cells is null)
                    {
                        stack[sp] = stack[bp + first];
                        stack[sp + 1] = stack[bp + second];
                    }
                    else
                    {
                        stack[sp] = ReadLocal(stack, bp, cells, first);
                        stack[sp + 1] = ReadLocal(stack, bp, cells, second);
                    }
                    sp += 2;
                    break;
                }

                case FastOp.LoadLocalConstant:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount || stack.Length - sp < 2)
                        goto Exit;
                    stack[sp] = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    stack[sp + 1] = constants[instruction.B];
                    sp += 2;
                    break;
                }

                case FastOp.ArithmeticLocalConstant:
                case FastOp.ArithmeticLocalLocal:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount || sp == stack.Length)
                        goto Exit;
                    FletValue left = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    FletValue right;
                    if (instruction.Op == FastOp.ArithmeticLocalConstant)
                    {
                        right = constants[instruction.B];
                    }
                    else
                    {
                        int rightSlot = instruction.B;
                        if ((uint)rightSlot >= (uint)localCount)
                            goto Exit;
                        right = cells is null ? stack[bp + rightSlot] : ReadLocal(stack, bp, cells, rightSlot);
                    }
                    if (!TryArithmetic(instruction.Sub, left, right, out FletValue value))
                        goto Exit;
                    stack[sp++] = value;
                    break;
                }

                case FastOp.ArithmeticLocalConstantStore:
                case FastOp.ArithmeticLocalLocalStore:
                {
                    int slot = instruction.A;
                    int destination = instruction.C;
                    if ((uint)slot >= (uint)localCount || (uint)destination >= (uint)localCount)
                        goto Exit;
                    FletValue left = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    FletValue right;
                    if (instruction.Op == FastOp.ArithmeticLocalConstantStore)
                    {
                        right = constants[instruction.B];
                    }
                    else
                    {
                        int rightSlot = instruction.B;
                        if ((uint)rightSlot >= (uint)localCount)
                            goto Exit;
                        right = cells is null ? stack[bp + rightSlot] : ReadLocal(stack, bp, cells, rightSlot);
                    }
                    if (!TryArithmetic(instruction.Sub, left, right, out FletValue value))
                        goto Exit;
                    if (cells is null)
                        stack[bp + destination] = value;
                    else
                        WriteLocal(stack, bp, cells, destination, value);
                    break;
                }

                case FastOp.ArithmeticConstant:
                case FastOp.ArithmeticLocal:
                {
                    if (sp == 0)
                        goto Exit;
                    FletValue right;
                    if (instruction.Op == FastOp.ArithmeticConstant)
                    {
                        right = constants[instruction.B];
                    }
                    else
                    {
                        int slot = instruction.A;
                        if ((uint)slot >= (uint)localCount)
                            goto Exit;
                        right = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    }
                    if (!TryArithmetic(instruction.Sub, stack[sp - 1], right, out FletValue value))
                        goto Exit;
                    stack[sp - 1] = value;
                    break;
                }

                case FastOp.ArithmeticStore:
                {
                    int destination = instruction.C;
                    if (sp < 2 || (uint)destination >= (uint)localCount ||
                        !TryArithmetic(instruction.Sub, stack[sp - 2], stack[sp - 1], out FletValue value))
                        goto Exit;
                    stack[sp - 1] = default;
                    stack[sp - 2] = default;
                    sp -= 2;
                    if (cells is null)
                        stack[bp + destination] = value;
                    else
                        WriteLocal(stack, bp, cells, destination, value);
                    break;
                }

                case FastOp.CompareJump:
                {
                    if (sp < 2 || !TryCompare(instruction.Sub, stack[sp - 2], stack[sp - 1], out bool comparison))
                        goto Exit;
                    stack[sp - 1] = default;
                    stack[sp - 2] = default;
                    sp -= 2;
                    count += 2;
                    ip = comparison ? ip + 2 : instruction.C;
                    continue;
                }

                case FastOp.CompareLocalLocalJump:
                case FastOp.CompareLocalConstantJump:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount)
                        goto Exit;
                    FletValue left = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    FletValue right;
                    if (instruction.Op == FastOp.CompareLocalConstantJump)
                    {
                        right = constants[instruction.B];
                    }
                    else
                    {
                        int rightSlot = instruction.B;
                        if ((uint)rightSlot >= (uint)localCount)
                            goto Exit;
                        right = cells is null ? stack[bp + rightSlot] : ReadLocal(stack, bp, cells, rightSlot);
                    }
                    if (!TryCompare(instruction.Sub, left, right, out bool comparison))
                        goto Exit;
                    count += 4;
                    ip = comparison ? ip + 4 : instruction.C;
                    continue;
                }

                case FastOp.CheckTypeStoreLocal:
                {
                    int destination = instruction.C;
                    if (sp == 0 || (uint)destination >= (uint)localCount ||
                        !_fastChecks[instruction.B].Admits(ref stack[sp - 1]))
                        goto Exit;
                    FletValue value = stack[--sp];
                    stack[sp] = default;
                    if (cells is null)
                        stack[bp + destination] = value;
                    else
                        WriteLocal(stack, bp, cells, destination, value);
                    break;
                }

                case FastOp.LoadLocalRecordField:
                {
                    int slot = instruction.A;
                    if ((uint)slot >= (uint)localCount || sp == stack.Length)
                        goto Exit;
                    FletValue receiver = cells is null ? stack[bp + slot] : ReadLocal(stack, bp, cells, slot);
                    if (receiver.Kind != FletValueKind.Record)
                        goto Exit;
                    FletRecordValue record = (FletRecordValue)receiver.RawReference!;
                    if (!ReferenceEquals(record.Definition, _fastRecords[instruction.B]))
                        goto Exit;
                    FletValue field = record.GetField(instruction.C);
                    stack[sp++] = field.Kind == FletValueKind.Object ? CopyValue(field) : field;
                    break;
                }

                case FastOp.Handler:
                    goto InvokeHandler;

                default:
                    goto Exit;
            }

            count += instruction.Length;
            ip += instruction.Length;
            continue; // NOSONAR: back to the dispatch loop's head for the next instruction; the goto-reached blocks confuse S1751

        EnterCall:
            {
                // EnterFunction for a callee whose metadata was checked once (IsSimpleCall): only the
                // arguments' refs and contracts, the frame array and the stack capacity remain to check.
                FastFunction callee = _fastFunctions[calleeId];
                int argumentCount = callArgumentCount;
                if (argumentCount != callee.ParameterCount || argumentCount > sp ||
                    _callFramePointer == _callFrames.Length)
                    goto InvokeHandler;
                int basePointer = sp - argumentCount;
                int frameTop = basePointer + callee.LocalCount;
                if (frameTop > stack.Length)
                    goto InvokeHandler;
                FastTypeCheck?[] parameterChecks = callee.ParameterChecks;
                if (!callee.HasReferenceParameters)
                {
                    for (int index = 0; index < argumentCount; index++)
                    {
                        ref FletValue argument = ref stack[basePointer + index];
                        FastTypeCheck? check = parameterChecks[index];
                        if (argument.Kind == FletValueKind.Reference || (check is not null && !check.Admits(ref argument)))
                            goto InvokeHandler;
                    }
                }
                else if (!CheckReferenceArguments(callee, stack, basePointer, sp))
                {
                    goto InvokeHandler;
                }

                for (int slot = sp; slot < frameTop; slot++)
                    stack[slot] = default;
                _callFrames[_callFramePointer++] = new CallFrame(
                    ip, basePointer, callee.LocalCount, calleeId, null, null);
                sp = frameTop;
                bp = basePointer;
                localCount = callee.LocalCount;
                cells = null;
                count++;
                ip = callee.EntryPoint;
                continue; // NOSONAR: back to the dispatch loop's head for the next instruction; the goto-reached blocks confuse S1751
            }

        InvokeHandler:
            {
                ref readonly Instruction original = ref _instructionArray[ip];
                count++;
                _stackPointer = sp;
                _executedInstructionCount = count;
                _currentSourceIndex = original.SourceIndex;
                FletRuntimeError? error = ExecuteHandler(ip, original, out int nextInstructionPointer);
                if (error is not null)
                {
                    if (!TryHandleThrownError(error, out nextInstructionPointer))
                    {
                        // The reference loop reports the count of this instruction, without the
                        // instructions a hook it ran may have added.
                        executedInstructionCount = _executedInstructionCount;
                        instructionPointer = ip;
                        result = FletExecutionResult.Failure(error, count);
                        return true;
                    }
                }

                stack = _stack;
                sp = _stackPointer;
                count = _executedInstructionCount;
                ip = nextInstructionPointer;
                if (_callFramePointer > 0)
                {
                    ref CallFrame frame = ref _callFrames[_callFramePointer - 1];
                    bp = frame.BasePointer;
                    localCount = frame.LocalCount;
                    cells = frame.LocalCells;
                }
                else
                {
                    bp = 0;
                    localCount = 0;
                    cells = null;
                }
                continue; // NOSONAR: back to the dispatch loop's head for the next instruction; the goto-reached blocks confuse S1751
            }
        }

        Exit:
        _stackPointer = sp;
        _executedInstructionCount = count;
        executedInstructionCount = count;
        instructionPointer = ip;
        return false;
    }

    /// <summary>
    /// Runs the reference handler of one instruction, exactly as the reference loop's switch does, and gives
    /// the instruction that runs next.
    /// </summary>
    private FletRuntimeError? ExecuteHandler(int instructionPointer, in Instruction instruction, out int next)
    {
        next = instructionPointer + 1;
        switch (instruction.OpCode)
        {
            case OpCode.CreateLocalReference:
                return ExecuteCreateLocalReference(instruction);
            case OpCode.CreateGlobalReference:
                return ExecuteCreateGlobalReference(instruction);
            case OpCode.CreateObjectFieldReference:
                return ExecuteCreateObjectFieldReference(instruction);
            case OpCode.CreateNativePropertyReference:
                return ExecuteCreateNativePropertyReference(instructionPointer, instruction);
            case OpCode.CreateIndexReference:
                return ExecuteCreateIndexReference(instruction);
            case OpCode.LoadReference:
                return ExecuteLoadReference(instruction);
            case OpCode.StoreReference:
                return ExecuteStoreReference(instruction, preserveValue: true);
            case OpCode.StoreReferenceDiscard:
                return ExecuteStoreReference(instruction, preserveValue: false);
            case OpCode.TypeIs:
                return ExecuteTypeIs(instruction);
            case OpCode.CastType:
                return ExecuteCastType(instruction);
            case OpCode.CopyValue:
                Push(CopyValue(Pop()));
                return null;
            case OpCode.MakeClosure:
                return ExecuteMakeClosure(instruction);
            case OpCode.LoadUpvalue:
                Push(GetUpvalue(instruction.Operand).Value);
                return null;
            case OpCode.StoreUpvalue:
                GetUpvalue(instruction.Operand).Value = Pop();
                return null;
            case OpCode.CreateUpvalueReference:
                Push(FletValue.FromReferenceCell(GetUpvalue(instruction.Operand)));
                return null;
            case OpCode.FreshLocalCell:
                FreshLocalCell(instruction.Operand);
                return null;
            case OpCode.FreshGlobalCell:
                FreshGlobalCell(instruction.Operand);
                return null;
            case OpCode.CallValue:
            {
                FletRuntimeError? error = ExecuteCallValue(instruction, instructionPointer, out int entryPoint);
                if (error is null)
                    next = entryPoint;
                return error;
            }
            case OpCode.CallFlet:
            {
                FletRuntimeError? error = EnterFunction(instruction, instructionPointer, out int entryPoint);
                if (error is null)
                    next = entryPoint;
                return error;
            }
            case OpCode.CallObjectMethod:
            {
                FletRuntimeError? error = ExecuteObjectMethodCall(instruction, instructionPointer, out int entryPoint);
                if (error is null)
                    next = entryPoint;
                return error;
            }
            case OpCode.CallNative:
                return ExecuteNativeCall(instruction);
            case OpCode.CallExtern:
                return ExecuteExternCall(instruction);
            case OpCode.CreateObject:
                return ExecuteCreateObject(instruction);
            case OpCode.MakeEnum:
                return ExecuteMakeEnum(instruction);
            case OpCode.IsEnumVariant:
                return ExecuteIsEnumVariant(instruction);
            case OpCode.GetEnumPayload:
                return ExecuteGetEnumPayload(instruction);
            case OpCode.MakeRecord:
                return ExecuteMakeRecord(instruction);
            case OpCode.CopyRecord:
                return ExecuteCopyRecord(instruction);
            case OpCode.GetRecordField:
                return ExecuteGetRecordField(instruction);
            case OpCode.UpdateRecordField:
                return ExecuteUpdateRecordField(instruction);
            case OpCode.CreateError:
                return ExecuteCreateError(instruction);
            case OpCode.GetObjectField:
                return ExecuteGetObjectField(instruction);
            case OpCode.SetObjectField:
                return ExecuteSetObjectField(instruction, allowReadOnly: false);
            case OpCode.InitializeObjectField:
                return ExecuteSetObjectField(instruction, allowReadOnly: true);
            case OpCode.CreateList:
                return ExecuteCreateList(instruction);
            case OpCode.AppendChildren:
                return ExecuteAppendChildren(instruction);
            case OpCode.CreateMap:
                return ExecuteCreateMap(instruction);
            // The reference implementation, so the two loops cannot disagree: a copy of the empty-only
            // version ignored the source argument a PersistentList or PersistentMap construction now takes.
            case OpCode.CreateCollection:
                return ExecuteCreateCollection(instruction);
            case OpCode.GetIndex:
                return ExecuteGetIndex(instruction);
            case OpCode.SetIndex:
                return ExecuteSetIndex(instruction);
            case OpCode.SliceList:
                return ExecuteSliceList(instruction);
            case OpCode.GetIterationVersion:
                return ExecuteGetIterationVersion(instruction);
            case OpCode.GetIterationCount:
                return ExecuteGetIterationCount(instruction);
            case OpCode.GetIterationItem:
                return ExecuteGetIterationItem(instruction);
            case OpCode.GetIterationValue:
                return ExecuteGetIterationValue(instruction);
            case OpCode.CheckRangeStep:
                return ExecuteCheckRangeStep(instruction);
            case OpCode.GetNativeProperty:
                return ExecuteNativeMember(instructionPointer, instruction, NativeMemberKind.Property, 0);
            case OpCode.CallNativeMethod:
                return ExecuteNativeMember(
                    instructionPointer, instruction, NativeMemberKind.Method, instruction.Operand2);
            default:
                throw new InvalidOperationException(
                    $"The fast path has no handler for '{instruction.OpCode}'.");
        }
    }

    /// <summary>Reads a local of a frame that has captured cells, as <c>LoadLocal</c> does.</summary>
    private static FletValue ReadLocal(FletValue[] stack, int basePointer, FletReferenceCell?[] cells, int slot) =>
        cells[slot] is { } cell ? cell.Value : stack[basePointer + slot];

    /// <summary>Writes a local of a frame that has captured cells, as <c>StoreLocal</c> does.</summary>
    private static void WriteLocal(
        FletValue[] stack, int basePointer, FletReferenceCell?[] cells, int slot, FletValue value)
    {
        if (cells[slot] is { } cell)
            cell.Value = value;
        else
            stack[basePointer + slot] = value;
    }

    /// <summary><see cref="FletValue.IsTruthy"/>, with the Bool every condition produces tested first.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTruthyFast(in FletValue value) =>
        value.Kind == FletValueKind.Bool ? value.RawBits != 0 : value.IsTruthy();

    /// <summary>
    /// Int and Float arithmetic as <c>ExecuteBinary</c> computes it, and String concatenation, when the
    /// result cannot be an error. False sends the instruction to the reference handler: an overflow, a
    /// division by zero, a Length, a mixed or non-numeric operand.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryArithmetic(FastOp op, in FletValue left, in FletValue right, out FletValue result)
    {
        FletValueKind leftKind = left.Kind;
        FletValueKind rightKind = right.Kind;
        if (leftKind == FletValueKind.Integer && rightKind == FletValueKind.Integer)
        {
            long a = left.RawBits;
            long b = right.RawBits;
            long value;
            switch (op)
            {
                case FastOp.Add:
                    value = unchecked(a + b);
                    if (((a ^ value) & (b ^ value)) < 0)
                        goto Refuse;
                    break;
                case FastOp.Subtract:
                    value = unchecked(a - b);
                    if (((a ^ b) & (a ^ value)) < 0)
                        goto Refuse;
                    break;
                case FastOp.Multiply:
                {
                    long high = Math.BigMul(a, b, out long low);
                    if (high != low >> 63)
                        goto Refuse;
                    value = low;
                    break;
                }
                case FastOp.Divide:
                    // Zero is an error and -1 can overflow; both are the reference handler's to report.
                    if (b is 0 or -1)
                        goto Refuse;
                    value = a / b;
                    break;
                default:
                    if (b is 0 or -1)
                        goto Refuse;
                    value = a % b;
                    break;
            }
            result = FletValue.FromInteger(value);
            return true;
        }

        if (leftKind is FletValueKind.Integer or FletValueKind.Float &&
            rightKind is FletValueKind.Integer or FletValueKind.Float)
        {
            double x = leftKind == FletValueKind.Integer ? left.RawBits : left.RawFloat;
            double y = rightKind == FletValueKind.Integer ? right.RawBits : right.RawFloat;
            double value;
            switch (op)
            {
                case FastOp.Add:
                    value = x + y;
                    break;
                case FastOp.Subtract:
                    value = x - y;
                    break;
                case FastOp.Multiply:
                    value = x * y;
                    break;
                case FastOp.Divide:
                    if (y == 0)
                        goto Refuse;
                    value = x / y;
                    break;
                default:
                    if (y == 0)
                        goto Refuse;
                    value = x % y;
                    break;
            }
            result = FletValue.FromFloat(value);
            return true;
        }

        if (op == FastOp.Add && leftKind == FletValueKind.String && rightKind == FletValueKind.String)
        {
            result = FletValue.FromString(string.Concat((string)left.RawReference!, (string)right.RawReference!));
            return true;
        }

        Refuse:
        result = default;
        return false;
    }

    /// <summary>
    /// <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c> and <c>&gt;=</c> on two numbers, exactly as <c>ExecuteComparison</c>
    /// reads them: two Ints as Ints, so two beyond 2^53 that round to one double still order, and an Int against a
    /// Float as two doubles, as C# and C compare a long with a double.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryCompare(FastOp op, in FletValue left, in FletValue right, out bool result)
    {
        FletValueKind leftKind = left.Kind;
        FletValueKind rightKind = right.Kind;
        if (leftKind is not (FletValueKind.Integer or FletValueKind.Float) ||
            rightKind is not (FletValueKind.Integer or FletValueKind.Float))
        {
            result = false;
            return false;
        }

        if (leftKind == FletValueKind.Integer && rightKind == FletValueKind.Integer)
        {
            long a = left.RawBits;
            long b = right.RawBits;
            result = op switch
            {
                FastOp.Less => a < b,
                FastOp.LessOrEqual => a <= b,
                FastOp.Greater => a > b,
                _ => a >= b
            };
            return true;
        }

        double x = leftKind == FletValueKind.Integer ? left.RawBits : left.RawFloat;
        double y = rightKind == FletValueKind.Integer ? right.RawBits : right.RawFloat;
        result = op switch
        {
            FastOp.Less => x < y,
            FastOp.LessOrEqual => x <= y,
            FastOp.Greater => x > y,
            _ => x >= y
        };
        return true;
    }

    /// <summary>
    /// <see cref="FletValue.Equals(FletValue)"/> for two enum values that are one object or that both carry no
    /// payload, the comparison of a tag such as <c>token.kind == SyntaxKind.X</c>. Equals answers those from the
    /// identity or the two names, but only after building a stack and two sets for each operand's cycle check and
    /// another stack and set for its traversal: about a kilobyte per comparison, which made the self-hosted
    /// parser's tag tests (half a million a run) a fifth of its time, GC included. A value with no payload has no
    /// structural child, so it can be in no cycle and its traversal compares nothing but the names. A payload
    /// leaves the comparison to the reference handler.
    /// </summary>
    private static bool TryPayloadFreeEnumEquals(FletEnumValue left, FletEnumValue right, out bool equal)
    {
        if (ReferenceEquals(left, right))
        {
            equal = true;
            return true;
        }
        if (left.Payload.Count != 0 || right.Payload.Count != 0)
        {
            equal = false;
            return false;
        }
        equal = string.Equals(left.EnumName, right.EnumName, StringComparison.Ordinal) &&
            string.Equals(left.VariantName, right.VariantName, StringComparison.Ordinal);
        return true;
    }

    /// <summary>
    /// <see cref="FletValue.Equals(FletValue)"/> for the operands whose comparison cannot run Froglet code:
    /// two scalars of one kind, two numbers, two values of different kinds (never equal unless both are
    /// numbers), or two payload-free enum values. False leaves objects, collections, records and the rest to the
    /// reference handler.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryScalarEquals(in FletValue left, in FletValue right, out bool equal)
    {
        FletValueKind leftKind = left.Kind;
        FletValueKind rightKind = right.Kind;
        if (leftKind == rightKind)
        {
            switch (leftKind)
            {
                case FletValueKind.Null:
                    equal = true;
                    return true;
                case FletValueKind.Bool:
                case FletValueKind.Integer:
                case FletValueKind.LengthUnit:
                    equal = left.RawBits == right.RawBits;
                    return true;
                case FletValueKind.Float:
                    equal = left.RawFloat.Equals(right.RawFloat); // NOSONAR: the VM's == on Float is exact, as the reference loop
                    return true;
                case FletValueKind.String:
                    equal = string.Equals(
                        (string)left.RawReference!, (string)right.RawReference!, StringComparison.Ordinal);
                    return true;
                case FletValueKind.Enum:
                    return TryPayloadFreeEnumEquals(
                        (FletEnumValue)left.RawReference!, (FletEnumValue)right.RawReference!, out equal);
                default:
                    equal = false;
                    return false;
            }
        }

        if (leftKind is FletValueKind.Integer or FletValueKind.Float &&
            rightKind is FletValueKind.Integer or FletValueKind.Float)
        {
            double x = leftKind == FletValueKind.Integer ? left.RawBits : left.RawFloat;
            double y = rightKind == FletValueKind.Integer ? right.RawBits : right.RawFloat;
            equal = x.Equals(y); // NOSONAR: the VM's == on Int and Float is exact, as the reference loop
            return true;
        }

        equal = false;
        return true;
    }
}
