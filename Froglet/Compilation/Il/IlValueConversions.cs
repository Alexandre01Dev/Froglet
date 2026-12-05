using System.Linq.Expressions;
using System.Reflection;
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
}
