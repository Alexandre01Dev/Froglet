using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private VariableSymbol? _childAccumulator;

    private void CompileChildBlock(ChildBlockSyntax childBlock)
    {
        VariableSymbol accumulator = AllocateTemporary("children", FletTypeFacts.List);
        Emit(OpCode.CreateList, 0, childBlock.Span);
        EmitStore(accumulator, childBlock.Span);
        VariableSymbol? previous = _childAccumulator;
        _childAccumulator = accumulator;
        try
        {
            CompileBlockStatement(childBlock.Body);
        }
        finally
        {
            _childAccumulator = previous;
        }
        EmitLoad(accumulator, childBlock.Span);
    }

    private void CompileChildExpression(ExpressionStatementSyntax statement)
    {
        EmitLoad(_childAccumulator!, statement.Span);
        CompileExpression(statement.Expression);
        Emit(OpCode.AppendChildren, statement.Span);
    }
}
