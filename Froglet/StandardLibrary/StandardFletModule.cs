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

    public FletModuleInfo Info { get; } = new("std", new Version(0, 1, 0), FletApiVersion.V1);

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

        module.NativeProperty(FletTypeFacts.String, "length", StringLength, true, false);
        module.NativeProperty(FletTypeFacts.String, "isEmpty", StringIsEmpty, true, false);
        module.NativeMethod(FletTypeFacts.String, "contains", 1, 1, StringContains, true, false);
        module.NativeMethod(FletTypeFacts.String, "startsWith", 1, 1, StringStartsWith, true, false);
        module.NativeMethod(FletTypeFacts.String, "endsWith", 1, 1, StringEndsWith, true, false);
        module.NativeMethod(FletTypeFacts.String, "indexOf", 1, 1, StringIndexOf, true, false);
        module.NativeMethod(FletTypeFacts.String, "substring", 1, 2, StringSubstring, false, true);
        module.NativeMethod(FletTypeFacts.String, "replace", 2, 2, StringReplace, false, true);
        module.NativeMethod(FletTypeFacts.String, "trim", 0, 0, StringTrim, false, true);
        module.NativeMethod(FletTypeFacts.String, "toUpper", 0, 0, StringToUpper, false, true);
        module.NativeMethod(FletTypeFacts.String, "toLower", 0, 0, StringToLower, false, true);
    }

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

    private static FletCallResult InvalidStringArguments(string message) =>
        FletCallResult.Failure("FLET3002", message);
}
