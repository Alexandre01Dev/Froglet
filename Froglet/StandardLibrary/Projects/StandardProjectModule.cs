using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Projects;

/// <summary>
/// What answers <c>std.project</c> on the virtual machine and the IL tier: a host that runs frog for the program (or a
/// test's fake). <see cref="NativeProjectModule"/> asks it every verb; without one, every call is refused.
/// </summary>
/// <remarks>
/// The verbs and their JSON answers are those of LilyFrame's host (lilyframe-host <c>src/froglet/project.rs</c>), which
/// answers a native library's operation 191: <c>context</c>, <c>schema</c>, <c>settings</c>, <c>apply</c>,
/// <c>create</c>, <c>close</c>.
/// </remarks>
public interface IFletProjectHost
{
    /// <summary>
    /// Answers <paramref name="verb"/> with its <paramref name="argument"/>: true and the answer, or false and why it
    /// is refused (said to the program as the failure's message).
    /// </summary>
    bool TryAsk(string verb, string argument, out string answer);
}

/// <summary>The names, operation and failure code of <c>std.project</c>, shared by the module and the C backend.</summary>
public static class ProjectApi
{
    /// <summary>The module's name: <c>include std.project as project;</c>.</summary>
    public const string ModuleName = "std.project";

    /// <summary>The native module the generated <c>std.project</c> asks (<see cref="NativeProjectModule"/>).</summary>
    public const string NativeHostModule = "nativeproject";

    /// <summary>
    /// The capability the module stands for: it has frog started, so it is <c>process</c>'s (an application requests
    /// it with <c>capability process "why"</c>).
    /// </summary>
    public const string Capability = "process";

    /// <summary>A page host's operation for every verb: <c>text</c> the verb, <c>text2</c> its argument, the answer as text.</summary>
    public const int Op = 191;

    /// <summary>The failure of a call the host refused, or that no host answers (not granted, no page, the web).</summary>
    public const string RefusedCode = "FLET3006";
}

/// <summary>
/// <c>std.project</c>: frog's project window asks the frog that opened it to read, create and change a Froglet project
/// (<c>frog config schema</c>, <c>frog config list --json</c>, <c>frog config apply --json</c>,
/// <c>frog new --from-json --json</c>), browse the catalogue and the registry (<c>frog new --catalog</c>,
/// <c>frog search</c>, <c>frog info</c>, <c>frog add</c>), manage extensions (<c>frog extension …</c>) and open the project
/// it made in an IDE (<c>frog config open-ide</c>). <c>include std.project as project;</c> then <c>project.context()</c>.
/// </summary>
/// <remarks>
/// It stands for the <c>process</c> capability: it has a program started. It runs only where its host grants it:
/// natively, a library built with <c>frog build --lib</c> asks the page host it is attached to (operation 191), which
/// LilyFrame's host answers only for an app FrogLight was launched with <c>--app --grant project</c> and the frog
/// executable to run (<c>--project-frog</c>); on the virtual machine, the <see cref="IFletProjectHost"/> its host
/// installs. Otherwise, and in a web build, every call fails with FLET3006 — <c>available()</c> says beforehand
/// whether it would. The host runs only that frog, only those invocations, in the folder it was given.
/// </remarks>
public sealed class StandardProjectModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = ProjectApi.ModuleName;

    /// <summary>The target this module answers for.</summary>
    public FletBuildTarget Target { get; } = target;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module for <paramref name="target"/>.</summary>
    public static string TextFor(FletBuildTarget target)
    {
        bool web = target == FletBuildTarget.Web;
        string include = web ? string.Empty : $"include {ProjectApi.NativeHostModule} as host;\n";
        string ask = web
            ? $"throw Error(\"{ProjectApi.RefusedCode}\", \"std.project: a web page cannot run frog.\");"
            : "return host.ask(verb, argument);";
        string available = web ? "return false;" : "return host.available();";
        return include + $$"""
            include std.json as json;

            /// What the window was opened for: `mode` is "new" (a project to create), "browse" (extensions and libraries to find) or "config" (the project in
            /// `directory` to change); `directory` the folder frog was started in (the project's, for "config");
            /// `folder` the new project's folder when frog was given one (relative to `directory`), else "";
            /// `name` the name to suggest, else "".
            export record Context { mode: String, directory: String, folder: String, name: String, project: Bool? }

            /// What one run of frog said: its exit code (0 when it succeeded), its standard output (JSON when it
            /// succeeded) and its standard error (why it failed).
            export record Outcome { exit: Int, output: String, error: String }

            fun ask(verb: String, argument: String): String { {{ask}} }

            /// Whether this program may run frog: false in a web build, without a host, or where the host did not
            /// grant it. Every other function fails with FLET3006 when this is false.
            export fun available(): Bool { {{available}} }

            /// What the window was opened for.
            export fun context(): Context { return json.decode<Context>(ask("context", "")); }

            /// `frog config schema`: the kinds of project and every setting, as JSON.
            export fun schema(): Outcome { return json.decode<Outcome>(ask("schema", "")); }

            /// `frog new --catalog --json`: categories, templates, examples, and detected IDEs (mode "new").
            export fun catalog(): Outcome { return json.decode<Outcome>(ask("catalog", "")); }

            /// `frog doctor --ides --json`: detected IDEs (and Tadpole IDE availability).
            export fun ides(): Outcome { return json.decode<Outcome>(ask("ides", "")); }

            /// Launches `ide` on the project just created in this window (mode "new").
            export fun openIde(ide: String): Outcome { return json.decode<Outcome>(ask("open-ide", ide)); }

            /// `frog config list --json` in the project's folder: its settings and their values (mode "config").
            export fun settings(): Outcome { return json.decode<Outcome>(ask("settings", "")); }

            /// `frog config apply --json` with `changes` (a JSON list of changes) on its input (mode "config").
            export fun apply(changes: String): Outcome { return json.decode<Outcome>(ask("apply", changes)); }

            /// `frog new --from-json --json` with `spec` (the project's answers, JSON) on its input (mode "new").
            export fun create(spec: String): Outcome { return json.decode<Outcome>(ask("create", spec)); }

            /// `frog search --json [--kind k] [query]`: bundled packages and the registry's (`kind` is "" for all, or libraries, extensions, packs, bundled).
            export fun librarySearch(kind: String, query: String): Outcome { return json.decode<Outcome>(ask("library-search", kind + "\n" + query)); }

            /// `frog info --json <package>`: one package's versions, license, dependencies, capabilities.
            export fun libraryInfo(name: String): Outcome { return json.decode<Outcome>(ask("library-info", name)); }

            /// `frog add <package>[@range]` in the window's project (a window opened in one, or after creating one).
            export fun libraryAdd(spec: String): Outcome { return json.decode<Outcome>(ask("library-add", spec)); }

            /// `frog extension list --json`: installed extensions and any load warnings.
            export fun extensionsList(): Outcome { return json.decode<Outcome>(ask("extensions-list", "")); }

            /// `frog extension search --json [query]`: searches the configured registry for extensions.
            export fun extensionsSearch(query: String): Outcome { return json.decode<Outcome>(ask("extensions-search", query)); }

            /// `frog extension inspect --json <source>`: reads an extension's manifest before installing.
            export fun extensionsInspect(source: String): Outcome { return json.decode<Outcome>(ask("extensions-inspect", source)); }

            /// `frog extension install --yes --json --expect-integrity <integrity> <source>`: installs the extension that was inspected,
            /// and only that archive (`integrity` is the one `extensionsInspect` answered, `source` its `source`: the host reads both from the two lines).
            export fun extensionsInstall(source: String, integrity: String): Outcome { return json.decode<Outcome>(ask("extensions-install", source + "\n" + integrity)); }

            /// `frog extension update --yes --json --expect-integrity <integrity> <id>`: updates one registry-installed extension to the
            /// version that was inspected (`extensionsInspect` of its package), and only that archive.
            export fun extensionsUpdate(id: String, integrity: String): Outcome { return json.decode<Outcome>(ask("extensions-update", id + "\n" + integrity)); }

            /// `frog extension update --check --json <id>`: what the newest version of an installed extension would bring (read-only);
            /// its `integrity` is the one `extensionsUpdate` is given.
            export fun extensionsUpdateCheck(id: String): Outcome { return json.decode<Outcome>(ask("extensions-update-check", id)); }

            /// `frog extension enable --json <id>`: enables an installed extension.
            export fun extensionsEnable(id: String): Outcome { return json.decode<Outcome>(ask("extensions-enable", id)); }

            /// `frog extension disable --json <id>`: disables an installed extension.
            export fun extensionsDisable(id: String): Outcome { return json.decode<Outcome>(ask("extensions-disable", id)); }

            /// `frog extension remove --json <id>`: uninstalls an extension (project settings remain).
            export fun extensionsRemove(id: String): Outcome { return json.decode<Outcome>(ask("extensions-remove", id)); }

            /// Opens a native folder picker dialog (mode "new"); returns "" when cancelled.
            export fun pickFolder(defaultPath: String): String { return ask("pick-folder", defaultPath); }

            /// Opens a native file picker for `.frogpkg` extension archives; returns "" when cancelled.
            export fun pickExtension(): String { return ask("pick-extension", ""); }

            /// Opens an `https://` URL in the system browser.
            export fun openUrl(url: String): Bool { return ask("open-url", url) == "true"; }

            /// Closes the window: the frog that opened it then says what was done.
            export fun close() { ask("close", ""); }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.project:1:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}

/// <summary>
/// The natives a native build's <c>std.project</c> asks, as the virtual machine and the IL tier answer them: the
/// <see cref="IFletProjectHost"/> installed, or a refusal without one. The C backend has its own (FletCDom.cs,
/// <c>froglet_project_ask</c>): operation 191 of the page host the library is attached to.
/// </summary>
public sealed class NativeProjectModule(IFletProjectHost? host = null) : IFletModule
{
    private IFletProjectHost? _host = host;

    /// <summary>What answers the verbs; null refuses every one. A host may install or remove it at any time.</summary>
    public IFletProjectHost? Host
    {
        get => Volatile.Read(ref _host);
        set => Volatile.Write(ref _host, value);
    }

    /// <inheritdoc />
    public FletModuleInfo Info { get; } =
        new(ProjectApi.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1, Capability: ProjectApi.Capability);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("ask", 2, 2, Ask, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Asks the project host a verb; its answer as text, or FLET3006 when it is refused.",
                FletTypeFacts.String,
                [
                    new FletNativeParameterInfo("verb", FletTypeFacts.String, false, "What to do: context, schema, settings, apply, create, close."),
                    new FletNativeParameterInfo("argument", FletTypeFacts.String, false, "The verb's input (JSON for apply and create).")
                ]));
        module.NativeFunction("available", 0, 0, Available, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Whether the project host answers.", FletTypeFacts.Bool, []));
    }

    private FletCallResult Ask(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
    {
        if (arguments[0].Kind != FletValueKind.String || arguments[1].Kind != FletValueKind.String)
            return FletCallResult.Failure("FLET2005", "std.project: a verb and its argument are Strings.");
        string verb = arguments[0].AsString();
        string argument = arguments[1].AsString();
        if (Host is not { } runner)
            return FletCallResult.Failure(ProjectApi.RefusedCode,
                "std.project: this program is not granted `project` (its host installed no runner).");
        string answer;
        bool answered;
        try
        {
            answered = runner.TryAsk(verb, argument, out answer);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            return FletCallResult.Failure(ProjectApi.RefusedCode, "std.project: " + exception.Message);
        }
        return answered
            ? FletCallResult.Success(FletValue.FromString(answer))
            : FletCallResult.Failure(ProjectApi.RefusedCode, answer);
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
