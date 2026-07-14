namespace Froglet.Runtime;

/// <summary>Describes one canonical numeric representation shared by Froglet backends.</summary>
public sealed record FletNumericType
{
    internal FletNumericType(
        string canonicalName,
        Type clrType,
        int bitWidth,
        bool isInteger,
        bool isSigned,
        decimal? minimumIntegerValue = null,
        decimal? maximumIntegerValue = null)
    {
        CanonicalName = canonicalName;
        ClrType = clrType;
        BitWidth = bitWidth;
        IsInteger = isInteger;
        IsSigned = isSigned;
        MinimumIntegerValue = minimumIntegerValue;
        MaximumIntegerValue = maximumIntegerValue;
    }

    public string CanonicalName { get; }

    public Type ClrType { get; }

    public int BitWidth { get; }

    public bool IsInteger { get; }

    public bool IsFloatingPoint => !IsInteger;

    public bool IsSigned { get; }

    public bool IsUnsigned => IsInteger && !IsSigned;

    public decimal? MinimumIntegerValue { get; }

    public decimal? MaximumIntegerValue { get; }

    internal bool Contains(long value)
    {
        if (!IsInteger)
            return true;

        decimal decimalValue = value;
        return decimalValue >= MinimumIntegerValue && decimalValue <= MaximumIntegerValue;
    }

    internal bool Contains(double value)
    {
        if (IsInteger)
            return false;
        if (double.IsNaN(value) || double.IsInfinity(value) || BitWidth == 64)
            return true;

        return value is >= -float.MaxValue and <= float.MaxValue;
    }
}
