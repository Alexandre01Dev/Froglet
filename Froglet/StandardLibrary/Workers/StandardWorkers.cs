using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Runtime.Workers;

namespace Froglet.StandardLibrary.Workers;

/// <summary>
/// The host side of <c>std.workers</c> (FROGLET_SPEC.md §10.6): the <c>Worker</c> and <c>WorkerChannel</c> types,
/// registered with <c>std</c> so every host that offers <c>std</c> runs workers. <c>Worker.spawn</c> is compiled to
/// the <c>Worker</c> constructor after the compiler has checked what crosses; <c>Affinity</c> is Froglet source
/// (<see cref="StandardWorkersModule"/>).
/// </summary>
internal static class StandardWorkers
{
    /// <summary>What the compiled <c>Worker.spawn</c> passes: entry, affinity, the two masks, the arguments' list.</summary>
    internal const int SpawnArguments = 5;

    public static void Register(FletModuleBuilder module)
    {
        module.NativeType(FletTypeFacts.Worker,
            "A worker: a thread running its own Froglet runtime, with its own heap and statics. Worker.spawn starts one.");
        module.NativeConstructor(FletTypeFacts.Worker, SpawnArguments, SpawnArguments, Spawn, false, true,
            new FletNativeFunctionInterface(
                "Written Worker.spawn(entry, arguments…, affinity: Affinity.Any): the compiler checks what crosses " +
                "to the worker, then calls this. A direct call is refused.",
                FletTypeFacts.Worker,
                [
                    Parameter("entry", FletTypeFacts.Any, "The function the worker runs."),
                    Parameter("affinity", FletTypeFacts.Any, "An Affinity from std.workers, or null."),
                    Parameter("moved", FletTypeFacts.Int, "Bit i: argument i was written 'move x'."),
                    Parameter("trusted", FletTypeFacts.Int, "Bit i: the compiler proved argument i's contents shareable."),
                    Parameter("arguments", FletTypeFacts.List, "The entry's arguments, in order.")
                ]));
        module.NativeMethod(FletTypeFacts.Worker, "join", 0, 0, Join, false, true,
            Method("A Future of what the worker's function returns, or of the error it failed with. The worker's " +
                "heap is gone once it ends, so a mutable result comes back without a copy.", FletTypeFacts.Future));
        module.NativeMethod(FletTypeFacts.Worker, "joinBlocking", 0, 0, JoinBlocking, false, true,
            Method("Blocks this thread until the worker ends, then returns its result or throws its error. For code " +
                "with no scheduler (typed IL, native C); async code awaits join().", FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.Worker, "isRunning", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromBoolean(!AsWorker(arguments[0]).HasEnded)),
            true, false,
            Method("Whether the worker's function is still running.", FletTypeFacts.Bool));
        module.NativeMethod(FletTypeFacts.Worker, "placement", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromString(AsWorker(arguments[0]).Placement)),
            true, true,
            Method("What the affinity became on this platform, such as \"efficiency cores (QoS background)\".",
                FletTypeFacts.String));

        module.NativeMethod(FletTypeFacts.Worker, "tier", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromString(AsWorker(arguments[0]).Tier)),
            true, true,
            Method("Where the worker's function ran: \"virtual machine\" or \"typed IL\" (the host chooses).",
                FletTypeFacts.String));

        module.NativeType(FletTypeFacts.WorkerChannel,
            "A queue between workers, with std.sync Channel's surface: values cross it by copy or by move.");
        module.NativeConstructor(FletTypeFacts.WorkerChannel, 0, 2, CreateChannel, false, true,
            new FletNativeFunctionInterface(
                "A channel between workers: WorkerChannel<T>() is unbounded, WorkerChannel<T>(capacity: n) holds " +
                "at most n values and makes send wait while full.",
                FletTypeFacts.WorkerChannel,
                [
                    Parameter("capacity", FletTypeFacts.Int, "At most this many values wait; 0 for no bound.", true),
                    Parameter("closeWhenIdle", FletTypeFacts.Bool,
                        "Closed once every runtime of the program waits and nothing can wake one: a pool's queue, " +
                        "whose workers then end with the program.", true)
                ]));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "send", 1, 2, Send, false, true,
            Method("Puts a value in: at once while there is room or a receiver waiting, otherwise once a receiver " +
                "makes room. A mutable value crosses only as 'send(move x)'. Fails with ChannelClosed once closed.",
                FletTypeFacts.Future,
                Parameter("value", FletTypeFacts.Any, "The value; a mutable one written 'move x'."), MoveFlags));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "trySend", 1, 1, TrySend, false, true,
            Method("Puts a shareable value in if there is room right now; never waits.", FletTypeFacts.Bool,
                Parameter("value", FletTypeFacts.Any, "An immutable value.")));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "sendBlocking", 1, 2, SendBlocking, false, true,
            Method("Blocks this thread until the value is in; fails with ChannelClosed once closed.", FletTypeFacts.Void,
                Parameter("value", FletTypeFacts.Any, "The value; a mutable one written 'move x'."), MoveFlags));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "receive", 0, 0, Receive, false, true,
            Method("A Future of the next value, waiting while the channel is empty; fails with ChannelClosed once " +
                "it is closed and empty.", FletTypeFacts.Future));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "receiveBlocking", 0, 0, ReceiveBlocking, false, true,
            Method("Blocks this thread until a value arrives; fails with ChannelClosed once closed and empty.",
                FletTypeFacts.Any));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "next", 0, 0, Next, false, true,
            Method("A Future of the next step, its value or the end: what 'for await' reads.",
                FletTypeFacts.Future));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "close", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
            {
                AsChannel(arguments[0]).Close();
                return FletCallResult.Success(FletValue.Null);
            },
            true, false,
            Method("Ends the channel: receivers see the end once it is empty, waiting senders fail.", FletTypeFacts.Void));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "isClosed", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromBoolean(AsChannel(arguments[0]).IsClosed)),
            true, false,
            Method("Whether close() was called.", FletTypeFacts.Bool));
        module.NativeMethod(FletTypeFacts.WorkerChannel, "size", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                FletCallResult.Success(FletValue.FromInteger(AsChannel(arguments[0]).Count)),
            true, false,
            Method("How many values are buffered.", FletTypeFacts.Int));
    }

    // The second argument of send and sendBlocking, which the compiler writes for `send(move x)`.
    private static readonly FletNativeParameterInfo MoveFlags = Parameter("moved", FletTypeFacts.Int,
        "Written by the compiler: 1 when the value was given up with 'move', 3 when its contents are also proved " +
        "immutable, 4 when it is a worker function.", isOptional: true);

    private static FletCallResult Spawn(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (context.Runtime is not FletVirtualMachine runtime)
            return OnVirtualMachineOnly("Worker.spawn");
        if (arguments[2].Kind != FletValueKind.Integer || arguments[3].Kind != FletValueKind.Integer ||
            arguments[4].Kind != FletValueKind.List)
        {
            return FletCallResult.Failure("FLET2040",
                "Write Worker.spawn(entry, arguments…): the compiler checks what crosses, then builds the worker.");
        }
        FletList list = arguments[4].AsList();
        FletValue[] entryArguments = new FletValue[list.Count];
        for (int index = 0; index < entryArguments.Length; index++)
            entryArguments[index] = list.GetUnchecked(index);
        return runtime.SpawnWorker(
            arguments[0],
            arguments[1],
            arguments[2].AsInteger(),
            arguments[3].AsInteger(),
            entryArguments);
    }

    private static FletCallResult Join(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        context.Runtime is FletVirtualMachine runtime
            ? FletCallResult.Success(runtime.JoinWorker(AsWorker(arguments[0])))
            : OnVirtualMachineOnly("join");

    private static FletCallResult JoinBlocking(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        context.Runtime is FletVirtualMachine runtime
            ? runtime.JoinWorkerBlocking(AsWorker(arguments[0]))
            : OnVirtualMachineOnly("joinBlocking");

    private static FletCallResult CreateChannel(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        long capacity = arguments.Length == 0 ? 0 : arguments[0].Kind == FletValueKind.Integer
            ? arguments[0].AsInteger()
            : -1;
        if (capacity < 0 || capacity > int.MaxValue)
            return FletCallResult.Failure("SyncError", "A WorkerChannel's capacity is 0, for unbounded, or more.");
        FletWorkerChannel channel = new((int)capacity);
        if (arguments.Length > 1 && arguments[1].Kind == FletValueKind.Bool && arguments[1].AsBoolean())
        {
            if (context.Runtime is not FletVirtualMachine runtime)
                return OnVirtualMachineOnly("WorkerChannel(closeWhenIdle: true)");
            runtime.RegisterIdleChannel(channel);
        }
        return FletCallResult.Success(FletValue.FromShared(channel));
    }

    private static FletCallResult Send(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (context.Runtime is not FletVirtualMachine runtime)
            return OnVirtualMachineOnly("send");
        (bool moved, bool trusted) = ReadFlags(arguments);
        if (!TryPackWorkerFunction(context.Runtime, arguments, out FletValue value, out FletCallResult refused))
            return refused;
        return runtime.SendToChannel(AsChannel(arguments[0]), value, moved, trusted);
    }

    // Flag 0b100 of send and sendBlocking: the compiler proved the value a worker function, which crosses packed.
    private static bool TryPackWorkerFunction(object? runtime, ReadOnlySpan<FletValue> arguments, out FletValue value,
        out FletCallResult refused)
    {
        value = arguments[1];
        refused = default;
        if (arguments.Length < 3 || arguments[2].Kind != FletValueKind.Integer || (arguments[2].AsInteger() & 4) == 0 ||
            value.Kind != FletValueKind.Function)
        {
            return true;
        }
        string? problem = "a worker function crosses from the virtual machine only";
        if (runtime is FletVirtualMachine machine && machine.TryPackWorkerFunction(arguments[1], out value, out problem))
            return true;
        refused = FletCallResult.Failure("FLET2046",
            $"The worker function sent on a WorkerChannel cannot cross: {problem}.");
        return false;
    }

    // These three need no scheduler, so a worker's function running on typed IL calls them too.
    private static FletCallResult TrySend(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletWorkerChannelOperations.TrySend(AsChannel(arguments[0]), arguments[1]);

    private static FletCallResult SendBlocking(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        (bool moved, bool trusted) = ReadFlags(arguments);
        if (!TryPackWorkerFunction(context.Runtime, arguments, out FletValue value, out FletCallResult refused))
            return refused;
        return FletWorkerChannelOperations.SendBlocking(AsChannel(arguments[0]), value, moved, trusted);
    }

    private static FletCallResult Receive(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        context.Runtime is FletVirtualMachine runtime
            ? FletCallResult.Success(runtime.ReceiveFromChannel(AsChannel(arguments[0]), forAwait: false))
            : OnVirtualMachineOnly("receive");

    private static FletCallResult ReceiveBlocking(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        FletWorkerChannelOperations.ReceiveBlocking(AsChannel(arguments[0]), context.Runtime as IFletWorkerRuntime);

    private static FletCallResult Next(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        context.Runtime is FletVirtualMachine runtime
            ? FletCallResult.Success(runtime.ReceiveFromChannel(AsChannel(arguments[0]), forAwait: true))
            : OnVirtualMachineOnly("next");

    // The compiler appends the move flags of `send(move x)` as a second argument: bit 0 moved, bit 1 trusted.
    private static (bool Moved, bool Trusted) ReadFlags(ReadOnlySpan<FletValue> arguments)
    {
        if (arguments.Length < 3 || arguments[2].Kind != FletValueKind.Integer)
            return (false, false);
        long flags = arguments[2].AsInteger();
        return ((flags & 1) != 0, (flags & 2) != 0);
    }

    private static FletWorker AsWorker(FletValue value) => (FletWorker)value.AsShared();

    private static FletWorkerChannel AsChannel(FletValue value) => (FletWorkerChannel)value.AsShared();

    private static FletCallResult OnVirtualMachineOnly(string operation) =>
        FletCallResult.Failure("FLET2028",
            $"{operation} runs on the Froglet virtual machine for now; a worker's own code may run on typed IL.");

    private static FletNativeMemberInterface Method(
        string summary,
        string returnTypeName,
        params FletNativeParameterInfo[] parameters) =>
        new(summary, returnTypeName, parameters);

    private static FletNativeParameterInfo Parameter(
        string name,
        string typeName,
        string description,
        bool isOptional = false) =>
        new(name, typeName, isOptional, description);
}
