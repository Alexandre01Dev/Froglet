using System.Globalization;
using System.Runtime.CompilerServices;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Compilation.Il;

public static class IlNativeCallOperations
{
    public static bool AreManagedReferencesSame<T>(ref T left, ref T right) =>
        Unsafe.AreSame(ref left, ref right);

    public static bool AreDynamicReferencesSame(FletValue left, FletValue right) =>
        left.HasSameReferenceTarget(right);

    public static object? Invoke(
        FletHost host,
        int functionId,
        string filePath,
        int spanStart,
        int spanLength,
        string returnTypeName,
        object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(arguments);
        NativeFunctionDescriptor descriptor = host.GetFunction(functionId);
        FletValue[] values = arguments.Select(ToFletValue).ToArray();
        FletCallContext context = new(host, filePath, new TextSpan(spanStart, spanLength));
        FletCallResult result;
        try
        {
            result = descriptor.Implementation(ref context, values);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Native function '{descriptor.QualifiedName}' failed: {exception.Message}",
                exception);
        }
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"{result.Error!.Code}: Native function '{descriptor.QualifiedName}' failed: " +
                result.Error.Message);
        }
        return ToClrValue(result.Value, returnTypeName);
    }

    public static FletValue ToFletValue(object? value) => value switch
    {
        FletValue fletValue => fletValue,
        null => FletValue.Null,
        bool boolValue => FletValue.FromBoolean(boolValue),
        string stringValue => FletValue.FromString(stringValue),
        sbyte int8Value => FletValue.FromInteger(int8Value),
        short int16Value => FletValue.FromInteger(int16Value),
        int int32Value => FletValue.FromInteger(int32Value),
        long int64Value => FletValue.FromInteger(int64Value),
        byte uint8Value => FletValue.FromInteger(uint8Value),
        ushort uint16Value => FletValue.FromInteger(uint16Value),
        uint uint32Value => FletValue.FromInteger(uint32Value),
        ulong uint64Value when uint64Value <= long.MaxValue => FletValue.FromInteger((long)uint64Value),
        ulong => throw new OverflowException("UInt64 native arguments currently require values within Int64 range."),
        float float32Value => FletValue.FromFloat(float32Value),
        double float64Value => FletValue.FromFloat(float64Value),
        _ => throw new ArgumentException($"Unsupported typed IL native argument '{value.GetType().Name}'.")
    };

    public static object? ToClrValue(FletValue value, string returnTypeName)
    {
        if (FletTypeFacts.IsNullableType(returnTypeName))
            return value;
        if (returnTypeName == FletTypeFacts.Void || value.Kind == FletValueKind.Null)
            return null;
        if (returnTypeName == FletTypeFacts.Bool)
            return value.AsBoolean();
        if (returnTypeName == FletTypeFacts.String)
            return value.AsString();
        if (FletTypeFacts.TryGetNumericType(returnTypeName, out FletNumericType? numericType))
        {
            object number = numericType!.IsFloatingPoint ? value.AsFloat() : value.AsInteger();
            return Convert.ChangeType(number, numericType.ClrType, CultureInfo.InvariantCulture);
        }
        if (returnTypeName == FletTypeFacts.Any || FletTypeFacts.IsListType(returnTypeName) ||
            returnTypeName == FletTypeFacts.Map || value.Kind is FletValueKind.Object or FletValueKind.NativeObject)
        {
            return value;
        }
        throw new InvalidOperationException($"Unsupported typed IL native return type '{returnTypeName}'.");
    }
}
