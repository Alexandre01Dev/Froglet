# std.plugins

Source: Bundled/std.plugins/project.pad. Load Froglet bytecode at run time as a plugin: typed by a shared interface, under fuel and capabilities. Modules: `std.plugins`. Capabilities: fs.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Froglet/StandardLibrary/Plugins/StandardPluginsModule.cs (Froglet.StandardLibrary.Plugins.StandardPluginsModule: the Froglet text it generates, exported declarations):

- `enum Engine { auto, vm, jit, native }`: How a plugin's code runs. `auto` and `vm` run it on a virtual machine of its own; `jit` and `native` (FletVm's tiers) are refused until std.plugins hosts them.
- `class Plugin`: A plugin the program loaded: its code, its fuel, its versions.
  - `var runtime: Any`
  - `init(runtime: Any)`
  - `fun main(): Any`: The plugin's main object: its class named by `main`, or its one exported class that implements an interface the host also declares. Made once per version of the plugin's code.
  - `fun create(className: String, arguments: Any? = null): Any`: A new object of the plugin's exported class `className`, its constructor given `arguments`.
  - `fun call(name: String, arguments: Any? = null): Any?`: Calls the plugin's top-level function `name`: the dynamic way, for a function no interface names.
  - `fun reload(path: String = "")`: Replaces the plugin's code with the file at `path` (its own file when empty). The new code is read, verified and started before the old one is let go: when any step fails, the old version keeps running and the reload fails. The plugin's `store var` fields carry over by std.store's rules and the policy given at load (Docs/froglet/store.md); a plugin without store fields keeps its globals holding a Bool, an Int, a Float or a String. Objects of the old version are stale afterwards: ask `main()` again.
  - `fun onReload(action: fun(store.Change): Void)`: Runs `action` during each reload, after the new code started and before the store policy decides: it sees the old fields and the new ones, and may set new values or accept a conflict (a migration).
  - `fun report(): List<String>`: What the last reload did with the plugin's state, one line a field: "kept score", "added level", "dropped bonus (Int)", "reset hp (String -> Int)", "converted speed (Int -> Float)", "migrated hearts".
  - `fun unload()`: Lets the plugin go: the functions given to `onUnload` run, and every object of the plugin is stale.
  - `fun onUnload(action: fun(): Void)`: Runs `action` when the plugin is unloaded: where the host drops what the plugin registered.
  - `fun loaded(): Bool`: Whether the plugin is loaded.
  - `fun generation(): Int`: How many times the plugin's code was replaced (0 before any reload).
  - `fun fuelSpent(): Int`: The instructions the plugin ran since it was loaded, over every call.
- `fun open(path: String, engine: Engine? = null, fuel: Int = -1, caps: List<String>? = null, main: String = "", removed: store.OnRemoved? = null, retyped: store.OnRetyped? = null): Plugin`: Loads the plugin at `path` (Froglet bytecode, `frog build --bytecode`). `fuel` bounds each call into it in instructions (-1: no bound; past it the call fails with FLET5001); `caps` are the capabilities it is given, each one its host holds: "net", "net:host:port", "fs:folder", "fs-read:folder", "env:NAME", "process", "plugin". `main` names its main class when it has several candidates. `removed` and `retyped` are what a reload does with a store field the new code removed or retyped: drop or reset it (the default), or refuse.
- `fun load<T>(path: String, engine: Engine? = null, fuel: Int = -1, caps: List<String>? = null, main: String = "", removed: store.OnRemoved? = null, retyped: store.OnRetyped? = null): T`: Loads the plugin at `path`, as `open` does, and answers its main object, typed by the interface the host and the plugin share. `of(instance)` gives back the plugin, to reload or unload it.
- `fun of(instance: Any): Plugin`: The plugin an object of a plugin comes from.
- `fun alive(instance: Any): Bool`: Whether `instance` is an object of a plugin's current, loaded version: false once its plugin was unloaded or reloaded, and for an object of the program itself.

No verified example includes this package.
