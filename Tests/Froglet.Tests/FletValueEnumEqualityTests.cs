using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Equality of enum values: decided on the names alone when they differ or carry no payload, without the
/// structural walk, and still structural for a payload.
/// </summary>
public sealed class FletValueEnumEqualityTests
{
    private static FletValue Enum(string enumName, string variant, params FletValue[] payload) =>
        FletValue.FromEnumValue(new FletArrayEnumValue(enumName, variant, payload));

    [Fact]
    public void WithoutPayload_EqualByEnumAndVariant()
    {
        Assert.True(Enum("SyntaxKind", "Dot").Equals(Enum("SyntaxKind", "Dot")));
        Assert.False(Enum("SyntaxKind", "Dot").Equals(Enum("SyntaxKind", "Comma")));
        Assert.False(Enum("SyntaxKind", "Dot").Equals(Enum("TokenKind", "Dot")));
        Assert.False(Enum("SyntaxKind", "Dot").Equals(FletValue.FromString("Dot")));
    }

    [Fact]
    public void WithPayload_StillComparedStructurally()
    {
        FletValue some = Enum("Option", "Some", FletValue.FromInteger(1));
        Assert.True(some.Equals(Enum("Option", "Some", FletValue.FromFloat(1.0))));
        Assert.False(some.Equals(Enum("Option", "Some", FletValue.FromInteger(2))));
        Assert.False(some.Equals(Enum("Option", "None")));
        Assert.True(Enum("Box", "Of", some).Equals(Enum("Box", "Of", Enum("Option", "Some", FletValue.FromInteger(1)))));
    }

    [Fact]
    public void WithoutPayload_AllocatesNothing()
    {
        FletValue left = Enum("SyntaxKind", "Dot");
        FletValue right = Enum("SyntaxKind", "Dot");
        FletValue other = Enum("SyntaxKind", "Comma");
        left.Equals(right);
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool same = true;
        for (int index = 0; index < 1000; index++)
            same &= left.Equals(right) && !left.Equals(other);
        Assert.True(same);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
