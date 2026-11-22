using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Froglet.Fory.Xlang;

/// <summary>Malformed or unsupported XLang input. The message says which, and where.</summary>
public sealed class ForyFormatException(string message) : Exception(message);

/// <summary>
/// Reads the primitive encodings of the XLang specification from a span. Every read is bounds-checked and a
/// short or malformed payload throws <see cref="ForyFormatException"/>; nothing is read past the end, and no
/// length read from the payload is trusted before it is compared with what remains.
/// </summary>
public ref struct ForyReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public ForyReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public readonly int Position => _position;

    public readonly int Remaining => _data.Length - _position;

    public readonly bool AtEnd => _position >= _data.Length;

    public byte PeekByte()
    {
        Need(1);
        return _data[_position];
    }

    public byte ReadByte()
    {
        Need(1);
        return _data[_position++];
    }

    public bool ReadBool()
    {
        byte value = ReadByte();
        return value switch
        {
            0 => false,
            1 => true,
            _ => throw Malformed($"a Bool must be 0 or 1, found {value}")
        };
    }

    public sbyte ReadInt8() => (sbyte)ReadByte();

    public short ReadInt16()
    {
        Need(2);
        short value = BinaryPrimitives.ReadInt16LittleEndian(_data[_position..]);
        _position += 2;
        return value;
    }

    public int ReadInt32()
    {
        Need(4);
        int value = BinaryPrimitives.ReadInt32LittleEndian(_data[_position..]);
        _position += 4;
        return value;
    }

    public long ReadInt64()
    {
        Need(8);
        long value = BinaryPrimitives.ReadInt64LittleEndian(_data[_position..]);
        _position += 8;
        return value;
    }

    public float ReadFloat32()
    {
        Need(4);
        float value = BinaryPrimitives.ReadSingleLittleEndian(_data[_position..]);
        _position += 4;
        return value;
    }

    public double ReadFloat64()
    {
        Need(8);
        double value = BinaryPrimitives.ReadDoubleLittleEndian(_data[_position..]);
        _position += 8;
        return value;
    }

    /// <summary>IEEE 754 binary16, widened.</summary>
    public float ReadFloat16() => (float)BitConverter.UInt16BitsToHalf((ushort)ReadInt16());

    /// <summary>bfloat16: the high half of a float32.</summary>
    public float ReadBFloat16() => BitConverter.Int32BitsToSingle((ushort)ReadInt16() << 16);

    public uint ReadVarUInt32()
    {
        uint result = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            byte next = ReadByte();
            if (shift == 28 && next > 0x0F)
                throw Malformed("a varuint32 overflows 32 bits");
            result |= (uint)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
                return result;
        }
        throw Malformed("a varuint32 is longer than five bytes");
    }

    public int ReadVarInt32()
    {
        uint zigzag = ReadVarUInt32();
        return (int)(zigzag >> 1) ^ -(int)(zigzag & 1);
    }

    /// <summary>The PVL varuint64: up to eight 7-bit groups, then a ninth byte of eight bits.</summary>
    public ulong ReadVarUInt64()
    {
        ulong result = 0;
        for (int group = 0; group < 8; group++)
        {
            byte next = ReadByte();
            result |= (ulong)(next & 0x7F) << (group * 7);
            if ((next & 0x80) == 0)
                return result;
        }
        return result | ((ulong)ReadByte() << 56);
    }

    public long ReadVarInt64()
    {
        ulong zigzag = ReadVarUInt64();
        return (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
    }

    /// <summary>TAGGED_INT64: bit 0 of the first byte clear means four bytes, set means 0x01 and eight bytes.</summary>
    public long ReadTaggedInt64()
    {
        if ((PeekByte() & 1) == 0)
            return ReadInt32() >> 1;
        _position++;
        return ReadInt64();
    }

    public ulong ReadTaggedUInt64()
    {
        if ((PeekByte() & 1) == 0)
            return (uint)ReadInt32() >> 1;
        _position++;
        return (ulong)ReadInt64();
    }

    public ulong ReadVarUInt36Small() => ReadVarUInt64();

    /// <summary>A string in any of the three encodings: LATIN1 (0), UTF-16 little-endian (1) or UTF-8 (2).</summary>
    public string ReadString()
    {
        ulong header = ReadVarUInt36Small();
        int encoding = (int)(header & 0x03);
        ulong length = header >> 2;
        if (length > (ulong)Remaining)
            throw Malformed($"a string claims {length} bytes but only {Remaining} remain");
        ReadOnlySpan<byte> bytes = ReadSpan((int)length);
        return encoding switch
        {
            ForyWire.StringLatin1 => Encoding.Latin1.GetString(bytes),
            ForyWire.StringUtf16 when (bytes.Length & 1) == 0 => Encoding.Unicode.GetString(bytes),
            ForyWire.StringUtf16 => throw Malformed("a UTF-16 string has an odd number of bytes"),
            ForyWire.StringUtf8 => Encoding.UTF8.GetString(bytes),
            _ => throw Malformed("a string uses the reserved encoding 3")
        };
    }

    /// <summary>The next <paramref name="count"/> bytes, without copying.</summary>
    public ReadOnlySpan<byte> ReadSpan(int count)
    {
        if (count < 0)
            throw Malformed("a negative length");
        Need(count);
        ReadOnlySpan<byte> span = _data.Slice(_position, count);
        _position += count;
        return span;
    }

    /// <summary>
    /// A primitive array or BINARY payload: the byte count as varuint32, then the elements little-endian. The
    /// count must be a whole number of elements and must fit in what remains, checked before allocating.
    /// </summary>
    public T[] ReadPrimitiveArray<T>() where T : unmanaged
    {
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        uint byteCount = ReadVarUInt32();
        if (byteCount > (uint)Remaining)
            throw Malformed($"an array claims {byteCount} bytes but only {Remaining} remain");
        if (byteCount % (uint)size != 0)
            throw Malformed($"an array of {size}-byte elements has {byteCount} bytes");
        ReadOnlySpan<byte> bytes = ReadSpan((int)byteCount);
        T[] result = new T[byteCount / (uint)size];
        if (BitConverter.IsLittleEndian || size == 1)
            bytes.CopyTo(MemoryMarshal.AsBytes(result.AsSpan()));
        else
            ForyEndian.ReverseCopy(MemoryMarshal.Cast<byte, T>(bytes), MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    /// <summary>Reads a primitive array's byte count and returns its bytes without copying.</summary>
    public ReadOnlySpan<byte> ReadPrimitiveArrayBytes(int elementSize)
    {
        uint byteCount = ReadVarUInt32();
        if (byteCount > (uint)Remaining)
            throw Malformed($"an array claims {byteCount} bytes but only {Remaining} remain");
        if (byteCount % (uint)elementSize != 0)
            throw Malformed($"an array of {elementSize}-byte elements has {byteCount} bytes");
        return ReadSpan((int)byteCount);
    }

    public readonly ForyFormatException Malformed(string what) =>
        new($"Malformed Fory XLang data at byte {_position}: {what}.");

    private readonly void Need(int count)
    {
        if (_data.Length - _position < count)
            throw new ForyFormatException(
                $"Truncated Fory XLang data: {count} more byte(s) needed at byte {_position}, {Remaining} left.");
    }
}
