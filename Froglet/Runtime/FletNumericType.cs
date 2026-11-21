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
        // A range test on every typed store used to convert the value to decimal and compare twice. The bounds
        // are fixed, so they are clamped to the Int64 range once; a missing bound accepts nothing, exactly as
        // the lifted decimal comparison against null did.
        _hasIntegerBounds = minimumIntegerValue.HasValue && maximumIntegerValue.HasValue &&
            minimumIntegerValue.Value <= long.MaxValue && maximumIntegerValue.Value >= long.MinValue;
        if (_hasIntegerBounds)
        {
            _minimumInteger = minimumIntegerValue!.Value <= long.MinValue
                ? long.MinValue
                : (long)decimal.Ceiling(minimumIntegerValue.Value);
            _maximumInteger = maximumIntegerValue!.Value >= long.MaxValue
                ? long.MaxValue
                : (long)decimal.Floor(maximumIntegerValue.Value);
        }
    }

    private readonly bool _hasIntegerBounds;
    private readonly long _minimumInteger;
    private readonly long _maximumInteger;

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

        return _hasIntegerBounds && value >= _minimumInteger && value <= _maximumInteger;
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
