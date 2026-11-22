namespace Froglet.Fory.Xlang;

/// <summary>
/// The internal type ids of the Apache Fory XLang specification (1.7, "Type ID" table). Every value written with
/// type information starts with one of these as an unsigned varint32; the user-registered kinds
/// (<see cref="Enum"/>, <see cref="Struct"/>, <see cref="CompatibleStruct"/>, <see cref="Ext"/>,
/// <see cref="TypedUnion"/>) are followed by the user type id as a second varint32, and the named kinds by their
/// namespace and type name as meta strings.
/// </summary>
public enum ForyTypeId : byte
{
    Unknown = 0,
    Bool = 1,
    Int8 = 2,
    Int16 = 3,
    Int32 = 4,
    VarInt32 = 5,
    Int64 = 6,
    VarInt64 = 7,
    TaggedInt64 = 8,
    UInt8 = 9,
    UInt16 = 10,
    UInt32 = 11,
    VarUInt32 = 12,
    UInt64 = 13,
    VarUInt64 = 14,
    TaggedUInt64 = 15,
    Float8 = 16,
    Float16 = 17,
    BFloat16 = 18,
    Float32 = 19,
    Float64 = 20,
    String = 21,
    List = 22,
    Set = 23,
    Map = 24,
    Enum = 25,
    NamedEnum = 26,
    Struct = 27,
    CompatibleStruct = 28,
    NamedStruct = 29,
    NamedCompatibleStruct = 30,
    Ext = 31,
    NamedExt = 32,
    Union = 33,
    TypedUnion = 34,
    NamedUnion = 35,
    None = 36,
    Duration = 37,
    Timestamp = 38,
    Date = 39,
    Decimal = 40,
    Binary = 41,
    Array = 42,
    BoolArray = 43,
    Int8Array = 44,
    Int16Array = 45,
    Int32Array = 46,
    Int64Array = 47,
    UInt8Array = 48,
    UInt16Array = 49,
    UInt32Array = 50,
    UInt64Array = 51,
    Float8Array = 52,
    Float16Array = 53,
    BFloat16Array = 54,
    Float32Array = 55,
    Float64Array = 56
}

/// <summary>The byte constants of the specification: header bitmap, reference flags, collection headers.</summary>
public static class ForyWire
{
    /// <summary>Header bit 0 in the specification's form: the payload is XLang.</summary>
    public const byte HeaderXlang = 0x01;

    /// <summary>Header bit 1 in the specification's form: out-of-band buffers follow (not supported here).</summary>
    public const byte HeaderOutOfBand = 0x02;

    /// <summary>NULL_FLAG (-3): the value is null; nothing follows.</summary>
    public const byte NullFlag = 0xFD;

    /// <summary>REF_FLAG (-2): a reference to an earlier value; a varuint32 reference id follows.</summary>
    public const byte RefFlag = 0xFE;

    /// <summary>NOT_NULL_VALUE_FLAG (-1): a value follows and is not reference-tracked.</summary>
    public const byte NotNullValueFlag = 0xFF;

    /// <summary>REF_VALUE_FLAG (0): the first occurrence of a tracked value; it takes the next reference id.</summary>
    public const byte RefValueFlag = 0x00;

    /// <summary>Collection elements header, bit 0: elements are reference-tracked.</summary>
    public const byte ElementsTrackRef = 0x01;

    /// <summary>Collection elements header, bit 1: the payload contains null markers.</summary>
    public const byte ElementsHasNull = 0x02;

    /// <summary>Collection elements header, bit 2: the elements are the declared element type.</summary>
    public const byte ElementsDeclaredType = 0x04;

    /// <summary>Collection elements header, bit 3: every element has the same concrete type.</summary>
    public const byte ElementsSameType = 0x08;

    /// <summary>Map chunk header bits (key side then value side).</summary>
    public const byte KeyTrackRef = 0x01, KeyHasNull = 0x02, KeyDeclaredType = 0x04;

    public const byte ValueTrackRef = 0x08, ValueHasNull = 0x10, ValueDeclaredType = 0x20;

    /// <summary>The most pairs one map chunk may hold.</summary>
    public const int MaxChunkSize = 255;

    /// <summary>String encodings, the low two bits of a string header.</summary>
    public const int StringLatin1 = 0, StringUtf16 = 1, StringUtf8 = 2;

    /// <summary>Meta strings longer than this carry a 64-bit hash instead of an encoding byte.</summary>
    public const int SmallMetaStringThreshold = 16;

    /// <summary>The MurmurHash3 seed the specification uses for TypeDef and meta string hashes.</summary>
    public const ulong HashSeed = 47;
}
