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
        return TryGetSumLayout(module, name)?.CName;
    }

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
    internal static SumLayout? TryGetSumLayout(BytecodeModule module, string? typeName)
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
                if (TryGetDynamicScalarType(module, declared[index]) is not { } scalar)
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

    private static string HelperSuffixOf(string cType) => ScalarSuffix(cType) ?? cType;

    /// <summary>The name part a Result type argument contributes to its struct, or null without a layout.</summary>
    private static string? ResultArgumentSuffix(BytecodeModule module, string argument)
    {
        if (argument == FletTypeFacts.Never)
            return "none";
        return TryGetDynamicScalarType(module, argument) is { } scalar ? HelperSuffixOf(scalar) : null;
    }

    private static string? ResultArgumentFromSuffix(string suffix) => suffix switch
    {
        "none" => FletTypeFacts.Never,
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
    internal static string RenderSumTypes(BytecodeModule module, IEnumerable<string> cNames)
    {
        StringBuilder builder = new();
        foreach (string cName in cNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (TryGetSumLayoutByCName(module, cName) is not { } layout)
                continue;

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
                        : $"left.{field.Name} == right.{field.Name}")))
                    .AppendLine(";");
            }
            builder.AppendLine("    default: return true;");
            builder.AppendLine("    }");
            builder.AppendLine("}");
            builder.AppendLine();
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
