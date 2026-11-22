using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Froglet.Fory.Xlang;

/// <summary>
/// A growable little-endian buffer that writes the primitive encodings of the XLang specification ("Value
/// Format"). It owns one array and doubles it, so a writer that is <see cref="Reset"/> and reused allocates
/// nothing once it has grown to its working size.
/// </summary>
public sealed class ForyWriter
{
    private byte[] _buffer;
    private int _position;

    public ForyWriter(int initialCapacity = 256)
    {
        _buffer = new byte[Math.Max(16, initialCapacity)];
    }

    /// <summary>The number of bytes written.</summary>
    public int Length => _position;

    /// <summary>The bytes written so far; valid until the next write.</summary>
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _position);

    /// <summary>Forgets what was written and keeps the storage.</summary>
    public void Reset() => _position = 0;

    /// <summary>A copy of the bytes written.</summary>
    public byte[] ToArray() => _buffer.AsSpan(0, _position).ToArray();

    /// <summary>Reserves <paramref name="count"/> bytes and returns them for the caller to fill.</summary>
    public Span<byte> Reserve(int count)
    {
        Ensure(count);
        Span<byte> span = _buffer.AsSpan(_position, count);
        _position += count;
        return span;
    }

    /// <summary>Overwrites one byte already written, at <paramref name="offset"/>.</summary>
    public void PatchByte(int offset, byte value) => _buffer[offset] = value;

    public void WriteByte(byte value)
    {
        Ensure(1);
        _buffer[_position++] = value;
    }

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteInt8(sbyte value) => WriteByte((byte)value);

    public void WriteInt16(short value)
    {
        Ensure(2);
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.AsSpan(_position), value);
        _position += 2;
    }

    public void WriteInt32(int value)
    {
        Ensure(4);
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_position), value);
        _position += 4;
    }

    public void WriteInt64(long value)
    {
        Ensure(8);
        BinaryPrimitives.WriteInt64LittleEndian(_buffer.AsSpan(_position), value);
        _position += 8;
    }

    public void WriteFloat32(float value)
    {
        Ensure(4);
        BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(_position), value);
        _position += 4;
    }

    public void WriteFloat64(double value)
    {
        Ensure(8);
        BinaryPrimitives.WriteDoubleLittleEndian(_buffer.AsSpan(_position), value);
        _position += 8;
    }

    /// <summary>Unsigned varint32: seven bits per byte, low group first, 0x80 continues (1 to 5 bytes).</summary>
    public void WriteVarUInt32(uint value)
    {
        Ensure(5);
        while (value >= 0x80)
        {
            _buffer[_position++] = (byte)(value | 0x80);
            value >>= 7;
        }
        _buffer[_position++] = (byte)value;
    }

    /// <summary>Signed varint32: ZigZag <c>(v &lt;&lt; 1) ^ (v &gt;&gt; 31)</c>, then <see cref="WriteVarUInt32"/>.</summary>
    public void WriteVarInt32(int value) => WriteVarUInt32((uint)((value << 1) ^ (value >> 31)));

    /// <summary>
    /// Unsigned varint64 in the specification's PVL form: up to eight 7-bit groups with continuation bits, and a
    /// ninth byte, when needed, that carries the last eight bits whole — so 1 to 9 bytes, never 10.
    /// </summary>
    public void WriteVarUInt64(ulong value)
    {
        Ensure(9);
        for (int group = 0; group < 8; group++)
        {
            if (value < 0x80)
            {
                _buffer[_position++] = (byte)value;
                return;
            }
            _buffer[_position++] = (byte)(value | 0x80);
            value >>= 7;
        }
        _buffer[_position++] = (byte)value;
    }

    /// <summary>Signed varint64: ZigZag over 64 bits, then <see cref="WriteVarUInt64"/>.</summary>
    public void WriteVarInt64(long value) => WriteVarUInt64((ulong)((value << 1) ^ (value >> 63)));

    /// <summary>
    /// TAGGED_INT64: four bytes holding <c>value &lt;&lt; 1</c> (bit 0 clear) when the value is in
    /// [-2^30, 2^30 - 1], otherwise the byte 0x01 followed by the eight-byte value (nine bytes).
    /// </summary>
    public void WriteTaggedInt64(long value)
    {
        if (value is >= -(1L << 30) and <= (1L << 30) - 1)
        {
            WriteInt32((int)value << 1);
            return;
        }
        WriteByte(0x01);
        WriteInt64(value);
    }

    /// <summary>TAGGED_UINT64: four bytes when the value is at most 2^31 - 1, else 0x01 and eight bytes.</summary>
    public void WriteTaggedUInt64(ulong value)
    {
        if (value <= int.MaxValue)
        {
            WriteInt32((int)((uint)value << 1));
            return;
        }
        WriteByte(0x01);
        WriteInt64((long)value);
    }

    /// <summary>varuint36_small: one byte below 0x80, otherwise a varuint64.</summary>
    public void WriteVarUInt36Small(ulong value)
    {
        if (value < 0x80)
        {
            WriteByte((byte)value);
            return;
        }
        WriteVarUInt64(value);
    }

    /// <summary>
    /// A string: header <c>(byteLength &lt;&lt; 2) | encoding</c> as varuint36_small, then the bytes. This writer
    /// always uses UTF-8 (encoding 2), as the Rust, Go and JavaScript implementations do; every reader must
    /// accept it. The UTF-8 bytes go straight into the buffer, without an intermediate array.
    /// </summary>
    public void WriteString(string value)
    {
        if (value.Length == 0)
        {
            WriteByte(0);
            return;
        }

        int byteLength = Encoding.UTF8.GetByteCount(value);
        WriteVarUInt36Small(((ulong)byteLength << 2) | ForyWire.StringUtf8);
        Ensure(byteLength);
        _position += Encoding.UTF8.GetBytes(value, _buffer.AsSpan(_position));
    }

    /// <summary>Copies raw bytes.</summary>
    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        Ensure(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_position));
        _position += bytes.Length;
    }

    /// <summary>
    /// A primitive array or BINARY payload: its size in bytes as a varuint32, then the elements little-endian,
    /// copied in bulk (on a little-endian machine one memory copy; otherwise element by element).
    /// </summary>
    public void WritePrimitiveArray<T>(ReadOnlySpan<T> elements) where T : unmanaged
    {
        int byteCount = checked(elements.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>());
        WriteVarUInt32((uint)byteCount);
        Ensure(byteCount);
        Span<byte> target = _buffer.AsSpan(_position, byteCount);
        if (BitConverter.IsLittleEndian || System.Runtime.CompilerServices.Unsafe.SizeOf<T>() == 1)
            MemoryMarshal.AsBytes(elements).CopyTo(target);
        else
            ForyEndian.ReverseCopy(elements, target);
        _position += byteCount;
    }

    private void Ensure(int count)
    {
        if (_buffer.Length - _position >= count)
            return;
        int required = checked(_position + count);
        int size = Math.Max(required, _buffer.Length * 2);
        Array.Resize(ref _buffer, size);
    }
}

/// <summary>Byte-order helpers for the rare big-endian host.</summary>
internal static class ForyEndian
{
    public static void ReverseCopy<T>(ReadOnlySpan<T> elements, Span<byte> target) where T : unmanaged
    {
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(elements);
        for (int element = 0; element < elements.Length; element++)
        {
            for (int index = 0; index < size; index++)
                target[element * size + index] = source[element * size + size - 1 - index];
        }
    }
}
