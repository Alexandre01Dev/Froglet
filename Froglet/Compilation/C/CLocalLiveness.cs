using Froglet.Bytecode;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// Which locals are still going to be read, at each instruction of a function: a backward liveness
/// analysis over its control-flow graph.
/// </summary>
/// <remarks>
/// <para>
/// Two decisions in the C backend rest on it, and both were measured before this was written. A record
/// that never escapes can live as plain C scalars instead of a heap cell — but only if it is materialised
/// wherever it is still needed across a jump, and materialising the ones that are dead would allocate on
/// every iteration for nothing. And a local read for the last time can hand its reference count to the
/// reader instead of lending it, which removes an increment and a decrement; on the record kernel that was
/// worth 31% before anything else.
/// </para>
/// <para>
/// Standard and deliberately simple: a bit per local per instruction, iterated to a fixed point. Functions
/// are small and so is the number of locals, so the obvious algorithm is the right one.
/// </para>
/// </remarks>
internal sealed class CLocalLiveness
{
    private readonly int _entryPoint;
    private readonly int _words;
    private readonly ulong[] _liveIn;
    private readonly ulong[] _liveOut;

    private CLocalLiveness(int entryPoint, int words, ulong[] liveIn, ulong[] liveOut)
    {
        _entryPoint = entryPoint;
        _words = words;
        _liveIn = liveIn;
        _liveOut = liveOut;
    }

    internal static CLocalLiveness Compute(BytecodeModule module, TypedFunction typed)
    {
        FletFunction function = typed.Function;
        int entry = function.EntryPoint;
        int count = typed.EndPoint - entry;
        int words = Math.Max(1, (function.LocalCount + 63) / 64);
        ulong[] liveIn = new ulong[count * words];
        ulong[] liveOut = new ulong[count * words];

        // A protected instruction can fail into its handler before it has written anything, so whatever the
        // handler reads is live across the whole body: see CTryRegions.
        CTryRegions regions = CTryRegions.Compute(module, function, typed.EndPoint);
        int[]? handlers = regions.IsEmpty
            ? null
            : Enumerable.Range(entry, count).Select(index => regions.HandlerOf(index) - entry).ToArray();

        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int offset = count - 1; offset >= 0; offset--)
            {
                int index = entry + offset;
                Instruction instruction = module.Instructions[index];

                // live-out is the union of the successors' live-in.
                Span<ulong> outSet = liveOut.AsSpan(offset * words, words);
                foreach (int successor in Successors(instruction, index, typed.EndPoint))
                {
                    int successorOffset = successor - entry;
                    if (successorOffset < 0 || successorOffset >= count)
                        continue;
                    ReadOnlySpan<ulong> successorIn = liveIn.AsSpan(successorOffset * words, words);
                    for (int word = 0; word < words; word++)
                    {
                        ulong merged = outSet[word] | successorIn[word];
                        if (merged != outSet[word])
                        {
                            outSet[word] = merged;
                            changed = true;
                        }
                    }
                }

                // live-in is what this instruction reads, plus what is live after it and not written by it.
                Span<ulong> inSet = liveIn.AsSpan(offset * words, words);
                for (int word = 0; word < words; word++)
                {
                    ulong value = outSet[word];
                    if (instruction.OpCode == OpCode.StoreLocal && instruction.Operand / 64 == word)
                        value &= ~(1UL << (instruction.Operand % 64));
                    if (instruction.OpCode is OpCode.LoadLocal or OpCode.CreateLocalReference &&
                        instruction.Operand / 64 == word)
                    {
                        value |= 1UL << (instruction.Operand % 64);
                    }
                    if (handlers is not null && handlers[offset] >= 0)
                        value |= liveIn[handlers[offset] * words + word];

                    if (value != inSet[word])
                    {
                        inSet[word] = value;
                        changed = true;
                    }
                }
            }
        }

        return new CLocalLiveness(entry, words, liveIn, liveOut);
    }

    /// <summary>Whether <paramref name="local"/> may be read after <paramref name="index"/> before being written.</summary>
    internal bool IsLiveOut(int index, int local) => Test(_liveOut, index, local);

    /// <summary>Whether <paramref name="local"/> may be read from <paramref name="index"/> on before being written.</summary>
    internal bool IsLiveIn(int index, int local) => Test(_liveIn, index, local);

    private bool Test(ulong[] sets, int index, int local)
    {
        int offset = index - _entryPoint;
        if (offset < 0 || offset * _words >= sets.Length || local < 0 || local / 64 >= _words)
            return true;
        return (sets[offset * _words + local / 64] & (1UL << (local % 64))) != 0;
    }

    private static IEnumerable<int> Successors(Instruction instruction, int index, int endPoint)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Jump:
                yield return instruction.Operand;
                yield break;
            case OpCode.JumpIfFalse:
                yield return instruction.Operand;
                if (index + 1 < endPoint)
                    yield return index + 1;
                yield break;
            case OpCode.Return or OpCode.Halt or OpCode.Throw:
                yield break;
            default:
                if (index + 1 < endPoint)
                    yield return index + 1;
                yield break;
        }
    }
}
