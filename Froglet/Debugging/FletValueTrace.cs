using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Debugging;

/// <summary>How much a <see cref="FletValueTrace"/> keeps: a loop that runs a million times keeps its count only.</summary>
/// <param name="MaxEntries">Distinct (line, variable) pairs; past it, new ones are dropped and the trace says so.</param>
/// <param name="MaxValuesPerEntry">The successive values kept for one pair (the first ones); its count goes on.</param>
/// <param name="MaxChars">Characters of all kept values together; past it, values stop being kept, counts go on.</param>
/// <param name="ValueChars">Characters of one value as shown, at least 2; a longer one is cut and ends with "…".</param>
public sealed record FletValueTraceLimits(
    int MaxEntries = 400,
    int MaxValuesPerEntry = 50,
    int MaxChars = 256 * 1024,
    int ValueChars = 60)
{
    /// <summary>The limits a playground uses.</summary>
    public static FletValueTraceLimits Default { get; } = new();
}

/// <summary>What one line did to one variable, or what its expression computed, over a whole run.</summary>
/// <param name="Line">One-based line of the statement.</param>
/// <param name="Name">The variable, or null for the value of the line's expression.</param>
/// <param name="Count">How many times the line produced it (a loop: the number of passes).</param>
/// <param name="Last">The last value, as shown (at most <see cref="FletValueTraceLimits.ValueChars"/> characters, the last one "…" when cut).</param>
/// <param name="Values">The first values, in order, as shown.</param>
/// <param name="MoreValues">Whether values were produced that <paramref name="Values"/> does not hold.</param>
public sealed record FletTracedValue(int Line, string? Name, long Count, string Last, IReadOnlyList<string> Values, bool MoreValues);

/// <summary>
/// The values a program's lines compute, recorded while it runs, for a playground to show at the end of each line:
/// what each variable receives (<c>i = 9 ×10</c>), or, on a line that assigns none, what its expression computed (the
/// argument of a <c>print</c>). It reads <see cref="FletDebugInfo.ValuePoints"/>: the compiler says where each value
/// sits on the stack, nothing is guessed from the output. Bounded by <see cref="FletValueTraceLimits"/>.
/// </summary>
/// <remarks>
/// A trace is attached to a <see cref="FletVirtualMachine"/> (<see cref="Start"/>): only the instructions it watches
/// leave the machine's fast path, so a traced program runs nearly as fast as an untraced one. It reads the stack only;
/// it calls nothing, so it can change neither the program's output nor its instruction count.
/// </remarks>
public sealed class FletValueTrace
{
    private readonly FletValuePoint[] _points;
    private readonly int[] _pointByInstruction;
    private readonly Dictionary<(int Line, string? Name), Entry> _entries = [];
    private FletValue[] _argument = new FletValue[64];
    private int[] _argumentFor = new int[64];
    private readonly bool[] _watched;
    private FletVirtualMachine? _machine;
    private long _chars;

    /// <summary>Creates a trace of the lines of one source of <paramref name="module"/> (all sources when negative).</summary>
    public FletValueTrace(BytecodeModule module, int sourceIndex, FletValueTraceLimits? limits = null)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
        Limits = limits ?? FletValueTraceLimits.Default;
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.MaxEntries, 0, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.MaxValuesPerEntry, 0, nameof(limits));
        ArgumentOutOfRangeException.ThrowIfLessThan(Limits.ValueChars, 2, nameof(limits));
        _points = module.DebugInfo.ValuePoints
            .Where(point => sourceIndex < 0 || point.SourceIndex == sourceIndex)
            .ToArray();
        _pointByInstruction = new int[module.Instructions.Count];
        _watched = new bool[module.Instructions.Count];
        Array.Fill(_pointByInstruction, -1);
        for (int index = 0; index < _points.Length; index++)
        {
            if ((uint)_points[index].Instruction < (uint)_pointByInstruction.Length)
            {
                _pointByInstruction[_points[index].Instruction] = index;
                _watched[_points[index].Instruction] = true;
            }
        }
        Array.Fill(_argumentFor, -1);
    }

    /// <summary>The module traced.</summary>
    public BytecodeModule Module { get; }

    /// <summary>The bounds.</summary>
    public FletValueTraceLimits Limits { get; }

    /// <summary>Whether a (line, variable) pair was dropped for want of room (<see cref="FletValueTraceLimits.MaxEntries"/>).</summary>
    public bool Truncated { get; private set; }

    /// <summary>
    /// Creates a trace of one source of <paramref name="machine"/>'s module (all sources when negative) and attaches
    /// it to the machine, which must not be running and must have no trace yet.
    /// </summary>
    public static FletValueTrace Start(FletVirtualMachine machine, int sourceIndex, FletValueTraceLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(machine);
        FletValueTrace trace = new(machine.DebugModule, sourceIndex, limits);
        machine.AttachValueTrace(trace);
        return trace;
    }

    /// <summary>What was recorded, by line, then in the order the line first produced each value.</summary>
    public IReadOnlyList<FletTracedValue> Entries() => _entries.Values
        .OrderBy(entry => entry.Line)
        .ThenBy(entry => entry.Order)
        .Select(entry => new FletTracedValue(
            entry.Line,
            entry.Name,
            entry.Count,
            entry.LastText ?? Show(entry.LastValue),
            entry.Values.ToArray(),
            entry.MoreValues))
        .ToArray();

    /// <summary>The instructions the machine reports to this trace, before they run.</summary>
    internal bool[] Watched => _watched;

    internal void Attach(FletVirtualMachine machine) => _machine = machine;

    // On the machine's thread, before the instruction runs.
    internal void OnInstruction(int instruction, int depth)
    {
        if ((uint)instruction >= (uint)_pointByInstruction.Length || _pointByInstruction[instruction] is not (var index and >= 0))
            return;
        FletValuePoint point = _points[index];
        FletValue value = _machine!.PeekDebugStack();
        EnsureDepth(depth);
        switch (point.Kind)
        {
            case FletValuePointKind.Argument:
                _argument[depth] = value;
                _argumentFor[depth] = point.ResultInstruction;
                return;
            case FletValuePointKind.Result:
                // A call that returned nothing stands for its argument: print(field(...)) shows what field returned.
                if (_argumentFor[depth] == instruction)
                {
                    if (value.Kind == FletValueKind.Null)
                        value = _argument[depth];
                    _argumentFor[depth] = -1;
                    _argument[depth] = FletValue.Null;
                }
                Record(point.Line, null, value);
                return;
            default:
                Record(point.Line, point.Name, value);
                return;
        }
    }

    private void Record(int line, string? name, FletValue value)
    {
        if (!_entries.TryGetValue((line, name), out Entry? entry))
        {
            if (_entries.Count >= Limits.MaxEntries)
            {
                Truncated = true;
                return;
            }
            entry = new Entry(line, name, _entries.Count);
            _entries.Add((line, name), entry);
        }

        entry.Count++;
        if (entry.Values.Count < Limits.MaxValuesPerEntry && _chars < Limits.MaxChars)
        {
            string text = Show(value);
            entry.Values.Add(text);
            _chars += text.Length;
            entry.LastText = text;
            entry.LastValue = FletValue.Null;
            return;
        }

        entry.MoreValues = true;
        // A value that cannot change is shown once, at the end; a list or an object is shown as it is now.
        if (IsImmutable(value))
        {
            entry.LastValue = value;
            entry.LastText = null;
        }
        else
        {
            entry.LastText = Show(value);
            entry.LastValue = FletValue.Null;
        }
    }

    private string Show(FletValue value)
    {
        // Formatted a little past the limit, so that a value cut here always ends with "…".
        string text = FletDebugValueFormatter.Format(value, Limits.ValueChars + 8);
        return text.Length <= Limits.ValueChars ? text : text[..(Limits.ValueChars - 1)] + "…";
    }

    private static bool IsImmutable(FletValue value) => value.Kind is
        FletValueKind.Null or FletValueKind.Bool or FletValueKind.Integer or FletValueKind.Float or FletValueKind.String;

    private void EnsureDepth(int depth)
    {
        if (depth < _argumentFor.Length)
            return;
        int previous = _argumentFor.Length;
        int size = previous;
        while (size <= depth)
            size *= 2;
        Array.Resize(ref _argument, size);
        Array.Resize(ref _argumentFor, size);
        Array.Fill(_argumentFor, -1, previous, size - previous);
    }

    private sealed class Entry(int line, string? name, int order)
    {
        public int Line { get; } = line;
        public string? Name { get; } = name;
        public int Order { get; } = order;
        public long Count { get; set; }
        public List<string> Values { get; } = [];
        public bool MoreValues { get; set; }
        public string? LastText { get; set; }
        public FletValue LastValue { get; set; }
    }
}
