using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Bytecode;

public sealed class BytecodeModule
{
    internal BytecodeModule(
        SourceText[] sources,
        FletValue[] constants,
        Instruction[] instructions,
        string[] globalNames,
        FletExportedGlobal[] exportedGlobals,
        FletFunction[] functions,
        FletClass[] classes,
        FletEnumDefinition[] enums,
        FletEventHandler[] eventHandlers)
    {
        if (sources.Length == 0)
            throw new ArgumentException("A bytecode module requires at least one source.", nameof(sources));

        Sources = sources;
        Constants = constants;
        Instructions = instructions;
        GlobalNames = globalNames;
        ExportedGlobals = exportedGlobals;
        Functions = functions;
        Classes = classes;
        Enums = enums;
        EventHandlers = eventHandlers;
    }

    public SourceText Source => Sources[0];

    public IReadOnlyList<SourceText> Sources { get; }

    public IReadOnlyList<FletValue> Constants { get; }

    public IReadOnlyList<Instruction> Instructions { get; }

    public IReadOnlyList<string> GlobalNames { get; }

    public IReadOnlyList<FletExportedGlobal> ExportedGlobals { get; }

    public IReadOnlyList<FletFunction> Functions { get; }

    public IReadOnlyList<FletClass> Classes { get; }

    public IReadOnlyList<FletEnumDefinition> Enums { get; }

    public IReadOnlyList<FletEventHandler> EventHandlers { get; }
}
