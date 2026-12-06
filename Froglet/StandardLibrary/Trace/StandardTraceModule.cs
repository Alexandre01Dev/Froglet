using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Trace;

/// <summary>
/// Where <c>std.trace</c> sends what a program marks, measures and reports: the engine's black box (FrogEngine's
/// <c>FrogTrace</c>, LilyFrame's host natively), a test's recorder. A host installs one on
/// <see cref="StandardTraceModule"/>; without one every call does nothing and <c>report</c> answers false.
/// </summary>
/// <remarks>
/// Calls come from the thread running the Froglet code. A sink that throws does not stop the program: tracing never
/// fails a script, so the module drops the exception. Bounds are the sink's own (LilyFrame's host cuts names to 120
/// bytes, details to 1000, and keeps at most 64 measures open).
/// </remarks>
public interface IFletTraceSink
{
    /// <summary>A named instant, with a detail (empty when the program gave none).</summary>
    void Mark(string name, string detail);

    /// <summary>A named phase starts; it ends at the matching <see cref="EndMeasure"/>, measures nest.</summary>
    void BeginMeasure(string name);

    /// <summary>The innermost open phase ends. Called on every way out of the measured block, a failure included.</summary>
    void EndMeasure();

    /// <summary>Asks for a black box report now, with the program's reason; answers whether one is being written.</summary>
    bool Report(string reason);

    /// <summary>A number at this instant, under a name (the black box's counter, a profiler's plot). Does nothing by default.</summary>
    /// <example><c>trace.plot("farthest", 64.32);</c> calls <c>Plot("farthest", 64.32)</c>; an Int is given as a Float.</example>
    void Plot(string name, double value)
    {
    }

    /// <summary>
    /// A frame ends here: the main frame when <paramref name="name"/> is empty, else a frame set of that name. Does
    /// nothing by default (an engine marks its own frames).
    /// </summary>
    /// <example><c>trace.frame();</c> calls <c>Frame("")</c>; <c>trace.frame("physics");</c> calls <c>Frame("physics")</c>.</example>
    void Frame(string name)
    {
    }
}

/// <summary>The names and host operations of <c>std.trace</c>, shared by the module, the C backend and the web build.</summary>
public static class TraceApi
{
    /// <summary>The module's name: <c>include std.trace as trace;</c>.</summary>
    public const string ModuleName = "std.trace";

    /// <summary>The native the compiler calls before a measured block (FletTraceSynthesis).</summary>
    public const string BeginName = "__measureBegin";

    /// <summary>The native the compiler calls on every way out of a measured block (FletTraceSynthesis).</summary>
    public const string EndName = "__measureEnd";

    /// <summary>A page host's operation for <c>mark</c>: <c>text</c> the name, <c>text2</c> the detail.</summary>
    public const int OpMark = 180;

    /// <summary>A page host's operation that opens a measure: <c>text</c> the name.</summary>
    public const int OpMeasureBegin = 181;

    /// <summary>A page host's operation that ends the innermost open measure (one without a begin ends nothing).</summary>
    public const int OpMeasureEnd = 182;

    /// <summary>A page host's operation for <c>report</c>: <c>text</c> the reason; its answer's value is the Bool.</summary>
    public const int OpReport = 183;

    /// <summary>The most measures the native runtime keeps open at once, as LilyFrame's host does; deeper ones are not sent.</summary>
    public const int MaxOpenMeasures = 64;

    /// <summary><c>trace.measure</c> reached other than as a direct call (as a function value): it cannot run its block.</summary>
    public const string MeasureNotCalledCode = "FLET3307";
}

/// <summary>
/// <c>std.trace</c>: a program names instants (<c>trace.mark</c>) and phases (<c>trace.measure</c>) in the engine's
/// black box, records numbers (<c>trace.plot</c>) and frames (<c>trace.frame</c>), and asks for a report
/// (<c>trace.report</c>), on every backend. An instrumented native program (<c>frog diagnose</c>) gives them to Tracy. The virtual machine sends them to the
/// <see cref="IFletTraceSink"/> its host installs; a native library (<c>frog build --lib</c>) to the page host it is
/// attached to (operations 180 to 183, c-abi.md); a web build to the browser's <c>performance</c> marks and measures.
/// </summary>
/// <remarks>
/// <c>trace.measure(name, fun() { … })</c> runs the block between a begin and an end that is reached on every way
/// out of it — a <c>return</c>, a failure: the compiler writes it as a function with a <c>defer</c>
/// (FletTraceSynthesis), so the virtual machine, the IL and C backends all keep that guarantee.
/// </remarks>
/// <example>
/// A game loop that names its phases, plots a number and marks its frames (the whole program is
/// <c>Examples/Froglet/tracy/diagnose.flet</c>; <c>frog diagnose</c> captures it, <c>read_trace.py</c> next to it
/// reads the capture back):
/// <code>
/// include std.trace as trace;
///
/// trace.mark("start", "40 frames");            // a message: "start: 40 frames"
/// for (frame in 0..40) {
///     trace.measure("simulate", fun() {        // a named zone around the block
///         trace.plot("farthest", step(particles, 0.016));   // a number over time
///     });
///     trace.frame();                           // the frame ends here
/// }
/// trace.frame("physics");                      // a frame set of its own, by name
/// </code>
/// </example>
public sealed class StandardTraceModule : IFletModule
{
    private IFletTraceSink? _sink;

    /// <summary>Creates the module with a sink, or none (every call does nothing, <c>report</c> answers false).</summary>
    public StandardTraceModule(IFletTraceSink? sink = null) => _sink = sink;

    /// <summary>Where calls go; a host may install or remove it at any time.</summary>
    public IFletTraceSink? Sink
    {
        get => Volatile.Read(ref _sink);
        set => Volatile.Write(ref _sink, value);
    }

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(TraceApi.ModuleName, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("mark", 1, 2, Mark, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Marks a named instant in the engine's black box, with an optional detail.",
                FletTypeFacts.Void,
                [
                    new FletNativeParameterInfo("name", FletTypeFacts.String, false, "What happened (120 bytes are kept)."),
                    new FletNativeParameterInfo("detail", FletTypeFacts.String, true, "More about it (1000 bytes are kept).")
                ]));
        module.NativeFunction("measure", 2, 2, MeasureAsValue, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Runs body, a fun(): Void, as a named phase of the engine's black box; the phase ends on every way out " +
                "of it, a return or a failure included. Only the body's synchronous part is measured.",
                FletTypeFacts.Void,
                [
                    new FletNativeParameterInfo("name", FletTypeFacts.String, false, "The phase's name."),
                    new FletNativeParameterInfo("body", FletTypeFacts.Any, false, "The block to run, a fun(): Void.")
                ]));
        module.NativeFunction("report", 1, 1, Report, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Asks the engine for a black box report now; answers whether one is being written (false without a black box).",
                FletTypeFacts.Bool,
                [new FletNativeParameterInfo("reason", FletTypeFacts.String, false, "Why, written in the report.")]));
        module.NativeFunction("plot", 2, 2, Plot, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Records a number at this instant under a name: a counter of the engine's black box, a plot in Tracy.",
                FletTypeFacts.Void,
                [
                    new FletNativeParameterInfo("name", FletTypeFacts.String, false, "The plot's name (120 bytes are kept)."),
                    new FletNativeParameterInfo("value", FletTypeFacts.Float, false, "The value now.")
                ]));
        module.NativeFunction("frame", 0, 1, Frame, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Marks the end of a frame for a profiler: the main frame, or a frame set of its own when named.",
                FletTypeFacts.Void,
                [new FletNativeParameterInfo("name", FletTypeFacts.String, true, "A frame set's name; the main frame without one.")]));
        module.NativeFunction(TraceApi.BeginName, 1, 1, Begin, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("trace.measure's start, written by the compiler.", FletTypeFacts.Void,
                [new FletNativeParameterInfo("name", FletTypeFacts.String)]));
        module.NativeFunction(TraceApi.EndName, 0, 0, End, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("trace.measure's end, written by the compiler.", FletTypeFacts.Void, []));
    }

    private static string Text(FletValue value) => value.Kind == FletValueKind.String ? value.AsString() : value.ToString();

    private FletCallResult Mark(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Sink is { } sink)
        {
            string name = Text(arguments[0]);
            string detail = arguments.Length > 1 ? Text(arguments[1]) : "";
            Guard(() => sink.Mark(name, detail));
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult Begin(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Sink is { } sink)
        {
            string name = Text(arguments[0]);
            Guard(() => sink.BeginMeasure(name));
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult End(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Sink is { } sink)
            Guard(sink.EndMeasure);
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult Report(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        bool written = false;
        if (Sink is { } sink)
        {
            string reason = Text(arguments[0]);
            Guard(() => written = sink.Report(reason));
        }
        return FletCallResult.Success(FletValue.FromBoolean(written));
    }

    private FletCallResult Plot(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Sink is { } sink && arguments[1].Kind is (FletValueKind.Integer or FletValueKind.Float))
        {
            double value = arguments[1].AsFloat();
            string name = Text(arguments[0]);
            Guard(() => sink.Plot(name, value));
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private FletCallResult Frame(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Sink is { } sink)
        {
            string name = arguments.Length > 0 ? Text(arguments[0]) : "";
            Guard(() => sink.Frame(name));
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult MeasureAsValue(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Failure(TraceApi.MeasureNotCalledCode,
            "trace.measure runs its block only when it is called by name: trace.measure(\"phase\", fun() { ... }).");

    /// <summary>Tracing never fails a program: a sink's exception is dropped.</summary>
    private static void Guard(Action call)
    {
        try
        {
            call();
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            // Dropped on purpose: see the remarks of IFletTraceSink.
        }
    }
}
