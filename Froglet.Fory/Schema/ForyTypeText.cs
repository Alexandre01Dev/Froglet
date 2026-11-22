namespace Froglet.Fory.Schema;

/// <summary>
/// A parsed runtime type name, as the compiler writes it into type checks and into the hidden argument of a
/// reified native: <c>Name</c>, <c>Name&lt;A, B&gt;</c>, a trailing <c>?</c>, and records prefixed by their
/// nominal key (<c>\u001Frecord:source:id\u001EName</c>).
/// </summary>
internal sealed record ForyTypeText(string Name, string? RecordKey, IReadOnlyList<ForyTypeText> Arguments, bool Nullable)
{
    private const char KeyStart = '\u001F';
    private const char KeyEnd = '\u001E';

    public static ForyTypeText Parse(string text)
    {
        int position = 0;
        ForyTypeText type = ParseType(text, ref position);
        SkipSpaces(text, ref position);
        if (position != text.Length)
            throw new FormatException($"Unexpected '{text[position..]}' in type '{Display(text)}'.");
        return type;
    }

    /// <summary>The type without its trailing <c>?</c>.</summary>
    public ForyTypeText NonNullable => Nullable ? this with { Nullable = false } : this;

    /// <summary>The source-visible form, without record keys.</summary>
    public override string ToString()
    {
        string arguments = Arguments.Count == 0 ? string.Empty : $"<{string.Join(", ", Arguments)}>";
        return Name + arguments + (Nullable ? "?" : string.Empty);
    }

    /// <summary>A runtime type name with its record keys removed, for messages.</summary>
    public static string Display(string text)
    {
        System.Text.StringBuilder visible = new(text.Length);
        bool inKey = false;
        foreach (char c in text)
        {
            if (c == KeyStart)
                inKey = true;
            else if (c == KeyEnd)
                inKey = false;
            else if (!inKey)
                visible.Append(c);
        }
        return visible.ToString();
    }

    private static ForyTypeText ParseType(string text, ref int position)
    {
        SkipSpaces(text, ref position);
        string? key = null;
        if (position < text.Length && text[position] == KeyStart)
        {
            int end = text.IndexOf(KeyEnd, position);
            if (end < 0)
                throw new FormatException($"Unterminated record key in '{Display(text)}'.");
            key = text[position..end];
            position = end + 1;
        }

        int start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '_' or '.'))
            position++;
        if (position == start)
            throw new FormatException($"A type name is missing in '{Display(text)}'.");
        string name = text[start..position];

        List<ForyTypeText> arguments = [];
        SkipSpaces(text, ref position);
        if (position < text.Length && text[position] == '<')
        {
            position++;
            while (true)
            {
                arguments.Add(ParseType(text, ref position));
                SkipSpaces(text, ref position);
                if (position < text.Length && text[position] == ',')
                {
                    position++;
                    continue;
                }
                if (position < text.Length && text[position] == '>')
                {
                    position++;
                    break;
                }
                throw new FormatException($"Unbalanced type arguments in '{Display(text)}'.");
            }
        }

        SkipSpaces(text, ref position);
        bool nullable = false;
        if (position < text.Length && text[position] == '?')
        {
            nullable = true;
            position++;
        }
        return new ForyTypeText(name, key, arguments, nullable);
    }

    private static void SkipSpaces(string text, ref int position)
    {
        while (position < text.Length && text[position] == ' ')
            position++;
    }
}
