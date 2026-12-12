using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Compilation.Il;

/// <summary>
/// The standard-library globals as generated IL calls them: straight from typed values, with no argument array
/// and no boxing. Every method answers through <see cref="FletStandardFunctions"/>, the code behind the virtual
/// machine's natives, so a typed call and a VM call give the same value and fail with the same code and message.
/// A failure leaves as <c>"FLETxxxx: message"</c>, the form every runtime error takes out of generated code.
/// </summary>
public static class IlStandardOperations
{
    public static long FloatToInt(double value) =>
        FletStandardFunctions.TryTruncateToInt(value, out long result)
            ? result
            : throw Failure(FletStandardFunctions.ConversionCode, FletStandardFunctions.FloatToIntFailure(value));

    /// <summary>A UInt64 above Int64's range, which only typed IL can hold, has no Int value either.</summary>
    public static long UInt64ToInt(ulong value) =>
        value <= long.MaxValue
            ? (long)value
            : throw Failure(FletStandardFunctions.ConversionCode, FletStandardFunctions.UInt64ToIntFailure(value));

    public static long ToInt(FletValue value) => Unwrap(FletStandardFunctions.ToInt(value)).AsInteger();

    public static double ToFloat(FletValue value) => Unwrap(FletStandardFunctions.ToFloat(value)).AsFloat();

    public static FletValue Min(FletValue left, FletValue right) =>
        Unwrap(FletStandardFunctions.Extreme(left, right, maximum: false));

    public static FletValue Max(FletValue left, FletValue right) =>
        Unwrap(FletStandardFunctions.Extreme(left, right, maximum: true));

    public static FletValue MinOf(FletValue values) => Unwrap(FletStandardFunctions.ExtremeOf(values, maximum: false));

    public static FletValue MaxOf(FletValue values) => Unwrap(FletStandardFunctions.ExtremeOf(values, maximum: true));

    public static FletValue Clamp(FletValue value, FletValue minimum, FletValue maximum) =>
        Unwrap(FletStandardFunctions.Clamp(value, minimum, maximum));

    public static int ClampInt32(int value, int minimum, int maximum) => ClampOf(value, minimum, maximum);

    public static uint ClampUInt32(uint value, uint minimum, uint maximum) => ClampOf(value, minimum, maximum);

    public static long ClampInt64(long value, long minimum, long maximum) => ClampOf(value, minimum, maximum);

    public static ulong ClampUInt64(ulong value, ulong minimum, ulong maximum) => ClampOf(value, minimum, maximum);

    public static float ClampFloat32(float value, float minimum, float maximum) => ClampOf(value, minimum, maximum);

    public static double ClampFloat64(double value, double minimum, double maximum) =>
        ClampOf(value, minimum, maximum);

    public static long Length(FletValue value) => Unwrap(FletStandardFunctions.Length(value)).AsInteger();

    public static long StringLength(string value) => value.Length;

    /// <summary><c>Error(code, message)</c> of two typed Strings, built (and refused, for a null) as from boxed values.</summary>
    public static FletValue CreateStringError(string? code, string? message) =>
        IlDynamicOperations.CreateError([IlDynamicOperations.BoxString(code), IlDynamicOperations.BoxString(message)]);

    /// <summary><c>Error(message)</c> of a typed String, built (and refused, for a null) as from a boxed value.</summary>
    public static FletValue CreateMessageError(string? message) =>
        IlDynamicOperations.CreateError([IlDynamicOperations.BoxString(message)]);

    /// <summary><c>error.code</c> of an Error value as the standard library reads it; null for any other receiver.</summary>
    public static string? ErrorCode(FletValue value) => value.Kind == FletValueKind.Error ? value.AsError().Code : null;

    /// <summary><c>error.message</c> of an Error value as the standard library reads it; null for any other receiver.</summary>
    public static string? ErrorMessage(FletValue value) =>
        value.Kind == FletValueKind.Error ? value.AsError().Message : null;

    /// <summary>
    /// <c>str</c> of a scalar, boxed as the native receives it: the native's own text, an active display context
    /// included. Displaying a scalar cannot fail, so the native call's error wrapping has nothing to wrap.
    /// </summary>
    public static string DisplayScalar(FletValue value) => value.ToDisplayString();

    /// <summary><see cref="DisplayScalar"/> of an Int: its digits, unless a display is under way somewhere.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string DisplayInt64(long value) =>
        FletValue.NoDisplayUnderWay
            ? value.ToString(CultureInfo.InvariantCulture)
            : FletValue.FromInteger(value).ToDisplayString();

    /// <summary><see cref="DisplayScalar"/> of a String: itself, unless null, long, or a display is under way.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string DisplayString(string? value) =>
        value is not null && value.Length <= FletValue.TopLevelStringLimit && FletValue.NoDisplayUnderWay
            ? value
            : IlDynamicOperations.BoxString(value).ToDisplayString();

    // The standard library's String members (StandardFletModule.RegisterStringMembers), for a receiver and
    // arguments the emitter has already found non-null: the same ordinal comparisons, invariant casing and
    // bounds. A null result is a refusal, which the general path turns into the member's own error.

    // A search for one character is made as the character's own search, which skips the general one's dispatch; an
    // ordinal search compares code units, so the answer is the same.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool StringContains(string value, string search) =>
        search.Length == 1 ? value.Contains(search[0]) : value.Contains(search, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool StringStartsWith(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool StringEndsWith(string value, string suffix) =>
        suffix.Length == 1
            ? value.Length != 0 && value[^1] == suffix[0]
            : value.EndsWith(suffix, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long StringIndexOf(string value, string search) =>
        search.Length == 1 ? value.IndexOf(search[0]) : value.IndexOf(search, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? StringSubstringFrom(string value, long start) =>
        (ulong)start <= (ulong)value.Length ? value[(int)start..] : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? StringSubstring(string value, long start, long length) =>
        (ulong)start <= (ulong)value.Length && (ulong)length <= (ulong)(value.Length - start)
            ? value.Substring((int)start, (int)length)
            : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? StringReplace(string value, string search, string replacement) =>
        search.Length == 0 ? null : value.Replace(search, replacement, StringComparison.Ordinal);

    public static string StringTrim(string value) => value.Trim();

    public static string StringToUpper(string value) => value.ToUpperInvariant();

    public static string StringToLower(string value) => value.ToLowerInvariant();

    public static string TypeOf(FletValue value) => FletStandardFunctions.TypeOf(value);

    public static FletValue Range(FletValue start, FletValue end, FletValue step, int contextId) =>
        Unwrap(FletStandardFunctions.Range(IlDynamicOperations.GetRuntime(contextId), start, end, step));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T ClampOf<T>(T value, T minimum, T maximum)
        where T : System.Numerics.INumber<T>
    {
        if (FletStandardFunctions.TryClamp(value, minimum, maximum, out T result))
            return result;
        ThrowClampBounds(minimum, maximum);
        return result;
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowClampBounds<T>(T minimum, T maximum)
        where T : System.Numerics.INumber<T> =>
        throw Failure(
            FletStandardFunctions.InvalidArgumentCode,
            FletStandardFunctions.ClampBoundsFailure(
                FletStandardFunctions.FormatNumber(minimum),
                FletStandardFunctions.FormatNumber(maximum)));

    private static FletValue Unwrap(FletCallResult result) =>
        result.IsSuccess ? result.Value : throw Failure(result.Error!.Code, result.Error.Message);

    private static InvalidOperationException Failure(string code, string message) => new($"{code}: {message}");
}
