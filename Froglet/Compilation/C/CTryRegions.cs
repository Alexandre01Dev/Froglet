using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>
/// The exception regions of one function, read from its <c>EnterTry</c> instructions, and the failure edge
/// every protected instruction has to its handler.
/// </summary>
/// <remarks>
/// <para>
/// The virtual machine keeps a dynamic stack of handlers: <c>EnterTry</c> pushes one, <c>LeaveTry</c> pops it,
/// and a failure — a <c>throw</c>, or any runtime error such as an overflow — unwinds to the most recent one.
/// The compiler only ever produces one shape: <c>EnterTry c</c>, a body, <c>LeaveTry</c>, <c>Jump end</c>, and
/// the handler from <c>c</c> to <c>end</c>. Natively that shape is static, so a failure inside the body is a
/// <c>goto</c> to the handler rather than a search of a stack, and the C function's own epilogue still
/// releases what it holds on every other path. That is the whole reason this is not <c>setjmp</c>.
/// </para>
/// <para>
/// The static reading is exact only while the dynamic stack agrees with it, and one construct makes them
/// disagree: a <c>break</c> or <c>continue</c> out of a <c>try</c> body jumps past the <c>LeaveTry</c>, so the
/// virtual machine keeps the handler installed until the function returns and a later failure in the same
/// function lands in a catch block the program has already left. A function whose bodies are left that way
/// is refused (<see cref="Refusal"/>) rather than given the semantics the source suggests.
/// </para>
/// </remarks>
internal sealed class CTryRegions
{
    /// <summary>One <c>try</c>: the body is (<see cref="Start"/>, <see cref="CatchStart"/>), the handler
    /// [<see cref="CatchStart"/>, <see cref="End"/>).</summary>
    internal readonly record struct Region(int Start, int CatchStart, int End);

    private readonly Region[] _regions;

    private CTryRegions(Region[] regions, FletCFallbackReason? refusal)
    {
        _regions = regions;
        Refusal = refusal;
    }

    /// <summary>No regions at all, the common case.</summary>
    internal static CTryRegions None { get; } = new([], null);

    /// <summary>Why the regions cannot be read statically, or null when they can.</summary>
    internal FletCFallbackReason? Refusal { get; }

    internal IReadOnlyList<Region> Regions => _regions;

    internal bool IsEmpty => _regions.Length == 0;

    /// <summary>Reads the regions of a function between its entry point and <paramref name="endPoint"/>.</summary>
    internal static CTryRegions Compute(BytecodeModule module, FletFunction function, int endPoint)
    {
        List<Region> regions = [];
        for (int index = function.EntryPoint; index < endPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode != OpCode.EnterTry)
                continue;

            int catchStart = instruction.Operand;
            if (catchStart <= index + 2 || catchStart >= endPoint ||
                module.Instructions[catchStart - 1].OpCode != OpCode.Jump ||
                module.Instructions[catchStart - 2].OpCode != OpCode.LeaveTry ||
                module.Instructions[catchStart - 1].Operand < catchStart ||
                module.Instructions[catchStart - 1].Operand > endPoint)
            {
                return new CTryRegions([], Unstructured(function, index,
                    "its handler does not follow a body closed by LeaveTry and a jump past the handler"));
            }

            regions.Add(new Region(index, catchStart, module.Instructions[catchStart - 1].Operand));
        }

        if (regions.Count == 0)
            return None;

        // Every jump inside a body has to stay inside it, except the jump that closes it. Inner regions are
        // inside outer bodies, so their own closing jumps land inside the outer body and pass this test.
        foreach (Region region in regions)
        {
            for (int index = region.Start + 1; index < region.CatchStart - 1; index++)
            {
                Instruction instruction = module.Instructions[index];
                if (instruction.OpCode is not (OpCode.Jump or OpCode.JumpIfFalse))
                    continue;
                if (instruction.Operand <= region.Start || instruction.Operand >= region.CatchStart)
                {
                    return new CTryRegions([], Unstructured(function, index,
                        "a jump leaves a try body without LeaveTry, so the interpreter keeps its handler " +
                        "installed until the function returns"));
                }
            }
        }

        return new CTryRegions(regions.ToArray(), null);
    }

    /// <summary>
    /// The handler a failure at <paramref name="index"/> goes to: the innermost body containing it, or -1.
    /// A handler's own code is not inside its body, so a failure there goes to the next one out.
    /// </summary>
    internal int HandlerOf(int index)
    {
        int handler = -1;
        int innermostStart = int.MinValue;
        foreach (Region region in _regions)
        {
            if (index > region.Start && index < region.CatchStart && region.Start > innermostStart)
            {
                handler = region.CatchStart;
                innermostStart = region.Start;
            }
        }

        return handler;
    }

    /// <summary>Every handler a failure at <paramref name="index"/> may reach, innermost first.</summary>
    internal IEnumerable<int> EnclosingHandlers(int index) =>
        _regions.Where(region => index > region.Start && index < region.CatchStart)
            .OrderByDescending(region => region.Start)
            .Select(region => region.CatchStart);

    /// <summary>Whether <paramref name="index"/> is the first instruction of a handler.</summary>
    internal bool IsHandlerStart(int index) => _regions.Any(region => region.CatchStart == index);

    /// <summary>The region whose handler starts at <paramref name="catchStart"/>.</summary>
    internal Region RegionOfHandler(int catchStart) => _regions.First(region => region.CatchStart == catchStart);

    private static FletCFallbackReason Unstructured(FletFunction function, int index, string why) => new(
        "FLETC1511",
        $"The C backend does not emit the exception region at instruction {index} of '{function.Name}': {why}.");
}
