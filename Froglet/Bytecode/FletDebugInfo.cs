namespace Froglet.Bytecode;

/// <summary>
/// The start of a statement in the bytecode: the instruction a debugger stops on when it breaks on a line or
/// steps to the next statement.
/// </summary>
/// <remarks>
/// A statement's instructions carry the spans of their sub-expressions, so the first instruction of
/// <c>let total = price(1)</c> is the constant <c>1</c>. A sequence point records the statement itself, which is
/// what a user means by "this line". Loops also get one at the condition each iteration re-evaluates, so stepping
/// out of a loop body returns to the loop's header line, as in every other debugger.
/// </remarks>
/// <param name="Instruction">Index of the first instruction of the statement.</param>
/// <param name="SourceIndex">Index into <see cref="BytecodeModule.Sources"/>.</param>
/// <param name="Line">One-based line of the statement's first character.</param>
/// <param name="Column">One-based column of the statement's first character.</param>
public readonly record struct FletSequencePoint(int Instruction, int SourceIndex, int Line, int Column);

/// <summary>What the value at a <see cref="FletValuePoint"/> is.</summary>
public enum FletValuePointKind : byte
{
    /// <summary>The value a named variable is about to receive (a declaration, an assignment, a loop variable).</summary>
    Assignment,
    /// <summary>The single argument of the call an expression statement ends with, about to be passed.</summary>
    Argument,
    /// <summary>The value of an expression statement, about to be discarded.</summary>
    Result
}

/// <summary>
/// An instruction before which the top of the virtual machine's stack holds a value worth showing next to its line:
/// what a variable receives, or what a statement's expression computed. A playground's trace of values reads it
/// (<see cref="Froglet.Debugging.FletValueTrace"/>); nothing else does, and recording it changes no instruction.
/// </summary>
/// <param name="Instruction">The instruction before which the value is on top of the stack.</param>
/// <param name="SourceIndex">Index into <see cref="BytecodeModule.Sources"/> of the statement.</param>
/// <param name="Line">One-based line of the statement.</param>
/// <param name="Name">The variable's name for <see cref="FletValuePointKind.Assignment"/>; null otherwise.</param>
/// <param name="Kind">What the value is.</param>
/// <param name="ResultInstruction">
/// For <see cref="FletValuePointKind.Argument"/>, the <see cref="FletValuePointKind.Result"/> point of the same
/// statement: the argument stands for the statement when its call returns nothing (null). -1 otherwise.
/// </param>
public readonly record struct FletValuePoint(
    int Instruction,
    int SourceIndex,
    int Line,
    string? Name,
    FletValuePointKind Kind,
    int ResultInstruction = -1);

/// <summary>A named local variable or parameter and the instructions over which it holds a value.</summary>
/// <param name="Name">The name the source declared.</param>
/// <param name="Slot">The frame slot, or the global slot when <paramref name="IsGlobalSlot"/> is true.</param>
/// <param name="IsGlobalSlot">
/// True for a block-scoped variable of module code, which the compiler stores in a hidden global slot.
/// </param>
/// <param name="TypeName">The declared type, or the type the compiler inferred; null when neither is known.</param>
/// <param name="IsParameter">True for a parameter, including a method's implicit <c>this</c>.</param>
/// <param name="StartInstruction">First instruction at which the variable holds its declared value.</param>
/// <param name="EndInstruction">First instruction past the variable's scope.</param>
public sealed record FletLocalVariableInfo(
    string Name,
    int Slot,
    bool IsGlobalSlot,
    string? TypeName,
    bool IsParameter,
    int StartInstruction,
    int EndInstruction)
{
    /// <summary>Whether the variable is in scope and initialized before <paramref name="instruction"/> runs.</summary>
    public bool IsLiveAt(int instruction) => instruction >= StartInstruction && instruction < EndInstruction;
}

/// <summary>
/// What a debugger needs to relate bytecode to source: statement starts, local names and captured names.
/// </summary>
/// <remarks>
/// It costs nothing at run time: the virtual machine never reads it, and a module compiled for a host that
/// never debugs keeps it only as a few arrays.
/// </remarks>
public sealed class FletDebugInfo
{
    /// <summary>The function id that stands for the module initializer (top-level code) in local lookups.</summary>
    public const int ModuleInitializer = -1;

    private static readonly IReadOnlyList<FletLocalVariableInfo> NoLocals = [];
    private static readonly IReadOnlyList<string?> NoNames = [];

    private readonly FletSequencePoint[] _sequencePoints;
    private readonly IReadOnlyList<FletLocalVariableInfo> _moduleLocals;
    private readonly IReadOnlyList<FletLocalVariableInfo>[] _functionLocals;
    private readonly IReadOnlyList<string?>[] _upvalueNames;
    private readonly int[] _sequencePointByInstruction;
    private readonly string?[] _globalTypeNames;
    private readonly int[] _globalDeclarations;
    private readonly FletValuePoint[] _valuePoints;

    internal FletDebugInfo(
        FletSequencePoint[] sequencePoints,
        IReadOnlyList<FletLocalVariableInfo> moduleLocals,
        IReadOnlyList<FletLocalVariableInfo>[] functionLocals,
        IReadOnlyList<string?>[] upvalueNames,
        int instructionCount,
        string?[]? globalTypeNames = null,
        int[]? globalDeclarations = null,
        FletValuePoint[]? valuePoints = null)
    {
        _valuePoints = valuePoints ?? [];
        Array.Sort(_valuePoints, static (left, right) => left.Instruction.CompareTo(right.Instruction));
        _globalTypeNames = globalTypeNames ?? [];
        _globalDeclarations = globalDeclarations ?? [];
        Array.Sort(sequencePoints, static (left, right) => left.Instruction.CompareTo(right.Instruction));
        _sequencePoints = sequencePoints;
        _moduleLocals = moduleLocals;
        _functionLocals = functionLocals;
        _upvalueNames = upvalueNames;
        _sequencePointByInstruction = new int[instructionCount];
        Array.Fill(_sequencePointByInstruction, -1);
        for (int index = 0; index < sequencePoints.Length; index++)
        {
            int instruction = sequencePoints[index].Instruction;
            if ((uint)instruction < (uint)instructionCount)
                _sequencePointByInstruction[instruction] = index;
        }
    }

    /// <summary>An empty table, for modules built without a compiler (tests, hand-written bytecode).</summary>
    internal static FletDebugInfo Empty(int instructionCount, int functionCount) => new(
        [],
        NoLocals,
        Enumerable.Repeat(NoLocals, functionCount).ToArray(),
        Enumerable.Repeat(NoNames, functionCount).ToArray(),
        instructionCount);

    /// <summary>Every statement start, ordered by instruction.</summary>
    public IReadOnlyList<FletSequencePoint> SequencePoints => _sequencePoints;

    /// <summary>
    /// The instructions before which a value worth showing is on top of the stack, ordered by instruction: what
    /// variables receive and what expression statements compute. Only a trace of values reads them.
    /// </summary>
    public IReadOnlyList<FletValuePoint> ValuePoints => _valuePoints;

    /// <summary>The statement that starts exactly at <paramref name="instruction"/>, if one does.</summary>
    public bool TryGetSequencePointAt(int instruction, out FletSequencePoint point)
    {
        if ((uint)instruction < (uint)_sequencePointByInstruction.Length &&
            _sequencePointByInstruction[instruction] is var index and >= 0)
        {
            point = _sequencePoints[index];
            return true;
        }

        point = default;
        return false;
    }

    /// <summary>
    /// The statement an instruction belongs to: the closest sequence point at or before it. A stack frame that is
    /// in the middle of a call shows the line of the statement that made the call.
    /// </summary>
    public bool TryGetEnclosingSequencePoint(int instruction, out FletSequencePoint point)
    {
        int low = 0;
        int high = _sequencePoints.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            if (_sequencePoints[middle].Instruction <= instruction)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (found < 0)
        {
            point = default;
            return false;
        }

        point = _sequencePoints[found];
        return true;
    }

    /// <summary>
    /// Locals of a function, or of the module initializer for <see cref="ModuleInitializer"/>, in declaration
    /// order (parameters first).
    /// </summary>
    public IReadOnlyList<FletLocalVariableInfo> GetLocals(int functionId) =>
        functionId == ModuleInitializer
            ? _moduleLocals
            : (uint)functionId < (uint)_functionLocals.Length ? _functionLocals[functionId] : NoLocals;

    /// <summary>The declared or inferred type of a global slot, when the compiler knew it.</summary>
    public string? GetGlobalTypeName(int slot) =>
        (uint)slot < (uint)_globalTypeNames.Length ? _globalTypeNames[slot] : null;

    /// <summary>
    /// The first instruction of module code at which a global holds its declared value; 0 when the module never
    /// assigns it (a global another module or the host fills in).
    /// </summary>
    public int GetGlobalDeclarationInstruction(int slot) =>
        (uint)slot < (uint)_globalDeclarations.Length ? _globalDeclarations[slot] : 0;

    /// <summary>The source names of a closure's captured variables, indexed like its upvalues.</summary>
    public IReadOnlyList<string?> GetUpvalueNames(int functionId) =>
        (uint)functionId < (uint)_upvalueNames.Length ? _upvalueNames[functionId] : NoNames;
}
