using Froglet.Text;

namespace Froglet.Runtime;

public sealed record FletRuntimeError(
    string Code,
    string Message,
    string FilePath,
    TextSpan Span,
    TextPosition Position)
{
    public override string ToString() =>
        $"{FilePath}:{Position.Line}:{Position.Column} {Code}: {Message}";
}
