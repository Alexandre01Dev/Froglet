using System.Collections.Generic;

namespace Froglet.Generators;

internal enum FletTokenKind : byte
{
    Identifier,
    Symbol,
    NewLine,
    End
}

internal readonly struct FletToken
{
    public FletToken(FletTokenKind kind, string text)
    {
        Kind = kind;
        Text = text;
    }

    public FletTokenKind Kind { get; }

    public string Text { get; }
}

internal static class FletTokenizer
{
    public static IReadOnlyList<FletToken> Tokenize(string source)
    {
        List<FletToken> tokens = new();
        int position = 0;
        while (position < source.Length)
        {
            char current = source[position];
            if (current == '\r' || current == '\n')
            {
                if (current == '\r' && position + 1 < source.Length && source[position + 1] == '\n')
                    position++;
                position++;
                tokens.Add(new FletToken(FletTokenKind.NewLine, "\n"));
                continue;
            }
            if (char.IsWhiteSpace(current))
            {
                position++;
                continue;
            }
            if (current == '/' && Peek(source, position + 1) == '/')
            {
                position += 2;
                while (position < source.Length && source[position] != '\r' && source[position] != '\n')
                    position++;
                continue;
            }
            if (current == '/' && Peek(source, position + 1) == '*')
            {
                position += 2;
                while (position < source.Length &&
                       !(source[position] == '*' && Peek(source, position + 1) == '/'))
                {
                    position++;
                }
                position = position < source.Length ? position + 2 : position;
                continue;
            }
            if (current == '"')
            {
                position = SkipString(source, position + 1);
                tokens.Add(new FletToken(FletTokenKind.Symbol, "<string>"));
                continue;
            }
            if (char.IsLetter(current) || current == '_')
            {
                int start = position++;
                while (position < source.Length &&
                       (char.IsLetterOrDigit(source[position]) || source[position] == '_'))
                {
                    position++;
                }
                tokens.Add(new FletToken(FletTokenKind.Identifier, source.Substring(start, position - start)));
                continue;
            }

            tokens.Add(new FletToken(FletTokenKind.Symbol, current.ToString()));
            position++;
        }

        tokens.Add(new FletToken(FletTokenKind.End, string.Empty));
        return tokens;
    }

    private static int SkipString(string source, int position)
    {
        while (position < source.Length)
        {
            if (source[position] == '\\')
            {
                position += 2;
                continue;
            }
            if (source[position] == '"')
                return position + 1;
            position++;
        }

        return position;
    }

    private static char Peek(string source, int position) =>
        position < source.Length ? source[position] : '\0';
}
