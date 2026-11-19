using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Js;

// Read the VM compiler's call bindings, not its execution model. In particular a variable can shadow
// a function, and a user function can shadow the native print. Neither case is decided by spelling alone.
internal sealed class BoundCalls(BytecodeModule module, FletHost host)
{
    private const int PRINT = -1;
    private readonly Dictionary<TextSpan, int> _targets = [];

    public FletFunction? GetFunction(CallExpressionSyntax call)
    {
        int target = _targets[call.Span];
        return target == PRINT ? null : module.Functions[target];
    }

    public Diagnostic? Check(SyntaxTree tree)
    {
        foreach (Instruction instruction in module.Instructions)
        {
            switch (instruction.OpCode)
            {
                case OpCode.CallFlet:
                    _targets.Add(instruction.Span, instruction.Operand);
                    break;
                case OpCode.CallNative when host.GetFunction(instruction.Operand).QualifiedName == "std.print":
                    _targets.Add(instruction.Span, PRINT);
                    break;
                case OpCode.CallNative or OpCode.CallValue:
                    return FletJsCompiler.Error(tree, instruction.Span, "FLETJS001",
                        "Only statically resolved user functions and standard print may be called.");
                case OpCode.MakeClosure:
                    return SupportedSyntax.Unsupported(tree, instruction.Span, "A function used as a value");
                // CopyValue is a no-op on these scalars. Unexpected compiler lowering, e.g. a new
                // runtime type check, fails closed rather than silently dropping behavior.
                case OpCode.LoadConstant when module.Constants[instruction.Operand].Kind is
                    FletValueKind.Integer or FletValueKind.Bool or FletValueKind.Null or FletValueKind.String:
                case OpCode.LoadGlobal or OpCode.StoreGlobal or OpCode.LoadLocal or OpCode.StoreLocal
                    or OpCode.CopyValue or OpCode.Duplicate or OpCode.Add or OpCode.Subtract or OpCode.Multiply
                    or OpCode.Divide or OpCode.Remainder or OpCode.Negate or OpCode.Not or OpCode.Equal
                    or OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual
                    or OpCode.ToBoolean or OpCode.Jump or OpCode.JumpIfFalse or OpCode.Return
                    or OpCode.Pop or OpCode.Halt:
                    break;
                default:
                    return SupportedSyntax.Unsupported(tree, instruction.Span, $"Lowering '{instruction.OpCode}'");
            }
        }
        foreach (FletFunction function in module.Functions)
        {
            if (function.ReturnTypeName is not (null or FletTypeFacts.Any or FletTypeFacts.String or FletTypeFacts.Bool
                    or FletTypeFacts.Int or FletTypeFacts.Number or FletTypeFacts.Void or FletTypeFacts.Null))
            {
                return SupportedSyntax.Unsupported(tree, module.Instructions[function.EntryPoint].Span,
                    $"Inferred return type '{function.ReturnTypeName}'");
            }
        }

        foreach (CallExpressionSyntax call in tree.Root.DescendantsAndSelf().OfType<CallExpressionSyntax>())
        {
            if (!_targets.ContainsKey(call.Span))
            {
                return FletJsCompiler.Error(tree, call.Span, "FLETJS001", "This call has no supported binding.");
            }
        }

        return HasCallCycle()
            ? SupportedSyntax.Unsupported(tree, tree.Root.Span, "Direct or mutual recursion")
            : null;
    }

    private bool HasCallCycle()
    {
        // Topologically consume the bound call graph, including unreachable function bodies. The entry script
        // cannot be called, so only instructions in functions contribute edges. Count parallel edges as emitted.
        List<int>[] callees = new List<int>[module.Functions.Count];
        int[] incoming = new int[callees.Length];
        for (int id = 0; id < callees.Length; id++)
        {
            callees[id] = [];
            int end = id + 1 == callees.Length ? module.Instructions.Count : module.Functions[id + 1].EntryPoint;
            for (int i = module.Functions[id].EntryPoint; i < end; i++)
            {
                Instruction instruction = module.Instructions[i];
                if (instruction.OpCode == OpCode.CallFlet)
                {
                    callees[id].Add(instruction.Operand);
                    incoming[instruction.Operand]++;
                }
            }
        }

        Queue<int> ready = new(Enumerable.Range(0, incoming.Length).Where(id => incoming[id] == 0));
        int visited = 0;
        while (ready.TryDequeue(out int caller))
        {
            visited++;
            foreach (int callee in callees[caller])
            {
                if (--incoming[callee] == 0)
                {
                    ready.Enqueue(callee);
                }
            }
        }
        return visited != callees.Length;
    }
}
