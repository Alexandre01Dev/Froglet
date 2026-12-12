using System.Collections.Concurrent;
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
        FletRecordDefinition[] records,
        FletEventHandler[] eventHandlers,
        FletExternFunction[]? externs = null,
        FletDebugInfo? debugInfo = null)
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
        Records = records;
        EventHandlers = eventHandlers;
        Externs = externs ?? [];
        DebugInfo = debugInfo ?? FletDebugInfo.Empty(instructions.Length, functions.Length);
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

    public IReadOnlyList<FletRecordDefinition> Records { get; }

    public IReadOnlyList<FletEventHandler> EventHandlers { get; }

    /// <summary>
    /// Functions implemented by native libraries, indexed by the operand of <see cref="OpCode.CallExtern"/>.
    /// </summary>
    public IReadOnlyList<FletExternFunction> Externs { get; }

    /// <summary>Statement starts and local names, for debuggers. The virtual machine never reads it.</summary>
    public FletDebugInfo DebugInfo { get; }

    /// <summary>
    /// Each newtype of the program, under every name a module spells it with (<c>Style</c>, <c>ui.Style</c>), mapped to
    /// the runtime contract it is erased to (<c>String</c>). Contracts the compiler writes are erased already; a
    /// backend's typing still meets the written names (a function value's signature read from a record field's type),
    /// and resolves them here. A name two modules give to different newtypes is left out, and stays unresolved.
    /// Empty for a module read back from bytecode.
    /// </summary>
    internal IReadOnlyDictionary<string, string> NewtypeErasures { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, FletRuntimeTypeCheck> _runtimeTypeChecks =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The runtime contract of a written type name, resolved once. A field's type is fixed at compile time,
    /// so re-reading its name on every check was work with a constant answer.
    /// </summary>
    internal FletRuntimeTypeCheck GetRuntimeTypeCheck(string typeName) =>
        _runtimeTypeChecks.GetOrAdd(
            typeName,
            static (name, module) => FletRuntimeTypeCheck.Resolve(module, name),
            this);

    private readonly ConcurrentDictionary<string, FletTypeChecker> _typeCheckers = new(StringComparer.Ordinal);

    /// <summary>The checker of a written type name, built once, for any name the full check accepts.</summary>
    internal FletTypeChecker GetTypeChecker(string typeName) =>
        _typeCheckers.GetOrAdd(typeName, static (name, module) => new FletTypeChecker(module, name), this);

    internal bool TryGetRecordDefinition(string typeName, out FletRecordDefinition? definition)
    {
        int displaySeparator = typeName.IndexOf(FletRecordDefinition.RuntimeTypeDisplaySeparator);
        ReadOnlySpan<char> key = displaySeparator < 0 ? typeName : typeName.AsSpan(0, displaySeparator);
        // By index: a foreach over the interface allocated an enumerator on every runtime check that reached here.
        IReadOnlyList<FletRecordDefinition> records = Records;
        for (int index = 0; index < records.Count; index++)
        {
            FletRecordDefinition record = records[index];
            if (key.SequenceEqual(record.RuntimeTypeKey.AsSpan()))
            {
                definition = record;
                return true;
            }
        }
        definition = null;
        return false;
    }

    internal string GetDisplayTypeName(string runtimeTypeName) =>
        FletTypeFacts.DisplayRuntimeTypeName(runtimeTypeName);
}
