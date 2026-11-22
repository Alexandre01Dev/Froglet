using System.Text;
using Froglet.Bytecode;
using Froglet.Fory.Xlang;
using Froglet.Runtime;

namespace Froglet.Fory.Schema;

/// <summary>
/// How a record or an enum is identified on the wire: by name (namespace and type name, the default, with
/// namespace "" and the Froglet name) or by a numeric user id. <c>fory.register</c> and <c>fory.registerId</c>
/// change it; every plan that refers to the type reads it when it writes.
/// </summary>
internal sealed class ForyNaming(string fletName)
{
    private ForyMetaString _namespaceMeta = ForyMetaStrings.Encode(string.Empty, ForyMetaStrings.NamespaceSpecials);
    private ForyMetaString _nameMeta = ForyMetaStrings.Encode(fletName, ForyMetaStrings.TypeNameSpecials);

    public string Namespace => _namespaceMeta.Text;

    public string Name => _nameMeta.Text;

    public uint? UserId { get; private set; }

    public void SetName(string ns, string name)
    {
        _namespaceMeta = ForyMetaStrings.Encode(ns, ForyMetaStrings.NamespaceSpecials);
        _nameMeta = ForyMetaStrings.Encode(name, ForyMetaStrings.TypeNameSpecials);
        UserId = null;
    }

    public void SetUserId(uint id) => UserId = id;

    public void Write(ForyEncoder encoder, ForyTypeId byId, ForyTypeId byName)
    {
        if (UserId is { } id)
        {
            encoder.Writer.WriteVarUInt32((uint)byId);
            encoder.Writer.WriteVarUInt32(id);
            return;
        }
        encoder.Writer.WriteVarUInt32((uint)byName);
        encoder.WriteMetaString(_namespaceMeta, '.');
        encoder.WriteMetaString(_nameMeta, '$');
    }

    public bool Matches(in ForyWireType wire, ForyTypeId byId, ForyTypeId byName) =>
        UserId is { } id
            ? wire.Id == byId && wire.UserId == id
            : wire.Id == byName && wire.Namespace == Namespace && wire.TypeName == Name;

    public override string ToString() => UserId is { } id
        ? $"#{id}"
        : Namespace.Length == 0 ? Name : $"{Namespace}.{Name}";
}

/// <summary>One field of a struct plan, in wire order.</summary>
internal sealed record ForyField(string Name, string Identifier, int Index, ForySlot Slot);

/// <summary>
/// A record as a STRUCT (registered by id) or NAMED_STRUCT (by name), schema-consistent: the fields in the
/// specification's order and nothing else — no field names, no per-struct hash (class-version checking off).
/// </summary>
internal sealed class ForyStruct(FletRecordDefinition definition, ForyNaming naming) : ForyType
{
    public FletRecordDefinition Definition { get; } = definition;

    public ForyNaming Naming { get; } = naming;

    public ForyField[] Fields { get; set; } = [];

    public override ForyTypeId TypeId => Naming.UserId is null ? ForyTypeId.NamedStruct : ForyTypeId.Struct;

    public override string FletName => Definition.Name;

    public override void WriteTypeInfo(ForyEncoder encoder) =>
        Naming.Write(encoder, ForyTypeId.Struct, ForyTypeId.NamedStruct);

    public override bool Accepts(in ForyWireType wire) =>
        Naming.Matches(wire, ForyTypeId.Struct, ForyTypeId.NamedStruct);

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        FletRecordValue record = value.AsRecord();
        if (!ReferenceEquals(record.Definition, Definition))
            throw new ForyEncodeException($"expected a {Definition.Name} record, found {record.RecordName}");
        foreach (ForyField field in Fields)
            WriteDeclared(encoder, field.Slot, record.GetField(field.Index));
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder)
    {
        FletValue[] fields = new FletValue[Definition.Fields.Count];
        foreach (ForyField field in Fields)
            fields[field.Index] = ReadDeclared(ref reader, decoder, field.Slot);
        return FletValue.FromRecordOwning(Definition, fields);
    }

    /// <summary>
    /// The specification's struct fingerprint — <c>&lt;identifier&gt;,&lt;type id&gt;,&lt;ref&gt;,&lt;nullable&gt;;</c> per
    /// field, in identifier order — with nested types expanded, so that the hash covers the whole schema.
    /// </summary>
    public override string Fingerprint(HashSet<ForyType> visiting)
    {
        if (!visiting.Add(this))
            return $"{(int)TypeId}:{Naming}";
        StringBuilder text = new();
        text.Append((int)TypeId).Append(':').Append(Naming).Append('{');
        foreach (ForyField field in Fields.OrderBy(field => field.Identifier, StringComparer.Ordinal))
        {
            text.Append(field.Identifier).Append(',').Append((int)field.Slot.Type.TypeId).Append(",0,")
                .Append(field.Slot.Nullable ? '1' : '0').Append('[')
                .Append(field.Slot.Type.Fingerprint(visiting)).Append("];");
        }
        visiting.Remove(this);
        return text.Append('}').ToString();
    }

    /// <summary>
    /// The specification's field order: non-nullable primitives, then nullable primitives — each by fixed width
    /// before varint, then size descending, then type id, then identifier — then every other field by identifier.
    /// The identifier is the field name in snake_case.
    /// </summary>
    public static ForyField[] Order(IEnumerable<ForyField> fields)
    {
        List<ForyField> ordered = fields.ToList();
        ordered.Sort((left, right) =>
        {
            int leftGroup = Group(left.Slot), rightGroup = Group(right.Slot);
            if (leftGroup != rightGroup)
                return leftGroup.CompareTo(rightGroup);
            if (leftGroup < 3)
            {
                ForyType a = left.Slot.Type, b = right.Slot.Type;
                int compressed = a.IsCompressed.CompareTo(b.IsCompressed);
                if (compressed != 0)
                    return compressed;
                int size = b.PrimitiveSize.CompareTo(a.PrimitiveSize);
                if (size != 0)
                    return size;
                int id = ((int)a.TypeId).CompareTo((int)b.TypeId);
                if (id != 0)
                    return id;
            }
            int byName = string.CompareOrdinal(left.Identifier, right.Identifier);
            return byName != 0 ? byName : left.Index.CompareTo(right.Index);
        });
        return ordered.ToArray();
    }

    private static int Group(ForySlot slot) => !slot.Type.IsPrimitive ? 3 : slot.Nullable ? 2 : 1;

    /// <summary>
    /// camelCase or PascalCase to snake_case: an underscore before an uppercase letter that follows a lowercase
    /// letter or a digit, or that ends an acronym (<c>HTTPCode</c> → <c>http_code</c>); then lowercase.
    /// </summary>
    public static string ToSnakeCase(string name)
    {
        StringBuilder text = new(name.Length + 4);
        for (int index = 0; index < name.Length; index++)
        {
            char c = name[index];
            if (char.IsUpper(c))
            {
                bool afterLower = index > 0 && (char.IsLower(name[index - 1]) || char.IsDigit(name[index - 1]));
                bool endsAcronym = index > 0 && char.IsUpper(name[index - 1]) &&
                    index + 1 < name.Length && char.IsLower(name[index + 1]);
                if (afterLower || endsAcronym)
                    text.Append('_');
                text.Append(char.ToLowerInvariant(c));
            }
            else
            {
                text.Append(c);
            }
        }
        return text.ToString();
    }
}

/// <summary>An enum whose variants carry nothing, as ENUM / NAMED_ENUM: the variant's ordinal as a varuint32.</summary>
internal sealed class ForyEnum(FletEnumDefinition definition, ForyNaming naming) : ForyType
{
    public FletEnumDefinition Definition { get; } = definition;

    public ForyNaming Naming { get; } = naming;

    public override ForyTypeId TypeId => Naming.UserId is null ? ForyTypeId.NamedEnum : ForyTypeId.Enum;

    public override string FletName => Definition.Name;

    public override void WriteTypeInfo(ForyEncoder encoder) =>
        Naming.Write(encoder, ForyTypeId.Enum, ForyTypeId.NamedEnum);

    public override bool Accepts(in ForyWireType wire) => Naming.Matches(wire, ForyTypeId.Enum, ForyTypeId.NamedEnum);

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared) =>
        encoder.Writer.WriteVarUInt32((uint)ForyUnion.VariantIndex(Definition, value));

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder)
    {
        uint ordinal = reader.ReadVarUInt32();
        if (ordinal >= (uint)Definition.Variants.Count)
            throw reader.Malformed($"{Definition.Name} has no variant #{ordinal}");
        return FletValue.FromEnumOwning(Definition.Name, Definition.Variants[(int)ordinal].Name, []);
    }

    public override string Fingerprint(HashSet<ForyType> visiting) =>
        $"{(int)TypeId}:{Naming}{{{string.Join(",", Definition.Variants.Select(variant => variant.Name))}}}";
}

/// <summary>
/// An enum with payloads, as a union (TYPED_UNION by id, NAMED_UNION by name; UNION has no form of its own
/// here): the variant's ordinal as the case id, then the case value in full — reference flag, type
/// information, data. A variant without payload is a null case value; a variant with one payload is that
/// value; a variant with several is a LIST of them, since a union case holds exactly one value.
/// </summary>
internal sealed class ForyUnion(FletEnumDefinition definition, ForyNaming naming) : ForyType
{
    public FletEnumDefinition Definition { get; } = definition;

    public ForyNaming Naming { get; } = naming;

    /// <summary>Per variant: the payload slots, and for several payloads the tuple that carries them.</summary>
    public ForySlot[][] Payloads { get; set; } = [];

    public ForyTuple?[] Tuples { get; set; } = [];

    public override ForyTypeId TypeId => Naming.UserId is null ? ForyTypeId.NamedUnion : ForyTypeId.TypedUnion;

    public override string FletName => Definition.Name;

    public override void WriteTypeInfo(ForyEncoder encoder) =>
        Naming.Write(encoder, ForyTypeId.TypedUnion, ForyTypeId.NamedUnion);

    public override bool Accepts(in ForyWireType wire) =>
        wire.Id == ForyTypeId.Union || Naming.Matches(wire, ForyTypeId.TypedUnion, ForyTypeId.NamedUnion);

    public static int VariantIndex(FletEnumDefinition definition, FletValue value)
    {
        FletEnumValue enumValue = value.AsEnum();
        if (!string.Equals(enumValue.EnumName, definition.Name, StringComparison.Ordinal))
            throw new ForyEncodeException($"expected a {definition.Name} value, found {enumValue.EnumName}");
        for (int index = 0; index < definition.Variants.Count; index++)
        {
            if (string.Equals(definition.Variants[index].Name, enumValue.VariantName, StringComparison.Ordinal))
                return index;
        }
        throw new ForyEncodeException($"{definition.Name} has no variant {enumValue.VariantName}");
    }

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        int variant = VariantIndex(Definition, value);
        encoder.Writer.WriteVarUInt32((uint)variant);
        IReadOnlyList<FletValue> payload = value.AsEnum().Payload;
        switch (Payloads[variant].Length)
        {
        case 0:
            encoder.Writer.WriteByte(ForyWire.NullFlag);
            break;
        case 1:
            WriteFull(encoder, Payloads[variant][0], payload[0]);
            break;
        default:
            encoder.Writer.WriteByte(ForyWire.NotNullValueFlag);
            Tuples[variant]!.WriteTypeInfo(encoder);
            Tuples[variant]!.WriteValues(encoder, payload);
            break;
        }
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder)
    {
        uint caseId = reader.ReadVarUInt32();
        if (caseId >= (uint)Definition.Variants.Count)
            throw reader.Malformed($"{Definition.Name} has no variant #{caseId}");
        int variant = (int)caseId;
        ForySlot[] slots = Payloads[variant];
        FletValue[] payload;
        switch (slots.Length)
        {
        case 0:
        {
            if (decoder.ReadFlag(ref reader, out _, out int slot))
            {
                // A unit case may also arrive as an explicit NONE value.
                ForyWireType wire = decoder.ReadTypeInfo(ref reader);
                if (wire.Id != ForyTypeId.None)
                    throw reader.Malformed($"{Definition.Name}.{Definition.Variants[variant].Name} carries no value");
                decoder.Complete(slot, FletValue.Null);
            }
            payload = [];
            break;
        }
        case 1:
            payload = [ReadFull(ref reader, decoder, slots[0])];
            break;
        default:
        {
            if (!decoder.ReadFlag(ref reader, out _, out int slot))
                throw reader.Malformed($"{Definition.Name}.{Definition.Variants[variant].Name} needs its payload");
            ForyWireType wire = decoder.ReadTypeInfo(ref reader);
            if (wire.Id != ForyTypeId.List)
                throw reader.Malformed($"the payload of {Definition.Variants[variant].Name} must be a LIST");
            payload = Tuples[variant]!.ReadValues(ref reader, decoder);
            decoder.Complete(slot, FletValue.Null);
            break;
        }
        }
        return FletValue.FromEnumOwning(Definition.Name, Definition.Variants[variant].Name, payload);
    }

    public override string Fingerprint(HashSet<ForyType> visiting)
    {
        if (!visiting.Add(this))
            return $"{(int)TypeId}:{Naming}";
        StringBuilder text = new();
        text.Append((int)TypeId).Append(':').Append(Naming).Append('{');
        for (int index = 0; index < Definition.Variants.Count; index++)
        {
            text.Append(Definition.Variants[index].Name).Append('(');
            text.AppendJoin(",", Payloads[index].Select(slot =>
                slot.Type.Fingerprint(visiting) + (slot.Nullable ? "?" : string.Empty)));
            text.Append(");");
        }
        visiting.Remove(this);
        return text.Append('}').ToString();
    }
}

/// <summary>The payloads of one multi-payload variant, as a LIST whose elements each carry their type.</summary>
internal sealed class ForyTuple(ForySlot[] elements) : ForyType
{
    public ForySlot[] Elements { get; } = elements;

    public override ForyTypeId TypeId => ForyTypeId.List;

    public override string FletName => $"({string.Join(", ", Elements.Select(slot => slot.Type.FletName))})";

    public void WriteValues(ForyEncoder encoder, IReadOnlyList<FletValue> values)
    {
        ForyWriter writer = encoder.Writer;
        writer.WriteVarUInt32((uint)values.Count);
        bool hasNull = values.Any(value => value.Kind == FletValueKind.Null);
        writer.WriteByte(hasNull ? ForyWire.ElementsHasNull : (byte)0);
        for (int index = 0; index < values.Count; index++)
        {
            FletValue value = values[index];
            if (hasNull)
            {
                if (value.Kind == FletValueKind.Null)
                {
                    writer.WriteByte(ForyWire.NullFlag);
                    continue;
                }
                writer.WriteByte(ForyWire.NotNullValueFlag);
            }
            ForyType type = Elements[index].Type is ForyAny ? encoder.Schema.TypeOfValue(value) : Elements[index].Type;
            type.WriteTypeInfo(encoder);
            encoder.Enter();
            type.WriteData(encoder, value, declared: false);
            encoder.Leave();
        }
    }

    /// <summary>Reads the LIST a peer wrote, whichever header shape it chose, holding each value to its own type.</summary>
    public FletValue[] ReadValues(ref ForyReader reader, ForyDecoder decoder)
    {
        uint count = reader.ReadVarUInt32();
        if (count != (uint)Elements.Length)
            throw reader.Malformed($"a payload of {Elements.Length} values holds {count}");
        byte header = reader.ReadByte();
        if ((header & 0xF0) != 0)
            throw reader.Malformed($"collection header 0x{header:X2} sets reserved bits");
        bool flags = (header & (ForyWire.ElementsTrackRef | ForyWire.ElementsHasNull)) != 0;
        bool declaredType = (header & ForyWire.ElementsDeclaredType) != 0;
        bool sameType = (header & ForyWire.ElementsSameType) != 0;
        if (declaredType)
            throw reader.Malformed("payload values must carry their types");
        ForyWireType shared = sameType && count > 0 ? decoder.ReadTypeInfo(ref reader) : default;

        FletValue[] values = new FletValue[count];
        for (int index = 0; index < values.Length; index++)
        {
            ForySlot slot = Elements[index];
            int referenceSlot = -1;
            if (flags && !decoder.ReadFlag(ref reader, out FletValue decided, out referenceSlot))
            {
                if (decided.Kind == FletValueKind.Null && !slot.Nullable && slot.Type is not ForyAny)
                    throw reader.Malformed($"a null payload where a {slot.Type.FletName} is required");
                values[index] = decided;
                continue;
            }
            ForyWireType wire = sameType ? shared : decoder.ReadTypeInfo(ref reader);
            values[index] = ReadWithWire(ref reader, decoder, slot.Type, wire);
            decoder.Complete(referenceSlot, values[index]);
        }
        return values;
    }

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared) =>
        WriteValues(encoder, value.AsEnum().Payload);

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        throw reader.Malformed("a payload tuple is read through its union");

    public override string Fingerprint(HashSet<ForyType> visiting) =>
        $"22({string.Join(",", Elements.Select(slot => slot.Type.Fingerprint(visiting)))})";
}
