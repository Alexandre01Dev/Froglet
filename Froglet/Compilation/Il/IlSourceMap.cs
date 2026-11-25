using System.Diagnostics;
using System.Reflection;

namespace Froglet.Compilation.Il;

/// <summary>
/// The IL offset each bytecode instruction's code starts at, method by method, in one generated module: what turns
/// the stack trace of an exception the generated code threw (or a call it made threw) back into the instruction, so
/// that its error carries the span and position the virtual machine would report instead of the file's start.
/// </summary>
/// <remarks>
/// The runtime keeps an IL offset for each frame of an exception's trace, whatever the optimisation: the innermost
/// frame of a generated method gives the instruction that failed or made the failing call. Optimised code keeps offsets
/// only where the evaluation stack is empty, so the offset is that of the last such point before it: the statement's
/// start, in practice, which is the line an author looks for. A method the JIT inlined into its caller has no frame of
/// its own: the caller's call is reported, a coarser span in the same source.
/// </remarks>
internal sealed class IlSourceMap
{
    private readonly Type _generatedType;
    private readonly Dictionary<string, (int[] Offsets, int[] Instructions)> _methods = new(StringComparer.Ordinal);

    public IlSourceMap(Type generatedType, IReadOnlyDictionary<string, List<(int IlOffset, int Instruction)>> offsets)
    {
        _generatedType = generatedType;
        foreach ((string method, List<(int IlOffset, int Instruction)> entries) in offsets)
        {
            if (entries.Count == 0)
                continue;
            _methods[method] = (entries.Select(entry => entry.IlOffset).ToArray(),
                entries.Select(entry => entry.Instruction).ToArray());
        }
    }

    /// <summary>The bytecode instruction the innermost generated frame of <paramref name="exception"/>'s trace was in.</summary>
    public bool TryFindInstruction(Exception exception, out int instruction)
    {
        instruction = -1;
        StackFrame[] frames = new StackTrace(exception, fNeedFileInfo: false).GetFrames();
        foreach (StackFrame frame in frames)
        {
            MethodBase? method = frame.GetMethod();
            if (method is null || method.DeclaringType != _generatedType)
                continue;
            int offset = frame.GetILOffset();
            if (offset < 0 || !_methods.TryGetValue(method.Name, out (int[] Offsets, int[] Instructions) map))
                continue;
            // The last instruction starting at or before the offset (the offsets grow with the instructions).
            int index = Array.BinarySearch(map.Offsets, offset);
            if (index < 0)
                index = ~index - 1;
            // Before the first instruction: the entry (its stack and budget checks), or, in optimised code, anywhere up
            // to the first point where the evaluation stack is empty, which is all the JIT keeps an offset for: the
            // function's first instruction, where the virtual machine would stand.
            if (index < 0)
                index = 0;
            instruction = map.Instructions[index];
            return true;
        }
        return false;
    }
}
