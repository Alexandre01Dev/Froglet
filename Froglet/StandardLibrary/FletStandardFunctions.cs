using System.Globalization;
using System.Numerics;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary;

/// <summary>
/// The rules behind the standard-library globals of FROGLET_SPEC.md §13, written once. The virtual machine's
/// natives in <see cref="StandardFletModule"/> call them with the values on its stack; typed IL calls the same
/// methods, through <c>IlStandardOperations</c>, with the values in their exact CLR types. Neither backend
/// restates a rule, so they cannot drift apart.
/// </summary>
/// <remarks>
/// Nothing here allocates on success except <see cref="Range"/>, whose result is the allocation. A failure
/// builds its message, which is the only time a message is built.
/// </remarks>
internal static class FletStandardFunctions
{
    /// <summary>A number has no representation in the requested type: NaN, an infinity, or out of range.</summary>
    internal const string ConversionCode = "FLET2009";

    /// <summary>The program called <c>panic</c>.</summary>
    internal const string PanicCode = "FLET2010";

    /// <summary>An <c>assert</c> condition was false.</summary>
    internal const string AssertionCode = "FLET2011";

    /// <summary>A standard-library argument of the wrong kind or value, as for every std member (§8).</summary>
    internal const string InvalidArgumentCode = "FLET3002";

    /// <summary>The empty-collection error <c>pop</c>, <c>peek</c> and <c>last</c> already report.</summary>
    internal const string EmptyCollectionCode = "FLET2507";

    /// <summary>The range rules of the <c>for</c> loop, shared by <c>range</c>.</summary>
    internal const string ZeroStepCode = "FLET2505";

    internal const string TypeContractCode = "FLET2005";

    internal const string MissingRuntimeCode = "FLET9033";

    internal const string DefaultAssertionMessage = "Assertion failed";

    // -2^63 and 2^63 are both exact doubles. Every double in [-2^63, 2^63) truncates to an Int64, and NaN fails
    // both comparisons, so one range test covers NaN, the infinities and every out-of-range value.
    private const double SmallestTruncatable = -9223372036854775808.0;
    private const double FirstUntruncatable = 9223372036854775808.0;

    // ---------------------------------------------------------------------------------------------------
    // Int and Float
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Truncates toward zero. False for NaN, an infinity, or a value whose truncation is outside Int64.
    /// </summary>
    internal static bool TryTruncateToInt(double value, out long result)
    {
        if (value >= SmallestTruncatable && value < FirstUntruncatable)
        {
            result = (long)value;
            return true;
        }

        result = 0;
        return false;
    }

    internal static string FloatToIntFailure(double value) => double.IsNaN(value) || double.IsInfinity(value)
        ? $"Cannot convert {FormatFloat(value)} to Int."
        : OutOfIntRange(FormatFloat(value));

    internal static string UInt64ToIntFailure(ulong value) =>
        OutOfIntRange(value.ToString(CultureInfo.InvariantCulture));

    private static string OutOfIntRange(string value) =>
        $"Cannot convert {value} to Int: it is outside the Int range " +
        $"{long.MinValue.ToString(CultureInfo.InvariantCulture)}..{long.MaxValue.ToString(CultureInfo.InvariantCulture)}.";

    internal static FletCallResult ToInt(FletValue value)
    {
        switch (value.Kind)
        {
            case FletValueKind.Integer:
                return FletCallResult.Success(value);
            case FletValueKind.Float:
                double number = value.AsFloat();
                return TryTruncateToInt(number, out long truncated)
                    ? FletCallResult.Success(FletValue.FromInteger(truncated))
                    : FletCallResult.Failure(ConversionCode, FloatToIntFailure(number));
            default:
                return NotANumber("Int", value);
        }
    }

    /// <summary>
    /// <c>x.toFixed(digits)</c>: <see cref="FormatFixed"/> of an Int or a Float; digits outside 0..20 is FLET3002.
    /// </summary>
    internal static FletCallResult ToFixed(FletValue value, FletValue digits)
    {
        if (!IsNumber(value))
            return NotANumber("toFixed", value);
        if (digits.Kind != FletValueKind.Integer || digits.AsInteger() is < 0 or > 20)
            return FletCallResult.Failure(InvalidArgumentCode, "toFixed expects a number of digits from 0 to 20.");
        return FletCallResult.Success(FletValue.FromString(FormatFixed(value.AsFloat(), (int)digits.AsInteger())));
    }

    /// <summary>
    /// A double with <paramref name="digits"/> figures after the point, as JavaScript's toFixed writes it below 1e21:
    /// n, the integer closest to |value| * 10^digits computed exactly (the larger on a tie), with "-" when value &lt; 0
    /// (so -0 gives "0.00" and -0.001 "-0.00"). From 1e21 up the exact integer digits, where JavaScript switches to
    /// its exponent form; NaN and the infinities by name. The C runtime's froglet_text_to_fixed and the web build's
    /// $tf write the same.
    /// </summary>
    internal static string FormatFixed(double value, int digits)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value < 0 ? "-Infinity" : "Infinity";
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(value));
        int biased = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xFFFFFFFFFFFFFL;
        long m = biased == 0 ? mantissa : mantissa | (1L << 52);
        int e = biased == 0 ? -1074 : biased - 1075;
        BigInteger scaled = m * BigInteger.Pow(10, digits);
        BigInteger n = e >= 0 ? scaled << e : (scaled + (BigInteger.One << (-e - 1))) >> -e;
        string text = n.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        if (digits > 0)
            text = text[..^digits] + "." + text[^digits..];
        return value < 0 ? "-" + text : text;
    }

    internal static FletCallResult ToFloat(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer => FletCallResult.Success(FletValue.FromFloat(value.AsInteger())),
        FletValueKind.Float => FletCallResult.Success(value),
        _ => NotANumber("Float", value)
    };

    // ---------------------------------------------------------------------------------------------------
    // min, max and clamp
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The two-number rule of <c>min</c> and <c>max</c>: two Ints compare exactly and stay an Int; otherwise
    /// both become Floats and the IEEE 754-2019 minimum or maximum is taken, which propagates NaN and orders
    /// -0.0 below 0.0 (<see cref="Math.Min(double, double)"/>, not C's <c>fmin</c>).
    /// </summary>
    internal static FletCallResult Extreme(FletValue left, FletValue right, bool maximum)
    {
        if (!IsNumber(left) || !IsNumber(right))
        {
            return FletCallResult.Failure(
                InvalidArgumentCode,
                $"{ExtremeName(maximum)} expects two numbers or one List, Set or Deque of numbers, but received " +
                $"'{FletTypeFacts.GetTypeName(left)}' and '{FletTypeFacts.GetTypeName(right)}'.");
        }

        return FletCallResult.Success(PickNumber(left, right, maximum));
    }

    /// <summary>
    /// The collection form: the two-number rule folded from the first element to the last, in iteration
    /// order. An empty collection is <see cref="EmptyCollectionCode"/>, as for <c>pop</c> and <c>last</c>.
    /// </summary>
    internal static FletCallResult ExtremeOf(FletValue values, bool maximum)
    {
        if (!TryGetElementCount(values, out int count))
        {
            return FletCallResult.Failure(
                InvalidArgumentCode,
                $"{ExtremeName(maximum)} with one argument expects a List, Set or Deque of numbers, but received " +
                $"'{FletTypeFacts.GetTypeName(values)}'.");
        }
        if (count == 0)
        {
            return FletCallResult.Failure(
                EmptyCollectionCode,
                $"{ExtremeName(maximum)}() requires a non-empty collection.");
        }

        FletValue result = default;
        for (int index = 0; index < count; index++)
        {
            FletValue element = GetElement(values, index);
            if (!IsNumber(element))
            {
                return FletCallResult.Failure(
                    InvalidArgumentCode,
                    $"{ExtremeName(maximum)} expects a collection of numbers, but it holds a " +
                    $"'{FletTypeFacts.GetTypeName(element)}'.");
            }
            result = index == 0 ? element : PickNumber(result, element, maximum);
        }
        return FletCallResult.Success(result);
    }

    /// <summary>
    /// <c>clamp</c> is <c>min(max(value, minimum), maximum)</c> once the bounds are known to be ordered and not
    /// NaN, so a NaN value stays NaN and the signs of zero follow <c>min</c> and <c>max</c>.
    /// </summary>
    internal static FletCallResult Clamp(FletValue value, FletValue minimum, FletValue maximum)
    {
        if (!IsNumber(value) || !IsNumber(minimum) || !IsNumber(maximum))
        {
            return FletCallResult.Failure(
                InvalidArgumentCode,
                $"clamp expects three numbers, but received '{FletTypeFacts.GetTypeName(value)}', " +
                $"'{FletTypeFacts.GetTypeName(minimum)}' and '{FletTypeFacts.GetTypeName(maximum)}'.");
        }

        if (value.Kind == FletValueKind.Integer &&
            minimum.Kind == FletValueKind.Integer &&
            maximum.Kind == FletValueKind.Integer)
        {
            return TryClamp(value.AsInteger(), minimum.AsInteger(), maximum.AsInteger(), out long clamped)
                ? FletCallResult.Success(FletValue.FromInteger(clamped))
                : FletCallResult.Failure(
                    InvalidArgumentCode,
                    ClampBoundsFailure(FormatNumber(minimum.AsInteger()), FormatNumber(maximum.AsInteger())));
        }

        return TryClamp(value.AsFloat(), minimum.AsFloat(), maximum.AsFloat(), out double result)
            ? FletCallResult.Success(FletValue.FromFloat(result))
            : FletCallResult.Failure(
                InvalidArgumentCode,
                ClampBoundsFailure(FormatNumber(minimum.AsFloat()), FormatNumber(maximum.AsFloat())));
    }

    /// <summary>
    /// The clamp rule for one exact numeric type. <c>T.Min</c> and <c>T.Max</c> are <see cref="Math.Min(double,
    /// double)"/> and its overloads, the same functions <see cref="Extreme"/> uses.
    /// </summary>
    internal static bool TryClamp<T>(T value, T minimum, T maximum, out T result)
        where T : INumber<T>
    {
        if (T.IsNaN(minimum) || T.IsNaN(maximum) || minimum > maximum)
        {
            result = T.Zero;
            return false;
        }

        result = T.Min(T.Max(value, minimum), maximum);
        return true;
    }

    internal static string ClampBoundsFailure(string minimum, string maximum) =>
        $"clamp requires minimum <= maximum, neither of them NaN, but received {minimum} and {maximum}.";

    /// <summary>A number as Froglet displays it: invariant integers, Floats in the "G" form.</summary>
    internal static string FormatNumber<T>(T value)
        where T : INumber<T> =>
        typeof(T) == typeof(double) || typeof(T) == typeof(float)
            ? FormatFloat(double.CreateChecked(value))
            : value.ToString(null, CultureInfo.InvariantCulture);

    private static FletValue PickNumber(FletValue left, FletValue right, bool maximum)
    {
        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
        {
            long x = left.AsInteger();
            long y = right.AsInteger();
            return FletValue.FromInteger(maximum ? Math.Max(x, y) : Math.Min(x, y));
        }

        double a = left.AsFloat();
        double b = right.AsFloat();
        return FletValue.FromFloat(maximum ? Math.Max(a, b) : Math.Min(a, b));
    }

    private static string ExtremeName(bool maximum) => maximum ? "max" : "min";

    // ---------------------------------------------------------------------------------------------------
    // len and typeOf
    // ---------------------------------------------------------------------------------------------------

    /// <summary><c>len(x)</c> is <c>x.length</c> for every type that has one.</summary>
    internal static bool TryGetLength(FletValue value, out long length)
    {
        length = value.Kind switch
        {
            FletValueKind.String => value.AsString().Length,
            FletValueKind.List => value.AsList().Count,
            FletValueKind.Map => value.AsMap().Count,
            FletValueKind.Set => value.AsSet().Count,
            FletValueKind.Deque => value.AsDeque().Count,
            FletValueKind.PriorityQueue => value.AsPriorityQueue().Count,
            _ => -1
        };
        return length >= 0;
    }

    internal static FletCallResult Length(FletValue value) => TryGetLength(value, out long length)
        ? FletCallResult.Success(FletValue.FromInteger(length))
        : FletCallResult.Failure(
            InvalidArgumentCode,
            $"len expects a String or a collection, but received '{FletTypeFacts.GetTypeName(value)}'.");

    /// <summary>The runtime type name every Froglet error message already uses; it is never built here.</summary>
    internal static string TypeOf(FletValue value) => FletTypeFacts.GetTypeName(value);

    // ---------------------------------------------------------------------------------------------------
    // range
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The values <c>for (i in start..end step step)</c> visits, in a new List owned by
    /// <paramref name="runtime"/>. The loop's errors are reused: a non-Int bound is the type check the loop
    /// performs, a zero step is the loop's zero step.
    /// </summary>
    internal static FletCallResult Range(IFletObjectRuntime? runtime, FletValue start, FletValue end, FletValue step)
    {
        foreach (FletValue bound in (ReadOnlySpan<FletValue>)[start, end, step])
        {
            if (bound.Kind != FletValueKind.Integer)
            {
                return FletCallResult.Failure(
                    TypeContractCode,
                    $"Expected a value of type 'Int', found '{FletTypeFacts.GetTypeName(bound)}'.");
            }
        }

        long first = start.AsInteger();
        long limit = end.AsInteger();
        long increment = step.AsInteger();
        if (increment == 0)
            return FletCallResult.Failure(ZeroStepCode, "A range step cannot be zero.");

        // Int128 holds every distance between two Int64s, so neither the count nor the last value overflows.
        Int128 distance = increment > 0 ? (Int128)limit - first : (Int128)first - limit;
        Int128 magnitude = increment > 0 ? increment : -(Int128)increment;
        Int128 count = distance <= 0 ? 0 : (distance + magnitude - 1) / magnitude;
        if (count > Array.MaxLength)
        {
            return FletCallResult.Failure(
                InvalidArgumentCode,
                $"range({FormatNumber(first)}, {FormatNumber(limit)}, {FormatNumber(increment)}) would hold " +
                $"{count.ToString(CultureInfo.InvariantCulture)} values, more than a List can.");
        }
        if (runtime is null)
        {
            return FletCallResult.Failure(
                MissingRuntimeCode,
                "range was called without a runtime to own its List.");
        }

        // In the Int form: 8 bytes an element, where tagged values took 24.
        long[] values = new long[(int)count];
        long current = first;
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = current;
            // The step past the last value may leave Int64; that value is never stored.
            current = unchecked(current + increment);
        }
        return FletCallResult.Success(runtime.AdoptIntegerList(values));
    }

    // ---------------------------------------------------------------------------------------------------
    // panic and assert
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The native forms of <c>panic</c> and <c>assert</c>. A direct call never reaches them: the compiler emits
    /// <c>throw Error(code, message)</c> instead, so <c>assert</c> evaluates its message only on failure. They
    /// apply the same contracts for any other caller.
    /// </summary>
    internal static FletCallResult Panic(FletValue message) => message.Kind == FletValueKind.String
        ? FletCallResult.Failure(PanicCode, message.AsString())
        : ExpectedString(message);

    internal static FletCallResult Assert(FletValue condition, FletValue? message)
    {
        if (condition.Kind != FletValueKind.Bool)
        {
            return FletCallResult.Failure(
                TypeContractCode,
                $"Expected a value of type 'Bool', found '{FletTypeFacts.GetTypeName(condition)}'.");
        }
        if (condition.AsBoolean())
            return FletCallResult.Success(FletValue.Null);
        if (message is not { } text)
            return FletCallResult.Failure(AssertionCode, DefaultAssertionMessage);
        return text.Kind == FletValueKind.String
            ? FletCallResult.Failure(AssertionCode, text.AsString())
            : ExpectedString(text);
    }

    // ---------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------

    internal static bool IsNumber(FletValue value) =>
        value.Kind is FletValueKind.Integer or FletValueKind.Float;

    private static bool TryGetElementCount(FletValue values, out int count)
    {
        count = values.Kind switch
        {
            FletValueKind.List => values.AsList().Count,
            FletValueKind.Set => values.AsSet().Count,
            FletValueKind.Deque => values.AsDeque().Count,
            _ => -1
        };
        return count >= 0;
    }

    // Indexed reads, so folding a collection allocates no enumerator. A Set reads by logical index, which is
    // its own iteration order.
    private static FletValue GetElement(FletValue values, int index) => values.Kind switch
    {
        FletValueKind.List => values.AsList()[index],
        FletValueKind.Set => values.AsSet().GetKeyAt(index),
        _ => values.AsDeque()[index]
    };

    private static FletCallResult NotANumber(string function, FletValue value) => FletCallResult.Failure(
        InvalidArgumentCode,
        $"{function} expects a number, but received '{FletTypeFacts.GetTypeName(value)}'.");

    private static FletCallResult ExpectedString(FletValue value) => FletCallResult.Failure(
        TypeContractCode,
        $"Expected a value of type 'String', found '{FletTypeFacts.GetTypeName(value)}'.");

    private static string FormatFloat(double value) => value.ToString("G", CultureInfo.InvariantCulture);
}
