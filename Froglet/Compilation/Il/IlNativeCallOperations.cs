using System.Globalization;
using System.Runtime.CompilerServices;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;
using System.Runtime.InteropServices;

namespace Froglet.Compilation.Il;

public static class IlNativeCallOperations
{
    public static bool AreManagedReferencesSame<T>(ref T left, ref T right) =>
        Unsafe.AreSame(ref left, ref right);

    public static bool AreDynamicReferencesSame(FletValue left, FletValue right) =>
        left.HasSameReferenceTarget(right);

    // Every entry point takes the module's execution context last, so that a native called from typed IL sees the
    // runtime the virtual machine hands it too (FletCallContext.Runtime): the program's record and enum
    // definitions, and list identities drawn from the program's own counter. It travels as an object because
    // these methods stay public: a generated assembly without record types cannot reach internal members.
    public static object? Invoke(
        FletHost host,
        int functionId,
        string filePath,
        int spanStart,
        int spanLength,
        string returnTypeName,
        object?[] arguments,
        object? runtime)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(arguments);
        NativeFunctionDescriptor descriptor = host.GetFunction(functionId);
        FletValue[] values = arguments.Select(ToFletValue).ToArray();
        FletCallContext context = new(host, filePath, new TextSpan(spanStart, spanLength),
            runtime as IFletObjectRuntime);
        FletCallResult result;
        try
        {
            result = descriptor.Implementation(ref context, values);
        }
        catch (Exception exception) when (IlDynamicOperations.IsCatchableByScript(exception))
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

    // Direct calls of a native function with up to eight arguments and no ref parameter: the arguments sit in
    // a buffer on the stack, handed over as the span the native takes, so nothing is allocated for them; the
    // result stays a Froglet value, which generated code converts the way ToClrValue would. The failure messages
    // are Invoke's own. None and four to eight came later: cameraX(), mouseX(), windowWidth() each frame, and
    // setColor's five, went through an object[] and a box per argument.

    public static FletValue Invoke0(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        object? runtime) =>
        InvokeDirect(host, functionId, filePath, spanStart, spanLength, ReadOnlySpan<FletValue>.Empty, runtime);

    public static FletValue Invoke4(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue a, FletValue b, FletValue c, FletValue d, object? runtime)
    {
        ManyNativeArguments buffer = default;
        (buffer[0], buffer[1], buffer[2], buffer[3]) = (a, b, c, d);
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 4),
            runtime);
    }

    public static FletValue Invoke5(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue a, FletValue b, FletValue c, FletValue d, FletValue e, object? runtime)
    {
        ManyNativeArguments buffer = default;
        (buffer[0], buffer[1], buffer[2], buffer[3], buffer[4]) = (a, b, c, d, e);
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 5),
            runtime);
    }

    public static FletValue Invoke6(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue a, FletValue b, FletValue c, FletValue d, FletValue e, FletValue f, object? runtime)
    {
        ManyNativeArguments buffer = default;
        (buffer[0], buffer[1], buffer[2], buffer[3], buffer[4], buffer[5]) = (a, b, c, d, e, f);
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 6),
            runtime);
    }

    public static FletValue Invoke7(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue a, FletValue b, FletValue c, FletValue d, FletValue e, FletValue f, FletValue g, object? runtime)
    {
        ManyNativeArguments buffer = default;
        (buffer[0], buffer[1], buffer[2], buffer[3], buffer[4], buffer[5], buffer[6]) = (a, b, c, d, e, f, g);
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 7),
            runtime);
    }

    public static FletValue Invoke8(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue a, FletValue b, FletValue c, FletValue d, FletValue e, FletValue f, FletValue g, FletValue h,
        object? runtime)
    {
        ManyNativeArguments buffer = default;
        (buffer[0], buffer[1], buffer[2], buffer[3], buffer[4], buffer[5], buffer[6], buffer[7]) = (a, b, c, d, e, f, g, h);
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 8),
            runtime);
    }

    /// <summary>The highest argument count with a direct entry point (Invoke0 to Invoke8).</summary>
    internal const int DirectArgumentLimit = 8;

    public static FletValue Invoke1(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue first, object? runtime)
    {
        NativeArguments buffer = default;
        buffer[0] = first;
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 1),
            runtime);
    }

    public static FletValue Invoke2(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue first, FletValue second, object? runtime)
    {
        NativeArguments buffer = default;
        buffer[0] = first;
        buffer[1] = second;
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 2),
            runtime);
    }

    public static FletValue Invoke3(FletHost host, int functionId, string filePath, int spanStart, int spanLength,
        FletValue first, FletValue second, FletValue third, object? runtime)
    {
        NativeArguments buffer = default;
        buffer[0] = first;
        buffer[1] = second;
        buffer[2] = third;
        return InvokeDirect(host, functionId, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 3),
            runtime);
    }

    private static FletValue InvokeDirect(
        FletHost host, int functionId, string filePath, int spanStart, int spanLength, ReadOnlySpan<FletValue> values,
        object? runtime)
    {
        NativeFunctionDescriptor descriptor = host.GetFunction(functionId);
        FletCallContext context = new(host, filePath, new TextSpan(spanStart, spanLength),
            runtime as IFletObjectRuntime);
        FletCallResult result;
        try
        {
            result = descriptor.Implementation(ref context, values);
        }
        catch (Exception exception) when (IlDynamicOperations.IsCatchableByScript(exception))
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
        return result.Value;
    }

    // A native member of a String receiver, resolved at compile time — a String value always resolves the
    // members of String — and called through the same buffer. The messages are the execution context's own.

    public static FletValue InvokeMember0(NativeMemberDescriptor member, FletHost host, string filePath,
        int spanStart, int spanLength, FletValue receiver)
    {
        NativeArguments buffer = default;
        buffer[0] = receiver;
        return InvokeMemberDirect(member, host, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 1));
    }

    public static FletValue InvokeMember1(NativeMemberDescriptor member, FletHost host, string filePath,
        int spanStart, int spanLength, FletValue receiver, FletValue first)
    {
        NativeArguments buffer = default;
        buffer[0] = receiver;
        buffer[1] = first;
        return InvokeMemberDirect(member, host, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 2));
    }

    public static FletValue InvokeMember2(NativeMemberDescriptor member, FletHost host, string filePath,
        int spanStart, int spanLength, FletValue receiver, FletValue first, FletValue second)
    {
        NativeArguments buffer = default;
        buffer[0] = receiver;
        buffer[1] = first;
        buffer[2] = second;
        return InvokeMemberDirect(member, host, filePath, spanStart, spanLength, MemoryMarshal.CreateSpan(ref buffer[0], 3));
    }

    private static FletValue InvokeMemberDirect(NativeMemberDescriptor member, FletHost host, string filePath,
        int spanStart, int spanLength, ReadOnlySpan<FletValue> values)
    {
        FletCallContext context = new(host, filePath, new TextSpan(spanStart, spanLength));
        FletCallResult result;
        try
        {
            result = member.Implementation(ref context, values);
        }
        catch (Exception exception) when (IlDynamicOperations.IsCatchableByScript(exception))
        {
            throw new InvalidOperationException(
                $"FLET3001: Native member '{member.QualifiedName}' failed: {exception.Message}", exception);
        }
        if (!result.IsSuccess)
            throw new InvalidOperationException($"{result.Error!.Code}: {result.Error.Message}");
        return result.Value;
    }

    [InlineArray(8)]
    private struct ManyNativeArguments
    {
        private FletValue _first;
    }

    [InlineArray(3)]
    private struct NativeArguments
    {
        private FletValue _first;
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
        // Duration and Angle are erased to a Float, and typed IL carries them as one (TypedBytecodeLowerer.TryMapType).
        if (returnTypeName is FletTypeFacts.Duration or FletTypeFacts.Angle)
            return value.AsFloat();
        if (returnTypeName is FletTypeFacts.Any ||
            FletTypeFacts.IsListType(returnTypeName) || returnTypeName == FletTypeFacts.Map ||
            value.Kind is FletValueKind.Object or FletValueKind.NativeObject)
        {
            return value;
        }
        throw new InvalidOperationException($"Unsupported typed IL native return type '{returnTypeName}'.");
    }
}
