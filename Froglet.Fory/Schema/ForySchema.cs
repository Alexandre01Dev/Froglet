using System.Text;
using Froglet.Bytecode;
using Froglet.Fory.Xlang;
using Froglet.Runtime;

namespace Froglet.Fory.Schema;

/// <summary>
/// The XLang plans of one compiled program, built from the record and enum definitions the compiler emitted
/// (<see cref="BytecodeModule.Records"/>, <see cref="BytecodeModule.Enums"/>) — never by reflecting over values —
/// and cached by runtime type name, so a type is analysed once and every later value of it follows the plan.
/// </summary>
/// <remarks>
/// It also holds the program's wire names: by default a record or enum is named by its Froglet name in the
/// empty namespace (NAMED_STRUCT, NAMED_ENUM, NAMED_UNION); <see cref="RegisterName"/> and
/// <see cref="RegisterId"/> change that, and the plans read the change the next time they write.
/// </remarks>
internal sealed class ForySchema
{
    private readonly object _gate = new();
    private readonly Dictionary<string, ForySlot> _byText = new(StringComparer.Ordinal);
    private readonly Dictionary<FletRecordDefinition, ForyStruct> _structs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, ForyType> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ForyNaming> _namings = new(StringComparer.Ordinal);

    private static readonly ForyList ListOfAny = new(new ForySlot(ForyAny.Instance, true), isSet: false);
    private static readonly ForyList SetOfAny = new(new ForySlot(ForyAny.Instance, true), isSet: true);
    private static readonly ForyMap MapOfAny = new(new ForySlot(ForyAny.Instance, true), new ForySlot(ForyAny.Instance, true));

    public ForySchema(BytecodeModule module)
    {
        Module = module;
    }

    public BytecodeModule Module { get; }

    public ForyHeaderStyle HeaderStyle { get; set; } = ForyHeaderStyle.Specification;

    // ------------------------------------------------------------------ root encode and decode

    /// <summary>Encodes a whole message: the header byte, then the value with its flag and type information.</summary>
    public void Encode(ForyWriter writer, string runtimeType, FletValue value)
    {
        ForySlot slot = Resolve(runtimeType);
        writer.WriteByte(HeaderStyle == ForyHeaderStyle.Specification ? ForyWire.HeaderXlang : (byte)0x02);
        ForyType.WriteFull(new ForyEncoder(writer, this), slot, value);
    }

    /// <summary>
    /// Decodes a whole message into <paramref name="runtimeType"/>. Both header forms are read: 0x01 (the
    /// specification) and 0x02 (the implementation guide, whose 0x03 is a null root). Trailing bytes are an error.
    /// </summary>
    public FletValue Decode(ReadOnlySpan<byte> bytes, string runtimeType, IFletObjectRuntime? runtime)
    {
        ForySlot slot = Resolve(runtimeType);
        ForyReader reader = new(bytes);
        byte header = reader.ReadByte();
        switch (header)
        {
        case 0x01 or 0x02:
            break;
        case 0x03 when reader.AtEnd:
            if (!slot.Nullable && slot.Type is not ForyAny)
                throw reader.Malformed($"a null message where a {slot.Type.FletName} is required");
            return FletValue.Null;
        case 0x00:
            throw new ForyFormatException("The data is Fory native-mode (not XLang): its header has no XLang flag.");
        default:
            throw new ForyFormatException(
                $"Unsupported Fory header 0x{header:X2}: out-of-band buffers and reserved flags are not supported.");
        }
        ForyDecoder decoder = new(this, runtime, bytes.Length);
        FletValue value = ForyType.ReadFull(ref reader, decoder, slot);
        if (!reader.AtEnd)
            throw reader.Malformed($"{reader.Remaining} byte(s) follow the value");
        return value;
    }

    /// <summary>
    /// A 64-bit hash of everything the wire format of <paramref name="runtimeType"/> depends on: the
    /// specification's struct fingerprint, extended to nested records, enums and unions and to the wire names.
    /// Two programs that agree on it read each other's messages; a handshake compares it.
    /// </summary>
    public long SchemaHash(string runtimeType)
    {
        ForySlot slot = Resolve(runtimeType);
        string fingerprint = slot.Type.Fingerprint(new HashSet<ForyType>(ReferenceEqualityComparer.Instance)) +
            (slot.Nullable ? "?" : string.Empty);
        return (long)MurmurHash3.Hash128(Encoding.UTF8.GetBytes(fingerprint), ForyWire.HashSeed).H1;
    }

    public string Fingerprint(string runtimeType)
    {
        ForySlot slot = Resolve(runtimeType);
        return slot.Type.Fingerprint(new HashSet<ForyType>(ReferenceEqualityComparer.Instance));
    }

    // ------------------------------------------------------------------ names

    public void RegisterName(string runtimeType, string ns, string name)
    {
        ValidateName(ns, allowEmpty: true, "namespace");
        ValidateName(name, allowEmpty: false, "type name");
        ForyNaming naming = NamingOf(runtimeType);
        lock (_gate)
        {
            foreach (ForyNaming other in _namings.Values)
            {
                if (!ReferenceEquals(other, naming) && other.UserId is null && other.Namespace == ns && other.Name == name)
                    throw new ForyEncodeException($"the name '{(ns.Length == 0 ? name : ns + "." + name)}' is already taken");
            }
            naming.SetName(ns, name);
        }
    }

    public void RegisterId(string runtimeType, long id)
    {
        if (id is < 0 or > 0xFFFFFFFE)
            throw new ForyEncodeException($"a user type id is between 0 and 4294967294, not {id}");
        ForyNaming naming = NamingOf(runtimeType);
        lock (_gate)
        {
            foreach (ForyNaming other in _namings.Values)
            {
                if (!ReferenceEquals(other, naming) && other.UserId == (uint)id)
                    throw new ForyEncodeException($"the user type id {id} is already taken");
            }
            naming.SetUserId((uint)id);
        }
    }

    private ForyNaming NamingOf(string runtimeType)
    {
        ForySlot slot = Resolve(runtimeType);
        return slot.Type switch
        {
            ForyStruct record => record.Naming,
            ForyEnum plain => plain.Naming,
            ForyUnion union => union.Naming,
            _ => throw new ForyEncodeException(
                $"only records and enums have wire names; {slot.Type.FletName} is written by its type id")
        };
    }

    private static void ValidateName(string text, bool allowEmpty, string what)
    {
        if (text.Length == 0 && allowEmpty)
            return;
        if (text.Length == 0 || text.Length > 255 || text.Any(char.IsControl))
            throw new ForyEncodeException($"'{text}' is not a valid {what}");
    }

    // ------------------------------------------------------------------ resolution

    public ForySlot Resolve(string runtimeType)
    {
        lock (_gate)
        {
            if (_byText.TryGetValue(runtimeType, out ForySlot cached))
                return cached;
            ForyTypeText parsed;
            try
            {
                parsed = ForyTypeText.Parse(runtimeType);
            }
            catch (FormatException exception)
            {
                throw new ForyEncodeException($"the type '{ForyTypeText.Display(runtimeType)}' cannot be read: {exception.Message}");
            }
            ForySlot slot = Resolve(parsed);
            _byText[runtimeType] = slot;
            return slot;
        }
    }

    private ForySlot Resolve(ForyTypeText text)
    {
        if (text.Name == "Optional" && text.Arguments.Count == 1)
            return Resolve(text.Arguments[0]) with { Nullable = true };
        ForyType type = ResolveType(text);
        return new ForySlot(type, text.Nullable || type is ForyAny);
    }

    private ForyType ResolveType(ForyTypeText text)
    {
        switch (text.Name)
        {
        case "Any" or "Number":
            return ForyAny.Instance;
        case "Bool":
            return ForyScalar.Bool;
        case "Int" or "Int64":
            return ForyScalar.Int64;
        case "Int8":
            return ForyScalar.Int8;
        case "Int16":
            return ForyScalar.Int16;
        case "Int32":
            return ForyScalar.Int32;
        case "Byte" or "UInt8":
            return ForyScalar.UInt8;
        case "UInt16":
            return ForyScalar.UInt16;
        case "UInt32":
            return ForyScalar.UInt32;
        case "UInt64":
            return ForyScalar.UInt64;
        case "Float" or "Float64" or "Angle":
            return ForyScalar.Float64;
        case "Float32":
            return ForyScalar.Float32;
        case "String":
            return ForyString.Instance;
        case "Duration":
            return ForyDuration.Instance;
        case "List" or "ReadList":
        {
            if (text.Arguments.Count == 0)
                return ListOfAny;
            ForySlot element = Resolve(text.Arguments[0]);
            if (!element.Nullable && element.Type is ForyScalar scalar)
                return scalar.Kind == ForyScalarKind.UInt8 ? ForyBinary.Instance : ForyArray.For(scalar);
            return new ForyList(element, isSet: false);
        }
        case "Set":
            return text.Arguments.Count == 0 ? SetOfAny : new ForyList(Resolve(text.Arguments[0]), isSet: true);
        case "Map" or "ReadMap":
            return text.Arguments.Count != 2
                ? MapOfAny
                : new ForyMap(Resolve(text.Arguments[0]), Resolve(text.Arguments[1]));
        }

        if (text.RecordKey is not null)
        {
            foreach (FletRecordDefinition record in Module.Records)
            {
                if (record.RuntimeTypeKey == text.RecordKey)
                    return StructOf(record);
            }
        }
        if (FindEnum(text.Name) is { } definition)
            return EnumOf(definition);
        FletRecordDefinition? byName = null;
        foreach (FletRecordDefinition record in Module.Records)
        {
            if (record.Name == text.Name || record.Name.EndsWith("." + text.Name, StringComparison.Ordinal))
                byName ??= record;
        }
        if (byName is not null)
            return StructOf(byName);
        throw new ForyEncodeException($"values of type {text} have no XLang form");
    }

    private FletEnumDefinition? FindEnum(string name)
    {
        if (name == FletTypeFacts.Result)
            return null;
        foreach (FletEnumDefinition definition in Module.Enums)
        {
            if (definition.Name == name)
                return definition;
        }
        string suffix = "." + name;
        foreach (FletEnumDefinition definition in Module.Enums)
        {
            if (definition.Name.EndsWith(suffix, StringComparison.Ordinal) ||
                name.EndsWith("." + definition.Name, StringComparison.Ordinal))
            {
                return definition;
            }
        }
        return null;
    }

    private ForyNaming NamingFor(string key, string name)
    {
        if (!_namings.TryGetValue(key, out ForyNaming? naming))
        {
            int dot = name.LastIndexOf('.');
            _namings[key] = naming = new ForyNaming(dot >= 0 ? name[(dot + 1)..] : name);
        }
        return naming;
    }

    private ForyStruct StructOf(FletRecordDefinition definition)
    {
        lock (_gate)
        {
            if (_structs.TryGetValue(definition, out ForyStruct? existing))
                return existing;
            ForyStruct plan = new(definition, NamingFor(definition.RuntimeTypeKey.Length == 0
                ? "record:" + definition.Name
                : definition.RuntimeTypeKey, definition.Name));
            _structs[definition] = plan;
            List<ForyField> fields = new(definition.Fields.Count);
            for (int index = 0; index < definition.Fields.Count; index++)
            {
                FletRecordFieldDefinition field = definition.Fields[index];
                ForySlot slot = ResolveMember(field.RuntimeTypeName ?? field.TypeName, $"{definition.Name}.{field.Name}");
                fields.Add(new ForyField(field.Name, ForyStruct.ToSnakeCase(field.Name), index, slot));
            }
            plan.Fields = ForyStruct.Order(fields);
            return plan;
        }
    }

    private ForyType EnumOf(FletEnumDefinition definition)
    {
        lock (_gate)
        {
            if (_enums.TryGetValue(definition.Name, out ForyType? existing))
                return existing;
            ForyNaming naming = NamingFor("enum:" + definition.Name, definition.Name);
            if (definition.Variants.All(variant => variant.PayloadTypes.Count == 0))
            {
                ForyEnum plain = new(definition, naming);
                _enums[definition.Name] = plain;
                return plain;
            }

            ForyUnion union = new(definition, naming);
            _enums[definition.Name] = union;
            ForySlot[][] payloads = new ForySlot[definition.Variants.Count][];
            ForyTuple?[] tuples = new ForyTuple?[definition.Variants.Count];
            for (int variant = 0; variant < payloads.Length; variant++)
            {
                FletEnumVariantDefinition declared = definition.Variants[variant];
                IReadOnlyList<string> types = declared.RuntimePayloadTypes ?? declared.PayloadTypes;
                payloads[variant] = types
                    .Select((type, index) => ResolveMember(type, $"{definition.Name}.{declared.Name}[{index}]"))
                    .ToArray();
                tuples[variant] = payloads[variant].Length > 1 ? new ForyTuple(payloads[variant]) : null;
            }
            union.Payloads = payloads;
            union.Tuples = tuples;
            return union;
        }
    }

    private ForySlot ResolveMember(string runtimeType, string where)
    {
        try
        {
            return Resolve(runtimeType);
        }
        catch (ForyEncodeException exception)
        {
            throw new ForyEncodeException($"{where}: {exception.Message}");
        }
    }

    // ------------------------------------------------------------------ dynamic values

    /// <summary>The plan for a value in an <c>Any</c> position, from what it is at run time.</summary>
    public ForyType TypeOfValue(FletValue value) => value.Kind switch
    {
        FletValueKind.Bool => ForyScalar.Bool,
        FletValueKind.Integer => ForyScalar.Int64,
        FletValueKind.Float => ForyScalar.Float64,
        FletValueKind.String => ForyString.Instance,
        FletValueKind.List => ListOfAny,
        FletValueKind.Set => SetOfAny,
        FletValueKind.Map => MapOfAny,
        FletValueKind.Record => StructOf(value.AsRecord().Definition),
        FletValueKind.Enum => FindEnum(value.AsEnum().EnumName) is { } definition
            ? EnumOf(definition)
            : throw new ForyEncodeException($"{value.AsEnum().EnumName} values have no XLang form"),
        _ => throw new ForyEncodeException($"{FletTypeFacts.GetTypeName(value)} values have no XLang form")
    };

    /// <summary>The plan that reads what <paramref name="wire"/> announces, for an <c>Any</c> position.</summary>
    public ForyType TypeForWire(ref ForyReader reader, in ForyWireType wire)
    {
        switch (wire.Id)
        {
        case ForyTypeId.Bool:
            return ForyScalar.Bool;
        case >= ForyTypeId.Int8 and <= ForyTypeId.TaggedUInt64:
            return ForyScalar.Int64;
        case ForyTypeId.Float16 or ForyTypeId.BFloat16 or ForyTypeId.Float32 or ForyTypeId.Float64:
            return ForyScalar.Float64;
        case ForyTypeId.String:
            return ForyString.Instance;
        case ForyTypeId.Duration:
            return ForyDuration.Instance;
        case ForyTypeId.List:
            return ListOfAny;
        case ForyTypeId.Set:
            return SetOfAny;
        case ForyTypeId.Map:
            return MapOfAny;
        case ForyTypeId.Binary or ForyTypeId.UInt8Array:
            return ForyBinary.Instance;
        case ForyTypeId.BoolArray:
            return ForyArray.For(ForyScalar.Bool);
        case >= ForyTypeId.Int8Array and <= ForyTypeId.UInt64Array:
            return ForyArray.For(ForyScalar.Int64);
        case ForyTypeId.Float16Array or ForyTypeId.BFloat16Array or ForyTypeId.Float32Array or ForyTypeId.Float64Array:
            return ForyArray.For(ForyScalar.Float64);
        case ForyTypeId.None:
            return ForyNone.Instance;
        case ForyTypeId.Struct or ForyTypeId.NamedStruct or ForyTypeId.Enum or ForyTypeId.NamedEnum
            or ForyTypeId.TypedUnion or ForyTypeId.NamedUnion:
            return FindUserType(wire) ??
                throw reader.Malformed($"this program has no type for {wire.Describe()}; register one with fory.register");
        default:
            throw reader.Malformed($"{wire.Describe()} values cannot be decoded here");
        }
    }

    private ForyType? FindUserType(in ForyWireType wire)
    {
        foreach (FletRecordDefinition record in Module.Records)
        {
            ForyStruct plan = StructOf(record);
            if (plan.Accepts(wire))
                return plan;
        }
        foreach (FletEnumDefinition definition in Module.Enums)
        {
            if (definition.Name == FletTypeFacts.Result)
                continue;
            ForyType plan = EnumOf(definition);
            if (plan.Accepts(wire))
                return plan;
        }
        return null;
    }

    public string DescribeWire(in ForyWireType wire) => wire.Describe();

    // ------------------------------------------------------------------ meta strings

    private readonly Dictionary<(ulong, ulong, int, byte, char), string> _metaStringCache = new();

    /// <summary>
    /// Decodes a meta string, remembering short ones: a peer repeats the same namespaces and type names in every
    /// message, so after the first message a name costs a dictionary lookup, without an allocation.
    /// </summary>
    public string DecodeMetaString(ReadOnlySpan<byte> bytes, ForyMetaStringEncoding encoding, (char First, char Second) specials)
    {
        if (bytes.Length > 16)
            return ForyMetaStrings.Decode(bytes, encoding, specials);
        Span<byte> padded = stackalloc byte[16];
        padded.Clear();
        bytes.CopyTo(padded);
        (ulong, ulong, int, byte, char) key = (
            System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(padded),
            System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(padded[8..]),
            bytes.Length, (byte)encoding, specials.First);
        lock (_metaStringCache)
        {
            if (_metaStringCache.TryGetValue(key, out string? known))
                return known;
            string text = ForyMetaStrings.Decode(bytes, encoding, specials);
            // Bounded: names are few; a payload full of distinct names stops being cached, it is not refused.
            if (_metaStringCache.Count < 4096)
                _metaStringCache[key] = text;
            return text;
        }
    }
}

/// <summary>NONE: a value that is no value, read as null in an Any position.</summary>
internal sealed class ForyNone : ForyType
{
    public static readonly ForyNone Instance = new();

    public override ForyTypeId TypeId => ForyTypeId.None;

    public override string FletName => "Null";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) => FletValue.Null;

    public override string Fingerprint(HashSet<ForyType> visiting) => "36";
}
