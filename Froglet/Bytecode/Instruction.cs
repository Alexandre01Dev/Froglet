using Froglet.Text;

namespace Froglet.Bytecode;

public readonly record struct Instruction(
    OpCode OpCode,
    int Operand,
    int Operand2,
    TextSpan Span,
    int SourceIndex = 0)
{
    public Instruction(OpCode opCode, TextSpan span, int sourceIndex = 0)
        : this(opCode, 0, 0, span, sourceIndex)
    {
    }

    public Instruction(OpCode opCode, int operand, TextSpan span, int sourceIndex = 0)
        : this(opCode, operand, 0, span, sourceIndex)
    {
    }
}
