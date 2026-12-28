using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Which Froglet values the C runtime can hold, and the static tables the emitted unit needs for them.
/// </summary>
/// <remarks>
/// <para>
/// A record travels through the typed lowering as a dynamic value — <c>IlValueType.FromDynamic("Point")</c> —
/// so supporting records means supporting a dynamic value, which in C is a 16-byte tagged union rather than
/// .NET's 24-byte struct. But "dynamic" covers everything the backend has no representation for as well, so
/// the question each dynamic type has to answer is: can the runtime hold whatever this name permits?
/// </para>
/// <para>
/// That question is answered by <see cref="FletRuntimeTypeCheck"/>, the same resolver the virtual machine's
/// field contracts go through, rather than by a list of names kept here. <c>Any</c> is refused precisely
/// because it is honest to: a slot typed <c>Any</c> may hold a string at runtime, and the native runtime has
/// no string yet, so accepting it would be a promise the backend could not keep for some input.
/// </para>
/// </remarks>
internal static partial class CValueModel
{
    /// <summary>The C type for a value, or <see langword="null"/> when the runtime has no representation.</summary>
    /// <param name="module">The module, for resolving a dynamic type's written name.</param>
    /// <param name="type">The typed slot to find a C type for.</param>
    /// <param name="atBoundary">
    /// <see langword="true"/> for a parameter or a return type, where a value may come from code the backend
    /// did not emit. See <see cref="IsRepresentableDynamic"/> for why that changes the answer for <c>Any</c>.
    /// </param>
    internal static string? TryGetCType(BytecodeModule module, IlValueType type, bool atBoundary = false)
    {
        if (type.IsReference)
            return TryGetReferenceCType(module, type, atBoundary);
        // A String, and null itself, are dynamic values natively: CValueModel.Strings.cs.
        if (TryGetTextCType(type, atBoundary) is { } text)
            return text.Length == 0 ? null : text;
        if (!type.IsDynamic)
            return CTypeNames.TryGetScalarType(type);
        // native-objects: a class, a function value or a struct, each never at the entry point's boundary.
        if (TryGetObjectCType(module, type.DynamicTypeName, atBoundary) is { } objectType)
            return objectType;
        if (TryGetSumCType(module, type, atBoundary) is { } sum)
            return sum;
        if (!IsRepresentableDynamic(module, type.DynamicTypeName, atBoundary))
            return null;

        // A dynamic slot whose contract is exactly one scalar kind, and which cannot be null, is held as
        // that scalar rather than as a 16-byte value. Reading a record field gives such a slot — the
        // lowering types it `Int` — and keeping it boxed meant every field read paid a box and the
        // arithmetic that followed went through the runtime's dynamic dispatch. Nothing is lost: the
        // contract already forbids the one thing a scalar cannot represent, which is null.
        return TryGetDynamicScalarType(module, type.DynamicTypeName) ?? "FrogletValue";
    }

    /// <summary>
    /// The C scalar a dynamic contract reduces to, or null when the slot must stay a dynamic value. A
    /// nullable contract always stays dynamic, since null is not a number.
    /// </summary>
    internal static string? TryGetDynamicScalarType(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return null;

        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(typeName);
        if (resolved.Nullable)
            return null;

        return resolved.Shape switch
        {
            FletRuntimeTypeCheck.Kind.ExactKind => resolved.ValueKind switch
            {
                FletValueKind.Bool => "bool",
                FletValueKind.Integer => "int64_t",
                FletValueKind.Float => "double",
                _ => null
            },
            // An exact-width contract is held at its own width — the width a C struct or array declares —
            // so a record or a list of them crosses the C ABI as it is stored. Every operation that is not
            // a store widens it first to the Integer or Float the virtual machine holds it as.
            FletRuntimeTypeCheck.Kind.Numeric => resolved.Numeric is { } numeric ? ExactCType(numeric) : null,
            _ => null
        };
    }

    /// <summary>The C type of a numeric contract at its exact width.</summary>
    internal static string? ExactCType(FletNumericType numeric) => numeric switch
    {
        { IsInteger: true, IsSigned: true, BitWidth: 8 or 16 or 32 or 64 } => $"int{numeric.BitWidth}_t",
        { IsInteger: true, IsSigned: false, BitWidth: 8 or 16 or 32 or 64 } => $"uint{numeric.BitWidth}_t",
        { IsInteger: false, BitWidth: 32 } => "float",
        { IsInteger: false, BitWidth: 64 } => "double",
        _ => null
    };

    /// <summary>
    /// Whether a C type is an exact-width scalar narrower than, or other than, the runtime's own
    /// <c>int64_t</c>, <c>double</c> and <c>bool</c>: a value the virtual machine would hold widened.
    /// </summary>
    internal static bool IsExactWidth(string? cType) => cType is
        "int8_t" or "int16_t" or "int32_t" or "uint8_t" or "uint16_t" or "uint32_t" or "uint64_t" or "float";

    /// <summary>
    /// The runtime representation an exact-width value is widened to before it is computed with, compared
    /// or boxed: <c>int64_t</c> for an integer, <c>double</c> for a <c>float</c>.
    /// </summary>
    /// <remarks>
    /// A <c>uint64_t</c> is left alone: one above <c>INT64_MAX</c> has no runtime representation, so it is only
    /// stored and passed on, and converting it is refused as before.
    /// </remarks>
    internal static string? WidenedCType(string? cType) => cType switch
    {
        "float" => "double",
        "uint64_t" => null,
        _ when IsExactWidth(cType) => "int64_t",
        _ => null
    };

    /// <summary>
    /// The runtime's name for what a typed slot or a list element of this C type stores: a
    /// <c>FrogletSlotKind</c>, so the runtime reads and writes it at its own width.
    /// </summary>
    internal static string? SlotKind(string? cType) => cType switch
    {
        "bool" => "FROGLET_BOOL",
        "int64_t" => "FROGLET_INTEGER",
        "double" => "FROGLET_FLOAT",
        "int8_t" => "FROGLET_SLOT_INT8",
        "int16_t" => "FROGLET_SLOT_INT16",
        "int32_t" => "FROGLET_SLOT_INT32",
        "uint8_t" => "FROGLET_SLOT_UINT8",
        "uint16_t" => "FROGLET_SLOT_UINT16",
        "uint32_t" => "FROGLET_SLOT_UINT32",
        "uint64_t" => "FROGLET_SLOT_UINT64",
        "float" => "FROGLET_SLOT_FLOAT32",
        _ => null
    };

    /// <summary>The suffix the runtime's per-type helpers — <c>froglet_list_index_of_*</c> — use.</summary>
    internal static string? ScalarSuffix(string? cType) => cType switch
    {
        "bool" => "bool",
        "double" => "f64",
        "float" => "f32",
        "int8_t" => "i8",
        "int16_t" => "i16",
        "int32_t" => "i32",
        "int64_t" => "i64",
        "uint8_t" => "u8",
        "uint16_t" => "u16",
        "uint32_t" => "u32",
        "uint64_t" => "u64",
        _ => null
    };

    /// <summary>
    /// A record named the way the typed lowering names a stack slot: by its display name, as
    /// <c>IlValueType.FromDynamic(definition.Name)</c>, rather than by the opaque runtime key a field
    /// contract carries.
    /// </summary>
    /// <remarks>
    /// This is a lookup, not a second resolver, and the distinction matters. It decides one thing only — the
    /// C type of a slot, a 16-byte value rather than a scalar — and never whether a value is acceptable;
    /// that stays with the resolved contract and its definition pointer. Were two records in a module to
    /// share a display name this would not tell them apart, which is exactly as precise as the lowering it
    /// is reading: the lowering types the slot by that same name. Acceptance is never decided from it, so
    /// the imprecision cannot become a type hole.
    /// </remarks>
    internal static bool TryResolveRecordByDisplayName(
        BytecodeModule module, string? typeName, out int recordId)
    {
        recordId = -1;
        if (string.IsNullOrEmpty(typeName))
            return false;

        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        for (int index = 0; index < module.Records.Count; index++)
        {
            if (string.Equals(module.Records[index].Name, name, StringComparison.Ordinal))
            {
                recordId = index;
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a dynamic slot of this written type can only ever hold a value the runtime has.</summary>
    /// <remarks>
    /// <para>
    /// <c>Any</c> is the interesting case, and the answer depends on where the slot is. Written as a
    /// parameter or a return type it is refused: a value crossing that boundary comes from code the backend
    /// did not emit, and it could be a string, which the native runtime has no representation for.
    /// </para>
    /// <para>
    /// Inside a function it is accepted, and the reason is a property of the whole-function refusal rather
    /// than wishful thinking. The backend declines every operation that could bring an unrepresentable value
    /// into existence — a string constant, a list, a map, an enum, a class, a closure — and declines a
    /// function whose callee it could not emit. So within a function it accepted, the only values that exist
    /// are the ones its own emitted code produced: null, a boolean, a number, or a record. An <c>Any</c>
    /// slot there cannot hold anything else, because nothing else can be made.
    /// </para>
    /// <para>
    /// That argument is only as good as the refusal being airtight, which is why the subset is a refusal
    /// list rather than an allowance list: a new opcode is unsupported until someone writes its case, so a
    /// gap shows up as a function that falls back and not as a value the runtime cannot hold.
    /// </para>
    /// </remarks>
    private static bool IsRepresentableDynamic(BytecodeModule module, string? typeName, bool atBoundary) =>
        !string.IsNullOrEmpty(typeName) &&
            (atBoundary ? CModuleMemo.For(module).RepresentableAtBoundary : CModuleMemo.For(module).Representable)
                .GetOrAdd(typeName, name => IsRepresentableDynamicCore(module, name, atBoundary));

    private static bool IsRepresentableDynamicCore(BytecodeModule module, string? typeName, bool atBoundary)
    {
        if (string.IsNullOrEmpty(typeName))
            return false;
        if (TryResolveRecordByDisplayName(module, typeName, out _))
            return true;
        // A page value or a Json value (FletCDom.cs): a handle inside the unit, never at the entry point.
        if (FletCDom.IsHandleTypeName(typeName))
            return !atBoundary;
        // A Future (CFunctionEmitter.Futures.cs): a cell of the runtime's Future class inside the unit. Never at the
        // entry point: a C caller cannot await one (FletCLibrary refuses an async export for that reason).
        if (FletTypeFacts.IsFutureTypeName(typeName.TrimEnd('?')))
            return !atBoundary;
        // std.workers' handles (CFunctionEmitter.Workers.cs): proxy cells of the runtime's classes, inside the unit only.
        if (FletTypeFacts.IsSharedWorkerTypeName(typeName.TrimEnd('?')) || typeName.TrimEnd('?') == FletTypeFacts.WorkerStep)
            return !atBoundary;

        // A list is representable inside the unit. At the entry point it is not: a host could hand over a
        // list whose elements are not the type the signature names, and nothing native could tell.
        if (TryGetListElement(module, typeName) is not null)
            return !atBoundary;
        // Strings and maps: CValueModel.Strings.cs.
        if (IsRepresentableTextOrMap(module, typeName, atBoundary) is { } textOrMap)
            return textOrMap;
        // The other collections, like a list: CValueModel.Collections.cs.
        if (TryGetCollectionLayout(module, typeName) is not null)
            return !atBoundary;

        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(typeName);
        return resolved.Shape switch
        {
            // A record, by its definition. The one case the whole exercise is about.
            FletRuntimeTypeCheck.Kind.Record => true,
            // An Integer or a Float, both of which the runtime holds.
            FletRuntimeTypeCheck.Kind.Number => true,
            FletRuntimeTypeCheck.Kind.ExactKind => resolved.ValueKind is
                FletValueKind.Bool or FletValueKind.Integer or FletValueKind.Float or
                FletValueKind.Length or FletValueKind.LengthUnit,
            // A numeric type with a range is held at its own width, or boxed when it is nullable.
            FletRuntimeTypeCheck.Kind.Numeric => resolved.Numeric is { } numeric && ExactCType(numeric) is not null,
            FletRuntimeTypeCheck.Kind.Any => !atBoundary,
            // A type parameter the lowering left in a slot (`envelope.message`, an `M` of a generic async function):
            // the virtual machine holds whatever value it is, and so does a dynamic value here. Only a bare name
            // reaches this, once no record, class, enum, collection or page type has claimed it.
            FletRuntimeTypeCheck.Kind.Unresolved => !atBoundary && IsTypeParameterName(module, typeName),
            _ => false
        };
    }

    private static bool IsTypeParameterName(BytecodeModule module, string typeName) =>
        typeName.Length is > 0 and <= 2 && char.IsUpper(typeName[0]) && typeName.All(char.IsLetterOrDigit) &&
        !module.TryGetRecordDefinition(typeName, out _) &&
        !module.Classes.Any(definition => definition.Name == typeName);

    /// <summary>
    /// The suffix the runtime's helpers are named with, taken from the C type rather than from the
    /// lowering's numeric facts. A dynamic slot whose contract is <c>Int</c> is held as an <c>int64_t</c> and
    /// has no <c>FletNumericType</c> of its own, so asking the lowering would answer "not a number" about a
    /// value that plainly is one.
    /// </summary>
    internal static string? TryGetHelperSuffix(string? cType) => cType switch
    {
        "int64_t" => "i64",
        "double" => "f64",
        _ => null
    };

    /// <summary>Whether a C type is one of the runtime's floating-point representations.</summary>
    internal static bool IsFloatingPoint(string? cType) => cType is "double" or "float";

    /// <summary>The C identifier of a record definition's static table.</summary>
    internal static string RecordDefinitionName(int recordId) => $"flet_record_{recordId}";

    /// <summary>The C identifier of a typed cell's struct, where the record has one.</summary>
    internal static string RecordCellName(int recordId) => $"flet_record_{recordId}_cell";

    /// <summary>
    /// The C identifier of a typed record's value struct: its fields and nothing else, no header. This is
    /// how such a record crosses a call between two emitted functions — by value, in registers once the
    /// callee is inlined, exactly as a C programmer would pass it.
    /// </summary>
    internal static string RecordValueName(int recordId) => $"flet_record_{recordId}_value";

    /// <summary>
    /// The record a type passes as a value struct, or -1: a non-nullable record whose fields all have a
    /// typed layout. Nullable is excluded because a value struct has no way to say null.
    /// </summary>
    internal static int TryGetByValueRecord(BytecodeModule module, IlValueType type)
    {
        if (!type.IsDynamic || type.DynamicTypeName is not { } name || name.EndsWith('?'))
            return -1;
        return TryResolveRecordId(module, name, out int recordId) &&
            TryGetTypedFieldCTypes(module, module.Records[recordId]) is not null
                ? recordId
                : -1;
    }

    /// <summary>
    /// How a list's elements are laid out natively: their C type, the record they are when they are records,
    /// the static definition table naming the list's element type, and the element's own Froglet type.
    /// </summary>
    internal sealed record ListElement(string CType, int RecordId, string DefinitionName, IlValueType ElementType)
    {
        internal bool IsRecord => RecordId >= 0;

        /// <summary>Elements are counted references — objects, functions — rather than values (native-objects).</summary>
        internal bool HoldsReferences => CType == "FrogletValue";

        /// <summary>Whether the element type can reach back to the list, which makes the list a cycle candidate.</summary>
        internal bool Cyclic { get; init; }

        /// <summary>
        /// An enum a local holds as a tagged struct, held in the list as its boxed cell, as the virtual machine
        /// holds it (CValueModel.Objects.cs): its elements are read and written as dynamic values.
        /// </summary>
        internal bool Boxed { get; init; }

        /// <summary>The type an element is read as and converted to when it is stored.</summary>
        internal IlValueType SlotType => Boxed ? IlValueType.Dynamic : ElementType;
    }

    /// <summary>
    /// The element layout of a list type, or null when the native runtime has none: the list or its elements
    /// nullable, or an element that is not a scalar or a scalar record. Those elements hold no references,
    /// which is what keeps a list's count exact — a list of them cannot reach itself.
    /// </summary>
    internal static ListElement? TryGetListElement(BytecodeModule module, string? typeName)
    {
        // native-strings-maps: the gradual List, of elements of any kind (CValueModel.Strings.cs).
        if (IsGradualList(typeName))
            return BareListElement;
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?') ||
            !FletTypeFacts.TryGetListElementType(typeName, out string element))
        {
            return null;
        }
        // native-objects: elements that are counted references — objects, functions, nested lists, Any.
        if (element.EndsWith('?'))
            return TryGetReferenceListElement(module, element);

        IlValueType elementType = IlValueType.FromDynamic(element);
        if (TryGetDynamicScalarType(module, element) is { } scalar)
            return new ListElement(scalar, -1, $"flet_list_{scalar.Replace("_t", string.Empty, StringComparison.Ordinal)}", elementType);

        int recordId = TryGetByValueRecord(module, elementType);
        return recordId >= 0
            ? new ListElement(RecordValueName(recordId), recordId, $"flet_list_record_{recordId}", elementType)
            : TryGetReferenceListElement(module, element);
    }

    /// <summary>The static definition of a list element type, as C.</summary>
    internal static string RenderListDefinition(BytecodeModule module, ListElement element)
    {
        string kind = element.IsRecord ? "FROGLET_RECORD" : element.HoldsReferences ? "FROGLET_NULL" : SlotKind(element.CType)!;
        string name = element.IsRecord ? $"List<{module.Records[element.RecordId].Name}>"
            : element.HoldsReferences ? $"List<{element.ElementType.DisplayName.Replace("\"", "\\\"", StringComparison.Ordinal)}>"
            : $"List<{element.CType}>";
        string record = element.IsRecord ? $"&{RecordDefinitionName(element.RecordId)}" : "NULL";
        return $"FROGLET_MAYBE_UNUSED static const FrogletListDef {element.DefinitionName} = " +
            $"{{ \"{name}\", {kind}, (uint16_t)sizeof({element.CType}), {record}, " +
            $"{(element.HoldsReferences ? "true" : "false")}, {(element.Cyclic ? "true" : "false")} }};";
    }

    /// <summary>The member name of one field inside a typed cell.</summary>
    internal static string RecordFieldName(int fieldIndex) => $"f{fieldIndex}";

    /// <summary>
    /// The C type of each field when the record has a typed layout, or null when it is uniform. The emitter
    /// reads this to touch a field directly: going through the runtime's generic accessor costs a test of
    /// the layout and a switch on the kind, which measured as much as the layout saved.
    /// </summary>
    internal static string[]? TryGetTypedFieldCTypes(BytecodeModule module, FletRecordDefinition definition) =>
        TryGetTypedFieldCTypes(module, definition, []);

    /// <remarks>
    /// A field may itself be a non-nullable record with a typed layout: it is then held inline, as that
    /// record's value struct. A record of records was the one record shape the backend still built as cells
    /// — the suite's <c>nested</c> kernel, a body holding a position and a velocity, ran at 3.25x C# and 31x
    /// the hand-written C that passes nested structs by value. A record cannot contain itself without a
    /// nullable field, which is never inline, but the walk keeps the records it is inside anyway.
    /// </remarks>
    private static string[]? TryGetTypedFieldCTypes(
        BytecodeModule module, FletRecordDefinition definition, HashSet<FletRecordDefinition> enclosing)
    {
        if (definition.Fields.Count == 0 || !enclosing.Add(definition))
            return null;
        try
        {
            string[] types = new string[definition.Fields.Count];
            for (int index = 0; index < definition.Fields.Count; index++)
            {
                FletRecordFieldDefinition field = definition.Fields[index];
                string contract = field.RuntimeTypeName ?? field.TypeName;
                if (TryGetDynamicScalarType(module, contract) is { } cType)
                {
                    types[index] = cType;
                    continue;
                }
                if (TryGetInlineRecord(module, contract) is not { } inner ||
                    TryGetTypedFieldCTypes(module, module.Records[inner], enclosing) is null)
                    return null;
                types[index] = RecordValueName(inner);
            }

            return types;
        }
        finally
        {
            enclosing.Remove(definition);
        }
    }

    /// <summary>The record a field contract names when it can be held inline: non-nullable, and a record.</summary>
    private static int? TryGetInlineRecord(BytecodeModule module, string contract)
    {
        if (contract.EndsWith('?'))
            return null;
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
        if (resolved.Nullable)
            return null;
        return TryResolveRecordId(module, contract, out int recordId) ? recordId : null;
    }

    /// <summary>The inline record a typed field C type names, or -1 for a scalar.</summary>
    internal static int InlineRecordOf(string cType) =>
        cType.StartsWith("flet_record_", StringComparison.Ordinal) && cType.EndsWith("_value", StringComparison.Ordinal) &&
        int.TryParse(cType.AsSpan("flet_record_".Length, cType.Length - "flet_record_".Length - "_value".Length),
            out int recordId)
            ? recordId
            : -1;

    /// <summary>
    /// The static contract tables a unit needs for its runtime type checks, beyond the per-field ones. A
    /// <c>CheckType</c> against a written name is the same resolved contract as a field's, so it is rendered
    /// the same way and from the same resolver.
    /// </summary>
    internal sealed class CheckRegistry(BytecodeModule module, Action<int> useRecord)
    {
        private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

        /// <summary>native-objects: the unit's object model, for class and function contracts.</summary>
        internal CObjectModel? Objects { get; set; }
        private readonly List<string> _definitions = [];

        /// <summary>Registers a type name and returns its table's C identifier, or null if unrenderable.</summary>
        internal string? TryRegister(string typeName)
        {
            if (_names.TryGetValue(typeName, out string? existing))
                return existing;
            if (TryRegisterResult(typeName) is { } result)
                return result.Length == 0 ? null : result;
            if (!TryRenderCheck(module, typeName, useRecord, out string? rendered, Objects))
                return null;

            string name = $"flet_check_{_names.Count}";
            _names[typeName] = name;
            _definitions.Add($"FROGLET_MAYBE_UNUSED static const FrogletFieldCheck {name} = {rendered};");
            return name;
        }

        /// <summary>
        /// A Result contract: its payloads' checks registered first, then its own table pointing at them and at
        /// the unit's Ok and Err variants. Null when the name is not a Result, empty when it cannot be rendered.
        /// </summary>
        private string? TryRegisterResult(string typeName)
        {
            bool nullable = typeName.EndsWith('?');
            string bare = nullable ? typeName[..^1] : typeName;
            if (!FletTypeFacts.TryGetResultTypes(bare, out string success, out string error))
                return null;
            int resultId = IndexOfEnum(module, FletTypeFacts.Result);
            if (resultId < 0)
                return string.Empty;
            List<FletEnumVariantDefinition> variants = [.. module.Enums[resultId].Variants];
            int ok = variants.FindIndex(variant => variant.Name == "Ok");
            int err = variants.FindIndex(variant => variant.Name == "Err");
            if (ok < 0 || err < 0)
                return string.Empty;
            // Result<Void, E>: Ok carries nothing, which the virtual machine holds as null.
            string? okCheck = success == FletTypeFacts.Void ? TryRegister(FletTypeFacts.Any + "?") : TryRegister(success);
            string? errCheck = TryRegister(error);
            if (okCheck is null || errCheck is null)
                return string.Empty;
            Objects?.UseCheckedEnum(resultId);
            foreach (int record in RecordsOfEnum(module, resultId))
                useRecord(record);
            string name = $"flet_check_{_names.Count}";
            _names[typeName] = name;
            string table = VariantTableName(resultId);
            _definitions.Add($"FROGLET_MAYBE_UNUSED static const FrogletResultCheck {name}_result = {{ &{table}[{ok}], " +
                $"&{table}[{err}], &{okCheck}, &{errCheck} }};");
            _definitions.Add($"FROGLET_MAYBE_UNUSED static const FrogletFieldCheck {name} = {{ FROGLET_CHECK_RESULT, 0, " +
                $"{(nullable ? "true" : "false")}, (const FrogletRecordDef *)(const void *)&{name}_result }};");
            return name;
        }

        internal string Render() => _definitions.Count == 0
            ? string.Empty
            : string.Join(Environment.NewLine, _definitions) + Environment.NewLine + Environment.NewLine;
    }

    /// <summary>
    /// Emits the static tables: one definition per record, each with its fields' resolved contracts. Identity
    /// is the address of the definition, which is what makes two records with identical fields different
    /// types natively, exactly as comparing <c>FletRecordDefinition</c> by reference does interpreted.
    /// </summary>
    /// <summary>
    /// The record id a contract names, in either spelling: the opaque runtime key a field contract carries,
    /// or the source-visible name the typed lowering uses for a stack slot.
    /// </summary>
    internal static bool TryResolveRecordId(BytecodeModule module, string contract, out int recordId)
    {
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
        if (resolved.Shape is FletRuntimeTypeCheck.Kind.Record)
        {
            recordId = IndexOfRecord(module, resolved.Record!);
            return recordId >= 0;
        }

        return TryResolveRecordByDisplayName(module, contract, out recordId);
    }

    /// <summary>
    /// Adds every record reachable through the field contracts of the given ones. A record typed by another
    /// needs that one's table declared too, or its contract would point at a definition the unit never
    /// emitted — which C would reject, but only after the emitter had already decided it was finished.
    /// </summary>
    internal static void ExpandRecordClosure(BytecodeModule module, HashSet<int> recordIds)
    {
        Queue<int> pending = new(recordIds);
        while (pending.Count > 0)
        {
            FletRecordDefinition definition = module.Records[pending.Dequeue()];
            foreach (FletRecordFieldDefinition field in definition.Fields)
            {
                string contract = field.RuntimeTypeName ?? field.TypeName;
                if (TryResolveRecordId(module, contract, out int nested) && recordIds.Add(nested))
                    pending.Enqueue(nested);
            }
        }
    }

    internal static bool TryEmitRecordTables(
        BytecodeModule module, IReadOnlySet<int> recordIds, out string? tables, out FletCFallbackReason? reason,
        CObjectModel? objects = null)
    {
        tables = null;
        reason = null;
        if (recordIds.Count == 0)
        {
            tables = string.Empty;
            return true;
        }

        StringBuilder builder = new();

        // Forward declarations first, so a record whose field is typed by a later record still compiles.
        foreach (int recordId in recordIds.Order())
            builder.Append("static const FrogletRecordDef ").Append(RecordDefinitionName(recordId)).AppendLine(";");
        builder.AppendLine();

        foreach (int recordId in InlineDependencyOrder(module, recordIds))
        {
            FletRecordDefinition definition = module.Records[recordId];
            builder.Append("static const FrogletFieldCheck ").Append(RecordDefinitionName(recordId))
                .AppendLine("_fields[] = {");
            foreach (FletRecordFieldDefinition field in definition.Fields)
            {
                string contract = field.RuntimeTypeName ?? field.TypeName;
                if (!TryRenderCheck(module, contract, _ => { }, out string? rendered, objects, recordField: true))
                {
                    reason = new FletCFallbackReason(
                        "FLETC1509",
                        $"Record field '{definition.Name}.{field.Name}' has the contract '{contract}', which " +
                        "the native runtime cannot check; the backend refuses rather than accept a value the " +
                        "interpreter would reject.");
                    return false;
                }
                builder.Append("    ").Append(rendered).AppendLine(",");
            }

            // A zero-field record still needs an array, because C has no zero-length one.
            if (definition.Fields.Count == 0)
                builder.AppendLine("    { FROGLET_CHECK_ANY, 0, true, NULL },");
            builder.AppendLine("};");

            // A typed layout, where every field is a scalar or a typed record the cell holds directly. It
            // halves the cell — a two-field record is 32 bytes rather than 48 — and, because nothing in such
            // a cell holds a reference, releasing one has nothing to walk.
            if (TryGetTypedFieldCTypes(module, definition) is { } fieldTypes)
            {
                // The cell, then the same members without the header: the record as it crosses a call by
                // value, and as it sits inline inside another record. The two share their members exactly —
                // a narrow scalar is widened through the same union in both — so the runtime can copy one
                // into the other as bytes. Offsets are C's own, through offsetof, so nothing here assumes a
                // layout.
                string members = RenderTypedMembers(fieldTypes);
                builder.Append("typedef struct ").Append(RecordCellName(recordId)).AppendLine(" {");
                builder.AppendLine("    FrogletRecordHeader header;");
                builder.Append(members);
                builder.Append("} ").Append(RecordCellName(recordId)).AppendLine(";");
                builder.Append("typedef struct ").Append(RecordValueName(recordId)).AppendLine(" {");
                builder.Append(members);
                builder.Append("} ").Append(RecordValueName(recordId)).AppendLine(";");

                builder.Append("static const FrogletFieldSlot ").Append(RecordDefinitionName(recordId))
                    .AppendLine("_slots[] = {");
                for (int field = 0; field < fieldTypes.Length; field++)
                {
                    int inner = InlineRecordOf(fieldTypes[field]);
                    builder.Append("    { (uint16_t)offsetof(").Append(RecordCellName(recordId)).Append(", ")
                        .Append(RecordFieldName(field)).Append("), ")
                        .Append(inner >= 0 ? "FROGLET_RECORD" : ScalarSlotKind(fieldTypes[field])).Append(", ")
                        .Append(inner >= 0 ? "&" + RecordDefinitionName(inner) : "NULL").AppendLine(" },");
                }
                builder.AppendLine("};");

                builder.Append("FROGLET_MAYBE_UNUSED static const FrogletRecordDef ").Append(RecordDefinitionName(recordId))
                    .Append(" = { \"").Append(definition.Name).Append("\", ")
                    .Append(definition.Fields.Count).Append(", ")
                    .Append(RecordDefinitionName(recordId)).Append("_fields, ")
                    .Append("(uint16_t)sizeof(").Append(RecordCellName(recordId)).Append("), ")
                    .Append(RecordDefinitionName(recordId)).AppendLine("_slots };");
                builder.AppendLine();
                continue;
            }

            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletRecordDef ").Append(RecordDefinitionName(recordId))
                .Append(" = { \"").Append(definition.Name).Append("\", ").Append(definition.Fields.Count)
                .Append(", ").Append(RecordDefinitionName(recordId)).AppendLine("_fields, 0, NULL };");
            builder.AppendLine();
        }

        tables = builder.ToString();
        return true;
    }

    /// <summary>
    /// Renders one resolved contract as a C initialiser. The resolution is read from
    /// <see cref="FletRuntimeTypeCheck"/>; nothing is decided here, which is the point — a second resolver
    /// would eventually accept a value the first one refuses, and natively that is a type hole.
    /// </summary>
    /// <param name="module">Module containing the type check.</param>
    /// <param name="contract">Contract to render.</param>
    /// <param name="useRecord">Records the record types the check needs.</param>
    /// <param name="rendered">C initializer on success.</param>
    /// <param name="objects">Available native object layouts.</param>
    /// <param name="recordField">
    /// A record field's contract. A map whose keys or values are held as dynamic values (<c>Map&lt;String, Item&gt;</c>,
    /// laid out <c>flet_map_text_any</c>) is then checked by that layout as a typed map is: a gradual <c>Map</c>, laid
    /// out <c>flet_map_any_any</c>, fails the field's contract where the virtual machine, which tests the kind alone,
    /// takes it — as a gradual list in a <c>List&lt;T&gt;</c> field does. Elsewhere (a function value's parameter,
    /// Docs/froglet/c-abi.md) such a map stays unchecked natively and the function is refused.
    /// </param>
    private static bool TryRenderCheck(
        BytecodeModule module, string contract, Action<int> useRecord, out string? rendered,
        CObjectModel? objects = null, bool recordField = false)
    {
        rendered = null;
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
        // A typed collection's contract resolves without its `?` (`List<String>?` is the kind List, not nullable):
        // the written `?` is what makes null acceptable to it.
        string nullable = resolved.Nullable || contract.EndsWith('?') ? "true" : "false";

        // A collection instance: its kind and its layout, which the virtual machine's erased check does not
        // look at but a native cell's elements depend on.
        if (objects is not null &&
            TryGetCollectionLayout(module, contract.EndsWith('?') ? contract[..^1] : contract) is { } collection)
        {
            objects.UseCollection(collection);
            rendered = RenderCollectionCheck(collection, contract.EndsWith('?'));
            return true;
        }

        // A typed List or Map (List<String>, List<Item>, Map<String, Int>): its kind and its layout, as for the
        // collections above. The virtual machine tests the kind alone; a native list or map is stored by its
        // element type, so one laid out for another type (a gradual list that went through Any) fails the
        // contract instead of being misread.
        if (objects is not null)
        {
            // The resolver leaves a List or a Map unresolved, nullable or not, so whether null passes is read
            // from the written name: `List<T>?` resolved as not nullable refused the null the VM accepts.
            string bare = contract.EndsWith('?') ? contract[..^1] : contract;
            string collectionNullable = contract.EndsWith('?') ? "true" : "false";
            // An enum (not a Result, whose type arguments the variant alone does not tell): a boxed enum whose
            // variant is one of its table's, as FletTypeFacts.IsValueAssignableTo tests an enum value.
            if (!FletTypeFacts.TryGetResultTypes(bare, out _, out _) && IndexOfEnum(module, bare) is >= 0 and var enumId &&
                module.Enums[enumId].Name != FletTypeFacts.Result && TryGetBoxedEnum(module, bare) == enumId)
            {
                objects.UseCheckedEnum(enumId);
                foreach (int record in RecordsOfEnum(module, enumId, objects))
                    useRecord(record);
                rendered = $"{{ FROGLET_CHECK_ENUM, {module.Enums[enumId].Variants.Count}, {nullable}, " +
                    $"{VariantTableName(enumId)} }}";
                return true;
            }
            if (FletTypeFacts.IsListType(bare) && !IsGradualList(bare) &&
                TryGetListElement(module, bare) is { } element && !IsBareList(element))
            {
                objects.UseCheckedList(element);
                if (element.IsRecord)
                    useRecord(element.RecordId);
                rendered = $"{{ FROGLET_CHECK_COLLECTION, FROGLET_LIST, {collectionNullable}, " +
                    $"(const FrogletRecordDef *)(const void *)&{element.DefinitionName} }}";
                return true;
            }
            // `List`, `List<Any>` and `List<Any?>`, the gradual list: any list whose elements are
            // held as dynamic values, laid out as the gradual list is (FROGLET_CHECK_COLLECTION fits a list laid
            // out alike under another name: List<Node>, List<String>). A list of scalars, which the virtual
            // machine accepts too, is refused rather than misread.
            if (IsGradualList(bare))
            {
                objects.UseCheckedList(BareListElement);
                rendered = $"{{ FROGLET_CHECK_COLLECTION, FROGLET_LIST, {collectionNullable}, " +
                    $"(const FrogletRecordDef *)(const void *)&{BareListElement.DefinitionName} }}";
                return true;
            }
            if (FletTypeFacts.IsMapType(bare) && bare != FletTypeFacts.Map &&
                TryGetMapLayout(module, bare) is { } map)
            {
                objects.UseCheckedMap(map);
                rendered = $"{{ FROGLET_CHECK_COLLECTION, FROGLET_MAP, {collectionNullable}, " +
                    $"(const FrogletRecordDef *)(const void *)&{map.DefinitionName} }}";
                return true;
            }
        }

        // A field declared with a record's source-visible name, where the compiler did not also record a
        // runtime contract for it. The resolver keys on the runtime name, so the display name reaches here
        // unresolved; the check it produces is the same nominal one, against the same definition.
        if (resolved.Shape is FletRuntimeTypeCheck.Kind.Unresolved &&
            TryResolveRecordByDisplayName(module, contract, out int namedRecord))
        {
            useRecord(namedRecord);
            rendered = $"{{ FROGLET_CHECK_RECORD, 0, {(contract.EndsWith('?') ? "true" : "false")}, " +
                $"&{RecordDefinitionName(namedRecord)} }}";
            return true;
        }

        // An Error: an Error value, or an object of a class that extends Error, as the virtual machine accepts.
        if ((contract.EndsWith('?') ? contract[..^1] : contract) == FletTypeFacts.Error)
        {
            rendered = $"{{ FROGLET_CHECK_ERROR, 0, {(contract.EndsWith('?') ? "true" : "false")}, NULL }}";
            return true;
        }

        // A Future<T>: a cell of the runtime's Future class, T erased as the virtual machine erases it.
        if (FletTypeFacts.IsFutureTypeName(contract.EndsWith('?') ? contract[..^1] : contract))
        {
            rendered = $"{{ FROGLET_CHECK_FUTURE, 0, {(contract.EndsWith('?') ? "true" : "false")}, NULL }}";
            return true;
        }

        // A Worker<T>, a WorkerChannel<T> or a WorkerStep: a proxy cell of the runtime's class (froglet-rt-workers.h),
        // T erased as the virtual machine erases it.
        string workerBare = contract.EndsWith('?') ? contract[..^1] : contract;
        string? workerSet = workerBare == FletTypeFacts.WorkerStep ? "froglet_worker_step_class_set"
            : !FletTypeFacts.IsSharedWorkerTypeName(workerBare) ? null
            : FletTypeFacts.IsWorkerChannelTypeName(workerBare) ? "froglet_channel_class_set"
            : "froglet_worker_class_set";
        if (workerSet is not null)
        {
            rendered = $"{{ FROGLET_CHECK_CLASS, 0, {(contract.EndsWith('?') ? "true" : "false")}, " +
                $"(const FrogletRecordDef *)(const void *)&{workerSet} }}";
            return true;
        }

        switch (resolved.Shape)
        {
            case FletRuntimeTypeCheck.Kind.Any:
                // An Any field accepts whatever exists, and inside a function the backend accepted the only
                // values that exist are ones it emitted. A record is never written from outside that.
                rendered = $"{{ FROGLET_CHECK_ANY, 0, {nullable}, NULL }}";
                return true;

            case FletRuntimeTypeCheck.Kind.Number:
                rendered = $"{{ FROGLET_CHECK_NUMBER, 0, {nullable}, NULL }}";
                return true;

            case FletRuntimeTypeCheck.Kind.ExactKind:
            {
                if (TryRenderKind(resolved.ValueKind) is not { } kind)
                    return false;
                rendered = $"{{ FROGLET_CHECK_EXACT_KIND, {kind}, {nullable}, NULL }}";
                return true;
            }

            case FletRuntimeTypeCheck.Kind.Numeric:
            {
                if (resolved.Numeric is not { } numeric || ExactCType(numeric) is not { } exact)
                    return false;
                // A 64-bit contract is a kind test. A narrower one is the range the virtual machine tests,
                // named by the width's slot kind, so the runtime checks exactly FletNumericType.Contains.
                if (numeric.BitWidth == 64 && exact != "uint64_t")
                {
                    string kind = numeric.IsInteger ? "FROGLET_INTEGER" : "FROGLET_FLOAT";
                    rendered = $"{{ FROGLET_CHECK_EXACT_KIND, {kind}, {nullable}, NULL }}";
                    return true;
                }
                rendered = $"{{ FROGLET_CHECK_WIDTH, {SlotKind(exact)}, {nullable}, NULL }}";
                return true;
            }

            case FletRuntimeTypeCheck.Kind.Record:
            {
                int recordId = IndexOfRecord(module, resolved.Record!);
                if (recordId < 0)
                    return false;
                useRecord(recordId);
                rendered = $"{{ FROGLET_CHECK_RECORD, 0, {nullable}, &{RecordDefinitionName(recordId)} }}";
                return true;
            }

            // native-objects: a user class, interface or function type takes precedence over DOM handle names
            // (so a module declaring `class Document` checks that class rather than `FROGLET_HANDLE`).
            default:
                if (TryRenderObjectCheck(objects, contract, out rendered))
                    return true;
                if (FletCDom.IsHandleTypeName(contract))
                {
                    rendered = $"{{ FROGLET_CHECK_EXACT_KIND, FROGLET_HANDLE, {(contract.EndsWith('?') ? "true" : "false")}, NULL }}";
                    return true;
                }
                return false;
        }
    }

    /// <summary>
    /// Every scalar field occupies eight bytes, whatever its width.
    /// </summary>
    /// <remarks>
    /// A <c>Bool</c> wastes seven of them, which is the price of every offset being naturally aligned
    /// without the emitter reasoning about padding. A record of booleans is rare, and getting alignment
    /// subtly wrong would be a misaligned load — undefined behaviour rather than a slow program.
    /// </remarks>
    /// <summary>
    /// The members of a typed cell and of its value struct, which must be the same: natural C layout, every
    /// field at its own size and alignment. The value struct is also what an extern C function receives for
    /// a record passed by value, so it has to be the struct a C programmer would declare; and since the cell
    /// is the shared header followed by exactly these members, its payload is the value struct byte for byte.
    /// Offsets are read back with offsetof, so no slot table assumes a width any more — the cell used to pad
    /// every field to eight bytes for that.
    /// </summary>
    private static string RenderTypedMembers(string[] fieldTypes)
    {
        StringBuilder members = new();
        for (int field = 0; field < fieldTypes.Length; field++)
            members.Append("    ").Append(fieldTypes[field]).Append(' ').Append(RecordFieldName(field)).AppendLine(";");
        return members.ToString();
    }

    private static string ScalarSlotKind(string cType) =>
        SlotKind(cType) ?? throw new InvalidOperationException($"No slot kind for the C type '{cType}'.");

    /// <summary>
    /// The records in an order where every record held inline by another comes first: C needs a struct's
    /// definition before a struct that contains it. Ties keep the records' own order, so output is stable.
    /// </summary>
    private static List<int> InlineDependencyOrder(BytecodeModule module, IReadOnlySet<int> recordIds)
    {
        List<int> ordered = [];
        HashSet<int> placed = [];
        void Place(int recordId)
        {
            if (!placed.Add(recordId))
                return;
            if (TryGetTypedFieldCTypes(module, module.Records[recordId]) is { } fieldTypes)
            {
                foreach (string fieldType in fieldTypes)
                {
                    int inner = InlineRecordOf(fieldType);
                    if (inner >= 0 && recordIds.Contains(inner))
                        Place(inner);
                }
            }
            ordered.Add(recordId);
        }
        foreach (int recordId in recordIds.Order())
            Place(recordId);
        return ordered;
    }

    /// <summary>
    /// The runtime kind of each field, when every one of them is a non-nullable scalar — the condition for
    /// a typed layout. One nullable or reference-holding field and the whole record stays uniform, because
    /// a half-typed cell would need the release path to walk a mixture.
    /// </summary>

    /// <summary>
    /// Non-mutating probe for whether <see cref="TryRenderCheck"/> will succeed when given a <see cref="CObjectModel"/>.
    /// Used by <see cref="TryGetBoxedEnum"/> before a unit's object model is constructed.
    /// </summary>
    internal static bool CanRenderCheck(BytecodeModule module, string contract, HashSet<int>? activeEnums = null)
    {
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(contract);
        string bare = contract.EndsWith('?') ? contract[..^1] : contract;

        if (TryGetCollectionLayout(module, bare) is not null)
            return true;
        if (!FletTypeFacts.TryGetResultTypes(bare, out _, out _) && IndexOfEnum(module, bare) is >= 0 and var enumId &&
            module.Enums[enumId].Name != FletTypeFacts.Result)
        {
            if (activeEnums is not null && !activeEnums.Add(enumId))
                return true;
            HashSet<int> visited = activeEnums ?? [enumId];
            return CanRenderVariantChecks(module, enumId, visited);
        }
        if (FletTypeFacts.IsListType(bare) && !IsGradualList(bare) &&
            TryGetListElement(module, bare) is { } element && !IsBareList(element))
            return true;
        if (bare is "List<Any>" or "List<Any?>")
            return true;
        if (FletTypeFacts.IsMapType(bare) && bare != FletTypeFacts.Map &&
            TryGetMapLayout(module, bare) is { AnyKeys: false, AnyValues: false })
            return true;
        if (resolved.Shape is FletRuntimeTypeCheck.Kind.Unresolved &&
            TryResolveRecordByDisplayName(module, contract, out _))
            return true;
        if (bare == FletTypeFacts.Error || FletTypeFacts.IsFutureTypeName(bare))
            return true;
        if (bare == FletTypeFacts.WorkerStep || FletTypeFacts.IsSharedWorkerTypeName(bare))
            return true;
        if (FletCDom.IsHandleTypeName(contract))
            return true;
        return resolved.Shape switch
        {
            FletRuntimeTypeCheck.Kind.Any or FletRuntimeTypeCheck.Kind.Number => true,
            FletRuntimeTypeCheck.Kind.ExactKind => TryRenderKind(resolved.ValueKind) is not null,
            FletRuntimeTypeCheck.Kind.Numeric => resolved.Numeric is { } numeric && ExactCType(numeric) is not null,
            FletRuntimeTypeCheck.Kind.Record => IndexOfRecord(module, resolved.Record!) >= 0,
            _ => FletTypeFacts.IsFunctionType(contract) || CObjectModel.TryResolveClass(module, contract) is not null
        };
    }

    private static string? TryRenderKind(FletValueKind kind) => kind switch
    {
        FletValueKind.Bool => "FROGLET_BOOL",
        FletValueKind.Integer => "FROGLET_INTEGER",
        FletValueKind.Float => "FROGLET_FLOAT",
        FletValueKind.String => "FROGLET_STRING",
        FletValueKind.Length => "FROGLET_LENGTH",
        FletValueKind.LengthUnit => "FROGLET_LENGTH_UNIT",
        FletValueKind.List => "FROGLET_LIST",
        FletValueKind.Map => "FROGLET_MAP",
        _ => null
    };

    /// <summary>The module index of a record definition, which the resolved contract holds by reference.</summary>
    internal static int IndexOfRecord(BytecodeModule module, FletRecordDefinition definition)
    {
        for (int index = 0; index < module.Records.Count; index++)
        {
            if (ReferenceEquals(module.Records[index], definition))
                return index;
        }

        return -1;
    }
}
