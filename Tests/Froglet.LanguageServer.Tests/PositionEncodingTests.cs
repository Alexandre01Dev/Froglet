using Froglet.LanguageServer.Documents;
using Froglet.Text;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Increment 2, first half: the position arithmetic, in isolation.
/// </summary>
/// <remarks>
/// The prompt names this as the test that saves hours later, and it is written against text
/// that makes every counting mistake visible: <c>é</c> costs one UTF-16 unit but two UTF-8
/// bytes, and <c>🐸</c> costs two UTF-16 units, four UTF-8 bytes, and one code point.
/// </remarks>
public sealed class PositionEncodingTests
{
    private const string Heroes = "« héros 🐸 »";

    private static TextCoordinates Coordinates(string text, PositionEncoding encoding) =>
        new(SourceText.From(text, "<memory>"), encoding);

    [Fact]
    public void Utf16_counts_the_frog_as_two_characters()
    {
        // « =1, space=1, h é r o s =5, space=1  →  the frog starts at UTF-16 character 8.
        TextCoordinates coordinates = Coordinates(Heroes, PositionEncoding.Utf16);

        int offset = coordinates.ToOffset(0, 8);

        Assert.Equal("🐸", char.ConvertFromUtf32(char.ConvertToUtf32(Heroes, offset)));
        Assert.Equal((0, 8), coordinates.ToPosition(offset));
        // And the character right after it is at 10, not 9.
        Assert.Equal(' ', Heroes[coordinates.ToOffset(0, 10)]);
    }

    [Fact]
    public void Utf8_counts_the_accents_and_the_frog_in_bytes()
    {
        // « = 2 bytes, space = 1, h = 1, é = 2, r o s = 3, space = 1  →  frog at byte 10.
        TextCoordinates coordinates = Coordinates(Heroes, PositionEncoding.Utf8);

        int offset = coordinates.ToOffset(0, 10);

        Assert.Equal("🐸", char.ConvertFromUtf32(char.ConvertToUtf32(Heroes, offset)));
        Assert.Equal((0, 10), coordinates.ToPosition(offset));
    }

    [Fact]
    public void Utf32_counts_the_frog_as_one_code_point()
    {
        // « =1, space=1, héros=5, space=1  →  frog at code point 8; the next space is at 9.
        TextCoordinates coordinates = Coordinates(Heroes, PositionEncoding.Utf32);

        Assert.Equal("🐸", char.ConvertFromUtf32(char.ConvertToUtf32(Heroes, coordinates.ToOffset(0, 8))));
        Assert.Equal(' ', Heroes[coordinates.ToOffset(0, 9)]);
    }

    [Theory]
    [InlineData(PositionEncoding.Utf16)]
    [InlineData(PositionEncoding.Utf8)]
    [InlineData(PositionEncoding.Utf32)]
    public void Every_offset_round_trips_through_the_position(PositionEncoding encoding)
    {
        const string text = "let héros = « 🐸 »\r\nprint(héros)\nfin 🐸🐸\n";
        TextCoordinates coordinates = Coordinates(text, encoding);

        for (int offset = 0; offset <= text.Length; offset++)
        {
            (int line, int character) = coordinates.ToPosition(offset);
            int back = coordinates.ToOffset(line, character);

            // Converting again must not drift further: whatever position an offset maps to,
            // that position is stable. This is the invariant that actually matters, because
            // every request converts in both directions repeatedly.
            (int line2, int character2) = coordinates.ToPosition(back);
            Assert.Equal((line, character), (line2, character2));
            Assert.Equal(back, coordinates.ToOffset(line2, character2));

            if (IsAddressable(text, offset))
                Assert.Equal(offset, back);
        }
    }

    /// <summary>
    /// Whether an offset names a spot an LSP position can point at.
    /// </summary>
    /// <remarks>
    /// Two kinds of offset cannot: the second half of a surrogate pair, and the gap between
    /// the CR and the LF of a CRLF terminator. Both are real offsets in a C# string and
    /// neither has a protocol position, so the round trip is allowed to move them — to the
    /// start of the pair and to the end of the line respectively.
    /// </remarks>
    private static bool IsAddressable(string text, int offset)
    {
        if (offset <= 0 || offset >= text.Length)
            return true;

        if (char.IsLowSurrogate(text[offset]) && char.IsHighSurrogate(text[offset - 1]))
            return false;

        return !(text[offset] == '\n' && text[offset - 1] == '\r');
    }

    [Fact]
    public void Line_starts_follow_crlf_lf_and_cr_alike()
    {
        const string text = "un\r\ndeux\ntrois\rquatre";
        TextCoordinates coordinates = Coordinates(text, PositionEncoding.Utf16);

        Assert.Equal(text.IndexOf("un", StringComparison.Ordinal), coordinates.ToOffset(0, 0));
        Assert.Equal(text.IndexOf("deux", StringComparison.Ordinal), coordinates.ToOffset(1, 0));
        Assert.Equal(text.IndexOf("trois", StringComparison.Ordinal), coordinates.ToOffset(2, 0));
        Assert.Equal(text.IndexOf("quatre", StringComparison.Ordinal), coordinates.ToOffset(3, 0));
    }

    [Fact]
    public void A_character_past_the_end_of_the_line_clamps_to_the_line_end()
    {
        const string text = "abc\ndef";
        TextCoordinates coordinates = Coordinates(text, PositionEncoding.Utf16);

        // Clamping to the line end, not to the newline and not into the next line: an editor
        // legitimately sends a stale position while the user keeps typing.
        Assert.Equal(3, coordinates.ToOffset(0, 999));
        Assert.Equal(text.Length, coordinates.ToOffset(1, 999));
    }

    [Fact]
    public void Positions_outside_the_document_clamp_instead_of_throwing()
    {
        const string text = "abc";
        TextCoordinates coordinates = Coordinates(text, PositionEncoding.Utf16);

        Assert.Equal(0, coordinates.ToOffset(-1, -1));
        Assert.Equal(text.Length, coordinates.ToOffset(99, 0));
        Assert.Equal((0, 0), coordinates.ToPosition(-5));
        Assert.Equal((0, 3), coordinates.ToPosition(500));
    }

    [Fact]
    public void A_position_landing_inside_a_surrogate_pair_snaps_to_its_start()
    {
        const string text = "a🐸b";
        TextCoordinates coordinates = Coordinates(text, PositionEncoding.Utf16);

        // Character 2 is the low half of the frog. The only offset the front-end can use is
        // the start of the pair.
        Assert.Equal(1, coordinates.ToOffset(0, 2));
    }

    [Fact]
    public void An_empty_document_has_exactly_one_position()
    {
        TextCoordinates coordinates = Coordinates(string.Empty, PositionEncoding.Utf16);

        Assert.Equal(0, coordinates.ToOffset(0, 0));
        Assert.Equal((0, 0), coordinates.ToPosition(0));
    }

    [Fact]
    public void Spans_convert_to_ranges()
    {
        const string text = "let héros = 1\nprint(héros)";
        TextCoordinates coordinates = Coordinates(text, PositionEncoding.Utf16);
        int start = text.IndexOf("héros", StringComparison.Ordinal);

        ((int Line, int Character) rangeStart, (int Line, int Character) rangeEnd) =
            coordinates.ToRange(new TextSpan(start, "héros".Length));

        Assert.Equal((0, 4), rangeStart);
        Assert.Equal((0, 9), rangeEnd);
    }

    [Fact]
    public void Negotiation_prefers_the_clients_first_supported_choice()
    {
        Assert.Equal(PositionEncoding.Utf16, PositionEncodingNames.Negotiate(null));
        Assert.Equal(PositionEncoding.Utf16, PositionEncodingNames.Negotiate([]));
        Assert.Equal(PositionEncoding.Utf8, PositionEncodingNames.Negotiate(["utf-8", "utf-16"]));
        Assert.Equal(PositionEncoding.Utf16, PositionEncodingNames.Negotiate(["utf-16", "utf-8"]));
        Assert.Equal(PositionEncoding.Utf16, PositionEncodingNames.Negotiate(["klingon"]));
    }
}
