using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary;

public sealed class StandardFletModule : IFletModule
{
    private readonly TextWriter _output;

    public StandardFletModule(TextWriter? output = null)
    {
        _output = output ?? Console.Out;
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

        RegisterGlobalFunctions(module);
        RegisterStringMembers(module);
        RegisterListMembers(module);
        RegisterMapMembers(module);
        RegisterSetMembers(module);
        RegisterDequeMembers(module);
        RegisterPriorityQueueMembers(module);
        RegisterErrorMembers(module);
    }

    /// <summary>
    /// The globals of FROGLET_SPEC.md §13 beyond print and str. Their rules live in
    /// <see cref="FletStandardFunctions"/>, which typed IL calls too; the tag lets the compiler give
    /// <c>min</c>, <c>max</c> and <c>clamp</c> the promoted type of their arguments, and lower
    /// <c>panic</c> and <c>assert</c> to a throw.
    /// </summary>
    private static void RegisterGlobalFunctions(FletModuleBuilder module)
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

        module.NativeFunction("String", 1, 1,
            Stringify,
            realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Converts a value to its Froglet display String, exactly as str does.",
                FletTypeFacts.String,
                [Parameter("value", FletTypeFacts.Any, "Value to convert.")]),
            FletStandardFunction.String);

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
    }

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

    private FletCallResult Print(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        for (int index = 0; index < arguments.Length; index++)
        {
            if (index > 0)
                _output.Write(' ');
            _output.Write(arguments[index].ToDisplayString());
        }

        _output.WriteLine();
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

    private static FletCallResult ListLength(
        ref FletCallContext context,
        ReadOnlySpan<FletValue> arguments) =>
        FletCallResult.Success(FletValue.FromInteger(arguments[0].AsList().Count));

    private static FletCallResult ListAdd(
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

    /// <summary>FLET2507: reading or removing an end of an empty collection.</summary>
    private static FletCallResult Empty(string message) => FletCallResult.Failure("FLET2507", message);

    private static FletCallResult MapLength(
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

    private static FletCallResult StringLength(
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
