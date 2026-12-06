using Froglet.Compilation.Il;
using Froglet.Runtime;
using Froglet.StandardLibrary.Mathematics;

namespace Froglet.Compilation.C;

/// <summary>
/// std.math's natives natively (StandardMathModule.cs): the C library's <c>math.h</c>, which the runtime header
/// includes, called directly with doubles. <c>round</c> is the runtime's <c>froglet_round</c> (half away from zero, exact: some C
/// libraries' <c>round</c> is <c>floor(x + 0.5)</c>), and
/// C's <c>pow</c> is the one it follows; <c>isnan</c> and <c>isfinite</c> are macros, which a call names just as well.
/// </summary>
internal static class FletCMath
{
    internal static void Register()
    {
        IlValueType number = IlValueType.FromDynamic(FletTypeFacts.Float);
        foreach ((string name, int arguments) in StandardMathModule.Natives)
        {
            (string function, IlValueType result) = name switch
            {
                "abs" => ("fabs", number),
                "round" => ("froglet_round", number),
                "isNaN" => ("isnan", IlValueType.Boolean),
                "isFinite" => ("isfinite", IlValueType.Boolean),
                _ => (name, number)
            };
            CNativeFunctions.Register(StandardMathModule.NativeHostModule + "." + name, arguments,
                new CNativeFunctions.Native(Enumerable.Repeat(number, arguments).ToArray(), result, function,
                    TakesStatus: false));
        }
    }
}
