using System.Text;
using Froglet.Fory.Schema;
using Froglet.Fory.Xlang;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The XLang primitive encodings against the specification (Apache Fory 1.7, "Xlang Serialization Spec"). The
/// specification gives no complete serialized message, so the golden vectors here are its own numbers: the
/// varint size table, the ZigZag table, the TAGGED_INT64 ranges, the string header, the flag bytes, the Duration
/// example, the user type id example, and the meta string rules — each vector names the rule it comes from.
/// </summary>
public sealed class ForyWireTests
{
    private static byte[] Write(Action<ForyWriter> write)
    {
        ForyWriter writer = new();
        write(writer);
        return writer.ToArray();
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    // "unsigned varint32": the size table, 1 byte up to 127, 2 up to 16383, 3 up to 2097151, 4 up to 268435455,
    // 5 above; seven bits per byte, low group first, 0x80 continues.
    [Theory]
    [InlineData(0u, "00")]
    [InlineData(1u, "01")]
    [InlineData(127u, "7F")]
    [InlineData(128u, "8001")]
    [InlineData(300u, "AC02")]
    [InlineData(16383u, "FF7F")]
    [InlineData(16384u, "808001")]
    [InlineData(2097151u, "FFFF7F")]
    [InlineData(2097152u, "80808001")]
    [InlineData(268435455u, "FFFFFF7F")]
    [InlineData(268435456u, "8080808001")]
    [InlineData(4294967295u, "FFFFFFFF0F")]
    public void VarUInt32_FollowsTheSizeTable(uint value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteVarUInt32(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadVarUInt32());
        Assert.True(reader.AtEnd);
    }

    // "signed varint32": ZigZag, 0 -> 0, -1 -> 1, 1 -> 2, -2 -> 3, 2 -> 4.
    [Theory]
    [InlineData(0, "00")]
    [InlineData(-1, "01")]
    [InlineData(1, "02")]
    [InlineData(-2, "03")]
    [InlineData(2, "04")]
    [InlineData(int.MaxValue, "FEFFFFFF0F")]
    [InlineData(int.MinValue, "FFFFFFFF0F")]
    public void VarInt32_IsZigZag(int value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteVarInt32(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadVarInt32());
    }

    // "unsigned varint64 (PVL)": 1 to 9 bytes; 2^56 and above take the ninth byte, which carries 8 bits.
    [Theory]
    [InlineData(0ul, "00")]
    [InlineData(127ul, "7F")]
    [InlineData(128ul, "8001")]
    [InlineData((1ul << 56) - 1, "FFFFFFFFFFFFFF7F")]
    [InlineData(1ul << 56, "808080808080808001")]
    [InlineData(ulong.MaxValue, "FFFFFFFFFFFFFFFFFF")]
    public void VarUInt64_NeverTakesMoreThanNineBytes(ulong value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteVarUInt64(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadVarUInt64());
        Assert.True(reader.AtEnd);
    }

    [Theory]
    [InlineData(0L, "00")]
    [InlineData(-1L, "01")]
    [InlineData(1L, "02")]
    [InlineData(long.MinValue, "FFFFFFFFFFFFFFFFFF")]
    [InlineData(long.MaxValue, "FEFFFFFFFFFFFFFFFF")]
    public void VarInt64_IsZigZagOverPvl(long value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteVarInt64(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadVarInt64());
    }

    // "TAGGED_INT64": four bytes of value << 1 in [-2^30, 2^30 - 1], else 0x01 and eight bytes.
    [Theory]
    [InlineData(0L, "00000000")]
    [InlineData(1L, "02000000")]
    [InlineData(-1L, "FEFFFFFF")]
    [InlineData((1L << 30) - 1, "FEFFFF7F")]
    [InlineData(-(1L << 30), "00000080")]
    [InlineData(1L << 30, "010000004000000000")]
    [InlineData(-(1L << 30) - 1, "01FFFFFFBFFFFFFFFF")]
    public void TaggedInt64_HasAFourAndANineByteForm(long value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteTaggedInt64(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadTaggedInt64());
        Assert.True(reader.AtEnd);
    }

    // "TAGGED_UINT64": four bytes in [0, 2^31 - 1], else 0x01 and eight bytes.
    [Theory]
    [InlineData(0ul, "00000000")]
    [InlineData((ulong)int.MaxValue, "FEFFFFFF")]
    [InlineData((ulong)int.MaxValue + 1, "010000008000000000")]
    public void TaggedUInt64_HasAFourAndANineByteForm(ulong value, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteTaggedUInt64(value));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(value, reader.ReadTaggedUInt64());
    }

    // "string": varuint36_small((byteLength << 2) | encoding), LATIN1 = 0, UTF16 = 1, UTF8 = 2; empty is header 0.
    [Theory]
    [InlineData("", "00")]
    [InlineData("abc", "0E616263")]
    [InlineData("é", "0AC3A9")]
    [InlineData("🐸", "12F09F90B8")]
    public void String_IsWrittenAsUtf8WithItsHeader(string text, string hex)
    {
        byte[] bytes = Write(writer => writer.WriteString(text));
        Assert.Equal(hex, Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal(text, reader.ReadString());
    }

    [Fact]
    public void String_LongerThan31Bytes_HasATwoByteHeader()
    {
        string text = new('x', 40);
        byte[] bytes = Write(writer => writer.WriteString(text));
        Assert.Equal("A201", Hex(bytes[..2])); // (40 << 2) | 2 = 162: low seven bits 0x22 | 0x80, then 1
        Assert.Equal(42, bytes.Length);
    }

    [Theory]
    [InlineData("0C616263", "abc")] // LATIN1: (3 << 2) | 0
    [InlineData("04E9", "é")] // LATIN1 0xE9
    [InlineData("19610062006300", "abc")] // UTF16: (6 << 2) | 1, little-endian code units
    [InlineData("0E616263", "abc")] // UTF8
    public void String_ReadsEveryEncoding(string hex, string text)
    {
        ForyReader reader = new(Convert.FromHexString(hex));
        Assert.Equal(text, reader.ReadString());
        Assert.True(reader.AtEnd);
    }

    [Fact]
    public void Flags_AndHeaders_AreTheSpecificationsBytes()
    {
        // "Reference flags": NULL -3, REF -2, NOT_NULL_VALUE -1, REF_VALUE 0.
        Assert.Equal(unchecked((byte)(sbyte)-3), ForyWire.NullFlag);
        Assert.Equal(unchecked((byte)(sbyte)-2), ForyWire.RefFlag);
        Assert.Equal(unchecked((byte)(sbyte)-1), ForyWire.NotNullValueFlag);
        Assert.Equal(0, ForyWire.RefValueFlag);
        // "Fory header": bit 0 xlang.
        Assert.Equal(0x01, ForyWire.HeaderXlang);
        // "List elements header": 0x0C declared and same type; 0x0E with nulls; 0x08 same type only.
        Assert.Equal(0x0C, ForyWire.ElementsDeclaredType | ForyWire.ElementsSameType);
        Assert.Equal(0x0E, ForyWire.ElementsDeclaredType | ForyWire.ElementsSameType | ForyWire.ElementsHasNull);
        // "Map KV header": 0x24 both sides declared; 0x34 value may be null.
        Assert.Equal(0x24, ForyWire.KeyDeclaredType | ForyWire.ValueDeclaredType);
        Assert.Equal(0x34, ForyWire.KeyDeclaredType | ForyWire.ValueDeclaredType | ForyWire.ValueHasNull);
    }

    [Fact]
    public void TypeIds_MatchTheSpecificationsTable()
    {
        Assert.Equal(1, (int)ForyTypeId.Bool);
        Assert.Equal(5, (int)ForyTypeId.VarInt32);
        Assert.Equal(7, (int)ForyTypeId.VarInt64);
        Assert.Equal(21, (int)ForyTypeId.String);
        Assert.Equal(22, (int)ForyTypeId.List);
        Assert.Equal(24, (int)ForyTypeId.Map);
        Assert.Equal(27, (int)ForyTypeId.Struct);
        Assert.Equal(29, (int)ForyTypeId.NamedStruct);
        Assert.Equal(35, (int)ForyTypeId.NamedUnion);
        Assert.Equal(37, (int)ForyTypeId.Duration);
        Assert.Equal(41, (int)ForyTypeId.Binary);
        Assert.Equal(47, (int)ForyTypeId.Int64Array);
        Assert.Equal(56, (int)ForyTypeId.Float64Array);
    }

    // "Duration": -0.5 s is seconds = -1, nanoseconds = 500 000 000.
    [Fact]
    public void Duration_NormalizesNanosecondsAsTheSpecificationsExample()
    {
        Assert.Equal((-1L, 500_000_000), ForyDuration.Split(-0.5));
        Assert.Equal((0L, 0), ForyDuration.Split(0));
        Assert.Equal((1L, 250_000_000), ForyDuration.Split(1.25));
    }

    [Fact]
    public void PrimitiveArray_IsAByteCountThenLittleEndianElements()
    {
        byte[] bytes = Write(writer => writer.WritePrimitiveArray<double>([1.5, -2.0]));
        Assert.Equal("10" + "000000000000F83F" + "00000000000000C0", Hex(bytes));
        ForyReader reader = new(bytes);
        Assert.Equal([1.5, -2.0], reader.ReadPrimitiveArray<double>());
    }

    // MurmurHash3 x64_128, the published reference values (seed 0).
    [Theory]
    [InlineData("", 0x0000000000000000ul, 0x0000000000000000ul)]
    [InlineData("hello", 0xcbd8a7b341bd9b02ul, 0x5b1e906a48ae1d19ul)]
    [InlineData("The quick brown fox jumps over the lazy dog", 0xe34bbc7bbc071b6cul, 0x7a433ca9c49a9347ul)]
    public void MurmurHash3_MatchesTheReferenceVectors(string text, ulong h1, ulong h2)
    {
        Assert.Equal((h1, h2), MurmurHash3.Hash128(Encoding.UTF8.GetBytes(text), 0));
    }

    [Fact]
    public void MurmurHash3_CoversEveryTailLength()
    {
        // Each tail length takes a different branch; the hashes must all differ and be stable.
        HashSet<(ulong, ulong)> seen = [];
        byte[] data = Enumerable.Range(0, 40).Select(index => (byte)(index * 7 + 3)).ToArray();
        for (int length = 0; length <= data.Length; length++)
            Assert.True(seen.Add(MurmurHash3.Hash128(data.AsSpan(0, length), ForyWire.HashSeed)));
    }

    // "Meta string" selection: LOWER_SPECIAL, FIRST_TO_LOWER_SPECIAL, ALL_TO_LOWER_SPECIAL when no longer than
    // LOWER_UPPER_DIGIT_SPECIAL, then LOWER_UPPER_DIGIT_SPECIAL, else UTF-8.
    [Theory]
    [InlineData("point", ForyMetaStringEncoding.LowerSpecial)]
    [InlineData("a.b_c$d|e", ForyMetaStringEncoding.LowerSpecial)]
    [InlineData("Point", ForyMetaStringEncoding.FirstToLowerSpecial)]
    [InlineData("MyType", ForyMetaStringEncoding.LowerUpperDigitSpecial)]
    [InlineData("ConnectionState", ForyMetaStringEncoding.AllToLowerSpecial)]
    [InlineData("Vec3", ForyMetaStringEncoding.LowerUpperDigitSpecial)]
    [InlineData("a-b", ForyMetaStringEncoding.Utf8)]
    [InlineData("", ForyMetaStringEncoding.Utf8)]
    public void MetaString_SelectsTheEncodingBySpecificationRule(string text, ForyMetaStringEncoding expected)
    {
        Assert.Equal(expected, ForyMetaStrings.ChooseEncoding(text, ForyMetaStrings.TypeNameSpecials));
    }

    // The specification's example: ALL_TO_LOWER_SPECIAL writes "MyType" as LOWER_SPECIAL "|my|type".
    [Fact]
    public void MetaString_AllToLowerSpecial_IsLowerSpecialOfTheEscapedText()
    {
        byte[] allToLower = ForyMetaStrings.Encode("MyType", ForyMetaStringEncoding.AllToLowerSpecial,
            ForyMetaStrings.TypeNameSpecials);
        byte[] lowerSpecial = ForyMetaStrings.Encode("|my|type", ForyMetaStringEncoding.LowerSpecial,
            ForyMetaStrings.TypeNameSpecials);
        Assert.Equal(lowerSpecial, allToLower);
        Assert.Equal("|my|type", ForyMetaStrings.Decode(allToLower, ForyMetaStringEncoding.LowerSpecial,
            ForyMetaStrings.TypeNameSpecials));
        Assert.Equal("MyType", ForyMetaStrings.Decode(allToLower, ForyMetaStringEncoding.AllToLowerSpecial,
            ForyMetaStrings.TypeNameSpecials));
    }

    // LOWER_SPECIAL packs 5-bit codes most significant bit first after one flag bit; "ab" leaves room for a
    // spurious third character, so the flag (bit 7 of byte 0) tells the reader to drop it.
    [Fact]
    public void MetaString_LowerSpecial_PacksFiveBitCodesAfterTheStripFlag()
    {
        byte[] bytes = ForyMetaStrings.Encode("ab", ForyMetaStringEncoding.LowerSpecial, ForyMetaStrings.TypeNameSpecials);
        // 1 | 00000 (a) | 00001 (b) | 00000 padding -> 1000 0000 | 0010 0000
        Assert.Equal("8020", Hex(bytes));
        byte[] point = ForyMetaStrings.Encode("Point", ForyMetaStringEncoding.FirstToLowerSpecial,
            ForyMetaStrings.TypeNameSpecials);
        // 1 | p 01111 | o 01110 | i 01000 | n 01101 | t 10011 | 000000
        Assert.Equal("BDC86CC0", Hex(point));
    }

    [Theory]
    [InlineData(ForyMetaStringEncoding.LowerSpecial, "abcdefghijklmnopqrstuvwxyz._$|")]
    [InlineData(ForyMetaStringEncoding.LowerUpperDigitSpecial, "abcxyzABCXYZ0189$_")]
    [InlineData(ForyMetaStringEncoding.FirstToLowerSpecial, "abcxyz_")]
    [InlineData(ForyMetaStringEncoding.AllToLowerSpecial, "abcXYZ_")]
    [InlineData(ForyMetaStringEncoding.Utf8, "any text, é and 🐸")]
    public void MetaString_RoundTripsEveryLength(ForyMetaStringEncoding encoding, string alphabet)
    {
        Random random = new(4711);
        for (int length = 1; length <= 48; length++)
        {
            for (int sample = 0; sample < 8; sample++)
            {
                StringBuilder text = new(length);
                if (encoding == ForyMetaStringEncoding.FirstToLowerSpecial)
                    text.Append((char)('A' + random.Next(26)));
                while (text.Length < length)
                {
                    char c = alphabet[random.Next(alphabet.Length)];
                    if (char.IsSurrogate(c))
                        continue;
                    text.Append(c);
                }
                string value = text.ToString();
                byte[] bytes = ForyMetaStrings.Encode(value, encoding, ForyMetaStrings.TypeNameSpecials);
                Assert.Equal(value, ForyMetaStrings.Decode(bytes, encoding, ForyMetaStrings.TypeNameSpecials));
                if (encoding is ForyMetaStringEncoding.LowerSpecial or ForyMetaStringEncoding.FirstToLowerSpecial)
                    Assert.Equal((length * 5 + 1 + 7) / 8, bytes.Length);
            }
        }
    }

    [Fact]
    public void FieldNames_BecomeSnakeCaseIdentifiers()
    {
        Assert.Equal("size_cm", ForyStruct.ToSnakeCase("sizeCm"));
        Assert.Equal("x", ForyStruct.ToSnakeCase("x"));
        Assert.Equal("http_code", ForyStruct.ToSnakeCase("HTTPCode"));
        Assert.Equal("user_id", ForyStruct.ToSnakeCase("userID"));
        Assert.Equal("vec3_list", ForyStruct.ToSnakeCase("vec3List"));
        Assert.Equal("already_snake", ForyStruct.ToSnakeCase("already_snake"));
    }
}
