using Froglet.Fory.Xlang;
using Froglet.Runtime;

namespace Froglet.Fory.Schema;

/// <summary>
/// <c>List&lt;T&gt;</c> (LIST) and <c>Set&lt;T&gt;</c> (SET): a varuint32 length, an elements header, the element type
/// once when it is not declared and all elements share it, then the elements.
/// </summary>
internal sealed class ForyList(ForySlot element, bool isSet) : ForyType
{
    public ForySlot Element { get; } = element;

    public bool IsSet { get; } = isSet;

    public override ForyTypeId TypeId => IsSet ? ForyTypeId.Set : ForyTypeId.List;

    public override string FletName =>
        $"{(IsSet ? "Set" : "List")}<{Element.Type.FletName}{(Element.Nullable ? "?" : string.Empty)}>";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        if (IsSet)
        {
            FletSet set = value.AsSet();
            FletValue[] items = new FletValue[set.Count];
            int index = 0;
            foreach (FletValue item in set.Values)
                items[index++] = item;
            WriteElements(encoder, new Elements(null, items), declared);
            return;
        }
        // A List is read in place: copying its elements out first cost 24 bytes per element per encode.
        WriteElements(encoder, new Elements(value.AsList(), null), declared);
    }

    /// <summary>The elements being written: a List read in place, or a Set's members copied once.</summary>
    private readonly struct Elements(FletList? list, FletValue[]? items)
    {
        public int Count => list?.Count ?? items!.Length;

        public FletValue this[int index] => list is not null ? list.GetUnchecked(index) : items![index];
    }

    private void WriteElements(ForyEncoder encoder, Elements items, bool declared)
    {
        ForyWriter writer = encoder.Writer;
        int count = items.Count;
        writer.WriteVarUInt32((uint)count);
        bool hasNull = false;
        for (int index = 0; index < count; index++)
            hasNull |= items[index].Kind == FletValueKind.Null;

        bool dynamic = Element.Type is ForyAny;
        if (declared && !dynamic)
        {
            writer.WriteByte((byte)(ForyWire.ElementsDeclaredType | ForyWire.ElementsSameType |
                (hasNull ? ForyWire.ElementsHasNull : 0)));
            for (int index = 0; index < count; index++)
                WriteElement(encoder, Element.Type, items[index], hasNull, declared: true);
            return;
        }

        // Not declared to the peer: the element type goes on the wire, once when every element shares it.
        ForyType? same = null;
        bool allSame = true;
        for (int index = 0; index < count; index++)
        {
            FletValue item = items[index];
            if (item.Kind == FletValueKind.Null)
                continue;
            ForyType type = dynamic ? encoder.Schema.TypeOfValue(item) : Element.Type;
            if (same is null)
                same = type;
            else if (!ReferenceEquals(same, type))
                allSame = false;
        }

        if (same is not null && allSame)
        {
            writer.WriteByte((byte)(ForyWire.ElementsSameType | (hasNull ? ForyWire.ElementsHasNull : 0)));
            same.WriteTypeInfo(encoder);
            for (int index = 0; index < count; index++)
                WriteElement(encoder, same, items[index], hasNull, declared: false);
            return;
        }

        writer.WriteByte(hasNull ? ForyWire.ElementsHasNull : (byte)0);
        for (int index = 0; index < count; index++)
        {
            FletValue item = items[index];
            if (hasNull)
            {
                if (item.Kind == FletValueKind.Null)
                {
                    writer.WriteByte(ForyWire.NullFlag);
                    continue;
                }
                writer.WriteByte(ForyWire.NotNullValueFlag);
            }
            ForyType type = dynamic ? encoder.Schema.TypeOfValue(item) : Element.Type;
            type.WriteTypeInfo(encoder);
            encoder.Enter();
            type.WriteData(encoder, item, declared: false);
            encoder.Leave();
        }
    }

    private static void WriteElement(ForyEncoder encoder, ForyType type, FletValue item, bool hasNull, bool declared)
    {
        if (hasNull)
        {
            if (item.Kind == FletValueKind.Null)
            {
                encoder.Writer.WriteByte(ForyWire.NullFlag);
                return;
            }
            encoder.Writer.WriteByte(ForyWire.NotNullValueFlag);
        }
        encoder.Enter();
        type.WriteData(encoder, item, declared);
        encoder.Leave();
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        ReadElements(ref reader, decoder, Element, IsSet);

    /// <summary>A SET reads into a List as well as a Set, and a LIST into a Set.</summary>
    public override bool Accepts(in ForyWireType wire) => wire.Id is ForyTypeId.List or ForyTypeId.Set;

    /// <summary>
    /// Reads the elements of a LIST or SET into <paramref name="element"/>'s type, whatever the header says:
    /// declared elements, one shared type, or a type per element, with or without null markers and references.
    /// </summary>
    public static FletValue ReadElements(ref ForyReader reader, ForyDecoder decoder, ForySlot element, bool isSet)
    {
        uint count = reader.ReadVarUInt32();
        decoder.Spend(ref reader, count);
        byte header = reader.ReadByte();
        if ((header & 0xF0) != 0)
            throw reader.Malformed($"collection header 0x{header:X2} sets reserved bits");
        bool trackRef = (header & ForyWire.ElementsTrackRef) != 0;
        bool hasNull = (header & ForyWire.ElementsHasNull) != 0;
        bool declaredType = (header & ForyWire.ElementsDeclaredType) != 0;
        bool sameType = (header & ForyWire.ElementsSameType) != 0;
        if (declaredType && element.Type is ForyAny)
            throw reader.Malformed("the elements are written as a declared type, but no element type is known here");

        ForyWireType shared = default;
        ForyType? sharedType = null;
        if (!declaredType && sameType && count > 0)
        {
            shared = decoder.ReadTypeInfo(ref reader);
            sharedType = element.Type is ForyAny ? decoder.Schema.TypeForWire(ref reader, shared) : element.Type;
            if (!sharedType.Accepts(shared))
                throw reader.Malformed(
                    $"expected elements of {element.Type.FletName} but found {decoder.Schema.DescribeWire(shared)}");
        }

        FletValue[] items = new FletValue[ForyDecoder.SafeCapacity(ref reader, count)];
        int used = 0;
        for (uint index = 0; index < count; index++)
        {
            int slot = -1;
            FletValue item;
            if (trackRef || hasNull)
            {
                if (!decoder.ReadFlag(ref reader, out FletValue decided, out slot))
                {
                    if (decided.Kind == FletValueKind.Null && !element.Nullable && element.Type is not ForyAny)
                        throw reader.Malformed($"a null element in a collection of {element.Type.FletName}");
                    Append(ref items, ref used, decided);
                    continue;
                }
            }

            decoder.Enter(ref reader);
            if (declaredType)
            {
                item = element.Type.ReadData(ref reader, decoder);
            }
            else if (sameType)
            {
                item = sharedType!.ReadWire(ref reader, decoder, shared);
            }
            else
            {
                ForyWireType wire = decoder.ReadTypeInfo(ref reader);
                item = ReadWithWire(ref reader, decoder, element.Type, wire);
            }
            decoder.Leave();
            decoder.Complete(slot, item);
            Append(ref items, ref used, item);
        }

        if (used != items.Length)
            Array.Resize(ref items, used);
        if (!isSet)
            return decoder.NewList(items);
        FletValue set = decoder.NewSet();
        FletSet members = set.AsSet();
        foreach (FletValue item in items)
            members.Add(item);
        return set;
    }

    private static void Append(ref FletValue[] items, ref int used, FletValue item)
    {
        if (used == items.Length)
            Array.Resize(ref items, Math.Max(4, items.Length * 2));
        items[used++] = item;
    }

    public override string Fingerprint(HashSet<ForyType> visiting) =>
        $"{(int)TypeId}[{Element.Type.Fingerprint(visiting)}]";
}

/// <summary>
/// <c>Map&lt;K, V&gt;</c> (MAP): the pair count, then chunks of up to 255 pairs sharing one header and, when the
/// sides are not declared, one key type and one value type. A pair with a null side is a chunk of its own.
/// </summary>
internal sealed class ForyMap(ForySlot key, ForySlot value) : ForyType
{
    public ForySlot Key { get; } = key;

    public ForySlot Value { get; } = value;

    public override ForyTypeId TypeId => ForyTypeId.Map;

    public override string FletName => $"Map<{Key.Type.FletName}, {Value.Type.FletName}>";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        FletMap map = value.AsMap();
        ForyWriter writer = encoder.Writer;
        writer.WriteVarUInt32((uint)map.Count);
        bool keyDeclared = declared && Key.Type is not ForyAny;
        bool valueDeclared = declared && Value.Type is not ForyAny;

        int sizeOffset = -1;
        int chunkSize = 0;
        ForyType? chunkKey = null;
        ForyType? chunkValue = null;
        foreach (KeyValuePair<FletValue, FletValue> entry in map.Entries)
        {
            bool keyNull = entry.Key.Kind == FletValueKind.Null;
            bool valueNull = entry.Value.Kind == FletValueKind.Null;
            if (keyNull || valueNull)
            {
                Close(writer, ref sizeOffset, ref chunkSize);
                chunkKey = chunkValue = null;
                byte nullHeader = (byte)((keyNull ? ForyWire.KeyHasNull : 0) | (valueNull ? ForyWire.ValueHasNull : 0) |
                    (keyDeclared ? ForyWire.KeyDeclaredType : 0) | (valueDeclared ? ForyWire.ValueDeclaredType : 0));
                writer.WriteByte(nullHeader);
                if (!keyNull)
                    WriteSide(encoder, Key.Type, entry.Key, keyDeclared, writeType: !keyDeclared);
                if (!valueNull)
                    WriteSide(encoder, Value.Type, entry.Value, valueDeclared, writeType: !valueDeclared);
                continue;
            }

            ForyType keyType = Key.Type is ForyAny ? encoder.Schema.TypeOfValue(entry.Key) : Key.Type;
            ForyType valueType = Value.Type is ForyAny ? encoder.Schema.TypeOfValue(entry.Value) : Value.Type;
            if (sizeOffset < 0 || chunkSize == ForyWire.MaxChunkSize ||
                !ReferenceEquals(keyType, chunkKey) || !ReferenceEquals(valueType, chunkValue))
            {
                Close(writer, ref sizeOffset, ref chunkSize);
                writer.WriteByte((byte)((keyDeclared ? ForyWire.KeyDeclaredType : 0) |
                    (valueDeclared ? ForyWire.ValueDeclaredType : 0)));
                sizeOffset = writer.Length;
                writer.WriteByte(0);
                if (!keyDeclared)
                    keyType.WriteTypeInfo(encoder);
                if (!valueDeclared)
                    valueType.WriteTypeInfo(encoder);
                chunkKey = keyType;
                chunkValue = valueType;
            }
            WriteSide(encoder, keyType, entry.Key, keyDeclared, writeType: false);
            WriteSide(encoder, valueType, entry.Value, valueDeclared, writeType: false);
            chunkSize++;
        }
        Close(writer, ref sizeOffset, ref chunkSize);
    }

    private static void Close(ForyWriter writer, ref int sizeOffset, ref int chunkSize)
    {
        if (sizeOffset >= 0)
            writer.PatchByte(sizeOffset, (byte)chunkSize);
        sizeOffset = -1;
        chunkSize = 0;
    }

    private static void WriteSide(ForyEncoder encoder, ForyType type, FletValue value, bool declared, bool writeType)
    {
        ForyType concrete = type is ForyAny ? encoder.Schema.TypeOfValue(value) : type;
        if (writeType)
            concrete.WriteTypeInfo(encoder);
        encoder.Enter();
        concrete.WriteData(encoder, value, declared);
        encoder.Leave();
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder)
    {
        uint total = reader.ReadVarUInt32();
        decoder.Spend(ref reader, total);
        FletValue result = decoder.NewMap();
        FletMap map = result.AsMap();
        uint read = 0;
        while (read < total)
        {
            byte header = reader.ReadByte();
            if ((header & 0xC0) != 0)
                throw reader.Malformed($"map chunk header 0x{header:X2} sets reserved bits");
            bool keyNull = (header & ForyWire.KeyHasNull) != 0;
            bool valueNull = (header & ForyWire.ValueHasNull) != 0;
            bool keyDeclared = (header & ForyWire.KeyDeclaredType) != 0;
            bool valueDeclared = (header & ForyWire.ValueDeclaredType) != 0;
            bool keyRef = (header & ForyWire.KeyTrackRef) != 0;
            bool valueRef = (header & ForyWire.ValueTrackRef) != 0;
            if ((keyDeclared && Key.Type is ForyAny) || (valueDeclared && Value.Type is ForyAny))
                throw reader.Malformed("a map side is written as a declared type, but no type is known here");

            if (keyNull || valueNull)
            {
                if (keyNull && !Key.Nullable)
                    throw reader.Malformed($"a null key in a map of {Key.Type.FletName}");
                if (valueNull && !Value.Nullable && Value.Type is not ForyAny)
                    throw reader.Malformed($"a null value in a map of {Value.Type.FletName}");
                FletValue nullKey = keyNull ? FletValue.Null : ReadSide(ref reader, decoder, Key, keyDeclared, keyRef, null);
                FletValue nullValue = valueNull
                    ? FletValue.Null
                    : ReadSide(ref reader, decoder, Value, valueDeclared, valueRef, null);
                map.Set(nullKey, nullValue);
                read++;
                continue;
            }

            int size = reader.ReadByte();
            if (size == 0)
                throw reader.Malformed("a map chunk of zero pairs");
            if (read + (uint)size > total)
                throw reader.Malformed($"map chunks hold more than the {total} pairs announced");
            ForyWireType? keyWire = keyDeclared ? null : decoder.ReadTypeInfo(ref reader);
            ForyWireType? valueWire = valueDeclared ? null : decoder.ReadTypeInfo(ref reader);
            for (int pair = 0; pair < size; pair++)
            {
                FletValue entryKey = ReadSide(ref reader, decoder, Key, keyDeclared, keyRef, keyWire);
                FletValue entryValue = ReadSide(ref reader, decoder, Value, valueDeclared, valueRef, valueWire);
                map.Set(entryKey, entryValue);
            }
            read += (uint)size;
        }
        return result;
    }

    private static FletValue ReadSide(ref ForyReader reader, ForyDecoder decoder, ForySlot slot, bool declared,
        bool trackRef, ForyWireType? wire)
    {
        int referenceSlot = -1;
        if (trackRef && !decoder.ReadFlag(ref reader, out FletValue decided, out referenceSlot))
        {
            if (decided.Kind == FletValueKind.Null && !slot.Nullable && slot.Type is not ForyAny)
                throw reader.Malformed($"a null where a {slot.Type.FletName} is required");
            return decided;
        }
        decoder.Enter(ref reader);
        FletValue value;
        if (declared)
            value = slot.Type.ReadData(ref reader, decoder);
        else
            value = ReadWithWire(ref reader, decoder, slot.Type, wire ?? decoder.ReadTypeInfo(ref reader));
        decoder.Leave();
        decoder.Complete(referenceSlot, value);
        return value;
    }

    public override string Fingerprint(HashSet<ForyType> visiting) =>
        $"{(int)TypeId}[{Key.Type.Fingerprint(visiting)}|{Value.Type.Fingerprint(visiting)}]";
}
