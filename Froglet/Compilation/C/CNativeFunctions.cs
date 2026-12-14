using System.Collections.Concurrent;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// The host functions the C backend emits as a direct call to a C implementation: one entry per function, by
/// the module and name the host registered it under and the number of arguments it is called with.
/// </summary>
/// <remarks>
/// <para>
/// A <c>CallNative</c> calls a function the host registered in .NET; natively there is no .NET to call, so a
/// function can only be emitted when there is a C implementation that gives exactly its answer — the same
/// result, and the same failure code when it fails. This table is where such implementations are declared,
/// so adding one is an entry here (and its C, in the runtime or in the entry itself) rather than a case in the
/// emitter. <c>str</c> and <c>print</c> are not entries: they display any value, which takes the emitter's
/// knowledge of the value's representation (CFunctionEmitter.Strings.cs).
/// </para>
/// <para>
/// An entry states what each argument is converted to before the call, as an <see cref="IlValueType"/>: an
/// argument of another static type is converted the way the emitter converts any value, and one whose
/// conversion could fail — a dynamic value read as a scalar — refuses the call, since the virtual machine
/// hands a native whatever it is given. The result is stored with the entry's result type; a String or other
/// dynamic result is a value with a count of its own, as every runtime function returns one.
/// </para>
/// </remarks>
internal static class CNativeFunctions
{
    /// <summary>One host function's C implementation.</summary>
    /// <param name="Parameters">What each argument is converted to before the call.</param>
    /// <param name="Result">The result's type; <see cref="IlValueType.Null"/> for a function that returns nothing.</param>
    /// <param name="CFunction">The C function called, with the arguments in order.</param>
    /// <param name="TakesStatus">
    /// Whether the function can fail. It is then passed the status last, reports a failure with the virtual
    /// machine's code, and the call is followed by the status check.
    /// </param>
    /// <param name="Definition">
    /// The C definition of <paramref name="CFunction"/>, emitted once into every unit that calls it, or null
    /// when the function is part of the runtime header.
    /// </param>
    internal sealed record Native(
        IlValueType[] Parameters, IlValueType Result, string CFunction, bool TakesStatus, string? Definition = null);

    private static readonly ConcurrentDictionary<(string QualifiedName, int Arguments), Native> s_natives = new();

    /// <summary>std.dom and std.json are entries of this table, declared by FletCDom; std's UTF-8 by FletCUtf8; std.math by
    /// FletCMath; std.now is the runtime's clock.</summary>
    static CNativeFunctions()
    {
        FletCDom.Register();
        FletCUtf8.Register();
        FletCMath.Register();
        FletCStdSystem.Register();
        // now(): the seconds of a monotonic clock since its first reading, as a Duration (a Float), in froglet-rt.c.
        Runtime.FletTypeFacts.TryGetNumericType(Runtime.FletTypeFacts.Float, out Runtime.FletNumericType? seconds);
        Register("std.now", 0, new Native([], IlValueType.FromNumeric(seconds!), "froglet_clock_now", TakesStatus: false));
        // sleep(duration): a Future the runtime's timers complete (froglet-rt.c, Futures).
        Register("std.sleep", 1, new Native([IlValueType.FromNumeric(seconds!)],
            IlValueType.FromDynamic(Runtime.FletTypeFacts.MakeFutureType(Runtime.FletTypeFacts.Void)), "froglet_std_sleep",
            TakesStatus: true));
        // std.workers (froglet-rt-workers.h): Worker.spawn as the compiler calls it — entry, affinity, the moved and
        // trusted masks, the arguments' list — and the WorkerChannel constructor. Emitted only in a program the
        // compiler built with FROGLET_RT_WORKERS (FletCCompiler.RefuseWorkers). cpuCount needs no worker.
        Register("std.Worker", 5, new Native(
            [IlValueType.Dynamic, IlValueType.Dynamic, Integer(), Integer(), IlValueType.Dynamic],
            IlValueType.FromDynamic(Runtime.FletTypeFacts.Worker), "froglet_worker_spawn", TakesStatus: true));
        Register("std.WorkerChannel", 0, new Native([], IlValueType.FromDynamic(Runtime.FletTypeFacts.WorkerChannel),
            "flet_channel_new_unbounded", TakesStatus: true,
            "static FrogletValue flet_channel_new_unbounded(FrogletStatus *status) {\n" +
            "    return froglet_channel_new(0, status);\n}\n"));
        Register("std.WorkerChannel", 1, new Native([Integer()],
            IlValueType.FromDynamic(Runtime.FletTypeFacts.WorkerChannel), "froglet_channel_new", TakesStatus: true));
        Register("std.WorkerChannel", 2, new Native([Integer(), IlValueType.Boolean],
            IlValueType.FromDynamic(Runtime.FletTypeFacts.WorkerChannel), "froglet_channel_new_idle", TakesStatus: true));
        Register("std.cpuCount", 0, new Native([], Integer(), "froglet_cpu_count", TakesStatus: false));
    }

    private static IlValueType Integer()
    {
        Runtime.FletTypeFacts.TryGetNumericType(Runtime.FletTypeFacts.Int, out Runtime.FletNumericType? integer);
        return IlValueType.FromNumeric(integer!);
    }

    /// <summary>
    /// Declares the C implementation of a host function. Its contract is the virtual machine's: whatever the
    /// .NET implementation answers or fails with, this must answer or fail with too, for every input the
    /// parameters admit — the differential tests are where that is shown.
    /// </summary>
    internal static void Register(string qualifiedName, int arguments, Native native) =>
        s_natives[(qualifiedName, arguments)] = native;

    /// <summary>The C implementation of a host function called with this many arguments, if there is one.</summary>
    internal static bool TryGet(string qualifiedName, int arguments, out Native? native) =>
        s_natives.TryGetValue((qualifiedName, arguments), out native);
}
