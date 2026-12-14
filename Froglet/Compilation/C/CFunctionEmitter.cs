using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Emits one Froglet function as a C function, from the same typed lowering the IL tier consumes.
/// </summary>
/// <remarks>
/// <para>
/// The bytecode is a stack machine and C is not, so the operand stack becomes ordinary C locals named by
/// depth and type. The typed lowering already states the type of every stack slot at every instruction, which
/// is what makes this possible without the emitter doing its own inference: whatever the IL tier believes
/// about a value, this emitter believes too, and a disagreement between the two backends would be a bug in
/// one emitter rather than a difference of opinion about the program.
/// </para>
/// <para>
/// Control flow is emitted as labels and <c>goto</c>. That reads oddly for hand-written C and is exactly
/// right for generated C: bytecode jumps are absolute instruction indices, so a label per target is a
/// faithful translation, and clang rebuilds the loops from it.
/// </para>
/// <para>
/// <b>Ownership.</b> Every slot holding a reference owns a count of it. A store therefore goes through
/// <c>froglet_assign</c> when the value stays owned elsewhere, or <c>froglet_move</c> when the count is being
/// handed over, and never through a plain assignment. All of them are released at <em>one</em> epilogue that
/// every path reaches, including a failure: with <c>goto</c> for control flow there is no lexical scope to
/// hang a release on, and a release per exit would have to be correct on every path separately. Returning
/// goes through the epilogue too, with the result retained and the rest released, so the caller receives a
/// count it owns.
/// </para>
/// <para>
/// This is more retain and release traffic than a program strictly needs — a value moved from one slot to
/// the next is counted up and down again. That is deliberate for a first version: it is uniformly correct,
/// and the measurement comes before the optimisation rather than after it.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter(
    BytecodeModule module,
    TypedFunction typed,
    int functionId,
    Func<int, string?> calleeName,
    Func<int, IlValueType[]?> calleeParameters,
    Func<string, string?> checkTable,
    IReadOnlySet<(int Label, int Local)>? carried = null,
    Func<int, IlValueType?>? calleeReturn = null,
    int entryFunctionId = -1,
    bool programGlobals = false,
    Func<int, string?>? nativeFunctionName = null,
    CObjectModel? objects = null)
{
    private const string EpilogueLabel = "flet_done";
    private const string ResultName = "flet_result";

    private readonly FletFunction _function = typed.Function;
    private readonly SortedDictionary<string, string> _declarations = new(StringComparer.Ordinal);
    private readonly List<string> _ownedSlots = [];
    private readonly HashSet<int> _labels = [];
    private readonly HashSet<int> _usedRecords = [];
    private readonly StringBuilder _body = new();

    /// <summary>
    /// Whether the value at each stack depth is borrowed rather than owned, maintained as the body is
    /// emitted. A value loaded from a local is borrowed: the local owns it, and counting it again costs an
    /// increment and a decrement for a slot that will be dead within a few instructions. Measured on the
    /// record kernel, that traffic was half the native backend's remaining time — 26.9 ms down to 13.4 ms
    /// with the counting removed altogether — so it is worth knowing which slots genuinely need it.
    /// </summary>
    private readonly List<bool> _borrowed = [];

    /// <summary>
    /// For a borrowed slot that is a loan from a local, which local. A loan is only as good as its owner's
    /// hold on the value, and a local can let go of it in the middle of an expression: a later read takes it
    /// at its last use, or an assignment overwrites it. Before either, every loan of that local still on the
    /// stack is turned into a count of its own — see <see cref="OwnLoansOf"/>.
    /// </summary>
    /// <remarks>
    /// Found by a test rather than by reading: in <c>pick(a, same(a.length, a = b))</c> the first <c>a</c> was
    /// lent, the second took the list at its last use, and when the call's result landed in the same owning
    /// slot the list was freed and its cell handed to the next list of that size — while the loan was still
    /// waiting to be passed to <c>pick</c>. The cell pool kept that invisible to the address sanitizer; the
    /// live-cell count going to -1 is what gave it away.
    /// </remarks>
    private readonly Dictionary<int, int> _loanRoots = [];

    /// <summary>
    /// For a slot the lowering calls dynamic but which is holding a plain scalar, the type of that scalar.
    /// </summary>
    /// <remarks>
    /// Boxing is deferred rather than performed. The lowering types the result of <c>box.value + 1</c> as
    /// <c>Any</c>, so the backend boxed an <c>int64_t</c> into a 16-byte value and the type check on the
    /// next instruction immediately read it back out — three operations to move a number from one C variable
    /// to another. Remembering what the slot really holds means the box happens only where something
    /// genuinely needs a dynamic value, and the type check on a slot whose kind is known is not emitted at
    /// all, because a value that cannot fail a check does not need one.
    /// </remarks>
    private readonly Dictionary<int, IlValueType> _scalarSlots = [];

    /// <summary>
    /// Instructions a previous one has already emitted, and which are therefore skipped.
    /// </summary>
    /// <remarks>
    /// Used for a value that is produced and immediately stored in a local. The stack machine says "push,
    /// then store", so the backend wrote the record into a stack slot and moved it into the local — two
    /// stores of a 16-byte value, and two reference-count operations, where one of each does. Counted over
    /// the record kernel that was about 150 bytes of stores an iteration against the 16 a hand-written C
    /// loop does with pointers, which is most of what separated them.
    /// </remarks>
    private readonly HashSet<int> _fused = [];

    /// <summary>
    /// A record that has not been allocated: its fields live in C scalar variables, one per field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The largest single gain found for the native backend. A hand-written version of the record kernel in
    /// which the two records were replaced by their fields measured 0.50 ms, against 4.81 ms with the cells
    /// and 2.8 ms for C#. It is legal in Froglet without the conditions C# would need, because a Froglet
    /// record is immutable and has no identity a program can observe: a copy and a shared reference are
    /// indistinguishable, so a record can be taken apart into its fields and put back together whenever it
    /// is convenient, as many times as needed, and nobody can tell.
    /// </para>
    /// <para>
    /// "Whenever it is convenient" is where it escapes: passed to a call, returned, stored in another record,
    /// compared, or still alive across a jump. Every generic consumer of a stack slot materialises a virtual
    /// record on the way in, so an operation nobody thought to teach about virtual records still receives a
    /// real cell — the failure mode of a missing case is an allocation, never a wrong value.
    /// </para>
    /// <para>
    /// The field variables are named after the instruction that made them. A virtual still alive across a
    /// back edge is materialised there, so the next execution of the same instruction cannot overwrite a
    /// field some live virtual still refers to.
    /// </para>
    /// </remarks>
    private sealed record VirtualRecord(int RecordId, string[] FieldVariables, IlValueType[] FieldTypes);

    /// <summary>
    /// An index reference — what `values[i] = x` compiles to — that has not been stored through yet: the list
    /// and the index it captured. The virtual machine builds a reference value; here it is two variables,
    /// because the store that consumes it is always a few instructions later in the same block.
    /// </summary>
    private record IndexReference(string List, string Index, CValueModel.ListElement Element, int? LoanRoot);

    /// <summary>
    /// An index reference into a receiver only known at run time (a global the top-level code sets after a call,
    /// which functions read as Any): the receiver and the index held as dynamic values, read and written through
    /// the runtime as the virtual machine's TryReadIndex and TryWriteIndex do.
    /// </summary>
    private sealed record DynamicIndexReference(string List, string Index)
        : IndexReference(List, Index, DynamicReferenceElement, null);

    /// <summary>What a dynamic index reference reports as its element to the list code, which never reads it.</summary>
    private static readonly CValueModel.ListElement DynamicReferenceElement =
        new("void", -1, string.Empty, IlValueType.Void);

    private readonly Dictionary<int, IndexReference> _virtualReferences = [];
    private readonly Dictionary<int, List<Dictionary<int, IndexReference>>> _edgeVirtualReferences = [];

    private bool TryEnterVirtualReferences(int label, FlowState? state, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!_edgeVirtualReferences.Remove(label, out List<Dictionary<int, IndexReference>>? edges) ||
            edges.All(edge => edge.Count == 0))
            return true;
        Dictionary<int, IndexReference> first = edges[0];
        bool agree = state is not null && edges.All(edge => edge.Count == first.Count &&
            edge.All(entry => first.TryGetValue(entry.Key, out IndexReference? other) && other == entry.Value));
        if (!agree || first.Keys.Any(depth => depth >= state!.Stack.Count))
        {
            reason = UnsupportedList("an index reference held across a jump");
            return false;
        }
        foreach ((int depth, IndexReference reference) in first)
            _virtualReferences[depth] = reference;
        return true;
    }
    private readonly Dictionary<string, CValueModel.ListElement> _usedLists = new(StringComparer.Ordinal);

    /// <summary>List element types this function needs a static definition for.</summary>
    internal IReadOnlyDictionary<string, CValueModel.ListElement> UsedLists => _usedLists;

    private readonly SortedSet<int> _usedExterns = [];

    /// <summary>The externs this function calls, whose prototypes the unit has to declare.</summary>
    internal IReadOnlySet<int> UsedExterns => _usedExterns;

    private static readonly IlValueType IntegerType = IlValueType.FromDynamic(FletTypeFacts.Int);

    private readonly Dictionary<int, VirtualRecord> _virtualSlots = [];
    private readonly Dictionary<int, VirtualRecord> _virtualLocals = [];
    private readonly CLocalLiveness _liveness = CLocalLiveness.Compute(module, typed);

    /// <summary>What each loop allows: see <see cref="CLoopFacts"/>.</summary>
    private readonly CLoopFacts _loops = CLoopFacts.Compute(
        module, typed, CLocalLiveness.Compute(module, typed),
        local => CValueModel.TryGetListElement(module, typed.LocalTypes[local]?.DynamicTypeName) is not null);

    /// <summary>Append loops whose header this function keeps in registers.</summary>
    private readonly HashSet<CLoopFacts.Loop> _appendLoops = [];

    /// <summary>The deferred version bumps declared so far, by flag, with the local whose list they bump.</summary>
    private readonly Dictionary<string, int> _foldedTouches = new(StringComparer.Ordinal);

    /// <summary>Whether the instruction about to be emitted can be reached by falling through.</summary>
    private bool _reachable = true;

    /// <summary>
    /// The (label, local) pairs whose record crosses the label as join variables rather than as a cell.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A virtual record alive across a jump used to be materialised there, and in a loop that is every
    /// iteration — the state kernel built two cells a turn, one at the back edge and one at each join after
    /// an <c>if</c>. Where every path into a label arrives with the same local as a virtual of the same
    /// record, the label can instead receive its fields in variables of its own, one per field: a φ, written
    /// by each incoming edge and read after the label. No cell, and the loop's state stays in registers.
    /// </para>
    /// <para>
    /// Which pairs qualify is decided optimistically. The compiler starts by assuming every candidate does,
    /// emits, and collects the pairs some incoming path contradicted — a path where the local was a real cell,
    /// or a different record. Those are removed and the function emitted again, until nothing is
    /// contradicted. Starting pessimistic would never find the loop case: the back edge delivers a virtual
    /// only if the loop head already produced one.
    /// </para>
    /// </remarks>
    private readonly IReadOnlySet<(int Label, int Local)> _carried =
        carried ?? new HashSet<(int Label, int Local)>();

    /// <summary>Pairs some incoming path could not deliver as a virtual, found during this emission.</summary>
    internal HashSet<(int Label, int Local)> CarriedFailures { get; } = [];

    /// <summary>
    /// Every (label, local) pair that could cross as join variables: a local alive at a label whose declared
    /// type is a non-nullable record with a typed layout. The optimistic starting point.
    /// </summary>
    internal static HashSet<(int Label, int Local)> CarriedCandidates(BytecodeModule module, TypedFunction typed)
    {
        HashSet<(int Label, int Local)> candidates = [];
        CLocalLiveness liveness = CLocalLiveness.Compute(module, typed);
        FletFunction function = typed.Function;
        for (int index = function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse))
                continue;
            int label = instruction.Operand;
            int offset = label - function.EntryPoint;
            if (offset < 0 || offset >= typed.States.Length || typed.States[offset] is null)
                continue;
            for (int local = 0; local < function.LocalCount; local++)
            {
                if (liveness.IsLiveIn(label, local) && TryGetCarriedRecord(module, typed, local) >= 0)
                    candidates.Add((label, local));
            }
        }

        return candidates;
    }

    /// <summary>The record a local can carry as join variables, or -1.</summary>
    private static int TryGetCarriedRecord(BytecodeModule module, TypedFunction typed, int local) =>
        (uint)local < (uint)typed.LocalTypes.Length && typed.LocalTypes[local] is { } type
            ? CValueModel.TryGetByValueRecord(module, type)
            : -1;

    /// <summary>
    /// Whether this function is the unit's entry point. Its signature is the host's ABI and does not change;
    /// every other function is called only from emitted code, so its records can cross by value.
    /// </summary>
    private bool IsEntryPoint => functionId == entryFunctionId || entryFunctionId < 0;

    /// <summary>The record a parameter of this function passes by value, or -1.</summary>
    private int ByValueParameter(int index) =>
        IsEntryPoint ? -1 : CValueModel.TryGetByValueRecord(module, typed.ParameterTypes[index]);

    /// <summary>The record this function returns by value, or -1.</summary>
    private int ByValueReturn => IsEntryPoint ? -1 : CValueModel.TryGetByValueRecord(module, typed.ReturnType);

    /// <summary>A by-value parameter's C name; the local of the same slot is an ordinary local beside it.</summary>
    private static string ByValueParameterName(int index) => $"p{index}";

    private string[] ByValueFields(int recordId, string valueExpression) =>
        Enumerable.Range(0, module.Records[recordId].Fields.Count)
            .Select(field => $"{valueExpression}.{CValueModel.RecordFieldName(field)}")
            .ToArray();

    private IlValueType[] DeclaredFieldTypes(int recordId) =>
        module.Records[recordId].Fields
            .Select(field => IlValueType.FromDynamic(field.RuntimeTypeName ?? field.TypeName))
            .ToArray();

    /// <summary>
    /// The value-struct form of the slot at <paramref name="depth"/>: a compound literal of a virtual's
    /// variables, or of a real cell's fields after the receiver check the interpreter would make.
    /// </summary>
    private bool TryEmitByValue(FlowState state, int depth, int recordId, out string? value,
        out FletCFallbackReason? reason)
    {
        reason = null;
        value = null;
        string[] fields;
        if (_virtualSlots.TryGetValue(depth, out VirtualRecord? virtualRecord) && virtualRecord.RecordId == recordId)
        {
            fields = virtualRecord.FieldVariables;
        }
        else
        {
            if (!TryPeek(state, depth, out string? real, out reason))
                return false;
            EmitUncheckedReceiverCheck(real!, recordId, module.Records[recordId].Name);
            fields = Enumerable.Range(0, module.Records[recordId].Fields.Count)
                .Select(field => $"(({CValueModel.RecordCellName(recordId)} *)froglet_as_record({real}))" +
                    $"->{CValueModel.RecordFieldName(field)}")
                .ToArray();
        }

        _usedRecords.Add(recordId);
        value = ByValueLiteral(recordId, fields);
        return true;
    }

    private static string CarriedVariable(int label, int local, int field) => $"j{label}_{local}_f{field}";

    /// <summary>
    /// The writes an edge into <paramref name="label"/> makes to that label's join variables, as one block.
    /// Every source is read into a temporary before any destination is written: two locals carried at the
    /// same label may share field variables, and copying one first would hand the other a value that had
    /// already been overwritten.
    /// </summary>
    private string EmitCarriedCopies(int label)
    {
        StringBuilder reads = new();
        StringBuilder writes = new();
        int temporary = 0;
        foreach ((int carriedLabel, int local) in _carried.OrderBy(pair => pair.Local))
        {
            if (carriedLabel != label || !_virtualLocals.TryGetValue(local, out VirtualRecord? source))
                continue;
            string[] types = CValueModel.TryGetTypedFieldCTypes(module, module.Records[source.RecordId])!;
            for (int field = 0; field < source.FieldVariables.Length; field++)
            {
                string destination = CarriedVariable(label, local, field);
                Declare(destination, types[field], owned: false);
                if (string.Equals(destination, source.FieldVariables[field], StringComparison.Ordinal))
                    continue;
                string name = $"flet_pc{temporary++}";
                reads.Append("        ").Append(types[field]).Append(' ').Append(name).Append(" = ")
                    .Append(source.FieldVariables[field]).AppendLine(";");
                writes.Append("        ").Append(destination).Append(" = ").Append(name).AppendLine(";");
            }
        }

        if (temporary == 0)
            return string.Empty;
        return "    {\n" + reads + writes + "    }\n";
    }

    /// <summary>After a carried label, its locals are virtuals over the label's own join variables.</summary>
    private void EnterCarriedLabel(int label)
    {
        foreach ((int carriedLabel, int local) in _carried)
        {
            if (carriedLabel != label)
                continue;
            int recordId = TryGetCarriedRecord(module, typed, local);
            FletRecordDefinition definition = module.Records[recordId];
            string[] types = CValueModel.TryGetTypedFieldCTypes(module, definition)!;
            string[] variables = new string[types.Length];
            IlValueType[] fieldTypes = new IlValueType[types.Length];
            for (int field = 0; field < types.Length; field++)
            {
                variables[field] = CarriedVariable(label, local, field);
                Declare(variables[field], types[field], owned: false);
                FletRecordFieldDefinition fieldDefinition = definition.Fields[field];
                fieldTypes[field] = IlValueType.FromDynamic(fieldDefinition.RuntimeTypeName ?? fieldDefinition.TypeName);
            }

            if (!TryDeclareLocal(local, typed.LocalTypes[local]!.Value, out _))
                continue;
            _virtualLocals[local] = new VirtualRecord(recordId, variables, fieldTypes);
            _usedRecords.Add(recordId);
        }
    }

    /// <summary>
    /// The type a slot is really holding: the scalar it was given, where the lowering only says "dynamic".
    /// Every consumer reads this rather than the lowering's stack directly, or it would convert from a type
    /// the slot does not have.
    /// </summary>
    private IlValueType Effective(FlowState state, int depth) =>
        depth >= 0 && depth < state.Stack.Count && _scalarSlots.TryGetValue(depth, out IlValueType scalar)
            ? scalar
            : state.Stack[depth];

    /// <summary>The emitted function's C name.</summary>
    internal string Name { get; init; } = CTypeNames.FunctionName(typed.Function.Name, functionId);

    /// <summary>Record definitions this function needs a static table for.</summary>
    internal IReadOnlySet<int> UsedRecords => _usedRecords;

    /// <summary>Emits the signature, for the forward declarations at the top of the unit.</summary>
    internal bool TryEmitSignature(out string? signature, out FletCFallbackReason? reason)
    {
        signature = null;
        // A signature is the boundary: a value arriving here, or leaving, comes from code the C backend did
        // not emit, so `Any` is refused there even though it is accepted inside the body.
        if (!TryGetCType(typed.ReturnType, "return type", out string? returnType, out reason, atBoundary: IsEntryPoint))
            return false;

        StringBuilder builder = new();
        // Every function but the entry point is called only from this unit, so it is static: clang inlines
        // a static function with one call site as a matter of course, which is what lets a record passed by
        // value stay in registers across the call.
        // frog build --lib: a library's entry point (its top-level code) is static too, called by its wrappers.
        if (!IsEntryPoint || PrivateLinkage)
            builder.Append("FROGLET_MAYBE_UNUSED static ");
        if (ByValueReturn >= 0)
            returnType = CValueModel.RecordValueName(ByValueReturn);
        builder.Append(returnType).Append(' ').Append(Name).Append('(');
        // native-objects: a function value's body takes its cells first, and a struct method its `this` by
        // pointer, which is what lets a method mutate the struct it was called on.
        builder.Append(CaptureParameters());
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (index == 0 && StructReceiver >= 0)
            {
                builder.Append(CObjectModel.StructValueName(StructReceiver)).Append(" *v0, ");
                continue;
            }
            if (ByValueParameter(index) is var byValue && byValue >= 0)
            {
                builder.Append(CValueModel.RecordValueName(byValue)).Append(' ')
                    .Append(ByValueParameterName(index)).Append(", ");
                continue;
            }
            if (!TryGetCType(typed.ParameterTypes[index], $"parameter {index}", out string? parameter,
                    out reason, atBoundary: IsEntryPoint))
                return false;
            builder.Append(parameter).Append(' ').Append(CTypeNames.LocalName(index)).Append(", ");
        }

        signature = builder.Append("FrogletStatus *status)").ToString();
        return true;
    }

    /// <summary>Emits the whole function definition, or says why it cannot be emitted.</summary>
    internal bool TryEmit(out string? definition, out FletCFallbackReason? reason)
    {
        definition = null;
        if (!TryEmitSignature(out string? signature, out reason))
            return false;

        CollectLabels();

        // A record that arrived by value is a virtual from the first instruction: its fields are the
        // struct's members, which nothing reassigns, so they are field variables like any other.
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (ByValueParameter(index) is not (var recordId and >= 0))
                continue;
            if (!TryDeclareLocal(index, typed.ParameterTypes[index], out reason))
                return false;
            // A captured one lives in its cell, which the cell prologue boxes the struct into
            // (EmitCellPrologue): the body reads the cell, never this virtual.
            if (IsCapturedSlot(index))
            {
                _usedRecords.Add(recordId);
                continue;
            }
            _virtualLocals[index] = new VirtualRecord(
                recordId, ByValueFields(recordId, ByValueParameterName(index)), DeclaredFieldTypes(recordId));
            _usedRecords.Add(recordId);
        }

        if (!TryEmitBody(out reason))
            return false;

        StringBuilder builder = new();
        string zoneId = Name ?? CTypeNames.FunctionName(_function.Name, functionId);
        if (Zone is { } zone)
        {
            builder.Append("FROGLET_ZONE_DECLARE(").Append(zoneId).Append(", ").Append(CStringLiteral(zone.Function))
                .Append(", ").Append(CStringLiteral(zone.File)).Append(", ").Append(zone.Line).AppendLine(")");
        }
        builder.Append(signature).AppendLine().AppendLine("{");

        // A parameter arrives borrowed from the caller, and this function's epilogue releases every slot it
        // holds, so a dynamic parameter is retained on entry. One increment, and in exchange a store into a
        // parameter slot needs no special case anywhere else.
        List<string> dynamicParameters = [];
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (ByValueParameter(index) < 0 && !IsLentParameter(index) &&
                CValueModel.TryGetCType(module, typed.ParameterTypes[index]) == "FrogletValue")
                dynamicParameters.Add(CTypeNames.LocalName(index));
        }

        foreach ((string name, string cType) in _declarations)
        {
            if (IsParameterSlot(name))
                continue;
            // A virtual record's field variables and a label's join variables can be written and never read:
            // a field nobody looks at after a join is exactly what taking records apart makes cheap. The
            // attribute keeps -Werror from treating that as a mistake.
            // A hoisted count is read by the bounds checks of whichever element accesses still find its list
            // lent from the steady local when they are emitted, which may turn out to be none of them; and a
            // loan may be consumed by an operation that reads the list from registers instead, such as an
            // append loop's add.
            // An Error local too: a finally keeps the pending error in one and rethrows from the caught-error
            // stack instead, so nothing reads it back.
            // A stack slot as well: a call whose result is discarded (`sqlite3_close_v2(db);` as a statement)
            // writes its slot, and the Pop that follows emits nothing.
            bool fieldVariable = (name.Length > 1 && name[0] is 'r' or 'j' or 'c' or 'b' or 'x' or 's' && char.IsAsciiDigit(name[1])) ||
                name.StartsWith("flet_count", StringComparison.Ordinal) ||
                name.StartsWith("flet_items", StringComparison.Ordinal) ||
                name.StartsWith("flet_spent", StringComparison.Ordinal) || cType == CValueModel.ErrorCType ||
                // A virtual list's elements are written once each, and the program may read only some.
                name.StartsWith("vl", StringComparison.Ordinal) ||
                // A local the Froglet code writes and never reads.
                IsNeverReadLocal(name);
            builder.Append("    ").Append(fieldVariable ? "FROGLET_MAYBE_UNUSED " : string.Empty)
                .Append(cType).Append(' ').Append(name)
                .AppendLine(cType == "FrogletValue" ? " = froglet_null();" :
                    // A string buffer is written whole by the operation that builds a string in it
                    // (froglet_text_allocate_in), and nothing reads it before: zeroing its 112 bytes on every
                    // call showed in the profile of FletVm's executeNativeMember, which declares several.
                    cType == "froglet_text_buffer_value" ? ";" :
                    IsStructType(cType) || cType.EndsWith("_entry", StringComparison.Ordinal) ? " = {0};" : " = 0;");
        }

        if (ByValueReturn >= 0)
        {
            builder.Append("    ").Append(CValueModel.RecordValueName(ByValueReturn)).Append(' ')
                .Append(ResultName).AppendLine(" = {0};");
        }
        else if (!typed.ReturnType.IsVoid)
        {
            if (!TryGetCType(typed.ReturnType, "return type", out string? returnType, out reason))
                return false;
            builder.Append("    ").Append(returnType).Append(' ').Append(ResultName)
                .AppendLine(returnType == "FrogletValue" ? " = froglet_null();" : IsStructType(returnType!) ? " = {0};" : " = 0;");
        }

        builder.AppendLine();
        // A parameter the body never reads is legitimate Froglet, and with records taken apart into their
        // fields it is more common than it was. The cast keeps -Werror quiet without hiding anything.
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            builder.Append("    (void)")
                .Append(ByValueParameter(index) >= 0 ? ByValueParameterName(index) : CTypeNames.LocalName(index))
                .AppendLine(";");
        }
        // The status too: a function made only of operations that cannot fail — one that hands back the list
        // it was given, or an extern's, which is only the native call — never reads it, and that is a correct
        // function rather than a mistake to report.
        builder.AppendLine("    (void)status;");
        foreach (string parameter in dynamicParameters)
            builder.Append("    froglet_retain(").Append(parameter).AppendLine(");");
        if (dynamicParameters.Count > 0)
            builder.AppendLine();
        builder.Append(EmitCellPrologue()); // native-objects
        if (Zone is not null)
            builder.Append("    FROGLET_ZONE_ENTER(").Append(zoneId).AppendLine(");");
        // Before the fuel check: its failure leaves through the epilogue, which leaves the zone.
        // Fuel (froglet-rt-mem.h): a function's entry takes 1, as FletIlBudgetMode.Safe charges it. Without
        // -DFROGLET_FUEL the condition is a constant 0 and the line compiles to nothing.
        // The program's entry point is a tick of its own: it starts with the world's whole budget.
        if (IsEntryPoint)
            builder.AppendLine("#ifdef FROGLET_FUEL").AppendLine("    froglet_fuel_begin_tick();").AppendLine("#endif");
        // Futures: the unit's Result variants, before any Future is made (FletCCompiler.RenderFutureHooks).
        if (IsEntryPoint && programGlobals)
            builder.AppendLine("    flet_futures_start();");
        builder.Append("    if (FROGLET_FUEL_SPENT(1) && froglet_fuel_out(status)) goto ").Append(EpilogueLabel).AppendLine(";");


        builder.Append(_body);

        builder.Append(EpilogueLabel).AppendLine(":;");
        // A loop left through the epilogue — a failure or a return inside it — still owes its steady lists
        // the version bump it deferred. The local still holds the list there: a steady list's local is never
        // written or given away inside the loop.
        foreach ((string flag, int local) in _foldedTouches.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            builder.Append("    if (").Append(flag).Append(") froglet_list_touch(froglet_as_list(")
                .Append(CTypeNames.LocalName(local)).AppendLine("));");
        }
        foreach (CLoopFacts.Loop loop in _appendLoops.OrderBy(loop => loop.Header))
            builder.Append(AppendWriteBack(loop, "    "));
        foreach (string slot in _ownedSlots.Order(StringComparer.Ordinal))
            builder.Append("    froglet_release(&").Append(slot).AppendLine(");");
        foreach (string parameter in dynamicParameters)
            builder.Append("    froglet_release(&").Append(parameter).AppendLine(");");
        builder.Append(EmitObjectEpilogue()); // native-objects
        if (Zone is not null)
            builder.AppendLine("    FROGLET_ZONE_LEAVE();");
        builder.AppendLine(typed.ReturnType.IsVoid ? "    return;" : $"    return {ResultName};");

        builder.AppendLine("}");
        // What follows the function is generated C again: the unit puts its own line number here.
        if (Zone is not null)
            builder.AppendLine(LineResetMarker);
        definition = builder.ToString();
        return true;
    }

    /// <summary>A function's place in the Froglet source, for the profiler zone of an instrumented build.</summary>
    /// <param name="Function">The name the profiler shows.</param>
    /// <param name="File">The Froglet file.</param>
    /// <param name="Line">The line, from 1; 0 when unknown.</param>
    internal sealed record ZoneSite(string Function, string File, int Line);

    /// <summary>
    /// With a site, the function is emitted inside a profiler zone (froglet-tracy.h): declared before it, entered
    /// after its declarations, left at its epilogue — its one way out, a failure included. Null emits nothing.
    /// </summary>
    internal ZoneSite? Zone { get; init; }

    /// <summary>The line an instrumented function ends with; the unit replaces it with a <c>#line</c> of the generated C.</summary>
    internal const string LineResetMarker = "#line 0 \"froglet generated C\"";

    /// <summary>A C string literal of <paramref name="text"/> as UTF-8: every byte outside printable ASCII as an octal escape.</summary>
    internal static string CStringLiteral(string text)
    {
        StringBuilder literal = new("\"");
        foreach (byte value in Encoding.UTF8.GetBytes(text))
        {
            if (value is (byte)'"' or (byte)'\\')
                literal.Append('\\').Append((char)value);
            else if (value is >= 0x20 and < 0x7F and not (byte)'?')
                literal.Append((char)value);
            else
                literal.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
        }
        return literal.Append('"').ToString();
    }

    private bool IsParameterSlot(string name)
    {
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            // A by-value parameter arrives under another name, so its local is an ordinary one.
            if (ByValueParameter(index) >= 0)
                continue;
            if (string.Equals(name, CTypeNames.LocalName(index), StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private void CollectLabels()
    {
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            // A jump the lowering proved unreachable is never emitted, so its target would be a label nothing
            // jumps to — which -Werror rejects. Code after a `return` inside a catch block is the common case.
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse &&
                typed.States[index - _function.EntryPoint] is not null)
                _labels.Add(instruction.Operand);
        }
    }

    private bool TryEmitBody(out FletCFallbackReason? reason)
    {
        reason = null;
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            FlowState? state = typed.States[index - _function.EntryPoint];
            if (_labels.Contains(index))
            {
                bool fellIn = state is not null && _reachable;
                // The fall-through path is brought into the shape every jump to this label also produces:
                // borrows copied into owning slots, deferred boxes paid, and virtual records that are still
                // needed here materialised. After the label nothing is borrowed or virtual, whichever path
                // arrived. Code that cannot fall through has nothing to normalise.
                if (state is not null && _reachable)
                {
                    if (!TryNormaliseAtBoundary(state, index, out reason))
                        return false;
                    _body.Append(EmitCarriedCopies(index));
                    EmitHoistedLengths(index);
                }
                BeginVersionedLoop(index, fellIn);
                _body.Append('L').Append(index).AppendLine(":;");
                for (int depth = 0; state is not null && depth < state.Stack.Count; depth++)
                    SetBorrowed(depth, false);
                _scalarSlots.Clear();
                _virtualSlots.Clear();
                _virtualLocals.Clear();
                _virtualReferences.Clear();
                _virtualListLocals.Clear();
                _virtualListSlots.Clear();
                ClearObjectSlots(); // native-objects
                if (!TryEnterFieldReferences(index, state, out reason))
                    return false;
                if (!TryEnterVirtualReferences(index, state, out reason))
                    return false;
                EnterCarriedLabel(index);
                _reachable = true;
            }

            // No state means the lowering proved the instruction unreachable. Emitting it would need a type
            // for its operands that nothing established, so it is left out rather than guessed at.
            if (state is null)
                continue;

            // A slot above the current stack top is dead; what it last held must not leak into a later push.
            PruneAbove(state.Stack.Count);

            // An instruction emitted with the one before it consumes its operands all the same: a C literal the
            // sum-types emitter kept for one of them would otherwise describe the slot that now holds the result
            // (`"E" + str(n)` fused into one concatenation left "E" as the Error code built from it).
            if (_fused.Contains(index))
            {
                ForgetConsumedStaticStrings(index, module.Instructions[index], state.Stack.Count);
                continue;
            }
            // An instrumented build: the C that follows is this Froglet statement's, so a debugger and a profiler's
            // call stacks show the Froglet file and line instead of the generated C.
            if (Zone is not null && module.DebugInfo.TryGetSequencePointAt(index, out FletSequencePoint point) &&
                (uint)point.SourceIndex < (uint)module.Sources.Count)
            {
                _body.Append("#line ").Append(point.Line).Append(' ')
                    .AppendLine(CStringLiteral(module.Sources[point.SourceIndex].FilePath));
            }
            if (!TryEmitWithSumTypes(index, module.Instructions[index], state, out reason))
            {
                if (reason is { Where: null })
                {
                    Instruction failed = module.Instructions[index];
                    reason = reason with
                    {
                        Where = $"'{_function.Name}', instruction {index} ({failed.OpCode})",
                        SourceOffset = failed.Span.Start,
                        SourceIndex = failed.SourceIndex,
                        FunctionName = _function.Name
                    };
                }
                return false;
            }
            if (module.Instructions[index].OpCode is OpCode.Jump or OpCode.Return)
                _reachable = false;
            FinishVersionedLoop(index);
        }

        return true;
    }

    private bool TryEmitInstruction(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        // native-objects: classes, structs, closures and refs, emitted before the shared cases.
        if (TryEmitNativeObjects(index, instruction, state, out reason) is { } objectsEmitted)
            return objectsEmitted;
        // Strings, maps and slices: CFunctionEmitter.Strings.cs, .Maps.cs and .Slices.cs.
        if (TryEmitTextOrMapInstruction(index, instruction, state, depth, out reason) is { } textOrMap)
            return textOrMap;
        // Futures: CFunctionEmitter.Futures.cs.
        if (TryEmitFutureInstruction(index, instruction, state, depth, out reason) is { } future)
            return future;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return TryEmitLoadConstant(index, instruction, depth, out reason);

            case OpCode.LoadLocal:
            {
                if (TryLoadVirtualList(instruction.Operand, depth))
                    return true;
                if (!TryGetPushedType(index, out IlValueType pushed, out reason))
                    return false;
                IlValueType localType = typed.LocalTypes[instruction.Operand] ?? pushed;
                if (!TryDeclareLocal(instruction.Operand, localType, out reason))
                    return false;

                // A virtual record in a local is pushed as the same virtual: no code at all.
                if (_virtualLocals.TryGetValue(instruction.Operand, out VirtualRecord? virtualRecord))
                {
                    SetVirtualSlot(depth, virtualRecord);
                    return true;
                }

                // The last read of a local that holds a reference takes its count rather than borrowing it:
                // the local is dead afterwards, so lending would cost an increment now and a decrement when
                // it is next overwritten, for a value nobody else will look at.
                string localName = CTypeNames.LocalName(instruction.Operand);
                if (!_liveness.IsLiveOut(index, instruction.Operand) && !IsUncountedLocal(instruction.Operand) &&
                    IsDynamicValue(localType) && IsDynamicValue(pushed))
                {
                    OwnLoansOf(instruction.Operand, state);
                    return TryStore(index, depth, $"froglet_take(&{localName})", null, owned: true,
                        out reason);
                }

                return TryBorrow(index, depth, localName, localType, out reason, loanRoot: instruction.Operand);
            }

            case OpCode.StoreLocal:
            {
                OwnLoansOf(instruction.Operand, state);
                // Storing a virtual record keeps it virtual: the local now names the same field variables.
                // Whatever the local held before is released, which for a local that has only ever held
                // virtual records is a release of null — and clang deletes it, because nothing ever writes
                // anything else into that variable.
                if (_virtualSlots.TryGetValue(depth - 1, out VirtualRecord? storedVirtual))
                {
                    IlValueType virtualLocalType = typed.LocalTypes[instruction.Operand] ??
                        IlValueType.FromDynamic(module.Records[storedVirtual.RecordId].Name);
                    if (!TryDeclareLocal(instruction.Operand, virtualLocalType, out reason))
                        return false;
                    if (IsDynamicValue(virtualLocalType))
                    {
                        _body.Append("    froglet_release(&").Append(CTypeNames.LocalName(instruction.Operand))
                            .AppendLine(");");
                        _virtualLocals[instruction.Operand] = storedVirtual;
                        _virtualSlots.Remove(depth - 1);
                        return true;
                    }
                }

                _virtualLocals.Remove(instruction.Operand);
                IlValueType sourceType = Effective(state, depth - 1);
                IlValueType localType = typed.LocalTypes[instruction.Operand] ?? sourceType;
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!TryDeclareLocal(instruction.Operand, localType, out reason))
                    return false;
                if (!TryConvert(source!, sourceType, localType, out string? converted, out reason))
                    return false;

                // A slot that owns its count and is about to be popped hands it over: one decrement on the
                // local's old value instead of an increment here and a decrement at the epilogue.
                bool transfers = !IsBorrowed(depth - 1) &&
                    string.Equals(converted, source, StringComparison.Ordinal) &&
                    CValueModel.TryGetCType(module, localType) == "FrogletValue";
                StoreInto(
                    CTypeNames.LocalName(instruction.Operand),
                    localType,
                    transfers ? $"froglet_take(&{source})" : converted!,
                    owned: transfers,
                    movedFrom: null);
                return true;
            }

            // For a scalar there is nothing to copy: the value is the bits. A record is immutable, and the
            // virtual machine's own copy of one is a shallow snapshot of fields it cannot change, so sharing
            // the cell is indistinguishable from copying it.
            case OpCode.CopyValue:
                return true;

            case OpCode.CheckType:
                return TryEmitTypeCheck(index, instruction, state, depth, out reason);

            case OpCode.CastType:
                return TryEmitCastGuard(instruction, state, depth, out reason);

            case OpCode.TypeIs:
                return TryEmitTypeTest(index, instruction, state, depth, out reason);

            case OpCode.Duplicate:
            {
                if (_virtualSlots.TryGetValue(depth - 1, out VirtualRecord? duplicated))
                {
                    SetVirtualSlot(depth, duplicated);
                    return true;
                }
                if (_virtualReferences.TryGetValue(depth - 1, out IndexReference? duplicatedReference))
                {
                    ForgetSlot(depth);
                    _virtualReferences[depth] = duplicatedReference;
                    return true;
                }

                IlValueType sourceType = Effective(state, depth - 1);
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                return TryBorrow(index, depth, source!, sourceType, out reason,
                    loanRoot: IsBorrowed(depth - 1) && _loanRoots.TryGetValue(depth - 1, out int root) ? root : null);
            }

            // The value stays in its slot and is released at the epilogue, so dropping it needs no code.
            case OpCode.Pop:
                return true;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
                return TryEmitArithmetic(index, instruction, state, depth, out reason);

            case OpCode.Negate:
                return TryEmitNegate(index, state, depth, out reason);

            case OpCode.Not:
            {
                if (!TryReadTruth(index, state, depth - 1, "negation", out string? condition, out reason))
                    return false;
                return TryStore(index, depth - 1, $"!{condition}", IlValueType.Boolean, owned: false, out reason);
            }

            case OpCode.Equal or OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual
                or OpCode.Greater or OpCode.GreaterOrEqual:
                return TryEmitComparison(index, instruction, state, depth, out reason);

            case OpCode.Jump:
                if (!TryNormaliseAtBoundary(state, instruction.Operand, out reason))
                    return false;
                _body.Append(FuelCharge(index, instruction.Operand, "    "));
                _body.Append(EmitCarriedCopies(instruction.Operand));
                _body.Append(LoopExitCode(index, instruction.Operand, "    "));
                _body.Append("    goto L").Append(instruction.Operand).AppendLine(";");
                return true;

            case OpCode.JumpIfFalse:
            {
                if (!TryNormaliseAtBoundary(state, instruction.Operand, out reason, survivingDepth: depth - 1))
                    return false;
                if (!TryReadTruth(index, state, depth - 1, "branch condition", out string? condition, out reason))
                    return false;
                // The join variables of the target are written only on the path that goes there, and so is
                // what a loop this jump leaves had deferred.
                string copies = FuelCharge(index, instruction.Operand, "        ") + EmitCarriedCopies(instruction.Operand) +
                    LoopExitCode(index, instruction.Operand, "        ");
                if (BlockedExit(index) is { } blocked)
                {
                    // The fast copy runs to the end of the block its guard proved, then goes back to the guard for
                    // the next one while the bound is not reached; the checked copy tests the bound as written.
                    string token = FastToken(blocked.Loop);
                    _body.Append("    if (!(").Append(token).Append(" ? ").Append(CTypeNames.LocalName(blocked.Counter))
                        .Append(" < ").Append(BlockLimitName(blocked)).Append(" : ").Append(condition).AppendLine(")) {");
                    _body.Append("        if (").Append(token).Append(" && ").Append(condition).Append(") goto ")
                        .Append(ReguardLabel(blocked)).AppendLine(";");
                    _body.Append(copies);
                    _body.Append("        goto L").Append(instruction.Operand).AppendLine(";");
                    _body.AppendLine("    }");
                    return true;
                }
                if (copies.Length == 0)
                {
                    _body.Append("    if (!").Append(condition).Append(") goto L")
                        .Append(instruction.Operand).AppendLine(";");
                    return true;
                }

                _body.Append("    if (!").Append(condition).AppendLine(") {");
                _body.Append(copies);
                _body.Append("        goto L").Append(instruction.Operand).AppendLine(";");
                _body.AppendLine("    }");
                return true;
            }

            case OpCode.CreateList:
                if (TryEmitVirtualList(index, instruction, state, depth, out bool virtualList, out reason))
                    return virtualList || TryEmitCreateList(index, instruction, state, depth, out reason);
                return false;

            case OpCode.AppendChildren:
                return TryEmitAppendChildren(state, depth, out reason);

            case OpCode.GetIndex:
                if (TryReadVirtualListElement(index, depth, out reason) is { } elementRead)
                    return elementRead;
                return TryEmitGetIndex(index, state, depth, out reason);

            case OpCode.SetIndex:
                return TryEmitSetIndex(index, state, depth, out reason);

            case OpCode.CreateIndexReference:
                return TryEmitCreateIndexReference(index, state, depth, out reason);

            case OpCode.LoadReference:
                return TryEmitLoadReference(index, depth, out reason);

            case OpCode.StoreReference or OpCode.StoreReferenceDiscard:
                return TryEmitStoreReference(index, instruction, state, depth, out reason);

            case OpCode.GetIterationVersion or OpCode.GetIterationCount or OpCode.GetIterationItem or OpCode.GetIterationValue:
                return TryEmitIteration(index, instruction, state, depth, out reason);

            case OpCode.GetNativeProperty:
                if (TryReadVirtualListLength(index, depth, out reason) is { } lengthRead)
                    return lengthRead;
                return TryEmitListProperty(index, instruction, state, depth, out reason);

            case OpCode.CheckRangeStep:
                return TryEmitCheckRangeStep(state, depth, out reason);

            // The end of a program's top-level code: it leaves through the epilogue like a return without a
            // value, so whatever the top-level code still holds in its slots is released there.
            case OpCode.Halt:
                _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                return true;

            case OpCode.LoadGlobal:
                return TryEmitLoadGlobal(index, instruction, state, depth, out reason);

            case OpCode.StoreGlobal:
                return TryEmitStoreGlobal(instruction, state, depth, out reason);

            case OpCode.ToBoolean:
            {
                if (!TryReadTruth(index, state, depth - 1, "a truth value", out string? truth, out reason))
                    return false;
                ForgetSlot(depth - 1);
                return TryStore(index, depth - 1, truth!, IlValueType.Boolean, owned: false, out reason);
            }

            case OpCode.CallNativeMethod:
                return TryEmitListMethod(index, instruction, state, depth, out reason);

            case OpCode.MakeRecord:
                return TryEmitMakeRecord(index, instruction, state, depth, out reason);

            case OpCode.GetRecordField:
                return TryEmitGetRecordField(index, instruction, state, depth, out reason);

            case OpCode.UpdateRecordField:
                return TryEmitUpdateRecordField(index, instruction, state, depth, out reason);

            case OpCode.CopyRecord:
                return TryEmitCopyRecord(index, instruction, state, depth, out reason);

            case OpCode.CallFlet:
                return TryEmitCall(index, instruction, state, depth, out reason);

            case OpCode.CallExtern:
                return TryEmitExternCall(index, instruction, state, depth, out reason);

            case OpCode.Return:
            {
                if (typed.ReturnType.IsVoid)
                {
                    _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                    return true;
                }
                // A record returned by value: built straight from its fields in the result, so a record
                // made for the caller is never a cell at all.
                if (ByValueReturn >= 0)
                {
                    if (!TryEmitByValue(state, depth - 1, ByValueReturn, out string? byValue, out reason))
                        return false;
                    _body.Append("    ").Append(ResultName).Append(" = ").Append(byValue).AppendLine(";");
                    _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                    return true;
                }

                if (!TryPeek(state, depth - 1, out string? result, out reason))
                    return false;
                if (!TryConvert(result!, Effective(state, depth - 1), typed.ReturnType,
                        out string? converted, out reason))
                    return false;

                // A stack slot that owns its value hands its count over: nothing reads the slot after the
                // return, so retaining the result and releasing the slot in the epilogue would cancel out. The
                // release is not free: on a cell that may be part of a cycle it makes the cell a candidate for
                // the cycle collector, and an accessor such as `peek()` did that on every call.
                if (string.Equals(converted, result, StringComparison.Ordinal) && !IsBorrowed(depth - 1) &&
                    CValueModel.TryGetCType(module, typed.ReturnType) == "FrogletValue")
                {
                    _body.Append("    froglet_move(&").Append(ResultName).Append(", froglet_take(&")
                        .Append(result).AppendLine("));");
                    _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                    return true;
                }

                // Otherwise the result is retained before the epilogue releases the slot it came from, so the
                // count the caller receives is one this function hands over rather than one it is still using.
                StoreInto(ResultName, typed.ReturnType, converted!, owned: false, movedFrom: null,
                    declare: false);
                _body.Append("    goto ").Append(EpilogueLabel).AppendLine(";");
                return true;
            }

            default:
                reason = FletCFallbackReason.UnsupportedOpCode(instruction.OpCode);
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Records
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitMakeRecord(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand, out FletRecordDefinition? definition, out reason))
            return false;

        int fieldCount = instruction.Operand2;
        if (fieldCount != definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"'{definition.Name}' takes {definition.Fields.Count} fields, the bytecode supplies {fieldCount}");
            return false;
        }

        int resultDepth = depth - fieldCount;

        // A record whose fields are all scalars is built as a virtual: one assignment per field, no cell.
        // It becomes a cell only if it escapes, and most records in a frame never do.
        if (CValueModel.TryGetTypedFieldCTypes(module, definition) is { } virtualFieldTypes)
        {
            string[] variables = new string[fieldCount];
            IlValueType[] declaredTypes = new IlValueType[fieldCount];
            for (int field = 0; field < fieldCount; field++)
            {
                FletRecordFieldDefinition fieldDefinition = definition.Fields[field];
                IlValueType declared = IlValueType.FromDynamic(
                    fieldDefinition.RuntimeTypeName ?? fieldDefinition.TypeName);
                string variable = $"r{index}_f{field}";
                Declare(variable, virtualFieldTypes[field], owned: false);
                if (!TryEmitTypedFieldWrite(instruction.Operand, field, variable, state, resultDepth + field,
                        declared, out reason))
                    return false;
                variables[field] = variable;
                declaredTypes[field] = declared;
            }

            SetVirtualSlot(resultDepth, new VirtualRecord(instruction.Operand, variables, declaredTypes));
            return true;
        }

        // The record is built in a scratch slot: its own result sits at the depth of the first field, so
        // writing it there before the fields are read would destroy field zero.
        string scratch = Scratch(resultDepth);
        // Every field is written below, so the cell is taken uncleared: clearing first would write each
        // field twice, once with zero and once with its value.
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_new_bare(&")
            .Append(CValueModel.RecordDefinitionName(instruction.Operand)).AppendLine(", status));");
        EmitStatusCheck();
        // native-objects: a record that can be on a reference cycle carries the mark its values pass on.
        if (objects?.IsCyclicRecord(instruction.Operand) == true)
            _body.Append("    ").Append(scratch).AppendLine(".auxiliary = FROGLET_AUX_CYCLIC;");

        for (int field = 0; field < fieldCount; field++)
        {
            IlValueType fieldType = Effective(state, resultDepth + field);
            if (!TryPeek(state, resultDepth + field, out string? value, out reason))
                return false;

            // A typed field is written where it lives, with no box and no contract check: the value has
            // already been converted to the field's own C type, which is the contract. The check the
            // virtual machine makes is a kind test, and a value of that kind cannot fail it.
            if (TryGetTypedFieldAccess(instruction.Operand, field, scratch, out IlValueType declared)
                is { } access)
            {
                if (!TryEmitTypedFieldWrite(instruction.Operand, field, access, state, resultDepth + field,
                        declared, out reason))
                    return false;
                continue;
            }

            if (!TryConvert(value!, fieldType, IlValueType.FromDynamic(FletTypeFacts.Any),
                    out string? boxed, out reason))
                return false;

            // The contract is checked here, as the virtual machine checks it, and the failure is the same
            // FLET2005 — a native binary that accepted a field the interpreter refuses would be a type hole.
            _body.Append("    if (!froglet_record_init_field(").Append(scratch).Append(", ").Append(field)
                .Append(", ").Append(boxed).AppendLine(", status)) goto " + EpilogueLabel + ";");
        }

        return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
    }

    private bool TryEmitGetRecordField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand2, out FletRecordDefinition? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }

        // A virtual of this record: the field is a variable, and the receiver check is decided now, since
        // a virtual's record is known exactly. A virtual of another record falls to the real path below,
        // which materialises it and lets the runtime refuse it with the interpreter's own code.
        if (_virtualSlots.TryGetValue(depth - 1, out VirtualRecord? virtualReceiver) &&
            virtualReceiver.RecordId == instruction.Operand2)
        {
            _virtualSlots.Remove(depth - 1);
            if (InlineFieldRecord(instruction.Operand2, fieldIndex) is { } inlineRecord)
            {
                PushInlineRecord(index, depth - 1, inlineRecord, virtualReceiver.FieldVariables[fieldIndex]);
                return true;
            }
            return TryStore(index, depth - 1, virtualReceiver.FieldVariables[fieldIndex],
                virtualReceiver.FieldTypes[fieldIndex], owned: false, out reason);
        }

        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;
        EmitReceiverCheck(receiver!, instruction.Operand2, definition.Name, Effective(state, depth - 1));
        if (!TryGetPushedType(index, out IlValueType fieldType, out reason))
            return false;

        // A typed cell's field is a plain load, which is the whole point of laying it out by type.
        if (TryGetTypedFieldAccess(instruction.Operand2, fieldIndex, receiver!, out IlValueType declared)
            is { } access)
        {
            if (InlineFieldRecord(instruction.Operand2, fieldIndex) is { } inlineRecord)
            {
                PushInlineRecord(index, depth - 1, inlineRecord, access);
                return true;
            }
            return TryStore(index, depth - 1, access, declared, owned: false, out reason);
        }

        // A field whose slot is a scalar holds no count, so it is read without taking one: no temporary, no
        // increment, no decrement. The borrow is valid because it is consumed in this same statement.
        if (!IsDynamicValue(fieldType))
        {
            return TryStore(
                index, depth - 1,
                $"froglet_record_field_borrowed({receiver}, {fieldIndex})",
                IlValueType.FromDynamic(FletTypeFacts.Any),
                owned: false,
                out reason);
        }

        // Scratch otherwise: the receiver and the result share a depth, so reading the field into that slot
        // would release the record being read from.
        string scratch = Scratch(depth - 1);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_field(")
            .Append(receiver).Append(", ").Append(fieldIndex).AppendLine("));");
        return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
    }

    private bool TryEmitUpdateRecordField(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand2, out FletRecordDefinition? definition, out reason))
            return false;
        int fieldIndex = instruction.Operand;
        if ((uint)fieldIndex >= (uint)definition!.Fields.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"field {fieldIndex} is outside '{definition.Name}'");
            return false;
        }

        // `with` on a virtual: every field but one is shared with the original — they are immutable, so
        // sharing the variable is sharing the value — and the one that changes gets a variable of its own.
        if (_virtualSlots.TryGetValue(depth - 2, out VirtualRecord? virtualSource) &&
            virtualSource.RecordId == instruction.Operand2)
        {
            string[] variables = (string[])virtualSource.FieldVariables.Clone();
            string variable = $"r{index}_f{fieldIndex}";
            if (CValueModel.TryGetTypedFieldCTypes(module, definition) is not { } updatedTypes)
            {
                reason = FletCFallbackReason.UnexpectedStack($"'{definition.Name}' has no typed layout");
                return false;
            }
            Declare(variable, updatedTypes[fieldIndex], owned: false);
            if (!TryEmitTypedFieldWrite(instruction.Operand2, fieldIndex, variable, state, depth - 1,
                    virtualSource.FieldTypes[fieldIndex], out reason))
                return false;
            variables[fieldIndex] = variable;

            _virtualSlots.Remove(depth - 1);
            SetVirtualSlot(depth - 2, virtualSource with { FieldVariables = variables });
            return true;
        }

        if (!TryPeek(state, depth - 2, out string? receiver, out reason) ||
            !TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        if (!TryConvert(value!, Effective(state, depth - 1), IlValueType.FromDynamic(FletTypeFacts.Any),
                out string? boxed, out reason))
            return false;

        EmitReceiverCheck(receiver!, instruction.Operand2, definition.Name, Effective(state, depth - 2));
        string scratch = Scratch(depth - 2);

        // For a typed cell the copy is a memcpy of the payload and the update is one store, with no box and
        // no contract check — the value is already of the field's own C type.
        if (TryGetTypedFieldAccess(instruction.Operand2, fieldIndex, scratch, out IlValueType declared)
            is { } access)
        {
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_copy(")
                .Append(receiver).AppendLine(", status));");
            EmitStatusCheck();
            if (!TryEmitTypedFieldWrite(instruction.Operand2, fieldIndex, access, state, depth - 1, declared,
                    out reason))
                return false;
            return TryStoreOwnedFromScratch(index, depth - 2, scratch, out reason);
        }

        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_with(")
            .Append(receiver).Append(", ").Append(fieldIndex).Append(", ").Append(boxed)
            .AppendLine(", status));");
        EmitStatusCheck();
        return TryStoreOwnedFromScratch(index, depth - 2, scratch, out reason);
    }

    private bool TryEmitCopyRecord(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetRecord(instruction.Operand, out FletRecordDefinition? definition, out reason))
            return false;

        // Copying a virtual is having it twice, which for an immutable value is having it once.
        if (_virtualSlots.TryGetValue(depth - 1, out VirtualRecord? copied) &&
            copied.RecordId == instruction.Operand)
        {
            return true;
        }

        if (!TryPeek(state, depth - 1, out string? receiver, out reason))
            return false;

        EmitReceiverCheck(receiver!, instruction.Operand, definition!.Name, Effective(state, depth - 1));
        string scratch = Scratch(depth - 1);
        _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_record_copy(")
            .Append(receiver).AppendLine(", status));");
        EmitStatusCheck();
        return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
    }

    /// <summary>
    /// A direct reference to one field of a typed cell, or null where the record is uniform. Reaching a
    /// field this way costs a load; the runtime's generic accessor costs a test of the layout, a switch on
    /// the kind and a box, which measured as much as the typed layout saved.
    /// </summary>
    private string? TryGetTypedFieldAccess(int recordId, int fieldIndex, string receiver, out IlValueType type)
    {
        type = default;
        if ((uint)recordId >= (uint)module.Records.Count)
            return null;
        if (CValueModel.TryGetTypedFieldCTypes(module, module.Records[recordId]) is not { } fieldTypes ||
            (uint)fieldIndex >= (uint)fieldTypes.Length)
            return null;

        FletRecordFieldDefinition field = module.Records[recordId].Fields[fieldIndex];
        type = IlValueType.FromDynamic(field.RuntimeTypeName ?? field.TypeName);
        return $"(({CValueModel.RecordCellName(recordId)} *)froglet_as_record({receiver}))" +
            $"->{CValueModel.RecordFieldName(fieldIndex)}";
    }

    /// <summary>
    /// The nominal receiver check the virtual machine makes before every record operation.
    /// </summary>
    /// <remarks>
    /// Emitted on every access, and the measurement is why. The typed lowering tracks a record's identity
    /// in the slot's type, so inside a function the backend accepted these checks are provable and were
    /// elided — with a record parameter checked once in the prologue to close the one hole, since a value
    /// from the host is the only one the function cannot establish itself. That version measured
    /// <em>slower</em>: 7.74 ms became 9.00 ms on the record kernel, with stable minima of 7.66 and 8.89.
    /// Removing the check removes what clang learns from it — after it, the kind and the definition of the
    /// cell are known — and the loads that follow are optimised on that knowledge. So the check pays for
    /// itself, and the safe thing and the fast thing are the same thing here, which is worth knowing
    /// because the opposite was the obvious guess.
    /// </remarks>
    private void EmitReceiverCheck(string receiver, int recordId, string recordName, IlValueType receiverType)
    {
        _ = receiverType;
        EmitUncheckedReceiverCheck(receiver, recordId, recordName);
    }

    private void EmitUncheckedReceiverCheck(string receiver, int recordId, string recordName)
    {
        _body.Append("    if (!froglet_is_record_of(").Append(receiver).Append(", &")
            .Append(CValueModel.RecordDefinitionName(recordId))
            .AppendLine(")) {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected record '")
            .Append(recordName).AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    private bool TryGetRecord(int recordId, out FletRecordDefinition? definition,
        out FletCFallbackReason? reason)
    {
        definition = null;
        reason = null;
        if ((uint)recordId >= (uint)module.Records.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack($"record id {recordId} is outside the module");
            return false;
        }

        definition = module.Records[recordId];
        _usedRecords.Add(recordId);

        // A record typed by another record needs that one's table too, or the field contract would point at
        // a definition the unit never declared.
        foreach (FletRecordFieldDefinition field in definition.Fields)
        {
            string contract = field.RuntimeTypeName ?? field.TypeName;
            FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
            int nested = resolved.Shape is FletRuntimeTypeCheck.Kind.Record
                ? CValueModel.IndexOfRecord(module, resolved.Record!)
                : CValueModel.TryResolveRecordByDisplayName(module, contract, out int named) ? named : -1;
            if (nested >= 0 && _usedRecords.Add(nested))
            {
                // Reached transitively, so its own record-typed fields need declaring as well.
                if (!TryGetRecord(nested, out _, out reason))
                    return false;
            }
        }

        return true;
    }



    // ---------------------------------------------------------------------------------------------------
    // Lists
    // ---------------------------------------------------------------------------------------------------

    private bool TryGetListAt(FlowState state, int depth, out CValueModel.ListElement? element)
    {
        element = CValueModel.TryGetListElement(module, Effective(state, depth).DynamicTypeName);
        if (element is null)
            return false;
        UseList(element);
        return true;
    }

    private void UseList(CValueModel.ListElement element)
    {
        _usedLists[element.DefinitionName] = element;
        if (element.IsRecord)
            _usedRecords.Add(element.RecordId);
    }

    private static string ListOf(string list) => $"froglet_as_list({list})";

    private static string Items(string list, CValueModel.ListElement element) =>
        $"(({element.CType} *)froglet_as_list({list})->items)";

    /// <summary>
    /// The element array of <paramref name="list"/> at <paramref name="index"/>: the pointer read once before the
    /// calm loop that holds the list's count, when there is one, otherwise read through the header. In a calm
    /// loop nothing can grow, shrink or replace a steady list's array, so the pointer cannot change; but C must
    /// assume that every element store may alias the header, so it reloads the pointer on every access and
    /// cannot vectorize. Read once, the loop is a plain array loop: on an axpy over two List&lt;Float&gt; clang's
    /// remark goes from "cannot identify array bounds" to "vectorized loop".
    /// Lists holding references keep the header read: storing one releases the old element, which may run code.
    /// </summary>
    private string ItemsAt(int index, string list, CValueModel.ListElement element, int? loanRoot) =>
        !element.HoldsReferences && loanRoot is { } local && _loops.CountHolder(index, local) is { } loop
            ? $"(({element.CType} *){HoistedItemsName(loop, local)})"
            : Items(list, element);

    private static FletCFallbackReason UnsupportedList(string where) => new(
        "FLETC1510",
        $"The C backend does not emit {where} yet: its lists hold Bool, numbers of any width or a record of " +
        "them, stored by type.");

    private void ForgetSlot(int depth)
    {
        _virtualListSlots.Remove(depth);
        _virtualSlots.Remove(depth);
        _scalarSlots.Remove(depth);
        _virtualReferences.Remove(depth);
        SetBorrowed(depth, false);
    }

    /// <summary>
    /// The value at <paramref name="depth"/> in the element's own representation. A value that would need a
    /// kind-checked read to get there is refused: the virtual machine stores whatever a list is given, and a
    /// typed array that failed where it succeeds would be a divergence rather than a check.
    /// </summary>
    /// <remarks>
    /// The same holds for a narrowing into an exact-width list. `add` and a list literal store what they are
    /// given unchecked on the virtual machine, so a <c>List&lt;UInt8&gt;</c> there can hold 300, which a
    /// <c>uint8_t</c> array cannot: a range check would fail where the interpreter succeeds. Only a value that
    /// cannot be out of range is accepted — one already of a width that fits, or a constant that does. An
    /// indexed assignment arrives already checked, because the compiler checks its value against the element
    /// type first, with the VM's FLET2005.
    /// </remarks>
    private bool TryElementValue(FlowState state, int depth, CValueModel.ListElement element, out string? value,
        out FletCFallbackReason? reason, int consumer = -1, int above = 0)
    {
        if (element.IsRecord)
            return TryEmitByValue(state, depth, element.RecordId, out value, out reason);

        value = null;
        IlValueType source = Effective(state, depth);
        if (ConversionCanFail(source, element.SlotType))
        {
            // A dynamic value into a list of references (List<ActorCell>, List<Future<Int>>): the list holds it as
            // the value it is. The virtual machine stores it unchecked; natively a value the element type does
            // not accept would later be read as something it is not, so its contract is checked first.
            if (element.HoldsReferences && CValueModel.TryGetCType(module, source) == "FrogletValue" &&
                objects is not null && element.ElementType.DynamicTypeName is { } elementType &&
                checkTable(elementType) is { } table)
            {
                if (!TryPeek(state, depth, out string? dynamicRaw, out reason))
                    return false;
                _body.Append("    if (!").Append(objects.AcceptsExpression(elementType, table, dynamicRaw!)).AppendLine(") {");
                _body.Append("        froglet_fail(status, \"FLET2005\", ")
                    .Append(CStringLiteral($"List element expects '{elementType}'.")).AppendLine(");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                value = dynamicRaw;
                return true;
            }
            // A dynamic value into a List<String> (a Map's keys read as Any): checked for the kind, as a contract
            // checks a String.
            if (element.SlotType.IsString && CValueModel.TryGetCType(module, source) == "FrogletValue")
            {
                if (!TryPeek(state, depth, out string? dynamicText, out reason))
                    return false;
                _body.Append("    if (").Append(dynamicText).AppendLine(".kind != FROGLET_STRING) {");
                _body.AppendLine("        froglet_fail(status, \"FLET2005\", \"List element expects 'String'.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                value = dynamicText;
                return true;
            }
            reason = UnsupportedList("a list element whose kind is only known at runtime");
            return false;
        }
        if (!TryPeek(state, depth, out string? raw, out reason))
            return false;

        string? from = CValueModel.TryGetCType(module, source);
        string? to = CValueModel.TryGetCType(module, element.SlotType);
        if (IsCheckedNarrowing(from, to))
        {
            if (TryGetConstantOperand(consumer, above) is not { } constant || !FitsExactly(constant, to!))
            {
                reason = UnsupportedList(
                    $"storing a '{source.DisplayName}' into a 'List<{element.ElementType.DisplayName}>' with add or " +
                    "a literal, which the virtual machine stores unchecked");
                return false;
            }
            value = $"(({to})({raw}))";
            return true;
        }
        return TryConvert(raw!, source, element.SlotType, out value, out reason);
    }

    /// <summary>
    /// The constant a write is given, when the value <paramref name="above"/> positions below the top of the
    /// stack at <paramref name="consumer"/> was pushed by a constant — a <c>LoadConstant</c>, or one and a
    /// <c>Negate</c>, which is how a negative literal compiles — and only constants were pushed after it, with
    /// no label anywhere a jump could bring another value in.
    /// </summary>
    private FletValue? TryGetConstantOperand(int consumer, int above)
    {
        if (consumer < 0)
            return null;
        int cursor = consumer;
        FletValue constant = default;
        for (int value = 0; value <= above; value++)
        {
            if (!TryReadConstantBefore(ref cursor, out constant))
                return null;
        }
        return constant;
    }

    /// <summary>Reads the constant that ends just before <paramref name="cursor"/>, moving it to its start.</summary>
    private bool TryReadConstantBefore(ref int cursor, out FletValue constant)
    {
        constant = default;
        int last = cursor - 1;
        if (last < _function.EntryPoint || _labels.Contains(cursor))
            return false;
        bool negated = module.Instructions[last].OpCode == OpCode.Negate;
        int load = negated ? last - 1 : last;
        if (load < _function.EntryPoint || module.Instructions[load].OpCode != OpCode.LoadConstant ||
            (negated && _labels.Contains(last)))
            return false;

        constant = module.Constants[module.Instructions[load].Operand];
        if (negated)
        {
            if (constant.Kind == FletValueKind.Integer && constant.AsInteger() != long.MinValue)
                constant = FletValue.FromInteger(-constant.AsInteger());
            else if (constant.Kind == FletValueKind.Float)
                constant = FletValue.FromFloat(-constant.AsFloat());
            else
                return false;
        }
        cursor = load;
        return true;
    }

    /// <summary>Whether a constant is within an exact-width C type's range, as its contract would test.</summary>
    private static bool FitsExactly(FletValue constant, string cType)
    {
        if (NumericShape(cType) is not { } shape)
            return false;
        if (!shape.Integer)
        {
            if (constant.Kind != FletValueKind.Float)
                return false;
            double number = constant.AsFloat();
            return !double.IsFinite(number) || Math.Abs(number) <= float.MaxValue;
        }
        if (constant.Kind != FletValueKind.Integer)
            return false;
        long integer = constant.AsInteger();
        if (!shape.Signed)
            return integer >= 0 && (shape.Bits == 64 || integer <= (long)((1UL << shape.Bits) - 1));
        long limit = shape.Bits == 64 ? long.MaxValue : (1L << (shape.Bits - 1)) - 1;
        return integer >= -limit - 1 && integer <= limit;
    }

    /// <summary>Checks an index against a list and leaves the element position in a variable.</summary>
    private string EmitListSlot(int index, string list, string indexValue, string code, string message,
        int? loanRoot = null, int? indexRoot = null)
    {
        // The same steady list at the same index local, already checked in this block: see CFunctionEmitter.ListChecks.cs.
        if (TryReuseCheckedSlot(index, loanRoot, indexRoot) is { } passed)
            return passed;

        string slot = $"g{index}";
        Declare(slot, "int64_t", owned: false);
        // A steady list in a calm loop has its count in a variable: the check compares against that register
        // rather than reloading the header, which every element store may alias as far as C can tell. On the
        // particles kernel, 0.19 ms -> 0.146 ms, against 0.127 ms for the hand-written struct array.
        // The in-bounds index is tested inline first, hinted as the likely case, and the runtime's helper —
        // negative indices from the end, the failure — is the other branch: on the sort kernel, with the reuse,
        // 1.50 ms -> 1.43 ms against 1.14 ms for the hand-written C.
        string count = loanRoot is { } local && _loops.CountHolder(index, local) is { } loop
            ? HoistedCountName(loop, local)
            : $"{ListOf(list)}->count";
        string helper = count.StartsWith("flet_count", StringComparison.Ordinal)
            ? $"froglet_list_slot_counted({count}, {indexValue}, {code}, \"{message}\", status)"
            : $"froglet_list_slot({ListOf(list)}, {indexValue}, {code}, \"{message}\", status)";
        _body.Append("    if (");
        // In a versioned loop, an `i + k` into a list its guard checked: no test in the fast copy.
        if ((FastSlotToken(index, indexValue, loanRoot) ?? FastIterationToken(index)) is { } fast)
            _body.Append(fast).Append(" || ");
        _body.Append("__builtin_expect((uint64_t)(").Append(indexValue).Append(") < (uint64_t)(").Append(count)
            .Append("), 1)) ").Append(slot).Append(" = ").Append(indexValue).AppendLine(";");
        _body.AppendLine("    else {");
        _body.Append("        ").Append(slot).Append(" = ").Append(helper).AppendLine(";");
        _body.Append("    ");
        EmitStatusCheck();
        _body.AppendLine("    }");
        RememberCheckedSlot(index, loanRoot, indexRoot, slot);
        return slot;
    }

    /// <summary>
    /// Pushes the element at a checked position: a scalar read straight out of the array, or — for a list of
    /// records — a virtual record whose fields are copied out, which is a copy only in name since a record
    /// is a value and nothing can tell the difference.
    /// </summary>
    private bool TryPushElement(int index, int depth, string list, string slot, CValueModel.ListElement element,
        out FletCFallbackReason? reason, int? loanRoot = null)
    {
        string items = ItemsAt(index, list, element, loanRoot);
        reason = null;
        if (!element.IsRecord)
        {
            ForgetSlot(depth);
            // native-objects: an item a loop variable holds uncounted is lent by the list.
            if (element.HoldsReferences && _borrowItemAt == index)
                return TryBorrow(index, depth, $"{items}[{slot}]", element.SlotType, out reason);
            return TryStore(index, depth, $"{items}[{slot}]", element.SlotType, owned: false,
                out reason);
        }

        string[] types = CValueModel.TryGetTypedFieldCTypes(module, module.Records[element.RecordId])!;
        string[] variables = new string[types.Length];
        for (int field = 0; field < types.Length; field++)
        {
            variables[field] = $"r{index}_f{field}";
            Declare(variables[field], types[field], owned: false);
            _body.Append("    ").Append(variables[field]).Append(" = ").Append(items).Append('[')
                .Append(slot).Append("].").Append(CValueModel.RecordFieldName(field)).AppendLine(";");
        }
        SetVirtualSlot(depth, new VirtualRecord(element.RecordId, variables, DeclaredFieldTypes(element.RecordId)));
        return true;
    }

    private bool TryEmitCreateList(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int count = instruction.Operand;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        CValueModel.ListElement? element = CValueModel.TryGetListElement(module, pushed.DynamicTypeName);

        // An empty literal is born `List<Any>` and typed by the check that follows it, so the element type is
        // read from there. The check is then satisfied by construction and emitted as nothing.
        bool fusesCheck = false;
        if (index + 1 < typed.EndPoint && !_labels.Contains(index + 1) &&
            module.Instructions[index + 1] is { OpCode: OpCode.CheckType } check &&
            module.Constants[check.Operand].Kind == FletValueKind.String &&
            CValueModel.TryGetListElement(module, module.Constants[check.Operand].AsString()) is { } checkedElement &&
            (element is null || element.CType == checkedElement.CType ||
             (!element.IsRecord && CValueModel.IsExactWidth(checkedElement.CType)) ||
             // native-strings-maps: a literal checked against the gradual List is built in its layout, and one
             // born `List<Any>` — the empty literal — in the layout of whatever check follows it.
             CValueModel.IsBareList(checkedElement) || CValueModel.IsBareList(element)))
        {
            element = checkedElement;
            fusesCheck = true;
        }
        // A literal passed straight on as an argument the callee takes as the gradual List (`streamOf([1, 2])`) is
        // built in that layout too: nothing else holds it, so no list is read as two layouts.
        // Constants pushed between the two (a default argument, `capacity: 16`) are the arguments after it.
        bool builtBare = false;
        int callAt = index + 1;
        while (callAt < typed.EndPoint && !_labels.Contains(callAt) &&
               module.Instructions[callAt].OpCode == OpCode.LoadConstant)
            callAt++;
        int after = callAt - index - 1;
        if (!fusesCheck && element is not null && !CValueModel.IsBareList(element) &&
            callAt < typed.EndPoint && !_labels.Contains(callAt) &&
            module.Instructions[callAt] is { OpCode: OpCode.CallFlet } next &&
            calleeParameters(next.Operand) is { } nextParameters && nextParameters.Length > after &&
            CValueModel.IsBareList(CValueModel.TryGetListElement(module,
                nextParameters[nextParameters.Length - 1 - after].DynamicTypeName)))
        {
            element = CValueModel.BareListElement;
            builtBare = true;
        }
        if (element is null)
        {
            reason = UnsupportedList($"a list of '{pushed.DisplayName}'");
            return false;
        }
        UseList(element);

        int resultDepth = depth - count;
        string[] values = new string[count];
        // The check a literal is fused with tests the list, not each element's width, so an element of an
        // exact-width list follows the rule `add` does: a width that fits, or a constant in range.
        for (int item = 0; item < count; item++)
        {
            if (!TryElementValue(state, resultDepth + item, element, out values[item]!, out reason,
                    consumer: index, above: count - 1 - item))
                return false;
        }

        // The elements go straight into the cell's inline items, then the count: one block, from the pool.
        string scratch = Scratch(resultDepth);
        // An empty literal stored over a list local may take that list back, emptied (CFunctionEmitter.ListReuse).
        if (count == 0 && !builtBare &&
            ListLocalReusedAt(index, fusesCheck ? index + 2 : index + 1) is { } reusedLocal)
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_list_new_over(&").Append(reusedLocal)
                .Append(", &").Append(element.DefinitionName).AppendLine(", status));");
        else
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_list_new(&").Append(element.DefinitionName)
                .Append(", ").Append(count).AppendLine(", status));");
        EmitStatusCheck();
        for (int item = 0; item < count; item++)
        {
            _body.Append("    ").Append(Items(scratch, element)).Append('[').Append(item).Append("] = ")
                .Append(ElementWrite(element, values[item])).AppendLine(";");
        }
        _body.Append("    ").Append(ListOf(scratch)).Append("->count = ").Append(count).AppendLine(";");

        if (builtBare)
        {
            if (!TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason))
                return false;
            _scalarSlots[resultDepth] = IlValueType.FromDynamic("List");
            return true;
        }
        if (!fusesCheck)
            return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
        _fused.Add(index + 1);
        return TryStoreOwnedFromScratch(index + 1, resultDepth, scratch, out reason);
    }

    private bool TryEmitGetIndex(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        bool nullable = false;
        if (!TryGetListAt(state, depth - 2, out CValueModel.ListElement? element))
        {
            if (!TryGetNullableListAt(state, depth - 2, out element))
            {
                if (IsDynamicValue(Effective(state, depth - 2)) &&
                    CValueModel.TryGetCType(module, Effective(state, depth - 2)) == "FrogletValue")
                    return TryEmitDynamicGetIndex(index, state, depth, out reason);
                reason = UnsupportedList($"indexing into '{Effective(state, depth - 2).DisplayName}'");
                return false;
            }
            nullable = true;
        }
        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t")
        {
            if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "FrogletValue")
            {
                reason = UnsupportedList("an index that is not statically an Int");
                return false;
            }
            if (!TryPeek(state, depth - 2, out string? dynList, out reason) ||
                !TryPeek(state, depth - 1, out string? dynPos, out reason))
                return false;
            if (nullable)
            {
                _body.Append("    if (").Append(dynList).Append(".kind == FROGLET_NULL) { froglet_fail(status, \"FLET2503\", ")
                    .Append("\"Type 'Null' does not support indexing.\"); goto ").Append(EpilogueLabel).AppendLine("; }");
            }
            string unboxedPos = $"x{index}_idx";
            Declare(unboxedPos, "int64_t", owned: false);
            _body.Append("    if (").Append(dynPos).Append(".kind != FROGLET_INTEGER) { froglet_fail(status, FROGLET_LIST_INDEX, ")
                .Append("\"List index must be an Int within bounds.\"); goto ").Append(EpilogueLabel).AppendLine("; }");
            _body.Append("    ").Append(unboxedPos).Append(" = froglet_as_i64(").Append(dynPos).AppendLine(");");
            int? dynLoanRoot = IsBorrowed(depth - 2) && _loanRoots.TryGetValue(depth - 2, out int dynRoot) ? dynRoot : null;
            string dynSlot = EmitListSlot(index, dynList!, unboxedPos, "FROGLET_LIST_INDEX",
                "List index must be an Int within bounds.", dynLoanRoot, null);
            return TryPushElement(index, depth - 2, dynList!, dynSlot, element!, out reason, dynLoanRoot);
        }
        if (!TryPeek(state, depth - 2, out string? list, out reason) ||
            !TryPeek(state, depth - 1, out string? position, out reason))
            return false;
        if (nullable)
        {
            // What the virtual machine says when the receiver is null (TryReadIndex's last case).
            _body.Append("    if (").Append(list).Append(".kind == FROGLET_NULL) { froglet_fail(status, \"FLET2503\", ")
                .Append("\"Type 'Null' does not support indexing.\"); goto ").Append(EpilogueLabel).AppendLine("; }");
        }
        int? loanRoot = IsBorrowed(depth - 2) && _loanRoots.TryGetValue(depth - 2, out int root) ? root : null;

        string slot = EmitListSlot(index, list!, position!, "FROGLET_LIST_INDEX", "List index must be an Int within bounds.",
            loanRoot, LoanRootAt(depth - 1));
        return TryPushElement(index, depth - 2, list!, slot, element!, out reason, loanRoot);
    }

    /// <summary>
    /// <c>receiver[index]</c> on a value only known at run time (Any, a gradual Deque): the runtime reads it as the
    /// virtual machine's TryReadIndex does and hands back an owned dynamic value.
    /// </summary>
    private bool TryEmitDynamicGetIndex(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, depth - 2, IlValueType.Dynamic, out string? receiver, out reason) ||
            !TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? position, out reason))
            return false;
        return TryStoreOwnedCall(index, depth - 2, $"froglet_dynamic_get_index({receiver}, {position}, status)",
            out reason);
    }

    /// <summary>
    /// <c>receiver[index] = value</c> on a receiver only known at run time: the runtime writes it as the virtual
    /// machine's TryWriteIndex does and hands back the stored value, owned, which SetIndex leaves on the stack.
    /// </summary>
    private bool TryEmitDynamicSetIndex(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, depth - 3, IlValueType.Dynamic, out string? receiver, out reason) ||
            !TryStandardArgument(state, depth - 2, IlValueType.Dynamic, out string? position, out reason) ||
            !TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? value, out reason))
            return false;
        return TryStoreOwnedCall(index, depth - 3,
            $"froglet_dynamic_set_index({receiver}, {position}, {value}, status)", out reason);
    }

    /// <summary>
    /// An index reference into a receiver only known at run time: the receiver is checked now, as the virtual
    /// machine's ExecuteCreateIndexReference checks it before the value is computed, and it and the index are
    /// held, counted, until the load or store that consumes the reference.
    /// </summary>
    private bool TryEmitDynamicIndexReference(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, depth - 2, IlValueType.Dynamic, out string? receiver, out reason) ||
            !TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? position, out reason))
            return false;
        _body.Append("    if (!froglet_dynamic_index_target(").Append(receiver).Append(", status)) goto ")
            .Append(EpilogueLabel).AppendLine(";");
        string listVariable = $"x{index}_list";
        string indexVariable = $"x{index}_index";
        Declare(listVariable, "FrogletValue", owned: true);
        Declare(indexVariable, "FrogletValue", owned: true);
        _body.Append("    froglet_assign(&").Append(listVariable).Append(", ").Append(receiver).AppendLine(");");
        _body.Append("    froglet_assign(&").Append(indexVariable).Append(", ").Append(position).AppendLine(");");
        ForgetSlot(depth - 2);
        _virtualReferences[depth - 2] = new DynamicIndexReference(listVariable, indexVariable);
        return true;
    }

    /// <summary>A store through a dynamic index reference; StoreReference keeps the stored value on the stack.</summary>
    private bool TryEmitDynamicStoreReference(int index, Instruction instruction, FlowState state, int depth,
        IndexReference reference, out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? value, out reason))
            return false;
        _virtualReferences.Remove(depth - 2);
        string arguments = $"{reference.List}, {reference.Index}, {value}, status";
        if (instruction.OpCode == OpCode.StoreReference)
            return TryStoreOwnedCall(index, depth - 2, $"froglet_dynamic_set_index({arguments})", out reason);
        _body.Append("    froglet_dynamic_store_index(").Append(arguments).AppendLine(");");
        EmitStatusCheck();
        ForgetSlot(depth - 2);
        return true;
    }

    /// <summary>
    /// A <c>List&lt;T&gt;?</c> whose <c>List&lt;T&gt;</c> the backend holds by type. After a null test
    /// (<c>if (xs == null) return …; xs[i]</c>) the bytecode keeps the declared type, and the value is the same
    /// FrogletValue as a <c>List&lt;T&gt;</c>'s, so it is indexed as one once a null check has run.
    /// </summary>
    private bool TryGetNullableListAt(FlowState state, int depth, out CValueModel.ListElement? element)
    {
        element = null;
        IlValueType type = Effective(state, depth);
        string? typeName = type.DynamicTypeName;
        if (typeName is null || !typeName.EndsWith('?') || !IsDynamicValue(type) ||
            CValueModel.IsGradualList(typeName[..^1]))
        {
            return false;
        }
        element = CValueModel.TryGetListElement(module, typeName[..^1]);
        if (element is null)
            return false;
        UseList(element);
        return true;
    }

    /// <summary>
    /// The check a member of a <c>List&lt;T&gt;?</c> held as its list (TryGetNullableListAt) runs first: on null, what the
    /// virtual machine says when no member of that name is registered for the type <c>Null</c>.
    /// </summary>
    private void EmitNullReceiverCheck(string value, string kind, string name) =>
        EmitNullReceiverFailure(value, "FLET3004", $"Type 'Null' has no {kind} '{name}'.");

    /// <summary>The failure the virtual machine gives a null receiver, <paramref name="code"/> and its message.</summary>
    private void EmitNullReceiverFailure(string value, string code, string message) =>
        _body.Append("    if (").Append(value).Append(".kind == FROGLET_NULL) { froglet_fail(status, ")
            .Append(CStringLiteral(code)).Append(", ").Append(CStringLiteral(message)).Append("); goto ")
            .Append(EpilogueLabel).AppendLine("; }");

    private bool TryEmitSetIndex(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        bool nullable = false;
        CValueModel.ListElement? element = null;
        if (!TryGetListAt(state, depth - 3, out element) && !(nullable = TryGetNullableListAt(state, depth - 3, out element)))
        {
            if (IsDynamicReceiver(state, depth - 3))
                return TryEmitDynamicSetIndex(index, state, depth, out reason);
            reason = UnsupportedList($"an indexed assignment into '{Effective(state, depth - 3).DisplayName}'");
            return false;
        }
        if (CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t")
        {
            reason = UnsupportedList("this indexed assignment");
            return false;
        }
        if (!TryPeek(state, depth - 3, out string? list, out reason) ||
            !TryPeek(state, depth - 2, out string? position, out reason) ||
            !TryElementValue(state, depth - 1, element!, out string? value, out reason))
            return false;
        // What the virtual machine says when the receiver is null (TryWriteIndex's last case).
        if (nullable)
            EmitNullReceiverFailure(list!, "FLET2503", "Type 'Null' does not support indexed assignment.");
        int? loanRoot = IsBorrowed(depth - 3) && _loanRoots.TryGetValue(depth - 3, out int root) ? root : null;

        string slot = EmitListSlot(index, list!, position!, "FROGLET_LIST_INDEX", "List index must be an Int within bounds.",
            loanRoot, LoanRootAt(depth - 2));
        _body.Append(ElementStore(ItemsAt(index, list!, element!, loanRoot), list!, slot, element!, value!));
        EmitTouch(index, list!, loanRoot);
        // SetIndex leaves the assigned value on the stack.
        return TryPushElement(index, depth - 3, list!, slot, element!, out reason, loanRoot);
    }

    private bool TryEmitCreateIndexReference(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        bool nullable = false;
        CValueModel.ListElement? element = null;
        if (!TryGetListAt(state, depth - 2, out element) && !(nullable = TryGetNullableListAt(state, depth - 2, out element)))
        {
            if (IsDynamicReceiver(state, depth - 2))
                return TryEmitDynamicIndexReference(index, state, depth, out reason);
            reason = UnsupportedList($"an indexed assignment into '{Effective(state, depth - 2).DisplayName}'");
            return false;
        }
        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t")
        {
            reason = UnsupportedList($"an indexed assignment into '{Effective(state, depth - 2).DisplayName}'");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? list, out reason) ||
            !TryPeek(state, depth - 1, out string? position, out reason))
            return false;
        // What the virtual machine says when the receiver is null (ExecuteCreateIndexReference), before the value.
        if (nullable)
            EmitNullReceiverFailure(list!, "FLET2503", "Type 'Null' does not support indexed assignment.");

        // The reference holds the list alive until the store, as the virtual machine's reference value does,
        // and captures the index now: bounds are checked at the store, against the index as it was here.
        //
        // A list that was lent stays lent. The reference is consumed a few instructions later in the same
        // block, and its owner is either a local — whose loans are given a count of their own the moment it
        // lets go, see OwnLoansOf — or a slot deeper in the stack, which outlives everything above it. A count
        // taken here was an increment and a decrement per element written, and on the particles kernel it was
        // more than half the loop: 0.35 ms against 0.16 ms without it, measured on the emitted C by hand.
        string listVariable = $"x{index}_list";
        string indexVariable = $"x{index}_index";
        bool lent = IsBorrowed(depth - 2);
        int? loanRoot = lent && _loanRoots.TryGetValue(depth - 2, out int root) ? root : null;
        Declare(listVariable, "FrogletValue", owned: !lent);
        Declare(indexVariable, "int64_t", owned: false);
        if (lent)
            _body.Append("    ").Append(listVariable).Append(" = ").Append(list).AppendLine(";");
        else
            _body.Append("    froglet_move(&").Append(listVariable).Append(", froglet_take(&").Append(list).AppendLine("));");
        _body.Append("    ").Append(indexVariable).Append(" = ").Append(position).AppendLine(";");
        RememberIndexRoot(indexVariable, LoanRootAt(depth - 1));
        NoteFastIndexVariable(index, indexVariable);

        ForgetSlot(depth - 2);
        _virtualReferences[depth - 2] = new IndexReference(listVariable, indexVariable, element!, loanRoot);
        return true;
    }

    private bool TryEmitLoadReference(int index, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!_virtualReferences.TryGetValue(depth - 1, out IndexReference? reference))
        {
            reason = FletCFallbackReason.UnsupportedOpCode(OpCode.LoadReference);
            return false;
        }
        if (reference is DynamicIndexReference)
        {
            _virtualReferences.Remove(depth - 1);
            return TryStoreOwnedCall(index, depth - 1,
                $"froglet_dynamic_get_index({reference.List}, {reference.Index}, status)", out reason);
        }
        string slot = EmitListSlot(index, reference.List, reference.Index, "FROGLET_LIST_INDEX",
            "List index must be an Int within bounds.", reference.LoanRoot, IndexRootOf(reference.Index));
        _virtualReferences.Remove(depth - 1);
        return TryPushElement(index, depth - 1, reference.List, slot, reference.Element, out reason, reference.LoanRoot);
    }

    private bool TryEmitStoreReference(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!_virtualReferences.TryGetValue(depth - 2, out IndexReference? reference))
        {
            reason = FletCFallbackReason.UnsupportedOpCode(instruction.OpCode);
            return false;
        }
        if (reference is DynamicIndexReference)
            return TryEmitDynamicStoreReference(index, instruction, state, depth, reference, out reason);
        if (!TryElementValue(state, depth - 1, reference.Element, out string? value, out reason))
            return false;

        string slot = EmitListSlot(index, reference.List, reference.Index, "FROGLET_LIST_INDEX",
            "List index must be an Int within bounds.", reference.LoanRoot, IndexRootOf(reference.Index));
        _body.Append(ElementStore(ItemsAt(index, reference.List, reference.Element, reference.LoanRoot), reference.List, slot,
            reference.Element, value!));
        EmitTouch(index, reference.List, reference.LoanRoot);
        _virtualReferences.Remove(depth - 2);
        ForgetSlot(depth - 2);

        // StoreReference keeps the stored value on the stack for an assignment used as an expression.
        if (instruction.OpCode == OpCode.StoreReferenceDiscard)
            return true;
        return TryPushElement(index, depth - 2, reference.List, slot, reference.Element, out reason);
    }

    private bool TryEmitIteration(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int operands = instruction.OpCode switch
        {
            OpCode.GetIterationVersion => 1,
            OpCode.GetIterationCount => 2,
            _ => 3
        };
        int listDepth = depth - operands;
        bool nullable = false;
        if (!TryGetListAt(state, listDepth, out CValueModel.ListElement? element))
        {
            // A List<T>? after a null test (`if (xs == null) return …; for (x in xs)`), as TryEmitGetIndex.
            if (!TryGetNullableListAt(state, listDepth, out element))
            {
                if (IsDynamicValue(Effective(state, listDepth)) &&
                    CValueModel.TryGetCType(module, Effective(state, listDepth)) == "FrogletValue")
                    return TryEmitDynamicIteration(index, instruction, state, depth, listDepth, out reason);
                reason = UnsupportedList($"iterating over '{Effective(state, listDepth).DisplayName}'");
                return false;
            }
            nullable = true;
        }
        if (!TryPeek(state, listDepth, out string? list, out reason))
            return false;
        if (nullable)
        {
            // What the virtual machine says when the collection is null (TryGetCollectionState fails).
            _body.Append("    if (").Append(list).Append(".kind == FROGLET_NULL) { froglet_fail(status, \"FLET2503\", ")
                .Append("\"Type 'Null' is not iterable.\"); goto ").Append(EpilogueLabel).AppendLine("; }");
        }

        if (instruction.OpCode == OpCode.GetIterationVersion)
        {
            ForgetSlot(listDepth);
            return TryStore(index, listDepth, $"(int64_t){ListOf(list!)}->version", IntegerType, owned: false,
                out reason);
        }

        // Count and item both check the version taken when the loop started: a list changed while being
        // iterated is the virtual machine's FLET2504, not a read of whatever the array now holds.
        if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
            !TryPeek(state, depth - 1, out string? version, out reason))
        {
            reason ??= UnsupportedList("an iteration version that is not an Int");
            return false;
        }
        // native-objects: in a loop nothing in which can change a list, the version cannot have moved. Nor can it
        // between a loop's header test and the element read right after it (IsCheckedByLoopHeader).
        bool checkedByHeader = instruction.OpCode == OpCode.GetIterationItem && IsCheckedByLoopHeader(index);
        if (!checkedByHeader && !IsQuietIteration(index, instruction))
        {
            _body.Append("    if ((int64_t)").Append(ListOf(list!)).Append("->version != ").Append(version).AppendLine(") {");
            _body.AppendLine("        froglet_fail(status, FROGLET_LIST_MODIFIED, \"A collection cannot be modified while it is being iterated.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        if (instruction.OpCode == OpCode.GetIterationCount)
        {
            ForgetSlot(listDepth);
            return TryStore(index, listDepth, $"{ListOf(list!)}->count", IntegerType, owned: false, out reason);
        }

        if (CValueModel.TryGetCType(module, Effective(state, depth - 2)) != "int64_t" ||
            !TryPeek(state, depth - 2, out string? position, out reason))
        {
            reason ??= UnsupportedList("an iteration index that is not an Int");
            return false;
        }
        // The header just tested `index < count` and the index is the loop's own counter, which starts at 0: it
        // is in bounds, and the read needs no check.
        string slot = checkedByHeader && IsLoopCounterRead(index - 2)
            ? position!
            : EmitListSlot(index, list!, position!, "FROGLET_ITERATION_INDEX",
                "Collection bytecode contains an invalid iteration index.");
        return TryPushElement(index, listDepth, list!, slot, element!, out reason);
    }

    /// <summary>
    /// A for loop over a value only known at run time (Any, a gradual collection): version, count and item come
    /// from the runtime, which follows the virtual machine's TryGetCollectionState and its FLET2503/FLET2504.
    /// </summary>
    private bool TryEmitDynamicIteration(int index, Instruction instruction, FlowState state, int depth, int listDepth,
        out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, listDepth, IlValueType.Dynamic, out string? collection, out reason))
            return false;
        if (instruction.OpCode == OpCode.GetIterationVersion)
        {
            ForgetSlot(listDepth);
            return TryStoreStandardScalar(index, listDepth,
                $"froglet_dynamic_iteration_version({collection}, status)", IntegerType, fails: true, out reason);
        }
        if (!TryStandardArgument(state, depth - 1, IntegerType, out string? version, out reason))
            return false;
        if (instruction.OpCode == OpCode.GetIterationCount)
        {
            ForgetSlot(listDepth);
            return TryStoreStandardScalar(index, listDepth,
                $"froglet_dynamic_iteration_count({collection}, {version}, status)", IntegerType, fails: true,
                out reason);
        }
        if (instruction.OpCode != OpCode.GetIterationItem && instruction.OpCode != OpCode.GetIterationValue)
        {
            reason = UnsupportedList($"'{instruction.OpCode}' over '{Effective(state, listDepth).DisplayName}'");
            return false;
        }
        if (!TryStandardArgument(state, depth - 2, IntegerType, out string? position, out reason))
            return false;
        string helper = instruction.OpCode == OpCode.GetIterationValue
            ? "froglet_dynamic_iteration_value"
            : "froglet_dynamic_iteration_item";
        return TryStoreOwnedCall(index, listDepth,
            $"{helper}({collection}, {position}, {version}, status)", out reason);
    }

    /// <summary>A receiver only known at run time: a dynamic value the lowering did not type (Any, a gradual collection).</summary>
    private bool IsDynamicReceiver(FlowState state, int depth) =>
        IsDynamicValue(Effective(state, depth)) &&
        CValueModel.TryGetCType(module, Effective(state, depth)) == "FrogletValue";

    /// <summary><c>value.name</c> on a dynamic receiver, read by the runtime (froglet_dynamic_property).</summary>
    private bool TryEmitDynamicProperty(int index, FlowState state, int depth, string name,
        out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? receiver, out reason))
            return false;
        return TryStoreOwnedCall(index, depth - 1,
            $"froglet_dynamic_property({receiver}, {CStringLiteral(name)}, " +
            $"{CStringLiteral($"Type 'Null' has no property '{name}'.")}, status)", out reason);
    }

    /// <summary><c>receiver.name(arguments)</c> on a dynamic receiver, run by the runtime (froglet_dynamic_method).</summary>
    private bool TryEmitDynamicMethod(int index, FlowState state, int depth, int receiverDepth, string name,
        int arguments, out FletCFallbackReason? reason)
    {
        if (!TryStandardArgument(state, receiverDepth, IlValueType.Dynamic, out string? receiver, out reason))
            return false;
        string array = "NULL";
        if (arguments > 0)
        {
            string[] values = new string[arguments];
            for (int argument = 0; argument < arguments; argument++)
            {
                if (!TryStandardArgument(state, receiverDepth + 1 + argument, IlValueType.Dynamic, out string? value,
                        out reason))
                    return false;
                values[argument] = value!;
            }
            // A compound literal: no declaration a goto could jump over.
            array = $"(const FrogletValue[]){{ {string.Join(", ", values)} }}";
        }
        return TryStoreOwnedCall(index, receiverDepth,
            $"froglet_dynamic_method({receiver}, {CStringLiteral(name)}, {array}, {arguments}, " +
            $"{CStringLiteral($"Type 'Null' has no method '{name}'.")}, status)", out reason);
    }

    private bool TryEmitListProperty(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string name = module.Constants[instruction.Operand].Kind == FletValueKind.String
            ? module.Constants[instruction.Operand].AsString()
            : string.Empty;
        bool nullable = false;
        CValueModel.ListElement? element = null;
        if (name is not ("length" or "last") || !TryGetListAt(state, depth - 1, out element) &&
            !(nullable = TryGetNullableListAt(state, depth - 1, out element)))
        {
            if (IsDynamicReceiver(state, depth - 1))
                return TryEmitDynamicProperty(index, state, depth, name, out reason);
            reason = UnsupportedList($"the property '{name}' on '{Effective(state, depth - 1).DisplayName}'");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? list, out reason))
            return false;
        if (nullable)
            EmitNullReceiverCheck(list!, "property", name);
        if (name == "last")
        {
            // FletList's last: FLET2507 on an empty list, else the element at count - 1.
            _body.Append("    if (").Append(ListOf(list!)).AppendLine("->count == 0) {");
            _body.AppendLine("        froglet_fail(status, FROGLET_LIST_EMPTY, \"last requires a non-empty List.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
            string slot = $"g{index}";
            Declare(slot, "int64_t", owned: false);
            _body.Append("    ").Append(slot).Append(" = ").Append(ListOf(list!)).AppendLine("->count - 1;");
            return TryPushElement(index, depth - 1, list!, slot, element!, out reason);
        }
        ForgetSlot(depth - 1);
        string count = _loops.LengthReadLocal(index) is { } local && _loops.CountHolder(index, local) is { } loop
            ? HoistedCountName(loop, local)
            : $"{ListOf(list!)}->count";
        return TryStore(index, depth - 1, count, IntegerType, owned: false, out reason);
    }

    /// <summary>
    /// Pushes the element at a checked position, then closes the gap over it. The element is read out first;
    /// the list is pinned before that, since for a list of references the element and the list are both
    /// dynamic values and the pushed element may take the slot the list's own expression names.
    /// </summary>
    private bool TryEmitListRemoval(int index, int receiverDepth, string list, string slot,
        CValueModel.ListElement element, out FletCFallbackReason? reason)
    {
        string pinned = $"x{index}_list";
        Declare(pinned, "FrogletList *", owned: false);
        _body.Append("    ").Append(pinned).Append(" = ").Append(ListOf(list)).AppendLine(";");
        if (!TryPushElement(index, receiverDepth, list, slot, element, out reason))
            return false;
        _body.Append(element.HoldsReferences ? "    froglet_list_remove_reference(" : "    froglet_list_remove_slot(")
            .Append(pinned).Append(", ").Append(slot).AppendLine(");");
        return true;
    }

    private static string HoistedCountName(CLoopFacts.Loop loop, int local) => $"flet_count{loop.Header}_{local}";

    private static string HoistedItemsName(CLoopFacts.Loop loop, int local) => $"flet_items{loop.Header}_{local}";

    private static string AppendName(CLoopFacts.Loop loop) => $"flet_append{loop.Header}";

    /// <summary>
    /// Writes an append loop's count back to its list and bumps the version once if anything was added, then
    /// marks the list as written back, so the epilogue — reached from inside the loop by a failure, or from
    /// anywhere else — knows whether it still has to.
    /// </summary>
    private static string AppendWriteBack(CLoopFacts.Loop loop, string indent)
    {
        string list = AppendName(loop);
        return $"{indent}if ({list} != NULL) {{ {list}->count = {list}_n; " +
               $"if ({list}_added) froglet_list_touch({list}); {list}_added = false; {list} = NULL; }}\n";
    }

    private static string TouchFlagName(CLoopFacts.Loop loop, int local) => $"flet_touched{loop.Header}_{local}";

    /// <summary>
    /// On the way into a calm loop, the length of each steady list it reads: nothing in the loop can change
    /// it, and C cannot know that, because a store into the elements may alias the header. A local that is
    /// not holding a list yet reads as zero rather than through null; the loop could not read it either.
    /// </summary>
    private void EmitHoistedLengths(int header)
    {
        foreach (CLoopFacts.Loop loop in _loops.Loops)
        {
            if (loop.Header != header)
                continue;
            if (loop.AppendTarget is { } target)
            {
                // The list an append loop fills: its header in registers until the loop is left.
                string list = AppendName(loop);
                Declare(list, "FrogletList *", owned: false);
                Declare(list + "_n", "int64_t", owned: false);
                Declare(list + "_cap", "int64_t", owned: false);
                Declare(list + "_items", "void *", owned: false);
                Declare(list + "_added", "bool", owned: false);
                _appendLoops.Add(loop);
                _body.Append("    ").Append(list).Append(" = froglet_as_list(").Append(CTypeNames.LocalName(target)).AppendLine(");");
                _body.Append("    ").Append(list).Append("_n = ").Append(list).AppendLine("->count;");
                _body.Append("    ").Append(list).Append("_cap = ").Append(list).AppendLine("->capacity;");
                _body.Append("    ").Append(list).Append("_items = ").Append(list).AppendLine("->items;");
            }
            foreach (int local in loop.HoistedCounts.Order())
            {
                string name = HoistedCountName(loop, local);
                string value = CTypeNames.LocalName(local);
                Declare(name, "int64_t", owned: false);
                _body.Append("    ").Append(name).Append(" = froglet_is_reference(").Append(value)
                    .Append(") ? froglet_as_list(").Append(value).AppendLine(")->count : 0;");
                string items = HoistedItemsName(loop, local);
                Declare(items, "void *", owned: false);
                _body.Append("    ").Append(items).Append(" = froglet_is_reference(").Append(value)
                    .Append(") ? froglet_as_list(").Append(value).AppendLine(")->items : NULL;");
            }
        }
    }

    /// <summary>
    /// Bumps a list's version after an element write — or, in a calm loop writing a steady list, records that
    /// the bump is owed and pays it once, when the loop is left. Nothing in a calm loop reads a version, and
    /// an iteration outside it compares versions only after the loop has been left, so one bump is
    /// indistinguishable from one per element.
    /// </summary>
    private void EmitTouch(int index, string list, int? loanRoot)
    {
        if (loanRoot is { } local && _loops.InnermostFolding(index, local) is { } loop)
        {
            string flag = TouchFlagName(loop, local);
            Declare(flag, "bool", owned: false);
            _foldedTouches[flag] = local;
            _body.Append("    ").Append(flag).AppendLine(" = true;");
            return;
        }
        _body.Append("    froglet_list_touch(").Append(ListOf(list)).AppendLine(");");
    }

    /// <summary>What a jump from <paramref name="index"/> to <paramref name="target"/> settles for the loops it leaves.</summary>
    private string LoopExitCode(int index, int target, string indent)
    {
        StringBuilder code = new();
        foreach (CLoopFacts.Loop loop in _loops.LeftBy(index, target))
        {
            if (_appendLoops.Contains(loop))
                code.Append(AppendWriteBack(loop, indent));
            foreach (int local in loop.FoldedTouches.Order())
            {
                string flag = TouchFlagName(loop, local);
                Declare(flag, "bool", owned: false);
                _foldedTouches[flag] = local;
                code.Append(indent).Append("if (").Append(flag).Append(") { froglet_list_touch(froglet_as_list(")
                    .Append(CTypeNames.LocalName(local)).Append(")); ").Append(flag).AppendLine(" = false; }");
            }
        }
        return code.ToString();
    }

    /// <summary>
    /// The standard library's List members, emitted natively by name. Their semantics are FletList's, member
    /// by member — `add` and `removeAt` move the version, `clear` only when there was something to clear,
    /// `removeAt` answers FLET3002 out of bounds — because a native list that agreed with the interpreter on
    /// everything except one edge would be worse than one that refused.
    /// </summary>
    private bool TryEmitListMethod(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string name = module.Constants[instruction.Operand].Kind == FletValueKind.String
            ? module.Constants[instruction.Operand].AsString()
            : string.Empty;
        int arguments = instruction.Operand2;
        int receiverDepth = depth - arguments - 1;
        bool nullable = false;
        if (!TryGetListAt(state, receiverDepth, out CValueModel.ListElement? element))
        {
            if (!TryGetNullableListAt(state, receiverDepth, out element))
            {
                if (IsDynamicReceiver(state, receiverDepth))
                    return TryEmitDynamicMethod(index, state, depth, receiverDepth, name, arguments, out reason);
                reason = UnsupportedList($"the method '{name}' on '{Effective(state, receiverDepth).DisplayName}'");
                return false;
            }
            nullable = true;
        }
        if (!TryPeek(state, receiverDepth, out string? list, out reason))
            return false;
        if (nullable)
            EmitNullReceiverCheck(list!, "method", name);

        switch (name, arguments)
        {
            case ("add", 1):
            {
                if (!TryElementValue(state, depth - 1, element!, out string? value, out reason, consumer: index))
                    return false;

                // In an append loop, onto the registers: one compare against the capacity, one store, and the
                // header written only when the array must grow. The list kernel's 300 000 appends went from a
                // store-to-load dependency through list->count every turn to the hand-written loop's shape:
                // 1.01 ms -> 0.49 ms measured by hand, against 0.62–0.65 ms for the hand-written C.
                if (_loops.AppendLoopAt(index) is { } loop && _appendLoops.Contains(loop) &&
                    IsBorrowed(receiverDepth) && _loanRoots.TryGetValue(receiverDepth, out int root) &&
                    root == loop.AppendTarget)
                {
                    string target = AppendName(loop);
                    _body.Append("    if (").Append(target).Append("_n == ").Append(target).AppendLine("_cap) {");
                    _body.Append("        ").Append(target).Append("->count = ").Append(target).AppendLine("_n;");
                    _body.Append("        if (!froglet_list_reserve_one(").Append(target).Append(", status)) goto ")
                        .Append(EpilogueLabel).AppendLine(";");
                    _body.Append("        ").Append(target).Append("_cap = ").Append(target).AppendLine("->capacity;");
                    _body.Append("        ").Append(target).Append("_items = ").Append(target).AppendLine("->items;");
                    _body.AppendLine("    }");
                    _body.Append("    ((").Append(element!.CType).Append(" *)").Append(target).Append("_items)[")
                        .Append(target).Append("_n++] = ").Append(ElementWrite(element, value!)).AppendLine(";");
                    _body.Append("    ").Append(target).AppendLine("_added = true;");
                    ForgetSlot(receiverDepth);
                    return true;
                }
                _body.Append("    if (!froglet_list_reserve_one(").Append(ListOf(list!)).Append(", status)) goto ")
                    .Append(EpilogueLabel).AppendLine(";");
                _body.Append("    ").Append(Items(list!, element!)).Append('[').Append(ListOf(list!)).Append("->count++] = ")
                    .Append(ElementWrite(element!, value!)).AppendLine(";");
                _body.Append("    froglet_list_touch(").Append(ListOf(list!)).AppendLine(");");
                ForgetSlot(receiverDepth);
                return true;
            }

            case ("clear", 0):
                _body.Append(element!.HoldsReferences ? "    froglet_list_clear_references(" : "    froglet_list_clear(")
                    .Append(ListOf(list!)).AppendLine(");");
                ForgetSlot(receiverDepth);
                return true;

            // FletList.Truncate, and resize's appends after it: FLET3002 for a length outside 0 to Array.MaxLength,
            // the version moved once by a truncation and once per value appended.
            case ("truncate", 1) or ("resize", 2):
            {
                // Any integer width converts to Int as the virtual machine reads it: a CULong length is checked.
                int lengthDepth = receiverDepth + 1;
                IlValueType lengthType = Effective(state, lengthDepth);
                string? length = null;
                if (NumericShape(CValueModel.TryGetCType(module, lengthType)) is not { Integer: true } lengthShape ||
                    !TryPeek(state, lengthDepth, out string? raw, out reason) ||
                    !TryConvert(raw!, lengthType, IntegerType, out length, out reason))
                {
                    reason ??= UnsupportedList($"{name} with a length that is not statically an integer");
                    return false;
                }
                string? fill = null;
                if (name == "resize" &&
                    !TryElementValue(state, depth - 1, element!, out fill, out reason, consumer: index))
                    return false;
                // Only the half of the check the length's own type can fail: an unsigned length is never negative,
                // and one narrower than 32 bits never exceeds the bound, and a C compiler with -Wtype-limits
                // refuses a comparison that is always false (a CULong is 32 bits on Windows).
                List<string> outOfRange = [];
                if (lengthShape.Signed)
                    outOfRange.Add($"{length} < 0");
                if (lengthShape.Bits >= 32)
                    outOfRange.Add($"{length} > INT64_C({Array.MaxLength})");
                if (outOfRange.Count > 0)
                {
                    _body.Append("    if (").Append(string.Join(" || ", outOfRange)).AppendLine(") {");
                    _body.Append("        froglet_fail(status, FROGLET_LIST_REMOVE_INDEX, \"").Append(name)
                        .Append(" expects a length from 0 to ").Append(Array.MaxLength).AppendLine(".\");");
                    _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                    _body.AppendLine("    }");
                }
                _body.Append("    if (").Append(ListOf(list!)).Append("->count > ").Append(length).AppendLine(") {");
                if (element!.HoldsReferences)
                {
                    _body.Append("        for (int64_t flet_tr = ").Append(length).Append("; flet_tr < ")
                        .Append(ListOf(list!)).AppendLine("->count; flet_tr++)");
                    _body.Append("            froglet_release(&((FrogletValue *)").Append(ListOf(list!))
                        .AppendLine("->items)[flet_tr]);");
                }
                _body.Append("        ").Append(ListOf(list!)).Append("->count = ").Append(length).AppendLine(";");
                _body.Append("        froglet_list_touch(").Append(ListOf(list!)).AppendLine(");");
                _body.AppendLine("    }");
                if (fill is not null)
                {
                    _body.Append("    while (").Append(ListOf(list!)).Append("->count < ").Append(length).AppendLine(") {");
                    _body.Append("        if (!froglet_list_reserve_one(").Append(ListOf(list!)).Append(", status)) goto ")
                        .Append(EpilogueLabel).AppendLine(";");
                    _body.Append("        ").Append(Items(list!, element)).Append('[').Append(ListOf(list!))
                        .Append("->count++] = ").Append(ElementWrite(element, fill)).AppendLine(";");
                    _body.Append("        froglet_list_touch(").Append(ListOf(list!)).AppendLine(");");
                    _body.AppendLine("    }");
                }
                ForgetSlot(receiverDepth);
                return true;
            }

            case ("removeAt", 1):
            {
                if (CValueModel.TryGetCType(module, Effective(state, depth - 1)) != "int64_t" ||
                    !TryPeek(state, depth - 1, out string? position, out reason))
                {
                    reason ??= UnsupportedList("removeAt with an index that is not statically an Int");
                    return false;
                }
                string slot = EmitListSlot(index, list!, position!, "FROGLET_LIST_REMOVE_INDEX",
                    "removeAt index must be within the List bounds.");
                return TryEmitListRemoval(index, receiverDepth, list!, slot, element!, out reason);
            }

            case ("pop", 0):
            {
                // FletList's pop: FLET2507 on an empty list, else removeAt(count - 1).
                _body.Append("    if (").Append(ListOf(list!)).AppendLine("->count == 0) {");
                _body.AppendLine("        froglet_fail(status, FROGLET_LIST_EMPTY, \"pop() requires a non-empty List.\");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                string slot = $"g{index}";
                Declare(slot, "int64_t", owned: false);
                _body.Append("    ").Append(slot).Append(" = ").Append(ListOf(list!)).AppendLine("->count - 1;");
                return TryEmitListRemoval(index, receiverDepth, list!, slot, element!, out reason);
            }

            // StandardFletModule.ListJoin: froglet_text_join sizes the result, allocates it once and copies each
            // piece into it. A list of scalars holds no String, so only a list of references can be joined.
            case ("join", 0 or 1) when element!.HoldsReferences:
            {
                string separator = "froglet_from_text(&froglet_empty_text)";
                if (arguments == 1)
                {
                    if (TryTextArgument(state, depth - 1, "join expects a String separator.", out reason) is not { } given)
                        return false;
                    separator = given;
                }
                return TryStoreOwnedCall(index, receiverDepth,
                    $"froglet_text_join({ListOf(list!)}, {separator}, {TextTarget(index, receiverDepth)}, status)",
                    out reason);
            }

            case ("contains" or "indexOf", 1) when !element!.IsRecord:
            {
                if (!TryElementValue(state, depth - 1, element, out string? value, out reason, consumer: index))
                    return false;
                string? search = element.HoldsReferences
                    ? $"froglet_list_index_of_value({ListOf(list!)}, {value})"
                    : $"froglet_list_index_of_{CValueModel.ScalarSuffix(element.CType)!}({ListOf(list!)}, {value})";
                // native-objects: an `equals` hook in the unit is run by the search, as FletList's Equals runs it.
                if (element.HoldsReferences && HasEqualityHooks &&
                    !TryEmitHookedIndexOf(index, ListOf(list!), value!, out search, out reason))
                    return false;
                ForgetSlot(receiverDepth);
                return name == "contains"
                    ? TryStore(index, receiverDepth, $"({search} >= 0)", IlValueType.Boolean, owned: false, out reason)
                    : TryStore(index, receiverDepth, search!, IntegerType, owned: false, out reason);
            }

            // FletListSort's merge sort, comparator calls and failures included (froglet_list_sort).
            case ("sort", 0 or 1):
            {
                string compare = "froglet_null()";
                if (arguments == 1)
                {
                    if (!TryPeek(state, depth - 1, out string? function, out reason) ||
                        !TryConvert(function!, Effective(state, depth - 1), IlValueType.Dynamic, out string? boxed,
                            out reason))
                    {
                        return false;
                    }
                    compare = boxed!;
                }
                _body.Append("    froglet_list_sort(").Append(list!).Append(", ").Append(compare).Append(", ")
                    .Append(arguments == 1 ? "true" : "false").AppendLine(", status);");
                EmitStatusCheck();
                ForgetSlot(receiverDepth);
                return true;
            }

            default:
                reason = UnsupportedList($"the method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Virtual records
    // ---------------------------------------------------------------------------------------------------

    private void SetVirtualSlot(int depth, VirtualRecord virtualRecord)
    {
        _virtualSlots[depth] = virtualRecord;
        SetBorrowed(depth, false);
        _scalarSlots.Remove(depth);
    }

    private void PruneAbove(int stackCount)
    {
        foreach (int depth in _virtualSlots.Keys.Where(depth => depth >= stackCount).ToList())
            _virtualSlots.Remove(depth);
        foreach (int depth in _scalarSlots.Keys.Where(depth => depth >= stackCount).ToList())
            _scalarSlots.Remove(depth);
        foreach (int depth in _virtualReferences.Keys.Where(depth => depth >= stackCount).ToList())
            _virtualReferences.Remove(depth);
        ForgetObjectSlotsFrom(stackCount); // native-objects
    }

    /// <summary>
    /// Writes one field of a typed record — into a virtual's variable or a real cell's member — from the
    /// value at <paramref name="valueDepth"/>.
    /// </summary>
    /// <remarks>
    /// A value that is already the field's own scalar type cannot fail the field's contract, so it is simply
    /// assigned. A dynamic value can, and the check is the virtual machine's, with its code: an earlier
    /// version unboxed straight away and reported a wrong kind as FLET9031 where the interpreter says
    /// FLET2005 — found while writing this, and pinned by a test since.
    /// </remarks>
    private bool TryEmitTypedFieldWrite(int recordId, int fieldIndex, string target, FlowState state,
        int valueDepth, IlValueType declared, out FletCFallbackReason? reason)
    {
        IlValueType valueType = Effective(state, valueDepth);
        if (InlineFieldRecord(recordId, fieldIndex) is { } inlineRecord)
            return TryEmitInlineFieldWrite(recordId, fieldIndex, inlineRecord, target, state, valueDepth, out reason);
        if (!TryPeek(state, valueDepth, out string? value, out reason))
            return false;

        if (IsDynamicValue(valueType))
        {
            _body.Append("    if (!froglet_check_accepts(&").Append(CValueModel.RecordDefinitionName(recordId))
                .Append("_fields[").Append(fieldIndex).Append("], ").Append(value).AppendLine(")) {");
            _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"A record field rejected a value.\");");
            _body.AppendLine();
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        if (!TryConvert(value!, valueType, declared, out string? converted, out reason))
            return false;
        _body.Append("    ").Append(target).Append(" = ").Append(converted).AppendLine(";");
        return true;
    }

    /// <summary>Allocates a real cell for a virtual record and fills it, into <paramref name="target"/>.</summary>
    private void EmitMaterialisation(string target, VirtualRecord virtualRecord)
    {
        _body.Append("    froglet_move(&").Append(target).Append(", froglet_record_new_bare(&")
            .Append(CValueModel.RecordDefinitionName(virtualRecord.RecordId)).AppendLine(", status));");
        EmitStatusCheck();
        for (int field = 0; field < virtualRecord.FieldVariables.Length; field++)
        {
            _body.Append("    ((").Append(CValueModel.RecordCellName(virtualRecord.RecordId))
                .Append(" *)froglet_as_record(").Append(target).Append("))->")
                .Append(CValueModel.RecordFieldName(field)).Append(" = ")
                .Append(virtualRecord.FieldVariables[field]).AppendLine(";");
        }
        _usedRecords.Add(virtualRecord.RecordId);
    }

    private void MaterialiseSlot(int depth)
    {
        if (!_virtualSlots.Remove(depth, out VirtualRecord? virtualRecord))
            return;
        string slot = CTypeNames.StackName(depth, "FrogletValue", owned: true);
        Declare(slot, "FrogletValue", owned: true);
        EmitMaterialisation(slot, virtualRecord);
        SetBorrowed(depth, false);
    }

    private void MaterialiseLocal(int local)
    {
        if (!_virtualLocals.Remove(local, out VirtualRecord? virtualRecord))
            return;
        string name = CTypeNames.LocalName(local);
        Declare(name, "FrogletValue", owned: !IsParameterSlot(name));
        EmitMaterialisation(name, virtualRecord);
    }

    /// <summary>
    /// Brings every slot into the shape all paths into <paramref name="target"/> agree on: nothing virtual
    /// that the target still needs, nothing borrowed, no box deferred. A virtual local the target does not
    /// read is left alone — materialising it would allocate for a value nobody will look at, and on a loop
    /// back edge that is an allocation per iteration.
    /// </summary>
    private bool TryNormaliseAtBoundary(FlowState state, int target, out FletCFallbackReason? reason,
        int? survivingDepth = null)
    {
        reason = null;
        // Only the slots that survive the edge are brought into shape. A conditional jump consumes its
        // condition, and boxing that boolean on its way out — as the first version did — left the jump with
        // a dynamic value to test instead of the bool it had a moment before.
        int surviving = survivingDepth ?? state.Stack.Count;
        if (!TryNormaliseObjectSlots(state, target, surviving, out reason)) // native-objects
            return false;
        Dictionary<int, IndexReference> carriedRefs = _virtualReferences.Where(entry => entry.Key < surviving)
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        if (carriedRefs.Count > 0 && _enteredLabels.Contains(target))
        {
            reason = UnsupportedList("an index reference held across a jump");
            return false;
        }
        if (!_edgeVirtualReferences.TryGetValue(target, out List<Dictionary<int, IndexReference>>? refEdges))
            _edgeVirtualReferences[target] = refEdges = [];
        refEdges.Add(carriedRefs);
        foreach (int depth in _virtualSlots.Keys.Where(depth => depth < surviving).Order().ToList())
            MaterialiseSlot(depth);
        for (int local = 0; local < _function.LocalCount; local++)
        {
            if (!_liveness.IsLiveIn(target, local))
                continue;

            if (_carried.Contains((target, local)))
            {
                // Carried into the target as join variables, so it must arrive as a virtual of its record.
                // If it does not, the assumption was wrong for this pair: it is recorded, the function is
                // emitted again without it, and this emission is discarded — the materialisation below only
                // keeps the code it produces well-formed until then.
                int expected = TryGetCarriedRecord(module, typed, local);
                if (_virtualLocals.TryGetValue(local, out VirtualRecord? arriving) && arriving.RecordId == expected)
                    continue;
                CarriedFailures.Add((target, local));
            }

            if (_virtualLocals.ContainsKey(local))
                MaterialiseLocal(local);
        }

        MaterialiseBorrowedSlots(state, surviving);
        int targetOffset = target - _function.EntryPoint;
        if (targetOffset >= 0 && targetOffset < typed.States.Length &&
            typed.States[targetOffset] is { } targetState)
        {
            for (int depth = 0; depth < surviving && depth < state.Stack.Count && depth < targetState.Stack.Count; depth++)
            {
                IlValueType fromType = state.Stack[depth];
                IlValueType toType = targetState.Stack[depth];
                if (fromType == toType)
                    continue;
                if (CValueModel.TryGetCType(module, fromType) is not { } fromC ||
                    CValueModel.TryGetCType(module, toType) is not { } toC ||
                    string.Equals(fromC, toC, StringComparison.Ordinal))
                    continue;
                string fromSlot = CTypeNames.StackName(depth, fromC, owned: true);
                string toSlot = CTypeNames.StackName(depth, toC, owned: true);
                Declare(fromSlot, fromC, owned: fromC == "FrogletValue");
                if (!TryConvert(fromSlot, fromType, toType, out string? converted, out reason))
                    return false;
                StoreInto(toSlot, toType, converted!, owned: false, movedFrom: null);
                if (ConversionCanFail(fromType, toType))
                    EmitStatusCheck();
            }
        }
        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Scalars and arithmetic
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>TypeIs</c> on a dynamic value: the contract test <see cref="TryEmitTypeCheck"/> makes, answered as a Bool
    /// instead of failing. This is the test a run-time overload choice is built from (FROGLET_SPEC.md §10). A value
    /// whose type is already concrete is left to the interpreter, which knows its class hierarchy.
    /// </summary>
    private bool TryEmitAppendChildren(FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryStandardArgument(state, depth - 2, IlValueType.Dynamic, out string? target, out reason) ||
            !TryStandardArgument(state, depth - 1, IlValueType.Dynamic, out string? value, out reason))
            return false;
        _body.Append("    froglet_list_append_children(").Append(target).Append(", ").Append(value)
            .AppendLine(", status);");
        EmitStatusCheck();
        ForgetSlot(depth - 2);
        ForgetSlot(depth - 1);
        return true;
    }

    private bool TryEmitTypeTest(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expectedName = module.Constants[instruction.Operand].AsString();
        IlValueType sourceType = Effective(state, depth - 1);
        if (IsDynamicValue(sourceType) && FletTypeFacts.IsFutureTypeName(expectedName.TrimEnd('?')))
        {
            if (!TryDynamicOperand(state, depth - 1, out string? subject, out reason))
                return false;
            string test = expectedName.EndsWith('?')
                ? $"(froglet_is_future({subject}) || {subject}.kind == FROGLET_NULL)"
                : $"froglet_is_future({subject})";
            return TryStore(index, depth - 1, test, IlValueType.Boolean, owned: false, out reason);
        }
        if (IsDynamicValue(sourceType) && TryRenderBareKindTest(expectedName, out string? kindExpr))
        {
            if (!TryDynamicOperand(state, depth - 1, out string? subject, out reason))
                return false;
            string test = expectedName.EndsWith('?')
                ? $"({subject}.kind == {kindExpr} || {subject}.kind == FROGLET_NULL)"
                : $"({subject}.kind == {kindExpr})";
            return TryStore(index, depth - 1, test, IlValueType.Boolean, owned: false, out reason);
        }
        if (!IsDynamicValue(sourceType) || checkTable(expectedName) is not { } table)
        {
            reason = FletCFallbackReason.UnsupportedOpCode(OpCode.TypeIs);
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        return TryStore(index, depth - 1, $"froglet_check_accepts(&{table}, {value})", IlValueType.Boolean,
            owned: false, out reason);
    }

    private static bool TryRenderBareKindTest(string expectedName, out string? kind)
    {
        string bare = expectedName.EndsWith('?') ? expectedName[..^1] : expectedName;
        kind = bare switch
        {
            FletTypeFacts.List => "FROGLET_LIST",
            FletTypeFacts.Map => "FROGLET_MAP",
            FletTypeFacts.Set => "FROGLET_SET",
            FletTypeFacts.Deque => "FROGLET_DEQUE",
            FletTypeFacts.PriorityQueue => "FROGLET_PRIORITY_QUEUE",
            FletTypeFacts.PersistentList => "FROGLET_PERSISTENT_LIST",
            FletTypeFacts.PersistentMap => "FROGLET_PERSISTENT_MAP",
            FletTypeFacts.SortedSet => "FROGLET_SORTED_SET",
            FletTypeFacts.SortedMap => "FROGLET_SORTED_MAP",
            FletTypeFacts.SlotMap => "FROGLET_SLOT_MAP",
            "Function" => "FROGLET_FUNCTION",
            _ => null
        };
        return kind is not null;
    }

    /// <summary>
    /// The check of a nullable collection narrowed to its own type (`List&lt;T&gt;?` to `List&lt;T&gt;`, the same for a
    /// map): both are held as the same FrogletValue, so only null can fail, with the virtual machine's FLET2005.
    /// </summary>
    private void EmitNullContractFailure(string value, string expectedName)
    {
        _body.Append("    if (").Append(value).AppendLine(".kind == FROGLET_NULL) {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
            .Append(module.GetDisplayTypeName(expectedName).Replace("\"", "\\\"", StringComparison.Ordinal))
            .AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    /// <summary>
    /// Whether two spellings name one type: records written by their display name on one side and by their runtime
    /// key (`record:23:41Doc.in.engine`, between the control characters U+001F and U+001E) or through a module
    /// alias (`nm.NodeCall`) on the other. Every name that resolves to a record is replaced by that record's index,
    /// so two records of one name in two modules stay two types.
    /// </summary>
    private bool SameTypeIgnoringRecordKeys(string left, string right)
    {
        string Normalize(string name) =>
            System.Text.RegularExpressions.Regex.Replace(name.Replace(" ", "", StringComparison.Ordinal),
                @"\x1F?record:\d+:\d+\x1E?[A-Za-z_][A-Za-z0-9_.]*|[A-Za-z_][A-Za-z0-9_.]*",
                match => CValueModel.TryResolveRecordId(module, match.Value, out int record)
                    ? $"#record{record}"
                    : match.Value);
        return string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
    }

    private bool TryEmitTypeCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expectedName = module.Constants[instruction.Operand].AsString();
        IlValueType sourceType = Effective(state, depth - 1);

        if (!TypedBytecodeLowerer.TryMapType(expectedName, out IlValueType expected) || expected.IsVoid)
        {
            reason = FletCFallbackReason.UnsupportedType(expectedName, "type check target");
            return false;
        }
        if (IsDynamicValue(sourceType) && TryEmitFutureCheck(expectedName, state, depth, out reason) is { } futureCheck)
            return futureCheck;

        // The null constant against a nullable contract passes whatever the contract's type: no table is needed,
        // even for a type the native runtime cannot test (`Map<String, Item>?`, a record field given null). So does a
        // typed list or map against its own nullable type (`Map<String, Item>` into a `Map<String, Item>?` field): same
        // layout, and not null.
        if (expectedName.EndsWith('?') &&
            (state.Stack[depth - 1].IsNull ||
             sourceType.DynamicTypeName is { } staticName && !staticName.EndsWith('?') &&
             (CValueModel.TryGetListElement(module, staticName) is not null ||
              CValueModel.TryGetMapLayout(module, staticName) is not null) &&
             module.GetDisplayTypeName(staticName) == module.GetDisplayTypeName(expectedName[..^1]) ||
             // The same nullable collection type under its two spellings (`Map<String, Doc>?`, read from a field,
             // against the contract `Map<String, record:23:41Doc.in.engine>?`): null or the same collection.
             sourceType.DynamicTypeName is { Length: > 1 } nullableName && nullableName.EndsWith('?') &&
             (FletTypeFacts.IsListType(nullableName[..^1]) || FletTypeFacts.IsMapType(nullableName[..^1])) &&
             SameTypeIgnoringRecordKeys(nullableName, expectedName)))
        {
            if (!TryPeek(state, depth - 1, out string? nullValue, out reason))
                return false;
            return TryStore(index, depth - 1, nullValue!, sourceType, owned: false, out reason);
        }

        // A list checked against the list type it already is: the elements are stored by that type, so the
        // check cannot fail. A value whose type is only known at runtime (a field's, a join of one) is tested
        // below as any dynamic value is, the list's layout against the contract's (FROGLET_CHECK_COLLECTION).
        // Anything else would need the elements inspected at runtime, which is not here.
        if (CValueModel.TryGetListElement(module, expectedName) is { } expectedList)
        {
            // The nullable form of that list type — `List<T>?` narrowed to `List<T>` — is held the same way, a
            // FrogletValue that is null or the list, so its check is only the null test, failing with the
            // virtual machine's FLET2005.
            string? sourceName = sourceType.DynamicTypeName;
            bool nullableSource = sourceName is { Length: > 1 } && sourceName.EndsWith('?') &&
                !expectedName.EndsWith('?');
            CValueModel.ListElement? sourceList =
                CValueModel.TryGetListElement(module, nullableSource ? sourceName![..^1] : sourceName);
            if (sourceList is not null &&
                sourceList.CType == expectedList.CType &&
                // native-strings-maps: the gradual List and a typed list of references are both lists of
                // FrogletValue, so they share the exact same runtime layout.
                (CValueModel.IsBareList(sourceList) == CValueModel.IsBareList(expectedList) ||
                 (sourceList.HoldsReferences && !sourceList.IsRecord && expectedList.HoldsReferences && !expectedList.IsRecord)) &&
                // The same list type, whichever spelling of its element each side carries (`Diag`, the runtime key
                // `record:2:2Diag`): a list of references is one C type for every element type.
                (!nullableSource || module.GetDisplayTypeName(sourceName![..^1]) == module.GetDisplayTypeName(expectedName) ||
                 SameTypeIgnoringRecordKeys(sourceName![..^1], expectedName)))
            {
                if (nullableSource)
                {
                    if (!TryPeek(state, depth - 1, out string? list, out reason))
                        return false;
                    EmitNullContractFailure(list!, expectedName);
                }
                return true;
            }
            if (CValueModel.IsBareList(sourceList) && expectedList.CType is "int64_t" or "bool" or "double" &&
                IsFreshParallelList(index))
            {
                if (!TryPeek(state, depth - 1, out string? values, out reason))
                    return false;
                UseList(expectedList);
                return TryStoreOwnedCall(index, depth - 1,
                    $"froglet_parallel_result({ListOf(values!)}, &{expectedList.DefinitionName}, status)", out reason);
            }
            if (sourceList is not null || !IsDynamicValue(sourceType))
            {
                reason = UnsupportedList($"a runtime check against '{expectedName}' of a '{sourceType.DisplayName}'");
                return false;
            }
        }

        // A dynamic value against a record contract is a real test, not a conversion, and the virtual
        // machine performs it even when the static type looks sufficient. Both spellings of a record's name
        // are accepted here — the runtime key a contract carries and the display name the lowering uses for
        // a slot — because missing one would silently skip a check the interpreter makes.
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(expectedName);
        int expectedRecord = resolved.Shape is FletRuntimeTypeCheck.Kind.Record
            ? CValueModel.IndexOfRecord(module, resolved.Record!)
            : CValueModel.TryResolveRecordByDisplayName(module, expectedName, out int named) ? named : -1;
        if (expectedRecord >= 0)
        {
            // A virtual knows its record exactly, so checking it against that same record is a no-op.
            if (_virtualSlots.TryGetValue(depth - 1, out VirtualRecord? subjectVirtual) &&
                subjectVirtual.RecordId == expectedRecord)
            {
                return true;
            }

            if (!TryPeek(state, depth - 1, out string? subject, out reason))
                return false;
            if (!TryGetRecord(expectedRecord, out FletRecordDefinition? expectedDefinition, out reason))
                return false;

            EmitUncheckedReceiverCheck(subject!, expectedRecord, expectedDefinition!.Name);
            return true;
        }

        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;

        // A dynamic value is really tested, as the virtual machine tests it, and the failure is the same
        // FLET2005. A value that already has a concrete type cannot fail its own contract, so there the
        // opcode is only the conversion that follows.
        if (IsDynamicValue(sourceType))
        {
            if (checkTable(expectedName) is not { } table)
            {
                reason = FletCFallbackReason.UnsupportedType(expectedName,
                    $"runtime type check of a '{sourceType.DisplayName}'");
                return false;
            }

            _body.Append("    if (!froglet_check_accepts(&").Append(table).Append(", ").Append(value)
                .AppendLine(")) {");
            _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
                .Append(module.GetDisplayTypeName(expectedName).Replace("\"", "\\\"", StringComparison.Ordinal))
                .AppendLine("'.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        // The opcode leaves the checked value typed as the contract, so the conversion is part of it: on a
        // dynamic source that is the kind-checked read, and the slot it lands in is a different one.
        return TryStore(index, depth - 1, value!, sourceType, owned: false, out reason);
    }

    private bool TryEmitLoadConstant(int index, Instruction instruction, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        FletValue constant = module.Constants[instruction.Operand];
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryRenderLiteral(constant, pushed, out string? literal))
        {
            reason = FletCFallbackReason.UnsupportedType(
                pushed.DisplayName, $"constant of kind {constant.Kind}");
            return false;
        }

        return TryStore(index, depth, literal!, pushed, owned: false, out reason);
    }

    private bool TryEmitArithmetic(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        string helper = instruction.OpCode switch
        {
            OpCode.Add => "add",
            OpCode.Subtract => "sub",
            OpCode.Multiply => "mul",
            OpCode.Divide => "div",
            _ => "rem"
        };

        // Arithmetic on dynamic values — which is what reading a record field gives — goes through the
        // runtime, where the virtual machine's promotion and overflow rules live. The operands are boxed
        // first if either arrived typed, so the one implementation of those rules sees both.
        if (IsDynamicValue(pushed))
        {
            IlValueType dynamic = IlValueType.FromDynamic(FletTypeFacts.Any);
            if (!TryPeek(state, depth - 2, out string? dynamicLeft, out reason) ||
                !TryPeek(state, depth - 1, out string? dynamicRight, out reason))
                return false;

            // Both operands already a scalar of the same type: the arithmetic is done on them and the
            // result boxed once, rather than boxing both to call a helper whose first act is to unbox them.
            // The rules are the same either way — the runtime's dynamic path on two Integers is the checked
            // integer path, and on two Floats the floating one.
            string? operandCType = CValueModel.TryGetCType(module, Effective(state, depth - 2));
            if (operandCType is not null &&
                operandCType == CValueModel.TryGetCType(module, Effective(state, depth - 1)) &&
                CValueModel.TryGetHelperSuffix(operandCType) is { } typedSuffix)
            {
                bool plainOperator = CValueModel.IsFloatingPoint(operandCType) && instruction.OpCode is
                    OpCode.Add or OpCode.Subtract or OpCode.Multiply;
                if (!plainOperator)
                    return TryEmitCheckedInteger(index, depth, helper, typedSuffix, operandCType, dynamicLeft!,
                        dynamicRight!, Effective(state, depth - 2), out reason);
                // A floating +, - or * cannot fail, and the status load after it is not free: it is memory the
                // element stores may alias, so clang keeps it in every iteration of the loop.
                string typed = $"{dynamicLeft} {(instruction.OpCode == OpCode.Add ? "+" :
                    instruction.OpCode == OpCode.Subtract ? "-" : "*")} {dynamicRight}";
                return TryStore(index, depth - 2, typed, Effective(state, depth - 2), owned: false, out reason);
            }
            if (!TryConvert(dynamicLeft!, Effective(state, depth - 2), dynamic, out string? boxedLeft, out reason) ||
                !TryConvert(dynamicRight!, Effective(state, depth - 1), dynamic, out string? boxedRight, out reason))
                return false;

            string scratch = Scratch(depth - 2);
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_dyn_").Append(helper)
                .Append('(').Append(boxedLeft).Append(", ").Append(boxedRight).AppendLine(", status));");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, depth - 2, scratch, out reason);
        }

        string? pushedCType = CValueModel.TryGetCType(module, pushed);
        if (NumericShape(pushedCType) is { Integer: true } && pushedCType != "int64_t")
        {
            pushed = IntegerType;
            pushedCType = "int64_t";
        }
        if (CValueModel.TryGetHelperSuffix(pushedCType) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "arithmetic result");
            return false;
        }
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        if (!TryConvert(left!, Effective(state, depth - 2), pushed, out string? leftValue, out reason) ||
            !TryConvert(right!, Effective(state, depth - 1), pushed, out string? rightValue, out reason))
            return false;

        // Floating point addition, subtraction and multiplication cannot fail, so they are emitted as plain
        // operators; division and remainder are errors on zero in Froglet rather than infinities, which is
        // why those two go through the runtime on every type.
        if (CValueModel.IsFloatingPoint(pushedCType) && instruction.OpCode is
                OpCode.Add or OpCode.Subtract or OpCode.Multiply)
        {
            string @operator = instruction.OpCode switch
            {
                OpCode.Add => "+",
                OpCode.Subtract => "-",
                _ => "*"
            };
            return TryStore(index, depth - 2, $"{leftValue} {@operator} {rightValue}", pushed,
                owned: false, out reason);
        }

        // native-objects: a loop counter's `i += 1` under its own `i < bound` test cannot overflow.
        if (instruction.OpCode == OpCode.Add && suffix == "i64" && IsSafeIncrement(index))
            return TryStore(index, depth - 2, $"({leftValue} + {rightValue})", pushed, owned: false, out reason);
        // An operation whose operands' intervals keep the result inside Int64 needs no overflow test (CRangeFacts).
        if (suffix == "i64" && UncheckedIntegerOperator(index, instruction.OpCode) is { } plain)
            return TryStore(index, depth - 2, $"({leftValue} {plain} {rightValue})", pushed, owned: false, out reason);
        return TryEmitCheckedInteger(index, depth, helper, suffix, pushedCType!, leftValue!, rightValue!, pushed,
            out reason);
    }

    /// <summary>
    /// Checked integer arithmetic into the slot at <c>depth - 2</c>. +, - and * branch on the overflow flag the
    /// runtime's <c>froglet_try_*</c> answers, rather than storing and then reloading <c>status-&gt;code</c>:
    /// that load is memory any store may alias, so clang keeps it after every operation of a loop. Division and
    /// remainder by an Int literal other than 0 and -1 cannot fail at all, so they are the C operator; every
    /// other division keeps the runtime's helper, which owns the zero and <c>MIN / -1</c> rules.
    /// </summary>
    private bool TryEmitCheckedInteger(int index, int depth, string helper, string suffix, string cType,
        string left, string right, IlValueType type, out FletCFallbackReason? reason)
    {
        if (helper is "add" or "sub" or "mul")
        {
            string result = $"flet_o{depth - 2}_{suffix}";
            Declare(result, cType, owned: false);
            _body.Append("    ");
            // In a versioned loop, an `i + k` or an invariant `row * n` its guard proved in range: plain C in the
            // fast copy.
            if (suffix == "i64" && FastOffsetToken(index) is { } fast)
                _body.Append("if (").Append(fast).Append(") ").Append(result).Append(" = ").Append(left)
                    .Append(helper switch { "add" => " + ", "sub" => " - ", _ => " * " }).Append(right)
                    .Append("; else ");
            _body.Append("if (!froglet_try_").Append(helper).Append('_').Append(suffix).Append('(').Append(left)
                .Append(", ").Append(right).Append(", &").Append(result).Append(", status)) goto ")
                .Append(EpilogueLabel).AppendLine(";");
            return TryStore(index, depth - 2, result, type, owned: false, out reason);
        }
        if (suffix == "i64" && IsHarmlessIntegerDivisor(index))
            return TryStore(index, depth - 2, $"({left} {(helper == "div" ? "/" : "%")} {right})", type,
                owned: false, out reason);
        if (!TryStore(index, depth - 2, $"froglet_{helper}_{suffix}({left}, {right}, status)", type, owned: false,
                out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// Whether the divisor of the Divide or Remainder at <paramref name="index"/> is the Int literal pushed just
    /// before it, and is neither 0 (an error) nor -1 (<c>MIN / -1</c> overflows, and <c>MIN % -1</c> is undefined
    /// in C). No jump may land on the operation, or the divisor could come from another path.
    /// </summary>
    private bool IsHarmlessIntegerDivisor(int index) =>
        index - 1 >= _function.EntryPoint && !_labels.Contains(index) &&
        module.Instructions[index - 1] is { OpCode: OpCode.LoadConstant } constant &&
        module.Constants[constant.Operand] is { Kind: Runtime.FletValueKind.Integer } divisor &&
        divisor.AsInteger() is not (0 or -1);

    private static readonly IlValueType FloatType = IlValueType.FromDynamic(FletTypeFacts.Float);

    /// <summary>Widens an exact-width scalar to the runtime's <c>int64_t</c> or <c>double</c>, in place.</summary>
    private void WidenExactWidth(ref string? expression, ref IlValueType type)
    {
        if (CValueModel.WidenedCType(CValueModel.TryGetCType(module, type)) is not { } wide)
            return;
        expression = $"(({wide})({expression}))";
        type = wide == "double" ? FloatType : IntegerType;
    }

    private bool TryEmitNegate(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        if (IsDynamicValue(pushed))
        {
            if (!TryPeek(state, depth - 1, out string? dynamicSource, out reason))
                return false;
            if (!TryConvert(dynamicSource!, Effective(state, depth - 1),
                    IlValueType.FromDynamic(FletTypeFacts.Any), out string? boxed, out reason))
                return false;

            string scratch = Scratch(depth - 1);
            _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_dyn_neg(")
                .Append(boxed).AppendLine(", status));");
            EmitStatusCheck();
            return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
        }

        string? negateCType = CValueModel.TryGetCType(module, pushed);
        if (CValueModel.TryGetHelperSuffix(negateCType) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "negation");
            return false;
        }
        if (!TryPeek(state, depth - 1, out string? source, out reason))
            return false;
        if (!TryConvert(source!, Effective(state, depth - 1), pushed, out string? value, out reason))
            return false;

        if (CValueModel.IsFloatingPoint(negateCType))
            return TryStore(index, depth - 1, $"-{value}", pushed, owned: false, out reason);

        if (!TryStore(index, depth - 1, $"froglet_neg_{suffix}({value}, status)", pushed,
                owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    private bool TryEmitComparison(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType leftType = Effective(state, depth - 2);
        IlValueType rightType = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;

        // An exact-width operand is compared as the Integer or Float the virtual machine holds it as.
        // Converting the other operand to its width instead would range-check a value the comparison only
        // reads — `color.r < 300` would fail where the interpreter answers true.
        WidenExactWidth(ref left, ref leftType);
        WidenExactWidth(ref right, ref rightType);

        // A dynamic value against an Int or a Float compares as the virtual machine does, by the value's own kind:
        // an Any holding 2.5 against 2 is 2.5 > 2 there, never 2.5 unboxed as an Int (FLET9031).
        if (IsDynamicValue(leftType) != IsDynamicValue(rightType))
        {
            bool leftDynamic = IsDynamicValue(leftType);
            string? staticCType = CValueModel.TryGetCType(module, leftDynamic ? rightType : leftType);
            if (staticCType is "int64_t" or "double")
            {
                string boxed = staticCType == "int64_t"
                    ? $"froglet_from_i64({(leftDynamic ? right : left)})"
                    : $"froglet_from_f64({(leftDynamic ? right : left)})";
                if (leftDynamic)
                    right = boxed;
                else
                    left = boxed;
                leftType = rightType = IlValueType.Dynamic;
            }
        }

        // Two dynamic values compare structurally, which for records means definition by reference then
        // field by field — the virtual machine's own rule, rendered in C rather than restated.
        if (IsDynamicValue(leftType) && IsDynamicValue(rightType))
        {
            if (instruction.OpCode is OpCode.Equal or OpCode.NotEqual)
            {
                string call = $"froglet_equals({left}, {right})";
                return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? call : $"!{call}",
                    IlValueType.Boolean, owned: false, out reason);
            }

            string ordering = instruction.OpCode switch
            {
                OpCode.Less => "less",
                OpCode.LessOrEqual => "less_or_equal",
                OpCode.Greater => "greater",
                _ => "greater_or_equal"
            };
            if (!TryStore(index, depth - 2, $"froglet_dyn_{ordering}({left}, {right}, status)",
                    IlValueType.Boolean, owned: false, out reason))
                return false;
            EmitStatusCheck();
            return true;
        }

        IlValueType operandType = IsDynamicValue(leftType) ? rightType : leftType;
        if (!TryConvert(left!, leftType, operandType, out string? leftValue, out reason) ||
            !TryConvert(right!, rightType, operandType, out string? rightValue, out reason))
            return false;

        // Float equality follows .NET's double.Equals, under which NaN equals NaN. Emitting `==` here would
        // be a silent disagreement with the virtual machine on exactly one input, which is the worst kind.
        string? operandCType = CValueModel.TryGetCType(module, operandType);
        if (instruction.OpCode is OpCode.Equal or OpCode.NotEqual &&
            CValueModel.IsFloatingPoint(operandCType) &&
            CValueModel.TryGetHelperSuffix(operandCType) is { } suffix)
        {
            string call = $"froglet_eq_{suffix}({leftValue}, {rightValue})";
            return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? call : $"!{call}",
                IlValueType.Boolean, owned: false, out reason);
        }

        // Comparable when the representation is a C scalar: a bool for equality, a number for everything.
        if (operandCType is not ("bool" or "int64_t" or "double"))
        {
            reason = FletCFallbackReason.UnsupportedType(operandType.DisplayName, "comparison operand");
            return false;
        }
        if (operandCType == "bool" && instruction.OpCode is not (OpCode.Equal or OpCode.NotEqual))
        {
            reason = FletCFallbackReason.UnsupportedType(
                operandType.DisplayName, $"ordering comparison with '{instruction.OpCode}'");
            return false;
        }

        string @operator = instruction.OpCode switch
        {
            OpCode.Equal => "==",
            OpCode.NotEqual => "!=",
            OpCode.Less => "<",
            OpCode.LessOrEqual => "<=",
            OpCode.Greater => ">",
            _ => ">="
        };
        return TryStore(index, depth - 2, $"{leftValue} {@operator} {rightValue}", IlValueType.Boolean,
            owned: false, out reason);
    }

    /// <summary>
    /// A dynamic argument meeting a typed parameter is tested against the parameter's contract first, as the
    /// virtual machine tests it when it enters the call, so a wrong kind fails with the interpreter's FLET2005.
    /// The conversion that follows would otherwise report it as FLET9031, an internal mismatch.
    /// </summary>
    private void EmitParameterContract(int functionId, int argument, string value, IlValueType source,
        IlValueType parameter)
    {
        if (!IsDynamicValue(source) || IsDynamicValue(parameter) || (uint)functionId >= (uint)module.Functions.Count)
            return;
        IReadOnlyList<FletParameterInfo> declared = module.Functions[functionId].Parameters;
        if ((uint)argument >= (uint)declared.Count ||
            (declared[argument].RuntimeTypeName ?? declared[argument].TypeName) is not { } contract ||
            checkTable(contract) is not { } table)
            return;
        _body.Append("    if (!froglet_check_accepts(&").Append(table).Append(", ").Append(value).AppendLine(")) {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Parameter '")
            .Append(declared[argument].Name.Replace("\"", "\\\"", StringComparison.Ordinal))
            .Append("' expects '")
            .Append(module.GetDisplayTypeName(contract).Replace("\"", "\\\"", StringComparison.Ordinal))
            .AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
    }

    private bool TryEmitCall(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (calleeName(instruction.Operand) is not { } callee ||
            calleeParameters(instruction.Operand) is not { } parameters)
        {
            reason = new FletCFallbackReason(
                "FLETC1505",
                $"'{_function.Name}' calls a function the C backend could not emit, so it cannot be emitted " +
                "either; a call into the interpreter would need both to agree on every live value.");
            return false;
        }

        int argumentCount = parameters.Length;
        bool calleeByValue = instruction.Operand != entryFunctionId;
        string? parallelSnapshot = null;
        StringBuilder call = new(callee);
        call.Append('(');
        for (int argument = 0; argument < argumentCount; argument++)
        {
            int slot = depth - argumentCount + argument;
            int byValueRecord = calleeByValue ? CValueModel.TryGetByValueRecord(module, parameters[argument]) : -1;
            if (byValueRecord >= 0)
            {
                // A record argument crosses by value: a virtual is never allocated to make the call.
                if (!TryEmitByValue(state, slot, byValueRecord, out string? byValue, out reason))
                    return false;
                call.Append(byValue).Append(", ");
                continue;
            }
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (argument == 0 && TryParallelSnapshot(index, instruction.Operand, value!, Effective(state, slot),
                    parameters[argument]) is { } snapshot)
            {
                parallelSnapshot = snapshot;
                call.Append(snapshot).Append(", ");
                continue;
            }
            EmitParameterContract(instruction.Operand, argument, value!, Effective(state, slot), parameters[argument]);
            if (!TryConvert(value!, Effective(state, slot), parameters[argument], out string? converted, out reason))
                return false;
            // native-objects: a conversion that can fail is checked before the callee runs.
            if (ConversionCanFail(Effective(state, slot), parameters[argument]))
                converted = HoistFallibleArgument(converted!, parameters[argument], $"{index}_{argument}");
            call.Append(converted).Append(", ");
        }
        call.Append("status)");

        // A record returned by value arrives as a struct and becomes a virtual over its members. The struct
        // is named after this call site, which is reassigned only by the next execution of this same call —
        // after a back edge, where any virtual still alive has been carried or materialised.
        int returnRecord = calleeByValue && calleeReturn?.Invoke(instruction.Operand) is { } returned
            ? CValueModel.TryGetByValueRecord(module, returned)
            : -1;
        if (returnRecord >= 0)
        {
            string received = $"c{index}";
            Declare(received, CValueModel.RecordValueName(returnRecord), owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(call).AppendLine(";");
            EmitStatusCheck();
            SetVirtualSlot(depth - argumentCount, new VirtualRecord(
                returnRecord, ByValueFields(returnRecord, received), DeclaredFieldTypes(returnRecord)));
            _usedRecords.Add(returnRecord);
            return true;
        }

        int resultDepth = depth - argumentCount;
        bool returnsValue = typed.States[index + 1 - _function.EntryPoint] is { } next &&
            next.Stack.Count > resultDepth;
        // A Void callee leaves the null every Froglet call has a value of, and null has no C representation;
        // the statement that discards it needs none. A use of it would fail to peek and be refused there.
        bool voidResult = returnsValue && calleeReturn?.Invoke(instruction.Operand) is { IsVoid: true };
        if (voidResult)
            returnsValue = false;
        if (!returnsValue)
        {
            _body.Append("    (void)").Append(call).AppendLine(";");
            if (parallelSnapshot is not null)
                _body.Append("    froglet_release(&").Append(parallelSnapshot).AppendLine(");");
            EmitStatusCheck();
            // native-objects: the null, where the next instruction reads it.
            return !voidResult || TryStoreVoidResult(index, resultDepth, out reason);
        }

        // A callee hands back a count it no longer holds, so the result is stored as owned. The scratch slot
        // is needed because the result's depth is an argument's depth.
        string scratch = Scratch(resultDepth);
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (CValueModel.TryGetCType(module, pushed) == "FrogletValue")
        {
            Declare(scratch, "FrogletValue", owned: true);
            _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
            if (parallelSnapshot is not null)
                _body.Append("    froglet_release(&").Append(parallelSnapshot).AppendLine(");");
            EmitStatusCheck();
            EmitParallelFutureLayout(index, instruction.Operand, scratch);
            return TryStoreOwnedFromScratch(index, resultDepth, scratch, out reason);
        }

        if (!TryStore(index, resultDepth, call.ToString(), pushed, owned: false, out reason))
            return false;
        EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// A call to a native function, which is the reason the C backend exists as much as speed is: it is a
    /// plain C call to the declared symbol, with nothing between Froglet and the library. A list crosses as
    /// a pointer to its own storage and its element count, so what the library writes is what the list holds.
    /// The arguments are the extern function's own parameters, already of their exact C types.
    /// </summary>
    /// <remarks>
    /// A String goes in as a UTF-8 copy the runtime allocates and frees once the call returns, before any
    /// status check can leave the function, so no failure path keeps one; a String result is decoded at once
    /// and, with <c>free</c>, handed to the library's release function right after. A <c>ref</c> scalar is the
    /// variable's own address — the variable already has the C type, by ref invariance — and a <c>ref</c>
    /// Pointer goes through a <c>void *</c> cell, written back as the virtual machine writes it.
    /// </remarks>
    private bool TryEmitExternCall(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if ((uint)instruction.Operand >= (uint)module.Externs.Count ||
            module.Externs[instruction.Operand].Parameters.Count != instruction.Operand2)
        {
            reason = FletCFallbackReason.UnexpectedStack("an extern call with invalid metadata");
            return false;
        }

        FletExternFunction declaration = module.Externs[instruction.Operand];
        int argumentCount = declaration.Parameters.Count;
        StringBuilder call = new(CTypeNames.ExternName(declaration.Symbol));
        // What native code wrote that the virtual machine could not hold — a UInt64 above INT64_MAX — is its
        // FLET2003 there, so the same values are checked here once the call has returned.
        List<string> afterCall = [];
        // The C strings this call allocated, freed as soon as it returns.
        List<string> texts = [];
        // What the library left in a ref Pointer's cell, stored back into the variable.
        List<string> writeBacks = [];
        // Whether a list's count was checked against a narrow count type, which fails before the call.
        bool countChecked = false;
        call.Append('(');
        for (int argument = 0; argument < argumentCount; argument++)
        {
            if (argument > 0)
                call.Append(", ");
            int slot = depth - argumentCount + argument;
            FletExternType parameter = declaration.Parameters[argument];
            if (parameter.IsRecord)
            {
                // The record's value struct is the C struct the library declares: its fields in order, each
                // the same C scalar. A virtual record is passed without ever becoming a cell.
                if (!TryGetExternRecord(parameter, out reason) ||
                    !TryEmitByValue(state, slot, parameter.RecordId, out string? byValue, out reason))
                    return false;
                call.Append(byValue);
                continue;
            }
            if (parameter.IsReference)
            {
                if (!TryEmitExternReference(index, argument, parameter, state, slot, call, afterCall, writeBacks,
                        out reason))
                    return false;
                continue;
            }
            if (parameter.IsList)
            {
                if (!TryGetListAt(state, slot, out CValueModel.ListElement? element) ||
                    !string.Equals(element!.CType, parameter.CScalarName, StringComparison.Ordinal))
                {
                    reason = UnsupportedList($"passing '{Effective(state, slot).DisplayName}' to a native function");
                    return false;
                }
                if (!TryPeek(state, slot, out string? list, out reason))
                    return false;
                call.Append(Items(list!, element)).Append(", ").Append(ExternListCount(index, argument, parameter,
                    ListOf(list!), ref countChecked));
                if (parameter.Scalar == FletExternScalar.UInt64)
                    afterCall.Add($"froglet_native_list_u64({ListOf(list!)}, status);");
                continue;
            }

            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (parameter.Scalar == FletExternScalar.String)
            {
                if (!TryConvert(value!, Effective(state, slot), AnyType, out string? text, out reason))
                    return false;
                string bytes = $"x{index}_{argument}";
                Declare(bytes, "char *", owned: false);
                // NULL, without trying, once an earlier string has failed: the check below frees them all.
                _body.Append("    ").Append(bytes).Append(" = froglet_extern_text_arg(").Append(text)
                    .Append(parameter.IsNullable ? ", true" : ", false").AppendLine(", status);");
                texts.Add(bytes);
                call.Append(bytes);
                continue;
            }
            if (parameter.Scalar == FletExternScalar.Pointer)
            {
                IlValueType target = TypedBytecodeLowerer.MapExternResult(parameter);
                if (!TryConvert(value!, Effective(state, slot), target, out string? address, out reason))
                    return false;
                call.Append(parameter.IsNullable
                    ? $"froglet_extern_pointer_arg({address})"
                    : $"(void *)(intptr_t)({address})");
                continue;
            }
            if (!TryConvert(value!, Effective(state, slot), TypedBytecodeLowerer.MapExternResult(parameter),
                    out string? converted, out reason))
                return false;
            call.Append(converted);
        }
        call.Append(')');
        _usedExterns.Add(instruction.Operand);
        // A Kotlin exception or a Swift error is kept by the generated glue (FletForeignBindings) and becomes this
        // call's FLET3106 here.
        if (declaration.ForeignLanguage is not null)
            afterCall.Insert(0, "fletforeign_raise(status);");

        // A string that could not be converted, or a list too long for its count, fails before the call, and every
        // string allocated is freed first.
        if (texts.Count > 0)
        {
            _body.Append("    if (status->code != NULL) { ");
            foreach (string text in texts)
                _body.Append("free(").Append(text).Append("); ");
            _body.Append("goto ").Append(EpilogueLabel).AppendLine("; }");
        }
        else if (countChecked)
        {
            EmitStatusCheck();
        }

        int resultDepth = depth - argumentCount;
        FletExternType returns = declaration.ReturnType;
        if (returns.IsRecord)
        {
            // A struct result becomes a virtual over its members, exactly as a record returned by value from
            // another emitted function does: no cell unless it escapes.
            int recordId = returns.RecordId;
            if (!TryGetExternRecord(returns, out reason))
                return false;
            string received = $"c{index}";
            Declare(received, CValueModel.RecordValueName(recordId), owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(call).AppendLine(";");
            EmitAfterExternCall(texts, writeBacks, afterCall);
            IReadOnlyList<FletExternScalar> fields = returns.RecordFields;
            for (int field = 0; field < fields.Count; field++)
            {
                if (fields[field] == FletExternScalar.UInt64)
                    _body.Append("    (void)froglet_native_u64(").Append(received).Append('.')
                        .Append(CValueModel.RecordFieldName(field)).AppendLine(", status);");
            }
            if (fields.Contains(FletExternScalar.UInt64) || afterCall.Count > 0 || writeBacks.Count > 0)
                EmitStatusCheck();
            SetVirtualSlot(resultDepth, new VirtualRecord(
                recordId, ByValueFields(recordId, received), DeclaredFieldTypes(recordId)));
            _usedRecords.Add(recordId);
            return true;
        }
        if (returns.Scalar == FletExternScalar.Void)
        {
            _body.Append("    ").Append(call).AppendLine(";");
            if (EmitAfterExternCall(texts, writeBacks, afterCall))
                EmitStatusCheck();
            return true;
        }

        IlValueType resultType = TypedBytecodeLowerer.MapExternResult(returns);
        if (returns.Scalar == FletExternScalar.String)
        {
            string received = $"c{index}";
            Declare(received, declaration.CReturnTypeName, owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(call).AppendLine(";");
            EmitAfterExternCall(texts, writeBacks, afterCall);
            if (!TryStore(index, resultDepth,
                    $"froglet_extern_text_result({received}, {(returns.IsNullable ? "true" : "false")}, status)",
                    resultType, owned: true, out reason))
                return false;
            if (declaration.FreeSymbol is { } release)
            {
                _body.Append("    if (").Append(received).Append(" != NULL) ").Append(CTypeNames.ExternName(release))
                    .Append("((void *)").Append(received).AppendLine(");");
            }
            EmitStatusCheck();
            return true;
        }
        if (returns.Scalar == FletExternScalar.Pointer)
        {
            string received = $"c{index}";
            Declare(received, "void *", owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(call).AppendLine(";");
            bool checks = EmitAfterExternCall(texts, writeBacks, afterCall);
            if (returns.IsNullable)
            {
                if (checks)
                    EmitStatusCheck();
                return TryStore(index, resultDepth, $"froglet_extern_nullable_pointer_result({received})",
                    resultType, owned: false, out reason);
            }
            string address = $"r{index}";
            Declare(address, "int64_t", owned: false);
            _body.Append("    ").Append(address).Append(" = froglet_extern_pointer_result(").Append(received)
                .AppendLine(", status);");
            EmitStatusCheck();
            return TryStore(index, resultDepth, address, resultType, owned: false, out reason);
        }

        string result = call.ToString();
        if (returns.Scalar == FletExternScalar.UInt64)
            result = $"froglet_native_u64({result}, status)";
        if (texts.Count > 0 || writeBacks.Count > 0 || afterCall.Count > 0 ||
            returns.Scalar == FletExternScalar.UInt64)
        {
            // Into its own variable first, so the checks run after the call and before anything reads it.
            string received = $"c{index}";
            Declare(received, returns.CScalarName, owned: false);
            _body.Append("    ").Append(received).Append(" = ").Append(result).AppendLine(";");
            EmitAfterExternCall(texts, writeBacks, afterCall);
            if (afterCall.Count > 0 || writeBacks.Count > 0 || returns.Scalar == FletExternScalar.UInt64)
                EmitStatusCheck();
            result = received;
        }

        return TryStore(index, resultDepth, result, resultType, owned: false, out reason);
    }

    /// <summary>
    /// A list's element count as the library takes it: its <c>count</c> type, <c>size_t</c> by default. A list
    /// holds at most 2147483591 elements, so only a count narrower than 32 bits can be too small for it, and
    /// that one is checked before the call — FLET2005, as on the virtual machine, never a count cut short. A
    /// failed check leaves the status set; the caller tests it once every argument is ready.
    /// </summary>
    private string ExternListCount(int index, int argument, FletExternType parameter, string list,
        ref bool checkedCount)
    {
        string count = $"{list}->count";
        if (parameter.CountMaximum >= int.MaxValue)
            return $"({parameter.CountCName})({count})";
        string narrowed = $"x{index}_{argument}n";
        Declare(narrowed, parameter.CScalarNameOfCount, owned: false);
        _body.Append("    if (").Append(count).Append(" > ").Append(parameter.CountMaximum.ToString(CultureInfo.InvariantCulture))
            .Append(") froglet_fail(status, FROGLET_EXTERN_CONTRACT, \"A List passed to a native function is longer ")
            .Append("than its count, a '").Append(parameter.CountCName).AppendLine("', can hold.\");");
        _body.Append("    ").Append(narrowed).Append(" = (").Append(parameter.CScalarNameOfCount).Append(")(")
            .Append(count).AppendLine(");");
        // Checked once every argument is ready, so that the strings allocated before it are freed too.
        checkedCount = true;
        return narrowed;
    }

    /// <summary>
    /// A <c>ref</c> argument: a list's elements, a scalar variable's own address, or a <c>void *</c> cell for a
    /// Pointer, which the virtual machine holds as its address in an Int.
    /// </summary>
    private bool TryEmitExternReference(int index, int argument, FletExternType parameter, FlowState state, int slot,
        StringBuilder call, List<string> afterCall, List<string> writeBacks, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType referenceType = Effective(state, slot);
        if (!referenceType.IsReference || !TryPeek(state, slot, out string? pointer, out reason))
        {
            reason ??= FletCFallbackReason.UnsupportedType(referenceType.DisplayName, "a ref passed to a native function");
            return false;
        }

        IlValueType element = referenceType.ElementType;
        if (parameter.IsList)
        {
            // The lowering keeps no name for the list a ref points to; ref invariance makes it the parameter's.
            CValueModel.ListElement? listElement = CValueModel.TryGetListElement(module,
                element.DynamicTypeName ?? parameter.FletTypeName);
            if (listElement is null ||
                !string.Equals(listElement.CType, parameter.CScalarName, StringComparison.Ordinal))
            {
                reason = UnsupportedList($"passing a ref '{element.DisplayName}' to a native function");
                return false;
            }
            UseList(listElement);
            string list = $"(*{pointer})";
            call.Append(Items(list, listElement));
            if (parameter.Scalar == FletExternScalar.UInt64)
                afterCall.Add($"froglet_native_list_u64({ListOf(list)}, status);");
            return true;
        }

        string? elementCType = CValueModel.TryGetReferencedCType(module, element);
        if (parameter.Scalar == FletExternScalar.Pointer)
        {
            string cell = $"x{index}_{argument}";
            Declare(cell, "void *", owned: false);
            if (parameter.IsNullable && elementCType == "FrogletValue")
            {
                _body.Append("    ").Append(cell).Append(" = froglet_extern_pointer_arg(*").Append(pointer)
                    .AppendLine(");");
                writeBacks.Add($"froglet_assign({pointer}, froglet_extern_nullable_pointer_result({cell}));");
            }
            else if (!parameter.IsNullable && elementCType == "int64_t")
            {
                _body.Append("    ").Append(cell).Append(" = (void *)(intptr_t)(*").Append(pointer).AppendLine(");");
                writeBacks.Add($"*{pointer} = froglet_extern_pointer_ref_result({cell}, *{pointer}, status);");
            }
            else
            {
                reason = FletCFallbackReason.UnsupportedType(element.DisplayName, "a ref Pointer passed to a native function");
                return false;
            }
            call.Append('&').Append(cell);
            return true;
        }

        // Ref invariance makes the variable's type the parameter's, so its storage already has the C type.
        if (!string.Equals(elementCType, parameter.CScalarName, StringComparison.Ordinal))
        {
            reason = FletCFallbackReason.UnsupportedType(element.DisplayName, "a ref passed to a native function");
            return false;
        }
        call.Append(pointer);
        if (parameter.Scalar == FletExternScalar.UInt64)
            afterCall.Add($"(void)froglet_native_u64(*{pointer}, status);");
        return true;
    }

    /// <summary>
    /// What follows every extern call, in an order that leaks nothing whichever check fails: the C strings it was
    /// given are freed, a ref Pointer's cell stored back, then the checks of what the library wrote. Returns
    /// whether anything emitted can fail, so the caller adds the one status check.
    /// </summary>
    private bool EmitAfterExternCall(List<string> texts, List<string> writeBacks, List<string> checks)
    {
        foreach (string text in texts)
            _body.Append("    free(").Append(text).AppendLine(");");
        foreach (string writeBack in writeBacks)
            _body.Append("    ").AppendLine(writeBack);
        foreach (string check in checks)
            _body.Append("    ").AppendLine(check);
        return writeBacks.Count > 0 || checks.Count > 0;
    }

    /// <summary>Whether an extern's record has the typed layout its C struct is: one C scalar per field.</summary>
    private bool TryGetExternRecord(FletExternType type, out FletCFallbackReason? reason)
    {
        reason = null;
        if ((uint)type.RecordId < (uint)module.Records.Count &&
            CValueModel.TryGetTypedFieldCTypes(module, module.Records[type.RecordId]) is not null)
        {
            _usedRecords.Add(type.RecordId);
            return true;
        }
        reason = FletCFallbackReason.UnsupportedType(type.FletTypeName, "a record passed to a native function");
        return false;
    }

    // ---------------------------------------------------------------------------------------------------
    // Slots, ownership and conversion
    // ---------------------------------------------------------------------------------------------------

    private string Scratch(int depth)
    {
        string name = $"flet_t{depth}";
        Declare(name, "FrogletValue", owned: true);
        return name;
    }

    /// <summary>Moves a scratch slot's count into the stack slot that should hold it.</summary>
    private bool TryStoreOwnedFromScratch(int index, int depth, string scratch,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;

        // A value produced and immediately stored in a local skips the stack slot entirely: the count moves
        // from the scratch to the local in one step, where it used to pass through a slot on the way.
        if (TryFuseIntoFollowingStoreLocal(index, depth, pushed, scratch, out reason))
            return true;
        if (reason is not null)
            return false;

        // The runtime hands back a dynamic value. Where the slot is a scalar — a field typed `Int`, say —
        // it is read out and the scratch released, so nothing is boxed for the length of one statement.
        if (!IsDynamicValue(pushed))
        {
            if (!TryStore(index, depth, scratch, IlValueType.FromDynamic(FletTypeFacts.Any),
                    owned: false, out reason))
                return false;
            _body.Append("    froglet_release(&").Append(scratch).AppendLine(");");
            return true;
        }

        return TryStore(index, depth, $"froglet_take(&{scratch})", null, owned: true, out reason);
    }

    /// <summary>
    /// Pushes a value that something else already owns — a local, or another slot — as a plain copy into the
    /// borrowing variable for that depth. No retain, because the owner keeps its count for as long as this
    /// slot is read, and no release, because this slot never held one.
    /// </summary>
    private bool TryBorrow(int index, int depth, string expression, IlValueType expressionType,
        out FletCFallbackReason? reason, int? loanRoot = null)
    {
        _virtualSlots.Remove(depth);
        ForgetObjectSlot(depth); // native-objects
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryGetCType(pushed, $"stack slot {depth}", out string? cType, out reason))
            return false;
        if (!TryConvert(expression, expressionType, pushed, out string? converted, out reason))
            return false;

        // A conversion makes a new value rather than aliasing the old one, so the result is not a borrow of
        // anything and belongs in the owning slot — where a boxed scalar costs nothing to release anyway.
        // native-objects: except between two dynamic values, where it only checks the kind (a String
        // unboxed from a list's element) and hands back the same reference, uncounted.
        bool isCopy = string.Equals(converted, expression, StringComparison.Ordinal) ||
            (cType == "FrogletValue" && CValueModel.TryGetCType(module, expressionType) == "FrogletValue");
        string name = CTypeNames.StackName(depth, cType!, owned: !isCopy);
        Declare(name, cType!, owned: !isCopy && cType == "FrogletValue");
        if (!string.Equals(name, converted, StringComparison.Ordinal))
            _body.Append("    ").Append(name).Append(" = ").Append(converted).AppendLine(";");
        SetBorrowed(depth, isCopy);
        if (isCopy && loanRoot is { } root)
            _loanRoots[depth] = root;
        _scalarSlots.Remove(depth);

        if (ConversionCanFail(expressionType, pushed))
            EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// Writes a produced value straight into the local the next instruction stores it in, and marks that
    /// instruction emitted. Returns false with no reason when the shape does not apply.
    /// </summary>
    private bool TryFuseIntoFollowingStoreLocal(
        int index, int depth, IlValueType pushed, string scratch, out FletCFallbackReason? reason)
    {
        reason = null;
        if (index + 1 >= module.Instructions.Count || index + 1 >= typed.EndPoint)
            return false;

        Instruction next = module.Instructions[index + 1];
        if (next.OpCode != OpCode.StoreLocal || _labels.Contains(index + 1))
            return false;
        // native-objects: a captured local is its cell, which the store writes; the variable is not it. A
        // local holding only frame cells is stored by a plain assignment, which the store emits itself.
        if (IsCapturedSlot(next.Operand) || objects?.IsFrameLocal(functionId, next.Operand) == true)
            return false;
        if (CValueModel.TryGetCType(module, pushed) != "FrogletValue")
            return false;

        // The store must be consuming exactly what was produced: the state after it has to be one shallower.
        int after = index + 2 - _function.EntryPoint;
        if (after >= typed.States.Length || typed.States[after] is not { } afterState ||
            afterState.Stack.Count != depth)
        {
            return false;
        }

        IlValueType localType = typed.LocalTypes[next.Operand] ?? pushed;
        if (CValueModel.TryGetCType(module, localType) != "FrogletValue")
            return false;
        if (!TryDeclareLocal(next.Operand, localType, out reason))
            return false;

        _virtualLocals.Remove(next.Operand);
        _body.Append("    froglet_move(&").Append(CTypeNames.LocalName(next.Operand))
            .Append(", froglet_take(&").Append(scratch).AppendLine("));");
        _fused.Add(index + 1);
        return true;
    }

    private bool TryStore(int index, int depth, string expression, IlValueType? expressionType, bool owned,
        out FletCFallbackReason? reason)
    {
        _virtualSlots.Remove(depth);
        ForgetObjectSlot(depth); // native-objects
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryGetCType(pushed, $"stack slot {depth}", out string? cType, out reason))
            return false;

        // A scalar going into a slot the lowering calls dynamic is kept as that scalar: the box is deferred
        // to whoever actually needs a dynamic value, and often nobody does.
        if (cType == "FrogletValue" && !owned && expressionType is { } scalarSource &&
            CValueModel.TryGetCType(module, scalarSource) is { } scalarCType &&
            scalarCType != "FrogletValue")
        {
            string scalarName = CTypeNames.StackName(depth, scalarCType, owned: true);
            Declare(scalarName, scalarCType, owned: false);
            if (!string.Equals(scalarName, expression, StringComparison.Ordinal))
                _body.Append("    ").Append(scalarName).Append(" = ").Append(expression).AppendLine(";");
            _scalarSlots[depth] = scalarSource;
            SetBorrowed(depth, false);
            return true;
        }

        // An Int going into a slot the lowering types as an exact-width integer — the result of arithmetic
        // on UInt8 or Int32 values — stays an Int. The virtual machine computes every integer in 64 bits and
        // checks a width only where a value meets a contract: a typed local, field, parameter or return. A
        // narrowing here would fail an intermediate such as `(a * b) % m` that the interpreter accepts, so
        // the check is deferred to whoever needs the width, through the ordinary checked conversion.
        if (!owned && expressionType is { } wide && CValueModel.TryGetCType(module, wide) == "int64_t" &&
            NumericShape(cType) is { Integer: true } && cType != "int64_t")
        {
            string wideName = CTypeNames.StackName(depth, "int64_t", owned: true);
            Declare(wideName, "int64_t", owned: false);
            if (!string.Equals(wideName, expression, StringComparison.Ordinal))
                _body.Append("    ").Append(wideName).Append(" = ").Append(expression).AppendLine(";");
            _scalarSlots[depth] = IntegerType;
            SetBorrowed(depth, false);
            return true;
        }

        string converted = expression;
        if (expressionType is { } source && !owned &&
            !TryConvert(expression, source, pushed, out converted!, out reason))
            return false;

        string name = CTypeNames.StackName(depth, cType!, owned: true);
        Declare(name, cType!, owned: cType == "FrogletValue");
        StoreInto(name, pushed, converted, owned, movedFrom: null);
        SetBorrowed(depth, false);
        _scalarSlots.Remove(depth);

        // Reading a scalar out of a dynamic value is kind-checked, and a mismatch means the lowering and the
        // runtime disagree — a compiler bug rather than a program error, which is why the virtual machine
        // throws there. It is reported rather than read, so the check is honoured here.
        if (expressionType is { } checked_source && ConversionCanFail(checked_source, pushed))
            EmitStatusCheck();
        return true;
    }

    /// <summary>
    /// Writes one store. A reference-holding slot never takes a plain assignment: it releases what it held,
    /// and either retains the new value or accepts a count handed over to it.
    /// </summary>
    private void StoreInto(string slot, IlValueType slotType, string expression, bool owned,
        string? movedFrom, bool declare = true)
    {
        if (declare && CValueModel.TryGetCType(module, slotType) is { } cType)
            Declare(slot, cType, owned: cType == "FrogletValue");

        if (CValueModel.TryGetCType(module, slotType) != "FrogletValue")
        {
            // A conversion that turns out to be the identity leaves the value where it already is. Emitting
            // `x = x` would be dead code that clang rejects under -Wself-assign, and the build uses -Werror
            // on purpose, so generated C has to be clean rather than merely valid.
            if (string.Equals(slot, expression, StringComparison.Ordinal))
                return;
            _body.Append("    ").Append(slot).Append(" = ").Append(expression).AppendLine(";");
            return;
        }

        // The same for a counted slot: `froglet_assign(&s0, s0)` took a count and gave it back, and giving it
        // back made the cell a cycle candidate, after every value checked against a contract in place. An owned
        // slot name is never a borrowed one (CTypeNames.StackName), so the slot already holds its count.
        if (!owned && string.Equals(slot, expression, StringComparison.Ordinal))
            return;
        _body.Append("    froglet_").Append(owned ? "move" : "assign").Append("(&").Append(slot)
            .Append(", ").Append(expression).AppendLine(");");
        _ = movedFrom;
    }

    private bool TryDeclareLocal(int slot, IlValueType type, out FletCFallbackReason? reason)
    {
        if (!TryGetCType(type, $"local {slot}", out string? cType, out reason))
            return false;
        // native-objects: a local whose value is never counted is never released either.
        Declare(CTypeNames.LocalName(slot), cType!, owned: cType == "FrogletValue" && !IsUncountedLocal(slot));
        return true;
    }

    /// <summary>
    /// The locals some instruction of this function reads — a load, a reference to it, or a closure's capture.
    /// A Froglet local written and never read (`for (row in rows) { seen += 1; }`, or `Int unused = f();`) is a
    /// correct program, and its C variable is then set and never read.
    /// </summary>
    private HashSet<int> ReadLocals => _readLocals ??= ComputeReadLocals();

    private HashSet<int>? _readLocals;

    private HashSet<int> ComputeReadLocals()
    {
        HashSet<int> read = [.. _function.CapturedLocals];
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.LoadLocal or OpCode.CreateLocalReference)
                read.Add(instruction.Operand);
            else if (instruction.OpCode == OpCode.MakeClosure &&
                     instruction.Operand >= 0 && instruction.Operand < module.Functions.Count)
            {
                foreach (FletCapture capture in module.Functions[instruction.Operand].Captures)
                {
                    if (capture.Source == FletCaptureSource.Local)
                        read.Add(capture.Slot);
                }
            }
        }
        return read;
    }

    /// <summary>Whether <paramref name="name"/> is the C variable of a local no instruction reads.</summary>
    private bool IsNeverReadLocal(string name) =>
        name.Length > 1 && name[0] == 'v' && int.TryParse(name.AsSpan(1), out int local) &&
        CTypeNames.LocalName(local) == name && !ReadLocals.Contains(local);

    private void Declare(string name, string cType, bool owned)
    {
        _declarations[name] = cType;
        if (owned && !IsParameterSlot(name) && !_ownedSlots.Contains(name))
            _ownedSlots.Add(name);
    }

    /// <summary>
    /// The conversion between two slots, decided by their C types rather than by whether the lowering calls
    /// them dynamic. That distinction matters now that a dynamic slot whose contract is one scalar kind is
    /// held as that scalar: two slots the lowering both calls dynamic may have different representations,
    /// and reading one as the other would be a reinterpretation rather than a conversion.
    /// </summary>
    private bool TryConvert(string expression, IlValueType source, IlValueType target,
        out string? converted, out FletCFallbackReason? reason)
    {
        converted = expression;
        reason = null;
        if (source == target)
            return true;
        if (TryConvertErrorObject(expression, source, target, out string? fromObject, out reason) is { } errorObject) // native-objects
        {
            converted = fromObject;
            return errorObject;
        }
        if (TryConvertTextOrMap(expression, source, target, out converted, out reason) is { } textOrMap)
            return textOrMap;
        if (!TryGetCType(source, "conversion source", out string? from, out reason))
        {
            // A Null-typed value has no representation of its own, but it is a value every dynamic slot can
            // hold, so boxing it is a conversion rather than a failure.
            if (!source.IsNull)
                return false;
            from = null;
            reason = null;
        }
        if (!TryGetCType(target, "conversion target", out string? to, out reason))
            return false;
        if (string.Equals(from, to, StringComparison.Ordinal))
            return true;
        // Enums and Results as value structs: CFunctionEmitter.SumTypes.cs.
        if (TryConvertSumType(expression, from, to, out string? sum, out reason) is { } handled)
        {
            converted = sum;
            return handled;
        }

        if (to == "FrogletValue")
        {
            converted = from switch
            {
                null => "froglet_null()",
                "bool" => $"froglet_from_bool({expression})",
                "int64_t" => $"froglet_from_i64({expression})",
                "double" => $"froglet_from_f64({expression})",
                // An exact-width value boxes as the Integer or Float the virtual machine holds it as.
                "float" => $"froglet_from_f64((double)({expression}))",
                _ when CValueModel.WidenedCType(from) == "int64_t" => $"froglet_from_i64((int64_t)({expression}))",
                _ => null
            };
            if (converted is null)
            {
                reason = FletCFallbackReason.UnsupportedType(
                    source.DisplayName, "boxing into a dynamic value");
                return false;
            }
            return true;
        }

        if (from == "FrogletValue")
        {
            converted = to switch
            {
                "bool" => $"froglet_unbox_bool({expression}, status)",
                "int64_t" => $"froglet_unbox_i64({expression}, status)",
                "double" => $"froglet_unbox_f64({expression}, status)",
                // Read at the runtime's width, then narrowed with the range check the contract is: a value
                // already checked cannot fail it, and one that was not fails with the VM's FLET2005.
                "float" => $"froglet_narrow_f32(froglet_unbox_f64({expression}, status), status)",
                _ when CValueModel.IsExactWidth(to) =>
                    $"froglet_narrow_{CValueModel.ScalarSuffix(to)}(froglet_unbox_i64({expression}, status), status)",
                _ => null
            };
            if (converted is null)
            {
                reason = FletCFallbackReason.UnsupportedType(
                    target.DisplayName, "reading a dynamic value as a typed one");
                return false;
            }
            return true;
        }

        if (TryConvertNumeric(expression, from!, to!, out converted))
            return true;

        reason = new FletCFallbackReason(
            "FLETC1508",
            $"The C backend does not emit the numeric conversion from '{source.DisplayName}' to " +
            $"'{target.DisplayName}' yet; a C cast does not check a range and the virtual machine may.");
        return false;
    }

    /// <summary>How a C numeric type is built: integer or not, signed or not, and its width.</summary>
    private static (bool Integer, bool Signed, int Bits)? NumericShape(string? cType) => cType switch
    {
        "int8_t" => (true, true, 8),
        "int16_t" => (true, true, 16),
        "int32_t" => (true, true, 32),
        "int64_t" => (true, true, 64),
        "uint8_t" => (true, false, 8),
        "uint16_t" => (true, false, 16),
        "uint32_t" => (true, false, 32),
        "uint64_t" => (true, false, 64),
        "float" => (false, true, 32),
        "double" => (false, true, 64),
        _ => null
    };

    private int _narrowings;

    /// <summary>
    /// A conversion between numeric widths, as the virtual machine performs it. A widening keeps every value
    /// and is a cast. A narrowing is a range check first, as the interpreter checks an exact-width contract,
    /// and it fails with the same FLET2005: the check is written into its own variable and followed by the
    /// status check here, so a failing value never reaches the expression that uses it — a call, a store, a
    /// native function's argument. A float becoming an integer is not implicit in Froglet and is refused.
    /// </summary>
    private static bool IsLosslessInteger((bool Integer, bool Signed, int Bits) source,
        (bool Integer, bool Signed, int Bits) destination) =>
        source.Signed == destination.Signed
            ? destination.Bits >= source.Bits
            : !source.Signed && destination.Signed && destination.Bits > source.Bits;

    /// <summary>
    /// Whether converting between two C numeric types is a narrowing, which <see cref="TryConvertNumeric"/>
    /// emits as a range check (or refuses): a double into a float, or an integer into a narrower range.
    /// </summary>
    private static bool IsCheckedNarrowing(string? from, string? to)
    {
        if (NumericShape(from) is not { } source || NumericShape(to) is not { } destination)
            return false;
        if (!destination.Integer)
            return !source.Integer && source.Bits == 64 && destination.Bits == 32;
        return !source.Integer || !IsLosslessInteger(source, destination);
    }

    private bool TryConvertNumeric(string expression, string from, string to, out string? converted)
    {
        converted = null;
        if (NumericShape(from) is not { } source || NumericShape(to) is not { } destination)
            return false;

        string? check = null;
        if (!destination.Integer)
        {
            if (!source.Integer && source.Bits == 64 && destination.Bits == 32)
                check = $"froglet_narrow_f32({expression}, status)";
            else
                converted = $"(({to})({expression}))";
        }
        else
        {
            if (!source.Integer)
                return false;
            if (IsLosslessInteger(source, destination))
                converted = $"(({to})({expression}))";
            else if (!source.Signed && source.Bits == 64)
            {
                // A UInt64 (an extern's CULong, say) above Int64's range is FLET2005 before the narrower check.
                string signed = $"froglet_narrow_i64_from_u64((uint64_t)({expression}), status)";
                check = destination is { Signed: true, Bits: 64 }
                    ? signed
                    : $"froglet_narrow_{(destination.Signed ? 'i' : 'u')}{destination.Bits}({signed}, status)";
            }
            else
                check = $"froglet_narrow_{(destination.Signed ? 'i' : 'u')}{destination.Bits}((int64_t)({expression}), status)";
        }

        if (check is null)
            return true;
        string variable = $"flet_n{_narrowings++}";
        Declare(variable, to, owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(check).AppendLine(";");
        EmitStatusCheck();
        converted = variable;
        return true;
    }

    /// <summary>
    /// Whether a conversion reads a scalar out of a dynamic value, which is the only one that can fail.
    /// Read where a store is emitted, so the kind check the runtime makes is actually honoured.
    /// </summary>
    private static bool IsStructType(string cType) =>
        cType.EndsWith("_value", StringComparison.Ordinal);

    private bool IsDynamicValue(IlValueType type) =>
        CValueModel.TryGetCType(module, type) == "FrogletValue";

    private bool ConversionCanFail(IlValueType source, IlValueType target) =>
        (CValueModel.TryGetCType(module, source) == "FrogletValue" &&
        !target.IsVoid &&
        CValueModel.TryGetCType(module, target) is { } to && to != "FrogletValue") ||
        IsCheckedTextConversion(source, target);

    /// <summary>
    /// The fuel a backward jump takes: the length of the loop's body in bytecode instructions, from the target to the
    /// jump inclusive — exactly what FletIlBudgetMode.Safe charges at the same jump, so the native backend and the IL
    /// tier run out at the same back edge. Nothing for a forward jump. Compiles to nothing without -DFROGLET_FUEL.
    /// </summary>
    private static string FuelCharge(int index, int target, string indent) =>
        target > index ? string.Empty
            : indent + "if (FROGLET_FUEL_SPENT(" + (index - target + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) +
              ") && froglet_fuel_out(status)) goto " + EpilogueLabel + ";\n";

    // A failure is returned, not thrown, so every call that can fail jumps to the one epilogue — which
    // releases what the function holds before returning, on the failing path as on every other.
    private void EmitStatusCheck() =>
        _body.Append("    if (status->code != NULL) goto ").Append(EpilogueLabel).AppendLine(";");

    private bool TryPeek(FlowState state, int depth, out string? name, out FletCFallbackReason? reason)
    {
        name = null;
        reason = null;

        // An index reference used as a value — passed on, compared — is not something the backend
        // represents; refused rather than guessed at.
        if (_virtualReferences.ContainsKey(depth))
        {
            reason = UnsupportedList("an index reference used as a value");
            return false;
        }

        // A consumer reading a virtual record generically gets a real cell. Only the operations that know
        // what a virtual is avoid this, so a case nobody thought of costs an allocation, never correctness.
        if (_virtualSlots.ContainsKey(depth))
            MaterialiseSlot(depth);
        if (!TryMaterialiseObjectSlot(state, depth, out reason)) // native-objects
            return false;
        if (depth < 0 || depth >= state.Stack.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"depth {depth} is outside a stack of {state.Stack.Count}");
            return false;
        }
        if (!TryGetCType(Effective(state, depth), $"stack slot {depth}", out string? cType, out reason))
            return false;

        bool owned = !IsBorrowed(depth);
        name = CTypeNames.StackName(depth, cType!, owned);
        Declare(name, cType!, owned: owned && cType == "FrogletValue");
        return true;
    }

    private bool IsBorrowed(int depth) => depth >= 0 && depth < _borrowed.Count && _borrowed[depth];

    private void SetBorrowed(int depth, bool borrowed)
    {
        while (_borrowed.Count <= depth)
            _borrowed.Add(false);
        _borrowed[depth] = borrowed;
        if (!borrowed)
            _loanRoots.Remove(depth);
    }

    /// <summary>
    /// Gives every loan of <paramref name="local"/> still on the stack a count of its own, because the local
    /// is about to stop holding the value it lent. A loan of a scalar is a copy of the bits and needs nothing.
    /// </summary>
    private void OwnLoansOf(int local, FlowState state)
    {
        foreach ((int depth, int root) in _loanRoots.ToList())
        {
            if (root != local || depth >= state.Stack.Count || !IsBorrowed(depth))
                continue;
            if (CValueModel.TryGetCType(module, state.Stack[depth]) is not "FrogletValue")
            {
                _loanRoots.Remove(depth);
                continue;
            }
            string borrowed = CTypeNames.StackName(depth, "FrogletValue", owned: false);
            string owned = CTypeNames.StackName(depth, "FrogletValue", owned: true);
            Declare(owned, "FrogletValue", owned: true);
            _body.Append("    froglet_assign(&").Append(owned).Append(", ").Append(borrowed).AppendLine(");");
            SetBorrowed(depth, false);
        }

        foreach ((int depth, IndexReference reference) in _virtualReferences.ToList())
        {
            if (reference.LoanRoot != local)
                continue;
            string keeper = reference.List + "_owned";
            Declare(keeper, "FrogletValue", owned: true);
            _body.Append("    froglet_assign(&").Append(keeper).Append(", ").Append(reference.List).AppendLine(");");
            _virtualReferences[depth] = reference with { LoanRoot = null };
        }
        OwnObjectLoansOf(local, state); // native-objects
    }

    /// <summary>
    /// Copies every borrowed slot into its owning counterpart, so that at a label every path agrees on
    /// which slots hold a count. Without it the epilogue would have to know which path reached it, and a
    /// borrowed slot released once would be a reference the program never took.
    /// </summary>
    private void MaterialiseBorrowedSlots(FlowState state, int? survivingDepth = null)
    {
        int surviving = survivingDepth ?? state.Stack.Count;
        // A deferred box is paid here, where every path has to agree on the representation of each slot.
        for (int depth = 0; depth < surviving; depth++)
        {
            if (!_scalarSlots.TryGetValue(depth, out IlValueType scalar))
                continue;
            if (CValueModel.TryGetCType(module, state.Stack[depth]) is not { } slotCType ||
                CValueModel.TryGetCType(module, scalar) is not { } scalarCType)
                continue;

            string scalarName = CTypeNames.StackName(depth, scalarCType, owned: true);
            string slotName = CTypeNames.StackName(depth, slotCType, owned: true);
            if (!TryConvert(scalarName, scalar, state.Stack[depth], out string? boxed, out _))
                continue;
            Declare(slotName, slotCType, owned: slotCType == "FrogletValue");
            if (slotCType == "FrogletValue")
                _body.Append("    froglet_assign(&").Append(slotName).Append(", ").Append(boxed).AppendLine(");");
            else
                _body.Append("    ").Append(slotName).Append(" = ").Append(boxed).AppendLine(";");
            _scalarSlots.Remove(depth);
            SetBorrowed(depth, false);
        }

        for (int depth = 0; depth < surviving; depth++)
        {
            if (!IsBorrowed(depth))
                continue;
            if (CValueModel.TryGetCType(module, state.Stack[depth]) is not { } cType)
                continue;

            string borrowed = CTypeNames.StackName(depth, cType, owned: false);
            string owned = CTypeNames.StackName(depth, cType, owned: true);
            Declare(borrowed, cType, owned: false);
            Declare(owned, cType, owned: cType == "FrogletValue");
            if (cType == "FrogletValue")
                _body.Append("    froglet_assign(&").Append(owned).Append(", ").Append(borrowed).AppendLine(");");
            else
                _body.Append("    ").Append(owned).Append(" = ").Append(borrowed).AppendLine(";");
            SetBorrowed(depth, false);
        }
    }

    /// <summary>
    /// The type an instruction leaves on top of the stack, read from the next instruction's state rather
    /// than inferred here. The lowering is the authority on that, and duplicating its inference in the
    /// emitter is how two backends come to disagree.
    /// </summary>
    private bool TryGetPushedType(int index, out IlValueType pushed, out FletCFallbackReason? reason)
    {
        pushed = default;
        reason = null;
        int next = index + 1 - _function.EntryPoint;
        if (next < 0 || next >= typed.States.Length || typed.States[next] is not { } state ||
            state.Stack.Count == 0)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"instruction {index} pushes a value no later state names");
            return false;
        }

        pushed = state.Stack[^1];
        return true;
    }

    private bool TryGetCType(IlValueType type, string where, out string? cType,
        out FletCFallbackReason? reason, bool atBoundary = false)
    {
        cType = type.IsVoid ? "void" : CValueModel.TryGetCType(module, type, atBoundary);
        reason = cType is null ? FletCFallbackReason.UnsupportedType(type.DisplayName, where) : null;
        return cType is not null;
    }

    private static bool TryRenderLiteral(FletValue constant, IlValueType pushed, out string? literal)
    {
        literal = null;
        switch (constant.Kind)
        {
            case FletValueKind.Bool:
                literal = constant.AsBoolean() ? "true" : "false";
                return true;

            case FletValueKind.Null when pushed.IsDynamic || pushed.IsNull:
                literal = "froglet_null()";
                return true;

            case FletValueKind.Integer:
            {
                long value = constant.AsInteger();
                // The most negative literal cannot be written in C: it parses as unary minus applied to a
                // value one past the maximum. The macro is the only portable spelling.
                string text = value == long.MinValue
                    ? "INT64_MIN"
                    : value.ToString(CultureInfo.InvariantCulture) + "LL";
                literal = pushed.IsDynamic ? $"froglet_from_i64({text})" : text;
                return true;
            }

            case FletValueKind.Float:
            {
                double value = constant.AsFloat();
                string text = double.IsNaN(value)
                    ? "((double)NAN)"
                    : double.IsPositiveInfinity(value)
                        ? "INFINITY"
                        : double.IsNegativeInfinity(value)
                            ? "-INFINITY"
                            : Froglet.Runtime.FletFloatText.Shortest(value);
                if (text.IndexOfAny(['.', 'e', 'E', 'N', 'I']) < 0)
                    text += ".0";
                literal = pushed.IsDynamic ? $"froglet_from_f64({text})" : text;
                return true;
            }

            case FletValueKind.Length:
            {
                Length length = constant.AsLength();
                double value = length.Value;
                string text = double.IsNaN(value)
                    ? "((double)NAN)"
                    : double.IsPositiveInfinity(value)
                        ? "INFINITY"
                        : double.IsNegativeInfinity(value)
                            ? "-INFINITY"
                            : Froglet.Runtime.FletFloatText.Shortest(value);
                if (text.IndexOfAny(['.', 'e', 'E', 'N', 'I']) < 0)
                    text += ".0";
                literal = $"froglet_from_length({text}, {(byte)length.Unit}u)";
                return true;
            }

            case FletValueKind.LengthUnit:
            {
                literal = $"froglet_from_length_unit({(byte)constant.AsLengthUnit()}u)";
                return true;
            }

            default:
                return false;
        }
    }
}
