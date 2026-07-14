namespace Froglet.Compilation.Il;

internal static class IlNumericConversions
{
    public static float ToFloat32Checked(double value)
    {
        if (double.IsFinite(value) && value is < -float.MaxValue or > float.MaxValue)
            throw new OverflowException("The value is outside the Float32 range.");
        return (float)value;
    }
}
