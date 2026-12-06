using Froglet.Fory.Xlang;
using Froglet.Runtime;

namespace Froglet.Fory.Schema;

/// <summary>The type information read in front of a value: its kind, and its user id or name when it has one.</summary>
internal readonly record struct ForyWireType(ForyTypeId Id, uint UserId, string? Namespace, string? TypeName)
{
    public bool IsNamed => Id is ForyTypeId.NamedEnum or ForyTypeId.NamedStruct or ForyTypeId.NamedUnion
        or ForyTypeId.NamedExt or ForyTypeId.NamedCompatibleStruct;

    public string Describe() => IsNamed
        ? $"{Id} '{(string.IsNullOrEmpty(Namespace) ? TypeName : Namespace + "." + TypeName)}'"
        : Id is ForyTypeId.Enum or ForyTypeId.Struct or ForyTypeId.TypedUnion or ForyTypeId.Ext
            ? $"{Id} #{UserId}"
            : Id.ToString();
}

/// <summary>Which header bitmap a writer emits; both are accepted when reading.</summary>
public enum ForyHeaderStyle
{
    /// <summary>The specification's "Fory header": bit 0 (0x01) is the XLang flag.</summary>
    Specification,

    /// <summary>The implementation guide's root frame: bit 0 is "null root", bit 1 (0x02) the XLang flag.</summary>
    ImplementationGuide
}

/// <summary>The state of one encode: the output buffer and the meta strings already written.</summary>
internal sealed class ForyEncoder(ForyWriter writer, ForySchema schema)
{
    /// <summary>Values deeper than this are refused: a List that contains itself would otherwise never end.</summary>
    public const int MaxDepth = 100;

    // Created on the first meta string: a message whose types are registered by id never needs it.
    private Dictionary<(char, string), int>? _metaStrings;

    public ForyWriter Writer { get; } = writer;

    public ForySchema Schema { get; } = schema;

    public int Depth;

    public void Enter()
    {
        if (++Depth > MaxDepth)
            throw new ForyEncodeException(
                $"the value nests deeper than {MaxDepth} levels; a collection that contains itself cannot be encoded");
    }

    public void Leave() => Depth--;

    /// <summary>
    /// A meta string: its first occurrence as <c>varuint32(length &lt;&lt; 1)</c>, then the encoding byte (or, past
    /// 16 bytes, the 64-bit hash whose low byte is the encoding), then the bytes; later occurrences as the
    /// reference <c>varuint32(((id + 1) &lt;&lt; 1) | 1)</c>.
    /// </summary>
    public void WriteMetaString(ForyMetaString meta, char context)
    {
        _metaStrings ??= new Dictionary<(char, string), int>();
        if (_metaStrings.TryGetValue((context, meta.Text), out int id))
        {
            Writer.WriteVarUInt32(((uint)(id + 1) << 1) | 1);
            return;
        }
        _metaStrings[(context, meta.Text)] = _metaStrings.Count;
        Writer.WriteVarUInt32((uint)meta.Bytes.Length << 1);
        if (meta.Bytes.Length > ForyWire.SmallMetaStringThreshold)
            Writer.WriteInt64(ForyMetaStrings.LongStringHash(meta.Bytes, meta.Encoding));
        else
            Writer.WriteByte((byte)meta.Encoding);
        Writer.WriteBytes(meta.Bytes);
    }
}

/// <summary>A value the encoder cannot represent.</summary>
internal sealed class ForyEncodeException(string message) : Exception(message);

/// <summary>
/// The state of one decode. Decoding is fail-closed: every count read from the payload is checked against what
/// remains before anything is allocated, nesting is bounded, and an element budget proportional to the input
/// bounds the total work, so a hostile payload ends in a <see cref="ForyFormatException"/>, never in a crash,
/// an unbounded allocation or a hang.
/// </summary>
internal sealed class ForyDecoder
{
    public const int MaxDepth = 100;

    private readonly List<string> _metaStrings = [];
    private readonly List<FletValue?> _references = [];
    private readonly IFletObjectRuntime? _runtime;
    private long _elementBudget;

    public ForyDecoder(ForySchema schema, IFletObjectRuntime? runtime, int inputLength)
    {
        Schema = schema;
        _runtime = runtime;
        // Every element costs at least one byte except zero-field structs and empty payloads; sixteen elements per
        // input byte (plus a floor) is far more than any real payload needs and still linear in the input.
        _elementBudget = 1024 + 16L * inputLength;
    }

    public ForySchema Schema { get; }

    public int Depth;

    public void Enter(ref ForyReader reader)
    {
        if (++Depth > MaxDepth)
            throw reader.Malformed($"values nest deeper than {MaxDepth} levels");
    }

    public void Leave() => Depth--;

    /// <summary>Charges <paramref name="count"/> elements to the budget; a payload that exhausts it is refused.</summary>
    public void Spend(ref ForyReader reader, long count)
    {
        _elementBudget -= count;
        if (_elementBudget < 0)
            throw reader.Malformed("the payload declares more elements than its size can hold");
    }

    /// <summary>A capacity for <paramref name="declared"/> elements that the remaining input cannot contradict.</summary>
    public static int SafeCapacity(ref ForyReader reader, uint declared) =>
        (int)Math.Min(declared, (uint)Math.Min(reader.Remaining + 1, 1 << 16));

    public ForyWireType ReadTypeInfo(ref ForyReader reader)
    {
        uint raw = reader.ReadVarUInt32();
        if (raw is 0 or > (uint)ForyTypeId.Float64Array)
            throw reader.Malformed($"unknown type id {raw}");
        ForyTypeId id = (ForyTypeId)raw;
        switch (id)
        {
        case ForyTypeId.Enum or ForyTypeId.Struct or ForyTypeId.TypedUnion or ForyTypeId.Ext:
            return new ForyWireType(id, reader.ReadVarUInt32(), null, null);
        case ForyTypeId.CompatibleStruct or ForyTypeId.NamedCompatibleStruct:
            throw reader.Malformed(
                "compatible structs (meta share) are not supported; configure the peer in schema-consistent mode " +
                "(Java CompatibleMode.SCHEMA_CONSISTENT, pyfory compatible=False)");
        case ForyTypeId.NamedEnum or ForyTypeId.NamedStruct or ForyTypeId.NamedUnion or ForyTypeId.NamedExt:
        {
            string ns = ReadMetaString(ref reader, ForyMetaStrings.NamespaceSpecials);
            string name = ReadMetaString(ref reader, ForyMetaStrings.TypeNameSpecials);
            return new ForyWireType(id, 0, ns, name);
        }
        case ForyTypeId.Array or ForyTypeId.Float8 or ForyTypeId.Float8Array or ForyTypeId.Unknown:
            throw reader.Malformed($"type id {raw} ({id}) is reserved or not supported");
        default:
            return new ForyWireType(id, 0, null, null);
        }
    }

    public string ReadMetaString(ref ForyReader reader, (char First, char Second) specials)
    {
        uint header = reader.ReadVarUInt32();
        if ((header & 1) == 1)
        {
            uint index = (header >> 1) - 1;
            if ((header >> 1) == 0 || index >= (uint)_metaStrings.Count)
                throw reader.Malformed($"a meta string refers to entry {index}, which was never written");
            return _metaStrings[(int)index];
        }

        uint length = header >> 1;
        byte encoding;
        if (length > ForyWire.SmallMetaStringThreshold)
            encoding = (byte)(reader.ReadInt64() & 0xFF);
        else
            encoding = reader.ReadByte();
        if (encoding > (byte)ForyMetaStringEncoding.AllToLowerSpecial)
            throw reader.Malformed($"unknown meta string encoding {encoding}");
        if (length > (uint)reader.Remaining)
            throw reader.Malformed($"a meta string claims {length} bytes but only {reader.Remaining} remain");
        string text = Schema.DecodeMetaString(reader.ReadSpan((int)length), (ForyMetaStringEncoding)encoding, specials);
        _metaStrings.Add(text);
        return text;
    }

    /// <summary>
    /// Reads a reference/null flag. Returns false with <paramref name="value"/> set when the flag already decided
    /// the value (null, or a back reference); otherwise returns true and, for a tracked first occurrence,
    /// the slot to fill with <see cref="Complete"/>.
    /// </summary>
    public bool ReadFlag(ref ForyReader reader, out FletValue value, out int slot)
    {
        slot = -1;
        value = FletValue.Null;
        byte flag = reader.ReadByte();
        switch (flag)
        {
        case ForyWire.NullFlag:
            return false;
        case ForyWire.NotNullValueFlag:
            return true;
        case ForyWire.RefValueFlag:
            slot = _references.Count;
            _references.Add(null);
            return true;
        case ForyWire.RefFlag:
        {
            uint id = reader.ReadVarUInt32();
            if (id >= (uint)_references.Count)
                throw reader.Malformed($"a reference to value #{id}, which was never written");
            value = _references[(int)id] ??
                throw reader.Malformed($"value #{id} refers to itself; cyclic values cannot be decoded");
            return false;
        }
        default:
            throw reader.Malformed($"unknown reference flag 0x{flag:X2}");
        }
    }

    public void Complete(int slot, FletValue value)
    {
        if (slot >= 0)
            _references[slot] = value;
    }

    public FletValue NewList(FletValue[] items) =>
        _runtime?.AdoptList(items) ?? FletValue.FromList(FletList.Adopt(ForyIdentities.Next(), items));

    public FletValue NewByteList(byte[] items) =>
        _runtime?.AdoptByteList(items) ?? FletValue.FromList(FletList.AdoptBytes(ForyIdentities.Next(), items));

    public FletValue NewIntegerList(long[] items) =>
        _runtime?.AdoptIntegerList(items) ?? FletValue.FromList(FletList.AdoptIntegers(ForyIdentities.Next(), items));

    public FletValue NewMap() =>
        _runtime?.CreateDefaultMap() ?? FletValue.FromMap(new FletMap(ForyIdentities.Next(), []));

    public FletValue NewSet() =>
        _runtime?.CreateEmptyCollection(FletValueKind.Set) ?? FletValue.FromSet(new FletSet(ForyIdentities.Next()));
}

/// <summary>
/// Identities for collections built without a runtime at hand. They start far above any counter a program
/// reaches, as the http module's do, so they never collide with a List the program built itself.
/// </summary>
internal static class ForyIdentities
{
    private static long _next = 3L << 48;

    public static long Next() => Interlocked.Increment(ref _next);
}
