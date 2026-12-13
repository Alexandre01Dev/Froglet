namespace Froglet.Runtime.Workers;

/// <summary>
/// The WorkerChannel operations that need no scheduler: they block the calling thread or never wait, so any backend
/// may call them — the virtual machine, and typed IL running a worker's function. Only what crosses is checked here;
/// a value received is adopted by the runtime that takes it when that runtime can (the virtual machine), and a class
/// instance cannot be received by one that cannot.
/// </summary>
internal static class FletWorkerChannelOperations
{
    /// <summary>The refusal of a value that cannot cross as written, or null when it can.</summary>
    public static Hosting.FletCallResult? CheckCrossing(FletValue value, bool moved, bool trusted)
    {
        if (moved)
        {
            return FletWorkerTransfer.IsMovable(value, trusted, out string? moveProblem)
                ? null
                : Hosting.FletCallResult.Failure("FLET2043",
                    $"The value sent on a WorkerChannel cannot move: {moveProblem}.");
        }
        return FletWorkerTransfer.IsShareable(value, out string? problem)
            ? null
            : Hosting.FletCallResult.Failure("FLET2040",
                $"The value sent on a WorkerChannel is {problem}, which cannot cross to another worker: give it up " +
                "with 'move', or send an immutable value (a record, a PersistentList).");
    }

    /// <summary><c>channel.trySend(value)</c>: puts a shareable value in if there is room right now.</summary>
    public static Hosting.FletCallResult TrySend(FletWorkerChannel channel, FletValue value) =>
        CheckCrossing(value, moved: false, trusted: false) ?? Hosting.FletCallResult.Success(
            FletValue.FromBoolean(channel.Send(value, null) == FletWorkerChannel.SendOutcome.Sent));

    /// <summary><c>channel.sendBlocking(value)</c>: blocks this thread until the value is in.</summary>
    public static Hosting.FletCallResult SendBlocking(FletWorkerChannel channel, FletValue value, bool moved,
        bool trusted)
    {
        if (CheckCrossing(value, moved, trusted) is { } problem)
            return problem;
        return channel.SendBlocking(value)
            ? Hosting.FletCallResult.Success(FletValue.Null)
            : Hosting.FletCallResult.Failure("ChannelClosed", "This WorkerChannel is closed.");
    }

    /// <summary><c>channel.receiveBlocking()</c>: blocks this thread until a value or the end arrives.</summary>
    public static Hosting.FletCallResult ReceiveBlocking(FletWorkerChannel channel, IFletWorkerRuntime? receiver)
    {
        if (!channel.ReceiveBlocking(out FletValue crossed))
            return Hosting.FletCallResult.Failure("ChannelClosed", "This WorkerChannel is closed and empty.");
        if (receiver is FletVirtualMachine machine)
            crossed = machine.AdoptWorkerFunction(crossed);
        else if (crossed.Kind == FletValueKind.Shared && crossed.AsShared() is FletWorkerFunction)
        {
            return Hosting.FletCallResult.Failure("FLET2046",
                "A worker function sent on a WorkerChannel can only be received by a worker on the virtual machine.");
        }
        if (receiver is not null)
        {
            FletWorkerTransfer.Adopt(crossed, receiver, deep: false);
        }
        else if (crossed.Kind == FletValueKind.Object)
        {
            return Hosting.FletCallResult.Failure("FLET2040",
                "A class instance moved on a WorkerChannel can only be received by a worker on the virtual machine; " +
                "typed IL cannot adopt it yet.");
        }
        return Hosting.FletCallResult.Success(crossed);
    }
}
