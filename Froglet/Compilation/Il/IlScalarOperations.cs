namespace Froglet.Compilation.Il;

public static class IlScalarOperations
{
    public static bool Float32Equals(float left, float right) => left.Equals(right); // NOSONAR: Froglet's == on Float is exact, NaN equal to itself, as the VM

    public static bool Float64Equals(double left, double right) => left.Equals(right); // NOSONAR: Froglet's == on Float is exact, NaN equal to itself, as the VM

    public static bool StringEquals(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    public static bool StringIsTruthy(string? value) => !string.IsNullOrEmpty(value);

    public static float DivideFloat32(float left, float right)
    {
        if (right == 0)
            throw new DivideByZeroException("Froglet division by zero.");
        return left / right;
    }

    public static double DivideFloat64(double left, double right)
    {
        if (right == 0)
            throw new DivideByZeroException("Froglet division by zero.");
        return left / right;
    }

    public static float RemainderFloat32(float left, float right)
    {
        if (right == 0)
            throw new DivideByZeroException("Froglet division by zero.");
        return left % right;
    }

    public static double RemainderFloat64(double left, double right)
    {
        if (right == 0)
            throw new DivideByZeroException("Froglet division by zero.");
        return left % right;
    }
}
