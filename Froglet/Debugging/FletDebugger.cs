using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Debugging;

/// <summary>Why a debugged program stopped.</summary>
public enum FletStopReason
{
    /// <summary>Stopped before the first statement, as the launch asked.</summary>
    Entry,
    /// <summary>A breakpoint was reached.</summary>
    Breakpoint,
    /// <summary>A step (in, over or out) completed.</summary>
    Step,
    /// <summary>The user asked to pause.</summary>
    Pause,
    /// <summary>A runtime error was raised; <see cref="FletDebugStop.Error"/> says which.</summary>
    Error
}

/// <summary>A breakpoint to set on a source line.</summary>
/// <param name="Line">One-based line.</param>
/// <param name="Condition">An expression; the program stops only when it is true.</param>
/// <param name="HitCondition">A hit count such as <c>3</c>, <c>&gt;= 3</c> or <c>% 2</c>.</param>
/// <param name="LogMessage">Prints this message instead of stopping; <c>{expression}</c> parts are evaluated.</param>
public sealed record FletBreakpointRequest(
    int Line,
    string? Condition = null,
    string? HitCondition = null,
    string? LogMessage = null);

/// <summary>Where a requested breakpoint ended up.</summary>
/// <param name="Id">Stable identifier, reported when the breakpoint is hit.</param>
/// <param name="Verified">Whether the line holds a statement the program can stop on.</param>
/// <param name="Line">The line the breakpoint was moved to (the next line with a statement), when verified.</param>
/// <param name="Message">Why the breakpoint is not verified, for the user.</param>
public sealed record FletBreakpointResult(int Id, bool Verified, int? Line, string? Message);

/// <summary>
/// Breakpoints, stepping, pausing and stops on errors for one <see cref="FletVirtualMachine"/>.
/// </summary>
/// <remarks>
/// <para>
/// The machine calls the debugger on its own thread before each instruction. When the program stops, that thread
/// waits inside the debugger until <see cref="Continue"/>, a step or <see cref="Terminate"/> is called from another
/// thread; meanwhile the stop's frames and variables can be read from that other thread, because nothing else runs
/// Froglet code. A stop's frames are valid only until the program resumes.
/// </para>
/// <para>
/// Stops happen at statement starts (<see cref="FletSequencePoint"/>), never in the middle of an expression, except
/// for errors, which stop exactly where they were raised.
/// </para>
/// </remarks>
public sealed class FletDebugger
{
    private readonly object _gate = new();
    private readonly FletDebugInfo _info;
    private readonly Dictionary<int, List<BoundBreakpoint>> _breakpointsBySource = [];
    private volatile BoundBreakpoint[]?[] _breakpointsByInstruction;
    private int _nextBreakpointId = 1;
    private FletVirtualMachine? _machine;

    // Owned by the machine's thread.
    private int[] _lastInstructionAtDepth = new int[64];
    private int[] _lastLineAtDepth = new int[64];
    private int[] _lastSourceAtDepth = new int[64];
    private int _previousDepth = -1;
    private StepMode _stepMode;
    private int _stepDepth;
    private int _stepLine;
    private int _stepSource;
    private bool _stepFrameReturned;
    private bool _entryPending;

    // Shared between threads.
    private volatile bool _pauseRequested;
    private volatile bool _terminateRequested;
    private ResumeKind? _resume;
    private FletDebugStop? _currentStop;
    private int _stopGeneration;

    /// <summary>Creates a debugger for a compiled module.</summary>
    public FletDebugger(BytecodeModule module)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
        _info = module.DebugInfo;
        _breakpointsByInstruction = new BoundBreakpoint[]?[module.Instructions.Count];
        Array.Fill(_lastInstructionAtDepth, -1);
    }

    /// <summary>The module this debugger understands.</summary>
    public BytecodeModule Module { get; }

    /// <summary>Stop when an error is raised that no <c>catch</c> handles. On by default.</summary>
    public bool BreakOnUncaughtErrors { get; set; } = true;

    /// <summary>Stop when an error is raised even if a <c>catch</c> will handle it.</summary>
    public bool BreakOnCaughtErrors { get; set; }

    /// <summary>
    /// Raised on the machine's thread when the program stops. The thread then waits for a resume call, so a
    /// handler should hand the stop to another thread rather than resume from inside the handler.
    /// </summary>
    public event Action<FletDebugStop>? Stopped;

    /// <summary>Raised with the text of a log point (a breakpoint with a log message), or a breakpoint problem.</summary>
    public event Action<string>? Output;

    /// <summary>
    /// Raised on the machine's thread when a breakpoint's state changes after it was set: its condition could not be
    /// evaluated at a hit (the breakpoint becomes unverified, with the reason as its message, and does not stop), or
    /// it could again. Raised once per change, not once per hit.
    /// </summary>
    public event Action<FletBreakpointResult>? BreakpointChanged;

    /// <summary>Whether the program is stopped and waiting.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return _currentStop is not null;
        }
    }

    /// <summary>The stop the program is waiting in, or null while it runs.</summary>
    public FletDebugStop? CurrentStop
    {
        get
        {
            lock (_gate)
                return _currentStop;
        }
    }

    /// <summary>Stop before the first statement the program runs.</summary>
    public void StopOnEntry() => _entryPending = true;

    /// <summary>Replaces every breakpoint of one source file.</summary>
    /// <param name="sourcePath">The file, as the module compiled it; compared as a full path.</param>
    /// <param name="requests">The lines to break on.</param>
    public IReadOnlyList<FletBreakpointResult> SetBreakpoints(string sourcePath, IReadOnlyList<FletBreakpointRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentNullException.ThrowIfNull(requests);
        int sourceIndex = FindSource(sourcePath);
        List<FletBreakpointResult> results = [];
        lock (_gate)
        {
            List<BoundBreakpoint> bound = [];
            foreach (FletBreakpointRequest request in requests)
            {
                int id = _nextBreakpointId++;
                if (sourceIndex < 0)
                {
                    results.Add(new FletBreakpointResult(id, false, null,
                        "This file is not part of the program being debugged."));
                    continue;
                }

                if (!TryBindLine(sourceIndex, request.Line, out int line, out int[] instructions))
                {
                    results.Add(new FletBreakpointResult(id, false, null,
                        "No executable statement on this line or after it."));
                    continue;
                }

                // A condition that is not even an expression would never stop the program: refuse it now, visibly.
                if (!string.IsNullOrWhiteSpace(request.Condition) &&
                    FletDebugExpressionEvaluator.Check(request.Condition) is { } conditionProblem)
                {
                    results.Add(new FletBreakpointResult(id, false, line,
                        $"Breakpoint condition '{request.Condition.Trim()}' is invalid: {conditionProblem}"));
                    continue;
                }

                string? hitProblem = null;
                HitCondition? hitCondition = null;
                if (!string.IsNullOrWhiteSpace(request.HitCondition) &&
                    !HitCondition.TryParse(request.HitCondition, out hitCondition))
                {
                    hitProblem = $"Unreadable hit condition '{request.HitCondition}'.";
                }

                bound.Add(new BoundBreakpoint(
                    id,
                    sourceIndex,
                    line,
                    instructions,
                    string.IsNullOrWhiteSpace(request.Condition) ? null : request.Condition,
                    hitCondition,
                    string.IsNullOrEmpty(request.LogMessage) ? null : request.LogMessage));
                results.Add(new FletBreakpointResult(id, hitProblem is null, line, hitProblem));
            }

            _breakpointsBySource[sourceIndex] = bound;
            PublishBreakpoints();
        }

        return results;
    }

    /// <summary>Resumes until the next breakpoint, error or pause.</summary>
    public void Continue() => Resume(ResumeKind.Continue);

    /// <summary>Runs to the next statement, entering calls.</summary>
    public void StepIn() => Resume(ResumeKind.StepIn);

    /// <summary>Runs to the next statement of the current function, or of its caller once it returns.</summary>
    public void StepOver() => Resume(ResumeKind.StepOver);

    /// <summary>Runs until the current function returns to its caller.</summary>
    public void StepOut() => Resume(ResumeKind.StepOut);

    /// <summary>Asks the running program to stop at its next statement.</summary>
    public void Pause() => _pauseRequested = true;

    /// <summary>
    /// Ends the program: a stopped program resumes only to be aborted, a running one is aborted before its next
    /// instruction. The machine's execution then throws <see cref="FletDebugTerminatedException"/>.
    /// </summary>
    public void Terminate()
    {
        _terminateRequested = true;
        Resume(ResumeKind.Terminate);
    }

    internal void Attach(FletVirtualMachine machine) => _machine = machine;

    internal void Detach(FletVirtualMachine machine)
    {
        if (ReferenceEquals(_machine, machine))
            _machine = null;
    }

    internal FletVirtualMachine Machine =>
        _machine ?? throw new InvalidOperationException("The debugger is not attached to a Froglet VM.");

    internal FletDebugInfo Info => _info;

    internal bool IsCurrent(int generation)
    {
        lock (_gate)
            return _currentStop is not null && _stopGeneration == generation;
    }

    internal void RaiseOutput(string text) => Output?.Invoke(text);

    internal void OnExecutionStarted()
    {
        _previousDepth = -1;
        Array.Fill(_lastInstructionAtDepth, -1);
        Array.Fill(_lastLineAtDepth, 0);
    }

    internal void OnExecutionEnded()
    {
        // A step that leaves the last frame of an execution has nowhere left to land in it: the next Froglet code
        // that runs (an event handler, the project's startup function) is where the user expects to arrive.
        if (_stepMode != StepMode.None)
        {
            _stepMode = StepMode.In;
            _stepDepth = 0;
            _stepFrameReturned = true;
        }
    }

    internal void OnInstruction(int instruction, int depth)
    {
        if (_terminateRequested)
            throw new FletDebugTerminatedException();

        EnsureDepth(depth);
        _lastInstructionAtDepth[depth] = instruction;
        if (depth > _previousDepth)
        {
            for (int entered = Math.Max(_previousDepth + 1, 0); entered <= depth; entered++)
                _lastLineAtDepth[entered] = 0;
        }
        _previousDepth = depth;

        if (_stepMode != StepMode.None && depth < _stepDepth)
        {
            _stepDepth = depth;
            _stepFrameReturned = true;
        }

        if (!_info.TryGetSequencePointAt(instruction, out FletSequencePoint point))
            return;

        bool entersLine = _lastLineAtDepth[depth] != point.Line || _lastSourceAtDepth[depth] != point.SourceIndex;
        _lastLineAtDepth[depth] = point.Line;
        _lastSourceAtDepth[depth] = point.SourceIndex;

        if (_pauseRequested)
        {
            _pauseRequested = false;
            Stop(FletStopReason.Pause, instruction, depth, null, null, []);
            return;
        }

        if (_entryPending)
        {
            _entryPending = false;
            Stop(FletStopReason.Entry, instruction, depth, null, null, []);
            return;
        }

        if (entersLine && _breakpointsByInstruction[instruction] is { } breakpoints &&
            ShouldBreak(breakpoints, instruction, depth, out int[] hitIds))
        {
            Stop(FletStopReason.Breakpoint, instruction, depth, null, null, hitIds);
            return;
        }

        if (_stepMode != StepMode.None && StepCompletes(point, depth))
            Stop(FletStopReason.Step, instruction, depth, null, null, []);
    }

    internal void OnError(FletRuntimeError error, int instruction, bool isCaught, FletValue? value = null)
    {
        if (_terminateRequested)
            throw new FletDebugTerminatedException();
        if (isCaught ? !BreakOnCaughtErrors : !BreakOnUncaughtErrors)
            return;

        int depth = _machine?.DebugCallDepth ?? 0;
        EnsureDepth(depth);
        _lastInstructionAtDepth[depth] = instruction;
        Stop(FletStopReason.Error, instruction, depth, error, value, []);
    }

    private bool StepCompletes(FletSequencePoint point, int depth)
    {
        bool otherLine = point.Line != _stepLine || point.SourceIndex != _stepSource;
        return _stepMode switch
        {
            StepMode.In => _stepFrameReturned || depth > _stepDepth || otherLine,
            StepMode.Over => depth <= _stepDepth && (_stepFrameReturned || otherLine),
            StepMode.Out => _stepFrameReturned && depth <= _stepDepth,
            _ => false
        };
    }

    private bool ShouldBreak(BoundBreakpoint[] breakpoints, int instruction, int depth, out int[] hitIds)
    {
        List<int> hits = [];
        foreach (BoundBreakpoint breakpoint in breakpoints)
        {
            if (breakpoint.Condition is { } condition)
            {
                FletDebugEvaluation result = EvaluateAt(instruction, depth, condition);
                if (!result.IsSuccess)
                {
                    // Neither stop (the condition did not say yes) nor stay silent: report it once per new reason.
                    string problem = $"Breakpoint condition '{condition}' on line {breakpoint.Line} could not be " +
                        $"evaluated: {result.Error}";
                    if (breakpoint.ConditionProblem != problem)
                    {
                        breakpoint.ConditionProblem = problem;
                        BreakpointChanged?.Invoke(new FletBreakpointResult(breakpoint.Id, false, breakpoint.Line, problem));
                    }
                    continue;
                }

                if (breakpoint.ConditionProblem is not null)
                {
                    breakpoint.ConditionProblem = null;
                    BreakpointChanged?.Invoke(new FletBreakpointResult(breakpoint.Id, true, breakpoint.Line, null));
                }

                if (!result.RawValue.IsTruthy())
                    continue;
            }

            breakpoint.HitCount++;
            if (breakpoint.HitCondition is { } hitCondition && !hitCondition.IsMet(breakpoint.HitCount))
                continue;

            if (breakpoint.LogMessage is { } message)
            {
                Output?.Invoke(FormatLogMessage(message, instruction, depth) + "\n");
                continue;
            }

            hits.Add(breakpoint.Id);
        }

        hitIds = hits.ToArray();
        return hitIds.Length > 0;
    }

    private string FormatLogMessage(string message, int instruction, int depth)
    {
        System.Text.StringBuilder text = new();
        int index = 0;
        while (index < message.Length)
        {
            int open = message.IndexOf('{', index);
            if (open < 0)
            {
                text.Append(message, index, message.Length - index);
                break;
            }

            int close = message.IndexOf('}', open + 1);
            if (close < 0)
            {
                text.Append(message, index, message.Length - index);
                break;
            }

            text.Append(message, index, open - index);
            FletDebugEvaluation result = EvaluateAt(instruction, depth, message[(open + 1)..close]);
            text.Append(result.IsSuccess ? result.Value!.Value : $"<{result.Error}>");
            index = close + 1;
        }

        return text.ToString();
    }

    private FletDebugEvaluation EvaluateAt(int instruction, int depth, string expression)
    {
        FletDebugStop probe = CreateStop(FletStopReason.Breakpoint, instruction, depth, null, null, [], generation: -1);
        return probe.Frames[0].EvaluateUnchecked(expression);
    }

    private void Stop(
        FletStopReason reason,
        int instruction,
        int depth,
        FletRuntimeError? error,
        FletValue? errorValue,
        int[] hitBreakpointIds)
    {
        _stepMode = StepMode.None;
        FletDebugStop stop;
        lock (_gate)
        {
            _stopGeneration++;
            stop = CreateStop(reason, instruction, depth, error, errorValue, hitBreakpointIds, _stopGeneration);
            _currentStop = stop;
            _resume = null;
        }

        Stopped?.Invoke(stop);

        ResumeKind resume;
        lock (_gate)
        {
            while (_resume is null)
                Monitor.Wait(_gate);
            resume = _resume.Value;
            _resume = null;
            _currentStop = null;
        }

        if (resume == ResumeKind.Terminate || _terminateRequested)
            throw new FletDebugTerminatedException();

        FletDebugFrame top = stop.Frames[0];
        _stepDepth = depth;
        _stepLine = top.Line;
        _stepSource = top.SourceIndex;
        _stepFrameReturned = false;
        _stepMode = resume switch
        {
            ResumeKind.StepIn => StepMode.In,
            ResumeKind.StepOver => StepMode.Over,
            ResumeKind.StepOut => StepMode.Out,
            _ => StepMode.None
        };
        if (_stepMode == StepMode.Out && depth == 0)
            _stepMode = StepMode.None;
    }

    private FletDebugStop CreateStop(
        FletStopReason reason,
        int instruction,
        int depth,
        FletRuntimeError? error,
        FletValue? errorValue,
        int[] hitBreakpointIds,
        int generation)
    {
        FletVirtualMachine machine = Machine;
        bool moduleBelow = depth == 0 || machine.GetDebugFrame(0).ReturnInstructionPointer >= 0;
        int moduleInstruction = !moduleBelow ? -1 : depth == 0 ? instruction : _lastInstructionAtDepth[0];
        List<FletDebugFrame> frames = [];
        for (int frameIndex = depth - 1; frameIndex >= 0; frameIndex--)
        {
            FletDebugFrameState state = machine.GetDebugFrame(frameIndex);
            int frameInstruction = frameIndex == depth - 1 ? instruction : _lastInstructionAtDepth[frameIndex + 1];
            frames.Add(new FletDebugFrame(this, generation, frames.Count, frameIndex, state.FunctionId,
                frameInstruction, moduleInstruction, isErrorLocation: frames.Count == 0 && error is not null));
        }

        if (moduleInstruction >= 0)
        {
            frames.Add(new FletDebugFrame(this, generation, frames.Count, -1, FletDebugInfo.ModuleInitializer,
                moduleInstruction, moduleInstruction, isErrorLocation: frames.Count == 0 && error is not null));
        }

        return new FletDebugStop(reason, error, errorValue, frames, hitBreakpointIds, generation);
    }

    private void Resume(ResumeKind kind)
    {
        lock (_gate)
        {
            if (_currentStop is null)
                return;
            _resume = kind;
            Monitor.PulseAll(_gate);
        }
    }

    private void EnsureDepth(int depth)
    {
        if (depth < _lastInstructionAtDepth.Length)
            return;

        int size = _lastInstructionAtDepth.Length;
        while (size <= depth)
            size *= 2;
        int previous = _lastInstructionAtDepth.Length;
        Array.Resize(ref _lastInstructionAtDepth, size);
        Array.Resize(ref _lastLineAtDepth, size);
        Array.Resize(ref _lastSourceAtDepth, size);
        Array.Fill(_lastInstructionAtDepth, -1, previous, size - previous);
    }

    private int FindSource(string sourcePath)
    {
        string wanted = Normalize(sourcePath);
        for (int index = 0; index < Module.Sources.Count; index++)
        {
            if (string.Equals(Normalize(Module.Sources[index].FilePath), wanted, PathComparison))
                return index;
        }

        return -1;
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    // A line without a statement (blank, a comment, a function header) moves to the next line that has one, as
    // every debugger does. Each copy of the statement's code is a target: a finally block compiled at several exits
    // has several.
    private bool TryBindLine(int sourceIndex, int requestedLine, out int line, out int[] instructions)
    {
        int bestLine = int.MaxValue;
        foreach (FletSequencePoint point in _info.SequencePoints)
        {
            if (point.SourceIndex == sourceIndex && point.Line >= requestedLine && point.Line < bestLine)
                bestLine = point.Line;
        }

        if (bestLine == int.MaxValue)
        {
            line = 0;
            instructions = [];
            return false;
        }

        line = bestLine;
        instructions = _info.SequencePoints
            .Where(point => point.SourceIndex == sourceIndex && point.Line == bestLine)
            .Select(point => point.Instruction)
            .ToArray();
        return true;
    }

    private void PublishBreakpoints()
    {
        BoundBreakpoint[]?[] table = new BoundBreakpoint[]?[Module.Instructions.Count];
        foreach (BoundBreakpoint breakpoint in _breakpointsBySource.Values.SelectMany(list => list))
        {
            foreach (int instruction in breakpoint.Instructions)
            {
                if ((uint)instruction >= (uint)table.Length)
                    continue;
                table[instruction] = table[instruction] is { } existing ? [.. existing, breakpoint] : [breakpoint];
            }
        }

        _breakpointsByInstruction = table;
    }

    private enum StepMode : byte
    {
        None,
        In,
        Over,
        Out
    }

    private enum ResumeKind : byte
    {
        Continue,
        StepIn,
        StepOver,
        StepOut,
        Terminate
    }

    private sealed class BoundBreakpoint(
        int id,
        int sourceIndex,
        int line,
        int[] instructions,
        string? condition,
        HitCondition? hitCondition,
        string? logMessage)
    {
        public int Id { get; } = id;
        public int SourceIndex { get; } = sourceIndex;
        public int Line { get; } = line;
        public int[] Instructions { get; } = instructions;
        public string? Condition { get; } = condition;
        public HitCondition? HitCondition { get; } = hitCondition;
        public string? LogMessage { get; } = logMessage;
        public int HitCount { get; set; }
        public string? ConditionProblem { get; set; }
    }

    private sealed class HitCondition(string comparison, long count)
    {
        public bool IsMet(int hits) => comparison switch
        {
            "==" => hits == count,
            ">=" => hits >= count,
            ">" => hits > count,
            "<=" => hits <= count,
            "<" => hits < count,
            "%" => count > 0 && hits % count == 0,
            _ => false
        };

        public static bool TryParse(string text, out HitCondition? condition)
        {
            string trimmed = text.Trim();
            string comparison = "==";
            foreach (string candidate in new[] { ">=", "<=", "==", ">", "<", "%" })
            {
                if (trimmed.StartsWith(candidate, StringComparison.Ordinal))
                {
                    comparison = candidate;
                    trimmed = trimmed[candidate.Length..].Trim();
                    break;
                }
            }

            if (long.TryParse(trimmed, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out long count) && count >= 0)
            {
                condition = new HitCondition(comparison, count);
                return true;
            }

            condition = null;
            return false;
        }
    }
}

/// <summary>Thrown out of a debugged execution when the debugger terminates the program.</summary>
public sealed class FletDebugTerminatedException()
    : Exception("The Froglet program was terminated by the debugger.");
