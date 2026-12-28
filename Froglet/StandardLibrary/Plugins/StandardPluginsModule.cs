using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Plugins;

/// <summary>
/// <c>std.plugins</c>: a program loads Froglet code at run time, as a plugin, and talks to it through interfaces both
/// sides were compiled with (Docs/froglet/plugins.md). The plugin runs on a machine of its own, under its fuel and
/// with only the capabilities its host gives it out of its own.
/// </summary>
/// <example>
/// A package both sides import declares the contract:
/// <code>
/// export interface HostApi { fun log(text: String); }
/// export interface Mod { fun onEnable(api: HostApi); fun score(x: Int): Int; }
/// </code>
/// The plugin implements it and is built to bytecode (<c>frog build --bytecode</c>); the host loads it:
/// <code>
/// include std.plugins as plugins;
///
/// Mod mod = plugins.load&lt;Mod&gt;("mods/hello.fletbc", fuel: 1000000);
/// mod.onEnable(MyHostApi());
/// print(mod.score(42));
/// plugins.of(mod).reload();      // the new code, the plugin's scalar globals kept
/// </code>
/// </example>
public sealed class StandardPluginsModule : IFletGeneratedModuleProvider
{
    /// <summary>The module's name: <c>include std.plugins as plugins;</c>.</summary>
    public const string Name = "std.plugins";

    /// <summary>The Froglet source of the module, over the natives of <see cref="PluginHostModule"/>.</summary>
    public const string Text = """
        include pluginhost as host;
        include std.store as store;

        /// How a plugin's code runs. `auto` and `vm` run it on a virtual machine of its own; `jit` and `native` (FletVm's
        /// tiers) are refused until std.plugins hosts them.
        export enum Engine { auto, vm, jit, native }

        fun engineName(engine: Engine?): String {
            if (engine == null) { return "auto"; }
            if (engine == Engine.vm) { return "vm"; }
            if (engine == Engine.jit) { return "jit"; }
            if (engine == Engine.native) { return "native"; }
            return "auto";
        }

        /// A plugin the program loaded: its code, its fuel, its versions.
        export class Plugin {
            var runtime: Any;

            init(runtime: Any) { this.runtime = runtime; }

            /// The plugin's main object: its class named by `main`, or its one exported class that implements an
            /// interface the host also declares. Made once per version of the plugin's code.
            fun main(): Any { return host.instance(this.runtime); }

            /// A new object of the plugin's exported class `className`, its constructor given `arguments`.
            fun create(className: String, arguments: Any? = null): Any {
                return host.create(this.runtime, className, arguments);
            }

            /// Calls the plugin's top-level function `name`: the dynamic way, for a function no interface names.
            fun call(name: String, arguments: Any? = null): Any? {
                return host.call(this.runtime, name, arguments);
            }

            /// Replaces the plugin's code with the file at `path` (its own file when empty). The new code is read,
            /// verified and started before the old one is let go: when any step fails, the old version keeps running
            /// and the reload fails. The plugin's `store var` fields carry over by std.store's rules and the policy
            /// given at load (Docs/froglet/store.md); a plugin without store fields keeps its globals holding a Bool,
            /// an Int, a Float or a String. Objects of the old version are stale afterwards: ask `main()` again.
            fun reload(path: String = "") { host.reload(this.runtime, path); }

            /// Runs `action` during each reload, after the new code started and before the store policy decides: it
            /// sees the old fields and the new ones, and may set new values or accept a conflict (a migration).
            fun onReload(action: fun(store.Change): Void) {
                Any runtime = this.runtime;
                host.onReload(this.runtime, fun(): Void {
                    List<store.Field> old = store.fieldsOf(host.storeOld(runtime));
                    List<store.Field> incoming = store.fieldsOf(host.storeIncoming(runtime));
                    action(store.Change(old, incoming, host.storeConflicts(runtime), fun(name: String, value: Any?): Void { host.storeSet(runtime, name, value); }, fun(name: String): Void { host.storeAccept(runtime, name); }));
                });
            }

            /// What the last reload did with the plugin's state, one line a field: "kept score", "added level",
            /// "dropped bonus (Int)", "reset hp (String -> Int)", "converted speed (Int -> Float)", "migrated hearts".
            fun report(): List<String> { return host.report(this.runtime); }

            /// Lets the plugin go: the functions given to `onUnload` run, and every object of the plugin is stale.
            fun unload() { host.unload(this.runtime); }

            /// Runs `action` when the plugin is unloaded: where the host drops what the plugin registered.
            fun onUnload(action: fun(): Void) { host.onUnload(this.runtime, action); }

            /// Whether the plugin is loaded.
            fun loaded(): Bool { return host.loaded(this.runtime); }

            /// How many times the plugin's code was replaced (0 before any reload).
            fun generation(): Int { return host.generation(this.runtime); }

            /// The instructions the plugin ran since it was loaded, over every call.
            fun fuelSpent(): Int { return host.fuelSpent(this.runtime); }
        }

        /// Loads the plugin at `path` (Froglet bytecode, `frog build --bytecode`). `fuel` bounds each call into it in
        /// instructions (-1: no bound; past it the call fails with FLET5001); `caps` are the capabilities it is given,
        /// each one its host holds: "net", "net:host:port", "fs:folder", "fs-read:folder", "env:NAME", "process",
        /// "plugin". `main` names its main class when it has several candidates. `removed` and `retyped` are what a
        /// reload does with a store field the new code removed or retyped: drop or reset it (the default), or refuse.
        export fun open(path: String, engine: Engine? = null, fuel: Int = -1, caps: List<String>? = null, main: String = "", removed: store.OnRemoved? = null, retyped: store.OnRetyped? = null): Plugin {
            return Plugin(host.open(path, engineName(engine), fuel, caps, main, removed == store.OnRemoved.refuse, retyped == store.OnRetyped.refuse));
        }

        /// Loads the plugin at `path`, as `open` does, and answers its main object, typed by the interface the host and
        /// the plugin share. `of(instance)` gives back the plugin, to reload or unload it.
        export fun load<T>(path: String, engine: Engine? = null, fuel: Int = -1, caps: List<String>? = null, main: String = "", removed: store.OnRemoved? = null, retyped: store.OnRetyped? = null): T {
            Plugin plugin = open(path, engine, fuel, caps, main, removed, retyped);
            return plugin.main();
        }

        /// The plugin an object of a plugin comes from.
        export fun of(instance: Any): Plugin { return Plugin(host.owner(instance)); }

        /// Whether `instance` is an object of a plugin's current, loaded version: false once its plugin was unloaded or
        /// reloaded, and for an object of the program itself.
        export fun alive(instance: Any): Bool { return host.alive(instance); }

        """;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) => new([], "std.plugins:1");

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(Text);
}

/// <summary>
/// The natives <c>std.plugins</c> is written over (<c>pluginhost</c>). It stands for the <c>plugin</c> capability: a
/// package that loads plugins declares it, and the bytecode verifier refuses it to a mod or to a plugin not given it.
/// It runs on the virtual machine only: a program on another tier is told so.
/// </summary>
public sealed class PluginHostModule : IFletModule
{
    /// <summary>The module's name.</summary>
    public const string Name = "pluginhost";

    private const string RuntimeType = "PluginRuntime";

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(Name, new Version(1, 0, 0), FletApiVersion.V1, Capability: Froglet.ProjectSystem.FletCapabilities.Fs);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeObjectType<FletPluginRuntime>(RuntimeType, "A plugin std.plugins loaded.");
        FletNativeParameterInfo runtime = new("runtime", FletTypeFacts.Any);
        FletNativeParameterInfo list = new("arguments", "Any?");
        Function(module, "open", Open, "Loads a plugin.", "Any",
            [new("path", FletTypeFacts.String), new("engine", FletTypeFacts.String), new("fuel", FletTypeFacts.Int),
             new("caps", "List<String>?"), new("main", FletTypeFacts.String), new("refuseRemovals", FletTypeFacts.Bool),
             new("refuseTypeChanges", FletTypeFacts.Bool)]);
        Function(module, "instance", Instance, "The plugin's main object.", "Any", [runtime]);
        Function(module, "create", Create, "A new object of a class of the plugin.", "Any",
            [runtime, new("className", FletTypeFacts.String), list]);
        Function(module, "call", Call, "Calls a top-level function of the plugin.", "Any?",
            [runtime, new("name", FletTypeFacts.String), list]);
        Function(module, "reload", Reload, "Replaces the plugin's code.", FletTypeFacts.Void,
            [runtime, new("path", FletTypeFacts.String)]);
        Function(module, "unload", Unload, "Lets the plugin go.", FletTypeFacts.Void, [runtime]);
        Function(module, "onUnload", OnUnload, "Runs a function when the plugin is unloaded.", FletTypeFacts.Void,
            [runtime, new("action", "fun(): Void")]);
        Function(module, "onReload", OnReload, "Runs a function during each reload.", FletTypeFacts.Void,
            [runtime, new("action", "fun(): Void")]);
        Function(module, "report", Report, "What the last reload did with the plugin's state.", "List<String>", [runtime]);
        Function(module, "storeOld", StoreOld, "The old version's store fields, during a reload.", "List<Any?>", [runtime]);
        Function(module, "storeIncoming", StoreIncoming, "The new version's store fields, during a reload.", "List<Any?>",
            [runtime]);
        Function(module, "storeConflicts", StoreConflicts, "The conflicts the store policy will decide.", "List<String>",
            [runtime]);
        Function(module, "storeSet", StoreSet, "Writes a new store field, during a reload.", FletTypeFacts.Void,
            [runtime, new("name", FletTypeFacts.String), new("value", "Any?")]);
        Function(module, "storeAccept", StoreAccept, "Lets a store conflict through, during a reload.", FletTypeFacts.Void,
            [runtime, new("name", FletTypeFacts.String)]);
        Function(module, "loaded", Loaded, "Whether the plugin is loaded.", FletTypeFacts.Bool, [runtime]);
        Function(module, "generation", Generation, "How many times the plugin's code was replaced.", FletTypeFacts.Int,
            [runtime]);
        Function(module, "fuelSpent", FuelSpent, "The instructions the plugin ran.", FletTypeFacts.Int, [runtime]);
        Function(module, "owner", Owner, "The plugin an object comes from.", "Any", [new("instance", FletTypeFacts.Any)]);
        Function(module, "alive", Alive, "Whether an object is of a plugin's current version.", FletTypeFacts.Bool,
            [new("instance", FletTypeFacts.Any)]);
    }

    private static void Function(FletModuleBuilder module, string name, FletNativeFunction function, string summary,
        string result, FletNativeParameterInfo[] parameters) =>
        module.NativeFunction(name, parameters.Length, parameters.Length, function, realTimeSafe: false,
            mayAllocate: true, new FletNativeFunctionInterface(summary, result, parameters));

    private delegate FletValue Action(ref FletCallContext context, ReadOnlySpan<FletValue> arguments);

    private static FletCallResult Guard(ref FletCallContext context, ReadOnlySpan<FletValue> arguments, Action action)
    {
        try
        {
            return FletCallResult.Success(action(ref context, arguments));
        }
        catch (FletPluginException failure)
        {
            return FletCallResult.Failure(failure.Code, failure.Message);
        }
    }

    private static FletPluginRuntime RuntimeOf(ref FletCallContext context, FletValue value)
    {
        try
        {
            return context.ResolveNativeObject<FletPluginRuntime>(RuntimeType, value);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            throw new FletPluginException(FletPluginRuntime.CrossingCode, "this value is not a plugin of std.plugins.");
        }
    }

    private static IReadOnlyList<FletValue> ListOf(FletValue value) =>
        value.Kind == FletValueKind.List ? value.AsList().Values : [];

    private static FletCallResult Open(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            if (context.Runtime is not FletVirtualMachine host)
            {
                throw new FletPluginException(FletPluginRuntime.MainCode,
                    "std.plugins runs on the virtual machine: run the program with 'frog run' (or --vm).");
            }
            FletPluginOptions options = new(
                arguments[0].AsString(),
                arguments[1].AsString(),
                arguments[2].AsInteger(),
                ListOf(arguments[3]).Select(cap => cap.Kind == FletValueKind.String ? cap.AsString() : "").ToArray(),
                arguments[4].AsString())
            {
                Store = new Froglet.StandardLibrary.Store.FletStorePolicy(arguments[5].AsBoolean(), arguments[6].AsBoolean())
            };
            if (options.Fuel == 0 || options.Fuel < -1)
                throw new FletPluginException(FletPluginRuntime.MainCode, "fuel is a number of instructions above 0, or -1 for no bound.");
            FletPluginRuntime runtime = FletPluginRuntime.Load(host, context.Host, options);
            return context.RegisterNativeObject(RuntimeType, runtime);
        });

    private static FletCallResult Instance(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).Main());

    private static FletCallResult Create(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).Create(arguments[1].AsString(), ListOf(arguments[2])));

    private static FletCallResult Call(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).Call(arguments[1].AsString(), ListOf(arguments[2])));

    private static FletCallResult Reload(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            FletPluginRuntime runtime = RuntimeOf(ref context, arguments[0]);
            string path = arguments[1].AsString();
            runtime.Reload(runtime.Options with { Path = path.Length == 0 ? runtime.Options.Path : path });
            return FletValue.Null;
        });

    private static FletCallResult Unload(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            RuntimeOf(ref context, arguments[0]).Unload();
            return FletValue.Null;
        });

    private static FletCallResult OnUnload(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            RuntimeOf(ref context, arguments[0]).OnUnload(arguments[1]);
            return FletValue.Null;
        });

    private static FletCallResult OnReload(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            RuntimeOf(ref context, arguments[0]).OnReload(arguments[1]);
            return FletValue.Null;
        });

    private static FletCallResult Report(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            if (context.Runtime is not FletVirtualMachine host)
                throw new FletPluginException(FletPluginRuntime.MainCode,
                    "std.plugins runs on the virtual machine: run the program with 'frog run' (or --vm).");
            IFletObjectRuntime runtime = host;
            FletValue list = runtime.CreateDefaultList(FletListForm.General);
            foreach (string line in RuntimeOf(ref context, arguments[0]).LastReport)
                list.AsList().Add(FletValue.FromString(line));
            return list;
        });

    private static FletCallResult StoreOld(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).PendingOld());

    private static FletCallResult StoreIncoming(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).PendingIncoming());

    private static FletCallResult StoreConflicts(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            RuntimeOf(ref context, arguments[0]).PendingConflicts());

    private static FletCallResult StoreSet(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            RuntimeOf(ref context, arguments[0]).PendingSet(arguments[1].AsString(), arguments[2]);
            return FletValue.Null;
        });

    private static FletCallResult StoreAccept(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            RuntimeOf(ref context, arguments[0]).PendingAccept(arguments[1].AsString());
            return FletValue.Null;
        });

    private static FletCallResult Loaded(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletValue.FromBoolean(RuntimeOf(ref context, arguments[0]).IsLoaded));

    private static FletCallResult Generation(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletValue.FromInteger(RuntimeOf(ref context, arguments[0]).Generation));

    private static FletCallResult FuelSpent(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletValue.FromInteger(RuntimeOf(ref context, arguments[0]).FuelSpent));

    private static FletCallResult Owner(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        {
            if (arguments[0].Kind == FletValueKind.Object && arguments[0].AsObject() is FletForeignObject proxy &&
                FletPluginRuntime.Registry.TryGetValue(proxy, out FletPluginRuntime? runtime))
            {
                return context.RegisterNativeObject(RuntimeType, runtime);
            }
            throw new FletPluginException(FletPluginRuntime.CrossingCode, "this value is not an object of a plugin.");
        });

    private static FletCallResult Alive(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        Guard(ref context, arguments, static (ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletValue.FromBoolean(arguments[0].Kind == FletValueKind.Object &&
                                  arguments[0].AsObject() is FletForeignObject proxy &&
                                  FletPluginRuntime.Registry.TryGetValue(proxy, out FletPluginRuntime? runtime) &&
                                  runtime.IsCurrent(proxy)));
}
