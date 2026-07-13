using Froglet.Text;

namespace Froglet.Bytecode;

public sealed record FletEventHandler(
    string EventName,
    int FunctionId,
    int ParameterCount,
    TextSpan Span,
    int SourceIndex = 0);
