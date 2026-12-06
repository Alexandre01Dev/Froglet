using Froglet.Compilation.Il;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The typed lowering's flow states share their globals until one of them writes one: a write through a state, or
/// through any clone of it, is seen by that state only.
/// </summary>
public sealed class IlFlowStateTests
{
    private static readonly IlValueType Int = IlValueType.FromDynamic(FletTypeFacts.Int);

    [Fact]
    public void Clone_SharesGlobalsUntilAWrite()
    {
        FlowState source = new([null], [null, IlValueType.String], []);
        FlowState clone = source.Clone();
        Assert.Same(source.Globals, clone.Globals);

        clone.SetGlobal(0, Int);
        Assert.Equal(Int, clone.Globals[0]);
        Assert.Null(source.Globals[0]);

        source.SetGlobal(1, Int);
        Assert.Equal(Int, source.Globals[1]);
        Assert.Equal(IlValueType.String, clone.Globals[1]);
    }

    [Fact]
    public void Write_ThroughTheOriginal_DoesNotReachAnEarlierClone()
    {
        FlowState source = new([], [null], []);
        FlowState first = source.Clone();
        FlowState second = first.Clone();
        source.SetGlobal(0, Int);
        Assert.Null(first.Globals[0]);
        Assert.Null(second.Globals[0]);
        second.SetGlobal(0, IlValueType.String);
        Assert.Null(first.Globals[0]);
        Assert.Equal(Int, source.Globals[0]);
    }

    [Fact]
    public void GlobalsStoredOnSomePaths_RunAsOnTheVm() => IlTypedRepresentationTests.AssertSameAsVm("""
        var counter = 0;
        var label = "start";
        fun step(i: Int): Int {
            if (i % 2 == 0) { counter = counter + i; } else { label = "odd " + str(i); }
            if (i % 3 == 0) { return counter; }
            return counter + 1;
        }
        var i = 0;
        var total = 0;
        while (i < 10) { total += step(i); i += 1; }
        print(str(total) + " " + str(counter) + " " + label);
        """);
}
