using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The async substrate, tested on its own: a future, a scheduler, and the one rule everything else will rest
/// on — a continuation never runs on the thread that handed it over.
/// </summary>
public sealed class FutureTests
{
    [Fact]
    public void AContinuationNeverRunsInlineWhetherTheFutureIsPendingOrAlreadyComplete()
    {
        // The rule that matters most. If a completed future ran its callback inline, a program would observe
        // one ordering when a value happened to be ready and another when it did not, and the difference
        // would only show up under load.
        FletQueueScheduler scheduler = new();
        List<string> order = [];

        FletFuture pending = new(scheduler, 1);
        pending.OnCompleted(_ => order.Add("registered-before"));
        Assert.Empty(order);

        pending.Complete(FletValue.FromInteger(7));
        Assert.Empty(order);
        Assert.Equal(1, scheduler.PendingCount);

        FletFuture already = new(scheduler, 2);
        already.Complete(FletValue.FromInteger(8));
        already.OnCompleted(_ => order.Add("registered-after"));
        Assert.Empty(order);
        Assert.Equal(2, scheduler.PendingCount);

        Assert.Equal(2, scheduler.RunPending());
        Assert.Equal(["registered-before", "registered-after"], order);
    }

    [Fact]
    public void ContinuationsRunInRegistrationOrderAndReceiveTheResult()
    {
        FletQueueScheduler scheduler = new();
        List<long> seen = [];
        FletFuture future = new(scheduler, 1);

        for (int index = 0; index < 3; index++)
        {
            int captured = index;
            future.OnCompleted(result => seen.Add(result.AsInteger() + captured));
        }

        future.Complete(FletValue.FromInteger(10));
        scheduler.RunPending();

        Assert.Equal([10L, 11L, 12L], seen);
    }

    [Fact]
    public void AFutureCarriesItsResultOnceAndRefusesASecondAnswer()
    {
        FletQueueScheduler scheduler = new();
        FletFuture future = new(scheduler, 1);

        Assert.False(future.IsCompleted);
        Assert.False(future.TryGetResult(out FletValue pending));
        Assert.Equal(FletValueKind.Null, pending.Kind);

        future.Complete(FletValue.FromInteger(3));
        Assert.True(future.IsCompleted);
        Assert.True(future.TryGetResult(out FletValue completed));
        Assert.Equal(3, completed.AsInteger());

        // Not a silently ignored second answer: whichever completion arrived first is the result, and a
        // second one is a bug in the code that produced it.
        InvalidOperationException failure =
            Assert.Throws<InvalidOperationException>(() => future.Complete(FletValue.FromInteger(4)));
        Assert.Contains("FLET2030", failure.Message, StringComparison.Ordinal);
        Assert.Equal(3, completed.AsInteger());
    }

    [Fact]
    public void OnePassRunsOnlyTheWorkAlreadyQueued()
    {
        // A continuation that schedules more work must not extend the pass that is running it, or a single
        // call could be made to spin for as long as a program keeps rescheduling itself.
        FletQueueScheduler scheduler = new();
        int runs = 0;
        void Reschedule()
        {
            runs++;
            if (runs < 5)
                scheduler.Post(Reschedule);
        }

        scheduler.Post(Reschedule);
        Assert.Equal(1, scheduler.RunPending());
        Assert.Equal(1, runs);
        Assert.Equal(1, scheduler.PendingCount);

        Assert.Equal(4, scheduler.Drain());
        Assert.Equal(5, runs);
        Assert.Equal(0, scheduler.PendingCount);
    }

    [Fact]
    public void DrainingRefusesToSpinForeverOnAContinuationThatRescheduesItself()
    {
        FletQueueScheduler scheduler = new();
        void Forever() => scheduler.Post(Forever);
        scheduler.Post(Forever);

        InvalidOperationException failure =
            Assert.Throws<InvalidOperationException>(() => scheduler.Drain(maxPasses: 8));
        Assert.Contains("8 drain passes", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACompletionFromAnotherThreadStillRunsWhereTheHostDrains()
    {
        // Work finishes wherever it finishes; the continuation belongs to the thread that owns the runtime.
        FletQueueScheduler scheduler = new();
        FletFuture future = new(scheduler, 1);
        int drainingThread = Environment.CurrentManagedThreadId;
        int continuationThread = -1;
        future.OnCompleted(_ => continuationThread = Environment.CurrentManagedThreadId);

        Thread completer = new(() => future.Complete(FletValue.FromInteger(1)));
        completer.Start();
        completer.Join();

        Assert.Equal(-1, continuationThread);
        Assert.Equal(1, scheduler.RunPending());
        Assert.Equal(drainingThread, continuationThread);
    }

    [Fact]
    public void AFutureIsToldApartByIdentityAndDisplaysWithoutItsResult()
    {
        FletQueueScheduler scheduler = new();
        FletValue first = FletValue.FromFuture(new FletFuture(scheduler, 1));
        FletValue second = FletValue.FromFuture(new FletFuture(scheduler, 2));

        Assert.Equal(FletValueKind.Future, first.Kind);
        Assert.True(first.Equals(first));
        Assert.False(first.Equals(second), "Two futures are two futures, whatever they end up carrying.");
        Assert.Equal(first.GetHashCode(), first.GetHashCode());

        // The display says nothing about the result, which may not exist yet and must not be awaited to
        // print a value.
        Assert.Equal("<future>", first.ToDisplayString());
        Assert.Equal(FletTypeFacts.Future, FletTypeFacts.GetTypeName(first));
    }

    [Fact]
    public void TheFutureTypeNameIsReadTheSameWayAsResult()
    {
        Assert.True(FletTypeFacts.TryGetFutureType("Future<Int>", out string awaited));
        Assert.Equal("Int", awaited);

        Assert.True(FletTypeFacts.TryGetFutureType("Future<Result<Int, String>>", out string nested));
        Assert.Equal("Result<Int, String>", nested);

        Assert.False(FletTypeFacts.TryGetFutureType("Int", out string missing));
        Assert.Equal(FletTypeFacts.Any, missing);

        Assert.False(FletTypeFacts.TryGetFutureType("Future<Int, String>", out _));
        Assert.Equal("Future<Int>", FletTypeFacts.MakeFutureType("Int"));
    }

    [Fact]
    public void AValueOfAnotherKindIsNotMistakenForAFuture()
    {
        FletValue integer = FletValue.FromInteger(1);
        Assert.Throws<InvalidOperationException>(() => integer.AsFuture());
        Assert.Throws<ArgumentNullException>(() => FletValue.FromFuture(null!));
    }
}
