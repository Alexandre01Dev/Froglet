using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Debugging;

/// <summary>A stopped program: why it stopped, and its call stack at that moment.</summary>
/// <remarks>Valid until the program resumes; reading a frame afterwards throws.</remarks>
public sealed class FletDebugStop
{
    internal FletDebugStop(
        FletStopReason reason,
        FletRuntimeError? error,
        FletValue? errorValue,
        IReadOnlyList<FletDebugFrame> frames,
        IReadOnlyList<int> hitBreakpointIds,
        int generation)
    {
        Reason = reason;
        Error = error;
        ErrorValue = errorValue;
        Frames = frames;
        HitBreakpointIds = hitBreakpointIds;
        Generation = generation;
    }

    /// <summary>Why the program stopped.</summary>
    public FletStopReason Reason { get; }

    /// <summary>The runtime error, when <see cref="Reason"/> is <see cref="FletStopReason.Error"/>.</summary>
    public FletRuntimeError? Error { get; }

    /// <summary>The thrown value (an <c>Error</c> object or a built-in error), when there is one.</summary>
    public FletValue? ErrorValue { get; }

    /// <summary>The call stack, innermost frame first. Never empty.</summary>
    public IReadOnlyList<FletDebugFrame> Frames { get; }

    /// <summary>The breakpoints that caused the stop.</summary>
    public IReadOnlyList<int> HitBreakpointIds { get; }

    /// <summary>Increases with each stop; a frame is readable only while its stop is the current one.</summary>
    public int Generation { get; }
}

/// <summary>One frame of a stopped program's call stack: a function call, or the module's top-level code.</summary>
public sealed class FletDebugFrame
{
    private readonly FletDebugger _debugger;
    private readonly int _generation;
    private readonly int _moduleInstruction;

    internal FletDebugFrame(
        FletDebugger debugger,
        int generation,
        int index,
        int frameIndex,
        int functionId,
        int instruction,
        int moduleInstruction,
        bool isErrorLocation)
    {
        _debugger = debugger;
        _generation = generation;
        _moduleInstruction = moduleInstruction;
        Index = index;
        MachineFrameIndex = frameIndex;
        FunctionId = functionId;
        Instruction = instruction;

        BytecodeModule module = debugger.Module;
        FletDebugInfo info = debugger.Info;
        if (!isErrorLocation && info.TryGetSequencePointAt(instruction, out FletSequencePoint point))
        {
            SourceIndex = point.SourceIndex;
            Line = point.Line;
            Column = point.Column;
        }
        else if ((uint)instruction < (uint)module.Instructions.Count)
        {
            Bytecode.Instruction code = module.Instructions[instruction];
            SourceText source = module.Sources[Math.Clamp(code.SourceIndex, 0, module.Sources.Count - 1)];
            TextPosition position = source.GetPosition(Math.Clamp(code.Span.Start, 0, source.Length));
            SourceIndex = code.SourceIndex;
            Line = position.Line;
            Column = position.Column;
        }

        SourcePath = (uint)SourceIndex < (uint)module.Sources.Count ? module.Sources[SourceIndex].FilePath : null;
        FunctionName = functionId == FletDebugInfo.ModuleInitializer
            ? "(module)"
            : DisplayFunctionName(module.Functions[functionId].Name);
    }

    /// <summary>Position in the stack, 0 for the innermost frame.</summary>
    public int Index { get; }

    /// <summary>The function, as the source names it (<c>Counter.add</c>, <c>anonymous function</c>, <c>(module)</c>).</summary>
    public string FunctionName { get; }

    /// <summary>True for the module's top-level code.</summary>
    public bool IsModule => FunctionId == FletDebugInfo.ModuleInitializer;

    /// <summary>The source file of the current position.</summary>
    public string? SourcePath { get; }

    /// <summary>Index of the source file in the module.</summary>
    public int SourceIndex { get; }

    /// <summary>One-based line of the current position.</summary>
    public int Line { get; }

    /// <summary>One-based column of the current position.</summary>
    public int Column { get; }

    internal int MachineFrameIndex { get; }

    internal int FunctionId { get; }

    internal int Instruction { get; }

    /// <summary>
    /// Parameters, then locals in scope at the current position, then the variables a closure captured. A name
    /// hidden by an inner declaration shows only its innermost variable.
    /// </summary>
    public IReadOnlyList<FletDebugVariable> GetLocals()
    {
        EnsureCurrent();
        return CollectLocals().Select(local => new FletDebugVariable(local.Name, local.Value, local.TypeName, local.Name,
                _debugger.Machine))
            .ToArray();
    }

    /// <summary>The module's top-level variables (those declared so far, while the module itself is running).</summary>
    public IReadOnlyList<FletDebugVariable> GetGlobals()
    {
        EnsureCurrent();
        return CollectGlobals().Select(global => new FletDebugVariable(global.Name, global.Value, global.TypeName, global.Name,
                _debugger.Machine))
            .ToArray();
    }

    /// <summary>
    /// Evaluates a read-only expression in this frame: names, literals, field and index access, arithmetic,
    /// comparisons and logic. Calls and assignments are refused, so evaluating never changes the program.
    /// </summary>
    public FletDebugEvaluation Evaluate(string expression)
    {
        EnsureCurrent();
        return EvaluateUnchecked(expression);
    }

    internal FletDebugEvaluation EvaluateUnchecked(string expression) =>
        FletDebugExpressionEvaluator.Evaluate(this, expression);

    internal bool TryResolveName(string name, out FletValue value, out string? typeName)
    {
        foreach (NamedValue local in CollectLocals())
        {
            if (string.Equals(local.Name, name, StringComparison.Ordinal))
            {
                value = local.Value;
                typeName = local.TypeName;
                return true;
            }
        }

        foreach (NamedValue global in CollectGlobals())
        {
            if (string.Equals(global.Name, name, StringComparison.Ordinal))
            {
                value = global.Value;
                typeName = global.TypeName;
                return true;
            }
        }

        value = FletValue.Null;
        typeName = null;
        return false;
    }

    internal bool TryDereference(FletValue reference, out FletValue value) =>
        _debugger.Machine.TryReadDebugReference(reference, out value);

    internal BytecodeModule Module => _debugger.Module;

    private List<NamedValue> CollectLocals()
    {
        FletVirtualMachine machine = _debugger.Machine;
        FletDebugInfo info = _debugger.Info;
        List<NamedValue> result = [];
        Dictionary<string, int> byName = new(StringComparer.Ordinal);
        foreach (FletLocalVariableInfo local in info.GetLocals(FunctionId))
        {
            if (!local.IsParameter && !local.IsLiveAt(Instruction))
                continue;

            FletValue value = local.IsGlobalSlot
                ? machine.ReadDebugGlobal(local.Slot)
                : machine.ReadDebugLocal(MachineFrameIndex, local.Slot);
            NamedValue named = new(local.Name, value, local.TypeName, local.StartInstruction);
            if (byName.TryGetValue(local.Name, out int existing))
            {
                // The innermost declaration (the latest to start) is the one the source sees here.
                if (result[existing].Start <= local.StartInstruction)
                    result[existing] = named;
                continue;
            }

            byName[local.Name] = result.Count;
            result.Add(named);
        }

        if (!IsModule)
        {
            IReadOnlyList<string?> captured = info.GetUpvalueNames(FunctionId);
            int count = machine.DebugUpvalueCount(MachineFrameIndex);
            for (int index = 0; index < count; index++)
            {
                string? name = index < captured.Count ? captured[index] : null;
                if (name is null || byName.ContainsKey(name) ||
                    !machine.TryReadDebugUpvalue(MachineFrameIndex, index, out FletValue value))
                    continue;
                byName[name] = result.Count;
                result.Add(new NamedValue(name, value, null, -1));
            }
        }

        return result;
    }

    private List<NamedValue> CollectGlobals()
    {
        FletVirtualMachine machine = _debugger.Machine;
        FletDebugInfo info = _debugger.Info;
        BytecodeModule module = _debugger.Module;
        int moduleInstruction = _moduleInstruction;
        List<NamedValue> result = [];
        for (int slot = 0; slot < module.GlobalNames.Count; slot++)
        {
            string name = module.GlobalNames[slot];
            if (name.StartsWith('$'))
                continue;
            // While the module's own code runs, a variable declared further down does not exist yet.
            if (moduleInstruction >= 0 && moduleInstruction < info.GetGlobalDeclarationInstruction(slot))
                continue;
            result.Add(new NamedValue(name, machine.ReadDebugGlobal(slot), info.GetGlobalTypeName(slot), -1));
        }

        return result;
    }

    private void EnsureCurrent()
    {
        if (!_debugger.IsCurrent(_generation))
            throw new InvalidOperationException("The program has resumed since this frame was captured.");
    }

    internal static string DisplayFunctionName(string name)
    {
        if (name.StartsWith("$lambda:", StringComparison.Ordinal))
            return "anonymous function";
        if (name.StartsWith("$local:", StringComparison.Ordinal))
        {
            int separator = name.IndexOf(':', "$local:".Length);
            return separator < 0 ? name : name[(separator + 1)..];
        }
        if (name.StartsWith("<event ", StringComparison.Ordinal) && name.EndsWith('>'))
            return "on " + name["<event ".Length..^1];
        return name;
    }

    private readonly record struct NamedValue(string Name, FletValue Value, string? TypeName, int Start);
}

/// <summary>The result of evaluating a watch or hover expression.</summary>
public sealed class FletDebugEvaluation
{
    private FletDebugEvaluation(FletDebugVariable? value, string? error, FletValue rawValue)
    {
        Value = value;
        Error = error;
        RawValue = rawValue;
    }

    /// <summary>Whether the expression produced a value.</summary>
    public bool IsSuccess => Error is null;

    /// <summary>The value, as a variable named after the expression.</summary>
    public FletDebugVariable? Value { get; }

    /// <summary>Why the expression could not be evaluated, for the user.</summary>
    public string? Error { get; }

    internal FletValue RawValue { get; }

    /// <summary>
    /// The value as an evaluation console shows it (<see cref="FletValuePreview"/>: at most 4 KB, 20 elements then
    /// <c>… (+N)</c>), the same text a web app's dev eval gives for the same value; null on failure.
    /// </summary>
    public string? Preview { get; private init; }

    /// <summary>Where the failure lies inside the expression: its line and column, from 1.</summary>
    public int ErrorLine { get; private init; }

    /// <inheritdoc cref="ErrorLine"/>
    public int ErrorColumn { get; private init; }

    internal static FletDebugEvaluation Success(string expression, FletValue value, string? typeName) =>
        new(new FletDebugVariable(expression, value, typeName, expression), null, value)
        {
            Preview = FletValuePreview.Format(FletValuePreview.FromValue(value))
        };

    internal static FletDebugEvaluation Failure(string error, int line = 1, int column = 1) =>
        new(null, error, FletValue.Null) { ErrorLine = line, ErrorColumn = column };
}
