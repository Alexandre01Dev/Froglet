using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Sum types natively: enums and <c>Result</c> as tagged value structs, and the <c>Error</c> value.
/// </summary>
/// <remarks>
/// <para>
/// An enum whose every payload is a scalar is held as a C struct — a tag and the payload fields — and never as
/// a cell. It is passed, returned and stored by value like any C struct, so there is nothing to count, nothing
/// to allocate, and clang takes it apart into registers the way it does a hand-written tagged union. On the
/// enums kernel that came out ahead of the hand-written C (0.12 ms against 0.15 ms), with the payload
/// arithmetic still going through the dynamic helpers, because the struct is all clang needs to see through.
/// </para>
/// <para>
/// Payload fields are laid out by payload <em>index</em>, shared between variants, rather than as a union of
/// one struct per variant: the virtual machine's <c>GetEnumPayload</c> names an index and not a variant, and
/// with this layout the read is one field whichever variant is there. Two variants that disagree on the C
/// type at an index get one field each, named with the type.
/// </para>
/// <para>
/// A <c>Result&lt;T, E&gt;</c> is laid out from its type arguments rather than from the built-in definition,
/// whose payloads are <c>Any?</c>: <c>Result&lt;Int, Int&gt;</c> is a struct like any scalar enum. A type
/// argument of <c>Never</c> is a variant that cannot be built, and has no field.
/// </para>
/// <para>
/// Everything else — a payload holding a string, a record, a list, <c>Any</c> or a nullable — has no struct,
/// and a slot of such a type is refused for now rather than given a representation that would have to count
/// references from inside a struct the rest of the emitter copies freely.
/// </para>
/// </remarks>
internal static partial class CValueModel
{
    /// <summary>The C type of an <c>Error</c> value: a code and a message with static storage.</summary>
    internal const string ErrorCType = "froglet_error_value";

    private const string EnumPrefix = "flet_enum_";
    private const string ResultPrefix = "flet_result_";
    private const string ValueSuffix = "_value";

    /// <summary>One payload field of a sum struct.</summary>
    internal sealed record SumField(string Name, string CType);

    /// <summary>
    /// One variant: whether it can exist in this layout at all, and the field each of its payloads lives in.
    /// <paramref name="PayloadTypes"/> are the contracts the payloads were checked against.
    /// </summary>
    internal sealed record SumVariant(string Name, bool Present, SumField[] Payload, string[] PayloadTypes);

    /// <summary>A sum type laid out as a value struct.</summary>
    internal sealed record SumLayout(string CName, int EnumId, string TypeName, SumVariant[] Variants, SumField[] Fields)
    {
        /// <summary>The variants that have a payload at <paramref name="index"/>.</summary>
        internal IEnumerable<int> VariantsWithPayload(int index) =>
            Enumerable.Range(0, Variants.Length)
                .Where(variant => Variants[variant].Present && Variants[variant].Payload.Length > index);
    }

    /// <summary>
    /// The C type of a sum-typed slot, or null when the type is not one this file represents. A sum struct is
    /// not accepted at the entry point: the host's ABI has no enum in it.
    /// </summary>
    internal static string? TryGetSumCType(BytecodeModule module, IlValueType type, bool atBoundary)
    {
        if (!type.IsDynamic || type.DynamicTypeName is not { } name)
            return null;

        // `Optional<T>` is the spelled-out form of `T?`, and has its representation.
        if (FletTypeFacts.TryGetOptionalValueType(name, out string valueType) &&
            !name.EndsWith('?'))
        {
            return TryGetCType(module, IlValueType.FromDynamic(valueType + "?"), atBoundary);
        }

        if (atBoundary)
            return null;
        if (name == FletTypeFacts.Error)
            return ErrorCType;
        // An Error? is null or a boxed Error (or an object of a class that extends Error), as the VM holds it.
        if (name == FletTypeFacts.Error + "?")
            return "FrogletValue";
        if (TryGetSumLayout(module, name)?.CName is { } layout)
            return layout;
        // Every other enum the runtime can check the payloads of is a boxed cell, a dynamic value like a record.
        return TryGetBoxedEnum(module, name) >= 0 ? "FrogletValue" : null;
    }

    private const string VariantsSuffix = "_variants";

    /// <summary>The static table of an enum's variant definitions, the identity of a boxed enum's cell.</summary>
    internal static string VariantTableName(int enumId) => $"{EnumPrefix}{enumId}{VariantsSuffix}";

    /// <summary>The pseudo type a function reports so its unit renders an enum's variant table.</summary>
    internal static string VariantTableUse(int enumId) => VariantTableName(enumId);

    /// <summary>
    /// The enum a type is when it is held boxed — an enum or a Result, nullable or not — or -1. An enum can be
    /// boxed when the runtime can check every payload contract its variants declare, since a cell's payloads are
    /// checked as they are written, exactly as MAKE_ENUM checks them.
    /// </summary>
    internal static int TryGetBoxedEnum(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName))
            return -1;
        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        int enumId = FletTypeFacts.TryGetResultTypes(name, out _, out _)
            ? IndexOfEnum(module, FletTypeFacts.Result)
            : IndexOfEnum(module, name);
        return enumId >= 0 && CanRenderVariantChecks(module, enumId) ? enumId : -1;
    }

    /// <summary>Whether every variant's payload checks can be rendered once a unit's object model is available.</summary>
    internal static bool CanRenderVariantChecks(BytecodeModule module, int enumId, HashSet<int>? activeEnums = null)
    {
        FletEnumDefinition definition = module.Enums[enumId];
        if (definition.Variants.Count is 0 or > 255)
            return false;
        HashSet<int> visited = activeEnums ?? [enumId];
        for (int variant = 0; variant < definition.Variants.Count; variant++)
        {
            string[] contracts = PayloadContracts(definition.Variants[variant]);
            for (int payload = 0; payload < contracts.Length; payload++)
            {
                if (!CanRenderCheck(module, contracts[payload], visited))
                    return false;
            }
        }
        return true;
    }

    /// <summary>The payload contracts a variant of a definition declares.</summary>
    internal static string[] PayloadContracts(FletEnumVariantDefinition variant) =>
        Enumerable.Range(0, variant.PayloadTypes.Count)
            .Select(index => variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index])
            .ToArray();

    /// <summary>Each variant's payload checks as C initialisers, or null when one cannot be rendered.</summary>
    private static string[][]? TryRenderVariantChecks(BytecodeModule module, int enumId, Action<int> useRecord,
        CObjectModel? objects = null)
    {
        FletEnumDefinition definition = module.Enums[enumId];
        if (definition.Variants.Count is 0 or > 255)
            return null;
        string[][] checks = new string[definition.Variants.Count][];
        for (int variant = 0; variant < checks.Length; variant++)
        {
            string[] contracts = PayloadContracts(definition.Variants[variant]);
            checks[variant] = new string[contracts.Length];
            for (int payload = 0; payload < contracts.Length; payload++)
            {
                if (!TryRenderCheck(module, contracts[payload], useRecord, out string? rendered, objects))
                    return null;
                checks[variant][payload] = rendered!;
            }
        }

        return checks;
    }

    /// <summary>The records an enum's payload contracts name, which the unit has to declare before it.</summary>
    internal static IEnumerable<int> RecordsOfEnum(BytecodeModule module, int enumId, CObjectModel? objects = null)
    {
        List<int> records = [];
        TryRenderVariantChecks(module, enumId, records.Add, objects);
        return records;
    }

    /// <summary>Registers all records, classes, signatures and collections referenced by used sum-type variant tables.</summary>
    internal static void PrepareSumTypes(BytecodeModule module, IEnumerable<string> cNames, HashSet<int> usedRecords,
        CObjectModel objects)
    {
        string[] names = cNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        SumLayout[] layouts = names.Select(name => TryGetSumLayoutByCName(module, name))
            .OfType<SumLayout>().ToArray();
        SortedSet<int> tables = [];
        foreach (string name in names)
        {
            if (name.StartsWith(EnumPrefix, StringComparison.Ordinal) &&
                name.EndsWith(VariantsSuffix, StringComparison.Ordinal) &&
                int.TryParse(name[EnumPrefix.Length..^VariantsSuffix.Length], NumberStyles.None,
                    CultureInfo.InvariantCulture, out int enumId) && enumId < module.Enums.Count)
                tables.Add(enumId);
        }
        foreach (SumLayout used in layouts)
            tables.Add(used.EnumId);
        foreach (int enumId in tables)
            TryRenderVariantChecks(module, enumId, record => usedRecords.Add(record), objects);
    }

    private static void RenderVariantTable(BytecodeModule module, int enumId, StringBuilder builder,
        CObjectModel? objects = null)
    {
        FletEnumDefinition definition = module.Enums[enumId];
        string[][] checks = TryRenderVariantChecks(module, enumId, _ => { }, objects)!;
        string table = VariantTableName(enumId);
        for (int variant = 0; variant < checks.Length; variant++)
        {
            builder.Append("static const FrogletFieldCheck ").Append(table).Append(variant).AppendLine("_checks[] = {");
            foreach (string check in checks[variant])
                builder.Append("    ").Append(check).AppendLine(",");
            // C has no zero-length array, and a variant without payloads is common.
            if (checks[variant].Length == 0)
                builder.AppendLine("    { FROGLET_CHECK_ANY, 0, true, NULL },");
            builder.AppendLine("};");
        }

        builder.Append("FROGLET_MAYBE_UNUSED static const FrogletRecordDef ").Append(table).Append('[')
            .Append(checks.Length).AppendLine("] = {");
        for (int variant = 0; variant < checks.Length; variant++)
        {
            builder.Append("    { \"").Append(definition.Name).Append('.').Append(definition.Variants[variant].Name)
                .Append("\", ").Append(checks[variant].Length).Append(", ").Append(table).Append(variant)
                .AppendLine("_checks, 0, NULL },");
        }
        builder.AppendLine("};");
        builder.AppendLine();
    }

    /// <summary>
    /// The box and unbox of a struct layout: the cell a value struct becomes where something needs a dynamic
    /// value, and the struct a dynamic value is read back as. Unboxing tests the value against the layout's
    /// own type — the enum, the variant, and each payload's contract — and fails as CHECK_TYPE does.
    /// </summary>
    private static void RenderBoxing(BytecodeModule module, SumLayout layout, StringBuilder builder)
    {
        string table = VariantTableName(layout.EnumId);
        string cName = layout.CName;
        builder.Append("FROGLET_MAYBE_UNUSED static inline FrogletValue ").Append(cName).Append("_box(")
            .Append(cName).AppendLine(" value, FrogletStatus *status) {");
        builder.Append("    FrogletValue boxed = froglet_enum_new(&").Append(table).AppendLine("[value.tag], status);");
        builder.AppendLine("    if (boxed.kind != FROGLET_ENUM)");
        builder.AppendLine("        return boxed;");
        builder.AppendLine("    FrogletRecord *cell = froglet_as_record(boxed);");
        builder.AppendLine("    (void)cell;");
        builder.AppendLine("    switch (value.tag) {");
        for (int variant = 0; variant < layout.Variants.Length; variant++)
        {
            SumVariant item = layout.Variants[variant];
            if (!item.Present || item.Payload.Length == 0)
                continue;
            builder.Append("    case ").Append(variant).AppendLine("u:");
            for (int payload = 0; payload < item.Payload.Length; payload++)
            {
                builder.Append("        cell->fields[").Append(payload).Append("] = ")
                    .Append(BoxScalar(item.Payload[payload].CType, $"value.{item.Payload[payload].Name}"))
                    .AppendLine(";");
            }
            builder.AppendLine("        break;");
        }
        builder.AppendLine("    default:");
        builder.AppendLine("        break;");
        builder.AppendLine("    }");
        builder.AppendLine("    return boxed;");
        builder.AppendLine("}");

        builder.Append("FROGLET_MAYBE_UNUSED static inline ").Append(cName).Append(' ').Append(cName)
            .AppendLine("_unbox(FrogletValue value, FrogletStatus *status) {");
        builder.Append("    ").Append(cName).AppendLine(" result = {0};");
        builder.Append("    switch (froglet_variant_index(value, ").Append(table).Append(", ")
            .Append(layout.Variants.Length).AppendLine(")) {");
        for (int variant = 0; variant < layout.Variants.Length; variant++)
        {
            SumVariant item = layout.Variants[variant];
            if (!item.Present)
                continue;
            builder.Append("    case ").Append(variant).AppendLine(":");
            for (int payload = 0; payload < item.Payload.Length; payload++)
            {
                // The payload's contract, then a read at its width: a value that passed cannot fail the read.
                TryRenderCheck(module, item.PayloadTypes[payload], _ => { }, out string? check);
                builder.Append("        if (!froglet_check_accepts(&(const FrogletFieldCheck)").Append(check)
                    .Append(", froglet_enum_payload(value, ").Append(payload).AppendLine(")))");
                builder.AppendLine("            break;");
            }
            builder.Append("        result.tag = ").Append(variant).AppendLine("u;");
            for (int payload = 0; payload < item.Payload.Length; payload++)
            {
                builder.Append("        result.").Append(item.Payload[payload].Name).Append(" = ")
                    .Append(ReadScalar(item.Payload[payload].CType, $"froglet_enum_payload(value, {payload})"))
                    .AppendLine(";");
            }
            builder.AppendLine("        return result;");
        }
        builder.AppendLine("    default:");
        builder.AppendLine("        break;");
        builder.AppendLine("    }");
        builder.Append("    froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
            .Append(layout.TypeName).AppendLine("'.\");");
        builder.AppendLine("    return result;");
        builder.AppendLine("}");
        builder.AppendLine();
    }

    private static string BoxScalar(string cType, string expression) => cType switch
    {
        // The cell owns a count; the struct's literal had none to give it.
        TextFieldCType => $"froglet_retain({expression})",
        "bool" => $"froglet_from_bool({expression})",
        "double" => $"froglet_from_f64({expression})",
        "float" => $"froglet_from_f64((double)({expression}))",
        _ => $"froglet_from_i64((int64_t)({expression}))"
    };

    private static string ReadScalar(string cType, string expression) => cType switch
    {
        // Borrowed without a count: by the module's own test the string is a literal, which is never freed.
        TextFieldCType => expression,
        "bool" => $"froglet_as_bool({expression})",
        "double" => $"froglet_as_f64({expression})",
        "float" => $"(float)froglet_as_f64({expression})",
        _ => $"({cType})froglet_as_i64({expression})"
    };

    /// <summary>Whether a C type is one of the sum structs this file declares.</summary>
    internal static bool IsSumCType(string? cType) =>
        cType is not null && cType.EndsWith(ValueSuffix, StringComparison.Ordinal) &&
        (cType.StartsWith(EnumPrefix, StringComparison.Ordinal) ||
            cType.StartsWith(ResultPrefix, StringComparison.Ordinal));

    /// <summary>The enum definition with a given name, or -1.</summary>
    internal static int IndexOfEnum(BytecodeModule module, string name)
    {
        for (int index = 0; index < module.Enums.Count; index++)
        {
            if (string.Equals(module.Enums[index].Name, name, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    /// <summary>The value-struct layout of a written type, or null when it has none.</summary>
    internal static SumLayout? TryGetSumLayout(BytecodeModule module, string? typeName) =>
        string.IsNullOrEmpty(typeName) ? null
            : CModuleMemo.For(module).Sums.GetOrAdd(typeName, name => TryGetSumLayoutCore(module, name));

    private static SumLayout? TryGetSumLayoutCore(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return null;

        if (FletTypeFacts.TryGetResultTypes(typeName, out string success, out string error))
        {
            int resultId = IndexOfEnum(module, FletTypeFacts.Result);
            if (resultId < 0)
                return null;
            string? successSuffix = ResultArgumentSuffix(module, success);
            string? errorSuffix = ResultArgumentSuffix(module, error);
            if (successSuffix is null || errorSuffix is null)
                return null;
            return BuildLayout(
                module, resultId, $"{ResultPrefix}{successSuffix}_{errorSuffix}{ValueSuffix}",
                FletTypeFacts.MakeResultType(success, error),
                variant => variant switch { "Ok" => [success], "Err" => [error], _ => null });
        }

        int enumId = IndexOfEnum(module, typeName);
        // The built-in Result has `Any?` payloads; only an instantiation of it has a layout.
        if (enumId < 0 || typeName == FletTypeFacts.Result)
            return null;
        FletEnumDefinition definition = module.Enums[enumId];
        return BuildLayout(module, enumId, $"{EnumPrefix}{enumId}{ValueSuffix}", definition.Name, variantName =>
        {
            FletEnumVariantDefinition variant = definition.Variants.First(item => item.Name == variantName);
            return Enumerable.Range(0, variant.PayloadTypes.Count)
                .Select(index => variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index])
                .ToArray();
        });
    }

    /// <summary>The layout a sum struct's C name stands for, read back from the name itself.</summary>
    internal static SumLayout? TryGetSumLayoutByCName(BytecodeModule module, string cName)
    {
        if (!IsSumCType(cName))
            return null;
        string body = cName[..^ValueSuffix.Length];
        if (body.StartsWith(EnumPrefix, StringComparison.Ordinal) &&
            int.TryParse(body[EnumPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int enumId) &&
            enumId < module.Enums.Count)
        {
            return TryGetSumLayout(module, module.Enums[enumId].Name);
        }

        string[] arguments = body[ResultPrefix.Length..].Split('_');
        if (arguments.Length != 2 || ResultArgumentFromSuffix(arguments[0]) is not { } success ||
            ResultArgumentFromSuffix(arguments[1]) is not { } error)
            return null;
        return TryGetSumLayout(module, FletTypeFacts.MakeResultType(success, error));
    }

    private static SumLayout? BuildLayout(
        BytecodeModule module, int enumId, string cName, string typeName, Func<string, string[]?> payloadTypes)
    {
        FletEnumDefinition definition = module.Enums[enumId];
        List<string[]?> types = [];
        List<string[]?> cTypes = [];
        foreach (FletEnumVariantDefinition variant in definition.Variants)
        {
            string[]? declared = payloadTypes(variant.Name);
            if (declared is null || declared.Contains(FletTypeFacts.Never))
            {
                // A variant that cannot be built in this instantiation has no fields.
                types.Add(null);
                cTypes.Add(null);
                continue;
            }

            string[] scalars = new string[declared.Length];
            for (int index = 0; index < declared.Length; index++)
            {
                if (TryGetPayloadCType(module, declared[index]) is not { } scalar)
                    return null;
                scalars[index] = scalar;
            }
            types.Add(declared);
            cTypes.Add(scalars);
        }

        // One field per payload index and C type; named by the index alone where every variant agrees.
        Dictionary<(int Index, string CType), SumField> fields = [];
        List<SumField> ordered = [];
        int width = cTypes.Count == 0 ? 0 : cTypes.Max(variant => variant?.Length ?? 0);
        for (int index = 0; index < width; index++)
        {
            string[] distinct = cTypes.Where(variant => variant is not null && variant.Length > index)
                .Select(variant => variant![index]).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string cType in distinct)
            {
                SumField field = new(
                    distinct.Length == 1 ? $"f{index}" : $"f{index}_{HelperSuffixOf(cType)}", cType);
                fields[(index, cType)] = field;
                ordered.Add(field);
            }
        }

        SumVariant[] variants = new SumVariant[definition.Variants.Count];
        for (int variant = 0; variant < variants.Length; variant++)
        {
            string[]? variantCTypes = cTypes[variant];
            variants[variant] = new SumVariant(
                definition.Variants[variant].Name,
                variantCTypes is not null,
                variantCTypes is null
                    ? []
                    : variantCTypes.Select((cType, index) => fields[(index, cType)]).ToArray(),
                types[variant] ?? []);
        }

        return new SumLayout(cName, enumId, typeName, variants, ordered.ToArray());
    }

    private static string HelperSuffixOf(string cType) => cType == TextFieldCType ? "str" : ScalarSuffix(cType) ?? cType;

    /// <summary>The C type of a String payload held in a value struct: a borrowed static literal.</summary>
    internal const string TextFieldCType = "FrogletValue";

    /// <summary>
    /// The C type a payload has inside a value struct: a scalar, or — where the module only ever puts string
    /// literals into enum payloads (see <see cref="HasOnlyStaticEnumStrings"/>) — a String, held as the literal's
    /// FrogletValue without a count, since a literal is immortal.
    /// </summary>
    internal static string? TryGetPayloadCType(BytecodeModule module, string contract) =>
        contract == FletTypeFacts.String
            ? HasOnlyStaticEnumStrings(module) ? TextFieldCType : null
            : TryGetDynamicScalarType(module, contract);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BytecodeModule, object> StaticEnumStrings = new();

    /// <summary>
    /// Whether every String the module puts into an enum payload is a string literal or a payload taken out of
    /// another enum, which by induction makes every String in every enum payload a literal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A literal is a static cell that is never freed, so a value struct can hold one with no count: copying
    /// the struct is copying a pointer to something that outlives the program, exactly as the hand-written C
    /// holds its <c>const char *</c>. A string built at runtime would need the struct to own a count, and the
    /// emitter copies structs freely, so a module that builds one keeps its enums with String payloads as cells.
    /// </para>
    /// <para>
    /// The test is on the bytecode, over the whole module rather than the unit, which can only keep cells where
    /// they were not needed. The compiler checks every payload against its declared type right before MAKE_ENUM,
    /// so a payload is a String exactly when that check is `String` — or when there is no check and the payload
    /// could be anything. Values only enter a native unit through its own code: the entry point takes scalars.
    /// </para>
    /// </remarks>
    internal static bool HasOnlyStaticEnumStrings(BytecodeModule module) =>
        (bool)StaticEnumStrings.GetValue(module, ComputeStaticEnumStrings);

    private static object ComputeStaticEnumStrings(BytecodeModule module)
    {
        IReadOnlyList<Instruction> code = module.Instructions;
        // A payload produced where another path joins could come from that path instead.
        HashSet<int> joins = [];
        foreach (Instruction instruction in code)
        {
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.EnterTry)
                joins.Add(instruction.Operand);
        }
        for (int index = 0; index < code.Count; index++)
        {
            if (code[index].OpCode != OpCode.MakeEnum)
                continue;
            if ((uint)code[index].Operand >= (uint)module.Enums.Count ||
                (uint)code[index].Operand2 >= (uint)module.Enums[code[index].Operand].Variants.Count)
                return false;
            int payloads = module.Enums[code[index].Operand].Variants[code[index].Operand2].PayloadTypes.Count;
            if (payloads == 0)
                continue;
            // Several payloads would need the stack walked back through arbitrary expressions; one is all a
            // Result has. Anything else could be a string built at runtime.
            if (payloads != 1)
            {
                if (VariantMayHoldString(module, code[index].Operand, code[index].Operand2))
                    return false;
                continue;
            }

            int producer = index - 1;
            string? checkedAs = null;
            if (producer >= 0 && code[producer].OpCode == OpCode.CheckType)
            {
                checkedAs = module.Constants[code[producer].Operand].Kind == FletValueKind.String
                    ? module.Constants[code[producer].Operand].AsString()
                    : null;
                producer--;
            }
            // Checked against a contract no String satisfies — a number, a record, an enum: not a String.
            if (checkedAs is not null && !ContractMayHoldString(module, checkedAs))
                continue;
            if (producer < 0 || joins.Contains(producer + 1) || joins.Contains(index))
                return false;
            bool literal = code[producer] is { OpCode: OpCode.LoadConstant } constant &&
                module.Constants[constant.Operand].Kind is FletValueKind.String or FletValueKind.Integer or
                    FletValueKind.Float or FletValueKind.Bool or FletValueKind.Null;
            bool forwarded = code[producer].OpCode == OpCode.GetEnumPayload;
            if (!literal && !forwarded)
                return false;
        }

        return true;
    }

    private static bool VariantMayHoldString(BytecodeModule module, int enumId, int variant) =>
        PayloadContracts(module.Enums[enumId].Variants[variant]).Any(contract => ContractMayHoldString(module, contract));

    /// <summary>
    /// Whether a value satisfying a contract can itself be a String. An enum or a record holding one does not
    /// count: it was built by a MAKE_ENUM or a record construction of its own, which is tested on its own terms.
    /// </summary>
    private static bool ContractMayHoldString(BytecodeModule module, string contract)
    {
        string name = contract.EndsWith('?') ? contract[..^1] : contract;
        if (name == FletTypeFacts.String || name == FletTypeFacts.Any)
            return true;
        if (TryGetDynamicScalarType(module, name) is not null || TryResolveRecordId(module, name, out _) ||
            FletTypeFacts.TryGetResultTypes(name, out _, out _) || IndexOfEnum(module, name) >= 0 ||
            name == FletTypeFacts.Error || TryGetListElement(module, name) is not null)
            return false;
        return true;
    }

    /// <summary>The name part a Result type argument contributes to its struct, or null without a layout.</summary>
    private static string? ResultArgumentSuffix(BytecodeModule module, string argument)
    {
        if (argument == FletTypeFacts.Never)
            return "none";
        return TryGetPayloadCType(module, argument) is { } scalar ? HelperSuffixOf(scalar) : null;
    }

    private static string? ResultArgumentFromSuffix(string suffix) => suffix switch
    {
        "none" => FletTypeFacts.Never,
        "str" => FletTypeFacts.String,
        "bool" => FletTypeFacts.Bool,
        "i64" => FletTypeFacts.Int,
        "f64" => FletTypeFacts.Float,
        "i8" => "Int8",
        "i16" => "Int16",
        "i32" => "Int32",
        "u8" => "UInt8",
        "u16" => "UInt16",
        "u32" => "UInt32",
        "u64" => "UInt64",
        "f32" => "Float32",
        _ => null
    };

    /// <summary>
    /// The typedefs and helpers for every sum struct a unit uses: the struct, and an equality that compares the
    /// tag and then the fields of that variant only, by the virtual machine's rules — a Float payload equal to
    /// itself when it is NaN.
    /// </summary>
    /// <summary>
    /// The pseudo type a function reports when it reads an Error's message or boxes one: the unit then keeps
    /// what an error carries beyond its code and message, which only those two can observe.
    /// </summary>
    internal const string ErrorDetailsUse = "flet_error_details";

    internal static string RenderSumTypes(BytecodeModule module, IEnumerable<string> cNames,
        CObjectModel? objects = null)
    {
        StringBuilder builder = new();
        string[] names = cNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        // How this unit throws and catches: with an error's exactness and site where something reads them.
        bool details = names.Contains(ErrorDetailsUse, StringComparer.Ordinal);
        // Variadic, because the error is often a compound literal whose commas would split the arguments.
        builder.AppendLine(details
            ? "#define FLET_THROW(status, ...) froglet_throw((status), (__VA_ARGS__))"
            : "#define FLET_THROW(status, ...) froglet_fail((status), (__VA_ARGS__).code, (__VA_ARGS__).message)");
        builder.AppendLine(details
            ? "#define FLET_CATCH(status) froglet_catch(status)"
            : "#define FLET_CATCH(status) froglet_catch_plain(status)");
        builder.AppendLine();
        SumLayout[] layouts = names.Select(name => TryGetSumLayoutByCName(module, name))
            .OfType<SumLayout>().ToArray();

        // Variant tables first: a boxed enum needs its own, and every struct layout boxes through its enum's.
        SortedSet<int> tables = [];
        foreach (string name in names)
        {
            if (name.StartsWith(EnumPrefix, StringComparison.Ordinal) &&
                name.EndsWith(VariantsSuffix, StringComparison.Ordinal) &&
                int.TryParse(name[EnumPrefix.Length..^VariantsSuffix.Length], NumberStyles.None,
                    CultureInfo.InvariantCulture, out int enumId) && enumId < module.Enums.Count)
                tables.Add(enumId);
        }
        foreach (SumLayout used in layouts)
            tables.Add(used.EnumId);
        foreach (int enumId in tables)
        {
            if (TryRenderVariantChecks(module, enumId, _ => { }, objects) is not null)
                RenderVariantTable(module, enumId, builder, objects);
        }

        foreach (SumLayout layout in layouts)
        {
            string cName = layout.CName;

            builder.Append("/* ").Append(layout.TypeName).Append(": ")
                .Append(string.Join(" | ", layout.Variants.Where(variant => variant.Present).Select(variant =>
                    variant.PayloadTypes.Length == 0
                        ? variant.Name
                        : $"{variant.Name}({string.Join(", ", variant.PayloadTypes)})")))
                .AppendLine(" */");
            builder.Append("typedef struct ").Append(cName).AppendLine(" {");
            builder.AppendLine("    uint32_t tag;");
            foreach (SumField field in layout.Fields)
                builder.Append("    ").Append(field.CType).Append(' ').Append(field.Name).AppendLine(";");
            builder.Append("} ").Append(cName).AppendLine(";");

            builder.Append("FROGLET_MAYBE_UNUSED static inline bool ").Append(cName).Append("_equals(")
                .Append(cName).Append(" left, ").Append(cName).AppendLine(" right) {");
            builder.AppendLine("    if (left.tag != right.tag)");
            builder.AppendLine("        return false;");
            builder.AppendLine("    switch (left.tag) {");
            for (int variant = 0; variant < layout.Variants.Length; variant++)
            {
                SumVariant item = layout.Variants[variant];
                if (!item.Present || item.Payload.Length == 0)
                    continue;
                builder.Append("    case ").Append(variant).Append("u: return ")
                    .Append(string.Join(" && ", item.Payload.Select(field => field.CType is "double" or "float"
                        ? $"froglet_eq_{ScalarSuffix(field.CType)}(left.{field.Name}, right.{field.Name})"
                        : field.CType == TextFieldCType
                            ? $"froglet_equals(left.{field.Name}, right.{field.Name})"
                            : $"left.{field.Name} == right.{field.Name}")))
                    .AppendLine(";");
            }
            builder.AppendLine("    default: return true;");
            builder.AppendLine("    }");
            builder.AppendLine("}");
            builder.AppendLine();
            if (tables.Contains(layout.EnumId) && TryRenderVariantChecks(module, layout.EnumId, _ => { }, objects) is not null)
                RenderBoxing(module, layout, builder);
        }

        return builder.ToString();
    }

    /// <summary>
    /// A Froglet string constant as a C string literal, or null when C cannot carry it faithfully: a NUL would
    /// end it early for every C string function, and a lone surrogate has no UTF-8 encoding. Everything that is
    /// not printable ASCII is written as octal escapes of its UTF-8 bytes — octal because a hexadecimal escape
    /// keeps consuming hex digits that follow it — and `?` is escaped so no trigraph can form.
    /// </summary>
    internal static string? TryRenderCString(string text)
    {
        if (text.Contains('\0'))
            return null;
        byte[] bytes;
        try
        {
            bytes = new UTF8Encoding(false, throwOnInvalidBytes: true).GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }

        StringBuilder builder = new("\"");
        foreach (byte value in bytes)
        {
            switch (value)
            {
                case (byte)'"':
                    builder.Append("\\\"");
                    break;
                case (byte)'\\':
                    builder.Append("\\\\");
                    break;
                case (byte)'?':
                    builder.Append("\\?");
                    break;
                case >= 0x20 and < 0x7F:
                    builder.Append((char)value);
                    break;
                default:
                    builder.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
                    break;
            }
        }

        return builder.Append('"').ToString();
    }
}
