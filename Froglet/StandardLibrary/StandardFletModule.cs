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

        RegisterStringMembers(module);
        RegisterListMembers(module);
        RegisterMapMembers(module);
        RegisterErrorMembers(module);
    }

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
