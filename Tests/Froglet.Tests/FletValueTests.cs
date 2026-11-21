using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class FletValueTests
{
    [Fact]
    public void A_top_level_scalar_displays_exactly_as_through_a_display_context()
    {
        int limit = FletValueDisplayContext.MaximumCharacters - "<output-limit>".Length;
        FletValue[] values =
        [
            FletValue.Null, FletValue.True, FletValue.False, FletValue.FromInteger(-9_007_199_254_740_993),
            FletValue.FromInteger(0), FletValue.FromFloat(0.1), FletValue.FromFloat(-0.0),
            FletValue.FromFloat(double.NaN), FletValue.FromFloat(1e300), FletValue.FromString(""),
            FletValue.FromString("text"), FletValue.FromString(new string('a', limit)),
            FletValue.FromString(new string('a', limit + 1))
        ];

        foreach (FletValue value in values)
            Assert.Equal(value.ToDisplayString(new FletValueDisplayContext(), depth: 0), value.ToDisplayString());
    }

    [Fact]
    public void NumericEquality_HasAConsistentHashCodeAcrossKinds()
    {
        FletValue integer = FletValue.FromInteger(42);
        FletValue floatingPoint = FletValue.FromFloat(42.0);

        Assert.Equal(integer, floatingPoint);
        Assert.Equal(integer.GetHashCode(), floatingPoint.GetHashCode());
    }

    [Fact]
    public void ScalarEqualityAndHashingAllocateNoMemoryAfterWarmup()
    {
        FletValue integer = FletValue.FromInteger(42);
        FletValue floatingPoint = FletValue.FromFloat(42.0);
        FletValue text = FletValue.FromString("allocation-check");
        FletValue sameText = FletValue.FromString("allocation-check");
        int checksum = 0;
        for (int index = 0; index < 20_000; index++)
        {
            checksum = unchecked(checksum + integer.GetHashCode() + text.GetHashCode());
            if (!integer.Equals(floatingPoint) || !text.Equals(sameText))
                throw new InvalidOperationException("Scalar value equality changed during allocation warmup.");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 20_000; index++)
        {
            checksum = unchecked(checksum + integer.GetHashCode() + text.GetHashCode());
            if (!integer.Equals(floatingPoint) || !text.Equals(sameText))
                throw new InvalidOperationException("Scalar values stopped comparing equal.");
        }
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.NotEqual(0, checksum);
        Assert.Equal(0, allocatedBytes);
    }

    [Fact]
    public void Truthiness_MatchesFrogletRules()
    {
        Assert.False(FletValue.Null.IsTruthy());
        Assert.False(FletValue.False.IsTruthy());
        Assert.False(FletValue.FromInteger(0).IsTruthy());
        Assert.False(FletValue.FromFloat(0).IsTruthy());
        Assert.False(FletValue.FromString(string.Empty).IsTruthy());
        Assert.True(FletValue.True.IsTruthy());
        Assert.True(FletValue.FromInteger(1).IsTruthy());
        Assert.True(FletValue.FromString("frog").IsTruthy());
    }
}
