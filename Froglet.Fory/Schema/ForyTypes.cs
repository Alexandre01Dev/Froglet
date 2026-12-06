using System.Runtime.InteropServices;
using Froglet.Fory.Xlang;
using Froglet.Runtime;

namespace Froglet.Fory.Schema;

/// <summary>A position that holds a value of a type: a field, an element, a key, a payload. It may admit null.</summary>
internal readonly record struct ForySlot(ForyType Type, bool Nullable);

/// <summary>
/// One Froglet type as the XLang format sees it: the plan both directions follow. A plan is built once per
/// type from the compiler's record and enum metadata (<see cref="ForySchema"/>) and reused for every value, so
/// encoding a record walks a precomputed field order instead of inspecting the value.
/// </summary>
/// <remarks>
/// Three layers are written for a value in a polymorphic position (the root, an <c>Any</c>, a union case):
/// a reference flag, the type information, then the data. A declared position — a struct field, the element of
/// a declared collection — writes only what the peer cannot know from its own schema: a flag when the
/// position is nullable, then the data.
/// </remarks>
internal abstract class ForyType
{
    /// <summary>The type id written as type information; for user types, the kind.</summary>
    public abstract ForyTypeId TypeId { get; }

    /// <summary>The Froglet type this plan reads and writes, for messages.</summary>
    public abstract string FletName { get; }

    /// <summary>Bool and the numbers: sorted first among a struct's fields, written without a flag.</summary>
    public virtual bool IsPrimitive => false;

    /// <summary>The width a primitive sorts by (8, 4, 2, 1).</summary>
    public virtual int PrimitiveSize => 0;

    /// <summary>Whether the primitive is a varint (sorted after the fixed-width ones).</summary>
    public virtual bool IsCompressed => false;

    public virtual void WriteTypeInfo(ForyEncoder encoder) => encoder.Writer.WriteVarUInt32((uint)TypeId);

    /// <summary>Writes the data of <paramref name="value"/>. <paramref name="declared"/>: the peer knows this type statically.</summary>
    public abstract void WriteData(ForyEncoder encoder, FletValue value, bool declared);

    /// <summary>Reads data written for this plan's own encoding (a declared position).</summary>
    public abstract FletValue ReadData(ref ForyReader reader, ForyDecoder decoder);

    /// <summary>Whether data announced by <paramref name="wire"/> can be read into this type.</summary>
    public virtual bool Accepts(in ForyWireType wire) => wire.Id == TypeId;

    /// <summary>Reads data announced by <paramref name="wire"/>, which <see cref="Accepts"/> admitted.</summary>
    public virtual FletValue ReadWire(ref ForyReader reader, ForyDecoder decoder, in ForyWireType wire) =>
        ReadData(ref reader, decoder);

    /// <summary>The fingerprint the schema hash is computed over.</summary>
    public abstract string Fingerprint(HashSet<ForyType> visiting);

    // ------------------------------------------------------------------ shared value layers

    /// <summary>A value with its flag and type information: the root, an Any, a union case.</summary>
    public static void WriteFull(ForyEncoder encoder, ForySlot slot, FletValue value)
    {
        if (value.Kind == FletValueKind.Null)
        {
            encoder.Writer.WriteByte(ForyWire.NullFlag);
            return;
        }
        encoder.Writer.WriteByte(ForyWire.NotNullValueFlag);
        ForyType type = slot.Type is ForyAny ? encoder.Schema.TypeOfValue(value) : slot.Type;
        type.WriteTypeInfo(encoder);
        encoder.Enter();
        type.WriteData(encoder, value, declared: false);
        encoder.Leave();
    }

    public static FletValue ReadFull(ref ForyReader reader, ForyDecoder decoder, ForySlot slot)
    {
        if (!decoder.ReadFlag(ref reader, out FletValue decided, out int referenceSlot))
            return CheckNull(ref reader, decided, slot);
        ForyWireType wire = decoder.ReadTypeInfo(ref reader);
        FletValue value = ReadWithWire(ref reader, decoder, slot.Type, wire);
        decoder.Complete(referenceSlot, value);
        return value;
    }

    /// <summary>Reads data announced by <paramref name="wire"/> into <paramref name="expected"/>, or into what the wire names for Any.</summary>
    public static FletValue ReadWithWire(ref ForyReader reader, ForyDecoder decoder, ForyType expected,
        in ForyWireType wire)
    {
        ForyType type = expected is ForyAny ? decoder.Schema.TypeForWire(ref reader, wire) : expected;
        if (!type.Accepts(wire))
            throw reader.Malformed($"expected {type.FletName} but the data holds {decoder.Schema.DescribeWire(wire)}");
        decoder.Enter(ref reader);
        FletValue value = type.ReadWire(ref reader, decoder, wire);
        decoder.Leave();
        return value;
    }

    /// <summary>A declared position: a flag only when nullable, then the data.</summary>
    public static void WriteDeclared(ForyEncoder encoder, ForySlot slot, FletValue value)
    {
        if (slot.Type is ForyAny)
        {
            WriteFull(encoder, slot, value);
            return;
        }
        if (slot.Nullable)
        {
            if (value.Kind == FletValueKind.Null)
            {
                encoder.Writer.WriteByte(ForyWire.NullFlag);
                return;
            }
            encoder.Writer.WriteByte(ForyWire.NotNullValueFlag);
        }
        encoder.Enter();
        slot.Type.WriteData(encoder, value, declared: true);
        encoder.Leave();
    }

    public static FletValue ReadDeclared(ref ForyReader reader, ForyDecoder decoder, ForySlot slot)
    {
        if (slot.Type is ForyAny)
            return ReadFull(ref reader, decoder, slot);
        int referenceSlot = -1;
        if (slot.Nullable && !decoder.ReadFlag(ref reader, out FletValue decided, out referenceSlot))
            return CheckNull(ref reader, decided, slot);
        decoder.Enter(ref reader);
        FletValue value = slot.Type.ReadData(ref reader, decoder);
        decoder.Leave();
        decoder.Complete(referenceSlot, value);
        return value;
    }

    private static FletValue CheckNull(ref ForyReader reader, FletValue decided, ForySlot slot)
    {
        if (decided.Kind == FletValueKind.Null && !slot.Nullable && slot.Type is not ForyAny)
            throw reader.Malformed($"null where a {slot.Type.FletName} is required");
        return decided;
    }
}

/// <summary>A dynamic position (<c>Any</c>): the value says what it is, and so does the wire.</summary>
internal sealed class ForyAny : ForyType
{
    public static readonly ForyAny Instance = new();

    public override ForyTypeId TypeId => ForyTypeId.Unknown;

    public override string FletName => "Any";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared) =>
        encoder.Schema.TypeOfValue(value).WriteData(encoder, value, declared);

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        throw reader.Malformed("a dynamic value without type information");

    public override bool Accepts(in ForyWireType wire) => true;

    public override string Fingerprint(HashSet<ForyType> visiting) => "0";
}

/// <summary>The scalar kinds Froglet has, each with the XLang encoding it writes.</summary>
internal enum ForyScalarKind
{
    Bool,
    Int8,
    Int16,
    Int32,
    Int64,
    UInt8,
    UInt16,
    UInt32,
    UInt64,
    Float32,
    Float64
}

/// <summary>Bool, the integers and the floats.</summary>
internal sealed class ForyScalar : ForyType
{
    private ForyScalar(ForyScalarKind kind, string fletName)
    {
        Kind = kind;
        FletName = fletName;
    }

    public static readonly ForyScalar Bool = new(ForyScalarKind.Bool, "Bool");
    public static readonly ForyScalar Int8 = new(ForyScalarKind.Int8, "Int8");
    public static readonly ForyScalar Int16 = new(ForyScalarKind.Int16, "Int16");
    public static readonly ForyScalar Int32 = new(ForyScalarKind.Int32, "Int32");
    public static readonly ForyScalar Int64 = new(ForyScalarKind.Int64, "Int");
    public static readonly ForyScalar UInt8 = new(ForyScalarKind.UInt8, "UInt8");
    public static readonly ForyScalar UInt16 = new(ForyScalarKind.UInt16, "UInt16");
    public static readonly ForyScalar UInt32 = new(ForyScalarKind.UInt32, "UInt32");
    public static readonly ForyScalar UInt64 = new(ForyScalarKind.UInt64, "UInt64");
    public static readonly ForyScalar Float32 = new(ForyScalarKind.Float32, "Float32");
    public static readonly ForyScalar Float64 = new(ForyScalarKind.Float64, "Float");

    public ForyScalarKind Kind { get; }

    public override string FletName { get; }

    public override bool IsPrimitive => true;

    public bool IsInteger => Kind is not (ForyScalarKind.Bool or ForyScalarKind.Float32 or ForyScalarKind.Float64);

    public bool IsFloat => Kind is ForyScalarKind.Float32 or ForyScalarKind.Float64;

    /// <summary>
    /// The encoding: Froglet's 32- and 64-bit integers are written as varints (VARINT32, VARINT64, VAR_UINT32,
    /// VAR_UINT64), which is what the Java <c>int</c>/<c>long</c>, Python <c>int</c>, Go and Rust defaults read.
    /// </summary>
    public override ForyTypeId TypeId => Kind switch
    {
        ForyScalarKind.Bool => ForyTypeId.Bool,
        ForyScalarKind.Int8 => ForyTypeId.Int8,
        ForyScalarKind.Int16 => ForyTypeId.Int16,
        ForyScalarKind.Int32 => ForyTypeId.VarInt32,
        ForyScalarKind.Int64 => ForyTypeId.VarInt64,
        ForyScalarKind.UInt8 => ForyTypeId.UInt8,
        ForyScalarKind.UInt16 => ForyTypeId.UInt16,
        ForyScalarKind.UInt32 => ForyTypeId.VarUInt32,
        ForyScalarKind.UInt64 => ForyTypeId.VarUInt64,
        ForyScalarKind.Float32 => ForyTypeId.Float32,
        _ => ForyTypeId.Float64
    };

    public override int PrimitiveSize => Kind switch
    {
        ForyScalarKind.Bool or ForyScalarKind.Int8 or ForyScalarKind.UInt8 => 1,
        ForyScalarKind.Int16 or ForyScalarKind.UInt16 => 2,
        ForyScalarKind.Int32 or ForyScalarKind.UInt32 or ForyScalarKind.Float32 => 4,
        _ => 8
    };

    public override bool IsCompressed => TypeId is ForyTypeId.VarInt32 or ForyTypeId.VarInt64
        or ForyTypeId.VarUInt32 or ForyTypeId.VarUInt64;

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        ForyWriter writer = encoder.Writer;
        switch (Kind)
        {
        case ForyScalarKind.Bool:
            writer.WriteBool(value.AsBoolean());
            break;
        case ForyScalarKind.Int8:
            writer.WriteInt8(checked((sbyte)value.AsInteger()));
            break;
        case ForyScalarKind.Int16:
            writer.WriteInt16(checked((short)value.AsInteger()));
            break;
        case ForyScalarKind.Int32:
            writer.WriteVarInt32(checked((int)value.AsInteger()));
            break;
        case ForyScalarKind.Int64:
            writer.WriteVarInt64(value.AsInteger());
            break;
        case ForyScalarKind.UInt8:
            writer.WriteByte(checked((byte)value.AsInteger()));
            break;
        case ForyScalarKind.UInt16:
            writer.WriteInt16(unchecked((short)checked((ushort)value.AsInteger())));
            break;
        case ForyScalarKind.UInt32:
            writer.WriteVarUInt32(checked((uint)value.AsInteger()));
            break;
        case ForyScalarKind.UInt64:
            writer.WriteVarUInt64(checked((ulong)value.AsInteger()));
            break;
        case ForyScalarKind.Float32:
            writer.WriteFloat32((float)value.AsFloat());
            break;
        default:
            writer.WriteFloat64(value.AsFloat());
            break;
        }
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) => Kind switch
    {
        ForyScalarKind.Bool => FletValue.FromBoolean(reader.ReadBool()),
        ForyScalarKind.Int8 => FletValue.FromInteger(reader.ReadInt8()),
        ForyScalarKind.Int16 => FletValue.FromInteger(reader.ReadInt16()),
        ForyScalarKind.Int32 => FletValue.FromInteger(reader.ReadVarInt32()),
        ForyScalarKind.Int64 => FletValue.FromInteger(reader.ReadVarInt64()),
        ForyScalarKind.UInt8 => FletValue.FromInteger(reader.ReadByte()),
        ForyScalarKind.UInt16 => FletValue.FromInteger((ushort)reader.ReadInt16()),
        ForyScalarKind.UInt32 => FletValue.FromInteger(reader.ReadVarUInt32()),
        ForyScalarKind.UInt64 => FromUnsigned(ref reader, reader.ReadVarUInt64()),
        ForyScalarKind.Float32 => FletValue.FromFloat(reader.ReadFloat32()),
        _ => FletValue.FromFloat(reader.ReadFloat64())
    };

    public override bool Accepts(in ForyWireType wire) => Kind switch
    {
        ForyScalarKind.Bool => wire.Id == ForyTypeId.Bool,
        ForyScalarKind.Float32 or ForyScalarKind.Float64 => IsFloatWire(wire.Id),
        _ => IsIntegerWire(wire.Id)
    };

    public override FletValue ReadWire(ref ForyReader reader, ForyDecoder decoder, in ForyWireType wire)
    {
        if (Kind == ForyScalarKind.Bool)
            return FletValue.FromBoolean(reader.ReadBool());
        if (IsFloat)
        {
            double number = ReadFloatWire(ref reader, wire.Id);
            return FletValue.FromFloat(Kind == ForyScalarKind.Float32 ? (float)number : number);
        }

        // Any integer encoding reads into any integer type its value fits.
        if (IsUnsignedWire(wire.Id))
        {
            ulong unsigned = ReadUnsignedWire(ref reader, wire.Id);
            if (unsigned > long.MaxValue || !Fits((long)unsigned))
                throw reader.Malformed($"{unsigned} does not fit in {FletName}");
            return FletValue.FromInteger((long)unsigned);
        }
        long signed = ReadSignedWire(ref reader, wire.Id);
        if (!Fits(signed))
            throw reader.Malformed($"{signed} does not fit in {FletName}");
        return FletValue.FromInteger(signed);
    }

    public override string Fingerprint(HashSet<ForyType> visiting) => ((int)TypeId).ToString();

    /// <summary>Whether an integer is in this scalar's range (the wire reader and the JSON reader both ask).</summary>
    public bool Fits(long value) => Kind switch
    {
        ForyScalarKind.Int8 => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        ForyScalarKind.Int16 => value is >= short.MinValue and <= short.MaxValue,
        ForyScalarKind.Int32 => value is >= int.MinValue and <= int.MaxValue,
        ForyScalarKind.UInt8 => value is >= 0 and <= byte.MaxValue,
        ForyScalarKind.UInt16 => value is >= 0 and <= ushort.MaxValue,
        ForyScalarKind.UInt32 => value is >= 0 and <= uint.MaxValue,
        ForyScalarKind.UInt64 => value >= 0,
        _ => true
    };

    private static FletValue FromUnsigned(ref ForyReader reader, ulong value) =>
        value <= long.MaxValue
            ? FletValue.FromInteger((long)value)
            : throw reader.Malformed($"{value} is above the largest UInt64 Froglet holds today ({long.MaxValue})");

    public static bool IsIntegerWire(ForyTypeId id) => id is >= ForyTypeId.Int8 and <= ForyTypeId.TaggedUInt64;

    public static bool IsFloatWire(ForyTypeId id) => id is ForyTypeId.Float16 or ForyTypeId.BFloat16
        or ForyTypeId.Float32 or ForyTypeId.Float64;

    private static bool IsUnsignedWire(ForyTypeId id) => id is >= ForyTypeId.UInt8 and <= ForyTypeId.TaggedUInt64;

    private static long ReadSignedWire(ref ForyReader reader, ForyTypeId id) => id switch
    {
        ForyTypeId.Int8 => reader.ReadInt8(),
        ForyTypeId.Int16 => reader.ReadInt16(),
        ForyTypeId.Int32 => reader.ReadInt32(),
        ForyTypeId.VarInt32 => reader.ReadVarInt32(),
        ForyTypeId.Int64 => reader.ReadInt64(),
        ForyTypeId.VarInt64 => reader.ReadVarInt64(),
        ForyTypeId.TaggedInt64 => reader.ReadTaggedInt64(),
        _ => throw reader.Malformed($"{id} is not a signed integer")
    };

    private static ulong ReadUnsignedWire(ref ForyReader reader, ForyTypeId id) => id switch
    {
        ForyTypeId.UInt8 => reader.ReadByte(),
        ForyTypeId.UInt16 => (ushort)reader.ReadInt16(),
        ForyTypeId.UInt32 => (uint)reader.ReadInt32(),
        ForyTypeId.VarUInt32 => reader.ReadVarUInt32(),
        ForyTypeId.UInt64 => (ulong)reader.ReadInt64(),
        ForyTypeId.VarUInt64 => reader.ReadVarUInt64(),
        ForyTypeId.TaggedUInt64 => reader.ReadTaggedUInt64(),
        _ => throw reader.Malformed($"{id} is not an unsigned integer")
    };

    private static double ReadFloatWire(ref ForyReader reader, ForyTypeId id) => id switch
    {
        ForyTypeId.Float16 => reader.ReadFloat16(),
        ForyTypeId.BFloat16 => reader.ReadBFloat16(),
        ForyTypeId.Float32 => reader.ReadFloat32(),
        ForyTypeId.Float64 => reader.ReadFloat64(),
        _ => throw reader.Malformed($"{id} is not a float")
    };
}

/// <summary>String: always written as UTF-8; LATIN1, UTF-16 and UTF-8 are all read.</summary>
internal sealed class ForyString : ForyType
{
    public static readonly ForyString Instance = new();

    public override ForyTypeId TypeId => ForyTypeId.String;

    public override string FletName => "String";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared) =>
        encoder.Writer.WriteString(value.AsString());

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        FletValue.FromString(reader.ReadString());

    public override string Fingerprint(HashSet<ForyType> visiting) => ((int)TypeId).ToString();
}

/// <summary>
/// Duration (a Float of seconds at run time) as DURATION: signed varint64 seconds, then int32 nanoseconds in
/// [0, 10^9), so -0.5 s is (-1 s, 500 000 000 ns), the specification's own example.
/// </summary>
internal sealed class ForyDuration : ForyType
{
    public static readonly ForyDuration Instance = new();

    public override ForyTypeId TypeId => ForyTypeId.Duration;

    public override string FletName => "Duration";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        (long seconds, int nanoseconds) = Split(value.AsFloat());
        encoder.Writer.WriteVarInt64(seconds);
        encoder.Writer.WriteInt32(nanoseconds);
    }

    public static (long Seconds, int Nanoseconds) Split(double seconds)
    {
        if (!double.IsFinite(seconds) || Math.Abs(seconds) > 9.2e18)
            throw new ForyEncodeException($"the Duration {seconds} s has no DURATION form");
        double whole = Math.Floor(seconds);
        long nanoseconds = (long)Math.Round((seconds - whole) * 1e9);
        long result = (long)whole;
        if (nanoseconds >= 1_000_000_000)
        {
            result++;
            nanoseconds -= 1_000_000_000;
        }
        return (result, (int)nanoseconds);
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder)
    {
        long seconds = reader.ReadVarInt64();
        int nanoseconds = reader.ReadInt32();
        if (nanoseconds is < 0 or >= 1_000_000_000)
            throw reader.Malformed($"a DURATION carries {nanoseconds} ns, outside [0, 10^9)");
        return FletValue.FromFloat(seconds + nanoseconds / 1e9);
    }

    public override string Fingerprint(HashSet<ForyType> visiting) => ((int)TypeId).ToString();
}

/// <summary><c>List&lt;UInt8&gt;</c>, Froglet's bytes, as BINARY: a byte count, then the bytes.</summary>
internal sealed class ForyBinary : ForyType
{
    public static readonly ForyBinary Instance = new();

    public override ForyTypeId TypeId => ForyTypeId.Binary;

    public override string FletName => "List<UInt8>";

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        FletList list = value.AsList();
        encoder.Writer.WriteVarUInt32((uint)list.Count);
        Span<byte> target = encoder.Writer.Reserve(list.Count);
        ForyBytes.CopyToBytes(list, target);
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        ReadBytes(ref reader, decoder, reader.ReadPrimitiveArrayBytes(1));

    public override bool Accepts(in ForyWireType wire) =>
        wire.Id is ForyTypeId.Binary or ForyTypeId.UInt8Array or ForyTypeId.Int8Array;

    public override FletValue ReadWire(ref ForyReader reader, ForyDecoder decoder, in ForyWireType wire) =>
        ReadData(ref reader, decoder);

    private static FletValue ReadBytes(ref ForyReader reader, ForyDecoder decoder, ReadOnlySpan<byte> bytes)
    {
        decoder.Spend(ref reader, bytes.Length / 8);
        return decoder.NewByteList(bytes.ToArray());
    }

    public override string Fingerprint(HashSet<ForyType> visiting) => ((int)TypeId).ToString();
}

/// <summary>Conversions between Froglet's List of byte-sized Ints and raw bytes.</summary>
internal static class ForyBytes
{
    public static void CopyToBytes(FletList list, Span<byte> target)
    {
        if (list.Form == FletListForm.UInt8)
        {
            // Already bytes, every one in range.
            list.ByteSpan.CopyTo(target);
            return;
        }
        if (list.HoldsIntegers)
        {
            ReadOnlySpan<long> integers = list.IntegerSpan;
            for (int index = 0; index < integers.Length; index++)
                target[index] = ToByte(integers[index]);
            return;
        }
        for (int index = 0; index < list.Count; index++)
            target[index] = ToByte(list.GetUnchecked(index).AsInteger());
    }

    public static byte ToByte(long value) => value is >= 0 and <= 255
        ? (byte)value
        : throw new ForyEncodeException($"{value} is not a byte (0 to 255)");
}

/// <summary>
/// A typed List of numbers or Bools as a primitive array (BOOL_ARRAY, INT32_ARRAY, FLOAT64_ARRAY, …): a byte
/// count and the elements little-endian, copied in bulk. <c>List&lt;Int&gt;</c>, which the runtime already keeps as
/// a <c>long</c> array, goes out in a single memory copy and comes back as one.
/// </summary>
internal sealed class ForyArray : ForyType
{
    private ForyArray(ForyScalar element) => Element = element;

    private static readonly Dictionary<ForyScalarKind, ForyArray> Arrays = new()
    {
        [ForyScalarKind.Bool] = new(ForyScalar.Bool),
        [ForyScalarKind.Int8] = new(ForyScalar.Int8),
        [ForyScalarKind.Int16] = new(ForyScalar.Int16),
        [ForyScalarKind.Int32] = new(ForyScalar.Int32),
        [ForyScalarKind.Int64] = new(ForyScalar.Int64),
        [ForyScalarKind.UInt16] = new(ForyScalar.UInt16),
        [ForyScalarKind.UInt32] = new(ForyScalar.UInt32),
        [ForyScalarKind.UInt64] = new(ForyScalar.UInt64),
        [ForyScalarKind.Float32] = new(ForyScalar.Float32),
        [ForyScalarKind.Float64] = new(ForyScalar.Float64)
    };

    public static ForyArray For(ForyScalar element) => Arrays[element.Kind];

    public ForyScalar Element { get; }

    public override string FletName => $"List<{Element.FletName}>";

    public override ForyTypeId TypeId => ArrayId(Element.Kind);

    private static ForyTypeId ArrayId(ForyScalarKind kind) => kind switch
    {
        ForyScalarKind.Bool => ForyTypeId.BoolArray,
        ForyScalarKind.Int8 => ForyTypeId.Int8Array,
        ForyScalarKind.Int16 => ForyTypeId.Int16Array,
        ForyScalarKind.Int32 => ForyTypeId.Int32Array,
        ForyScalarKind.Int64 => ForyTypeId.Int64Array,
        ForyScalarKind.UInt8 => ForyTypeId.UInt8Array,
        ForyScalarKind.UInt16 => ForyTypeId.UInt16Array,
        ForyScalarKind.UInt32 => ForyTypeId.UInt32Array,
        ForyScalarKind.UInt64 => ForyTypeId.UInt64Array,
        ForyScalarKind.Float32 => ForyTypeId.Float32Array,
        _ => ForyTypeId.Float64Array
    };

    public override void WriteData(ForyEncoder encoder, FletValue value, bool declared)
    {
        FletList list = value.AsList();
        int count = list.Count;
        ForyWriter writer = encoder.Writer;
        switch (Element.Kind)
        {
        case ForyScalarKind.Int64 when list.HoldsIntegers:
            writer.WritePrimitiveArray(list.IntegerSpan);
            return;
        case ForyScalarKind.Float64:
        {
            writer.WriteVarUInt32(checked((uint)count * 8));
            Span<double> target = MemoryMarshal.Cast<byte, double>(writer.Reserve(count * 8));
            for (int index = 0; index < count; index++)
                target[index] = list.GetUnchecked(index).AsFloat();
            if (!BitConverter.IsLittleEndian)
                ReverseInPlace(MemoryMarshal.AsBytes(target), 8);
            return;
        }
        }

        int size = Element.PrimitiveSize;
        writer.WriteVarUInt32(checked((uint)(count * size)));
        Span<byte> bytes = writer.Reserve(count * size);
        for (int index = 0; index < count; index++)
        {
            FletValue item = list.GetUnchecked(index);
            Span<byte> slot = bytes.Slice(index * size, size);
            switch (Element.Kind)
            {
            case ForyScalarKind.Bool:
                slot[0] = item.AsBoolean() ? (byte)1 : (byte)0;
                break;
            case ForyScalarKind.Int8:
                slot[0] = (byte)checked((sbyte)item.AsInteger());
                break;
            case ForyScalarKind.Int16:
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(slot, checked((short)item.AsInteger()));
                break;
            case ForyScalarKind.UInt16:
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(slot, checked((ushort)item.AsInteger()));
                break;
            case ForyScalarKind.Int32:
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(slot, checked((int)item.AsInteger()));
                break;
            case ForyScalarKind.UInt32:
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(slot, checked((uint)item.AsInteger()));
                break;
            case ForyScalarKind.Int64:
                System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(slot, item.AsInteger());
                break;
            case ForyScalarKind.UInt64:
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(slot, checked((ulong)item.AsInteger()));
                break;
            case ForyScalarKind.Float32:
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(slot, (float)item.AsFloat());
                break;
            }
        }
    }

    private static void ReverseInPlace(Span<byte> bytes, int size)
    {
        for (int start = 0; start < bytes.Length; start += size)
            bytes.Slice(start, size).Reverse();
    }

    public override FletValue ReadData(ref ForyReader reader, ForyDecoder decoder) =>
        ReadArray(ref reader, decoder, TypeId);

    /// <summary>Any numeric array whose elements convert to this element type, or a LIST of them.</summary>
    public override bool Accepts(in ForyWireType wire) =>
        wire.Id == ForyTypeId.List || wire.Id == TypeId ||
        (Element.IsInteger && wire.Id is >= ForyTypeId.Int8Array and <= ForyTypeId.UInt64Array) ||
        (Element.IsInteger && wire.Id == ForyTypeId.Binary) ||
        (Element.IsFloat && wire.Id is ForyTypeId.Float16Array or ForyTypeId.BFloat16Array
            or ForyTypeId.Float32Array or ForyTypeId.Float64Array);

    public override FletValue ReadWire(ref ForyReader reader, ForyDecoder decoder, in ForyWireType wire) =>
        wire.Id == ForyTypeId.List
            ? ForyList.ReadElements(ref reader, decoder, new ForySlot(Element, false), isSet: false)
            : ReadArray(ref reader, decoder, wire.Id);

    private FletValue ReadArray(ref ForyReader reader, ForyDecoder decoder, ForyTypeId id)
    {
        int size = id switch
        {
            ForyTypeId.BoolArray or ForyTypeId.Int8Array or ForyTypeId.UInt8Array or ForyTypeId.Binary => 1,
            ForyTypeId.Int16Array or ForyTypeId.UInt16Array or ForyTypeId.Float16Array or ForyTypeId.BFloat16Array => 2,
            ForyTypeId.Int32Array or ForyTypeId.UInt32Array or ForyTypeId.Float32Array => 4,
            _ => 8
        };
        ReadOnlySpan<byte> bytes = reader.ReadPrimitiveArrayBytes(size);
        int count = bytes.Length / size;
        decoder.Spend(ref reader, count / 4);

        if (id == ForyTypeId.Int64Array && Element.Kind == ForyScalarKind.Int64)
        {
            long[] integers = new long[count];
            bytes.CopyTo(MemoryMarshal.AsBytes(integers.AsSpan()));
            if (!BitConverter.IsLittleEndian)
                ReverseInPlace(MemoryMarshal.AsBytes(integers.AsSpan()), 8);
            return decoder.NewIntegerList(integers);
        }

        if (Element.IsInteger)
        {
            long[] integers = new long[count];
            for (int index = 0; index < count; index++)
            {
                ReadOnlySpan<byte> slot = bytes.Slice(index * size, size);
                long value;
                switch (id)
                {
                case ForyTypeId.Int8Array:
                    value = (sbyte)slot[0];
                    break;
                case ForyTypeId.UInt8Array or ForyTypeId.Binary:
                    value = slot[0];
                    break;
                case ForyTypeId.Int16Array:
                    value = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(slot);
                    break;
                case ForyTypeId.UInt16Array:
                    value = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(slot);
                    break;
                case ForyTypeId.Int32Array:
                    value = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(slot);
                    break;
                case ForyTypeId.UInt32Array:
                    value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(slot);
                    break;
                case ForyTypeId.Int64Array:
                    value = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(slot);
                    break;
                default:
                {
                    ulong unsigned = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(slot);
                    if (unsigned > long.MaxValue)
                        throw reader.Malformed($"{unsigned} is above the largest UInt64 Froglet holds today");
                    value = (long)unsigned;
                    break;
                }
                }
                if (!FitsElement(value))
                    throw reader.Malformed($"{value} does not fit in {Element.FletName}");
                integers[index] = value;
            }
            return decoder.NewIntegerList(integers);
        }

        FletValue[] items = new FletValue[count];
        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> slot = bytes.Slice(index * size, size);
            items[index] = id switch
            {
                ForyTypeId.BoolArray => slot[0] switch
                {
                    0 => FletValue.False,
                    1 => FletValue.True,
                    _ => throw reader.Malformed($"a Bool must be 0 or 1, found {slot[0]}")
                },
                ForyTypeId.Float16Array => FletValue.FromFloat(
                    (float)BitConverter.UInt16BitsToHalf(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(slot))),
                ForyTypeId.BFloat16Array => FletValue.FromFloat(BitConverter.Int32BitsToSingle(
                    System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(slot) << 16)),
                ForyTypeId.Float32Array => FletValue.FromFloat(
                    System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(slot)),
                _ => FletValue.FromFloat(System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(slot))
            };
        }
        return decoder.NewList(items);
    }

    private bool FitsElement(long value) => Element.Kind switch
    {
        ForyScalarKind.Int8 => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        ForyScalarKind.Int16 => value is >= short.MinValue and <= short.MaxValue,
        ForyScalarKind.Int32 => value is >= int.MinValue and <= int.MaxValue,
        ForyScalarKind.UInt16 => value is >= 0 and <= ushort.MaxValue,
        ForyScalarKind.UInt32 => value is >= 0 and <= uint.MaxValue,
        ForyScalarKind.UInt64 => value >= 0,
        _ => true
    };

    public override string Fingerprint(HashSet<ForyType> visiting) => ((int)TypeId).ToString();
}
