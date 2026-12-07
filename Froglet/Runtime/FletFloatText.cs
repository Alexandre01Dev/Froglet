using System.Globalization;

namespace Froglet.Runtime;

/// <summary>
/// A Float as text: the shortest decimal that reads back as the same double, as <c>double.ToString("G")</c> writes it
/// (<c>1E+16</c>, <c>0.1</c>, <c>NaN</c>, <c>-Infinity</c>). Every tier displays Floats through this, and the C and web
/// backends write their literals with it, so a value prints and reads back the same everywhere.
/// </summary>
/// <remarks>
/// Some .NET 10 runtimes (10.0.2 on Windows among them) write sixteen digits for a few doubles, 2^-25 and 2^-958 among
/// them, that read back as the double below; later ones write seventeen. Where <c>"G"</c> does not read back, the
/// correctly rounded seventeen digits (<c>"G17"</c>) are written instead: the shortest that does, the same text as the
/// native runtime's <c>froglet_format_f64</c> and as a runtime without that fault.
/// </remarks>
public static class FletFloatText
{
    /// <summary>The shortest round-trip text of <paramref name="value"/>.</summary>
    public static string Shortest(double value)
    {
        string text = value.ToString("G", CultureInfo.InvariantCulture);
        if (!double.IsFinite(value) ||
            (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double back) &&
             BitConverter.DoubleToInt64Bits(back) == BitConverter.DoubleToInt64Bits(value)))
            return text;
        return value.ToString("G17", CultureInfo.InvariantCulture);
    }
}
