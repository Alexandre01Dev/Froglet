using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Froglet.Compilation.Il;

/// <summary>
/// The range tests behind a numeric conversion in generated IL. A conversion that can lose a value at a
/// contract — a parameter, a typed local or global, a type check, a record field, a return — is tested here
/// and fails with that contract's error, which is what the virtual machine reports: it holds every integer in
/// 64 bits and every float in 64, so a value only ever meets an exact width at a contract. A checked
/// <c>conv.ovf</c> would report FLET2003 instead, which belongs to arithmetic overflow alone.
/// </summary>
/// <remarks>
/// The tests are predicates so the generated code decides what a failure does: throw at once, or record it
/// and throw later, as a return inside a <c>try</c> must so that its own handler cannot catch the return
/// contract. They are small enough for the JIT to inline, and the throw lives in its own method so it does
/// not stop them being inlined.
/// </remarks>
public static class IlNumericConversions
{
    public static float ToFloat32Checked(double value)
    {
        if (double.IsFinite(value) && value is < -float.MaxValue or > float.MaxValue)
            throw new OverflowException("The value is outside the Float32 range.");
        return (float)value;
    }

    /// <summary>Whether a signed 64-bit value lies in <paramref name="minimum"/>..<paramref name="maximum"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool FitsSigned(long value, long minimum, long maximum) => value >= minimum && value <= maximum;

    /// <summary>Whether an unsigned 64-bit value is at most <paramref name="maximum"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool FitsUnsigned(ulong value, ulong maximum) => value <= maximum;

    /// <summary>
    /// Whether a 64-bit float is a Float32: inside float's finite range, or an infinity or NaN, which Float32
    /// holds too — the virtual machine's own Float32 contract.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool FitsFloat32(double value) =>
        !double.IsFinite(value) || value is >= -float.MaxValue and <= float.MaxValue;

    /// <summary>
    /// Fails a numeric contract. <paramref name="failure"/> is the whole error, code first
    /// (<c>"FLET2005: …"</c>), which is how every runtime error leaves generated code.
    /// </summary>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void FailContract(string failure) => throw new InvalidOperationException(failure);
}
