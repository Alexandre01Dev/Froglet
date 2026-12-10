using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.SystemInfo;

/// <summary>
/// What answers <c>std.system</c> on the virtual machine and the IL tier: a host that reads the machine (or a test's
/// fake). <see cref="NativeSystemModule"/> asks it every verb; without one, every call is refused.
/// </summary>
/// <remarks>
/// The verbs, their arguments and their JSON answers are those of LilyFrame's host (lilyframe-host
/// <c>src/froglet/process.rs</c>), which answers a native library's operation 190: <c>processes</c>, <c>footprints</c>,
/// <c>memory</c>… A host answers the same text, so that the Froglet module decodes it the same way on every backend.
/// </remarks>
public interface IFletSystemHost
{
    /// <summary>
    /// Answers <paramref name="verb"/> with its <paramref name="argument"/>: true and the answer, or false and why it
    /// is refused (said to the program as the failure's message).
    /// </summary>
    bool TryAsk(string verb, string argument, out string answer);
}

/// <summary>The names, operation and failure code of <c>std.system</c>, shared by the module and the C backend.</summary>
public static class SystemApi
{
    /// <summary>The module's name: <c>include std.system as system;</c>.</summary>
    public const string ModuleName = "std.system";

    /// <summary>The native module the generated <c>std.system</c> asks (<see cref="NativeSystemModule"/>).</summary>
    public const string NativeHostModule = "nativesystem";

    /// <summary>The capability the module stands for: a package that reaches it declares it, an application requests it.</summary>
    public const string Capability = "system";

    /// <summary>A page host's operation for every verb: <c>text</c> the verb, <c>text2</c> its argument, the answer as text.</summary>
    public const int Op = 190;

    /// <summary>The failure of a call the host refused, or that no host answers (not granted, no page, the web).</summary>
    public const string RefusedCode = "FLET3006";

    /// <summary>The longest refusal said natively (the C runtime keeps it in a buffer of its own).</summary>
    public const int MaxReasonBytes = 480;
}

/// <summary>
/// <c>std.system</c>: what a program may read of the machine it runs on — the processes, what memory each holds, their
/// counters, the machine itself — and never change: no verb starts, stops or signals a process. Scalpel, an inspector
/// of trees of processes, reads with it. <c>include std.system as system;</c> then <c>system.processes()</c>.
/// </summary>
/// <remarks>
/// <para>
/// It stands for the <c>system</c> capability: a package whose code reaches it declares it, and an application
/// requests it (<c>capability system "why"</c>). It runs only where its host grants it: natively, a library built with
/// <c>frog build --lib</c> asks the page host it is attached to (operation 190), which LilyFrame's host answers only for
/// a page granted <c>system</c> (FrogLight's <c>--grant system</c>, never inferred); on the virtual machine, the
/// <see cref="IFletSystemHost"/> its host installs. Otherwise, and in a web build, every call fails with FLET3006 —
/// <c>available()</c> says beforehand whether it would.
/// </para>
/// <para>
/// A figure the system did not give is null, never a plausible zero. Bounds are the host's: 4096 pids a call, an answer
/// of 16 MiB, a setting of 64 KiB.
/// </para>
/// </remarks>
public sealed class StandardSystemModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = SystemApi.ModuleName;

    /// <summary>The target this module answers for.</summary>
    public FletBuildTarget Target { get; } = target;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module for <paramref name="target"/>.</summary>
    public static string TextFor(FletBuildTarget target)
    {
        bool web = target == FletBuildTarget.Web;
        string include = web ? string.Empty : $"include {SystemApi.NativeHostModule} as host;\n";
        string ask = web
            ? $"throw Error(\"{SystemApi.RefusedCode}\", \"std.system: a web page cannot read the machine it runs on.\");"
            : "return host.ask(verb, argument);";
        string available = web ? "return false;" : "return host.available();";
        return include + $$"""
            include std.json as json;

            /// A process of the table. `started` is when it started, in ms since 1970; `cpuNs` the CPU time it used;
            /// `rss` its resident bytes; `privateBytes` its private bytes (Windows: the commit charge);
            /// `privateWorkingSet` the private pages in RAM now (Windows: Task Manager's Memory column); `command` its
            /// command line.
            export record Process {
                pid: Int, ppid: Int, started: Int?, cpuNs: Int?, rss: Int?, privateBytes: Int?, threads: Int?,
                name: String, executable: String, command: String, privateWorkingSet: Int?
            }

            /// One of the two variables of a process's environment std.system answers (UNBOUND_ELECTRON_HEAP_STATS,
            /// FROGLIGHT_STATS: where it writes its heaps and frames).
            export record Variable { pid: Int, name: String, value: String }

            /// Part of a footprint: the bytes of one kind of memory, dirty (and swapped) and clean, in how many mappings.
            export record Category { category: String, dirty: Int, clean: Int, regions: Int }

            /// What a process holds, by category.
            export record Footprint { pid: Int, name: String, categories: List<Category> }

            /// A process's figure in a list: its footprint, its GPU memory when it was asked for, and what of its own
            /// memory is in RAM now where the system says it (Windows: the private working set; null elsewhere).
            export record Memory { pid: Int, footprint: Int, gpu: Int?, resident: Int? }

            /// A process's counters, each null where the system did not give it.
            export record Counters {
                pid: Int, cpuNs: Int?, threads: Int?, diskRead: Int?, diskWritten: Int?, gpuNs: Int?
            }

            /// The JavaScript bridge library a process maps.
            export record Bridge { pid: Int, path: String }

            /// The machine: its processor, its cores, its memory in bytes, its display adapters.
            export record Machine { cpu: String?, cores: Int?, memory: Int?, gpus: List<String> }

            /// Now, in ms since 1970, and the local time's offset from UTC in minutes.
            export record Clock { epochMs: Int, offsetMinutes: Int }

            fun ask(verb: String, argument: String): String { {{ask}} }

            fun pidList(pids: List<Int>): String {
                var text = "";
                for (pid in pids) {
                    if (text != "") { text = text + ","; }
                    text = text + "${pid}";
                }
                return text;
            }

            /// Whether this program may read the machine: false in a web build, without a host, or where the host did
            /// not grant it. Every other function fails with FLET3006 when this is false.
            export fun available(): Bool { {{available}} }

            /// This program's process id (its host's, natively).
            export fun pid(): Int { return json.decode<Int>(ask("self", "")); }

            /// Every process the system shows this program.
            export fun processes(): List<Process> { return json.decode<List<Process>>(ask("processes", "")); }

            /// The two variables std.system answers of each of `pids`' environments (the others are never read).
            export fun environments(pids: List<Int>): List<Variable> {
                return json.decode<List<Variable>>(ask("environments", pidList(pids)));
            }

            /// What each of `pids` holds, by category; a process gone or not readable is left out.
            export fun footprints(pids: List<Int>): List<Footprint> {
                return json.decode<List<Footprint>>(ask("footprints", pidList(pids)));
            }

            /// Each of `pids`' footprint as a list shows it, with the GPU's memory of those of `gpu` added.
            export fun memory(pids: List<Int>, gpu: List<Int>): List<Memory> {
                return json.decode<List<Memory>>(ask("memory", pidList(pids) + ";" + pidList(gpu)));
            }

            /// Each of `pids`' counters: CPU time, threads, disk, GPU time.
            export fun counters(pids: List<Int>): List<Counters> {
                return json.decode<List<Counters>>(ask("counters", pidList(pids)));
            }

            /// The JavaScript bridge each of `pids` maps, for those that map one.
            export fun bridges(pids: List<Int>): List<Bridge> {
                return json.decode<List<Bridge>>(ask("bridge", pidList(pids)));
            }

            /// The machine.
            export fun machine(): Machine { return json.decode<Machine>(ask("machine", "")); }

            /// The heap and window files of a stats folder (an absolute path), by file name: `<pid>-<n>.json` and
            /// `<pid>-window.json`, each as its JSON.
            export fun stats(folder: String): Map<String, Json> {
                return json.decode<Map<String, Json>>(ask("stats", folder));
            }

            /// Whether the process `pid` runs (one the system will not open counts: it is there).
            export fun running(pid: Int): Bool { return json.decode<Bool>(ask("running", "${pid}")); }

            /// Now, and the local time's offset from UTC.
            export fun clock(): Clock { return json.decode<Clock>(ask("clock", "")); }

            /// The text this application kept under `name` (1 to 32 of a-z, 0-9 and -), empty when none.
            export fun setting(name: String): String { return ask("settings.get", name); }

            /// Keeps `text` (64 KiB at most) under `name` for this application, for its next run.
            export fun keep(name: String, text: String) { ask("settings.put", name + "\n" + text); }

            // ---- Without waiting: a read the host does on a thread of its own, its answer given at a later turn. ----

            /// The reads asked `later` and not answered yet, by ticket, and how many.
            var waiting: Map<Int, fun(Bool, String): Void> = {};
            var waitingCount = 0;

            /// Asks `verb` of the machine without waiting for it: the host reads it on a thread of its own and `done`
            /// gets the answer (true and its text, or false and why) at a later turn, through `settle`. A page's first
            /// frame never waits for the machine this way (Scalpel's list of processes took 0.2 to 0.7 s).
            /// The page hands std.system the host's messages once: `onMessage(system.settle)` (std.dom).
            export fun later(verb: String, argument: String, done: fun(Bool, String): Void) {
                const ticket = json.decode<Int>(ask("later", verb + "\n" + argument));
                waiting[ticket] = done;
                waitingCount += 1;
            }

            /// `processes()` without waiting: `done` gets the table, or null and why.
            export fun processesLater(done: fun(List<Process>?, String): Void) {
                later("processes", "", fun(ok: Bool, text: String): Void {
                    if (ok) { done(json.decode<List<Process>>(text), ""); } else { done(null, text); }
                });
            }

            /// `memory(pids, gpu)` without waiting: `done` gets the figures, or null and why.
            export fun memoryLater(pids: List<Int>, gpu: List<Int>, done: fun(List<Memory>?, String): Void) {
                later("memory", pidList(pids) + ";" + pidList(gpu), fun(ok: Bool, text: String): Void {
                    if (ok) { done(json.decode<List<Memory>>(text), ""); } else { done(null, text); }
                });
            }

            /// `machine()` without waiting: `done` gets the machine, or null and why.
            export fun machineLater(done: fun(Machine?, String): Void) {
                later("machine", "", fun(ok: Bool, text: String): Void {
                    if (ok) { done(json.decode<Machine>(text), ""); } else { done(null, text); }
                });
            }

            /// Whether a read asked `later` has not been answered yet.
            export fun pending(): Bool { return waitingCount > 0; }

            /// A message of the host's: an answer to a read asked `later` (on the channel "std.system": its ticket, 1 or
            /// 0, then its text, a line each) goes to its `done`; any other message is left alone.
            export fun settle(channel: String, payload: String) {
                if (channel != "std.system") { return; }
                const first = payload.indexOf("\n");
                if (first < 1 || payload.length < first + 3) { return; }
                const ticket = json.decode<Int>(payload.substring(0, first));
                if (!waiting.containsKey(ticket)) { return; }
                const done = waiting[ticket];
                waiting.remove(ticket);
                waitingCount -= 1;
                const ok = payload.substring(first + 1, 1) == "1";
                const text = payload.substring(first + 3, payload.length - first - 3);
                done(ok, text);
            }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.system:1:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}

/// <summary>
/// The natives a native build's <c>std.system</c> asks, as the virtual machine and the IL tier answer them: the
/// <see cref="IFletSystemHost"/> installed, or a refusal without one. The C backend has its own (FletCDom.cs,
/// <c>froglet_system_ask</c>): operation 190 of the page host the library is attached to.
/// </summary>
/// <remarks>
/// Registered with <c>std</c> for a native build, refusing: a host that grants the machine installs its reader in
/// <see cref="Host"/>. The module stands for the <c>system</c> capability.
/// </remarks>
public sealed class NativeSystemModule(IFletSystemHost? host = null) : IFletModule
{
    private IFletSystemHost? _host = host;

    /// <summary>What answers the verbs; null refuses every one. A host may install or remove it at any time.</summary>
    public IFletSystemHost? Host
    {
        get => Volatile.Read(ref _host);
        set => Volatile.Write(ref _host, value);
    }

    /// <inheritdoc />
    public FletModuleInfo Info { get; } =
        new(SystemApi.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1, Capability: SystemApi.Capability);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("ask", 2, 2, Ask, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Asks the system host a verb; its answer as text, or FLET3006 when it is refused.",
                FletTypeFacts.String,
                [
                    new FletNativeParameterInfo("verb", FletTypeFacts.String, false, "What to read: processes, memory…"),
                    new FletNativeParameterInfo("argument", FletTypeFacts.String, false, "The verb's argument (pids…).")
                ]));
        module.NativeFunction("available", 0, 0, Available, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Whether the system host answers.", FletTypeFacts.Bool, []));
    }

    private FletCallResult Ask(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].Kind != FletValueKind.String || arguments[1].Kind != FletValueKind.String)
            return FletCallResult.Failure("FLET2005", "std.system: a verb and its argument are Strings.");
        string verb = arguments[0].AsString();
        string argument = arguments[1].AsString();
        if (Host is not { } reader)
            return FletCallResult.Failure(SystemApi.RefusedCode,
                "std.system: this program is not granted the system (its host installed no reader).");
        string answer;
        bool answered;
        try
        {
            answered = reader.TryAsk(verb, argument, out answer);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            return FletCallResult.Failure(SystemApi.RefusedCode, "std.system: " + exception.Message);
        }
        return answered
            ? FletCallResult.Success(FletValue.FromString(answer))
            : FletCallResult.Failure(SystemApi.RefusedCode, answer);
    }

    private FletCallResult Available(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Host is not { } reader)
            return FletCallResult.Success(FletValue.FromBoolean(false));
        try
        {
            return FletCallResult.Success(FletValue.FromBoolean(reader.TryAsk("available", "", out _)));
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            return FletCallResult.Success(FletValue.FromBoolean(false));
        }
    }
}
