namespace Froglet.Text;

public sealed class SourceText
{
    private readonly string _text;
    private readonly int[] _lineStarts;

    private SourceText(string text, string filePath)
    {
        _text = text;
        FilePath = filePath;
        _lineStarts = BuildLineStarts(text);
    }

    public int Length => _text.Length;

    public string FilePath { get; }

    /// <summary>Number of lines, counting a trailing newline as opening one more.</summary>
    public int LineCount => _lineStarts.Length;

    /// <summary>
    /// Absolute offset at which the given zero-based line starts.
    /// </summary>
    /// <remarks>
    /// Exposed so that consumers converting external line/column coordinates (the language
    /// server, for one) reuse this line splitting rather than reimplementing it — the
    /// CR/LF/CRLF handling is exactly where a second implementation would drift.
    /// </remarks>
    public int GetLineStart(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= _lineStarts.Length)
            throw new ArgumentOutOfRangeException(nameof(lineIndex));

        return _lineStarts[lineIndex];
    }

    /// <summary>Absolute offset just past the end of the given zero-based line, newline excluded.</summary>
    public int GetLineEnd(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= _lineStarts.Length)
            throw new ArgumentOutOfRangeException(nameof(lineIndex));

        int end = lineIndex + 1 < _lineStarts.Length ? _lineStarts[lineIndex + 1] : Length;

        if (end > _lineStarts[lineIndex] && end <= Length && end > 0 && _text[end - 1] == '\n')
            end--;
        if (end > _lineStarts[lineIndex] && end > 0 && _text[end - 1] == '\r')
            end--;

        return end;
    }

    public char this[int index] => _text[index];

    public static SourceText From(string text, string filePath = "<memory>")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return new SourceText(text, filePath);
    }

    public string GetText(TextSpan span)
    {
        if (span.Start < 0 || span.End > Length)
            throw new ArgumentOutOfRangeException(nameof(span));

        return _text.Substring(span.Start, span.Length);
    }

    public TextPosition GetPosition(int absolutePosition)
    {
        if (absolutePosition < 0 || absolutePosition > Length)
            throw new ArgumentOutOfRangeException(nameof(absolutePosition));

        int lineIndex = Array.BinarySearch(_lineStarts, absolutePosition);
        if (lineIndex < 0)
            lineIndex = ~lineIndex - 1;

        return new TextPosition(lineIndex + 1, absolutePosition - _lineStarts[lineIndex] + 1);
    }

    public override string ToString() => _text;

    private static int[] BuildLineStarts(string text)
    {
        List<int> starts = [0];

        for (int index = 0; index < text.Length; index++)
        {
            char current = text[index];
            if (current == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                index++;
                starts.Add(index + 1);
            }
            else if (current is '\r' or '\n')
            {
                starts.Add(index + 1);
            }
        }

        return starts.ToArray();
    }
}
