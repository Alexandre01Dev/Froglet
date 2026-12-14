using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// How strings and maps are held natively: both are reference-counted cells reached through a
/// <c>FrogletValue</c>, a string with the <c>FROGLET_STRING</c> kind and a map with <c>FROGLET_MAP</c>. The
/// runtime half is <c>froglet-rt-text.h</c>.
/// </summary>
/// <remarks>
/// <para>
/// A string is held as a dynamic value rather than as a pointer of its own C type so that everything the
/// emitter already does for a counted slot — owning and lending, taking a local at its last read, releasing
/// at the one epilogue — applies to strings unchanged. A <c>String</c> stored into an <c>Any</c> slot is then
/// no conversion at all, and one read back is the kind test the interpreter's contract makes.
/// </para>
/// <para>
/// A string at the entry point is refused: the host passes and receives C scalars there, and a string would
/// need it to build and read the runtime's cells.
/// </para>
/// <para>
/// A map holds its keys and values by type, as a list holds its elements: an <c>Int</c> key is an
/// <c>int64_t</c>, a <c>String</c> key a counted value. Keys are <c>Int</c> or <c>String</c>, values <c>Int</c>,
/// <c>Float</c>, <c>Bool</c> or <c>String</c>. Each of those compares and hashes exactly as the virtual
/// machine's <c>FletValue</c> does for that type — numbers by value, strings ordinally — and none of them can
/// hold a map, which is what keeps a map's count exact: no map can reach itself. Every other key or value is
/// refused, a whole function at a time.
/// </para>
/// </remarks>
internal static partial class CValueModel
{
    /// <summary>
    /// The C type of a String or a null, <see cref="string.Empty"/> when it is refused, or null when the type
    /// is neither.
    /// </summary>
    private static string? TryGetTextCType(IlValueType type, bool atBoundary)
    {
        if (type.IsString)
            return atBoundary ? string.Empty : "FrogletValue";
        // Null has no scalar of its own, but it is a value every dynamic slot holds: froglet_null().
        if (type.IsNull)
            return "FrogletValue";
        return null;
    }

    /// <summary>Whether a dynamic type is a string or a map the runtime can hold, or null when it is neither.</summary>
    private static bool? IsRepresentableTextOrMap(BytecodeModule module, string typeName, bool atBoundary)
    {
        string bare = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        if (TryGetMapLayout(module, bare) is not null)
            return !atBoundary;
        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(typeName);
        if (resolved.Shape is FletRuntimeTypeCheck.Kind.ExactKind && resolved.ValueKind == FletValueKind.String)
            return !atBoundary;
        return null;
    }

    /// <summary>The C identifier of a string literal's static cell.</summary>
    internal static string TextLiteralName(int constantIndex) => $"flet_text_{constantIndex}";

    /// <summary>
    /// A string literal as static data: the runtime's header followed by its code units, one byte each when
    /// they all fit, two otherwise — the same canonical form a string built at runtime has. Its count starts
    /// at FROGLET_TEXT_IMMORTAL, so it is never freed and never written in place.
    /// </summary>
    internal static string RenderTextLiteral(string name, string text)
    {
        bool wide = text.Any(character => character > 0xFF);
        // Rounded up to eight units: the search reads a short needle as one eight-byte word.
        int size = Math.Max((text.Length + 7) / 8 * 8, 8);
        StringBuilder units = new();
        for (int index = 0; index < text.Length; index++)
        {
            if (index > 0)
                units.Append(", ");
            units.Append(((int)text[index]).ToString(CultureInfo.InvariantCulture));
        }
        if (text.Length == 0)
            units.Append('0');

        return $"FROGLET_MAYBE_UNUSED static struct {{ FrogletString header; {(wide ? "uint16_t" : "uint8_t")} " +
            $"units[{size}]; }} {name} = {{ {{ FROGLET_TEXT_IMMORTAL, 0, {text.Length}, {name}.units, {size}, " +
            $"{(wide ? 1 : 0)}, 0, 1, 0 }}, " +
            $"{{ {units} }} }};";
    }

    /// <summary>
    /// How a map type is laid out natively: the C types of its key and value, the runtime kinds, the Froglet
    /// types, and the names of its entry struct and static definition.
    /// </summary>
    internal sealed record MapLayout(
        string KeyCType,
        string ValueCType,
        IlValueType KeyType,
        IlValueType ValueType,
        string DefinitionName,
        string DisplayName,
        bool AnyKeys = false,
        bool AnyValues = false)
    {
        /// <summary>A Set's table: entries with a key and no value.</summary>
        internal bool NoValues { get; init; }

        /// <summary>String keys, held as counted values and compared ordinally.</summary>
        internal bool TextKeys => KeyCType == "FrogletValue" && !AnyKeys;

        /// <summary>Float keys, held as doubles: a SortedSet's or a SortedMap's only, never a hash Map's.</summary>
        internal bool FloatKeys => KeyCType == "double";

        /// <summary>Whether values hold a count: Strings, and values of any kind.</summary>
        internal bool CountedValues => ValueCType == "FrogletValue";

        /// <summary>The runtime's suffix for this layout's find and store: i64, text or any.</summary>
        internal string KeySuffix => AnyKeys ? "any" : TextKeys ? "text" : "i64";

        internal string EntryName => DefinitionName + "_entry";

        internal string KeyKind => AnyKeys ? "FROGLET_MAP_ANY" : TextKeys ? "FROGLET_STRING" :
            FloatKeys ? "FROGLET_FLOAT" : "FROGLET_INTEGER";

        internal string ValueKind => AnyValues ? "FROGLET_MAP_ANY" : ValueCType switch
        {
            "int64_t" => "FROGLET_INTEGER",
            "double" => "FROGLET_FLOAT",
            "bool" => "FROGLET_BOOL",
            _ => "FROGLET_STRING"
        };
    }

    /// <summary>
    /// The layout of a map type, or null when the native runtime has none for it: a bare or nullable Map, or a
    /// key or a value outside the supported ones.
    /// </summary>
    internal static MapLayout? TryGetMapLayout(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return null;
        string key;
        string value;
        if (typeName == FletTypeFacts.Map)
        {
            // The gradual Map: keys and values of any kind.
            key = FletTypeFacts.Any;
            value = FletTypeFacts.Any;
        }
        else if (!FletTypeFacts.TryGetMapTypes(typeName, out key, out value))
        {
            return null;
        }

        // An Int key is an int64_t and a String key a counted string; any other key is a dynamic value,
        // compared and hashed as FletValue compares and hashes it. The same for values: Int, Float and Bool
        // are their scalars, a String a counted string, anything else a dynamic value.
        bool anyKeys = key != FletTypeFacts.String && TryGetDynamicScalarType(module, key) != "int64_t";
        string keyCType = anyKeys || key == FletTypeFacts.String ? "FrogletValue" : "int64_t";
        string? scalar = TryGetDynamicScalarType(module, value);
        bool anyValues = value != FletTypeFacts.String && scalar is not ("int64_t" or "double" or "bool");
        string valueCType = anyValues || value == FletTypeFacts.String ? "FrogletValue" : scalar!;

        // A dynamic key or value is read back as the type the map declares, and only a type held as a dynamic
        // value itself reads one back unchecked: a Float key may be an Int the program stored, which the
        // virtual machine keeps as an Integer, so reading it as a double would fail where it does not.
        if ((anyKeys && !HeldDynamically(module, key)) || (anyValues && !HeldDynamically(module, value)))
            return null;

        string Code(string cType, bool any) => any ? "any" : cType switch
        {
            "int64_t" => "i64",
            "double" => "f64",
            "bool" => "bool",
            _ => "text"
        };
        IlValueType Type(string name, bool any) => any
            ? IlValueType.Dynamic
            : TypedBytecodeLowerer.TryMapType(name, out IlValueType mapped) ? mapped : IlValueType.FromDynamic(name);
        return new MapLayout(keyCType, valueCType, Type(key, anyKeys), Type(value, anyValues),
            $"flet_map_{Code(keyCType, anyKeys)}_{Code(valueCType, anyValues)}", $"Map<{key}, {value}>",
            anyKeys, anyValues);
    }

    /// <remarks>
    /// An enum a local holds as a tagged struct is held in a map as its boxed cell, as the virtual machine holds
    /// it, and read back as a dynamic value, as a class field or a list holds it.
    /// </remarks>
    private static bool HeldDynamically(BytecodeModule module, string typeName) =>
        typeName == FletTypeFacts.Any ||
        (TypedBytecodeLowerer.TryMapType(typeName, out IlValueType type) && !type.IsString &&
         TryGetCType(module, type) == "FrogletValue") ||
        CObjectModel.IsBoxedValue(module, typeName);

    /// <summary>The gradual list type: <c>List</c> with no element type.</summary>
    internal const string BareListType = "List";

    /// <summary>
    /// The layout of the gradual <c>List</c>: elements of any kind, each held as a dynamic value, as the
    /// virtual machine's FletList holds them. A list of one layout is never read as a list of another — the
    /// emitter refuses a conversion between this layout and any other but a fresh literal, which it builds in
    /// this one (CFunctionEmitter.Strings.cs) — because the two would then be one list stored two ways.
    /// </summary>
    internal static readonly ListElement BareListElement =
        new("FrogletValue", -1, "flet_list_value_any", IlValueType.Dynamic);

    /// <summary>
    /// <c>List</c>, <c>List&lt;Any&gt;</c> and <c>List&lt;Any?&gt;</c>: one type to the virtual machine, whose lists
    /// hold any value, so one layout here.
    /// </summary>
    internal static bool IsGradualList(string? typeName) =>
        typeName is BareListType or "List<Any>" or "List<Any?>";

    internal static bool IsBareList(ListElement? element) =>
        element is not null && element.DefinitionName == BareListElement.DefinitionName;

    /// <summary>A map type's entry struct and static definition, as C; a Set's has no value.</summary>
    internal static string RenderMapDefinition(MapLayout layout) => layout.NoValues
        ? $"typedef struct {layout.EntryName} {{ uint32_t hash; {layout.KeyCType} key; }} {layout.EntryName};\n" +
          $"FROGLET_MAYBE_UNUSED static const FrogletMapDef {layout.DefinitionName} = {{ \"{layout.DisplayName}\", " +
          $"{layout.KeyKind}, FROGLET_NULL, (uint16_t)sizeof({layout.EntryName}), " +
          $"(uint16_t)offsetof({layout.EntryName}, key), 0 }};"
        : $"typedef struct {layout.EntryName} {{ uint32_t hash; {layout.KeyCType} key; {layout.ValueCType} value; }} " +
        $"{layout.EntryName};\n" +
        $"FROGLET_MAYBE_UNUSED static const FrogletMapDef {layout.DefinitionName} = {{ \"{layout.DisplayName}\", " +
        $"{layout.KeyKind}, {layout.ValueKind}, (uint16_t)sizeof({layout.EntryName}), " +
        $"(uint16_t)offsetof({layout.EntryName}, key), (uint16_t)offsetof({layout.EntryName}, value) }};";
}
