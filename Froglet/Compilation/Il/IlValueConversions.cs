using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Froglet.Runtime;

namespace Froglet.Compilation.Il;

/// <summary>
/// Conversions between a <see cref="FletValue"/> and a generated method's parameter or result types, as expression
/// trees, for a call compiled once rather than converted through <see cref="object"/> on every call. Each one is the
/// conversion <see cref="FletIlCompiledFunction.ConvertFletValue"/> (arguments) or
/// <see cref="IlNativeCallOperations.ToFletValue"/> (results) makes for that type, its failures included; a type with
/// no direct form goes through those two, boxed, as before.
/// </summary>
internal static class IlValueConversions
{
    private static MethodInfo Method(string name) =>
        typeof(IlValueConversions).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>The argument <paramref name="value"/> (a FletValue) as a parameter of type <paramref name="type"/>.</summary>
    internal static Expression Argument(Expression value, Type type)
    {
        if (type == typeof(FletValue))
            return value;
        if (type == typeof(long) || type == typeof(int) || type == typeof(short) || type == typeof(sbyte) ||
            type == typeof(ulong) || type == typeof(uint) || type == typeof(ushort) || type == typeof(byte))
        {
            // Convert.ChangeType from a long: an OverflowException outside the narrower type's range.
            return Expression.ConvertChecked(Expression.Call(Method(nameof(ArgumentInteger)), value), type);
        }
        if (type == typeof(double) || type == typeof(float))
            return Expression.Convert(Expression.Call(Method(nameof(ArgumentFloat)), value), type);
        if (type == typeof(bool))
            return Expression.Call(Method(nameof(ArgumentBoolean)), value);
        if (type == typeof(string))
            return Expression.Call(Method(nameof(ArgumentString)), value);
        return Expression.Convert(
            Expression.Call(
                typeof(FletIlCompiledFunction).GetMethod(
                    nameof(FletIlCompiledFunction.ConvertFletValue), BindingFlags.NonPublic | BindingFlags.Static)!,
                value,
                Expression.Constant(type)),
            type);
    }

    /// <summary>The value of <paramref name="call"/> as a FletValue.</summary>
    internal static Expression Result(Expression call)
    {
        Type type = call.Type;
        if (type == typeof(void))
            return Expression.Block(call, Expression.Constant(FletValue.Null));
        if (type == typeof(FletValue))
            return call;
        if (type == typeof(long) || type == typeof(int) || type == typeof(short) || type == typeof(sbyte) ||
            type == typeof(uint) || type == typeof(ushort) || type == typeof(byte))
        {
            return Expression.Call(
                typeof(FletValue).GetMethod(nameof(FletValue.FromInteger))!, Expression.Convert(call, typeof(long)));
        }
        if (type == typeof(ulong))
            return Expression.Call(Method(nameof(ResultUInt64)), call);
        if (type == typeof(double) || type == typeof(float))
        {
            return Expression.Call(
                typeof(FletValue).GetMethod(nameof(FletValue.FromFloat))!, Expression.Convert(call, typeof(double)));
        }
        if (type == typeof(bool))
            return Expression.Call(typeof(FletValue).GetMethod(nameof(FletValue.FromBoolean))!, call);
        if (type == typeof(string))
            return Expression.Call(Method(nameof(ResultString)), call);
        return Expression.Call(
            typeof(IlNativeCallOperations).GetMethod(nameof(IlNativeCallOperations.ToFletValue))!,
            Expression.Convert(call, typeof(object)));
    }

    // A null argument for a value type: ConvertFletValue gives null, which unboxing refuses.
    private static long ArgumentInteger(FletValue value) =>
        value.Kind == FletValueKind.Null ? throw new NullReferenceException() : value.AsInteger();

    private static double ArgumentFloat(FletValue value) =>
        value.Kind == FletValueKind.Null ? throw new NullReferenceException() : value.AsFloat();

    private static bool ArgumentBoolean(FletValue value) =>
        value.Kind == FletValueKind.Null ? throw new NullReferenceException() : value.AsBoolean();

    private static string? ArgumentString(FletValue value) =>
        value.Kind == FletValueKind.Null ? null : value.AsString();

    private static FletValue ResultUInt64(ulong value) => value <= long.MaxValue
        ? FletValue.FromInteger((long)value)
        : throw new OverflowException("UInt64 native arguments currently require values within Int64 range.");

    private static FletValue ResultString(string? value) => value is null ? FletValue.Null : FletValue.FromString(value);

    // A nullable scalar (IlNullableScalarType) and its dynamic form. The acceptance tests answer only the values the
    // contract surely accepts, so anything else still meets the general check and its error; the unboxing is then
    // the scalar's own, failing as a dynamic value meeting a typed slot fails. A default FletValue is null, built
    // in place so that the JIT sees a null reference slot.

    internal static MethodInfo NullableMethod(string name) =>
        typeof(IlValueConversions).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;

    internal static MethodInfo NullableGenericMethod(string name, Type scalar) =>
        NullableMethod(name).MakeGenericMethod(scalar);

    /// <summary>Whether a nullable scalar holds a value: a comparison with the null literal, in one call.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasValue<T>(T? value) where T : struct => value.HasValue;

    /// <summary>The null literal as a nullable scalar.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T? NoValue<T>() where T : struct => null;

    /// <summary>
    /// A nullable scalar read as its scalar where the scalar's contract is checked: null meets the general check,
    /// which refuses it with its own error.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Narrow<T>(T? value, string expectedType, int contextId) where T : struct =>
        value.HasValue ? value.GetValueOrDefault() : NarrowNull<T>(expectedType, contextId);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T NarrowNull<T>(string expectedType, int contextId) where T : struct
    {
        IlDynamicOperations.CheckType(FletValue.Null, expectedType, contextId);
        return default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BoxNullableInt64(long? value) =>
        value.HasValue ? FletValue.FromInteger(value.GetValueOrDefault()) : default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BoxNullableFloat64(double? value) =>
        value.HasValue ? FletValue.FromFloat(value.GetValueOrDefault()) : default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue BoxNullableBoolean(bool? value) =>
        value.HasValue ? FletValue.BooleanOf(value.GetValueOrDefault()) : default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNullableInt64(FletValue value) =>
        value.Kind is FletValueKind.Null or FletValueKind.Integer;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNullableFloat64(FletValue value) =>
        value.Kind is FletValueKind.Null or FletValueKind.Integer or FletValueKind.Float;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNullableBoolean(FletValue value) => value.Kind is FletValueKind.Null or FletValueKind.Bool;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long? UnboxNullableInt64(FletValue value) =>
        value.Kind == FletValueKind.Null ? null : IlDynamicOperations.UnboxInt64(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double? UnboxNullableFloat64(FletValue value) =>
        value.Kind == FletValueKind.Null ? null : IlDynamicOperations.UnboxFloat64(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool? UnboxNullableBoolean(FletValue value) =>
        value.Kind == FletValueKind.Null ? null : IlDynamicOperations.UnboxBoolean(value);
}
