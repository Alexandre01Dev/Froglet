using Froglet.Text;

namespace Froglet.Syntax;

public sealed class SyntaxToken
{
    public SyntaxToken(SyntaxKind kind, int position, string text, object? value = null)
    {
        Kind = kind;
        Position = position;
        Text = text;
        Value = value;
    }

    public SyntaxKind Kind { get; }

    public int Position { get; }

    public string Text { get; }

    public object? Value { get; }

    public TextSpan Span => new(Position, Text.Length);
}
