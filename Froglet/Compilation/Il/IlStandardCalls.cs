using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Compilation.Il;

/// <summary>How generated IL performs one call of a standard-library global.</summary>
internal enum IlStandardCallForm : byte
{
    /// <summary><c>Int</c> of an integer that always fits: a widening conversion.</summary>
    IntFromInteger,
    IntFromUInt64,
    IntFromFloat,
    FloatFromNumber,
    /// <summary><c>min</c> or <c>max</c> of two typed numbers, in their promoted type.</summary>
    TypedExtreme,
    /// <summary><c>clamp</c> of three typed numbers, in their promoted type.</summary>
    TypedClamp,
    StringLength,
    /// <summary>Every argument as a dynamic value, through the helper that applies the VM's rule.</summary>
    Dynamic
}

/// <summary>
/// A call shape: the form, the type every argument is converted to before the helper runs, and the result type
/// left on the stack.
/// </summary>
internal readonly record struct IlStandardCall(
    IlStandardCallForm Form,
    FletStandardFunction Function,
    IlValueType Operand,
    IlValueType Result,
    int ArgumentCount);

/// <summary>
/// Classifies a standard-library call from the IL types of its arguments. The lowerer and the emitter both ask
/// here, so the type the flow analysis records and the type the emitted code leaves cannot disagree.
/// </summary>
/// <remarks>
/// A typed form exists only where the typed rule is the dynamic rule restricted to those types: an integer
/// stays an integer, a Float follows IEEE 754 in both. Everything else, including a dynamic argument, boxes and
/// takes the helper that runs the virtual machine's code. <c>String</c>, <c>panic</c> and <c>assert</c> are not
/// classified: <c>String</c> takes the native path <c>str</c> takes, and the other two never reach a native call.
/// </remarks>
internal static class IlStandardCalls
{
    public static bool TryClassify(
        NativeFunctionDescriptor descriptor,
        IReadOnlyList<IlValueType> stack,
        int argumentCount,
        out IlStandardCall call)
    {
        call = default;
        if (descriptor.StandardFunction == FletStandardFunction.None ||
            argumentCount == 0 ||
            argumentCount < descriptor.MinimumArguments ||
            argumentCount > descriptor.MaximumArguments ||
            stack.Count < argumentCount)
        {
            return false;
        }

        int start = stack.Count - argumentCount;
        for (int index = start; index < stack.Count; index++)
        {
            if (stack[index].IsReference || stack[index].IsVoid)
                return false;
        }

        FletStandardFunction function = descriptor.StandardFunction;
        IlValueType first = stack[start];
        switch (function)
        {
            case FletStandardFunction.Int:
                call = first switch
                {
                    { IsNumeric: true, NumericType.IsFloatingPoint: true } =>
                        new(IlStandardCallForm.IntFromFloat, function, FloatType, IntType, 1),
                    { IsNumeric: true, NumericType.IsUnsigned: true, NumericType.BitWidth: 64 } =>
                        new(IlStandardCallForm.IntFromUInt64, function, first, IntType, 1),
                    { IsNumeric: true } => new(IlStandardCallForm.IntFromInteger, function, IntType, IntType, 1),
                    _ => Dynamic(function, IntType, 1)
                };
                return true;
            case FletStandardFunction.Float:
                call = first.IsNumeric
                    ? new(IlStandardCallForm.FloatFromNumber, function, FloatType, FloatType, 1)
                    : Dynamic(function, FloatType, 1);
                return true;
            case FletStandardFunction.Min:
            case FletStandardFunction.Max:
                call = argumentCount == 2 && TryPromote(stack, start, 2, out IlValueType extreme)
                    ? new(IlStandardCallForm.TypedExtreme, function, extreme, extreme, 2)
                    : Dynamic(function, IlValueType.Dynamic, argumentCount);
                return true;
            case FletStandardFunction.Clamp:
                call = TryPromote(stack, start, 3, out IlValueType clamped)
                    ? new(IlStandardCallForm.TypedClamp, function, clamped, clamped, 3)
                    : Dynamic(function, IlValueType.Dynamic, 3);
                return true;
            case FletStandardFunction.Length:
                call = first.IsString
                    ? new(IlStandardCallForm.StringLength, function, IlValueType.String, IntType, 1)
                    : Dynamic(function, IntType, 1);
                return true;
            case FletStandardFunction.TypeOf:
                call = Dynamic(function, IlValueType.String, 1);
                return true;
            case FletStandardFunction.Range:
                call = Dynamic(function, IlValueType.FromDynamic(descriptor.ReturnTypeName ?? FletTypeFacts.List),
                    argumentCount);
                return true;
            default:
                return false;
        }
    }

    private static IlStandardCall Dynamic(FletStandardFunction function, IlValueType result, int count) =>
        new(IlStandardCallForm.Dynamic, function, IlValueType.Dynamic, result, count);

    /// <summary>The arithmetic promotion of typed numeric arguments, or false when one is not a typed number.</summary>
    private static bool TryPromote(IReadOnlyList<IlValueType> stack, int start, int count, out IlValueType promoted)
    {
        promoted = default;
        if (!stack[start].IsNumeric)
            return false;
        FletNumericType result = stack[start].NumericType!;
        for (int index = start + 1; index < start + count; index++)
        {
            if (!stack[index].IsNumeric ||
                !FletTypeFacts.TryPromoteNumericTypes(
                    result.CanonicalName,
                    stack[index].NumericType!.CanonicalName,
                    out FletNumericType? next))
            {
                return false;
            }
            result = next!;
        }
        // Pairwise, as arithmetic promotes: at least 32 bits, so a typed min of two UInt8s is a UInt32.
        promoted = IlValueType.FromNumeric(result);
        return true;
    }

    private static IlValueType IntType { get; } = NumericOf(FletTypeFacts.Int);

    private static IlValueType FloatType { get; } = NumericOf(FletTypeFacts.Float);

    private static IlValueType NumericOf(string name)
    {
        FletTypeFacts.TryGetNumericType(name, out FletNumericType? type);
        return IlValueType.FromNumeric(type!);
    }
}
