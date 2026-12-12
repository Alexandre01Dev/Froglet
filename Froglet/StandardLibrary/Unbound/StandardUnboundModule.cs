using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Unbound;

/// <summary>
/// What answers <c>std.unbound</c> on the virtual machine and the IL tier: a host that runs unbound-electron for the
/// program (or a test's fake). <see cref="NativeUnboundModule"/> asks it every verb; without one, every call is refused.
/// </summary>
/// <remarks>
/// The verbs and their JSON answers are those of LilyFrame's host (lilyframe-host <c>src/froglet/unbound.rs</c>), which
/// answers a native library's operation 192: <c>available</c>, <c>probe</c>, <c>start</c>, <c>poll</c>, <c>stop</c>.
/// </remarks>
public interface IFletUnboundHost
{
    /// <summary>
    /// Answers <paramref name="verb"/> with its <paramref name="argument"/>: true and the answer, or false and why it
    /// is refused (said to the program as the failure's message).
    /// </summary>
    bool TryAsk(string verb, string argument, out string answer);
}

/// <summary>The names, operation and failure code of <c>std.unbound</c>, shared by the module and the C backend.</summary>
public static class UnboundApi
{
    /// <summary>The module's name: <c>include std.unbound as unbound;</c>.</summary>
    public const string ModuleName = "std.unbound";

    /// <summary>The native module the generated <c>std.unbound</c> asks (<see cref="NativeUnboundModule"/>).</summary>
    public const string NativeHostModule = "nativeunbound";

    /// <summary>
    /// The capability the module stands for: it has node and an Electron app's main process started, so it is
    /// <c>process</c>'s (an application requests it with <c>capability process "why"</c>).
    /// </summary>
    public const string Capability = "process";

    /// <summary>A page host's operation for every verb: <c>text</c> the verb, <c>text2</c> its argument, the answer as text.</summary>
    public const int Op = 192;

    /// <summary>The failure of a call the host refused, or that no host answers (not granted, no page, the web).</summary>
    public const string RefusedCode = "FLET3006";
}

/// <summary>
/// <c>std.unbound</c>: Scalpel asks the FrogLight that runs it to start an Electron app's code on unbound-electron,
/// read what it says and stop it. <c>include std.unbound as unbound;</c> then <c>unbound.probe(bundle)</c>. The answers
/// are the host's JSON text, passed through: the program decodes them itself (std.json).
/// </summary>
/// <remarks>
/// It stands for the <c>process</c> capability: it has programs started. It runs only where its host grants it:
/// natively, a library built with <c>frog build --lib</c> asks the page host it is attached to (operation 192), which
/// LilyFrame's host answers only for an app FrogLight was launched with <c>--app --grant unbound</c> and the launcher to
/// run (<c>--unbound-launcher</c>); on the virtual machine, the <see cref="IFletUnboundHost"/> its host installs.
/// Otherwise, and in a web build, every call fails with FLET3006 — <c>available()</c> says beforehand whether it would.
/// </remarks>
public sealed class StandardUnboundModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = UnboundApi.ModuleName;

    /// <summary>The target this module answers for.</summary>
    public FletBuildTarget Target { get; } = target;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module for <paramref name="target"/>.</summary>
    public static string TextFor(FletBuildTarget target)
    {
        bool web = target == FletBuildTarget.Web;
        string include = web ? string.Empty : $"include {UnboundApi.NativeHostModule} as host;\n";
        string ask = web
            ? $"throw Error(\"{UnboundApi.RefusedCode}\", \"std.unbound: a web page cannot run unbound-electron.\");"
            : "return host.ask(verb, argument);";
        string available = web ? "return false;" : "return host.available();";
        return include + $$"""

            fun ask(verb: String, argument: String): String { {{ask}} }

            /// Whether this program may run unbound-electron: false in a web build, without a host, or where the host
            /// did not grant it. Every other function fails with FLET3006 when this is false.
            export fun available(): Bool { {{available}} }

            /// What the app in `bundle` (the folder holding its executable) holds: JSON
            /// `{ "kind": "asar"|"folder", "path", "resources", "files", "bytes" }`, or `{ "problem": "<why>" }`.
            export fun probe(bundle: String): String { return ask("probe", bundle); }

            /// Starts a run: `request` is JSON `{ "id": Int, "bundle": String, "settings": { "args": [String],
            /// "env": { String: String } } | null, "vscode": Bool }`. Answers `{"ok":true}` at once (the run's events
            /// come through `poll`), or fails with FLET3006 when refused.
            export fun start(request: String): String { return ask("start", request); }

            /// The events queued since the last poll, oldest first, as a JSON list (`unbound-started`, `unbound-log`,
            /// `unbound-exit`, `unbound-failed`).
            export fun poll(): String { return ask("poll", ""); }

            /// Stops the run `id`: its whole process tree ends, its scratch folder is removed once it has exited.
            export fun stop(id: Int) { ask("stop", "${id}"); }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.unbound:1:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}

/// <summary>
/// The natives a native build's <c>std.unbound</c> asks, as the virtual machine and the IL tier answer them: the
/// <see cref="IFletUnboundHost"/> installed, or a refusal without one. The C backend has its own (FletCDom.cs,
/// <c>froglet_unbound_ask</c>): operation 192 of the page host the library is attached to.
/// </summary>
public sealed class NativeUnboundModule(IFletUnboundHost? host = null) : IFletModule
{
    private IFletUnboundHost? _host = host;

    /// <summary>What answers the verbs; null refuses every one. A host may install or remove it at any time.</summary>
    public IFletUnboundHost? Host
    {
        get => Volatile.Read(ref _host);
        set => Volatile.Write(ref _host, value);
    }

    /// <inheritdoc />
    public FletModuleInfo Info { get; } =
        new(UnboundApi.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1, Capability: UnboundApi.Capability);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("ask", 2, 2, Ask, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Asks the unbound host a verb; its answer as text, or FLET3006 when it is refused.",
                FletTypeFacts.String,
                [
                    new FletNativeParameterInfo("verb", FletTypeFacts.String, false, "What to do: available, probe, start, poll, stop."),
                    new FletNativeParameterInfo("argument", FletTypeFacts.String, false, "The verb's input (JSON for start, the id for stop).")
                ]));
        module.NativeFunction("available", 0, 0, Available, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Whether the unbound host answers.", FletTypeFacts.Bool, []));
    }

    private FletCallResult Ask(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].Kind != FletValueKind.String || arguments[1].Kind != FletValueKind.String)
            return FletCallResult.Failure("FLET2005", "std.unbound: a verb and its argument are Strings.");
        string verb = arguments[0].AsString();
        string argument = arguments[1].AsString();
        if (Host is not { } runner)
            return FletCallResult.Failure(UnboundApi.RefusedCode,
                "std.unbound: this program is not granted `unbound` (its host installed no runner).");
        string answer;
        bool answered;
        try
        {
            answered = runner.TryAsk(verb, argument, out answer);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            return FletCallResult.Failure(UnboundApi.RefusedCode, "std.unbound: " + exception.Message);
        }
        return answered
            ? FletCallResult.Success(FletValue.FromString(answer))
            : FletCallResult.Failure(UnboundApi.RefusedCode, answer);
    }

    private FletCallResult Available(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (Host is not { } runner)
            return FletCallResult.Success(FletValue.FromBoolean(false));
        try
        {
            return FletCallResult.Success(FletValue.FromBoolean(runner.TryAsk("available", "", out _)));
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            return FletCallResult.Success(FletValue.FromBoolean(false));
        }
    }
}
