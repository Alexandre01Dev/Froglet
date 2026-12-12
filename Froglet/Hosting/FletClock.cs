using System.Diagnostics;

namespace Froglet.Hosting;

/// <summary>
/// The time Froglet code reads with <c>now()</c> and waits on with <c>sleep(duration)</c>: a monotonic clock the host
/// chooses with <see cref="FletHostBuilder.UseClock"/>. <see cref="System"/>, the default, follows real time;
/// a <see cref="FletTestClock"/> only moves when the runtime has nothing left to do, so timed code runs instantly and
/// in the same order every time.
/// </summary>
/// <remarks>
/// A clock is read on the thread that runs Froglet. It never schedules anything itself: the runtime that made a
/// timer keeps it, and fires it from its own loop (<see cref="Runtime.FletVirtualMachine"/>), so a timer completes on
/// the scheduler like any other continuation.
/// </remarks>
public abstract class FletClock
{
    /// <summary>Real, monotonic time, counted from the first use of this clock in the process.</summary>
    public static FletClock System { get; } = new FletSystemClock();

    /// <summary>The current time, never earlier than a previous reading.</summary>
    public abstract TimeSpan Now { get; }

    /// <summary>
    /// Whether this clock moves only when told. A runtime that owns its queue jumps a virtual clock to the next timer
    /// once nothing else is runnable, instead of sleeping until it.
    /// </summary>
    internal virtual bool IsVirtual => false;

    /// <summary>Moves a virtual clock forward to <paramref name="time"/>; real clocks ignore it.</summary>
    internal virtual void AdvanceTo(TimeSpan time)
    {
    }

    /// <summary>
    /// What to wait on a real clock for <paramref name="remaining"/> to pass: whole milliseconds, rounded up.
    /// <see cref="Thread.Sleep(TimeSpan)"/>, <see cref="Monitor.Wait(object, TimeSpan)"/> and <see cref="Timer"/>
    /// drop the fraction, and on Linux they wake that much before the deadline (149 ms of a 149.6 ms wait), where a
    /// sleep must never end before its duration has passed on this clock. A runtime still checks the clock when it
    /// wakes, and waits again for what is left.
    /// </summary>
    internal static TimeSpan WaitFor(TimeSpan remaining) =>
        TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds));
}

/// <summary>Real time from <see cref="Stopwatch"/>: monotonic, unaffected by changes to the wall clock.</summary>
internal sealed class FletSystemClock : FletClock
{
    private readonly long _origin = Stopwatch.GetTimestamp();

    public override TimeSpan Now => Stopwatch.GetElapsedTime(_origin);
}

/// <summary>
/// A virtual clock for deterministic tests. It starts at <c>0s</c> and moves only forward: when a runtime that owns
/// its queue has run everything runnable, it jumps this clock to its earliest timer and fires it, so
/// <c>await sleep(10min)</c> returns at once and every timed program observes the same order on every run.
/// </summary>
/// <remarks>
/// A host that drains its own scheduler moves the clock with <see cref="Advance"/> and then asks each runtime to fire
/// what became due (<see cref="Runtime.FletVirtualMachine.RunDueTimers"/>).
/// </remarks>
public sealed class FletTestClock : FletClock
{
    private TimeSpan _now;

    /// <param name="start">The time the clock starts at; zero by default.</param>
    public FletTestClock(TimeSpan start = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(start, TimeSpan.Zero);
        _now = start;
    }

    /// <inheritdoc />
    public override TimeSpan Now => _now;

    /// <inheritdoc />
    internal override bool IsVirtual => true;

    /// <summary>Moves the clock forward by <paramref name="duration"/>, which cannot be negative.</summary>
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        _now += duration;
    }

    /// <inheritdoc />
    internal override void AdvanceTo(TimeSpan time)
    {
        if (time > _now)
            _now = time;
    }
}
