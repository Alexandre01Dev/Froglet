namespace Froglet.Runtime;

/// <summary>
/// A runtime that keeps <c>sleep</c>'s timers: the virtual machine, and a typed IL module's execution context. The
/// Future it answers completes once the delay has passed on the host clock, on the runtime's scheduler. It also takes
/// the continuations of the native <c>then</c>, which a receiver typed Any reaches instead of the FutureThen opcode.
/// </summary>
internal interface IFletTimerRuntime
{
    FletFuture StartTimer(TimeSpan delay);

    /// <summary>Posts callback with the Future's Result once it completes; fails if callback is not this runtime's.</summary>
    void AttachContinuation(FletFuture future, FletValue callback);
}
