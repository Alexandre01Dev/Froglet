using System.Reflection;
using Froglet.Compilation.Il;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Security (audit of 2026-11-25): the filter every generated <c>catch</c> holds. A script catches its own errors and
/// the runtime's; never the end of its budget or of the call stack, whatever wrapped them on the way, nor what is the
/// host's own trouble.
/// </summary>
public sealed class IlCatchFilterTests
{
    private static readonly Exception Budget = new FletIlInstructionBudgetExceededException(100, 100);
    private static readonly Exception Depth = new FletIlCallDepthExceededException();

    [Fact]
    public void ScriptAndRuntimeErrors_AreCatchable()
    {
        Assert.True(IlDynamicOperations.IsCatchableByScript(new InvalidOperationException("FLET2005: Index out of range.")));
        Assert.True(IlDynamicOperations.IsCatchableByScript(new DivideByZeroException()));
        Assert.True(IlDynamicOperations.IsCatchableByScript(new OverflowException()));
        Assert.True(IlDynamicOperations.IsCatchableByScript(
            new InvalidOperationException("FLET3001: Native member failed.", new ArgumentException("inner"))));
    }

    [Fact]
    public void TheEndOfABudgetOrOfTheCallStack_IsNotCatchable_HoweverItIsWrapped()
    {
        foreach (Exception limit in new[] { Budget, Depth })
        {
            Assert.False(IlDynamicOperations.IsCatchableByScript(limit));
            Assert.False(IlDynamicOperations.IsCatchableByScript(new TargetInvocationException(limit)));
            Assert.False(IlDynamicOperations.IsCatchableByScript(
                new InvalidOperationException("FLET3001: Native member 'x' failed.", new TargetInvocationException(limit))));
            Assert.Same(limit, IlDynamicOperations.FindLimit(new InvalidOperationException("outer", new TargetInvocationException(limit))));
        }
        Assert.Null(IlDynamicOperations.FindLimit(new InvalidOperationException("FLET2005: no limit here")));
    }

    /// <summary>Audit H5: a limit in any branch of an AggregateException, not only the first, is found.</summary>
    [Fact]
    public void ALimitAnywhereInAnAggregate_IsNotCatchable()
    {
        foreach (Exception limit in new[] { Budget, Depth })
        {
            var aggregate = new AggregateException(new InvalidOperationException("FLET2005: first"), new ArgumentException("second"),
                new InvalidOperationException("third", new AggregateException(new DivideByZeroException(), limit)));
            Assert.False(IlDynamicOperations.IsCatchableByScript(aggregate));
            Assert.Same(limit, IlDynamicOperations.FindLimit(aggregate));
        }
        var harmless = new AggregateException(new InvalidOperationException("FLET2005: a"), new DivideByZeroException());
        Assert.True(IlDynamicOperations.IsCatchableByScript(harmless));
        Assert.Null(IlDynamicOperations.FindLimit(harmless));
        Assert.False(IlDynamicOperations.IsCatchableByScript(new AggregateException(new DivideByZeroException(), new OutOfMemoryException())));
    }

    [Fact]
    public void TheHostsOwnTrouble_IsNotCatchable()
    {
        Assert.False(IlDynamicOperations.IsCatchableByScript(new OutOfMemoryException()));
        Assert.False(IlDynamicOperations.IsCatchableByScript(new InsufficientExecutionStackException()));
        Assert.False(IlDynamicOperations.IsCatchableByScript(new InvalidOperationException("wrapped", new OutOfMemoryException())));
        Assert.False(IlDynamicOperations.IsCatchableByScript("not an exception"));
    }

    /// <summary>
    /// Audit H4: the filter looks 64 exceptions deep. A longer chain is refused rather than left unlooked at, even
    /// with nothing harmful in it: what sits below the 64th (here a budget run out) is never read.
    /// </summary>
    [Fact]
    public void AChainDeeperThanTheFilterLooks_IsNotCatchable()
    {
        Assert.True(IlDynamicOperations.IsCatchableByScript(Chain(30, null)));
        Assert.True(IlDynamicOperations.IsCatchableByScript(Chain(64, null)));
        Assert.False(IlDynamicOperations.IsCatchableByScript(Chain(65, null)));
        Assert.False(IlDynamicOperations.IsCatchableByScript(Chain(100, null)));
        Assert.False(IlDynamicOperations.IsCatchableByScript(Chain(100, Budget)));
        Assert.False(IlDynamicOperations.IsCatchableByScript(Chain(30, Budget)));
        Assert.Same(Budget, IlDynamicOperations.FindLimit(Chain(30, Budget)));
        // An aggregate counts its branches one level deeper than itself.
        Assert.True(IlDynamicOperations.IsCatchableByScript(Chain(30, new AggregateException(Chain(30, null)))));
        Assert.False(IlDynamicOperations.IsCatchableByScript(Chain(30, new AggregateException(Chain(40, null)))));
    }

    // <paramref name="length"/> exceptions, each wrapping the next; the last wraps <paramref name="bottom"/> if any.
    private static Exception Chain(int length, Exception? bottom)
    {
        Exception? exception = bottom;
        for (int i = 0; i < length; i++)
            exception = new InvalidOperationException($"FLET2005: level {length - i}", exception);
        return exception!;
    }

    [Fact]
    public void AWrappedLimit_IsReportedAsThatLimit()
    {
        Assert.Equal("FLET5001", IlDynamicOperations.GetExceptionValue(new TargetInvocationException(Budget)).AsError().Code);
        Assert.Equal("FLET5002", IlDynamicOperations.GetExceptionValue(
            new InvalidOperationException("FLET3001: wrapped", Depth)).AsError().Code);
    }
}
