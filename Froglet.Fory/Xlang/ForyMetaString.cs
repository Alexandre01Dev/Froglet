using System.Text;

namespace Froglet.Fory.Xlang;

/// <summary>The five meta string encodings of the specification ("Meta String").</summary>
public enum ForyMetaStringEncoding : byte
{
    Utf8 = 0,
    LowerSpecial = 1,
    LowerUpperDigitSpecial = 2,
    FirstToLowerSpecial = 3,
    AllToLowerSpecial = 4
}

/// <summary>An encoded meta string: what goes on the wire for a namespace, a type name or a field name.</summary>
public sealed record ForyMetaString(string Text, ForyMetaStringEncoding Encoding, byte[] Bytes);

/// <summary>
/// Meta strings: namespaces and type names packed in 5 or 6 bits per character.
/// </summary>
/// <remarks>
/// <para>
/// The packing is the specification's: character codes are written most significant bit first, starting at
/// bit 1 of the first byte; bit 7 of the first byte (the very first bit) says whether the decoder must drop
/// one trailing character, which happens when the padding of the last byte is wide enough to hold a whole
/// character of zeros. The byte count is <c>ceil((n * bits + 1) / 8)</c>.
/// </para>
/// <para>
/// LOWER_SPECIAL codes are a–z = 0–25, <c>.</c> = 26, <c>_</c> = 27, <c>$</c> = 28, <c>|</c> = 29.
/// LOWER_UPPER_DIGIT_SPECIAL codes are a–z = 0–25, A–Z = 26–51, 0–9 = 52–61, and two context characters at 62
/// and 63: <c>.</c> and <c>_</c> for a namespace, <c>$</c> and <c>_</c> for a type name.
/// </para>
/// </remarks>
public static class ForyMetaStrings
{
    /// <summary>The context characters of LOWER_UPPER_DIGIT_SPECIAL for namespaces.</summary>
    public static readonly (char First, char Second) NamespaceSpecials = ('.', '_');

    /// <summary>The context characters of LOWER_UPPER_DIGIT_SPECIAL for type names.</summary>
    public static readonly (char First, char Second) TypeNameSpecials = ('$', '_');

    /// <summary>Chooses an encoding by the specification's selection rule and encodes <paramref name="text"/>.</summary>
    public static ForyMetaString Encode(string text, (char First, char Second) specials)
    {
        ForyMetaStringEncoding encoding = ChooseEncoding(text, specials);
        return new ForyMetaString(text, encoding, Encode(text, encoding, specials));
    }

    /// <summary>
    /// The selection rule: LOWER_SPECIAL when every character is in its set; FIRST_TO_LOWER_SPECIAL when only
    /// the first is an uppercase letter and the rest fit LOWER_SPECIAL; for letters, digits and the two context
    /// characters, ALL_TO_LOWER_SPECIAL when it is no longer than LOWER_UPPER_DIGIT_SPECIAL and there are no
    /// digits, else LOWER_UPPER_DIGIT_SPECIAL; UTF-8 for everything else.
    /// </summary>
    public static ForyMetaStringEncoding ChooseEncoding(string text, (char First, char Second) specials)
    {
        if (text.Length == 0)
            return ForyMetaStringEncoding.Utf8;
        bool lowerSpecial = true;
        bool luds = true;
        int upper = 0;
        int digits = 0;
        foreach (char c in text)
        {
            if (LowerSpecialCode(c) < 0)
                lowerSpecial = false;
            if (c is >= 'A' and <= 'Z')
                upper++;
            else if (c is >= '0' and <= '9')
                digits++;
            else if (c is not (>= 'a' and <= 'z') && c != specials.First && c != specials.Second)
                luds = false;
        }

        if (lowerSpecial)
            return ForyMetaStringEncoding.LowerSpecial;
        if (!luds)
            return ForyMetaStringEncoding.Utf8;
        if (digits == 0 && FitsLowerSpecialAfterLowering(text))
        {
            if (upper == 1 && char.IsUpper(text[0]))
                return ForyMetaStringEncoding.FirstToLowerSpecial;
            if ((text.Length + upper) * 5 <= text.Length * 6)
                return ForyMetaStringEncoding.AllToLowerSpecial;
        }
        return ForyMetaStringEncoding.LowerUpperDigitSpecial;
    }

    public static byte[] Encode(string text, ForyMetaStringEncoding encoding, (char First, char Second) specials)
    {
        switch (encoding)
        {
        case ForyMetaStringEncoding.Utf8:
            return System.Text.Encoding.UTF8.GetBytes(text);
        case ForyMetaStringEncoding.LowerSpecial:
            return Pack(text, 5, c => LowerSpecialCode(c));
        case ForyMetaStringEncoding.FirstToLowerSpecial:
            return Pack(text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..], 5,
                c => LowerSpecialCode(c));
        case ForyMetaStringEncoding.AllToLowerSpecial:
        {
            StringBuilder escaped = new(text.Length + 4);
            foreach (char c in text)
            {
                if (c is >= 'A' and <= 'Z')
                    escaped.Append('|').Append(char.ToLowerInvariant(c));
                else
                    escaped.Append(c);
            }
            return Pack(escaped.ToString(), 5, c => LowerSpecialCode(c));
        }
        case ForyMetaStringEncoding.LowerUpperDigitSpecial:
            return Pack(text, 6, c => LudsCode(c, specials));
        default:
            throw new ArgumentOutOfRangeException(nameof(encoding));
        }
    }

    public static string Decode(ReadOnlySpan<byte> bytes, ForyMetaStringEncoding encoding,
        (char First, char Second) specials)
    {
        switch (encoding)
        {
        case ForyMetaStringEncoding.Utf8:
            return System.Text.Encoding.UTF8.GetString(bytes);
        case ForyMetaStringEncoding.LowerSpecial:
            return Unpack(bytes, 5, LowerSpecialChar);
        case ForyMetaStringEncoding.FirstToLowerSpecial:
        {
            string lowered = Unpack(bytes, 5, LowerSpecialChar);
            return lowered.Length == 0 ? lowered : char.ToUpperInvariant(lowered[0]) + lowered[1..];
        }
        case ForyMetaStringEncoding.AllToLowerSpecial:
        {
            string escaped = Unpack(bytes, 5, LowerSpecialChar);
            StringBuilder text = new(escaped.Length);
            for (int index = 0; index < escaped.Length; index++)
            {
                if (escaped[index] == '|' && index + 1 < escaped.Length)
                    text.Append(char.ToUpperInvariant(escaped[++index]));
                else
                    text.Append(escaped[index]);
            }
            return text.ToString();
        }
        case ForyMetaStringEncoding.LowerUpperDigitSpecial:
            return Unpack(bytes, 6, code => LudsChar(code, specials));
        default:
            throw new ForyFormatException($"Unknown meta string encoding {(int)encoding}.");
        }
    }

    /// <summary>
    /// The 64-bit identity of a meta string longer than <see cref="ForyWire.SmallMetaStringThreshold"/> bytes:
    /// lane 0 of MurmurHash3 x64_128 (seed 47) over its bytes, made non-negative, never zero, with the encoding
    /// in its low byte — which is how a reader learns the encoding of a long meta string.
    /// </summary>
    public static long LongStringHash(ReadOnlySpan<byte> bytes, ForyMetaStringEncoding encoding)
    {
        long hash = (long)MurmurHash3.Hash128(bytes, ForyWire.HashSeed).H1;
        if (hash != long.MinValue)
            hash = Math.Abs(hash);
        if (hash == 0)
            hash += 256;
        return (long)((ulong)hash & 0xffffffffffffff00UL) | (byte)encoding;
    }

    private static bool FitsLowerSpecialAfterLowering(string text)
    {
        foreach (char c in text)
        {
            if (LowerSpecialCode(char.ToLowerInvariant(c)) < 0 || c == '|')
                return false;
        }
        return true;
    }

    private static int LowerSpecialCode(char c) => c switch
    {
        >= 'a' and <= 'z' => c - 'a',
        '.' => 26,
        '_' => 27,
        '$' => 28,
        '|' => 29,
        _ => -1
    };

    private static char LowerSpecialChar(int code) => code switch
    {
        < 26 => (char)('a' + code),
        26 => '.',
        27 => '_',
        28 => '$',
        29 => '|',
        _ => throw new ForyFormatException($"A LOWER_SPECIAL meta string holds the unused code {code}.")
    };

    private static int LudsCode(char c, (char First, char Second) specials)
    {
        if (c is >= 'a' and <= 'z')
            return c - 'a';
        if (c is >= 'A' and <= 'Z')
            return 26 + (c - 'A');
        if (c is >= '0' and <= '9')
            return 52 + (c - '0');
        if (c == specials.First)
            return 62;
        if (c == specials.Second)
            return 63;
        return -1;
    }

    private static char LudsChar(int code, (char First, char Second) specials) => code switch
    {
        < 26 => (char)('a' + code),
        < 52 => (char)('A' + code - 26),
        < 62 => (char)('0' + code - 52),
        62 => specials.First,
        _ => specials.Second
    };

    private static byte[] Pack(string text, int bitsPerChar, Func<char, int> code)
    {
        int totalBits = text.Length * bitsPerChar + 1;
        byte[] bytes = new byte[(totalBits + 7) / 8];
        int bit = 1;
        foreach (char c in text)
        {
            int value = code(c);
            if (value < 0)
                throw new ArgumentException($"'{c}' cannot be written in this meta string encoding.", nameof(text));
            for (int index = bitsPerChar - 1; index >= 0; index--, bit++)
            {
                if ((value & (1 << index)) != 0)
                    bytes[bit / 8] |= (byte)(0x80 >> (bit % 8));
            }
        }
        if (bytes.Length * 8 >= totalBits + bitsPerChar)
            bytes[0] |= 0x80;
        return bytes;
    }

    private static string Unpack(ReadOnlySpan<byte> bytes, int bitsPerChar, Func<int, char> character)
    {
        if (bytes.Length == 0)
            return string.Empty;
        int count = (bytes.Length * 8 - 1) / bitsPerChar;
        if ((bytes[0] & 0x80) != 0)
            count--;
        StringBuilder text = new(Math.Max(0, count));
        int bit = 1;
        for (int c = 0; c < count; c++)
        {
            int value = 0;
            for (int index = 0; index < bitsPerChar; index++, bit++)
                value = (value << 1) | ((bytes[bit / 8] >> (7 - bit % 8)) & 1);
            text.Append(character(value));
        }
        return text.ToString();
    }
}
