using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Mathematics;

/// <summary>
/// <c>std.math</c> (FROGLET_SPEC.md §13.8): the elementary functions on Floats and the constants π and e, on every
/// backend. <c>include std.math as math;</c> then <c>math.sqrt(dx * dx + dy * dy)</c>, <c>math.PI</c>.
/// </summary>
/// <remarks>
/// <para>
/// Every function takes and returns Floats (an Int argument widens, as for any Float parameter), and follows IEEE 754
/// as C's <c>math.h</c> and JavaScript's <c>Math</c> do: <c>sqrt(-1.0)</c> is NaN, <c>log(0.0)</c> is -Infinity, a
/// NaN argument gives NaN, and nothing fails. <c>round</c> rounds half away from zero (C's <c>round</c>):
/// <c>round(2.5)</c> is 3.0 and <c>round(-2.5)</c> is -3.0, not .NET's default banker's rounding nor JavaScript's
/// half-up (<c>Math.round(-2.5)</c> is -2). <c>pow</c> follows C as well where JavaScript does not:
/// <c>pow(1.0, NaN)</c> and <c>pow(-1.0, Infinity)</c> are 1.0.
/// </para>
/// <para>
/// <c>sqrt</c>, <c>abs</c>, <c>floor</c>, <c>ceil</c>, <c>round</c>, <c>isNaN</c> and <c>isFinite</c> are exact, so
/// every backend gives the same bits. The others are the platform's math library (.NET's <c>Math</c> on the virtual
/// machine and typed IL, the C library natively, the browser's <c>Math</c> on the web): within an ulp of the true
/// value, and two backends may differ in the last bit.
/// </para>
/// <para>
/// The module is Froglet source wrapping the natives of <see cref="NativeHostModule"/>, which every host offering
/// <c>std</c> registers whatever its target (<see cref="NativeMathModule"/>); the C backend (FletCMath) and the web
/// build (JsFunctionEmitter) give the same natives their own implementation.
/// </para>
/// </remarks>
public sealed class StandardMathModule : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.math";

    /// <summary>The native module <c>std.math</c> wraps (<see cref="NativeMathModule"/>).</summary>
    public const string NativeHostModule = "nativemath";

    /// <summary>The natives of <see cref="NativeHostModule"/>, by name, with their argument count.</summary>
    public static IReadOnlyList<(string Name, int Arguments)> Natives { get; } =
    [
        ("sqrt", 1), ("sin", 1), ("cos", 1), ("tan", 1), ("atan2", 2), ("exp", 1), ("log", 1), ("log10", 1),
        ("pow", 2), ("hypot", 2), ("abs", 1), ("floor", 1), ("ceil", 1), ("round", 1), ("isNaN", 1), ("isFinite", 1)
    ];

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module, the same for every target.</summary>
    public const string Text = $$"""
        include {{NativeHostModule}} as host;

        /// π, the ratio of a circle's circumference to its diameter: the Float nearest to it, 3.141592653589793.
        export const PI: Float = 3.141592653589793;

        /// e, the base of the natural logarithm: the Float nearest to it, 2.718281828459045.
        export const E: Float = 2.718281828459045;

        /// The square root of x, correctly rounded; NaN when x is below zero (sqrt(-0.0) is -0.0).
        export fun sqrt(x: Float): Float { return host.sqrt(x); }

        /// The sine of x, in radians.
        export fun sin(x: Float): Float { return host.sin(x); }

        /// The cosine of x, in radians.
        export fun cos(x: Float): Float { return host.cos(x); }

        /// The tangent of x, in radians.
        export fun tan(x: Float): Float { return host.tan(x); }

        /// The angle in radians, from -PI to PI, of the point (x, y) seen from the origin: atan2(1.0, 0.0) is PI / 2.
        export fun atan2(y: Float, x: Float): Float { return host.atan2(y, x); }

        /// e raised to the power x.
        export fun exp(x: Float): Float { return host.exp(x); }

        /// The natural logarithm of x: -Infinity at zero, NaN below it.
        export fun log(x: Float): Float { return host.log(x); }

        /// The base-10 logarithm of x: log10(1000.0) is 3.0; -Infinity at zero, NaN below it.
        export fun log10(x: Float): Float { return host.log10(x); }

        /// x raised to the power y, as C's pow: pow(x, 0.0) and pow(1.0, y) are 1.0 even for a NaN, pow(-8.0, 1.0 / 3.0)
        /// is NaN (a negative base needs an integer exponent).
        export fun pow(x: Float, y: Float): Float { return host.pow(x, y); }

        /// The length of the vector (x, y), sqrt(x * x + y * y) without overflow or underflow on the way; Infinity
        /// when either is infinite, even with a NaN.
        export fun hypot(x: Float, y: Float): Float { return host.hypot(x, y); }

        /// x without its sign: abs(-2.5) is 2.5, abs(-0.0) is 0.0. An Int argument gives a Float.
        export fun abs(x: Float): Float { return host.abs(x); }

        /// The largest integer not above x, as a Float: floor(-2.5) is -3.0.
        export fun floor(x: Float): Float { return host.floor(x); }

        /// The smallest integer not below x, as a Float: ceil(-0.5) is -0.0.
        export fun ceil(x: Float): Float { return host.ceil(x); }

        /// The integer nearest x, as a Float, a half rounded away from zero (C's round): round(2.5) is 3.0,
        /// round(-2.5) is -3.0, round(-0.4) is -0.0. Int(math.round(x)) is the nearest Int.
        export fun round(x: Float): Float { return host.round(x); }

        /// Whether x is NaN (Froglet's == finds NaN equal to itself, so x != x does not tell).
        export fun isNaN(x: Float): Bool { return host.isNaN(x); }

        /// Whether x is neither NaN nor infinite.
        export fun isFinite(x: Float): Bool { return host.isFinite(x); }

        """;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "std.math:1");

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}

/// <summary>
/// The natives <c>std.math</c> wraps, as the virtual machine and the IL tier answer them: .NET's <see cref="System.Math"/>.
/// Every host that registers <c>std</c> registers it by itself, whatever its target (<see cref="FletHostBuilder.Build"/>).
/// </summary>
public sealed class NativeMathModule : IFletModule
{
    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(StandardMathModule.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        Unary(module, "sqrt", System.Math.Sqrt, "The square root.");
        Unary(module, "sin", System.Math.Sin, "The sine, in radians.");
        Unary(module, "cos", System.Math.Cos, "The cosine, in radians.");
        Unary(module, "tan", System.Math.Tan, "The tangent, in radians.");
        Binary(module, "atan2", System.Math.Atan2, "y", "x", "The angle of the point (x, y).");
        Unary(module, "exp", System.Math.Exp, "e raised to the power x.");
        Unary(module, "log", System.Math.Log, "The natural logarithm.");
        Unary(module, "log10", System.Math.Log10, "The base-10 logarithm.");
        Binary(module, "pow", System.Math.Pow, "x", "y", "x raised to the power y.");
        Binary(module, "hypot", double.Hypot, "x", "y", "The length of the vector (x, y).");
        Unary(module, "abs", System.Math.Abs, "x without its sign.");
        Unary(module, "floor", System.Math.Floor, "The largest integer not above x.");
        Unary(module, "ceil", System.Math.Ceiling, "The smallest integer not below x.");
        Unary(module, "round", Round, "The nearest integer, a half away from zero.");
        Predicate(module, "isNaN", double.IsNaN, "Whether x is NaN.");
        Predicate(module, "isFinite", double.IsFinite, "Whether x is neither NaN nor infinite.");
    }

    /// <summary>Half away from zero, as C's <c>round</c>: exact for every double.</summary>
    internal static double Round(double x) => System.Math.Round(x, MidpointRounding.AwayFromZero);

    private static FletNativeParameterInfo Parameter(string name) =>
        new(name, FletTypeFacts.Float, false, "A Float.");

    private static void Unary(FletModuleBuilder module, string name, Func<double, double> function, string summary) =>
        module.NativeFunction(name, 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromFloat(function(arguments[0].AsFloat()))),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(summary, FletTypeFacts.Float, [Parameter("x")]));

    private static void Binary(FletModuleBuilder module, string name, Func<double, double, double> function,
        string first, string second, string summary) =>
        module.NativeFunction(name, 2, 2,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromFloat(function(arguments[0].AsFloat(), arguments[1].AsFloat()))),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(summary, FletTypeFacts.Float, [Parameter(first), Parameter(second)]));

    private static void Predicate(FletModuleBuilder module, string name, Func<double, bool> function, string summary) =>
        module.NativeFunction(name, 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromBoolean(function(arguments[0].AsFloat()))),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface(summary, FletTypeFacts.Bool, [Parameter("x")]));
}
