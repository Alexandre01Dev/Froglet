using Froglet.Text;

namespace Froglet.LanguageServer.Documents;

/// <summary>
/// Converts between LSP positions (zero-based line and character) and the absolute offsets
/// the Froglet front-end uses.
/// </summary>
/// <remarks>
/// <para>
/// This is the single most bug-prone conversion in a language server, so it is isolated here
/// and tested on its own. Three separate counting systems meet:
/// </para>
/// <list type="bullet">
/// <item>Froglet offsets are indices into a C# string, i.e. <b>UTF-16 code units</b>.</item>
/// <item>LSP characters are UTF-16 code units by default, but may be UTF-8 bytes or code
/// points when the client negotiates it.</item>
/// <item>The file on disk is UTF-8 bytes, which matches none of the above.</item>
/// </list>
/// <para>
/// French accents and emoji make every disagreement visible immediately: <c>é</c> is one
/// UTF-16 unit but two UTF-8 bytes, and <c>🐸</c> is two UTF-16 units, four UTF-8 bytes, and
/// one code point.
/// </para>
/// </remarks>
public sealed class TextCoordinates
{
    private readonly SourceText _text;

    public TextCoordinates(SourceText text, PositionEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        Encoding = encoding;
    }

    /// <summary>The encoding negotiated with the client.</summary>
    public PositionEncoding Encoding { get; }

    /// <summary>
    /// Converts an LSP position to an absolute offset.
    /// </summary>
    /// <remarks>
    /// Out-of-range input is clamped rather than rejected: an editor legitimately sends a
    /// position from a buffer state slightly ahead of the one the server holds, and refusing
    /// it would turn a harmless race into a visible error.
    /// </remarks>
    public int ToOffset(int line, int character)
    {
        if (line < 0)
            return 0;
        if (line >= _text.LineCount)
            return _text.Length;

        int lineStart = _text.GetLineStart(line);
        int lineEnd = _text.GetLineEnd(line);

        if (character <= 0)
            return lineStart;

        if (Encoding == PositionEncoding.Utf16)
        {
            int offset = Math.Min(lineStart + character, lineEnd);
            // Never land between the two halves of a surrogate pair: snap back to its start,
            // which is the only offset the front-end can make sense of.
            if (offset > lineStart && offset < _text.Length
                && char.IsLowSurrogate(_text[offset]) && char.IsHighSurrogate(_text[offset - 1]))
            {
                offset--;
            }

            return offset;
        }

        int counted = 0;
        int index = lineStart;
        while (index < lineEnd)
        {
            int width = UnitWidthAt(index, lineEnd, out int step);
            if (counted + width > character)
                break;

            counted += width;
            index += step;

            if (counted == character)
                break;
        }

        return index;
    }

    /// <summary>Converts an absolute offset to an LSP position.</summary>
    /// <remarks>
    /// The result is always a position a client can address. Two kinds of offset are not
    /// addressable and are moved to the nearest one that is: an offset between the CR and the
    /// LF of a CRLF terminator reports the end of the line, and an offset on the second half
    /// of a surrogate pair reports the start of the pair. Without this, converting twice would
    /// keep drifting.
    /// </remarks>
    public (int Line, int Character) ToPosition(int offset)
    {
        int clamped = Math.Clamp(offset, 0, _text.Length);

        if (clamped > 0 && clamped < _text.Length
            && char.IsLowSurrogate(_text[clamped]) && char.IsHighSurrogate(_text[clamped - 1]))
        {
            clamped--;
        }

        TextPosition position = _text.GetPosition(clamped);
        int line = position.Line - 1;
        int lineStart = _text.GetLineStart(line);
        int lineEnd = _text.GetLineEnd(line);

        return (line, Measure(lineStart, Math.Min(clamped, Math.Max(lineStart, lineEnd))));
    }

    /// <summary>Converts a Froglet span to an LSP range.</summary>
    public ((int Line, int Character) Start, (int Line, int Character) End) ToRange(TextSpan span) =>
        (ToPosition(span.Start), ToPosition(span.End));

    /// <summary>Counts, in the active encoding, the units between two absolute offsets.</summary>
    private int Measure(int start, int end)
    {
        if (Encoding == PositionEncoding.Utf16)
            return end - start;

        int count = 0;
        int index = start;
        while (index < end)
        {
            count += UnitWidthAt(index, end, out int step);
            index += step;
        }

        return count;
    }

    /// <summary>
    /// Width, in the active encoding, of the code point starting at <paramref name="index"/>,
    /// reporting through <paramref name="step"/> how many UTF-16 units it occupies.
    /// </summary>
    private int UnitWidthAt(int index, int limit, out int step)
    {
        char current = _text[index];

        if (char.IsHighSurrogate(current) && index + 1 < limit && char.IsLowSurrogate(_text[index + 1]))
        {
            step = 2;
            return Encoding == PositionEncoding.Utf8 ? 4 : 1;
        }

        step = 1;
        if (Encoding != PositionEncoding.Utf8)
            return 1;

        // A lone surrogate is invalid UTF-16; UTF-8 encoders emit a 3-byte replacement
        // character for it, so 3 is the width that keeps the two sides in agreement.
        return current < 0x80 ? 1 : current < 0x800 ? 2 : 3;
    }
}
