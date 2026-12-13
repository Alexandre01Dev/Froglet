using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Extensions;

internal sealed partial class FletModulePolicy
{
    // Check effects on resolved instructions, after all sugar has disappeared. Function ids distinguish
    // overloads and module boundaries. An indirect call has no statically provable target here.
    public IReadOnlyList<Diagnostic> CheckEffects(BytecodeModule module)
    {
        if (!_options.Shader && _blocks.Count == 0 && project?.Syntax.Denied.Any(d => d.Name is "allocation" or "recursion") != true &&
            !_settings.Values.Any(s => s.Denied.Any(d => d.Name is "allocation" or "recursion")))
            return [];

        var diagnostics = new DiagnosticBag();
        HashSet<(int, string)> reported = [];
        bool Denied(SourceText source, string feature) =>
            _options.Shader || Settings(source).Denied.Any(d => d.Name == feature);
        void Refuse(Instruction instruction, string feature, string reason)
        {
            SourceText source = module.Sources[instruction.SourceIndex];
            if ((Denied(source, feature) ||
                 DisabledAt(source.FilePath, OriginalPosition(source, instruction.Span.Start)).Contains(feature)) &&
                reported.Add((instruction.SourceIndex, feature)))
                diagnostics.Report(feature == "allocation" ? "FLET1765" : "FLET1766",
                    $"The profile forbids {feature}: {reason}.", source, instruction.Span);
        }

        Dictionary<int, int> entry = [];
        for (int id = 0; id < module.Functions.Count; id++)
            entry[module.Functions[id].EntryPoint] = id;
        List<Instruction>[] calls = Enumerable.Range(0, module.Functions.Count).Select(_ => new List<Instruction>()).ToArray();
        int caller = -1;
        for (int pc = 0; pc < module.Instructions.Count; pc++)
        {
            if (entry.TryGetValue(pc, out int id))
                caller = id;
            Instruction instruction = module.Instructions[pc];
            switch (instruction.OpCode)
            {
                case OpCode.CallFlet when caller >= 0:
                    calls[caller].Add(instruction);
                    break;
                case OpCode.CallObjectMethod or OpCode.CallValue or OpCode.CallNative or
                    OpCode.CallNativeMethod or OpCode.CallExtern:
                    Refuse(instruction, "allocation", $"cannot prove {instruction.OpCode} allocation-free");
                    Refuse(instruction, "recursion", $"cannot prove {instruction.OpCode} non-recursive");
                    break;
                case OpCode.CreateObject or OpCode.CreateError or OpCode.CreateList or OpCode.CreateMap or
                    OpCode.CreateCollection or OpCode.SliceList or OpCode.MakeClosure or OpCode.MakeRecord or
                    OpCode.MakeEnum or OpCode.CopyRecord or OpCode.CopyValue or OpCode.UpdateRecordField or
                    OpCode.CreateFuture or OpCode.CompletedFuture or OpCode.FutureThen or OpCode.FreshLocalCell or
                    OpCode.FreshGlobalCell or OpCode.CreateLocalReference or OpCode.CreateGlobalReference or
                    OpCode.CreateObjectFieldReference or OpCode.CreateIndexReference or OpCode.CreateUpvalueReference or
                    OpCode.CreateNativePropertyReference:
                    Refuse(instruction, "allocation", $"{instruction.OpCode} can allocate");
                    break;
                case OpCode.LoadConstant when module.Constants[instruction.Operand].Kind == FletValueKind.String:
                    Refuse(instruction, "allocation", "strings are outside the scalar profile");
                    break;
            }
        }

        // Iterative DFS keeps a long, acyclic call chain off the compiler's own stack.
        byte[] colour = new byte[calls.Length];
        Stack<(int Id, int Edge)> pending = [];
        for (int root = 0; root < calls.Length; root++)
        {
            if (colour[root] != 0)
                continue;
            pending.Push((root, 0));
            while (pending.TryPop(out var frame))
            {
                int id = frame.Id;
                colour[id] = 1;
                if (frame.Edge == calls[id].Count)
                {
                    colour[id] = 2;
                    continue;
                }
                Instruction call = calls[id][frame.Edge];
                pending.Push((id, frame.Edge + 1));
                if (colour[call.Operand] == 0)
                    pending.Push((call.Operand, 0));
                else if (colour[call.Operand] == 1)
                {
                    foreach (var member in pending)
                    {
                        Refuse(calls[member.Id][member.Edge - 1], "recursion",
                            $"call cycle through '{module.Functions[call.Operand].Name}'");
                        if (member.Id == call.Operand)
                            break;
                    }
                }
            }
        }
        return diagnostics.ToArray();
    }
}
