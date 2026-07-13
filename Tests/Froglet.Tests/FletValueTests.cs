using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class FletValueTests
{
    [Fact]
    public void NumericEquality_HasAConsistentHashCodeAcrossKinds()
    {
        FletValue integer = FletValue.FromInteger(42);
        FletValue floatingPoint = FletValue.FromFloat(42.0);

        Assert.Equal(integer, floatingPoint);
        Assert.Equal(integer.GetHashCode(), floatingPoint.GetHashCode());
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
