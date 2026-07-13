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
