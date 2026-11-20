using Froglet.Runtime;

namespace Froglet.Hosting;

/// <summary>
/// A runtime that calls back a Froglet function value it built: the host side of a callback a native module was
/// handed, such as an HTTP route handler. The virtual machine and a typed IL module both implement it.
/// </summary>
/// <remarks>
/// A native function receives the function value but not the runtime, so the layer that owns the runtime hands
/// this invoker to the module that stores callbacks. Call it only from the thread that drains the scheduler and
/// never while the runtime is executing: Froglet code runs on one thread, wherever the work it waits on finished.
/// </remarks>
public interface IFletCallbackInvoker
{
    /// <summary>Calls <paramref name="function"/> with <paramref name="arguments"/> and returns its outcome.</summary>
    FletExecutionResult InvokeFunctionValue(
        FletValue function,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null);
}
