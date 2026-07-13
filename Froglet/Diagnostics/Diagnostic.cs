using Froglet.Text;

namespace Froglet.Diagnostics;

public sealed record Diagnostic(
    string Code,
    string Message,
    string FilePath,
    TextSpan Span,
    TextPosition Position)
{
    public override string ToString() =>
        $"{FilePath}:{Position.Line}:{Position.Column} {Code}: {Message}";
}
