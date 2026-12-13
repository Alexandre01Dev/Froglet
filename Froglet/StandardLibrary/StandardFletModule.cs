using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary;

public sealed class StandardFletModule : IFletModule
{
    private readonly TextWriter _output;
    private readonly bool _pure;

    /// <param name="output">Where print writes.</param>
    /// <param name="pure">
    /// Only what gives the same answer on every run: no clock (now, sleep, timers), no machine (cpuCount), no workers
    /// (threads). A froglet lowering runs on this (FletFrogletLowering), so that the same source lowers the same way.
    /// </param>
    public StandardFletModule(TextWriter? output = null, bool pure = false)
    {
        _pure = pure;
        // Workers print from their own threads (std.workers), so the writer is synchronised; Print holds its lock for a
        // whole line.
        _output = TextWriter.Synchronized(output ?? Console.Out);
    }

    public FletModuleInfo Info { get; } = new(
        "std",
        new Version(0, 1, 0),
        FletApiVersion.V1,
        "std.fleti");

    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction(
            "print",
            minimumArguments: 0,
            maximumArguments: int.MaxValue,
            Print,
            realTimeSafe: true,
            mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Writes values to the host output separated by spaces.",
                FletTypeFacts.Void,
                [new FletNativeParameterInfo("values", FletTypeFacts.Any, true, "Values to display.")],
                isVariadic: true));

        module.NativeFunction(
            "str",
            1,
            1,
            Stringify,
            realTimeSafe: false,
            mayAllocate: true,
            functionInterface: new FletNativeFunctionInterface(
                "Converts a value to its Froglet display String.",
                FletTypeFacts.String,
                [Parameter("value", FletTypeFacts.Any, "Value to convert.")]));

        RegisterGlobalFunctions(module, _pure);
        if (!_pure)
            RegisterClockFunctions(module);
        RegisterStringMembers(module);
        RegisterNumberMembers(module);
        RegisterListMembers(module);
        RegisterMapMembers(module);
        RegisterSetMembers(module);
        RegisterDequeMembers(module);
        RegisterPriorityQueueMembers(module);
        RegisterPersistentListMembers(module);
        RegisterPersistentMapMembers(module);
        RegisterSortedSetMembers(module);
        RegisterSortedMapMembers(module);
        RegisterSlotMapMembers(module);
        RegisterErrorMembers(module);
        RegisterFutureMembers(module);
        if (!_pure)
            Workers.StandardWorkers.Register(module);
    }

    // Future.resolved, Future.failed and Future.from are compiler built-ins (a type offers no statics through the
    // module builder); then and detach are members, so a receiver typed Any reaches them at runtime too. A
    // receiver statically typed Future<T> has its then compiled directly to the FutureThen opcode.
    private static void RegisterFutureMembers(FletModuleBuilder module)
    {
        module.NativeMethod(FletTypeFacts.Future, "then", 1, 1, FutureThen, false, true,
            Method(
                "Calls callback with this Future's Result<T, Error> once it completes. The callback is always queued " +
                "on the host scheduler, never run inline, even when the Future is already complete.",
                FletTypeFacts.Void,
                Parameter("callback", FletTypeFacts.Any, "A fun(Result<T, Error>): Void.")));
        module.NativeMethod(FletTypeFacts.Future, "detach", 0, 0, FutureDetach, true, false,
            Method(
                "Lets this Future run without awaiting it. Its failure is still reported as an unhandled error.",
                FletTypeFacts.Void));
        module.NativeMethod(FletTypeFacts.Future, "cancel", 0, 0, FutureCancel, true, false,
            Method(
                "Stops the host operation behind this pending Future, which then never completes; only a sleep can " +
                "be stopped today. Returns whether one was stopped.",
                FletTypeFacts.Bool));
    }

    /// <summary>
    /// <c>cpuCount()</c>: the logical cores, unless FROGLET_THREADS says how many threads the program may use, as
    /// DOTNET_PROCESSOR_COUNT does for .NET; std.parallel runs everything in sequence when it is 1.
    /// </summary>
    internal static int CpuCount() =>
        int.TryParse(Environment.GetEnvironmentVariable("FROGLET_THREADS"), out int threads) && threads > 0
            ? threads
            : Environment.ProcessorCount;

    private static FletCallResult FutureCancel(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsFuture().TryCancel()));

    /// <summary>
    /// The host clock (FROGLET_SPEC.md §10.3): <c>now</c> reads it and <c>sleep</c> waits on it. The clock is the
    /// host's choice (<see cref="FletHostBuilder.UseClock"/>), real time by default; the timers belong to the
    /// virtual machine that runs the program, which fires them on its scheduler.
    /// </summary>
    private static void RegisterClockFunctions(FletModuleBuilder module)
    {
        module.NativeFunction("now", 0, 0,
            (ref FletCallContext context, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromFloat(context.Host.Clock.Now.TotalSeconds)),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns the host clock's monotonic time: real time, or the virtual time of a test clock.",
                FletTypeFacts.Duration,
                []));

        module.NativeFunction("sleep", 1, 1,
            Sleep,
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Returns a Future that completes once duration has passed on the host clock; cancel() stops it.",
                FletTypeFacts.MakeFutureType(FletTypeFacts.Void),
                [Parameter("duration", FletTypeFacts.Duration, "How long to wait; zero or less waits for the next timer.")]));
    }

    private static FletCallResult Sleep(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletValue duration = arguments[0];
        if (duration.Kind is not (FletValueKind.Float or FletValueKind.Integer))
            return FletCallResult.Failure("FLET3002", "sleep needs a Duration such as 250ms.");
        double seconds = duration.AsFloat();
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
            return FletCallResult.Failure("FLET3002", "sleep needs a finite Duration.");
        if (context.Runtime is not IFletTimerRuntime runtime)
        {
            return FletCallResult.Failure("FLET2028",
                "sleep runs on a Froglet runtime that keeps timers: the virtual machine or a typed IL module.");
        }

        TimeSpan delay = seconds <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(seconds);
        return FletCallResult.Success(FletValue.FromFuture(runtime.StartTimer(delay)));
    }

    private static FletCallResult FutureThen(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletValue callback = arguments[1];
        // A virtual machine's closure names its machine; a typed IL closure has none, and its module's execution
        // context is the runtime of the call.
        IFletTimerRuntime? runtime = callback.Kind != FletValueKind.Function
            ? null
            : callback.AsClosure().Owner ?? context.Runtime as IFletTimerRuntime;
        if (runtime is null)
            return FletCallResult.Failure("FLET2028", "then needs a function of the runtime that runs it.");

        try
        {
            runtime.AttachContinuation(arguments[0].AsFuture(), callback);
        }
        catch (InvalidOperationException exception) when (exception.Message.StartsWith("FLET2028", StringComparison.Ordinal))
        {
            return FletCallResult.Failure("FLET2028", exception.Message["FLET2028: ".Length..]);
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult FutureDetach(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.Null);

    /// <summary>
    /// The globals of FROGLET_SPEC.md §13 beyond print and str. Their rules live in
    /// <see cref="FletStandardFunctions"/>, which typed IL calls too; the tag lets the compiler give
    /// <c>min</c>, <c>max</c> and <c>clamp</c> the promoted type of their arguments, and lower
    /// <c>panic</c> and <c>assert</c> to a throw.
    /// </summary>
    private static void RegisterGlobalFunctions(FletModuleBuilder module, bool pure)
    {
        // Each registration names its function and states its summary and parameter types literally: the editor
        // metadata check (Editors/Language/test-metadata.mjs) reads them from this file.
        module.NativeFunction("typeOf", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromString(FletStandardFunctions.TypeOf(arguments[0]))),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns the name of the value's runtime type, such as Int, Float, String, List or a class name.",
                FletTypeFacts.String,
                [Parameter("value", FletTypeFacts.Any + "?", "Value to inspect; null is Null.")]),
            FletStandardFunction.TypeOf);

        module.NativeFunction("len", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletStandardFunctions.Length(arguments[0]),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns the length of a String or the number of elements in a collection; len(x) is x.length.",
                FletTypeFacts.Int,
                [Parameter("value", FletTypeFacts.Any, "A String, List, Map, Set, Deque or PriorityQueue.")]),
            FletStandardFunction.Length);

        module.NativeFunction("Int", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletStandardFunctions.ToInt(arguments[0]),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Converts a number to Int, truncating toward zero; NaN, infinities and out-of-range values fail.",
                FletTypeFacts.Int,
                [Parameter("value", FletTypeFacts.Number, "Number to convert.")]),
            FletStandardFunction.Int);

        module.NativeFunction("Float", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletStandardFunctions.ToFloat(arguments[0]),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Converts a number to Float.",
                FletTypeFacts.Float,
                [Parameter("value", FletTypeFacts.Number, "Number to convert.")]),
            FletStandardFunction.Float);

        // std.workers (FROGLET_SPEC.md §10.6): Worker and WorkerChannel themselves are registered in
        // StandardLibrary/Workers/StandardWorkers.cs.
        if (!pure)
        {
            module.NativeFunction("cpuCount", 0, 0,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                    FletCallResult.Success(FletValue.FromInteger(CpuCount())),
                realTimeSafe: true, mayAllocate: false,
                new FletNativeFunctionInterface(
                    "Returns how many logical cores this machine has: how many workers keep every core busy. " +
                    "FROGLET_THREADS in the environment, a number of 1 or more, replaces it.",
                    FletTypeFacts.Int,
                    []));
        }

        module.NativeFunction("String", 1, 1,
            Stringify,
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Converts a value to its Froglet display String, exactly as str does.",
                FletTypeFacts.String,
                [Parameter("value", FletTypeFacts.Any, "Value to convert.")]),
            FletStandardFunction.String);

        // A function, as fromUtf8 is: the typed tier calls a String's members without a runtime to own a List.
        module.NativeFunction("toUtf8", 1, 1,
            ToUtf8,
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Encodes a String as a new List<UInt8> of UTF-8 bytes; a lone surrogate is U+FFFD, EF BF BD.",
                FletTypeFacts.MakeListType(FletTypeFacts.UInt8),
                [Parameter("text", FletTypeFacts.String, "The String to encode.")]));

        module.NativeFunction("fromUtf8", 1, 1,
            FromUtf8,
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Decodes UTF-8 bytes into a String; ill-formed bytes become U+FFFD, one per maximal subpart.",
                FletTypeFacts.String,
                [Parameter("bytes", FletTypeFacts.MakeListType(FletTypeFacts.UInt8), "The UTF-8 bytes.")]));

        module.NativeFunction("range", 2, 3,
            (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) => FletStandardFunctions.Range(
                context.Runtime,
                arguments[0],
                arguments[1],
                arguments.Length == 3 ? arguments[2] : FletValue.FromInteger(1)),
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Returns a new List of the Ints that for (i in start..end step step) visits.",
                FletTypeFacts.MakeListType(FletTypeFacts.Int),
                [
                    Parameter("start", FletTypeFacts.Int, "First value, included."),
                    Parameter("end", FletTypeFacts.Int, "Bound, excluded."),
                    Parameter("step", FletTypeFacts.Int, "Increment, 1 by default; negative counts down.",
                        isOptional: true)
                ]),
            FletStandardFunction.Range);

        module.NativeFunction("min", 1, 2,
            Minimum,
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns the smaller of two numbers, or the smallest number in a List, Set or Deque.",
                FletTypeFacts.Number,
                [
                    Parameter("a", FletTypeFacts.Any, "A number, or a collection of numbers when b is omitted."),
                    Parameter("b", FletTypeFacts.Number, "The other number.", isOptional: true)
                ]),
            FletStandardFunction.Min);

        module.NativeFunction("max", 1, 2,
            Maximum,
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns the larger of two numbers, or the largest number in a List, Set or Deque.",
                FletTypeFacts.Number,
                [
                    Parameter("a", FletTypeFacts.Any, "A number, or a collection of numbers when b is omitted."),
                    Parameter("b", FletTypeFacts.Number, "The other number.", isOptional: true)
                ]),
            FletStandardFunction.Max);

        module.NativeFunction("clamp", 3, 3,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletStandardFunctions.Clamp(arguments[0], arguments[1], arguments[2]),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Returns min(max(value, minimum), maximum); bounds out of order or NaN fail.",
                FletTypeFacts.Number,
                [
                    Parameter("value", FletTypeFacts.Number, "Number to clamp."),
                    Parameter("minimum", FletTypeFacts.Number, "Lower bound, included."),
                    Parameter("maximum", FletTypeFacts.Number, "Upper bound, included.")
                ]),
            FletStandardFunction.Clamp);

        module.NativeFunction("panic", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) => FletStandardFunctions.Panic(arguments[0]),
            realTimeSafe: true, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Stops the program with runtime error FLET2010 carrying message.",
                FletTypeFacts.Never,
                [Parameter("message", FletTypeFacts.String, "What went wrong.")]),
            FletStandardFunction.Panic);

        module.NativeFunction("assert", 1, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletStandardFunctions.Assert(arguments[0], arguments.Length == 2 ? arguments[1] : null),
            realTimeSafe: true, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Fails with runtime error FLET2011 when condition is false; the message is evaluated only then.",
                FletTypeFacts.Void,
                [
                    Parameter("condition", FletTypeFacts.Bool, "What must hold."),
                    Parameter("message", FletTypeFacts.String, "Error message, Assertion failed by default.",
                        isOptional: true)
                ]),
            FletStandardFunction.Assert);
    }

    private static FletCallResult Minimum(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        arguments.Length == 2
            ? FletStandardFunctions.Extreme(arguments[0], arguments[1], maximum: false)
            : FletStandardFunctions.ExtremeOf(arguments[0], maximum: false);

    private static FletCallResult Maximum(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        arguments.Length == 2
            ? FletStandardFunctions.Extreme(arguments[0], arguments[1], maximum: true)
            : FletStandardFunctions.ExtremeOf(arguments[0], maximum: true);

    private static void RegisterStringMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.String, "length", StringLength, true, false,
            Property("Returns the number of UTF-16 code units.", FletTypeFacts.Int));
        module.NativeProperty(FletTypeFacts.String, "isEmpty", StringIsEmpty, true, false,
            Property("Returns whether the String has no characters.", FletTypeFacts.Bool));
        module.NativeMethod(FletTypeFacts.String, "contains", 1, 1, StringContains, true, false,
            Method("Returns whether this String contains search.", FletTypeFacts.Bool,
                Parameter("search", FletTypeFacts.String, "Text to find.")));
        module.NativeMethod(FletTypeFacts.String, "startsWith", 1, 1, StringStartsWith, true, false,
            Method("Returns whether this String starts with prefix.", FletTypeFacts.Bool,
                Parameter("prefix", FletTypeFacts.String, "Prefix to test.")));
        module.NativeMethod(FletTypeFacts.String, "endsWith", 1, 1, StringEndsWith, true, false,
            Method("Returns whether this String ends with suffix.", FletTypeFacts.Bool,
                Parameter("suffix", FletTypeFacts.String, "Suffix to test.")));
        module.NativeMethod(FletTypeFacts.String, "indexOf", 1, 1, StringIndexOf, true, false,
            Method("Returns the first ordinal index or -1.", FletTypeFacts.Int,
                Parameter("search", FletTypeFacts.String, "Text to find.")));
        module.NativeMethod(FletTypeFacts.String, "substring", 1, 2, StringSubstring, false, true,
            Method(
                "Returns a new String containing the requested range.",
                FletTypeFacts.String,
                Parameter("start", FletTypeFacts.Int, "Zero-based start index."),
                Parameter("length", FletTypeFacts.Int, "Optional character count.", isOptional: true)));
        module.NativeMethod(FletTypeFacts.String, "replace", 2, 2, StringReplace, false, true,
            Method(
                "Returns a new String with ordinal replacements.",
                FletTypeFacts.String,
                Parameter("search", FletTypeFacts.String, "Text to replace."),
                Parameter("replacement", FletTypeFacts.String, "Replacement text.")));
        module.NativeMethod(FletTypeFacts.String, "trim", 0, 0, StringTrim, false, true,
            Method("Returns a new String without surrounding whitespace.", FletTypeFacts.String));
        module.NativeMethod(FletTypeFacts.String, "toUpper", 0, 0, StringToUpper, false, true,
            Method("Returns an invariant uppercase String.", FletTypeFacts.String));
        module.NativeMethod(FletTypeFacts.String, "toLower", 0, 0, StringToLower, false, true,
            Method("Returns an invariant lowercase String.", FletTypeFacts.String));
        // UTF-8, as a String crosses to C (FROGLET_SPEC.md §14.6.2): a lone surrogate is U+FFFD, EF BF BD.
        module.NativeProperty(FletTypeFacts.String, "utf8Length", StringUtf8Length, false, false,
            Property("Returns the number of bytes of this String in UTF-8, a lone surrogate counting as U+FFFD.",
                FletTypeFacts.Int));
    }

    /// <summary>
    /// <c>fromUtf8(bytes)</c>: UTF-8 decoded as .NET's Encoding.UTF8 decodes it, the native runtime's
    /// froglet_text_from_utf8 too — ill-formed bytes are one U+FFFD per maximal subpart. An element outside 0 to 255,
    /// which a List&lt;UInt8&gt; built with add can hold on the virtual machine, is FLET2005, as handing it to C is.
    /// </summary>
    private static FletCallResult FromUtf8(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].Kind != FletValueKind.List)
        {
            return FletCallResult.Failure(FletStandardFunctions.TypeContractCode,
                $"fromUtf8 expects a List<UInt8>, found '{FletTypeFacts.GetTypeName(arguments[0])}'.");
        }
        FletList list = arguments[0].AsList();
        byte[] bytes = new byte[list.Count];
        for (int index = 0; index < bytes.Length; index++)
        {
            FletValue element = list.GetUnchecked(index);
            if (element.Kind != FletValueKind.Integer || element.AsInteger() is < 0 or > 255)
            {
                return FletCallResult.Failure(FletStandardFunctions.TypeContractCode,
                    $"fromUtf8 expects bytes from 0 to 255; element {index} is not one.");
            }
            bytes[index] = (byte)element.AsInteger();
        }
        return FletCallResult.Success(FletValue.FromString(System.Text.Encoding.UTF8.GetString(bytes)));
    }

    private static FletCallResult StringUtf8Length(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(System.Text.Encoding.UTF8.GetByteCount(arguments[0].AsString())));

    /// <summary><c>toUtf8(text)</c>: what Encoding.UTF8.GetBytes writes, as a String crosses to C (§14.6.2).</summary>
    private static FletCallResult ToUtf8(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].Kind != FletValueKind.String)
        {
            return FletCallResult.Failure(FletStandardFunctions.TypeContractCode,
                $"toUtf8 expects a String, found '{FletTypeFacts.GetTypeName(arguments[0])}'.");
        }
        if (context.Runtime is not { } runtime)
        {
            return FletCallResult.Failure(FletStandardFunctions.MissingRuntimeCode,
                "toUtf8 was called without a runtime to own its List.");
        }
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(arguments[0].AsString());
        long[] values = new long[bytes.Length];
        for (int index = 0; index < bytes.Length; index++)
            values[index] = bytes[index];
        return FletCallResult.Success(runtime.AdoptIntegerList(values));
    }

    /// <summary>
    /// <c>x.toFixed(digits)</c> on Float and Int (an Int is a Float at run time): the number with digits figures after
    /// the point, as JavaScript's <c>Number.prototype.toFixed</c> writes it (FletStandardFunctions.FormatFixed).
    /// </summary>
    private static void RegisterNumberMembers(FletModuleBuilder module)
    {
        foreach (string type in new[] { FletTypeFacts.Float, FletTypeFacts.Int })
        {
            module.NativeMethod(type, "toFixed", 1, 1, NumberToFixed, false, true,
                Method("Returns the number written with the given count of digits after the point, rounded half away from zero.",
                    FletTypeFacts.String,
                    Parameter("digits", FletTypeFacts.Int, "Digits after the point, from 0 to 20.")));
        }
    }

    private static FletCallResult NumberToFixed(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletStandardFunctions.ToFixed(arguments[0], arguments[1]);

    private static void RegisterListMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.List, "length", ListLength, true, false,
            Property("Returns the number of values in this List.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.List, "add", 1, 1, ListAdd, false, true,
            Method("Appends a value to this List.", FletTypeFacts.Void,
                Parameter("value", FletTypeFacts.Any, "Value to append.")));
        module.NativeMethod(FletTypeFacts.List, "removeAt", 1, 1, ListRemoveAt, false, false,
            Method("Removes and returns the value at index.", FletTypeFacts.Any,
                Parameter("index", FletTypeFacts.Int, "Zero-based index to remove.")));
        module.NativeMethod(FletTypeFacts.List, "contains", 1, 1, ListContains, false, false,
            Method("Returns whether this List contains value.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to find.")));
        module.NativeMethod(FletTypeFacts.List, "indexOf", 1, 1, ListIndexOf, false, false,
            Method("Returns the first matching index or -1.", FletTypeFacts.Int,
                Parameter("value", FletTypeFacts.Any, "Value to find.")));
        module.NativeMethod(FletTypeFacts.List, "clear", 0, 0, ListClear, false, false,
            Method("Removes every value from this List.", FletTypeFacts.Void));
        module.NativeMethod(FletTypeFacts.List, "pop", 0, 0, ListPop, true, false,
            Method("Removes and returns the last value, so a List works as a stack. Fails on an empty List.",
                FletTypeFacts.Any));
        module.NativeProperty(FletTypeFacts.List, "last", ListLast, true, false,
            Property("Returns the last value without removing it. Fails on an empty List.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.List, "sort", 0, 1, ListSort, false, true,
            Method(
                "Sorts this List in place, ascending and stable: numbers or Strings in their natural order, or by a " +
                "comparator that answers negative, zero or positive.",
                FletTypeFacts.Void,
                Parameter("compare", FletTypeFacts.Any,
                    "A fun(a, b): Int, negative when a goes first, positive when b does, zero for a tie.",
                    isOptional: true)));
        module.NativeMethod(FletTypeFacts.List, "resize", 2, 2, ListResize, false, true,
            Method("Makes this List length values long: appends fill until it is, or removes the values past it.",
                FletTypeFacts.Void,
                Parameter("length", FletTypeFacts.Int, "The new length, 0 or more."),
                Parameter("fill", FletTypeFacts.Any, "The value appended while the List is shorter.")));
        module.NativeMethod(FletTypeFacts.List, "truncate", 1, 1, ListTruncate, false, false,
            Method("Removes the values from position length on; a List no longer than length is left as it is.",
                FletTypeFacts.Void,
                Parameter("length", FletTypeFacts.Int, "The length to keep, 0 or more.")));
        module.NativeMethod(FletTypeFacts.List, "join", 0, 1, ListJoin, false, true,
            Method("Returns the Strings of this List end to end, with separator between each two. " +
                "Builds the result once, so it is how a String is assembled from many pieces.",
                FletTypeFacts.String,
                Parameter("separator", FletTypeFacts.String, "Put between each two values; \"\" when omitted.",
                    isOptional: true)));
    }

    /// <summary>
    /// <c>list.join(separator)</c>: string.Join over the elements, each of which must be a String (FLET3002
    /// otherwise), as the separator must. froglet_text_join is the native runtime's.
    /// </summary>
    private static FletCallResult ListJoin(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        string separator = string.Empty;
        if (arguments.Length > 1)
        {
            if (arguments[1].Kind != FletValueKind.String)
                return FletCallResult.Failure(FletStandardFunctions.InvalidArgumentCode, "join expects a String separator.");
            separator = arguments[1].AsString();
        }
        FletList list = arguments[0].AsList();
        string[] parts = new string[list.Count];
        for (int index = 0; index < parts.Length; index++)
        {
            FletValue item = list[index];
            if (item.Kind != FletValueKind.String)
                return FletCallResult.Failure(FletStandardFunctions.InvalidArgumentCode, "join expects a List of Strings.");
            parts[index] = item.AsString();
        }
        return FletCallResult.Success(FletValue.FromString(string.Join(separator, parts)));
    }

    /// <summary>A List length argument: an Int from 0 to the largest List, else FLET3002 naming the member.</summary>
    private static bool TryListLength(FletValue value, string member, out int length, out FletCallResult failure)
    {
        length = 0;
        failure = default;
        if (value.Kind != FletValueKind.Integer || value.AsInteger() < 0 || value.AsInteger() > Array.MaxLength)
        {
            failure = FletCallResult.Failure(FletStandardFunctions.InvalidArgumentCode,
                $"{member} expects a length from 0 to {Array.MaxLength}.");
            return false;
        }
        length = (int)value.AsInteger();
        return true;
    }

    private static FletCallResult ListResize(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryListLength(arguments[1], "resize", out int length, out FletCallResult failure))
            return failure;
        FletList list = arguments[0].AsList();
        if (!list.Truncate(length))
        {
            while (list.Count < length)
                list.Add(arguments[2]);
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult ListTruncate(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (!TryListLength(arguments[1], "truncate", out int length, out FletCallResult failure))
            return failure;
        arguments[0].AsList().Truncate(length);
        return FletCallResult.Success(FletValue.Null);
    }

    private static void RegisterMapMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.Map, "length", MapLength, true, false,
            Property("Returns the number of entries in this Map.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.Map, "containsKey", 1, 1, MapContainsKey, true, false,
            Method("Returns whether this Map contains key.", FletTypeFacts.Bool,
                Parameter("key", FletTypeFacts.Any, "Key to find.")));
        module.NativeMethod(FletTypeFacts.Map, "get", 1, 2, MapGet, true, false,
            Method(
                "Returns the value for key, an optional fallback, or null.",
                FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Key to read."),
                Parameter("fallback", FletTypeFacts.Any, "Value used when missing.", isOptional: true)));
        module.NativeMethod(FletTypeFacts.Map, "set", 2, 2, MapSet, false, true,
            Method(
                "Stores a value for key and returns the value.",
                FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Key to store."),
                Parameter("value", FletTypeFacts.Any, "Value to store.")));
        module.NativeMethod(FletTypeFacts.Map, "remove", 1, 1, MapRemove, false, false,
            Method("Removes key and returns whether it existed.", FletTypeFacts.Bool,
                Parameter("key", FletTypeFacts.Any, "Key to remove.")));
        module.NativeMethod(FletTypeFacts.Map, "clear", 0, 0, MapClear, false, false,
            Method("Removes every entry from this Map.", FletTypeFacts.Void));
    }

    private static void RegisterSetMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.Set, "length", SetLength, true, false,
            Property("Returns the number of values in this Set.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.Set, "add", 1, 1, SetAdd, false, true,
            Method("Adds value and returns whether it was absent. A present value is left in place.",
                FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to add.")));
        module.NativeMethod(FletTypeFacts.Set, "remove", 1, 1, SetRemove, false, false,
            Method("Removes value and returns whether it was present.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to remove.")));
        module.NativeMethod(FletTypeFacts.Set, "contains", 1, 1, SetContains, true, false,
            Method("Returns whether this Set contains value.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to find.")));
        module.NativeMethod(FletTypeFacts.Set, "clear", 0, 0, SetClear, false, false,
            Method("Removes every value from this Set.", FletTypeFacts.Void));
    }

    private static void RegisterDequeMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.Deque, "length", DequeLength, true, false,
            Property("Returns the number of values in this Deque.", FletTypeFacts.Int));
        module.NativeProperty(FletTypeFacts.Deque, "front", DequeFront, true, false,
            Property("Returns the front value without removing it. Fails on an empty Deque.", FletTypeFacts.Any));
        module.NativeProperty(FletTypeFacts.Deque, "back", DequeBack, true, false,
            Property("Returns the back value without removing it. Fails on an empty Deque.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.Deque, "pushFront", 1, 1, DequePushFront, false, true,
            Method("Inserts a value at the front.", FletTypeFacts.Void,
                Parameter("value", FletTypeFacts.Any, "Value to insert.")));
        module.NativeMethod(FletTypeFacts.Deque, "pushBack", 1, 1, DequePushBack, false, true,
            Method("Appends a value at the back; with popFront, the Deque is a queue.", FletTypeFacts.Void,
                Parameter("value", FletTypeFacts.Any, "Value to append.")));
        module.NativeMethod(FletTypeFacts.Deque, "popFront", 0, 0, DequePopFront, true, false,
            Method("Removes and returns the front value. Fails on an empty Deque.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.Deque, "popBack", 0, 0, DequePopBack, true, false,
            Method("Removes and returns the back value. Fails on an empty Deque.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.Deque, "clear", 0, 0, DequeClear, false, false,
            Method("Removes every value from this Deque.", FletTypeFacts.Void));
    }

    private static void RegisterPriorityQueueMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.PriorityQueue, "length", PriorityQueueLength, true, false,
            Property("Returns the number of items in this PriorityQueue.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.PriorityQueue, "push", 2, 2, PriorityQueuePush, false, true,
            Method(
                "Adds item with a priority. The lowest priority pops first; equal priorities pop in the order " +
                "they were pushed.",
                FletTypeFacts.Void,
                Parameter("item", FletTypeFacts.Any, "Item to add."),
                Parameter("priority", FletTypeFacts.Number, "Ordering key; NaN is refused.")));
        module.NativeMethod(FletTypeFacts.PriorityQueue, "pop", 0, 0, PriorityQueuePop, true, false,
            Method("Removes and returns the item with the lowest priority. Fails on an empty PriorityQueue.",
                FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.PriorityQueue, "peek", 0, 0, PriorityQueuePeek, true, false,
            Method("Returns the item that pops next without removing it. Fails on an empty PriorityQueue.",
                FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.PriorityQueue, "clear", 0, 0, PriorityQueueClear, false, false,
            Method("Removes every item from this PriorityQueue.", FletTypeFacts.Void));
    }

    private static void RegisterPersistentListMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.PersistentList, "length", PersistentListLength, true, false,
            Property("Returns the number of values in this PersistentList.", FletTypeFacts.Int));
        module.NativeProperty(FletTypeFacts.PersistentList, "last", PersistentListLast, true, false,
            Property("Returns the last value. Fails on an empty PersistentList.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.PersistentList, "add", 1, 1, PersistentListAdd, false, true,
            Method("Returns a new PersistentList with value appended; this one is unchanged.",
                FletTypeFacts.PersistentList,
                Parameter("value", FletTypeFacts.Any, "Value to append.")));
        module.NativeMethod(FletTypeFacts.PersistentList, "set", 2, 2, PersistentListSet, false, true,
            Method("Returns a new PersistentList with the value at index replaced; this one is unchanged.",
                FletTypeFacts.PersistentList,
                Parameter("index", FletTypeFacts.Int, "Zero-based index; negative counts from the end."),
                Parameter("value", FletTypeFacts.Any, "Replacement value.")));
        module.NativeMethod(FletTypeFacts.PersistentList, "removeLast", 0, 0, PersistentListRemoveLast, false, true,
            Method("Returns a new PersistentList without its last value. Fails on an empty PersistentList.",
                FletTypeFacts.PersistentList));
        module.NativeMethod(FletTypeFacts.PersistentList, "contains", 1, 1, PersistentListContains, false, false,
            Method("Returns whether this PersistentList contains value.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to find.")));
    }

    private static void RegisterPersistentMapMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.PersistentMap, "length", PersistentMapLength, true, false,
            Property("Returns the number of entries in this PersistentMap.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.PersistentMap, "containsKey", 1, 1, PersistentMapContainsKey, true, false,
            Method("Returns whether this PersistentMap contains key.", FletTypeFacts.Bool,
                Parameter("key", FletTypeFacts.Any, "Key to find.")));
        module.NativeMethod(FletTypeFacts.PersistentMap, "get", 1, 2, PersistentMapGet, true, false,
            Method(
                "Returns the value for key, an optional fallback, or null.",
                FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Key to read."),
                Parameter("fallback", FletTypeFacts.Any, "Value used when missing.", isOptional: true)));
        module.NativeMethod(FletTypeFacts.PersistentMap, "set", 2, 2, PersistentMapSet, false, true,
            Method("Returns a new PersistentMap with key bound to value; this one is unchanged.",
                FletTypeFacts.PersistentMap,
                Parameter("key", FletTypeFacts.Any, "Key to store."),
                Parameter("value", FletTypeFacts.Any, "Value to store.")));
        module.NativeMethod(FletTypeFacts.PersistentMap, "remove", 1, 1, PersistentMapRemove, false, true,
            Method("Returns a new PersistentMap without key; this one is unchanged.", FletTypeFacts.PersistentMap,
                Parameter("key", FletTypeFacts.Any, "Key to remove.")));
    }

    private static void RegisterSortedSetMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.SortedSet, "length", SortedSetLength, true, false,
            Property("Returns the number of values in this SortedSet.", FletTypeFacts.Int));
        module.NativeProperty(FletTypeFacts.SortedSet, "first", SortedSetFirst, true, false,
            Property("Returns the smallest value. Fails on an empty SortedSet.", FletTypeFacts.Any));
        module.NativeProperty(FletTypeFacts.SortedSet, "last", SortedSetLast, true, false,
            Property("Returns the largest value. Fails on an empty SortedSet.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.SortedSet, "add", 1, 1, SortedSetAdd, false, true,
            Method("Adds value in order and returns whether it was absent. Values are all numbers or all Strings.",
                FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to add.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "remove", 1, 1, SortedSetRemove, false, false,
            Method("Removes value and returns whether it was present.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to remove.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "contains", 1, 1, SortedSetContains, true, false,
            Method("Returns whether this SortedSet contains value.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "Value to find.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "floor", 1, 1, SortedSetFloor, true, false,
            Method("Returns the largest value not above value, or null.", FletTypeFacts.Any,
                Parameter("value", FletTypeFacts.Any, "Upper bound, inclusive.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "ceiling", 1, 1, SortedSetCeiling, true, false,
            Method("Returns the smallest value not below value, or null.", FletTypeFacts.Any,
                Parameter("value", FletTypeFacts.Any, "Lower bound, inclusive.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "range", 2, 2, SortedSetRange, false, true,
            Method("Returns the values from from, inclusive, to to, exclusive, in order.",
                FletTypeFacts.PersistentList,
                Parameter("from", FletTypeFacts.Any, "Lower bound, inclusive."),
                Parameter("to", FletTypeFacts.Any, "Upper bound, exclusive.")));
        module.NativeMethod(FletTypeFacts.SortedSet, "clear", 0, 0, SortedSetClear, false, false,
            Method("Removes every value from this SortedSet.", FletTypeFacts.Void));
    }

    private static void RegisterSortedMapMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.SortedMap, "length", SortedMapLength, true, false,
            Property("Returns the number of entries in this SortedMap.", FletTypeFacts.Int));
        module.NativeProperty(FletTypeFacts.SortedMap, "first", SortedMapFirst, true, false,
            Property("Returns the smallest key. Fails on an empty SortedMap.", FletTypeFacts.Any));
        module.NativeProperty(FletTypeFacts.SortedMap, "last", SortedMapLast, true, false,
            Property("Returns the largest key. Fails on an empty SortedMap.", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.SortedMap, "containsKey", 1, 1, SortedMapContainsKey, true, false,
            Method("Returns whether this SortedMap contains key.", FletTypeFacts.Bool,
                Parameter("key", FletTypeFacts.Any, "Key to find.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "get", 1, 2, SortedMapGet, true, false,
            Method(
                "Returns the value for key, an optional fallback, or null.",
                FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Key to read."),
                Parameter("fallback", FletTypeFacts.Any, "Value used when missing.", isOptional: true)));
        module.NativeMethod(FletTypeFacts.SortedMap, "set", 2, 2, SortedMapSet, false, true,
            Method("Stores a value for key, in key order, and returns the value. Keys are all numbers or all Strings.",
                FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Key to store."),
                Parameter("value", FletTypeFacts.Any, "Value to store.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "remove", 1, 1, SortedMapRemove, false, false,
            Method("Removes key and returns whether it existed.", FletTypeFacts.Bool,
                Parameter("key", FletTypeFacts.Any, "Key to remove.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "floor", 1, 1, SortedMapFloor, true, false,
            Method("Returns the largest key not above key, or null.", FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Upper bound, inclusive.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "ceiling", 1, 1, SortedMapCeiling, true, false,
            Method("Returns the smallest key not below key, or null.", FletTypeFacts.Any,
                Parameter("key", FletTypeFacts.Any, "Lower bound, inclusive.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "range", 2, 2, SortedMapRange, false, true,
            Method("Returns the keys from from, inclusive, to to, exclusive, in order.",
                FletTypeFacts.PersistentList,
                Parameter("from", FletTypeFacts.Any, "Lower bound, inclusive."),
                Parameter("to", FletTypeFacts.Any, "Upper bound, exclusive.")));
        module.NativeMethod(FletTypeFacts.SortedMap, "clear", 0, 0, SortedMapClear, false, false,
            Method("Removes every entry from this SortedMap.", FletTypeFacts.Void));
    }

    private static void RegisterSlotMapMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.SlotMap, "length", SlotMapLength, true, false,
            Property("Returns the number of live values in this SlotMap.", FletTypeFacts.Int));
        module.NativeMethod(FletTypeFacts.SlotMap, "insert", 1, 1, SlotMapInsert, false, true,
            Method("Adds value and returns its handle, an Int that is never 0.", FletTypeFacts.Int,
                Parameter("value", FletTypeFacts.Any, "Value to add.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "get", 1, 1, SlotMapGet, true, false,
            Method("Returns the value a handle names, or null when the handle is stale.", FletTypeFacts.Any,
                Parameter("handle", FletTypeFacts.Int, "Handle returned by insert.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "contains", 1, 1, SlotMapContains, true, false,
            Method("Returns whether a handle still names a live value.", FletTypeFacts.Bool,
                Parameter("handle", FletTypeFacts.Int, "Handle returned by insert.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "set", 2, 2, SlotMapSet, true, false,
            Method("Replaces the value a handle names; returns false, changing nothing, when the handle is stale.",
                FletTypeFacts.Bool,
                Parameter("handle", FletTypeFacts.Int, "Handle returned by insert."),
                Parameter("value", FletTypeFacts.Any, "Replacement value.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "remove", 1, 1, SlotMapRemove, true, false,
            Method("Removes the value a handle names, in O(1), and returns whether it was live.", FletTypeFacts.Bool,
                Parameter("handle", FletTypeFacts.Int, "Handle returned by insert.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "handleAt", 1, 1, SlotMapHandleAt, true, false,
            Method("Returns the handle of the value at a position in iteration order.", FletTypeFacts.Int,
                Parameter("index", FletTypeFacts.Int, "Zero-based position.")));
        module.NativeMethod(FletTypeFacts.SlotMap, "clear", 0, 0, SlotMapClear, false, false,
            Method("Removes every value; every handle given out so far becomes stale.", FletTypeFacts.Void));
    }

    private static void RegisterErrorMembers(FletModuleBuilder module)
    {
        module.NativeProperty(FletTypeFacts.Error, "code", ErrorCode, true, false,
            Property("Stable Froglet error code, such as FLET4000 for a thrown String.", FletTypeFacts.String));
        module.NativeProperty(FletTypeFacts.Error, "message", ErrorMessage, true, false,
            Property("Human-readable Froglet error message.", FletTypeFacts.String));
        module.NativeProperty(FletTypeFacts.Error, "filePath", ErrorFilePath, true, false,
            Property("Source file path associated with the error.", FletTypeFacts.String));
    }

    private static FletCallResult Stringify(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromString(arguments[0].ToDisplayString()));

    // The writer's lock is held for the whole call (the synchronised writer locks itself, and the lock is reentrant),
    // so lines printed by workers on their own threads never interleave, while a toString hook that prints during the
    // display still writes where it always did.
    private FletCallResult Print(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        lock (_output)
        {
            for (int index = 0; index < arguments.Length; index++)
            {
                if (index > 0)
                    _output.Write(' ');
                _output.Write(arguments[index].ToDisplayString());
            }

            _output.WriteLine();
        }
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult ErrorCode(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) => ReadErrorProperty(arguments[0], "code");

    private static FletCallResult ErrorMessage(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) => ReadErrorProperty(arguments[0], "message");

    private static FletCallResult ErrorFilePath(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) => ReadErrorProperty(arguments[0], "filePath");

    private static FletCallResult ReadErrorProperty(FletValue value, string propertyName)
    {
        if (value.Kind == FletValueKind.Error)
        {
            FletRuntimeError error = value.AsError();
            string result = propertyName switch
            {
                "code" => error.Code,
                "message" => error.Message,
                _ => error.FilePath
            };
            return FletCallResult.Success(FletValue.FromString(result));
        }

        if (value.Kind == FletValueKind.Object &&
            value.AsObject().ClassDefinition.IsAssignableTo(FletTypeFacts.Error) &&
            value.AsObject().TryGetField(propertyName, out FletValue fieldValue) &&
            fieldValue.Kind == FletValueKind.String)
        {
            return FletCallResult.Success(fieldValue);
        }

        return FletCallResult.Failure("FLET3002", $"Error.{propertyName} requires an Error receiver.");
    }

    internal static FletCallResult ListLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsList().Count));

    internal static FletCallResult ListAdd(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsList().Add(arguments[1]);
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult ListRemoveAt(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletList list = arguments[0].AsList();
        if (!TryListIndex(arguments[1], list.Count, out int index))
        {
            return FletCallResult.Failure("FLET3002", "removeAt index must be within the List bounds.");
        }
        return FletCallResult.Success(list.RemoveAt(index));
    }

    private static FletCallResult ListContains(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsList().Contains(arguments[1])));

    private static FletCallResult ListIndexOf(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsList().IndexOf(arguments[1])));

    private static FletCallResult ListClear(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsList().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult ListSort(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletListSort.Sort(context.Runtime, arguments[0].AsList(), arguments.Length > 1 ? arguments[1] : null);

    private static FletCallResult ListPop(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletList list = arguments[0].AsList();
        return list.Count == 0
            ? Empty("pop() requires a non-empty List.")
            : FletCallResult.Success(list.RemoveAt(list.Count - 1));
    }

    private static FletCallResult ListLast(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletList list = arguments[0].AsList();
        return list.Count == 0
            ? Empty("last requires a non-empty List.")
            : FletCallResult.Success(list[list.Count - 1]);
    }

    private static FletCallResult SetLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsSet().Count));

    private static FletCallResult SetAdd(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSet().Add(arguments[1])));

    private static FletCallResult SetRemove(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSet().Remove(arguments[1])));

    private static FletCallResult SetContains(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSet().Contains(arguments[1])));

    private static FletCallResult SetClear(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsSet().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult DequeLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsDeque().Count));

    private static FletCallResult DequeFront(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletDeque deque = arguments[0].AsDeque();
        return deque.Count == 0 ? Empty("front requires a non-empty Deque.") : FletCallResult.Success(deque.Front);
    }

    private static FletCallResult DequeBack(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletDeque deque = arguments[0].AsDeque();
        return deque.Count == 0 ? Empty("back requires a non-empty Deque.") : FletCallResult.Success(deque.Back);
    }

    private static FletCallResult DequePushFront(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsDeque().PushFront(arguments[1]);
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult DequePushBack(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsDeque().PushBack(arguments[1]);
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult DequePopFront(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletDeque deque = arguments[0].AsDeque();
        return deque.Count == 0
            ? Empty("popFront() requires a non-empty Deque.")
            : FletCallResult.Success(deque.PopFront());
    }

    private static FletCallResult DequePopBack(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletDeque deque = arguments[0].AsDeque();
        return deque.Count == 0
            ? Empty("popBack() requires a non-empty Deque.")
            : FletCallResult.Success(deque.PopBack());
    }

    private static FletCallResult DequeClear(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsDeque().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult PriorityQueueLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsPriorityQueue().Count));

    private static FletCallResult PriorityQueuePush(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletValue priority = arguments[2];
        if (priority.Kind is not FletValueKind.Integer and not FletValueKind.Float || double.IsNaN(priority.AsFloat()))
            return FletCallResult.Failure("FLET3002", "push priority must be an Int or a Float other than NaN.");
        arguments[0].AsPriorityQueue().Push(arguments[1], priority.AsFloat());
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult PriorityQueuePop(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletPriorityQueue queue = arguments[0].AsPriorityQueue();
        return queue.Count == 0
            ? Empty("pop() requires a non-empty PriorityQueue.")
            : FletCallResult.Success(queue.Pop());
    }

    private static FletCallResult PriorityQueuePeek(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletPriorityQueue queue = arguments[0].AsPriorityQueue();
        return queue.Count == 0
            ? Empty("peek() requires a non-empty PriorityQueue.")
            : FletCallResult.Success(queue.Peek());
    }

    private static FletCallResult PriorityQueueClear(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsPriorityQueue().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult PersistentListLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsPersistentList().Count));

    private static FletCallResult PersistentListLast(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletPersistentList list = arguments[0].AsPersistentList();
        return list.Count == 0
            ? Empty("last requires a non-empty PersistentList.")
            : FletCallResult.Success(list.Last);
    }

    private static FletCallResult PersistentListAdd(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromPersistentList(arguments[0].AsPersistentList().Add(arguments[1])));

    private static FletCallResult PersistentListSet(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletPersistentList list = arguments[0].AsPersistentList();
        if (!TryListIndex(arguments[1], list.Count, out int index))
            return FletCallResult.Failure("FLET2501", "PersistentList index must be an Int within bounds.");
        return FletCallResult.Success(FletValue.FromPersistentList(list.Set(index, arguments[2])));
    }

    private static FletCallResult PersistentListRemoveLast(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        FletPersistentList list = arguments[0].AsPersistentList();
        return list.Count == 0
            ? Empty("removeLast() requires a non-empty PersistentList.")
            : FletCallResult.Success(FletValue.FromPersistentList(list.RemoveLast()));
    }

    private static FletCallResult PersistentListContains(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsPersistentList().Contains(arguments[1])));

    private static FletCallResult PersistentMapLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsPersistentMap().Count));

    private static FletCallResult PersistentMapContainsKey(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsPersistentMap().ContainsKey(arguments[1])));

    private static FletCallResult PersistentMapGet(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].AsPersistentMap().TryGetValue(arguments[1], out FletValue value))
            return FletCallResult.Success(value);
        return FletCallResult.Success(arguments.Length == 3 ? arguments[2] : FletValue.Null);
    }

    private static FletCallResult PersistentMapSet(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromPersistentMap(
            arguments[0].AsPersistentMap().Set(arguments[1], arguments[2])));

    private static FletCallResult PersistentMapRemove(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromPersistentMap(arguments[0].AsPersistentMap().Remove(arguments[1])));

    private static FletCallResult SortedSetLength(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsSortedSet().Count));

    private static FletCallResult SortedSetFirst(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedSet set = arguments[0].AsSortedSet();
        return set.Count == 0 ? Empty("first requires a non-empty SortedSet.") : FletCallResult.Success(set.First);
    }

    private static FletCallResult SortedSetLast(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedSet set = arguments[0].AsSortedSet();
        return set.Count == 0 ? Empty("last requires a non-empty SortedSet.") : FletCallResult.Success(set.Last);
    }

    private static FletCallResult SortedSetAdd(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedSet set = arguments[0].AsSortedSet();
        return set.TryAccept(arguments[1])
            ? FletCallResult.Success(FletValue.FromBoolean(set.Add(arguments[1])))
            : Unordered("SortedSet", arguments[1]);
    }

    private static FletCallResult SortedSetRemove(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSortedSet().Remove(arguments[1])));

    private static FletCallResult SortedSetContains(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSortedSet().Contains(arguments[1])));

    private static FletCallResult SortedSetFloor(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(arguments[0].AsSortedSet().TryFloor(arguments[1], out FletValue floor)
            ? floor
            : FletValue.Null);

    private static FletCallResult SortedSetCeiling(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(arguments[0].AsSortedSet().TryCeiling(arguments[1], out FletValue ceiling)
            ? ceiling
            : FletValue.Null);

    private static FletCallResult SortedSetRange(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        SortedRange(arguments[0].AsSortedSet(), "SortedSet", arguments[1], arguments[2]);

    private static FletCallResult SortedSetClear(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsSortedSet().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletCallResult SortedMapLength(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsSortedMap().Count));

    private static FletCallResult SortedMapFirst(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedMap map = arguments[0].AsSortedMap();
        return map.Count == 0 ? Empty("first requires a non-empty SortedMap.") : FletCallResult.Success(map.First);
    }

    private static FletCallResult SortedMapLast(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedMap map = arguments[0].AsSortedMap();
        return map.Count == 0 ? Empty("last requires a non-empty SortedMap.") : FletCallResult.Success(map.Last);
    }

    private static FletCallResult SortedMapContainsKey(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSortedMap().ContainsKey(arguments[1])));

    private static FletCallResult SortedMapGet(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].AsSortedMap().TryGetValue(arguments[1], out FletValue value))
            return FletCallResult.Success(value);
        return FletCallResult.Success(arguments.Length == 3 ? arguments[2] : FletValue.Null);
    }

    private static FletCallResult SortedMapSet(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSortedMap map = arguments[0].AsSortedMap();
        if (!map.TryAccept(arguments[1]))
            return Unordered("SortedMap", arguments[1]);
        map.Set(arguments[1], arguments[2]);
        return FletCallResult.Success(arguments[2]);
    }

    private static FletCallResult SortedMapRemove(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsSortedMap().Remove(arguments[1])));

    private static FletCallResult SortedMapFloor(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(arguments[0].AsSortedMap().TryFloor(arguments[1], out FletValue floor)
            ? floor
            : FletValue.Null);

    private static FletCallResult SortedMapCeiling(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(arguments[0].AsSortedMap().TryCeiling(arguments[1], out FletValue ceiling)
            ? ceiling
            : FletValue.Null);

    private static FletCallResult SortedMapRange(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        SortedRange(arguments[0].AsSortedMap(), "SortedMap", arguments[1], arguments[2]);

    private static FletCallResult SortedMapClear(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsSortedMap().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    // A range is returned as a PersistentList: a value of its own, which needs no identity from the runtime.
    private static FletCallResult SortedRange<TPayload>(
        FletSortedTable<TPayload> table,
        string collectionName,
        FletValue from,
        FletValue to)
    {
        if (!FletKeyOrder.IsOrderable(from) || !FletKeyOrder.IsOrderable(to) ||
            !FletKeyOrder.AreComparable(from, to) || table.Count > 0 && !table.TryAccept(from))
        {
            return FletCallResult.Failure("FLET2508",
                $"A {collectionName} range needs two bounds of its own key kind, all numbers or all Strings.");
        }
        return FletCallResult.Success(FletValue.FromPersistentList(FletPersistentList.Create(table.Range(from, to))));
    }

    private static FletCallResult SlotMapLength(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsSlotMap().Count));

    private static FletCallResult SlotMapInsert(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsSlotMap().Insert(arguments[1])));

    private static FletCallResult SlotMapGet(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(arguments[1].Kind == FletValueKind.Integer &&
            arguments[0].AsSlotMap().TryGet(arguments[1].AsInteger(), out FletValue value)
                ? value
                : FletValue.Null);

    private static FletCallResult SlotMapContains(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[1].Kind == FletValueKind.Integer &&
            arguments[0].AsSlotMap().Contains(arguments[1].AsInteger())));

    private static FletCallResult SlotMapSet(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[1].Kind == FletValueKind.Integer &&
            arguments[0].AsSlotMap().Set(arguments[1].AsInteger(), arguments[2])));

    private static FletCallResult SlotMapRemove(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[1].Kind == FletValueKind.Integer &&
            arguments[0].AsSlotMap().Remove(arguments[1].AsInteger())));

    private static FletCallResult SlotMapHandleAt(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        FletSlotMap slots = arguments[0].AsSlotMap();
        if (arguments[1].Kind != FletValueKind.Integer || (ulong)arguments[1].AsInteger() >= (ulong)slots.Count)
            return FletCallResult.Failure("FLET2501", "handleAt index must be an Int within the SlotMap's length.");
        return FletCallResult.Success(FletValue.FromInteger(slots.HandleAt((int)arguments[1].AsInteger())));
    }

    private static FletCallResult SlotMapClear(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsSlotMap().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    /// <summary>FLET2508: a key a sorted collection cannot order with the keys it already holds.</summary>
    private static FletCallResult Unordered(string collectionName, FletValue key) =>
        FletCallResult.Failure("FLET2508",
            $"A {collectionName} orders numbers or Strings, one kind per collection, and cannot hold " +
            $"'{FletTypeFacts.GetTypeName(key)}' {key.ToDisplayString()} here.");

    /// <summary>FLET2507: reading or removing an end of an empty collection.</summary>
    private static FletCallResult Empty(string message) => FletCallResult.Failure("FLET2507", message);

    internal static FletCallResult MapLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsMap().Count));

    private static FletCallResult MapContainsKey(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsMap().ContainsKey(arguments[1])));

    private static FletCallResult MapGet(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].AsMap().TryGetValue(arguments[1], out FletValue value))
        {
            return FletCallResult.Success(value);
        }
        return FletCallResult.Success(arguments.Length == 3 ? arguments[2] : FletValue.Null);
    }

    private static FletCallResult MapSet(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsMap().Set(arguments[1], arguments[2]);
        return FletCallResult.Success(arguments[2]);
    }

    private static FletCallResult MapRemove(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsMap().Remove(arguments[1])));

    private static FletCallResult MapClear(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        arguments[0].AsMap().Clear();
        return FletCallResult.Success(FletValue.Null);
    }

    internal static FletCallResult StringLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsString().Length));

    private static FletCallResult StringIsEmpty(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromBoolean(arguments[0].AsString().Length == 0));

    private static FletCallResult StringContains(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        StringPredicate(arguments, (value, search) => value.Contains(search, StringComparison.Ordinal), "contains");

    private static FletCallResult StringStartsWith(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        StringPredicate(
            arguments,
            (value, search) => value.StartsWith(search, StringComparison.Ordinal),
            "startsWith");

    private static FletCallResult StringEndsWith(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        StringPredicate(
            arguments,
            (value, search) => value.EndsWith(search, StringComparison.Ordinal),
            "endsWith");

    private static FletCallResult StringIndexOf(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        if (!TryStringArgument(arguments, 1, out string search))
            return InvalidStringArguments("indexOf expects a String argument.");

        int index = arguments[0].AsString().IndexOf(search, StringComparison.Ordinal);
        return FletCallResult.Success(FletValue.FromInteger(index));
    }

    private static FletCallResult StringSubstring(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        string value = arguments[0].AsString();
        if (!TryIndex(arguments[1], out int start) || start > value.Length)
            return InvalidStringArguments("substring start must be within the String bounds.");

        if (arguments.Length == 2)
            return FletCallResult.Success(FletValue.FromString(value[start..]));
        if (!TryIndex(arguments[2], out int length) || length > value.Length - start)
            return InvalidStringArguments("substring length must remain within the String bounds.");

        return FletCallResult.Success(FletValue.FromString(value.Substring(start, length)));
    }

    private static FletCallResult StringReplace(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments)
    {
        if (!TryStringArgument(arguments, 1, out string oldValue) ||
            !TryStringArgument(arguments, 2, out string newValue) ||
            oldValue.Length == 0)
        {
            return InvalidStringArguments("replace expects two Strings and a non-empty search value.");
        }

        return FletCallResult.Success(FletValue.FromString(
            arguments[0].AsString().Replace(oldValue, newValue, StringComparison.Ordinal)));
    }

    private static FletCallResult StringTrim(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromString(arguments[0].AsString().Trim()));

    private static FletCallResult StringToUpper(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromString(arguments[0].AsString().ToUpperInvariant()));

    private static FletCallResult StringToLower(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromString(arguments[0].AsString().ToLowerInvariant()));

    private static FletCallResult StringPredicate(
        ReadOnlySpan<FletValue> arguments,
        Func<string, string, bool> predicate,
        string methodName)
    {
        if (!TryStringArgument(arguments, 1, out string search))
            return InvalidStringArguments($"{methodName} expects a String argument.");

        return FletCallResult.Success(FletValue.FromBoolean(predicate(arguments[0].AsString(), search)));
    }

    private static bool TryStringArgument(
        ReadOnlySpan<FletValue> arguments,
        int index,
        out string value)
    {
        if (arguments[index].Kind == FletValueKind.String)
        {
            value = arguments[index].AsString();
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryIndex(FletValue value, out int index)
    {
        if (value.Kind == FletValueKind.Integer &&
            value.AsInteger() >= 0 &&
            value.AsInteger() <= int.MaxValue)
        {
            index = (int)value.AsInteger();
            return true;
        }

        index = 0;
        return false;
    }

    private static bool TryListIndex(FletValue value, int count, out int index)
    {
        if (value.Kind == FletValueKind.Integer)
        {
            long candidate = value.AsInteger();
            if (candidate < 0)
                candidate += count;
            if (candidate >= 0 && candidate < count)
            {
                index = (int)candidate;
                return true;
            }
        }

        index = 0;
        return false;
    }

    private static FletCallResult InvalidStringArguments(string message) =>
        FletCallResult.Failure("FLET3002", message);

    private static FletNativeMemberInterface Property(string summary, string returnTypeName) =>
        new(summary, returnTypeName);

    private static FletNativeMemberInterface Method(
        string summary,
        string returnTypeName,
        params FletNativeParameterInfo[] parameters) =>
        new(summary, returnTypeName, parameters);

    private static FletNativeParameterInfo Parameter(
        string name,
        string typeName,
        string description,
        bool isOptional = false) =>
        new(name, typeName, isOptional, description);
}
